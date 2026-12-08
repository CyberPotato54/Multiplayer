using System.Runtime.InteropServices;
using Multiplayer.Common;
using Multiplayer.Server.Accounts;

namespace Multiplayer.Server.Modules;

/// <summary>The identity module. AfterLoad attaches the account registry when the settings turn accounts on.</summary>
public static class IdentityModule
{
    private static PosixSignalRegistration? sighup;

    public static void BeforeLoad(ServerHost host) { }

    public static void AfterLoad(ServerHost host)
    {
        var server = host.Server;
        server.loginSecret = LoginSecret.LoadOrCreate(host.DataDir);
        if (ServerPasswordSetting.Check(server.settings) is { } passwordProblem)
            throw new ServerStartException($"settings.toml is invalid: {passwordProblem.Render()}. The server does not start with a bad settings file.");
        server.serverVerifier = ServerPasswordSetting.Resolve(server.settings, server.loginSecret, NativePbkdf2Hasher.Instance);
        foreach (var line in ServerPasswordSetting.StartLines(server.settings)) ServerLog.Log(line);
        var identity = server.standaloneSettings.Identity;
        if (!identity.Accounts && ServerPasswordSetting.HasNoKey(server.settings))
            ServerLog.Error(ServerPasswordSetting.NoKeyLine);
        if (identity.CheckAgainst(server.settings) is { } settingsProblem)
            throw new ServerStartException($"settings.toml is invalid: {settingsProblem.Render()}. The server does not start with a bad settings file.");

        if (identity.Accounts)
        {
            // LoadAtStart converts the old password hashes before the listener opens.
            var registry = new AccountRegistry(server, host.DataDir, server.loginSecret);
            if (registry.LoadAtStart() is { } problem)
                throw new ServerStartException($"players.toml is invalid: {problem.Render()}. The server does not start with a bad account file.");
            server.accounts = registry;
            registry.LogStatus();
        }
        else
        {
            ServerLog.Log("Accounts: off.");
            var passwords = AccountRegistry.CountPasswordsOnDisk(host.DataDir);   // 0 when the file is missing, invalid or unreadable
            if (passwords > 0 && !identity.TablePresent)
                throw new ServerStartException("settings.toml is invalid: settings.toml, identity: missing table. The server does not start with a bad settings file.");
            if (passwords > 0)
            {
                ServerLog.Error($"Accounts are off, but players.toml holds {passwords} passwords. Every name is open to anyone with the server password.");
                server.events.Raise("accounts.off_with_passwords", "Accounts are off while players.toml holds passwords.");
            }

            if (identity.OwnedWithoutAccounts)
                ServerLog.Log("Warning: factions = \"Owned\" with accounts off. A colony follows the name that is typed at the join, and anyone with the server password can type any name.");
        }

        if (!server.BootstrapMode)
        {
            var mode = identity.Factions;
            var active = mode != FactionMemoryMode.Off && server.settings.multifaction;
            if (mode == FactionMemoryMode.Off) ServerLog.Log("Faction memory: off.");
            else if (!server.settings.multifaction) ServerLog.Log("Faction memory: off, because multifaction is off.");
            // With the memory off the file is still cut when a start set commands aside: a host who turns it on later
            // must not find colonies that no longer exist.
            if (server.persistence is { } persistence && (active || persistence.SetAsideFromTick != null))
            {
                var memory = new FactionMemory(server, persistence.SavedDir, mode);
                memory.Load(server.startingTimer, persistence.SetAsideFromTick,
                    id => StandalonePersistence.ColonyMadeBySetAside(server, id), persistence.SetAsideToTick);
                persistence.NoteTableCut("factions", memory.CutIntact);
                persistence.NoteDroppedColonies(memory.DroppedByLoad);
                if (active)
                {
                    server.factionMemory = memory;
                    memory.LogStartStatus();
                }
            }
        }

        server.EverySecond += () => server.accounts?.OnSecond();
        server.EverySecond += () => server.factionMemory?.OnSecond();
        server.settingsReloader = new SettingsReloader(server, host.DataDir, NativePbkdf2Hasher.Instance);
    }

    public static void Started(ServerHost host)
    {
        if (!OperatingSystem.IsWindows())
            sighup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, context =>
            {
                context.Cancel = true;   // without it the runtime ends the process outside the container
                host.Server.Enqueue(() => host.Server.settingsReloader?.Reload("signal"));
            });
    }

    public static void Stopped(ServerHost host)
    {
        sighup?.Dispose();
        sighup = null;
        host.Server.factionMemory?.Flush();
    }
}
