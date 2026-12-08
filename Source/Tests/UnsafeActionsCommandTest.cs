using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// SEC1 N2 (lane S, o1\S-design.md): the server writes allowUnsafeActions into the simulation with a server-only global
/// command, so every client reads the same value at the same tick and cancels a forged unsafe action identically. The
/// command type is looked up by name.
/// </summary>
[TestFixture]
public class UnsafeActionsCommandTest
{
    private const string TypeName = "UnsafeActions";

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private List<string> logs = null!;

    [SetUp]
    public void SetUp()
    {
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static CommandType Type
    {
        get
        {
            Assert.That(Enum.TryParse<CommandType>(TypeName, out var type), Is.True,
                $"CommandType.{TypeName} does not exist");
            return type;
        }
    }

    private static string Text(string flat) => "lan = false\n" + flat + "\n[identity]\naccounts = false\n";

    /// A standalone server with a world (a join point on disk) and settings.toml in its data folder.
    private void Build(string flat)
    {
        var text = Text(flat);
        File.WriteAllText(dir.File("settings.toml"), text);
        server = TestServers.Standalone(dir.Path);
        var read = SettingsFile.Read(text);
        Assert.That(read.Problem, Is.Null);
        server.settings = read.Flat;
        server.standaloneSettings = read.Tables;
        server.worldData.savedGame = [1];
        server.worldData.sessionData = [];
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        server.persistence!.WriteJoinPoint(server.worldData, 0);
        server.gameTimer = 100;
        server.loginSecret = TestServers.TestSecret;
        server.settingsReloader = new SettingsReloader(server, dir.Path, Pbkdf2Hasher.Instance);
    }

    private List<ScheduledCommand> Global() =>
        server.worldData.mapCmds.TryGetValue(ScheduledCommand.Global, out var list)
            ? list.Select(bytes => ScheduledCommand.Deserialize(new ByteReader(bytes))).ToList()
            : [];

    private List<ScheduledCommand> UnsafeCommands()
    {
        var type = Type; // asserts that the type exists, also when the log is empty
        return Global().Where(c => c.type == type).ToList();
    }

    private void Reload(string flat)
    {
        File.WriteAllText(dir.File("settings.toml"), Text(flat));
        server.HandleChatCommand(new PrivateRecordingChatSource(), "reload");
    }

    [Test]
    public void TheType_IsAppendedAfterEveryTypeOf5708()
    {
        Assert.That((byte)CommandType.PlayerCount, Is.EqualTo(9));
        Assert.That((byte)Type, Is.EqualTo(10));
    }

    [TestCase(false, (byte)0)]
    [TestCase(true, (byte)1)]
    public void AJoin_StoresTheServersValue_RightAfterInitPlayerData(bool allowed, byte expected)
    {
        Build(allowed ? "allowUnsafeActions = true" : "");
        var alice = AccountTestPlayers.AddPlaying(server, "alice");

        server.playerManager.SendInitDataCommand(alice);

        var global = Global();
        Assert.That(global.Select(c => c.type), Is.EqualTo(new[] { CommandType.InitPlayerData, Type, CommandType.Sitters }));
        var command = global[1];
        Assert.That(command.mapId, Is.EqualTo(ScheduledCommand.Global));
        Assert.That(command.factionId, Is.EqualTo(ScheduledCommand.NoFaction));
        Assert.That(command.playerId, Is.EqualTo(ScheduledCommand.NoPlayer));
        Assert.That(command.data, Is.EqualTo(new[] { expected }));
    }

    [Test]
    public void AHostedGamesHost_GetsTheFlag_RightAfterInitPlayerData()
    {
        server = TestServers.Hosted("host");
        server.settings.allowUnsafeActions = true;
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        var host = server.playerManager.OnConnected(new RecordingConnection("host"));

        server.playerManager.MakeHost(host);

        var global = Global();
        Assert.That(global.Select(c => c.type), Is.EqualTo(new[] { CommandType.InitPlayerData, Type }));
        Assert.That(global[1].data, Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public void AReload_ThatTurnsItOn_StoresOneCommandWithOne()
    {
        Build("");

        Reload("allowUnsafeActions = true");

        Assert.That(server.settings.allowUnsafeActions, Is.True);
        Assert.That(UnsafeCommands().Select(c => c.data), Is.EqualTo(new[] { new byte[] { 1 } }));
        Assert.That(logs, Does.Contain("Reload: allowUnsafeActions is now on for every player."));
    }

    [Test]
    public void AReload_ThatTurnsItOff_StoresOneCommandWithZero()
    {
        Build("allowUnsafeActions = true");

        Reload("");

        Assert.That(server.settings.allowUnsafeActions, Is.False);
        Assert.That(UnsafeCommands().Select(c => c.data), Is.EqualTo(new[] { new byte[] { 0 } }));
        Assert.That(logs, Does.Contain("Reload: allowUnsafeActions is now off for every player."));
    }

    [Test]
    public void AReload_WithoutAChange_StoresNothing()
    {
        Build("allowUnsafeActions = true");

        Reload("allowUnsafeActions = true\nmaxPlayers = 4");

        Assert.That(server.settings.maxPlayers, Is.EqualTo(4));
        Assert.That(UnsafeCommands(), Is.Empty);
    }

    [Test]
    public void AReload_InBootstrapMode_StoresNothing()
    {
        Build("");
        server.BootstrapMode = true;

        Reload("allowUnsafeActions = true");

        Assert.That(server.settings.allowUnsafeActions, Is.True);
        Assert.That(UnsafeCommands(), Is.Empty);
    }

    [Test]
    public void AReload_WithoutAWorld_StoresNothing()
    {
        Build("");
        server.worldData.savedGame = null;

        Reload("allowUnsafeActions = true");

        Assert.That(server.settings.allowUnsafeActions, Is.True);
        Assert.That(UnsafeCommands(), Is.Empty);
    }

    [Test]
    public void AClient_CannotSendIt_ToAStandaloneServer()
    {
        Build("");
        LagFixtures.Attach(server);
        var alice = AccountTestPlayers.AddPlaying(server, "alice");

        ((ServerPlayingState)alice.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(Type, ScheduledCommand.Global, [1]));

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Global(), Is.Empty);
        Assert.That(logs, Does.Contain($"Command policy: dropped {TypeName} from alice: only the server sends this command."));
    }

    [Test]
    public void AClient_CannotSendIt_ToAHostedGame()
    {
        server = TestServers.Hosted("host");
        server.worldData.mapCmds[ScheduledCommand.Global] = [];
        var guest = TestServers.AddPlayingPlayer(server, "guest");

        ((ServerPlayingState)guest.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(Type, ScheduledCommand.Global, [1]));

        Assert.That(server.commands.SentCmds, Is.Zero);
        Assert.That(Global(), Is.Empty);
        Assert.That(logs, Does.Contain(
            $"Command policy: dropped {TypeName} from guest: only the server sends this command. Later refusals for " +
            "this player are not logged."));

        // A second refusal for the same player is not logged again.
        ((ServerPlayingState)guest.conn.StateObj!).HandleClientCommand(
            new ClientCommandPacket(Type, ScheduledCommand.Global, [1]));
        Assert.That(logs.Count(l => l.StartsWith("Command policy: dropped", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(server.commands.SentCmds, Is.Zero);
    }
}

/// <summary>
/// SEC1 N2, the client half (o1\S-design.md, sections 2 to 4): the flag lives in the world save with off as its
/// default, the server's command sets it, and the guards read it.
/// </summary>
[TestFixture]
public class UnsafeActionsSharedStateTest
{
    [Test]
    public void TheGameComp_SavesTheFlagInTheWorld_WithOffAsTheDefault()
    {
        var text = File.ReadAllText(ClientSource.File("Comp/Game/MultiplayerGameComp.cs"));
        Assert.That(text, Does.Contain("public bool unsafeActionsAllowed;"));

        var expose = ClientSource.Method("Comp/Game/MultiplayerGameComp.cs", "MultiplayerGameComp", "ExposeData")
            .ToString();
        Assert.That(expose, Does.Contain("Scribe_Values.Look(ref unsafeActionsAllowed, \"unsafeActionsAllowed\");"));

        // The session data's binary layout stays as 5708 saved it in Saved/.
        var session = ClientSource.Method("Comp/Game/MultiplayerGameComp.cs", "MultiplayerGameComp", "WriteSessionData")
            .ToString();
        Assert.That(session, Does.Not.Contain("unsafeActionsAllowed"));
    }

    [Test]
    public void TheWorldCommand_SetsTheFlag()
    {
        var execute = ClientSource.Method("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ExecuteCmd")
            .ToString();
        Assert.That(execute, Does.Contain("cmdType == CommandType.UnsafeActions"));
        Assert.That(execute, Does.Contain("Multiplayer.GameComp.unsafeActionsAllowed = data.ReadBool();"));
    }

    [Test]
    public void TheGuards_ReadTheSharedFlag()
    {
        var text = File.ReadAllText(ClientSource.File("Guardrails/UnsafeActions.cs"));
        Assert.That(text, Does.Contain("public static bool Allowed => Multiplayer.GameComp?.unsafeActionsAllowed == true;"));
    }

    // The cancel points C1 to C6 of the design: one prefix for both ordered-job methods (C1, C2), the ritual session's
    // creation (C3) and start (C4), the landing-tile confirm (C5) and the monolith's level step (C6).
    [Test]
    public void EveryCancelPoint_IsPatched()
    {
        var cancels = File.ReadAllText(ClientSource.File("Guardrails/UnsafeActionCancels.cs"));
        Assert.That(cancels, Does.Contain("nameof(Pawn_JobTracker.TryTakeOrderedJob)"));
        Assert.That(cancels, Does.Contain("nameof(Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork)"));
        Assert.That(cancels, Does.Contain("JobDefOf.PilotConsole"));
        Assert.That(cancels, Does.Contain("JobDefOf.ActivateMonolith"));
        Assert.That(cancels, Does.Contain("nameof(CompPilotConsole.StartChoosingDestination_NewTemp)"));
        Assert.That(cancels, Does.Contain("nameof(Building_VoidMonolith.Activate)"));

        var creation = ClientSource.Method("Persistent/RitualPatches.cs", "CancelDialogBeginRitual", "Prefix").ToString();
        Assert.That(creation, Does.Contain("UnsafeActions.Cancel(\"GRAV-RITUAL\")"));
        var start = ClientSource.Method("Persistent/RitualSession.cs", "RitualSession", "Start").ToString();
        Assert.That(start, Does.Contain("UnsafeActions.Cancel(\"GRAV-RITUAL\")"));
    }
}
