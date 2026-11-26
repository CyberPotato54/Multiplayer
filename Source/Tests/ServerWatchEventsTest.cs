using System.Reflection;
using Multiplayer.Common;

namespace Tests;

// Item 9: the server raises events for what only the process knows: a failing command log save, a join point that
// does not complete, and a world that nears the 32 MiB packet cap.
[TestFixture]
public class ServerWatchEventsTest
{
    private static readonly MethodInfo TickNet =
        typeof(MultiplayerServer).GetMethod("TickNet", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private const long Cap = ConnectionBase.MaxFragmentPacketTotalSize;

    private TempDataDir dir = null!;
    private MultiplayerServer server = null!;
    private EventRecorder recorder = null!;
    private ServerPlayer alice = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        server = TestServers.Standalone(dir.Path);
        server.worldData.savedGame = [1, 2, 3];
        server.worldData.sessionData = [];
        server.persistence!.WriteJoinPoint(server.worldData, 100);
        server.gameTimer = 150;
        recorder = new EventRecorder(server);
        alice = TestServers.AddPlayingPlayer(server, "alice");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        dir.Dispose();
    }

    private IEnumerable<ServerEvent> Of(string kind) => recorder.Events.Where(e => e.Kind == kind);
    private string CmdsPath => Path.Combine(dir.Path, "Saved", "world_cmds.dat");

    private void BreakCommandLog()
    {
        File.Delete(CmdsPath);
        Directory.CreateDirectory(CmdsPath);
    }

    private void RepairCommandLog() => Directory.Delete(CmdsPath, true);

    private void Tick(int times)
    {
        for (var i = 0; i < times; i++) TickNet.Invoke(server, null);
    }

    // commandlog.failed and commandlog.recovered

    [Test]
    public void CommandLog_FailedSave_RaisesFailedWithTheTrigger()
    {
        BreakCommandLog();

        Assert.That(server.PersistCommandLog("periodic"), Is.False);

        var e = Of("commandlog.failed").Single();
        Assert.That(e.Text, Does.StartWith("The command log could not be saved"));
        Assert.That(e.Data["trigger"], Is.EqualTo("periodic"));
        Assert.That(e.Data["reason"], Is.Not.Empty);
    }

    [Test]
    public void CommandLog_FailureLasting_RaisesFailedOnce()
    {
        BreakCommandLog();

        server.PersistCommandLog("periodic");
        server.PersistCommandLog("periodic");
        server.PersistCommandLog("stop");

        Assert.That(Of("commandlog.failed"), Has.Exactly(1).Items);
        Assert.That(Of("commandlog.recovered"), Is.Empty);
    }

    [Test]
    public void CommandLog_SuccessAfterFailure_RaisesRecoveredOnce()
    {
        BreakCommandLog();
        server.PersistCommandLog("periodic");
        RepairCommandLog();

        Assert.That(server.PersistCommandLog("periodic"), Is.True);
        Assert.That(server.PersistCommandLog("periodic"), Is.True);

        var e = Of("commandlog.recovered").Single();
        Assert.That(e.Text, Is.EqualTo("The command log is saved again at tick 150."));
    }

    [Test]
    public void CommandLog_SuccessWithoutFailure_RaisesNothing()
    {
        Assert.That(server.PersistCommandLog("periodic"), Is.True);

        Assert.That(Of("commandlog.failed"), Is.Empty);
        Assert.That(Of("commandlog.recovered"), Is.Empty);
    }

    [Test]
    public void CommandLog_FailsAgainAfterRecovery_RaisesFailedAgain()
    {
        BreakCommandLog();
        server.PersistCommandLog("periodic");
        RepairCommandLog();
        server.PersistCommandLog("periodic");
        BreakCommandLog();

        server.PersistCommandLog("periodic");

        Assert.That(Of("commandlog.failed"), Has.Exactly(2).Items);
    }

    [Test]
    public void CommandLog_JoinPointNotWritable_RaisesFailedWithThatReason()
    {
        File.Delete(Path.Combine(dir.Path, "Saved", "session.dat"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "Saved", "session.dat"));
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        Assert.That(server.worldData.JoinPointWriteFailed, Is.True);

        Assert.That(server.PersistCommandLog("periodic"), Is.False);
        Assert.That(server.PersistCommandLog("periodic"), Is.False);

        var e = Of("commandlog.failed").Single();
        Assert.That(e.Text, Does.Contain("join point"));
    }

