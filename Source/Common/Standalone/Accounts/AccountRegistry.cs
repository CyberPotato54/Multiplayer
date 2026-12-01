using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Multiplayer.Common;

public enum AccountChangeStatus { Done, BadName, Exists, NotFound, Full, NoLogin, BadReason, FileInvalid, NotSaved, AdminAccount, Unchanged }

public readonly record struct AccountChange(AccountChangeStatus Status, Account? Account = null);

/// <summary>What one read of players.toml found.</summary>
public sealed class AccountFileRead
{
    public SettingsProblem? Problem;
    public List<Account> Accounts = new();
    public bool Missing;
    public byte[]? Sha256;

    /// <summary>Set when an exception was mapped to Unreadable.</summary>
    public string? ExceptionType;
}

/// <summary>
/// The accounts of the standalone server, held in memory and kept in players.toml. Every change reads the file back
/// first, so a hand edit is never overwritten, and it writes the file before the memory changes.
/// </summary>
public sealed class AccountRegistry : IAccountTable
{
    private readonly MultiplayerServer server;
    private List<Account> accounts = new();
    private Dictionary<string, Account> byKey = new(StringComparer.Ordinal);
    private byte[]? lastSha;
    private bool fileSeen;
    private bool applied;

    /// <param name="secret">The server's login secret, for the fake verifiers of names without a password.</param>
    public AccountRegistry(MultiplayerServer server, string dataDir, LoginSecret secret)
    {
        this.server = server;
        FilePath = Path.Combine(dataDir, AccountFile.FileName);
        Logins = new LoginGate(server, this, secret);
        Invites = new InviteBook(server, dataDir, Pbkdf2Hasher.Instance, Find, () => applied);
        Logins.Invites = Invites;
    }

    /// <summary>The login gate, built here so its limiter lives as long as the registry.</summary>
    public LoginGate Logins { get; }

    /// <summary>The one-time invite codes (Q7), kept in invites.toml. The login gate reads them through this book.</summary>
    public InviteBook Invites { get; }

    public void OnSecond()
    {
        Logins.OnSecond();
        Invites.OnSecond();
    }

    public string FilePath { get; }

    /// <summary>Sorted by key.</summary>
    public IReadOnlyList<Account> All => accounts;

    public int Count => accounts.Count;

    public int MaxAccounts => server.standaloneSettings.Identity.MaxAccounts;

    internal Func<IReadOnlyList<Account>, string> Serializer { get; set; } = AccountFile.Serialize;

    public Account? Find(string key) => byKey.TryGetValue(key, out var account) ? account : null;

    /// <summary>The iteration count of every account with a hash, in either format.</summary>
    public IReadOnlyList<int> IterationCounts
    {
        get
        {
            var counts = new List<int>();
            foreach (var account in accounts)
                if (account.Hash != null && ScramVerifier.TryFromStored(account.Hash, out var verifier))
                    counts.Add(verifier!.Iterations);
            return counts;
        }
    }

    /// <summary>
    /// Rewrites every pbkdf2-sha256 hash as a login verifier in one change. Returns the number of accounts converted,
    /// 0 when there is none or the file could not be written. LoadAtStart runs it once, before the listener opens; a
    /// reload never runs it. When the write fails the old hashes stay in memory, and the login gate reads them through
    /// ScramVerifier.TryFromStored, so those accounts still log in.
    /// </summary>
    public int ConvertLegacyHashes()
    {
        var converted = 0;
        var status = Change(copy =>
        {
            converted = 0;
            for (var i = 0; i < copy.Count; i++)
            {
                var hash = copy[i].Hash;
                if (hash == null || !hash.StartsWith(PasswordHash.Prefix + "$", StringComparison.Ordinal)) continue;
                if (!ScramVerifier.TryFromStored(hash, out var verifier)) continue;
                copy[i] = copy[i] with { Hash = verifier!.Format() };
                converted++;
            }

            return converted > 0 ? AccountChangeStatus.Done : AccountChangeStatus.Unchanged;
        }, () => ServerLog.Log($"Converted {converted} password hashes in players.toml to login verifiers."));
        return status == AccountChangeStatus.Done ? converted : 0;
    }

    /// <summary>True when a connection's identity has this key and is verified (logged in to the account).</summary>
    public bool IsOnline(string key) =>
        server.playerManager.Players.Any(p => p.Identity is { Verified: true } id && id.Key == key);

