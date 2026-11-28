using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using Multiplayer.Common;
using Multiplayer.Common.Util;
using Multiplayer.Server.Modules;

// A command line client mode (a control or health call) runs and exits before the server touches its data directory.
if (OpsModule.TryRunClient(args)) return;

// The folder's game line, read only: a folder this server refuses gets no probe file of the check below. A missing or
// unreadable folder passes here and is the check's to report.
var lineRefusal = ServerDataLine.CheckBeforeUse(ServerDataDir.Value, args);
if (lineRefusal != null)
{
    ServerLog.Error(lineRefusal);
    Environment.ExitCode = 1;
    return;
}

// Creates the data directory when it is missing, and stops here with one clear line when the server's user cannot use
// it (for example files left owned by root after the image moved to a non-root user).
var dataDirError = ServerDataDirCheck.Check(ServerDataDir.Value, ServerDataDirCheck.ProcessUser());
if (dataDirError != null)
{
    ServerLog.Error(dataDirError);
    Environment.ExitCode = 1;
    return;
}
// The folder's game line: a new folder is marked for this line, and a folder of the 1.7 line stops the start. An
// unmarked folder with a server's state is a 1.6 folder. This server carries nothing, so the carry options are ignored.
var lineError = ServerDataLine.Prepare(ServerDataDir.Value, args);
if (lineError != null)
{
    ServerLog.Error(lineError);
    Environment.ExitCode = 1;
    return;
}
Directory.SetCurrentDirectory(ServerDataDir.Value);

const string settingsFile = "settings.toml";
const string saveFile = "save.zip";

var settings = new ServerSettings
{
    direct = true,
    lan = false
};
var tables = StandaloneSettings.Default;
MultiplayerServer server = null!;
ServerHost host = null!;
var bootstrap = false;

var settingsPresent = File.Exists(settingsFile);
if (!settingsPresent && ServerRequireSettings.IsEnabled(Environment.GetEnvironmentVariable(ServerRequireSettings.EnvVar)))
{
    ServerLog.Error($"'{settingsFile}' is required because {ServerRequireSettings.EnvVar} is set, but it was not found in the data directory ({ServerDataDir.Value}). " +
                    "The server will not start in open bootstrap mode.");
    Environment.ExitCode = 1;
    return;
}

