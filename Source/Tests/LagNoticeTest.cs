using System.Reflection;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class LagNoticeTest
{
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private LagPolicy policy = null!;
    private ServerPlayer alice = null!;
    private ServerPlayer bob = null!;
    private ServerPlayer carol = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        server = TestServers.Standalone();
        policy = LagFixtures.Attach(server);
        alice = AccountTestPlayers.AddPlaying(server, "alice");
        bob = AccountTestPlayers.AddPlaying(server, "bob");
        carol = AccountTestPlayers.AddPlaying(server, "carol");
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    // What TickNet sets once a second, without its other work (a 64th call would raise EverySecond itself).
    private void SetTimePerTick()
    {
        var limits = policy.Limits;
        var time = Math.Max(MultiplayerServer.StandardTimePerTick, Math.Max(alice.frameTime, bob.frameTime));
        server.serverTimePerTick = Math.Min(time, MultiplayerServer.StandardTimePerTick * limits.MaxFrameTimeFactor);
    }

    private static void Report(MultiplayerServer s, ServerPlayer p, int behind, float frameTime = 16.6f)
    {
        p.ticksBehind = behind;
        p.ticksBehindReceivedAt = s.gameTimer;
        p.frameTime = frameTime;
    }

    // One second as the loop runs it: the players' reports, the frame time of TickNet, two clock steps, EverySecond.
    // Carol is always close, so a step advances unless a counted player is more than 90 ticks behind.
    private void Second(int aliceBehind, int bobBehind = 0, float aliceFrame = 16.6f, float bobFrame = 16.6f)
    {
        Report(server, alice, aliceBehind, aliceFrame);
        Report(server, bob, bobBehind, bobFrame);
        Report(server, carol, 0);
        SetTimePerTick();
        for (var i = 0; i < 2; i++)
        {
            server.realTime = 100;
            server.ClockStep();
        }

        server.RaiseEverySecond();
    }

    private void Seconds(int n, int aliceBehind, int bobBehind = 0, float aliceFrame = 16.6f, float bobFrame = 16.6f)
    {
        for (var i = 0; i < n; i++) Second(aliceBehind, bobBehind, aliceFrame, bobFrame);
    }

    private static IReadOnlyList<string> Chat(ServerPlayer p) => AccountTestPlayers.Conn(p).ChatMessages;

    private int NoticeCount(ServerPlayer p) => Chat(p).Count(l => l.Contains("speed until"));

    private int NoticeLogCount() => info.Count(l => l.Contains("speed until"));

    private void Freeze() =>
        typeof(FreezeManager).GetField("frozen", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(server.freezeManager, true);

    [Test]
    public void TenSlowSeconds_SendOneNotice_ToEveryPlayer_AndTheLog()
    {
        Seconds(10, 60);

        var text = "alice is 60 ticks behind. The game runs at 50% speed until they catch up.";
        Assert.That(text, Is.EqualTo(LagTexts.L426("alice", 60, 50)));
        foreach (var p in new[] { alice, bob, carol })
            Assert.That(Chat(p).Where(l => l.Contains("speed until")), Is.EqualTo(new[] { text }), p.Username);
        Assert.That(info.Where(l => l.Contains("speed until")), Is.EqualTo(new[] { "Lag: " + text }));
    }

    [Test]
    public void NineSlowSeconds_SendNothing()
    {
        Seconds(9, 60);
        Assert.That(NoticeCount(bob), Is.Zero);
        Assert.That(NoticeLogCount(), Is.Zero);
    }

    [Test]
    public void AFastSecond_ResetsTheCount()
    {
        Seconds(9, 60);
        Second(0);
        Seconds(9, 60);
        Assert.That(NoticeCount(bob), Is.Zero);
        Second(60);
        Assert.That(NoticeCount(bob), Is.EqualTo(1));
    }

    [Test]
    public void At80Percent_Notices_At81_DoesNot()
    {
        // 15 ticks behind: factor 1.25, speed exactly 80 %.
        Seconds(10, 15);
        Assert.That(Chat(bob), Does.Contain(LagTexts.L426("alice", 15, 80)));

        TearDown();
        SetUp();
        // 14 ticks behind: factor 1.2333, speed 81.08 %.
        Seconds(20, 14);
        Assert.That(NoticeCount(bob), Is.Zero);
    }

    [Test]
    public void TheNamedPlayer_IsTheSlowestCountedOne()
    {
        Seconds(10, 30, 100);
        // bob is over 90 ticks behind, so the clock holds: no notice. Bring bob inside the pause limit.
        Assert.That(NoticeCount(carol), Is.Zero);

        Seconds(10, 30, 70);
        Assert.That(Chat(carol).Where(l => l.Contains("speed until")),
            Is.EqualTo(new[] { LagTexts.L426("bob", 70, 46) }));
    }

    [Test]
    public void Speed_IsRoundedToAWholePercent()
    {
        // 45 ticks behind: factor 1.75, 57.14 %.
        Seconds(10, 45);
        Assert.That(Chat(bob), Does.Contain(LagTexts.L426("alice", 45, 57)));
    }

    [Test]
    public void ARateLimit_OneNoticePerPlayerPer60Seconds()
    {
        Seconds(10, 60);
        Assert.That(NoticeCount(bob), Is.EqualTo(1));

        Seconds(59, 60);
        Assert.That(NoticeCount(bob), Is.EqualTo(1), "69 s into the run, 59 s after the notice");
        Second(60);
        Assert.That(NoticeCount(bob), Is.EqualTo(2), "60 s after the first notice");
        Assert.That(NoticeLogCount(), Is.EqualTo(2));
    }

    [Test]
    public void ARateLimit_IsPerPlayer()
    {
        Seconds(10, 60);
        // The slowest player changes to bob, whose window has not opened.
        Seconds(1, 40, 80);
        Assert.That(Chat(carol).Where(l => l.Contains("speed until")),
            Is.EqualTo(new[] { LagTexts.L426("alice", 60, 50), LagTexts.L426("bob", 80, 43) }));
    }

    [Test]
    public void ASkippedPlayer_GetsNoNotice()
    {
        policy.Skip(alice, LagPolicy.RuleName, false);
        Seconds(15, 60, 0);
        Assert.That(NoticeCount(bob), Is.Zero);
        Assert.That(NoticeLogCount(), Is.Zero);
    }

    [Test]
    public void AFrozenClock_GetsNoNotice()
    {
        Freeze();
        Seconds(15, 60);
        Assert.That(NoticeCount(bob), Is.Zero);
    }

    [Test]
    public void AHeldClock_GetsNoNotice_AndTheRunStartsOverAfterTheHold()
    {
        Seconds(9, 60);
        Seconds(3, 200);
        Seconds(9, 60);
        Assert.That(NoticeCount(bob), Is.Zero);
        Second(60);
        Assert.That(NoticeCount(bob), Is.EqualTo(1));
    }

    [Test]
    public void ASlowFrameTime_NamesTheSlowestFramePlayer()
    {
        // 40 ms against 16.67 ms: the clock runs at 41.7 %. Alice is on time.
        Seconds(10, 0, 0, 16.6f, 40f);
        Assert.That(Chat(carol).Where(l => l.Contains("speed until")),
            Is.EqualTo(new[] { LagTexts.L427("bob", 40f, 42) }));
        Assert.That(LagTexts.L427("bob", 40f, 42),
            Is.EqualTo("bob's game needs 40.0 ms a frame. The game runs at 42% speed until it gets faster."));
    }

    [Test]
    public void TheLargerFactorIsTheCause()
    {
        // alice: 30 ticks behind, factor 1.5. bob: 33.3 ms, factor 2.0 (50 % together with the lag: 33 %).
        Seconds(10, 30, 0, 16.6f, 33.3f);
        var line = Chat(carol).Single(l => l.Contains("speed until"));
        Assert.That(line, Does.StartWith("bob's game needs"));
        Assert.That(line, Does.Contain("at 33% speed"));
    }

    [Test]
    public void TheCapOnTheFrameTime_LimitsTheSpeedInTheText()
    {
        LagFixtures.SetLag(server, new LagSettings { MaxFrameTimePercent = 200 });
        Seconds(10, 0, 0, 16.6f, 100f);
        Assert.That(Chat(carol), Does.Contain(LagTexts.L427("bob", 100f, 50)));
    }

    [Test]
    public void TheEnd_WritesOneLogLine_AndNoChat()
    {
        Seconds(12, 60);
        var chatBefore = Chat(bob).Count;
        Second(0);
        Second(0);

        Assert.That(info.Count(l => l == LagTexts.L428(12)), Is.EqualTo(1));
        Assert.That(Chat(bob).Count, Is.EqualTo(chatBefore));
    }

    [Test]
    public void ASlowdownShorterThanTenSeconds_WritesNoEndLine()
    {
        Seconds(9, 60);
        Seconds(2, 0);
        Assert.That(info.Any(l => l.StartsWith("Lag: the slowdown ended")), Is.False);
    }

    [Test]
    public void TheClockDecisions_AreTheSameWithTheNoticeCode()
    {
        // The sequence of advance flags, timers and real time left, by hand from the formula 1 + min(max / 60, 2).
        var plan = new (int alice, int bob, float frame)[]
        {
            (60, 0, 16.6f), (100, 0, 16.6f), (90, 20, 16.6f), (15, 15, 40f), (700, 0, 16.6f), (0, 0, 16.6f)
        };
        foreach (var (a, b, frame) in plan)
        {
            Report(server, alice, a);
            Report(server, bob, b, frame);
            Report(server, carol, 0);
            server.TickNet();
            var timer = server.gameTimer;
            var perTick = server.serverTimePerTick;
            var counted = new[] { a, b, 0 };
            var expectAdvance = !counted.Any(x => x > 90);
            var factor = 1f + Math.Min(counted.Max() / 60f, 2f);

            server.realTime = 100;
            var advanced = server.ClockStep();

            Assert.That(advanced, Is.EqualTo(expectAdvance), $"{a} {b}");
            Assert.That(server.gameTimer, Is.EqualTo(timer + (expectAdvance ? 1 : 0)));
            Assert.That(server.realTime, Is.EqualTo(100 - perTick * factor).Within(1e-4));
            server.RaiseEverySecond();
        }

        for (var i = 0; i < 12; i++)
        {
            Report(server, alice, 60);
            server.realTime = 100;
            Assert.That(server.ClockStep(), Is.True);
            Assert.That(server.realTime, Is.EqualTo(100 - MultiplayerServer.StandardTimePerTick * 2f).Within(1e-4));
            server.RaiseEverySecond();
        }
    }

    [Test]
    public void SkippedPlayer_DoesNotChangeTheClockEither()
    {
        policy.Skip(alice, LagPolicy.RuleName, false);
        Report(server, alice, 5000);
        server.serverTimePerTick = 20;
        server.realTime = 100;
        Assert.That(server.ClockStep(), Is.True);
        Assert.That(server.realTime, Is.EqualTo(80).Within(1e-6));
    }

    [Test]
    public void AHostedGame_SendsNothing()
    {
        var hosted = TestServers.Hosted("host");
        var a = TestServers.AddPlayingPlayer(hosted, "alice");
        var b = TestServers.AddPlayingPlayer(hosted, "bob");
        for (var s = 0; s < 15; s++)
        {
            Report(hosted, a, 60);
            Report(hosted, b, 0);
            hosted.realTime = 100;
            hosted.ClockStep();
            hosted.RaiseEverySecond();
        }

        Assert.That(info.Any(l => l.Contains("speed until")), Is.False);
    }

    // One second of five steps with its own report per step: the first steps over the pause limit, the rest below it.
    private void MixedSecond(int heldSteps, int heldBehind, int slowBehind)
    {
        Report(server, bob, 0);
        Report(server, carol, 0);
        for (var i = 0; i < 5; i++)
        {
            Report(server, alice, i < heldSteps ? heldBehind : slowBehind);
            SetTimePerTick();
            server.realTime = 100;
            server.ClockStep();
        }

        server.RaiseEverySecond();
    }

    [Test]
    public void ASecondWithOneHeldStep_CountsAsSlow_AndNamesTheLaggard()
    {
        for (var s = 0; s < 60; s++) MixedSecond(1, 95, 85);

        // The mean speed: one step at 0 % and four at 41 %.
        var lines = Chat(bob).Where(l => l.Contains("speed until")).ToList();
        Assert.That(lines, Has.Count.EqualTo(1));
        Assert.That(lines[0], Does.StartWith("alice is 95 ticks behind. The game runs at 33% speed"));
        Assert.That(info.Where(l => l.Contains("speed until")), Is.EqualTo(new[] { "Lag: " + lines[0] }));
    }

    [Test]
    public void AMajorityHeldSecond_GetsNoNotice()
    {
        for (var s = 0; s < 15; s++) MixedSecond(3, 95, 85);
        Assert.That(NoticeCount(bob), Is.Zero);
    }

    [Test]
    public void ASecondWithAFastStep_IsNotSlow()
    {
        for (var s = 0; s < 15; s++)
        {
            Report(server, bob, 0);
            Report(server, carol, 0);
            for (var i = 0; i < 5; i++)
            {
                Report(server, alice, i == 0 ? 0 : 85);
                SetTimePerTick();
                server.realTime = 100;
                server.ClockStep();
            }

            server.RaiseEverySecond();
        }

        Assert.That(NoticeCount(bob), Is.Zero);
    }

    [Test]
    public void LagCommand_SaysTheClockStandsStill_WhenTheLastStepDidNotAdvance()
    {
        Seconds(1, 200);
        var console = new PrivateRecordingChatSource();
        server.HandleChatCommand(console, "lag");
        Assert.That(console.Messages[1], Is.EqualTo(LagTexts.ClockStill));
        Assert.That(LagTexts.ClockStill, Is.EqualTo("The game clock stands still."));
    }

    [Test]
    public void LagCommand_PrintsTheClockSpeed()
    {
        Seconds(1, 60);
        var console = new PrivateRecordingChatSource();
        server.HandleChatCommand(console, "lag");

        Assert.That(console.Messages[1], Is.EqualTo(LagTexts.ClockSpeed(50)));
        Assert.That(LagTexts.ClockSpeed(50), Is.EqualTo("The game clock runs at 50% speed."));
    }

    [Test]
    public void LagCommand_PrintsFullSpeedWhenNothingSlowsTheClock()
    {
        Seconds(1, 0);
        var console = new PrivateRecordingChatSource();
        server.HandleChatCommand(console, "lag");

        Assert.That(console.Messages[1], Is.EqualTo(LagTexts.ClockSpeed(100)));
    }
}