    /// <summary>True when a connection's identity has this key and is unverified (in the game without a login).</summary>
    public bool IsOnlineWithoutLogin(string key) =>
        server.playerManager.Players.Any(p => p.Identity is { Verified: false } id && id.Key == key);

    public SettingsProblem? LoadAtStart()
    {
        var read = ReadFile();
        if (read.Problem != null) return read.Problem;
        Apply(read);
        if (accounts.Any(a => a.Hash != null && a.Hash.StartsWith(PasswordHash.Prefix + "$", StringComparison.Ordinal)))
            ConvertLegacyHashes();
        return null;
    }

    public void LogStatus()
    {
        var admins = accounts.Count(a => a.Admin);
        var banned = accounts.Count(a => a.Banned);
        var without = accounts.Count(a => a.Hash == null);
        ServerLog.Log($"Accounts: on, {accounts.Count} accounts ({admins} admins, {banned} banned, {without} without a password).");
    }

    public AccountFileRead ReadFile()
    {
        var read = new AccountFileRead();
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(FilePath);
        }
        catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException)
        {
            if (fileSeen)
                read.Problem = new SettingsProblem(AccountFile.FileName, null, null, null, SettingsProblemKind.FileNotFound);
            else
                read.Missing = true;
            return read;
        }
        catch (Exception e)
        {
            read.Problem = new SettingsProblem(AccountFile.FileName, null, null, null, SettingsProblemKind.Unreadable);
            read.ExceptionType = e.GetType().Name;
            return read;
        }

        try
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            read.Problem = AccountFile.Parse(text, out read.Accounts);
            using var sha = SHA256.Create();
            read.Sha256 = sha.ComputeHash(bytes);
        }
        catch (Exception e)
        {
            read.Problem = new SettingsProblem(AccountFile.FileName, null, null, null, SettingsProblemKind.Unreadable);
            read.ExceptionType = e.GetType().Name;
        }

        return read;
    }

    public void Apply(AccountFileRead read)
    {
        if (read.Problem != null) return;

        var before = accounts;
        Swap(read.Accounts);
        lastSha = read.Sha256;
        if (!read.Missing) fileSeen = true;

        if (read.Missing)
            ServerLog.Log("players.toml not found. No player can log in until the file lists a name.");

        ApplyToOnline(before);

        // The invites are read once, with the first accounts that are applied: at the start and on a reload that turns
        // accounts on. A bad invites.toml turns invites off and does not stop anything: players.toml still loads. Later
        // applies (a reload, a hand edit) drop an invite whose account has got a password, is banned or is gone.
        applied = true;
        if (!Invites.WasRead)
        {
            // The book logs a problem itself, once.
            Invites.LoadAtStart();
        }
        else
        {
            Invites.Prune();
        }

        if (Count > MaxAccounts)
            ServerLog.Error($"players.toml holds {Count} accounts and maxAccounts is {MaxAccounts}. No account can be added until the count is below the limit.");
    }

    public AccountChange Add(string name, string source)
    {
        Account? added = null;
        var status = Change(copy =>
        {
            if (!Account.IsValidName(name)) return AccountChangeStatus.BadName;
            var key = Account.KeyOf(name);
            if (Index(copy, key) >= 0) return AccountChangeStatus.Exists;
            if (copy.Count >= MaxAccounts) return AccountChangeStatus.Full;
            added = new Account(key, name, Created: Today());
            copy.Add(added);
            return AccountChangeStatus.Done;
        }, () =>
        {
            ServerLog.Log($"Account added: {added!.Name}, by {source}.");
            server.events.Raise("account.added", $"Account added: {added.Name}.", added.Name);
        });
        return new AccountChange(status, status == AccountChangeStatus.Done ? added : null);
    }

    public AccountChange Remove(string name, string source)
    {
        var key = Account.KeyOf(name);
        Account? removed = null;
        var status = Change(copy =>
        {
            var i = Index(copy, key);
            if (i < 0) return AccountChangeStatus.NotFound;
            removed = copy[i];
            copy.RemoveAt(i);
            return AccountChangeStatus.Done;
        }, () =>
        {
            ServerLog.Log($"Account removed: {removed!.Name}, by {source}.");
            server.events.Raise("account.removed", $"Account removed: {removed.Name}.", removed.Name);
            server.factionMemory?.ForgetPlayer(key);
            Invites.Remove(key);
        });
        return new AccountChange(status, status == AccountChangeStatus.Done ? removed : null);
    }

    public AccountChange Reset(string name, string source)
    {
        var key = Account.KeyOf(name);
        Account? reset = null;
        var status = Change(copy =>
        {
            var i = Index(copy, key);
            if (i < 0) return AccountChangeStatus.NotFound;
            if (copy[i].Hash == null && copy[i].PasswordSet == null && copy[i].Devices.Count == 0 && !copy[i].Admin)
            {
                reset = copy[i];
                return AccountChangeStatus.Unchanged;
            }

            reset = copy[i] with { Hash = null, PasswordSet = null, DeviceHashes = null, Admin = false };
            copy[i] = reset;
            return AccountChangeStatus.Done;
        }, () =>
        {
            // An invite that is still in the book belongs to the password that was just reset: it must not come back.
            Invites.Remove(key);
            ServerLog.Log($"Password reset: {reset!.Name}, by {source}.");
            server.events.Raise("account.reset", $"Password reset: {reset.Name}.", reset.Name);
        });
        return new AccountChange(status, status is AccountChangeStatus.Done or AccountChangeStatus.Unchanged ? reset : null);
    }

    public AccountChange Ban(string name, string? reason, string source, bool refuseAdmin = false)
    {
        var key = Account.KeyOf(name);
        var why = string.IsNullOrEmpty(reason) ? null : reason;
        Account? banned = null;
        var status = Change(copy =>
        {
            if (!AccountFile.IsValidBanReason(reason)) return AccountChangeStatus.BadReason;
            var i = Index(copy, key);
            if (i < 0)
            {
                if (!Account.IsValidName(name)) return AccountChangeStatus.BadName;
                if (copy.Count >= MaxAccounts) return AccountChangeStatus.Full;
                banned = new Account(key, name, Banned: true, BanReason: why, Created: Today());
                copy.Add(banned);
            }
            else
            {
                if (refuseAdmin && copy[i].Admin) return AccountChangeStatus.AdminAccount;
                if (copy[i].Banned && string.Equals(copy[i].BanReason, why, StringComparison.Ordinal))
                {
                    banned = copy[i];
                    return AccountChangeStatus.Unchanged;
                }

                banned = copy[i] with { Banned = true, BanReason = why };
                copy[i] = banned;
            }

            return AccountChangeStatus.Done;
        }, () =>
        {
            // A ban ends the invite. After an unban the operator makes a new one.
            Invites.Remove(key);
            var by = $"Banned: {banned!.Name}, by {source}";
            ServerLog.Log(why == null ? by + "." : by + ": " + why);
            server.events.Raise("account.banned",
                why == null ? $"Banned: {banned.Name}." : $"Banned: {banned.Name}: {why}", banned.Name);
        });
        return new AccountChange(status, status is AccountChangeStatus.Done or AccountChangeStatus.Unchanged ? banned : null);
    }

    public AccountChange Unban(string name, string source)
    {
        var key = Account.KeyOf(name);
        Account? unbanned = null;
        var status = Change(copy =>
        {
            var i = Index(copy, key);
            if (i < 0) return AccountChangeStatus.NotFound;
            if (!copy[i].Banned)
            {
                unbanned = copy[i];
                return AccountChangeStatus.Unchanged;
            }

            unbanned = copy[i] with { Banned = false, BanReason = null };
            copy[i] = unbanned;
            return AccountChangeStatus.Done;
        }, () =>
        {
            ServerLog.Log($"Unbanned: {unbanned!.Name}, by {source}.");
            server.events.Raise("account.unbanned", $"Unbanned: {unbanned.Name}.", unbanned.Name);
        });
        return new AccountChange(status, status is AccountChangeStatus.Done or AccountChangeStatus.Unchanged ? unbanned : null);
    }

    public AccountChange SetAdmin(string name, bool admin, string source)
    {
        var key = Account.KeyOf(name);
        Account? changed = null;
        var status = Change(copy =>
        {
            var i = Index(copy, key);
            if (i < 0) return AccountChangeStatus.NotFound;
            if (admin && copy[i].Hash == null) return AccountChangeStatus.NoLogin;
            if (copy[i].Admin == admin)
            {
                changed = copy[i];
                return AccountChangeStatus.Unchanged;
            }

            changed = copy[i] with { Admin = admin };
            copy[i] = changed;
            return AccountChangeStatus.Done;
        }, () =>
        {
            var word = admin ? "granted" : "revoked";
            ServerLog.Log($"Admin {word}: {changed!.Name}, by {source}.");
            server.events.Raise(admin ? "account.admin_granted" : "account.admin_revoked",
                $"Admin {word}: {changed.Name}.", changed.Name);
        });
        return new AccountChange(status, status is AccountChangeStatus.Done or AccountChangeStatus.Unchanged ? changed : null);
    }

    public SetPasswordStatus SetPassword(string key, string spelling, string newVerifier, string? expectedHash,
        string? deviceHash)
    {
        var stale = false;
        var hadHash = false;
        var deviceAdded = false;
        Account? stored = null;
        var status = Change(copy =>
        {
            var i = Index(copy, key);
            if (i < 0 || copy[i].Banned || Account.KeyOf(spelling) != key) return AccountChangeStatus.NotFound;
            var current = copy[i];
            if (!string.Equals(current.Hash, expectedHash, StringComparison.Ordinal))
            {
                stale = true;
                return AccountChangeStatus.NotFound;
            }

            hadHash = current.Hash != null;
            var devices = new List<string>(hadHash ? current.Devices : Array.Empty<string>());
            if (deviceHash != null)
            {
                if (!devices.Contains(deviceHash, StringComparer.Ordinal))
                {
                    devices.Add(deviceHash);
                    deviceAdded = true;
                    while (devices.Count > AccountFile.MaxDevices) devices.RemoveAt(0);
                }
            }

            stored = current with
            {
                Hash = newVerifier,
                PasswordSet = Today(),
                Name = spelling,
                DeviceHashes = devices.Count > 0 ? devices : null
            };
            copy[i] = stored;
            return AccountChangeStatus.Done;
        }, () =>
        {
            if (hadHash)
            {
                ServerLog.Log($"{stored!.Name} changed the password.");
                server.events.Raise("account.password_changed", $"{stored.Name} changed the password.", stored.Name);
            }
            else
            {
                // The name has a password now by any path, so an invite for it is gone. The book logs it as used when
                // the login round that got here proved the invite, and as dropped otherwise.
                Invites.ConsumeByPassword(key);
                ServerLog.Log($"{stored!.Name} set a password.");
                server.events.Raise("account.claimed", $"{stored.Name} set a password.", stored.Name);
            }

            if (deviceAdded) ServerLog.Log($"{stored.Name} logged in from a new computer.");
        }, key);

        if (status == AccountChangeStatus.Done) return SetPasswordStatus.Stored;
        return stale ? SetPasswordStatus.Stale : SetPasswordStatus.NotStored;
    }

    public bool AddDevice(string key, string deviceHash, string? expectedHash = null)
    {
        Account? updated = null;
        var status = Change(copy =>
        {
            var i = Index(copy, key);
            if (i < 0) return AccountChangeStatus.NotFound;
            var current = copy[i];
            if (current.Banned || current.Hash == null) return AccountChangeStatus.NotFound;
            if (expectedHash != null && !string.Equals(current.Hash, expectedHash, StringComparison.Ordinal))
                return AccountChangeStatus.NotFound;
            if (current.Devices.Contains(deviceHash, StringComparer.Ordinal)) return AccountChangeStatus.Exists;
            var devices = new List<string>(current.Devices) { deviceHash };
            while (devices.Count > AccountFile.MaxDevices) devices.RemoveAt(0);
            updated = current with { DeviceHashes = devices };
            copy[i] = updated;
            return AccountChangeStatus.Done;
        }, () => ServerLog.Log($"{updated!.Name} logged in from a new computer."));
        return status == AccountChangeStatus.Done;
    }

    /// <summary>Accounts with a hash in dataDir/players.toml. 0 when the file is missing, unreadable or invalid.</summary>
    public static int CountPasswordsOnDisk(string dataDir)
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(dataDir, AccountFile.FileName));
            var text = Encoding.UTF8.GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            if (AccountFile.Parse(text, out var list) != null) return 0;
            return list.Count(a => a.Hash != null);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private string Today() => server.UtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static int Index(List<Account> list, string key)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i].Key == key) return i;
        return -1;
    }

    private void Swap(List<Account> next)
    {
        next.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        accounts = next;
        byKey = new Dictionary<string, Account>(StringComparer.Ordinal);
        foreach (var account in next) byKey[account.Key] = account;
    }

    /// <summary>
    /// The pipeline of every change: read the file back, apply the change to a copy, check that the new text reads
    /// back, write it, and only then swap the memory.
    /// </summary>
    private AccountChangeStatus Change(Func<List<Account>, AccountChangeStatus> mutate, Action committed,
        string? passwordSetKey = null)
    {
        var read = ReadFile();
        if (read.Problem != null)
        {
            ServerLog.Error($"players.toml changed on disk and is invalid: {read.Problem.Render()}. The change was not applied.");
            return AccountChangeStatus.FileInvalid;
        }

        if (!read.Missing && (lastSha == null || !read.Sha256!.SequenceEqual(lastSha)))
        {
            ServerLog.Log($"players.toml changed on disk. Applied the edit before the pending change: {read.Accounts.Count} accounts.");
            Apply(read);
        }

        var copy = new List<Account>(accounts);
        var status = mutate(copy);
        if (status != AccountChangeStatus.Done) return status;
        copy.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));

        string text;
        try
        {
            text = Serializer(copy);
            var problem = AccountFile.Parse(text, out var parsed);
            if (problem != null || !SameAccounts(parsed, copy))
            {
                ServerLog.Error("Could not save players.toml: the new file did not read back. The change was not applied.");
                return AccountChangeStatus.NotSaved;
            }
        }
        catch (Exception e)
        {
            ServerLog.Error($"Could not save players.toml: {e.GetType().Name}. The change was not applied.");
            return AccountChangeStatus.NotSaved;
        }

        try
        {
            AtomicFile.WriteText(FilePath, text, durable: true, secret: true);
        }
        catch (Exception e)
        {
            var reason = e is IOException || e is UnauthorizedAccessException ? e.Message : e.GetType().Name;
            ServerLog.Error($"Could not save players.toml: {reason}. The change was not applied.");
            return AccountChangeStatus.NotSaved;
        }

        var before = accounts;
        Swap(copy);
        fileSeen = true;
        using (var sha = SHA256.Create())
            lastSha = sha.ComputeHash(new UTF8Encoding(false).GetBytes(text.Replace("\r\n", "\n")));
        committed();
        ApplyToOnline(before, passwordSetKey);
        return AccountChangeStatus.Done;
    }

    private static bool SameAccounts(List<Account> a, List<Account> b)
    {
        if (a.Count != b.Count) return false;
        var left = a.OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        var right = b.OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        for (var i = 0; i < left.Count; i++)
        {
            var x = left[i];
            var y = right[i];
            if (x.Key != y.Key || x.Name != y.Name || x.Hash != y.Hash || x.PasswordSet != y.PasswordSet
                || x.Admin != y.Admin || x.Banned != y.Banned || x.BanReason != y.BanReason || x.Created != y.Created
                || !x.Devices.SequenceEqual(y.Devices))
                return false;
        }

        return true;
    }

    // passwordSetKey names the account whose password a player has just set or changed through a login form. Its
    // new hash is no reset, so the join flow closes the older session with T9 instead of T12.
    private void ApplyToOnline(List<Account> before, string? passwordSetKey = null)
    {
        var previous = new Dictionary<string, Account>(StringComparer.Ordinal);
        foreach (var account in before) previous[account.Key] = account;

        foreach (var player in server.playerManager.Players.ToList())
        {
            var identity = player.Identity;
            if (identity is not { Verified: true }) continue;

            var account = Find(identity.Key);
            if (account == null)
            {
                Kick(player, identity.Name, AccountTexts.Removed, "account removed");
            }
            else if (account.Banned)
            {
                Kick(player, account.Name, AccountTexts.BannedWithReason(account.BanReason), "banned");
            }
            else if (account.Hash == null
                     || (account.Key != passwordSetKey && previous.TryGetValue(account.Key, out var old)
                         && !string.Equals(old.Hash, account.Hash, StringComparison.Ordinal)))
            {
                Kick(player, account.Name, AccountTexts.LoginReset, "password reset");
            }
            else
            {
                identity.Admin = account.Admin;
            }
        }
    }

    private static void Kick(ServerPlayer player, string name, string text, string why)
    {
        player.Disconnect(text);
        ServerLog.Log($"Disconnected {name}: {why}.");
    }
}
