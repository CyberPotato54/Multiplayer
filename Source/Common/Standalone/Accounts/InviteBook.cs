using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Multiplayer.Common;

public interface IInviteBook
{
    /// <summary>The verifier of the live invite for key, or null. The caller also checks that the account has no password.</summary>
    ScramVerifier? FindLive(string key);

    /// <summary>True while the invite for key is live and its verifier is the one given.</summary>
    bool IsLive(string key, ScramVerifier verifier);

    /// <summary>Removes the invite for key (single use). Never throws.</summary>
    void Consume(string key);
}

/// <summary>
/// Optional side of a book: the login gate tells it which name's invite the round in hand has just proved, so that the
/// use of the invite is logged as "used" only by that round (and as "dropped" when the name got its first password
/// another way). The mark is set around the write of the password and cleared after it.
/// </summary>
public interface IInviteProofMark
{
    void MarkProved(string? key);
}

public enum InviteStatus { Created, Replaced, Full, NotUsable, NotSaved, BadKey }

/// <summary>The result of a cancel. MemoryOnly: the invite is dead in memory but invites.toml could not be written.</summary>
public enum InviteCancel { Cancelled, NoInvite, MemoryOnly, FileInvalid }

/// <summary>
/// The live invites of the standalone server, held in memory and kept in invites.toml. An invite is a one-time server
/// password for one name: the book stores its verifier only and never the code. The file is written before the memory
/// changes when an invite is made. An invalid file turns invites off and is never overwritten. An invite that leaves the
/// book is dead at once; when the file cannot be written the book stays dirty and writes it again as soon as it can.
/// </summary>
public sealed class InviteBook : IInviteBook, IInviteProofMark
{
    public const int DefaultHours = 24, MaxHours = 168, RetrySeconds = 30;

    private readonly object gate = new();
    private readonly MultiplayerServer server;
    private readonly ICredentialHasher hasher;
    private readonly Func<string, Account?>? findAccount;
    private readonly Func<bool>? accountsReady;
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private bool read;
    private bool dirty;
    private DateTime nextRetry;
    private string? provedKey;
    private bool problemLogged;

    private sealed class Entry
    {
        public Entry(InviteFile.Invite invite, ScramVerifier verifier)
        {
            Invite = invite;
            Verifier = verifier;
        }

        public InviteFile.Invite Invite { get; }
        public ScramVerifier Verifier { get; }
    }

    /// <summary>
    /// Reads the time through the server (a seam the tests set) and raises events on it, as AccountRegistry does.
    /// <paramref name="findAccount"/> and <paramref name="accountsReady"/> let the book drop an invite whose account is
    /// missing, banned or has a password; without them it keeps every entry.
    /// </summary>
    public InviteBook(MultiplayerServer server, string dataDir, ICredentialHasher hasher,
        Func<string, Account?>? findAccount = null, Func<bool>? accountsReady = null)
    {
        this.server = server;
        this.hasher = hasher;
        this.findAccount = findAccount;
        this.accountsReady = accountsReady;
        FilePath = Path.Combine(dataDir, InviteFile.FileName);
    }

    public string FilePath { get; }

    /// <summary>
    /// False until LoadAtStart has read a valid or missing file, and again while the file is invalid. A book that has not
    /// read the file never writes it: every entry point reads it first.
    /// </summary>
    public bool Usable { get; private set; }

    /// <summary>True once LoadAtStart has run, whatever it found.</summary>
    public bool WasRead
    {
        get { lock (gate) return read; }
    }

    /// <summary>True while a change to the book has not reached invites.toml.</summary>
    public bool Dirty
    {
        get { lock (gate) return dirty; }
    }

    /// <summary>
    /// What the last read of invites.toml found wrong, or null when it was valid or missing. It names the file, a line and
    /// the problem kind, never a value. The first read that fails is logged once; a valid read allows a new log line.
    /// </summary>
    public SettingsProblem? ReadProblem { get; private set; }

    /// <summary>The exception type of the last failed write, or null. Never a message.</summary>
    public string? SaveFailure { get; private set; }

    /// <summary>Live invites.</summary>
    public int Count
    {
        get
        {
            lock (gate)
            {
                Enter();
                var now = Now();
                return entries.Values.Count(e => e.Invite.Expires > now);
            }
        }
    }

    /// <summary>Reads the file. A missing file is an empty book. A problem turns invites off and leaves the file alone.</summary>
    public SettingsProblem? LoadAtStart()
    {
        lock (gate)
        {
            var problem = ReadFile();
            ReadProblem = problem;
            if (problem == null)
            {
                problemLogged = false;
            }
            else if (!problemLogged)
            {
                problemLogged = true;
                ServerLog.Error($"invites.toml is invalid: {problem.Render()}. Invites are off until it is fixed.");
            }

            return problem;
        }
    }

