using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class ServerLoopTimingTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private LogCapture info = null!;
    private RunningServer? running;
    private readonly List<ManualResetEventSlim> gates = [];

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        running = null;
        gates.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var gate in gates) gate.Set();
        running?.Dispose();
        running = null;
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static string Line(LogCapture capture, string start) =>
        capture.Snapshot().First(l => l.Contains(start));

    [Test]
    public void StandaloneLoop_LogsAClockStopAndItsEnd()
    {
        var server = TestServers.Standalone();
        server.timings = new ServerTimings(clockStopMinMs: 0);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        alice.ticksBehind = 100;
        alice.ticksBehindReceivedAt = server.gameTimer;
        running = new RunningServer(server);

        Assert.That(info.WaitFor("Clock stopped at tick 0: waiting for alice.", Wait), Is.True);
        server.Enqueue(() =>
        {
            alice.ticksBehind = 0;
            alice.ticksBehindReceivedAt = server.gameTimer;
        });
        Assert.That(info.WaitFor("Clock ran again at tick 1 after ", Wait), Is.True);
        Assert.That(Line(info, "Clock ran again at tick 1 after "), Does.EndWith("(waited for alice; join point no)."));
    }

    [Test]
    public void StandaloneLoop_LogsASlowPass()
    {
        var server = TestServers.Standalone();
        server.timings = new ServerTimings();
        running = new RunningServer(server);
        var gate = new ManualResetEventSlim();
        gates.Add(gate);

        server.Enqueue(() => gate.Wait(TimeSpan.FromMilliseconds(80)));

        Assert.That(info.WaitFor("Timing: a server loop pass took ", Wait), Is.True);
    }

    [Test]
    public void StandaloneLoop_AStopLastsWhileAPlayerHasStatusPlaying()
    {
        var server = TestServers.Standalone();
        server.timings = new ServerTimings(clockStopMinMs: 0);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        alice.status = PlayerStatus.Simulating;
        alice.ticksBehind = 100;
        alice.ticksBehindReceivedAt = server.gameTimer;
        running = new RunningServer(server);

        for (var i = 0; i < 5; i++)
        {
            var marker = new ManualResetEventSlim();
            gates.Add(marker);
            server.Enqueue(marker.Set);
            Assert.That(marker.Wait(Wait), Is.True);
        }
        Assert.That(info.Snapshot().Any(l => l.Contains("Clock stopped")), Is.False);

        server.Enqueue(() => alice.status = PlayerStatus.Playing);
        Assert.That(info.WaitFor("Clock stopped at tick 0: waiting for alice.", Wait), Is.True);

        server.Enqueue(() => alice.status = PlayerStatus.Desynced);
        Assert.That(info.WaitFor("Clock stop ended at tick 0 after ", Wait), Is.True);
        Assert.That(Line(info, "Clock stop ended at tick 0 after "),
            Does.EndWith("no player is playing (waited for alice; join point no)."));
    }

    [Test]
    public void HostedLoop_LogsNoClockStop()
    {
        var server = TestServers.Hosted("host");
        server.timings = new ServerTimings(clockStopMinMs: 0);
        var host = TestServers.AddPlayingPlayer(server, "host");
        host.ticksBehind = 100;
        host.ticksBehindReceivedAt = server.gameTimer;
        running = new RunningServer(server);

        Assert.That(info.WaitFor("Simulation paused because some players are too far behind: host", Wait, count: 3),
            Is.True);
        Assert.That(info.Snapshot().Any(l => l.Contains("Clock stopped") || l.StartsWith("Timing:")), Is.False);
    }

    [Test]
    public void OpsModuleAfterLoad_AttachesTheTimings()
    {
        using var dir = new TempDataDir();
        var server = TestServers.Standalone();
        server.running = false;
        var host = new ServerHost(server, dir.Path, []);
        try
        {
            OpsModule.AfterLoad(host);
            Assert.That(server.timings, Is.Not.Null);
        }
        finally
        {
            OpsModule.Stopped(host);
        }
    }
}
