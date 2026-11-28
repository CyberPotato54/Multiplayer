using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class HoldCheckTest
{
    private static readonly DateTime T0 = new(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc);

    private const string Pause6004 = "Offline: sent a pause for map 1 of faction 0 at tick 6004 (hold).";

    private static string Line(int t, int m0, int m1) => $"t={t} w=1:2 m0={m0}:5 m1={m1}:7";

    private static HarnessEvent Playing(int timer) =>
        HarnessEvent.Create(T0, "playing", ("timer", timer.ToString()));

    private static HarnessEvent Connecting() => HarnessEvent.Create(T0, "connecting");

    private static HarnessEvent Done() => HarnessEvent.Create(T0, "done");

    private static HarnessEvent RejoinStep() =>
        HarnessEvent.Create(T0, "step", ("n", "3"), ("verb", "rejoin"), ("ok", "true"));

    /// Digest lines every 100 timers from..to plus the extra timers, in timer order.
    private static List<string> Fill(int from, int to, Func<int, int> m0, Func<int, int> m1, params int[] extra)
    {
        var timers = new SortedSet<int>(extra.Where(t => t >= from && t <= to));
        for (var t = from; t <= to; t += 100)
            timers.Add(t);
        return timers.Select(t => Line(t, m0(t), m1(t))).ToList();
    }

    /// Map 1 as the pause at `pausedAt` leaves it: it rises to the pause, stands, and rises again 600 timers after b's
    /// return at 11,700.
    private static int Held(int t, int pausedAt = 6004) =>
        t <= pausedAt ? t : t < 12300 ? pausedAt : pausedAt + (t - 12300);

    private sealed class Run
    {
        public List<string> A = new();
        public List<string> B = new();
        // As the driver writes them: every process writes `connecting` before its first `playing`.
        public List<HarnessEvent> AEvents = [Connecting(), Playing(100)];
        public List<HarnessEvent> BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(11700)];
        public List<string> Server = new();
        public IReadOnlyList<int> Steps = [12300];
        public int PlanEnd = 20000;
        public List<HeldHash> HeldHashes = new();
        public Func<string, int, IReadOnlyList<KeyValuePair<string, string>>?> Sha = (_, _) => null;

        public HoldResult Check() => HoldCheck.Of(new HoldFacts(
            new Dictionary<string, IReadOnlyList<string>> { ["a"] = A, ["b"] = B },
            Server,
            new Dictionary<string, IReadOnlyList<HarnessEvent>> { ["a"] = AEvents, ["b"] = BEvents },
            new Dictionary<string, IReadOnlyList<int>> { ["a"] = [0], ["b"] = [1] },
            new Dictionary<string, IReadOnlyList<int>> { ["b"] = Steps },
            PlanEnd, HeldHashes, Sha));
    }

    /// b leaves at 6,000 and plays again at 11,700; map 1 follows `m1`.
    private static Run Standard(Func<int, int> m1, string pause, params int[] extra)
    {
        var run = new Run();
        run.A = Fill(0, 16000, t => t, m1, extra);
        run.B = Fill(0, 6000, t => t, m1, extra).Concat(Fill(11700, 16000, t => t, m1, extra)).ToList();
        run.Server.Add(pause);
        return run;
    }

    private static Func<int, int> Step(int a, int b, int c) =>
        t => t < 8400 ? a : t < 9000 ? b : t < 12300 ? c : c + (t - 12300);

    [Test]
    public void SlimDigest_KeepsTheTimerAndTheMapTicksOfLevelZeroLines()
    {
        var lines = new[]
        {
            "t=100 w=1:2 m0=100:5 m1=100:7 pawns=3", "s t=200 m0=1:2", "junk", "t=300 m0=300:5 m1.x=4 m1=250",
            "t=400 w=1:2"
        };

        HoldCheck.SlimDigest(lines).Should().Equal("t=100 m0=100 m1=100", "t=300 m0=300 m1=250", "t=400");
    }

    [Test]
    public void SlimDigest_GivesTheSameResultAsTheFullLines()
    {
        var late = Standard(t => Held(t, 6400), "Offline: sent a pause for map 1 of faction 0 at tick 6400 (hold).");
        var full = late.Check();
        var fullChars = late.A.Sum(l => l.Length);
        late.A = HoldCheck.SlimDigest(late.A).ToList();
        late.B = HoldCheck.SlimDigest(late.B).ToList();

        var slim = late.Check();

        full.Violations.Should().NotBeEmpty();
        slim.Violations.Should().Equal(full.Violations);
        slim.Figures.Should().Equal(full.Figures);
        late.A.Sum(l => l.Length).Should().BeLessThan(fullChars * 4 / 5,
            "the lines shrink to the timer and the map ticks");
    }

    [Test]
    public void PauseInTime_StandingMap_Passes()
    {
        var result = Standard(t => Held(t), Pause6004).Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().ContainSingle();
        var figure = result.Figures[0];
        (figure.Role, figure.MapId, figure.Left, figure.Back, figure.PausedAt).Should().Be(("b", 1, 6000, 11700, 6004));
        figure.Leak.Should().Be(4);
    }

    [Test]
    public void LatePause_IsH1()
    {
        var result = Standard(t => Held(t, 6400), "Offline: sent a pause for map 1 of faction 0 at tick 6400 (hold).")
            .Check();
        result.Violations.Should().Equal("H1: map 1 paused at 6400, 400 timer ticks after 6000");
    }

    [Test]
    public void EmptyGap_CountsFromTheNextPlayer()
    {
        var run = new Run();
        // Both are away from 6,000 on; a plays again at 20,000 and b at 20,500. Nothing advances in between.
        int Frozen(int t) => t <= 6000 ? t : t < 21000 ? 6000 : 6000 + (t - 21000);
        run.A = Fill(0, 5900, t => t, Frozen).Concat(Fill(20000, 24000, t => t, Frozen)).ToList();
        run.B = Fill(0, 6000, t => t, Frozen).Concat(Fill(20500, 24000, t => t, Frozen)).ToList();
        run.AEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(20000)];
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(20500)];
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 5904 (hold).");
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 20010 (start).");
        run.Steps = [21100];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Single(f => f.Role == "b").Leak.Should().Be(10);
    }

    [Test]
    public void EmptyGap_APauseBeforeTheNextPlayersFirstPlaying_HasNoNegativeLeak()
    {
        var run = new Run();
        int Frozen(int t) => t <= 6000 ? t : t < 21000 ? 6000 : 6000 + (t - 21000);
        run.A = Fill(0, 5900, t => t, Frozen).Concat(Fill(20000, 24000, t => t, Frozen)).ToList();
        run.B = Fill(0, 6000, t => t, Frozen).Concat(Fill(20500, 24000, t => t, Frozen)).ToList();
        run.AEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(20000)];
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(20500)];
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 5904 (hold).");
        // The server sends the hold pause when a connects, 39 timers before a's first playing.
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 19961 (hold).");
        run.Steps = [21100];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Single(f => f.Role == "b").Leak.Should().Be(0);
    }

    [Test]
    public void MovingAbsentMap_IsH2()
    {
        var result = Standard(t => t >= 8000 && t < 12300 ? 6005 + (t - 8000) / 100 : Held(t), Pause6004).Check();
        result.Violations.Should()
            .ContainSingle(v => v.StartsWith("H2: map 1 advanced at timer 8000 while its colony"));
    }

    [Test]
    public void RunningAbsentMap_GivesOneH2LineWithACount()
    {
        var result = Standard(t => t >= 8000 && t < 12300 ? 6005 + (t - 8000) / 100 : Held(t), Pause6004).Check();
        result.Violations.Should().ContainSingle()
            .Which.Should().Be("H2: map 1 advanced at timer 8000 while its colony was away (and 36 more lines)");
    }

    [Test]
    public void StepAtAJoinPoint_IsH2r()
    {
        var run = Standard(Step(12042, 12043, 12043), Pause6004, 8399);
        run.Server.Add("Join point started at tick 8400 by HarnessA.");
        run.Server.Add("Timing: join point at tick 8462 (autosave, issuer HarnessA): upload after 80 ms, " +
                       "world bytes 1000, write 4 ms (written).");
        run.Check().Violations.Should().Equal("H2r: map 1 rose from 12042 to 12043 across the join point at 8400");
    }

    [Test]
    public void StepOfTwoAtAJoinPoint_IsH2()
    {
        var run = Standard(Step(12042, 12044, 12044), Pause6004, 8399);
        run.Server.Add("Join point started at tick 8400 by HarnessA.");
        run.Check().Violations.Should().Equal("H2: map 1 advanced at timer 8400 while its colony was away");
    }

    [Test]
    public void LaterLinesAfterAStep_AreNotH2()
    {
        var run = Standard(Step(12042, 12043, 12043), Pause6004, 8399);
        run.Server.Add("Join point started at tick 8400 by HarnessA.");
        var violations = run.Check().Violations;
        violations.Should().ContainSingle(v => v.StartsWith("H2r"));
        violations.Should().NotContain(v => v.StartsWith("H2:"));
    }

    [Test]
    public void RiseAwayFromAReloadTick_IsH2()
    {
        var run = Standard(Step(12042, 12043, 12044), Pause6004, 8399);
        run.Server.Add("Join point started at tick 8400 by HarnessA.");
        var violations = run.Check().Violations;
        violations.Should().Equal("H2r: map 1 rose from 12042 to 12043 across the join point at 8400",
            "H2: map 1 advanced at timer 9000 while its colony was away");
    }

    [Test]
    public void AbortedJoinPoint_StillAReloadTick()
    {
        var run = Standard(Step(12042, 12043, 12043), Pause6004, 8399);
        run.Server.Add("Join point started at tick 8400 by HarnessA.");
        run.Server.Add("Timing: join point started at tick 8400 (autosave, issuer HarnessA) aborted after 20000 ms " +
                       "without an upload.");
        var violations = run.Check().Violations;
        violations.Should().ContainSingle(v => v.StartsWith("H2r") && v.Contains("8400"));
        violations.Should().NotContain(v => v.StartsWith("H2:"));
    }

    [Test]
    public void NoResume_IsH3()
    {
        var result = Standard(_ => 6004, Pause6004).Check();
        result.Violations.Should().Equal("H3: map 1 did not run in the 1200 timers after the speed step at 12300");
    }

    [Test]
    public void NoResume_WhenThePlanEndsFirst_IsNotH3()
    {
        var run = Standard(_ => 6004, Pause6004);
        run.PlanEnd = 13000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should().StartWith("H3 skipped: map 1").And.Contain("12300");
    }

    [Test]
    public void NoSpeedStepAfterTheReturn_IsASkippedH3()
    {
        var run = Standard(_ => 6004, Pause6004);
        run.Steps = [700];
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should()
            .Be("H3 skipped: map 1, no own-map speed step of b within the plan after 11700");
    }

    [Test]
    public void ResumeInsideTheWindow_PassesAndLateResumeIsH3()
    {
        // The map first rises 900 timers after the step at 12,300, or 1,300 after it.
        Standard(t => t < 13100 ? 6004 : 6004 + (t - 13100), Pause6004).Check().Violations.Should().BeEmpty();
        Standard(t => t < 13500 ? 6004 : 6004 + (t - 13500), Pause6004).Check().Violations
            .Should().Equal("H3: map 1 did not run in the 1200 timers after the speed step at 12300");
    }

    [Test]
    public void LonePauseOfAnotherReason_IsNoPause()
    {
        var result = Standard(t => Held(t), "Offline: sent a pause for map 1 of faction 0 at tick 6004 (reassert).")
            .Check();
        result.Violations.Should().Contain("H1: map 1 had no pause between 6000 and 11700");
    }

    [Test]
    public void PauseAfterTheReturn_IsNoPause()
    {
        var result = Standard(t => Held(t), "Offline: sent a pause for map 1 of faction 0 at tick 12000 (hold).")
            .Check();
        result.Violations.Should().Contain("H1: map 1 had no pause between 6000 and 11700");
    }

    [Test]
    public void ExtraPlayingEvent_DoesNotDropALaterAbsence()
    {
        // b plays again at 11,700, an auto catch-up writes a `playing` event at 12,500, then b leaves at 18,000 with
        // map 1 running and no pause, and plays again at 24,000. The pause of the first absence is no pause of the
        // second.
        static int M1(int t) => t <= 6004 ? t : t < 12300 ? 6004 : t - 6296;
        var run = new Run();
        run.A = Fill(0, 30000, t => t, M1);
        run.B = Fill(0, 6000, t => t, M1).Concat(Fill(11700, 18000, t => t, M1))
            .Concat(Fill(24000, 30000, t => t, M1)).ToList();
        run.BEvents =
        [
            Connecting(), Playing(100), Done(), Connecting(), Playing(11700), Playing(12500), Done(), Connecting(),
            Playing(24000)
        ];
        run.Server.Add(Pause6004);
        run.Steps = [];
        run.PlanEnd = 40000;
        var result = run.Check();
        result.Figures.Select(f => (f.Left, f.Back)).Should().Equal((6000, 11700), (18000, 24000));
        result.Violations.Should().Contain("H1: map 1 had no pause between 18000 and 24000");
        result.Violations.Should().Contain(v => v.StartsWith("H2: map 1 advanced at timer 18200")
                                                && v.Contains("more lines"));
    }

    [Test]
    public void InProcessRejoin_IsNoAbsence()
    {
        // b sends `rejoin` while a plays: the client stays connected, no `connecting` is written, the server sends no
        // pause and the map runs. b's digest steps back to the join point and replays.
        var run = new Run();
        run.A = Fill(0, 16000, t => t, t => t);
        run.B = Fill(0, 14000, t => t, t => t).Concat(Fill(12001, 16000, t => t, t => t)).ToList();
        run.AEvents = [Connecting(), Playing(100)];
        run.BEvents = [Connecting(), Playing(100), RejoinStep(), Playing(14100)];
        run.Steps = [];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().BeEmpty();
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RejoinThenQuitAndReturn_OnlyTheReturnIsAnAbsence(bool rejoinStep)
    {
        // b rejoins at 14,000 while a plays (without the step, as the desync window's resync does), quits at 18,000,
        // is paused at 18,004 and returns at 24,000. The rejoin's own `playing` closes its step back.
        static int M1(int t) => t <= 18004 ? t : t < 24600 ? 18004 : 18004 + (t - 24600);
        var run = new Run();
        run.A = Fill(0, 30000, t => t, M1);
        run.B = Fill(0, 14000, t => t, M1).Concat(Fill(12000, 18000, t => t, M1))
            .Concat(Fill(24000, 30000, t => t, M1)).ToList();
        run.BEvents = [Connecting(), Playing(100)];
        if (rejoinStep)
            run.BEvents.Add(RejoinStep());
        run.BEvents.AddRange([Playing(14100), Done(), Connecting(), Playing(24000)]);
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 18004 (hold).");
        run.Steps = [24600];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("b", 1, 18000, 24000, 18004, 4));
    }

    [TestCase(16050)]
    [TestCase(16001)]
    public void RejoinWhileTheOtherIsAway_ThenTheLastQuit_OnlyTheReturnIsAnAbsence(int rejoinPlaying)
    {
        // S3's stretch 3: b is away from 13,200 to 19,210 and its map is held at 13,204. a rejoins at 16,000 while it
        // plays alone; the clock stands during the rejoin, so its `playing` can lie at 16,001, the tick after its last
        // line. a quits at 19,200 as the last player (its quit save's join point starts at 19,150), b returns into the
        // empty server and loads it, a's map is held at 19,212, and a returns at 25,300 while b plays.
        static int M0(int t) => t <= 19212 ? t : t < 25900 ? 19212 : 19212 + (t - 25900);
        static int M1(int t) => t <= 13204 ? t : t < 19810 ? 13204 : 13204 + (t - 19810);
        var run = new Run();
        run.A = Fill(0, 16000, M0, M1).Concat(Fill(13200, 19200, M0, M1)).Concat(Fill(19150, 30000, M0, M1))
            .ToList();
        run.B = Fill(0, 13200, M0, M1).Concat(Fill(19150, 30000, M0, M1)).ToList();
        run.AEvents = [Connecting(), Playing(100), RejoinStep(), Playing(rejoinPlaying), Done(), Connecting(),
            Playing(25300)];
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(19210)];
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 13204 (hold).");
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 19212 (hold).");
        run.Steps = [];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("a", 0, 19200, 25300, 19212, 2),
            new HoldFigure("b", 1, 13200, 19210, 13204, 4));
    }

    [Test]
    public void RejoinInTheFrameOfTheFirstPlaying_IsNoAbsence()
    {
        // b joins and replays from 0; its rejoin step came due during the replay and runs in the frame of its first
        // `playing` (1,055), so its last line is 1,054. The rejoin steps back to 0 and plays at 1,100.
        var run = new Run();
        run.A = Fill(0, 16000, t => t, t => t);
        run.B = Fill(0, 1054, t => t, t => t, 1054).Concat(Fill(0, 16000, t => t, t => t)).ToList();
        run.AEvents = [Connecting(), Playing(44)];
        run.BEvents = [Connecting(), Playing(1055), RejoinStep(), Playing(1100)];
        run.Steps = [];
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().BeEmpty();
    }

    [Test]
    public void RejoinInTheFrameOfAReturn_IsNoSecondAbsence()
    {
        // b quits at 6,000 and returns at 11,700, loading a join point at 11,600. Its rejoin step came due during the
        // replay and runs in the frame of that `playing`, so its last line is 11,699; it steps back to 11,600 and plays
        // at 11,760.
        var run = Standard(t => Held(t), Pause6004);
        run.B = Fill(0, 6000, t => t, t => Held(t)).Concat(Fill(11600, 11699, t => t, t => Held(t), 11699))
            .Concat(Fill(11600, 16000, t => t, t => Held(t))).ToList();
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(11700), RejoinStep(), Playing(11760)];
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("b", 1, 6000, 11700, 6004, 4));
    }

    [TestCase(18000)]
    [TestCase(18001)]
    public void CatchUpEndingInTheFrameOfAQuit_ClosesNoBreak(int catchUp)
    {
        // b rejoins at 10,000. Its catch-up after a stall ends at 18,000 and its quit runs a tick later, or the
        // catch-up ends at 18,001 and its quit step, which came due during the catch-up, runs in that frame. Either
        // way its last line is 18,000. The catch-up's `playing` lies at most one tick above the leave and has no
        // `connecting` or `rejoin` step before it: the return at 24,000 closes the break.
        static int M1(int t) => t <= 18004 ? t : t < 24600 ? 18004 : 18004 + (t - 24600);
        var run = new Run();
        run.A = Fill(0, 30000, t => t, M1);
        run.B = Fill(0, 10000, t => t, M1).Concat(Fill(8000, 18000, t => t, M1)).Concat(Fill(24000, 30000, t => t, M1))
            .ToList();
        run.BEvents =
        [
            Connecting(), Playing(100), RejoinStep(), Playing(10050),
            HarnessEvent.Create(T0, "stall", ("seconds", "40"), ("timer", "17000")), Playing(catchUp), Done(),
            Connecting(), Playing(24000)
        ];
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 18004 (hold).");
        run.Steps = [24600];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("b", 1, 18000, 24000, 18004, 4));
    }

    [Test]
    public void ServerRestartWithTheClientsIn_EveryRoleIsAway()
    {
        // The restart run's shape: both last ran 9,059, the server saved its log at 9,065 and started again from its
        // join point at 0, and both connected again from the same process and replayed from 0. a plays at 9,065 and b
        // at 9,687; both colonies get their start pause when the clock moves.
        static int M0(int t) => t <= 9066 ? t : t < 9700 ? 9066 : 9066 + (t - 9700);
        static int M1(int t) => t <= 9066 ? t : t < 10300 ? 9066 : 9066 + (t - 10300);
        var run = new Run();
        run.A = Fill(0, 9059, M0, M1, 9059).Concat(Fill(0, 20000, M0, M1)).ToList();
        run.B = Fill(0, 9059, M0, M1, 9059).Concat(Fill(0, 20000, M0, M1)).ToList();
        run.AEvents =
        [
            Connecting(), Playing(43), HarnessEvent.Create(T0, "step", ("n", "3"), ("verb", "connect"), ("ok", "true")),
            Connecting(), Playing(9065)
        ];
        run.BEvents = [Connecting(), Playing(1052), Connecting(), Playing(9687)];
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 9066 (start).");
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 9066 (start).");
        run.Steps = [10300];
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("a", 0, 9059, 9065, 9066, 1),
            new HoldFigure("b", 1, 9059, 9687, 9066, 1));
    }

    [Test]
    public void ServerRestartInAnEmptyGap_CountsFromTheFirstReturn()
    {
        // S2's shape after an earlier absence of a (1,200 to 3,000). a quits at 5,000 while b plays; b quits at 6,000
        // as the last player (its quit save's join point starts at 5,950) and the clock stands at 6,001. The server
        // restarts in the gap. a returns first at 6,001, b's map gets its start pause at 6,003 and b returns at 6,600.
        // b's leak counts from a's return at 6,001; a's earlier return at 3,000 is not the gap's first player.
        static int M0(int t) => t <= 1204 ? t : t < 3600 ? 1204 : t <= 5004 ? 1204 + (t - 3600)
            : t < 6600 ? 2608 : 2608 + (t - 6600);
        static int M1(int t) => t <= 6003 ? t : t < 7200 ? 6003 : 6003 + (t - 7200);
        var run = new Run();
        run.A = Fill(0, 1200, M0, M1).Concat(Fill(600, 5000, M0, M1)).Concat(Fill(5950, 20000, M0, M1)).ToList();
        run.B = Fill(0, 6000, M0, M1).Concat(Fill(5950, 20000, M0, M1)).ToList();
        run.AEvents = [Connecting(), Playing(44), Done(), Connecting(), Playing(3000), Done(), Connecting(),
            Playing(6001)];
        run.BEvents = [Connecting(), Playing(1055), Done(), Connecting(), Playing(6600)];
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 1204 (hold).");
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 5004 (hold).");
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 6003 (start).");
        run.Steps = [7200];
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("a", 0, 1200, 3000, 1204, 4),
            new HoldFigure("a", 0, 5000, 6001, 5004, 4), new HoldFigure("b", 1, 6000, 6600, 6003, 2));
    }

    [Test]
    public void LeaveShorterThanTheOldFloor_IsFoundAtOneLinePerTimer()
    {
        // One line per timer. b leaves at 6,000 and the next line is 6,003: a gap of 3, just above twice the stride.
        var run = new Run();
        for (var t = 0; t <= 6000; t++) run.B.Add(Line(t, t, t));
        for (var t = 6003; t <= 6100; t++) run.B.Add(Line(t, t, t));
        run.A = Enumerable.Range(0, 6101).Select(t => Line(t, t, t)).ToList();
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(6003)];
        run.Steps = [];
        var result = run.Check();
        result.Figures.Should().ContainSingle().Which.Should().Match<HoldFigure>(f => f.Left == 6000 && f.Back == 6003);
    }

    [Test]
    public void ReloadBetweenTheLeaveAndThePause_DoesNotMaskARunningMap()
    {
        // The reload at 6,002 lies after the leave at 6,000 but before the pause at 6,004: it counts from the pause, so
        // the first line after the pause is the reference.
        var run = Standard(t => t <= 6004 ? t : t < 12300 ? 6004 + (t - 6004) / 100 : 9000 + (t - 12300), Pause6004,
            6004);
        run.Server.Add("Join point started at tick 6002 by HarnessA.");
        run.Check().Violations.Should().Contain(v => v.StartsWith("H2: map 1 advanced at timer 6200"));
    }

    [TestCase(5001)]
    [TestCase(5004)]
    public void ReturnIntoAnEmptyServer_PauseAtOrJustAfterTheReturn_Passes(int pauseTick)
    {
        // b is away from 1,000 to 20,000. a plays alone, quits at 5,000 and returns: its digest restarts at 4,001
        // and its `playing` timer is 5,001. The server clock stands, so the pause comes at 5,001 or a few ticks after.
        var run = new Run();
        run.A = Fill(0, 5000, t => t, t => 1004).Concat(Fill(4001, 8001, t => t, t => 1004)).ToList();
        run.B = Fill(0, 1000, t => t, t => Math.Min(t, 1004)).Concat(Fill(20000, 21000, t => t, t => 1004)).ToList();
        run.AEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(5001)];
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(20000)];
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 1004 (hold).");
        run.Server.Add($"Offline: sent a pause for map 0 of faction 0 at tick {pauseTick} (hold).");
        run.Steps = [];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Single(f => f.Role == "a").PausedAt.Should().Be(pauseTick);
    }

    [Test]
    public void ReturnAtTheTickAfterItsLeave_ClosesItsOwnBreak()
    {
        // b is away from 1,000 to 20,000. a plays alone, quits at 5,000 and returns at 5,001, then quits at 8,000 and
        // returns at 8,001: the clock stood both times, so each return lies one tick above its leave.
        var run = new Run();
        run.A = Fill(0, 5000, t => t, t => 1004).Concat(Fill(4001, 8000, t => t, t => 1004, 8000))
            .Concat(Fill(7001, 12001, t => t, t => 1004)).ToList();
        run.B = Fill(0, 1000, t => t, t => Math.Min(t, 1004)).Concat(Fill(20000, 21000, t => t, t => 1004)).ToList();
        run.AEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(5001), Done(), Connecting(),
            Playing(8001)];
        run.BEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(20000)];
        run.Server.Add("Offline: sent a pause for map 1 of faction 0 at tick 1004 (hold).");
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 5002 (hold).");
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 8002 (hold).");
        run.Steps = [];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Figures.Should().Equal(new HoldFigure("a", 0, 5000, 5001, 5002, 1),
            new HoldFigure("a", 0, 8000, 8001, 8002, 1), new HoldFigure("b", 1, 1000, 20000, 1004, 4));
    }

    [Test]
    public void ReturnThatReloadsBelowTheLeave_IsFoundByTheStepBack()
    {
        // Real digests have one line per timer. a quits at 14,000, is paused at 14,004, returns, replays from 12,001
        // and plays again at 14,200: the only sign of the leave is the timer stepping back.
        var run = new Run();
        static int Held14004(int t) => t < 14200 ? Math.Min(t, 14004) : t;
        run.A = Fill(0, 14000, Held14004, t => t).Concat(Fill(12001, 20000, Held14004, t => t)).ToList();
        run.B = Fill(0, 20000, Held14004, t => t);
        run.AEvents = [Connecting(), Playing(100), Done(), Connecting(), Playing(14200)];
        run.BEvents = [Connecting(), Playing(100)];
        run.Server.Add("Offline: sent a pause for map 0 of faction 0 at tick 14004 (hold).");
        run.Steps = [];
        run.PlanEnd = 30000;
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        var figure = result.Figures.Should().ContainSingle().Subject;
        (figure.Role, figure.Left, figure.Back, figure.PausedAt, figure.Leak)
            .Should().Be(("a", 14000, 14200, 14004, 4));
    }

    [Test]
    public void LevelOneLines_AreNotLevelZeroTimers()
    {
        // A sampled `s t=` line repeats its timer every 600 timers; read as level 0 it would break the digest.
        static List<string> Sampled(List<string> lines) => lines.SelectMany(l =>
            int.Parse(l.Split(' ')[0].Substring(2)) % 600 == 0 ? new[] { l, "s " + l.Split(' ')[0] + " m0.things=3" }
                : new[] { l }).ToList();

        var expected = Standard(t => Held(t), Pause6004).Check();
        var sampled = Standard(t => Held(t), Pause6004);
        sampled.A = Sampled(sampled.A);
        sampled.B = Sampled(sampled.B);
        sampled.A.Should().Contain(l => l.StartsWith("s t=600 "));
        var result = sampled.Check();
        result.Violations.Should().Equal(expected.Violations).And.BeEmpty();
        result.Figures.Should().Equal(expected.Figures);
    }

    [Test]
    public void SpeedStepBeforeTheAbsence_IsNotTheResumeStep()
    {
        var run = Standard(_ => 6004, Pause6004);
        run.Steps = [3000, 12300];
        run.Check().Violations.Should()
            .Equal("H3: map 1 did not run in the 1200 timers after the speed step at 12300");
    }

    private static Run WithJoinPoints(params int[] ticks)
    {
        var run = Standard(t => Held(t), Pause6004);
        foreach (var t in ticks)
            run.Server.Add($"Join point started at tick {t} by HarnessA.");
        run.Sha = (role, tick) => role != "a" ? null : tick == 7000
            ? new[]
            {
                new KeyValuePair<string, string>("maps/1/compressedPlantsDeflate", "aa"),
                new KeyValuePair<string, string>("maps/0/colonists", "11"),
                new KeyValuePair<string, string>("world/factions", "1")
            }
            : new[]
            {
                new KeyValuePair<string, string>("maps/1/compressedPlantsDeflate", "bb"),
                new KeyValuePair<string, string>("maps/0/colonists", "22"),
                new KeyValuePair<string, string>("world/factions", "1")
            };
        return run;
    }

    [Test]
    public void HeldHashDiffers_IsH4()
    {
        var run = WithJoinPoints(6600, 8400);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var violations = run.Check().Violations;
        violations.Should().ContainSingle();
        violations[0].Should().Contain("maps/1/compressedPlantsDeflate").And.StartWith("H4");
    }

    [Test]
    public void HeldHashWithoutReload_IsSkipped()
    {
        var run = WithJoinPoints(8400);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should().Contain("skipped");
    }

    [Test]
    public void HeldHashWithAReloadOnlyBefore_IsSkipped()
    {
        var run = WithJoinPoints(6600);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should().Contain("lacks a join point reload");
    }

    [Test]
    public void HeldHashInAnAbsenceWithoutAPause_SaysSo()
    {
        var run = WithJoinPoints(6600, 8400);
        run.Server.Remove(Pause6004);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var result = run.Check();
        result.Skipped.Should().ContainSingle().Which.Should()
            .Be("H4 skipped: held hash of a for map 1 at 7000 and 9000 lies inside the absence of the colony, " +
                "which had no pause (L425)");
    }

    [Test]
    public void HeldHashInAnAbsenceWhoseOnlyPauseCameAfterIt_NamesThePause()
    {
        const string late = "Offline: sent a pause for map 1 of faction 0 at tick 7500 (hold).";
        var run = Standard(t => Held(t, 7500), late);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var result = run.Check();
        result.Skipped.Should().ContainSingle().Which.Should()
            .Be("H4 skipped: held hash of a for map 1 at 7000 and 9000 lies inside the absence of the colony, " +
                "before its pause at 7500");
        result.Missing.Should().BeEmpty();
    }

    [Test]
    public void HeldHashWithoutAFile_IsMissingNotSkipped()
    {
        var run = WithJoinPoints(6600, 8400);
        run.Sha = (_, _) => null;
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().BeEmpty();
        result.Missing.Should().ContainSingle().Which.Should().StartWith("H4 missing").And.Contain("7000");
    }

    [Test]
    public void HeldHashWithoutTheFirstFileOnly_IsMissing()
    {
        var run = WithJoinPoints(6600, 8400);
        var sha = run.Sha;
        run.Sha = (role, tick) => tick == 7000 ? null : sha(role, tick);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Missing.Should()
            .Equal("H4 missing: held hash of a for map 1 at 7000 and 9000 has no hash file for 7000");
    }

    [Test]
    public void HeldHashOutside_IsSkipped()
    {
        var run = WithJoinPoints(6600, 8400);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 12000));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should().Contain("skipped");
    }

    // A required pair (R-INCIDENT-HELD's) that H4 cannot judge is missing, so the run is inconclusive, not a pass.
    [Test]
    public void RequiredHeldHashThatCannotBeJudged_IsMissingNotSkipped()
    {
        var run = WithJoinPoints(6600, 8400);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 12000, Required: true));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Skipped.Should().NotContain(s => s.StartsWith("H4", StringComparison.Ordinal));
        result.Missing.Should().Equal("H4 missing: held hash of a for map 1 at 7000 and 12000 lies outside the " +
                                      "absence of the colony, and the row requires the pair");

        var judged = WithJoinPoints(6600, 8400);
        judged.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000, Required: true));
        judged.Check().Violations.Should().ContainSingle().Which.Should().StartWith("H4");

        var noReloads = WithJoinPoints(8400);
        noReloads.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000, Required: true));
        var unjudged = noReloads.Check();
        unjudged.Skipped.Should().NotContain(s => s.StartsWith("H4", StringComparison.Ordinal));
        unjudged.Missing.Should().ContainSingle().Which.Should().Contain("lacks a join point reload");
    }

    // I-1 (review of 6371463c): a missing or late pause is H1's to judge. A required pair then stays skipped, so the
    // run keeps H1's `fail hold` instead of becoming `inconclusive hold-missing` (Verdict.Decide looks at inconclusive
    // reasons before hold violations).
    [Test]
    public void RequiredHeldHash_WithoutAPause_KeepsTheH1Failure()
    {
        var run = WithJoinPoints(6600, 8400);
        run.Server.Remove(Pause6004);
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000, Required: true));
        var result = run.Check();
        result.Violations.Should().Contain("H1: map 1 had no pause between 6000 and 11700");
        result.Missing.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should().Contain("which had no pause");
    }

    [Test]
    public void RequiredHeldHash_WithALatePause_KeepsTheH1Failure()
    {
        const string late = "Offline: sent a pause for map 1 of faction 0 at tick 7500 (hold).";
        var run = Standard(t => Held(t, 7500), late);
        run.Server.Add("Join point started at tick 6600 by HarnessA.");
        run.Server.Add("Join point started at tick 8400 by HarnessA.");
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000, Required: true));
        var result = run.Check();
        result.Violations.Should().Contain(v => v.StartsWith("H1: map 1 paused at 7500", StringComparison.Ordinal));
        result.Missing.Should().BeEmpty();
        result.Skipped.Should().ContainSingle().Which.Should().Contain("before its pause at 7500");
    }

    // M-3: a hash file without one element of the held map proves nothing, so the pair is missing, required or not.
    [TestCase(true)]
    [TestCase(false)]
    public void HeldHash_WithoutMapElements_IsMissing(bool required)
    {
        var run = WithJoinPoints(6600, 8400);
        run.Sha = (role, tick) => role != "a" ? null : new[]
        {
            new KeyValuePair<string, string>("maps/0/colonists", tick.ToString()),
            new KeyValuePair<string, string>("world/factions", "1")
        };
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000, Required: required));
        var result = run.Check();
        result.Violations.Should().BeEmpty();
        result.Missing.Should().Equal("H4 missing: held hash of a for map 1 at 7000 and 9000 has no maps/1/ element " +
                                      "in save-7000 or save-9000");
    }

    // N-1 (re-review of 23ff2a3d): a held map in one hash file only is a change, not a missing pair: H4 fails the run
    // (`fail hold`), whichever file lacks it.
    [TestCase(true)]
    [TestCase(false)]
    public void HeldHash_WithTheMapInOneFileOnly_IsAViolation(bool inFirst)
    {
        var run = WithJoinPoints(6600, 8400);
        run.Sha = (role, tick) => role != "a" ? null : (tick == 7000) == inFirst
            ? new[]
            {
                new KeyValuePair<string, string>("maps/1/things", "aa"),
                new KeyValuePair<string, string>("maps/0/colonists", "11")
            }
            : new[] { new KeyValuePair<string, string>("maps/0/colonists", "11") };
        run.HeldHashes.Add(new HeldHash("a", 1, 7000, 9000, Required: true));
        var result = run.Check();
        result.Missing.Should().BeEmpty();
        result.Violations.Should().ContainSingle().Which.Should()
            .StartWith("H4: maps/1/things differs between save-7000 and save-9000 of a");
    }

    private static PlanStep PlanStepOf(PlanCondition condition, params string[] words) =>
        new(condition, words[0], words.Skip(1).ToList());

    private static PlanCondition At(int n) => new(ConditionKind.TimerAtLeast, n);

    private static PlanCondition After(int n) => new(ConditionKind.TimerAfter, n);

    [Test]
    public void SpeedTimers_ResolveRelativeStepsAgainstThePlayingTimer()
    {
        var plan = new Plan("b", "e", [
            PlanStepOf(new PlanCondition(ConditionKind.Playing), "join-faction"),
            PlanStepOf(After(600), "speed", "3", "1"),
            PlanStepOf(At(15000), "speed", "3", "colony"),
            PlanStepOf(After(100), "speed", "0", "1"),
            PlanStepOf(After(100), "speed", "3"),
            PlanStepOf(After(100), "speed", "3", "0"),
            PlanStepOf(After(100), "speed", "3", "1"),
        ]);
        HoldCheck.SpeedTimers([plan], [Playing(11700)], [1]).Should().Equal(12300, 15000, 15400);
    }

    [Test]
    public void SpeedTimers_TakeTheRestartPlanFromTheNextProcess()
    {
        var first = new Plan("b", "e", [PlanStepOf(After(600), "speed", "3", "1")]);
        var second = new Plan("b", "e", [PlanStepOf(After(600), "speed", "3", "1")]);
        HoldCheck.SpeedTimers([first, second], [Connecting(), Playing(100), Done(), Connecting(), Playing(11700)], [1])
            .Should().Equal(700, 12300);
    }

    [Test]
    public void SpeedTimers_APlanThatNeverPlayedGivesNone()
    {
        var plan = new Plan("b", "e", [PlanStepOf(After(600), "speed", "3", "1")]);
        HoldCheck.SpeedTimers([plan], [Connecting()], [1]).Should().BeEmpty();
    }

    private static PlanStep Playing_(params string[] words) =>
        PlanStepOf(new PlanCondition(ConditionKind.Playing), words);

    private static PlanStep TickAt(int n, params string[] words) =>
        PlanStepOf(new PlanCondition(ConditionKind.TickEquals, n), words);

    [Test]
    public void SpeedTimers_ATickStepBeforeARelativeStepDoesNotMoveTheCursor()
    {
        // PlanRunner takes tick steps out of the sequence, so the relative step counts from the playing step.
        var plan = new Plan("b", "e", [
            Playing_("join-faction", "18"),
            TickAt(25000, "savehash"),
            PlanStepOf(After(600), "speed", "2", "1"),
        ]);
        HoldCheck.SpeedTimers([plan], [Playing(10900)], [1]).Should().Equal(11500);
    }

    [Test]
    public void SpeedTimers_APlayingStepAfterARelativeStepKeepsTheCursor()
    {
        var plan = new Plan("b", "e", [
            Playing_("join-faction"),
            PlanStepOf(After(600), "speed", "2"),
            Playing_("speed", "2", "1"),
        ]);
        HoldCheck.SpeedTimers([plan], [Playing(10300)], [1]).Should().Equal(10900);
    }

    [Test]
    public void SpeedTimers_AnAtLeastStepBelowTheCursorKeepsTheCursor()
    {
        var plan = new Plan("b", "e", [
            PlanStepOf(After(600), "speed", "3", "0"),
            PlanStepOf(At(5000), "speed", "3", "1"),
        ]);
        HoldCheck.SpeedTimers([plan], [Playing(10000)], [1]).Should().Equal(10600);
    }

    [Test]
    public void SpeedTimers_ASecondPlayingEventOfASegmentDoesNotMoveTheStart()
    {
        var plan = new Plan("b", "e", [PlanStepOf(After(600), "speed", "3", "1")]);
        HoldCheck.SpeedTimers([plan], [Connecting(), Playing(100), Playing(9000)], [1]).Should().Equal(700);
    }

    // Item 4 part 3: the leave hold pauses a colony when its last player asks for the quit save, before their last digest
    // line, so the pause window of an absence that a quit-save step began starts at that step's timer.
    private static HarnessEvent QuitSave(int timer) =>
        HarnessEvent.Create(T0, "quit-save", ("timer", timer.ToString()));

    // b asks for its quit save at 5,900; the server holds its colony at once and pauses map 1 at 5,910, before b's last
    // digest line at 6,000.
    private static Run LeaveRun(string pause)
    {
        var run = Standard(t => Held(t, 5910), pause);
        run.BEvents = [Connecting(), Playing(100), QuitSave(5900), Done(), Connecting(), Playing(11700)];
        return run;
    }

    [Test]
    public void ALeavePause_FromTheQuitSaveOn_Passes_WithLeakZero()
    {
        var result = LeaveRun("Offline: sent a pause for map 1 of faction 0 at tick 5910 (leave).").Check();
        result.Violations.Should().BeEmpty();
        var figure = result.Figures.Single();
        (figure.Left, figure.PausedAt, figure.Leak).Should().Be((6000, 5910, 0));
    }

    [Test]
    public void ALeavePause_BeforeTheQuitSave_IsNoPause()
    {
        var run = LeaveRun("Offline: sent a pause for map 1 of faction 0 at tick 5890 (leave).");
        run.Check().Violations.Should().Contain("H1: map 1 had no pause between 6000 and 11700");
    }

    [Test]
    public void WithoutAQuitSave_TheWindowStillStartsAtTheLeave()
    {
        var run = Standard(t => Held(t, 5910), "Offline: sent a pause for map 1 of faction 0 at tick 5910 (leave).");
        run.Check().Violations.Should().Contain("H1: map 1 had no pause between 6000 and 11700");
    }

    // A quit-save of an earlier session (before the playing event of the session the role left) does not move the window.
    [Test]
    public void AQuitSaveOfAnEarlierSession_DoesNotMoveTheWindow()
    {
        var run = Standard(t => Held(t, 5910), "Offline: sent a pause for map 1 of faction 0 at tick 5910 (leave).");
        run.BEvents = [Connecting(), Playing(50), QuitSave(60), Done(), Connecting(), Playing(100), Done(), Connecting(),
            Playing(11700)];
        run.Check().Violations.Should().Contain("H1: map 1 had no pause between 6000 and 11700");
    }
}