    private SettingsProblem? ReadFile()
    {
        read = true;
        entries.Clear();
        List<InviteFile.Invite> invites;
        SettingsProblem? problem;
        try
        {
            if (!File.Exists(FilePath))
            {
                Usable = true;
                return null;
            }

            var text = Encoding.UTF8.GetString(File.ReadAllBytes(FilePath));
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            problem = InviteFile.Parse(text, out invites);
        }
        catch (Exception)
        {
            Usable = false;
            return new SettingsProblem(InviteFile.FileName, null, null, null, SettingsProblemKind.Unreadable);
        }

        if (problem != null)
        {
            Usable = false;
            return problem;
        }

        foreach (var invite in invites)
            if (ScramVerifier.TryParse(invite.Verifier, out var verifier))
                entries[invite.Key] = new Entry(invite, verifier!);
        Usable = true;
        dirty = false;
        PruneCore();
        return null;
    }

    /// <summary>Drops every invite whose account is missing, banned or has a password. Does nothing before the first read.</summary>
    public void Prune()
    {
        lock (gate)
        {
            if (read) PruneCore();
        }
    }

    /// <summary>Called every second by the registry: writes the file again when an earlier write failed.</summary>
    public void OnSecond()
    {
        if (!dirty) return;
        lock (gate) TryClean(false);
    }

    /// <summary>The live invite's expiry, or null.</summary>
    public DateTime? ExpiresOf(string key)
    {
        lock (gate)
        {
            Enter();
            return LiveEntry(key)?.Invite.Expires;
        }
    }

    /// <summary>
    /// Whether a Create for key would be refused for a reason that is known before anything is made: BadKey, NotUsable
    /// (the file is invalid; it is read again once) or Full. Otherwise Created. It changes nothing.
    /// </summary>
    public InviteStatus Precheck(string key)
    {
        lock (gate)
        {
            if (!AccountFile.KeyPattern.IsMatch(key)) return InviteStatus.BadKey;
            if (!read || !Usable) LoadAtStart();
            if (!Usable) return InviteStatus.NotUsable;
            TryClean(true);
            var now = Now();
            return entries.Values.Count(e => e.Invite.Expires > now && e.Invite.Key != key) >= InviteFile.MaxEntries
                ? InviteStatus.Full
                : InviteStatus.Created;
        }
    }

    /// <summary>
    /// Makes an invite for key and returns its code in <paramref name="code"/>, which only the caller holds. The file is
    /// written before the memory changes. The hours are the command's to check; the book refuses a value outside 1 to 168.
    /// A key that is no account key is refused and never written.
    /// </summary>
    public InviteStatus Create(string key, string name, int hours, string source, out string code, out DateTime expires)
    {
        code = "";
        expires = default;
        if (hours < 1 || hours > MaxHours) throw new ArgumentOutOfRangeException(nameof(hours));
        if (!AccountFile.KeyPattern.IsMatch(key)) return InviteStatus.BadKey;

        lock (gate)
        {
            if (!read || !Usable) LoadAtStart();
            if (!Usable) return InviteStatus.NotUsable;

            var now = Now();
            var replaced = LiveEntry(key) != null;
            var next = entries.Values.Where(e => e.Invite.Expires > now && e.Invite.Key != key).ToList();
            if (next.Count >= InviteFile.MaxEntries) return InviteStatus.Full;

            var fresh = InviteCode.New();
            var salt = ScramVerifier.NewSalt();
            var verifier = ScramVerifier.Create(hasher, fresh, salt, PasswordHash.MinIterations);
            var invite = new InviteFile.Invite(key, name, now, now.AddHours(hours), verifier.Format());
            next.Add(new Entry(invite, verifier));

            try
            {
                Save(next);
            }
            catch (Exception e)
            {
                SaveFailure = e.GetType().Name;
                ServerLog.Error($"Could not save invites.toml ({e.GetType().Name}). No invite was made.");
                return InviteStatus.NotSaved;
            }

            entries.Clear();
            foreach (var entry in next) entries[entry.Invite.Key] = entry;
            // The file now holds exactly the memory, so an earlier failed write is made good too.
            dirty = false;
            SaveFailure = null;

            ServerLog.Log($"Invite made for {name}, valid {hours} hours, by {source}.");
            server.events.Raise("account.invited", $"Invite made for {name}.", name);
            code = fresh;
            expires = invite.Expires;
            return replaced ? InviteStatus.Replaced : InviteStatus.Created;
        }
    }

    /// <summary>
    /// Ends the live invite for key. The invite is dead in memory in every case; MemoryOnly means that invites.toml could
    /// not be written, so a restart would bring it back until the book has written the file (see SaveFailure).
    /// </summary>
    public InviteCancel Cancel(string key, string name, string source)
    {
        lock (gate)
        {
            Enter(true);
            // An invalid or unreadable file is not "no invite": the file is read once more, and when it still fails the
            // caller says so. Nothing is written then.
            if (!Usable) LoadAtStart();
            if (!Usable) return InviteCancel.FileInvalid;
            if (LiveEntry(key) == null) return InviteCancel.NoInvite;
            var saved = Drop(key);
            ServerLog.Log($"Invite cancelled for {name}, by {source}.");
            return saved ? InviteCancel.Cancelled : InviteCancel.MemoryOnly;
        }
    }

