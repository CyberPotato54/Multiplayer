using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class JoinPointEventsTest
{
    private TempDataDir dir = null!;
    private List<string> logs = null!;
    private MultiplayerServer server = null!;
    private EventRecorder recorder = null!;
    private ServerPlayer alice = null!, bob = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        logs = [];
        ServerLog.info = logs.Add;
        ServerLog.error = logs.Add;
        server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.gameTimer = 150;
        recorder = new EventRecorder(server);
        alice = TestServers.AddPlayingPlayer(server, "alice");
        bob = TestServers.AddPlayingPlayer(server, "bob");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private static ServerPlayingState State(ServerPlayer p) => (ServerPlayingState)p.conn.StateObj!;
    private IEnumerable<ServerEvent> Of(string kind) => recorder.Events.Where(e => e.Kind == kind);

    [Test]
    public void Written_IsRaisedAfterTheWrite()
    {
        bool? creating = null, failed = null, stateBinPresent = null;
        server.events.Raised += e =>
        {
            if (e.Kind != "joinpoint.written") return;
            creating = server.worldData.CreatingJoinPoint;
            failed = server.worldData.JoinPointWriteFailed;
            stateBinPresent = File.Exists(Path.Combine(dir.Path, "Saved", "state.bin"));
        };
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);

        TestServerHelpers.CompleteJoinPoint(server, alice);

        var e = Of("joinpoint.written").Single();
        Assert.That(e.Text, Is.EqualTo("Join point written at tick 150."));
        Assert.That(e.Data["generation"], Is.EqualTo(""));
        Assert.That(e.Data["attempts"], Is.EqualTo("1"));
        Assert.That(e.Data.ContainsKey("bytes"), Is.False);
        Assert.That(Of("joinpoint.failed"), Is.Empty);
        Assert.That(creating, Is.False);
        Assert.That(failed, Is.False);
        Assert.That(stateBinPresent, Is.True);
    }

    [Test]
    public void Failed_IsRaisedWhenTheWriteThrows()
    {
        File.Delete(Path.Combine(dir.Path, "Saved", "session.dat"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "Saved", "session.dat"));
        bool? failedSeen = null;
        server.events.Raised += e =>
        {
            if (e.Kind == "joinpoint.failed")
                failedSeen = server.worldData.JoinPointWriteFailed;
        };
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        TestServerHelpers.CompleteJoinPoint(server, alice);

        var e = Of("joinpoint.failed").Single();
        Assert.That(e.Text, Is.EqualTo("Join point at tick 150 could not be written."));
        Assert.That(failedSeen, Is.True);
        Assert.That(Of("joinpoint.written"), Is.Empty);
    }

    [Test]
    public void Hosted_JoinPoint_RaisesNeither()
    {
        var hosted = TestServers.Hosted("host");
        var hostedRecorder = new EventRecorder(hosted);
        TestServers.AddPlayingPlayer(hosted, "host");
        hosted.worldData.savedGame = [1];

        Assert.That(hosted.worldData.TryStartJoinPointCreation(true), Is.True);
        hosted.worldData.EndJoinPointCreation();

        Assert.That(hostedRecorder.Events, Is.Empty);
    }

    [Test]
    public void IssuerLeft_RaisesAborted()
    {
        var order = new List<string>();
        ServerLog.info = s => { logs.Add(s); order.Add(s); };
        server.events.Raised += e => { if (e.Kind == "joinpoint.aborted") order.Add("event"); };
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        bob.Disconnect(MpDisconnectReason.ClientLeft);

        var e = Of("joinpoint.aborted").Single();
        Assert.That(e.Player, Is.EqualTo("bob"));
        Assert.That(e.Data["reason"], Is.EqualTo("issuer_left"));
        Assert.That(e.Text, Is.EqualTo("Join point aborted: the issuer bob left."));
        Assert.That(order.IndexOf("Join point aborted: the issuer bob left."), Is.LessThan(order.IndexOf("event")));
    }

    [Test]
    public void IssuerTimingOut_RaisesAborted()
    {
        var order = new List<string>();
        ServerLog.info = s => { logs.Add(s); order.Add(s); };
        server.events.Raised += e => { if (e.Kind == "joinpoint.aborted") order.Add("event"); };
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        server.worldData.AbortOverdueJoinPoint(
            MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond);

        var e = Of("joinpoint.aborted").Single();
        Assert.That(e.Player, Is.EqualTo("bob"));
        Assert.That(e.Data["reason"], Is.EqualTo("issuer_timeout"));
        Assert.That(e.Text, Is.EqualTo(
            "Join point aborted: the issuer bob did not upload the world within 15 minutes and is disconnected."));
        var logIndex = order.FindIndex(l => l.StartsWith("Join point aborted"));
        Assert.That(logIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(logIndex, Is.LessThan(order.IndexOf("event")));
        // The issuer's disconnect finds no join point left, so it raises no second event.
        Assert.That(Of("joinpoint.aborted").Count(), Is.EqualTo(1));
    }

    [Test]
    public void IssuerRejoining_RaisesAborted()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        State(bob).HandleRejoin(new ByteReader([]));

        var e = Of("joinpoint.aborted").Single();
        Assert.That(e.Data["reason"], Is.EqualTo("issuer_rejoining"));
        Assert.That(e.Player, Is.EqualTo("bob"));
        Assert.That(e.Text, Is.EqualTo("Join point aborted: the issuer bob is rejoining."));
    }

    [Test]
    public void OtherPlayerLeaving_RaisesNoAborted()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        alice.Disconnect(MpDisconnectReason.ClientLeft);

        Assert.That(Of("joinpoint.aborted"), Is.Empty);
    }

    [Test]
    public void Hosted_HostLeaving_RaisesNoPlayersAborted()
    {
        var hosted = TestServers.Hosted("host");
        var hostedRecorder = new EventRecorder(hosted);
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        hosted.worldData.savedGame = [1];
        Assert.That(hosted.worldData.TryStartJoinPointCreation(true), Is.True);

        host.Disconnect(MpDisconnectReason.ClientLeft);

        var e = hostedRecorder.Events.Single(x => x.Kind == "joinpoint.aborted");
        Assert.That(e.Player, Is.Null);
        Assert.That(e.Data["reason"], Is.EqualTo("no_players"));
        Assert.That(e.Text, Is.EqualTo("Aborted join point creation because no players remain."));
    }

    [Test]
    public void IssuerReportingADesync_RaisesAborted()
    {
        server.settings.standaloneDesyncCheck = StandaloneDesyncCheck.Report;
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: bob);

        server.playerManager.OnDesync(bob, 30, 0);

        var e = Of("joinpoint.aborted").Single();
        Assert.That(e.Data["reason"], Is.EqualTo("issuer_desynced"));
    }
}