try
{
    if (settingsPresent)
    {
        string text;
        try
        {
            text = File.ReadAllText(settingsFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ServerStartException(
                $"Could not read '{settingsFile}': " +
                $"{new SettingsProblem(settingsFile, null, null, null, SettingsProblemKind.Unreadable).Render()}.");
        }

        SettingsRead read;
        try
        {
            read = SettingsFile.Read(text, settingsFile);
        }
        catch (Exception e) when (e is not ServerStartException)
        {
            // The LAN step can throw a SocketException. Log the type only: an exception message may carry a value.
            throw new ServerStartException(
                $"Could not read '{settingsFile}': " +
                $"{new SettingsProblem(settingsFile, null, null, null, SettingsProblemKind.Unreadable).Render()} " +
                $"({e.GetType().Name}).");
        }
        if (read.Problem != null)
            throw new ServerStartException($"Could not read '{settingsFile}': {read.Problem.Render()}.");

        settings = read.Flat;
        tables = read.Tables;
    }
    else
        ServerLog.Log($"Bootstrap mode: '{settingsFile}' not found. Waiting for a client to upload it.");

    if (PlaceholderPassword.IsUsedBy(settings))
        throw new ServerStartException(PlaceholderPassword.StartRefusal);

    ServerLog.detailEnabled = settings.debugMode;
    ServerLog.verboseEnabled = settings.debugMode;

    if (settings.steam) ServerLog.Error("Steam is not supported in standalone server.");
    if (settings.arbiter) ServerLog.Error("Arbiter is not supported in standalone server.");

    server = MultiplayerServer.instance = new MultiplayerServer(settings)
    {
        running = true,
        IsStandaloneServer = true,
    };
    server.standaloneSettings = tables;
    EventLogSink.Attach(server.events);
    if (!OperatingSystem.IsWindows()) AtomicFile.RestrictToOwner = ServerFileMode.RestrictToOwner;
    host = new ServerHost(server, ServerDataDir.Value, args);

    var persistence = new StandalonePersistence(ServerDataDir.Value);
    server.persistence = persistence;

    // Cleanup leftover temp files from any previous interrupted writes
    persistence.CleanupTempFiles();

    ServerModules.Run(ServerPhase.BeforeLoad, host);

    var consoleSource = new ConsoleSource();

    bootstrap = !settingsPresent;

    if (!bootstrap && persistence.HasValidState())
    {
        // Prefer loading from the Saved/ directory (structured persistence)
        // An InconsistentSavedException is a ServerStartException: the catch below logs it and stops the start.
        var info = persistence.LoadInto(server);
        if (info != null)
        {
            server.settings.gameName = info.name;
            server.worldData.hostFactionId = info.playerFaction;
            var spectatorFaction = info.spectatorFaction;
            if (server.settings.multifaction && spectatorFaction == 0)
                ServerLog.Error("Multifaction is enabled but the save doesn't contain spectator faction id.");
            server.worldData.spectatorFactionId = spectatorFaction;
        }
        ServerLog.Log("Loaded state from Saved/ directory.");
    }
    else if (!bootstrap && File.Exists(saveFile))
    {
        // Seed the Saved/ directory from save.zip, then load from it
        ServerLog.Log($"Seeding Saved/ directory from {saveFile}...");
        persistence.SeedFromSaveZip(saveFile);
        var info = persistence.LoadInto(server);
        if (info != null)
        {
            server.settings.gameName = info.name;
            server.worldData.hostFactionId = info.playerFaction;
            var spectatorFaction = info.spectatorFaction;
            if (server.settings.multifaction && spectatorFaction == 0)
                ServerLog.Error("Multifaction is enabled but the save doesn't contain spectator faction id.");
            server.worldData.spectatorFactionId = spectatorFaction;
        }
    }
    else
    {
        bootstrap = true;
        ServerLog.Log($"Bootstrap mode: neither Saved/ directory nor '{saveFile}' found.");
        ServerLog.Log("Waiting for a client to upload world data.");
    }

    server.BootstrapMode = bootstrap;

    ServerModules.Run(ServerPhase.AfterLoad, host);

    if (settings.direct) {
        var badEndpoint = settings.TryParseEndpoints(out var endpoints);
        if (badEndpoint != null)
        {
            ServerLog.Error($"Failed to parse endpoint: {badEndpoint}");
            return;
        }

        if (!LiteNetManager.Create(server, endpoints, out var liteNet))
        {
            ServerLog.Error("Failed to start net manager");
            return;
        }
        server.netManagers.Add(liteNet);
    }

    if (settings.lan)
    {
        if (!IPAddress.TryParse(settings.lanAddress, out var ipAddr))
        {
            ServerLog.Error($"Failed to parse lan address: {settings.lanAddress}");
            return;
        }

        var lan = LiteNetLanManager.Create(server, ipAddr);
        if (lan == null)
        {
            ServerLog.Error("Failed to start lan manager");
            return;
        }
        server.netManagers.Add(lan);
    }

    // `docker stop` sends SIGTERM. Leave through the normal stop path so players are disconnected
    // cleanly instead of timing out when the runtime exits.
    using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
        context.Cancel = true;
        server.running = false;
    });

    var serverThread = server.StartServer();

    // Console.KeyAvailable throws when stdin is not a console (a container without a TTY, a pipe).
    // ReadLine works for both; it runs on a background thread so a blocked read never delays shutdown.
    new Thread(() =>
    {
        while (server.running && Console.ReadLine() is { } cmd)
            server.Enqueue(() => server.HandleChatCommand(consoleSource, cmd));
    }) { IsBackground = true, Name = "Console input" }.Start();

    // A throw here would leave the foreground server thread running, so a module failure in these two phases is
    // logged (type and stack trace, never the message) and the server keeps running.
    RunLate(ServerPhase.Started);
    server.Enqueue(() =>
    {
        if (server.readySignal is { } ready) ready.RaiseStarted();
        else server.events.Raise("server.started", ReadySignal.StartedText(false));
    });

    serverThread.Join();

    RunLate(ServerPhase.Stopped);
}
catch (ServerStartException e)
{
    ServerLog.Error(e.Message);
    Environment.ExitCode = 1;
    return;
}

void RunLate(ServerPhase phase)
{
    try
    {
        ServerModules.Run(phase, host);
    }
    catch (Exception e)
    {
        ServerLog.Error($"A module failed in the {phase} phase: {e.GetType().FullName}{Environment.NewLine}{e.StackTrace}");
    }
}

class ConsoleSource : IChatSource
{
    public void SendMsg(string msg)
    {
        ServerLog.Log(msg);
    }

    public void SendRawMsg(string msg)
    {
        SendMsg(msg);
    }
}