    [Test]
    public void CommandLog_NothingToSave_RaisesNothing()
    {
        server.worldData.savedGame = null;

        Assert.That(server.PersistCommandLog("periodic"), Is.False);

        Assert.That(recorder.Events.Where(e => e.Kind.StartsWith("commandlog.")), Is.Empty);
    }

    // joinpoint.stuck

    [Test]
    public void Stuck_JoinPointWithoutCompletionAfter120Seconds_RaisesOnce()
    {
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);

        Tick(120 * MultiplayerServer.NetTicksPerSecond - 1);
        Assert.That(Of("joinpoint.stuck"), Is.Empty);
        Tick(1);
        Tick(60 * MultiplayerServer.NetTicksPerSecond);

        var e = Of("joinpoint.stuck").Single();
        Assert.That(e.Text, Does.Contain("120 seconds"));
        Assert.That(e.Text, Does.Contain("alice"));
        Assert.That(e.Data["seconds"], Is.EqualTo("120"));
    }

    [Test]
    public void Stuck_CompletedInTime_RaisesNothing()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        Tick(119 * MultiplayerServer.NetTicksPerSecond);

        TestServerHelpers.CompleteJoinPoint(server, alice);
        Tick(200 * MultiplayerServer.NetTicksPerSecond);

        Assert.That(Of("joinpoint.stuck"), Is.Empty);
    }

    [Test]
    public void Stuck_NextJoinPoint_RaisesAgain()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        Tick(121 * MultiplayerServer.NetTicksPerSecond);
        TestServerHelpers.CompleteJoinPoint(server, alice);
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        Tick(121 * MultiplayerServer.NetTicksPerSecond);

        Assert.That(Of("joinpoint.stuck"), Has.Exactly(2).Items);
    }

    [Test]
    public void Stuck_AbortedAtTheDeadline_RaisedBeforeTheAbort()
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);

        Tick(MultiplayerServer.JoinPointTimeoutSeconds * MultiplayerServer.NetTicksPerSecond);

        Assert.That(recorder.Kinds.Where(k => k is "joinpoint.stuck" or "joinpoint.aborted"),
            Is.EqualTo(new[] { "joinpoint.stuck", "joinpoint.aborted" }));
    }

    // A large world takes minutes through the tunnel on a slow uplink: the wait grows with the size of the last world,
    // at 62,500 bytes a second (0.5 Mbit/s), up to half of the abort timeout.

    [Test]
    public void Stuck_ALargeWorld_WaitsForItsExpectedUploadTime()
    {
        JoinPointOfBytes(16L << 20); // 268.4 seconds at 62,500 bytes a second, so 269
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);

        Tick(200 * MultiplayerServer.NetTicksPerSecond);
        Assert.That(Of("joinpoint.stuck"), Is.Empty, "a 16 MiB world is not stuck after 200 seconds");
        Tick(68 * MultiplayerServer.NetTicksPerSecond);
        Assert.That(Of("joinpoint.stuck"), Is.Empty, "still not at 268 seconds");
        Tick(2 * MultiplayerServer.NetTicksPerSecond);

        var e = Of("joinpoint.stuck").Single();
        Assert.That(e.Data["seconds"], Is.EqualTo("269"));
        Assert.That(e.Text, Does.Contain("269 seconds"));
    }

    [Test]
    public void Stuck_AVeryLargeWorld_IsCappedAtHalfTheAbortTimeout()
    {
        JoinPointOfBytes(Cap); // 32 MiB would be 537 seconds
        Assert.That(server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice), Is.True);

        Tick(449 * MultiplayerServer.NetTicksPerSecond);
        Assert.That(Of("joinpoint.stuck"), Is.Empty);
        Tick(2 * MultiplayerServer.NetTicksPerSecond);

        Assert.That(Of("joinpoint.stuck").Single().Data["seconds"], Is.EqualTo("450"));
    }

    [Test]
    public void Stuck_Hosted_RaisesNothing()
    {
        var hosted = TestServers.Hosted("host");
        var hostedRecorder = new EventRecorder(hosted);
        TestServers.AddPlayingPlayer(hosted, "host");
        hosted.worldData.savedGame = [1];
        hosted.worldData.TryStartJoinPointCreation(true);

        for (var i = 0; i < 200 * MultiplayerServer.NetTicksPerSecond; i++) TickNet.Invoke(hosted, null);

        Assert.That(hostedRecorder.Kinds, Does.Not.Contain("joinpoint.stuck"));
    }

    // world.size

    private void JoinPointOfBytes(long bytes)
    {
        server.worldData.TryStartJoinPointCreation(true, sourcePlayer: alice);
        TestServerHelpers.CompleteJoinPoint(server, alice, new byte[bytes]);
    }

    private static long Part(double fraction) => (long)Math.Ceiling(Cap * fraction);

    [Test]
    public void WorldSize_BelowHalf_RaisesNothing()
    {
        JoinPointOfBytes(Cap / 2 - 1);

        Assert.That(Of("world.size"), Is.Empty);
    }

    [TestCase(0.50, "50")]
    [TestCase(0.75, "75")]
    [TestCase(0.90, "90")]
    public void WorldSize_AtEachThreshold_RaisesOnceWithThePercent(double fraction, string percent)
    {
        var bytes = Part(fraction);

        JoinPointOfBytes(bytes);

        var e = Of("world.size").Single();
        Assert.That(e.Data["percent"], Is.EqualTo(percent));
        Assert.That(e.Data["bytes"], Is.EqualTo(bytes.ToString()));
        Assert.That(e.Data["capBytes"], Is.EqualTo(Cap.ToString()));
        Assert.That(e.Text, Does.Contain(percent + " %"));
    }

    [Test]
    public void WorldSize_GrowingThroughTheThresholds_RaisesEachOnce()
    {
        foreach (var fraction in new[] { 0.51, 0.52, 0.76, 0.77, 0.91, 0.95 })
            JoinPointOfBytes(Part(fraction));

        Assert.That(Of("world.size").Select(e => e.Data["percent"]), Is.EqualTo(new[] { "50", "75", "90" }));
    }

    [Test]
    public void WorldSize_JumpOverTwoThresholds_RaisesTheHighestOnly()
    {
        JoinPointOfBytes(Part(0.80));
        JoinPointOfBytes(Part(0.76));

        Assert.That(Of("world.size").Single().Data["percent"], Is.EqualTo("75"));
    }

    [Test]
    public void WorldSize_CountsSessionAndMapData()
    {
        server.worldData.savedGame = new byte[Cap / 4];
        server.worldData.sessionData = new byte[Cap / 8];
        server.worldData.mapData[0] = new byte[Cap / 8];

        server.worldData.RaiseWorldSizeEvents();

        Assert.That(Of("world.size").Single().Data["percent"], Is.EqualTo("50"));
    }

    [Test]
    public void WorldSize_ShrinkingWorld_DoesNotRaiseAgainWhenItGrowsBack()
    {
        JoinPointOfBytes(Part(0.60));
        JoinPointOfBytes(Part(0.30));
        JoinPointOfBytes(Part(0.60));

        Assert.That(Of("world.size"), Has.Exactly(1).Items);
    }

    [Test]
    public void WorldSize_Hosted_RaisesNothing()
    {
        var hosted = TestServers.Hosted("host");
        var hostedRecorder = new EventRecorder(hosted);
        var host = TestServers.AddPlayingPlayer(hosted, "host");
        hosted.worldData.TryStartJoinPointCreation(true);
        TestServerHelpers.CompleteJoinPoint(hosted, host, new byte[Part(0.95)]);

        Assert.That(hostedRecorder.Kinds, Does.Not.Contain("world.size"));
    }

    [Test]
    public void WorldSize_ServerStartedOnAWorldAt60_RaisesNothingAt60AndRaises75WhenItCrosses()
    {
        server.worldData.savedGame = new byte[Part(0.60)];
        server.persistence!.WriteJoinPoint(server.worldData, 200);

        // The next run of the server (the nightly stop and start) loads Saved/ again.
        var restarted = TestServers.Standalone(dir.Path);
        restarted.persistence!.LoadInto(restarted);
        var restartedRecorder = new EventRecorder(restarted);
        var player = TestServers.AddPlayingPlayer(restarted, "alice");

        restarted.worldData.TryStartJoinPointCreation(true, sourcePlayer: player);
        TestServerHelpers.CompleteJoinPoint(restarted, player, new byte[Part(0.60)]);
        Assert.That(restartedRecorder.Kinds, Does.Not.Contain("world.size"));

        restarted.worldData.TryStartJoinPointCreation(true, sourcePlayer: player);
        TestServerHelpers.CompleteJoinPoint(restarted, player, new byte[Part(0.76)]);
        Assert.That(restartedRecorder.Events.Where(e => e.Kind == "world.size").Single().Data["percent"],
            Is.EqualTo("75"));
    }

    // the default webhook list

    [Test]
    public void DefaultWebhookEvents_HoldTheWatchKinds()
    {
        foreach (var kind in new[] { "commandlog.failed", "commandlog.recovered", "joinpoint.stuck", "world.size" })
            Assert.That(OpsSettings.DefaultWebhookEvents, Does.Contain(kind));
    }
}
