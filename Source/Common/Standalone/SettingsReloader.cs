using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Multiplayer.Common;

/// <summary>The outcome of one reload. Reply is the first line the source sees, Notes the lines after it.</summary>
public sealed record ReloadResult(bool Ok, string Reply, IReadOnlyList<string> Notes);

/// <summary>
/// The one reload path of settings.toml and players.toml, reached by the reload command and by SIGHUP. A reload that
/// finds a problem changes nothing.
/// </summary>
public sealed class SettingsReloader
{
    public static readonly string[] LiveKeys =
    {
        "maxPlayers", "hasPassword", "password", "passwordVerifier", "pauseOnJoin", "pauseOnDesync", "autoJoinPoint",
        "standaloneDesyncCheck", "allowUnsafeActions", "preset"
    };

    public static readonly string[] RestartKeys =
    {
        "directAddress", "lanAddress", "direct", "lan", "steam", "arbiter", "autosaveInterval", "autosaveUnit",
        "syncConfigs", "devModeScope"
    };

    public static readonly string[] WorldKeys =
    {
        "gameName", "asyncTime", "multifaction", "debugMode", "desyncTraces", "pauseOnLetter", "timeControl",
        "colonyDifficulty"
    };

    private const string SettingsName = "settings.toml";
    private const string OffWarning = "Accounts are off: every name is open to anyone with the server password.";
    private const string NotStart = " The server will not start with this file.";

    private readonly MultiplayerServer server;
    private readonly string dataDir;
    private readonly ICredentialHasher hasher;

    /// <summary>The flat keys as settings.toml had them when the reloader was made.</summary>
    public ServerSettings AtStart { get; }

    public SettingsReloader(MultiplayerServer server, string dataDir, ICredentialHasher hasher)
    {
        this.server = server;
        this.dataDir = dataDir;
        this.hasher = hasher;

        ServerSettings? flat = null;
        try
        {
            var read = SettingsFile.Read(ReadText(), SettingsName);
            if (read.Problem == null) flat = read.Flat;
        }
        catch (Exception)
        {
            // Missing, unreadable or invalid: the server's own settings stand in.
        }

        AtStart = flat ?? CopyOf(server.settings);
    }

    private string SettingsPath => Path.Combine(dataDir, SettingsName);

    private string ReadText()
    {
        var text = File.ReadAllText(SettingsPath);
        return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
    }

