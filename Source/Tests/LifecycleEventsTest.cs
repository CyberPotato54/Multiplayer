using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class LifecycleEventsTest
{
    private static readonly DateTime Fixed = new(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc);

    private MultiplayerServer server = null!;
    private EventRecorder recorder = null!;
    private List<string> infos = null!;
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        infos = [];
        errors = [];
        ServerLog.info = infos.Add;
        ServerLog.error = errors.Add;
        server = TestServers.Standalone();
        recorder = new EventRecorder(server);
        server.UtcNow = () => Fixed;
        server.gameTimer = 77;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private class ProbeCommand : ChatCommand
    {
        public int ExecutionCount { get; private set; }

        public override void Execute(ChatCommandContext context)
        {
            ExecutionCount++;
            OnExecute?.Invoke(context);
        }

        public Action<ChatCommandContext>? OnExecute;
    }

    private sealed class NamedSource : INamedChatSource
    {
        public string SourceName => "control";
        public void SendMsg(string msg) { }
        public void SendRawMsg(string msg) { }
    }

    [Test]
    public void OnJoin_RaisesPlayerJoined()
    {
        var player = server.playerManager.OnConnected(new RecordingConnection("alice"));

        server.playerManager.OnJoin(player);

        var e = recorder.Events.Single();
        Assert.That(e.Kind, Is.EqualTo("player.joined"));
        Assert.That(e.Text, Is.EqualTo("alice joined."));
        Assert.That(e.Player, Is.EqualTo("alice"));
        Assert.That(e.Data, Is.Empty);
        Assert.That(e.Utc, Is.EqualTo(Fixed));
        Assert.That(e.Tick, Is.EqualTo(77));
    }

    [Test]
    public void Disconnect_OfAJoinedPlayer_RaisesPlayerLeft_AfterTheLogLine()
    {
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        var order = new List<string>();
        ServerLog.info = s => { infos.Add(s); order.Add(s); };
        server.events.Raised += _ => order.Add("event");

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        var left = recorder.Events.Single(e => e.Kind == "player.left");
        Assert.That(left.Text, Is.EqualTo("alice left."));
        Assert.That(left.Player, Is.EqualTo("alice"));
        var logIndex = order.FindIndex(s => s.StartsWith("Disconnected (ClientLeft): "));
        Assert.That(logIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(logIndex, Is.LessThan(order.IndexOf("event")));
    }

    [Test]
    public void Disconnect_OfAnUnauthenticatedConnection_RaisesNothing()
    {
        var player = TestServers.AddUnauthenticated(server);

        player.Disconnect(MpDisconnectReason.BadGamePassword);

        Assert.That(recorder.Events, Is.Empty);
    }

    [Test]
    public void Stop_RaisesServerStopping_BeforeThePlayersLeave()
    {
        TestServers.AddPlayingPlayer(server, "alice");
        TestServers.AddPlayingPlayer(server, "bob");

        server.TryStop();

        Assert.That(recorder.Kinds.First(), Is.EqualTo("server.stopping"));
        Assert.That(recorder.Events[0].Text, Is.EqualTo("The server is stopping."));
        Assert.That(recorder.Events[0].Data, Is.Empty);
        Assert.That(recorder.Kinds.Skip(1), Is.EqualTo(new[] { "player.left", "player.left" }));
    }

    [Test]
    public void Stop_InBootstrapMode_RaisesServerStopping()
    {
        server.BootstrapMode = true;

        server.TryStop();

        Assert.That(recorder.Kinds, Does.Contain("server.stopping"));
    }

    [Test]
    public void Hosted_Stop_RaisesNothing()
    {
        var hosted = TestServers.Hosted("host");
        var hostedRecorder = new EventRecorder(hosted);
        TestServers.AddPlayingPlayer(hosted, "host");

        hosted.TryStop();

        Assert.That(hostedRecorder.Kinds, Does.Not.Contain("server.stopping"));
    }

    [Test]
    public void Hosted_JoinAndLeave_StillWork()
    {
        var hosted = TestServers.Hosted("host");
        var guest = hosted.playerManager.OnConnected(new RecordingConnection("guest"));

        hosted.playerManager.OnJoin(guest);

        Assert.That(guest.hasJoined, Is.True);
        Assert.That(guest.FactionId, Is.EqualTo(hosted.worldData.hostFactionId));

        guest.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(hosted.playerManager.Players, Does.Not.Contain(guest));
    }

    [Test]
    public void ConsoleCommand_RaisesCommandRun()
    {
        server.RegisterChatCommand("probe", new ProbeCommand());

        server.HandleChatCommand(new RecordingChatSource(), "probe secret-arg");

        var e = recorder.Events.Single();
        Assert.That(e.Kind, Is.EqualTo("command.run"));
        Assert.That(e.Player, Is.Null);
        Assert.That(e.Data["command"], Is.EqualTo("probe"));
        Assert.That(e.Data["source"], Is.EqualTo("console"));
        Assert.That(e.Text, Is.EqualTo("console ran probe."));
        Assert.That(e.Text, Does.Not.Contain("secret-arg"));
        Assert.That(e.Data.Values, Has.None.Contains("secret-arg"));
    }

    [Test]
    public void AdminPlayer_RaisesCommandRun_WithItsName()
    {
        var alice = TestServers.AddPlayingPlayer(server, "alice", verified: true, admin: true);
        server.RegisterChatCommand("probe", new ProbeCommand());

        server.HandleChatCommand(alice, "probe");

        var e = recorder.Events.Single();
        Assert.That(e.Player, Is.EqualTo("alice"));
        Assert.That(e.Data["source"], Is.EqualTo("alice"));
    }

    [Test]
    public void PlainPlayer_RaisesNothing()
    {
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        var probe = new ProbeCommand();
        server.RegisterChatCommand("probe", probe);

        server.HandleChatCommand(bob, "probe");

        Assert.That(probe.ExecutionCount, Is.EqualTo(1));
        Assert.That(recorder.Events, Is.Empty);
    }

    [Test]
    public void RefusedAndUnknownCommands_RaiseNothing()
    {
        var bob = TestServers.AddPlayingPlayer(server, "bob");
        var probe = new ProbeCommand();
        server.chatCmdManager.AddCommands(["hostonly"], probe, "d", "u", requiresHost: true);

        server.HandleChatCommand(bob, "hostonly");
        server.HandleChatCommand(new RecordingChatSource(), "nosuchcommand");

        Assert.That(probe.ExecutionCount, Is.EqualTo(0));
        Assert.That(recorder.Events, Is.Empty);
    }

    [Test]
    public void NamedSource_RaisesCommandRun_WithItsName()
    {
        server.RegisterChatCommand("probe", new ProbeCommand());

        server.HandleChatCommand(new NamedSource(), "probe");

        Assert.That(recorder.Events.Single().Data["source"], Is.EqualTo("control"));
    }

    [Test]
    public void AdminDemotingItself_StillRaisesCommandRun()
    {
        var alice = TestServers.AddPlayingPlayer(server, "alice", verified: true, admin: true);
        server.RegisterChatCommand("probe", new ProbeCommand
        {
            OnExecute = c => ((ServerPlayer)c.Source).Identity!.Admin = false
        });

        server.HandleChatCommand(alice, "probe");

        var e = recorder.Events.Single(x => x.Kind == "command.run");
        Assert.That(e.Player, Is.EqualTo("alice"));
    }

    [Test]
    public void PlainPlayerPromotingItself_RaisesNothing()
    {
        var bob = TestServers.AddPlayingPlayer(server, "bob", verified: true, admin: false);
        server.RegisterChatCommand("probe", new ProbeCommand
        {
            OnExecute = c => ((ServerPlayer)c.Source).Identity!.Admin = true
        });

        server.HandleChatCommand(bob, "probe");

        Assert.That(recorder.Events, Is.Empty);
    }

    [Test]
    public void Hosted_HostCommand_RunsAsToday()
    {
        var hosted = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        var probe = new ProbeCommand();
        hosted.RegisterChatCommand("probe", probe);

        hosted.HandleChatCommand(host, "probe");

        Assert.That(probe.ExecutionCount, Is.EqualTo(1));
    }
}