    /// <summary>An account was removed, reset or banned: the invite goes without a log line or an event.</summary>
    public void Remove(string key)
    {
        lock (gate)
        {
            Enter(true);
            if (!entries.ContainsKey(key)) return;
            Drop(key);
        }
    }

    public ScramVerifier? FindLive(string key)
    {
        lock (gate)
        {
            Enter();
            return LiveEntry(key)?.Verifier;
        }
    }

    public bool IsLive(string key, ScramVerifier verifier)
    {
        lock (gate)
        {
            Enter();
            var entry = LiveEntry(key);
            return entry != null && verifier != null
                && string.Equals(entry.Verifier.Format(), verifier.Format(), StringComparison.Ordinal);
        }
    }

    /// <inheritdoc />
    public void MarkProved(string? key)
    {
        lock (gate) provedKey = key;
    }

    /// <summary>Single use. The entry leaves the memory first, so the invite is dead whatever the write does.</summary>
    public void Consume(string key) => ConsumeCore(key, true);

    /// <summary>
    /// Called when the name has a password now, by whatever path (the registry's SetPassword). The invite is logged as
    /// used when the login round that stores the password proved it (MarkProved), and as dropped when the name got its
    /// first password another way.
    /// </summary>
    public void ConsumeByPassword(string key)
    {
        bool proved;
        lock (gate) proved = string.Equals(provedKey, key, StringComparison.Ordinal);
        ConsumeCore(key, proved);
    }

    private void ConsumeCore(string key, bool used)
    {
        try
        {
            lock (gate)
            {
                Enter(true);
                if (!entries.TryGetValue(key, out var entry)) return;
                var name = entry.Invite.Name;
                Drop(key);
                if (used)
                {
                    ServerLog.Log($"Invite used: {name}.");
                    server.events.Raise("account.invite_used", $"Invite used: {name}.", name);
                }
                else
                {
                    ServerLog.Log($"Invite dropped: {name} has a password now.");
                    server.events.Raise("account.invite_dropped", $"Invite dropped: {name} has a password now.", name);
                }
            }
        }
        catch (Exception e)
        {
            // The account has a password by now, so the invite is dead anyway. Nothing here may stop the login.
            try { ServerLog.Error($"Could not finish using an invite ({e.GetType().Name})."); } catch (Exception) { }
        }
    }

    public override string ToString() => "InviteBook(" + Count.ToString(CultureInfo.InvariantCulture) + ")";

    // Every entry point that answers about the book or changes it starts here: the file is read once, and a write that
    // failed earlier is tried again. The entry points that only ask try at most every RetrySeconds; the ones that change
    // the book (force) try every time.
    private void Enter(bool force = false)
    {
        if (!read) LoadAtStart();
        TryClean(force);
    }

    private DateTime Now()
    {
        var now = server.UtcNow();
        if (now.Kind == DateTimeKind.Local) now = now.ToUniversalTime();
        // The file keeps whole seconds, so memory does too.
        return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
    }

    private Entry? LiveEntry(string key) =>
        entries.TryGetValue(key, out var entry) && Now() < entry.Invite.Expires ? entry : null;

    // Removes the entry from memory, then rewrites the file with the live entries. An invalid file is left alone. False
    // when the file could not be written: the book is dirty then and tries again.
    private bool Drop(string key)
    {
        entries.Remove(key);
        return Persist(true);
    }

    private bool Persist(bool log)
    {
        if (!Usable) return true;
        try
        {
            var now = Now();
            Save(entries.Values.Where(e => e.Invite.Expires > now).ToList());
            dirty = false;
            SaveFailure = null;
            return true;
        }
        catch (Exception e)
        {
            dirty = true;
            SaveFailure = e.GetType().Name;
            nextRetry = Now().AddSeconds(RetrySeconds);
            if (log) ServerLog.Error($"Could not save invites.toml ({e.GetType().Name}). The invite is already void.");
            return false;
        }
    }

    // Tries the write again when an earlier one failed. A failure is silent: the line was logged when it first failed.
    private void TryClean(bool force)
    {
        if (!dirty || !Usable) return;
        if (!force && Now() < nextRetry) return;
        if (Persist(false)) ServerLog.Log("invites.toml was written again after an earlier failure.");
    }

    private void PruneCore()
    {
        if (findAccount == null || accountsReady == null || !accountsReady() || !Usable) return;
        var stale = entries.Values
            .Where(e => findAccount(e.Invite.Key) is not { Banned: false, Hash: null })
            .Select(e => e.Invite.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (stale.Count == 0) return;

        foreach (var key in stale) entries.Remove(key);
        ServerLog.Log($"Dropped {stale.Count} invites whose account is missing, banned or has a password: {string.Join(", ", stale)}.");
        Persist(true);
    }

    private void Save(List<Entry> live) =>
        AtomicFile.WriteText(FilePath, InviteFile.Serialize(live.Select(e => e.Invite).ToList()), durable: true,
            secret: true);
}