    private static ServerSettings CopyOf(ServerSettings source)
    {
        var copy = new ServerSettings();
        foreach (var field in typeof(ServerSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            field.SetValue(copy, field.GetValue(source));
        return copy;
    }

    private static FieldInfo Field(string name) => typeof(ServerSettings).GetField(name)!;

    public ReloadResult Reload(string sourceName)
    {
        // 1. Read both files. Nothing is applied before every check has passed.
        if (!TryReadSettings(sourceName, out var read, out var settingsProblem)) return Fail(sourceName, settingsProblem);

        var identity = read.Tables.Identity;
        if (identity.CheckAgainst(read.Flat) is { } tooLong) return Fail(sourceName, tooLong);
        if (PlaceholderPassword.IsUsedBy(read.Flat)) return Fail(sourceName, PlaceholderPassword.Problem);
        if (ServerPasswordSetting.Check(read.Flat) is { } passwordProblem) return Fail(sourceName, passwordProblem);
        // The server loads its login secret at start, before the reloader exists. Without it the reload changes
        // nothing: a secret made here would give other fake salts after a restart than the real ones keep.
        if (server.loginSecret is not { } secret) return FailWithoutSecret(sourceName);

        AccountRegistry? registry = null;
        AccountFileRead? accountsRead = null;
        var passwordsOnDisk = 0;
        if (identity.Accounts)
        {
            // A registry made here applies the file as read: a reload converts no old hash, and the gate reads one
            // through ScramVerifier.TryFromStored.
            registry = server.accounts ?? new AccountRegistry(server, dataDir, secret);
            accountsRead = registry.ReadFile();
            if (accountsRead.ExceptionType != null) LogException(sourceName, AccountFile.FileName, accountsRead.ExceptionType);
            if (accountsRead.Problem != null) return Fail(sourceName, accountsRead.Problem);
        }
        else
        {
            passwordsOnDisk = AccountRegistry.CountPasswordsOnDisk(dataDir);
            if (passwordsOnDisk > 0 && !identity.TablePresent)
                return Fail(sourceName,
                    new SettingsProblem(SettingsName, null, "identity", null, SettingsProblemKind.MissingTable));
        }

        // 3. Apply.
        var unsafeBefore = server.settings.allowUnsafeActions;
        var passwordBefore = server.settings.password;
        // Only the plain password key needs a derivation here; a verifier is parsed.
        var verifier = ServerPasswordSetting.Resolve(read.Flat, secret, hasher);
        foreach (var key in LiveKeys)
        {
            var field = Field(key);
            field.SetValue(server.settings, field.GetValue(read.Flat));
        }

        server.serverVerifier = verifier;
        server.standaloneSettings = read.Tables;

        if (server.settings.allowUnsafeActions != unsafeBefore && !server.BootstrapMode &&
            server.worldData.savedGame != null)
        {
            server.playerManager.SendUnsafeActionsCommand();
            ServerLog.Log(
                $"Reload: allowUnsafeActions is now {(server.settings.allowUnsafeActions ? "on" : "off")} for every player.");
        }

        if (identity.Accounts)
        {
            registry!.Apply(accountsRead!);
            server.accounts = registry;
        }
        else if (server.accounts != null)
        {
            server.accounts = null;
            foreach (var player in server.playerManager.Players.ToList())
            {
                var current = player.Identity;
                if (current != null && (current.Verified || current.Admin))
                    player.Identity = new PlayerIdentity(current.Name, verified: false, admin: false);
            }
        }

        ApplyFactionMemory(identity);
        server.modPin?.AfterReload();
        server.modPin?.LogNeedsAccounts();
        server.plannedMods?.Load();
        server.factionMemory?.WarnIfOwnedWithoutMembers();

        // 4. Report.
        var count = server.accounts?.Count ?? 0;
        ServerLog.Log($"Reload by {sourceName}: settings.toml and players.toml applied, {count} accounts.");
        var notes = new List<string>();
        if (!identity.Accounts && passwordsOnDisk > 0)
        {
            ServerLog.Error($"Accounts are off, but players.toml holds {passwordsOnDisk} passwords. Every name is open to anyone with the server password.");
            server.events.Raise("accounts.off_with_passwords", "Accounts are off while players.toml holds passwords.");
            notes.Add(OffWarning);
        }

        if (identity.OwnedWithoutAccounts)
            ServerLog.Log("Warning: factions = \"Owned\" with accounts off. A colony follows the name that is typed at the join, and anyone with the server password can type any name.");

        if (server.settings.password != passwordBefore)
            foreach (var line in ServerPasswordSetting.StartLines(server.settings))
            {
                notes.Add(line);
                ServerLog.Log(line);
            }

        if (!identity.Accounts && ServerPasswordSetting.HasNoKey(server.settings))
        {
            notes.Add(ServerPasswordSetting.NoKeyLine);
            ServerLog.Error(ServerPasswordSetting.NoKeyLine);
        }

        foreach (var key in RestartKeys)
            if (Differs(key, read.Flat))
            {
                var note = $"{key} changed in settings.toml and needs a restart.";
                notes.Add(note);
                ServerLog.Log("Reload: " + note);
            }

        foreach (var key in WorldKeys)
            if (Differs(key, read.Flat))
            {
                var note = $"{key} changed in settings.toml. A restart applies it to the server's checks only; the value saved in the world does not change.";
                notes.Add(note);
                ServerLog.Log("Reload: " + note);
            }

        // autosaveInterval is a restart key: the clients keep the value of the start until the next restart.
        if (read.Tables.History.AutosaveWarning(server.settings.autosaveInterval) is { } autosaveWarning)
        {
            notes.Add(autosaveWarning);
            ServerLog.Log("Reload: " + autosaveWarning);
        }

        server.events.Raise("settings.reloaded", "Settings were reloaded.");
        return new ReloadResult(true, $"Reloaded settings.toml and players.toml: {count} accounts.", notes);
    }

    private bool Differs(string key, ServerSettings flat)
    {
        var field = Field(key);
        return !Equals(field.GetValue(flat), field.GetValue(AtStart));
    }

    private void ApplyFactionMemory(IdentitySettings identity)
    {
        var mode = identity.Factions;
        var persistence = server.persistence;
        var detach = mode == FactionMemoryMode.Off || !server.settings.multifaction || server.BootstrapMode
                     || persistence == null;
        if (detach)
        {
            if (server.factionMemory != null)
            {
                server.factionMemory.Flush();
                server.factionMemory = null;
            }

            return;
        }

        if (server.factionMemory == null)
        {
            var memory = new FactionMemory(server, persistence!.SavedDir, mode);
            memory.Load(server.gameTimer);
            server.factionMemory = memory;
        }
        else
        {
            server.factionMemory.Mode = mode;
        }
    }

    /// <summary>Reads and parses settings.toml. Returns false with the problem, or true with read set.</summary>
    private bool TryReadSettings(string sourceName, [NotNullWhen(true)] out SettingsRead? read,
        [NotNullWhen(false)] out SettingsProblem? problem)
    {
        read = null;
        problem = null;
        string text;
        try
        {
            text = ReadText();
        }
        catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException)
        {
            problem = new SettingsProblem(SettingsName, null, null, null, SettingsProblemKind.FileNotFound);
            return false;
        }
        catch (Exception e)
        {
            LogException(sourceName, SettingsName, e.GetType().Name);
            problem = new SettingsProblem(SettingsName, null, null, null, SettingsProblemKind.Unreadable);
            return false;
        }

        try
        {
            read = SettingsFile.Read(text, SettingsName);
        }
        catch (Exception e)
        {
            LogException(sourceName, SettingsName, e.GetType().Name);
            problem = new SettingsProblem(SettingsName, null, null, null, SettingsProblemKind.Unreadable);
            return false;
        }

        if (read.Problem != null)
        {
            problem = read.Problem;
            read = null;
            return false;
        }

        return true;
    }

    private static void LogException(string sourceName, string file, string typeName) =>
        ServerLog.Error($"Reload by {sourceName}: {typeName} while reading {file}.");

    private ReloadResult FailWithoutSecret(string sourceName)
    {
        const string reason = "the server has no login secret";
        ServerLog.Error($"Reload by {sourceName} failed: {reason}. Nothing was changed.");
        server.events.Raise("settings.reload_failed", "A settings reload failed.");
        return new ReloadResult(false, $"Reload failed: {reason}. Nothing was changed.", Array.Empty<string>());
    }

    private ReloadResult Fail(string sourceName, SettingsProblem problem)
    {
        var tail = problem.File == AccountFile.FileName && problem.Kind != SettingsProblemKind.FileNotFound
            ? NotStart
            : "";
        var rendered = problem.Render();
        ServerLog.Error($"Reload by {sourceName} failed: {rendered}. Nothing was changed.{tail}");
        server.events.Raise("settings.reload_failed", "A settings reload failed.");
        return new ReloadResult(false, $"Reload failed: {rendered}. Nothing was changed.{tail}", Array.Empty<string>());
    }
}
