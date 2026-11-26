using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class ClockStepTest
{
    private List<string> info = [];

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static MultiplayerServer Make(bool standalone)
    {
        if (!standalone) return TestServers.Hosted("host");
        var server = TestServers.Standalone();
        LagFixtures.Attach(server);
        return server;
    }

    private static ServerPlayer Add(MultiplayerServer server, string name, int behind, float frameTime = 16.6f)
    {
        var p = TestServers.AddPlayingPlayer(server, name);
        p.ticksBehind = behind;
        p.ticksBehindReceivedAt = server.gameTimer;
        p.frameTime = frameTime;
        return p;
    }

    private static bool Step(MultiplayerServer server, double realTime)
    {
        server.realTime = realTime;
        return server.ClockStep();
    }

    private static void Send<T>(ServerPlayer player, T packet) where T : struct, IPacket
    {
        var s = packet.Serialize();
        player.HandleReceive(new ByteReader([(byte)s.id, ..s.data]), true);
    }

    private static int Count(List<string> lines, string start) => lines.Count(l => l.StartsWith(start));

    [TestCase(false)]
    [TestCase(true)]
    public void Defaults_StopAbove90_AdvanceAt90(bool standalone)
    {
        var server = Make(standalone);
        var alice = Add(server, "alice", 91);
        Add(server, "bob", 0);
        var t = server.gameTimer;
        Assert.That(Step(server, 100), Is.False);
        Assert.That(server.gameTimer, Is.EqualTo(t));

        alice.ticksBehind = 90;
        alice.ticksBehindReceivedAt = server.gameTimer;
        Assert.That(Step(server, 100), Is.True);
        Assert.That(server.gameTimer, Is.EqualTo(t + 1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Defaults_NeedOnePlayerUnder40(bool standalone)
    {
        var server = Make(standalone);
        Add(server, "alice", 40);
        var bob = Add(server, "bob", 45);
        Assert.That(Step(server, 100), Is.False);

        bob.ticksBehind = 39;
        bob.ticksBehindReceivedAt = server.gameTimer;
        Assert.That(Step(server, 100), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Slowdown_MatchesTodaysFormula(bool standalone)
    {
        var server = Make(standalone);
        var alice = Add(server, "alice", 60);
        Add(server, "bob", 0);
        server.serverTimePerTick = 20;
        Step(server, 100);
        Assert.That(server.realTime, Is.EqualTo(60).Within(1e-6));

        alice.ticksBehind = 600;
        alice.ticksBehindReceivedAt = server.gameTimer;
        Step(server, 100);
        Assert.That(server.realTime, Is.EqualTo(40).Within(1e-6));
    }

    [Test]
    public void CustomLimits_AreUsed()
    {
        var server = Make(true);
        LagFixtures.SetLag(server, new LagSettings { PauseBehindTicks = 200, MaxSlowdownPercent = 50 });
        var alice = Add(server, "alice", 150);
        Add(server, "bob", 0);
        server.serverTimePerTick = 20;

        Assert.That(Step(server, 100), Is.True, "the default 90 would stop the clock");

        alice.ticksBehind = 600;
        alice.ticksBehindReceivedAt = server.gameTimer;
        Assert.That(Step(server, 100), Is.False);
        Assert.That(server.realTime, Is.EqualTo(100 - 20 * 1.5).Within(1e-6));
    }

    [Test]
    public void TickTime_CappedByMaxFrameTimePercent()
    {
        var server = Make(true);
        LagFixtures.SetLag(server, new LagSettings { MaxFrameTimePercent = 200 });
        Add(server, "alice", 0, 100f);
        server.TickNet();

        Assert.That(server.serverTimePerTick, Is.EqualTo(2 * MultiplayerServer.StandardTimePerTick));
    }

    [Test]
    public void TickTime_Hosted_AsToday()
    {
        var server = Make(false);
        Add(server, "alice", 0, 100f);
        server.TickNet();

        Assert.That(server.serverTimePerTick, Is.EqualTo(4 * MultiplayerServer.StandardTimePerTick));
    }

    [Test]
    public void Standalone_NegativeTicksBehind_AddsNoSlowdown()
    {
        var server = Make(true);
        Add(server, "alice", -600);
        server.serverTimePerTick = 20;
        Step(server, 100);

        Assert.That(server.realTime, Is.EqualTo(80).Within(1e-6));
    }

    [Test]
    public void Hosted_NegativeTicksBehind_KeepsTodaysArithmetic()
    {
        var server = Make(false);
        Add(server, "alice", -600);
        server.serverTimePerTick = 20;
        Step(server, 100);

        Assert.That(server.realTime, Is.EqualTo(280).Within(1e-6));
    }

    [Test]
    public void Standalone_ExtremeTicksBehind_CountsAsBehindWithoutOverflow()
    {
        var server = Make(true);
        server.gameTimer = 1000;
        var a = Add(server, "alice", int.MaxValue);
        a.ticksBehindReceivedAt = 0;
        Add(server, "bob", 10);

        Assert.That(Step(server, 100), Is.False);
        Assert.That(Count(info, "Simulation paused"), Is.EqualTo(1));
        Assert.That(info.Single(l => l.StartsWith("Simulation paused")), Does.Contain("alice"));

        a.ticksBehind = int.MinValue;
        Assert.That(Step(server, 100), Is.True);
    }

    [Test]
    public void Standalone_IgnoresNegativeAndNonFiniteFrameTimes_LogsOnce()
    {
        var server = Make(true);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        Send(alice, new ClientFrameTimePacket(16f));
        Send(alice, new ClientFrameTimePacket(-5f));
        Send(alice, new ClientFrameTimePacket(float.NaN));
        Send(alice, new ClientFrameTimePacket(float.PositiveInfinity));

        Assert.That(alice.frameTime, Is.EqualTo(16f));
        var lines = info.Where(l => l.StartsWith("Lag: ignored a frame time of")).ToList();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.Contain("alice"));
    }

    [Test]
    public void IgnoredFrameTime_LogsAgainForANewConnection()
    {
        var server = Make(true);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        Send(alice, new ClientFrameTimePacket(-5f));
        Send(alice, new ClientFrameTimePacket(-5f));
        server.playerManager.SetDisconnected(alice.conn, MpDisconnectReason.ClientLeft);

        var again = TestServers.AddPlayingPlayer(server, "alice");
        Send(again, new ClientFrameTimePacket(-5f));

        Assert.That(Count(info, "Lag: ignored a frame time of"), Is.EqualTo(2));
    }

    [Test]
    public void Hosted_NegativeFrameTime_IsStored()
    {
        var server = Make(false);
        var alice = TestServers.AddPlayingPlayer(server, "alice");
        Send(alice, new ClientFrameTimePacket(-5f));

        Assert.That(alice.frameTime, Is.EqualTo(-5f));
        Assert.That(Count(info, "Lag: ignored"), Is.Zero);
    }

    [Test]
    public void Hosted_LogsL401EveryPass()
    {
        var server = Make(false);
        Add(server, "alice", 100);
        Step(server, 100);
        Step(server, 100);

        Assert.That(info.Count(l => l == "Simulation paused because some players are too far behind: alice"),
            Is.EqualTo(2));
    }

    [Test]
    public void Standalone_LogsL401OnChange_AtMostEveryTenSeconds()
    {
        var server = Make(true);
        var events = new EventRecorder(server);
        Add(server, "alice", 100);
        Step(server, 100);
        Step(server, 100);
        Step(server, 100);
        Assert.That(Count(info, "Simulation paused"), Is.EqualTo(1));

        Add(server, "bob", 100);
        Step(server, 100);
        Step(server, 100);
        Assert.That(Count(info, "Simulation paused"), Is.EqualTo(1), "no line before the window closes");

        for (var i = 0; i < 10; i++)
            server.RaiseEverySecond();
        Step(server, 100);
        Step(server, 100);

        Assert.That(info.Where(l => l.StartsWith("Simulation paused")).ToList(), Is.EqualTo(new[]
        {
            "Simulation paused because some players are too far behind: alice",
            "Simulation paused because some players are too far behind: alice, bob"
        }));
        var waiting = events.Events.Where(e => e.Kind == "lag.waiting").ToList();
        Assert.That(waiting, Has.Count.EqualTo(2));
        Assert.That(waiting[0].Data["players"], Is.EqualTo("alice"));
        Assert.That(waiting[1].Data["players"], Is.EqualTo("alice, bob"));
    }

    [Test]
    public void Standalone_LogsL402WhenTheClockMovesAgain()
    {
        var server = Make(true);
        var alice = Add(server, "alice", 100);
        Step(server, 100);
        for (var i = 0; i < 4; i++)
            server.RaiseEverySecond();

        alice.ticksBehind = 0;
        alice.ticksBehindReceivedAt = server.gameTimer;
        Assert.That(Step(server, 100), Is.True);

        Assert.That(info, Does.Contain("Simulation resumed after 4 s."));
    }
}
