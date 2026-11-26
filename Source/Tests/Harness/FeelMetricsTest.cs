using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class FeelMetricsTest
{
    private static readonly DateTime T0 = new(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc);

    private static HarnessEvent Ev(double seconds, string name, params (string, string)[] fields) =>
        HarnessEvent.Create(T0.AddSeconds(seconds), name, fields);

    private static HarnessEvent Stop(double endSeconds, int timer, double seconds) =>
        Ev(endSeconds, "stop", ("timer", timer.ToString()), ("seconds", seconds.ToString("F2")), ("longevent", "0"));

    private static HarnessEvent Mark(double seconds, string text) => Ev(seconds, "logmark", ("text", text));

    private static FeelReport Of(IReadOnlyList<HarnessEvent> a, IReadOnlyList<HarnessEvent>? b = null,
        IReadOnlyList<WorldSizeLine>? worlds = null, IReadOnlyList<string>? server = null,
        ResourceBlock? resources = null)
    {
        var events = new Dictionary<string, IReadOnlyList<HarnessEvent>> { ["a"] = a };
        if (b != null)
            events["b"] = b;
        return FeelMetrics.Of(new FeelFacts(events, server ?? [], worlds, resources));
    }

    private static HarnessEvent Maps(double seconds, int timer, int ticks) =>
        Ev(seconds, "maps", MapsLine.Fields(timer, [new MapReading(0, ticks, 3, 6)])
            .Select(f => (f.Key, f.Value)).ToArray());

    private static HarnessEvent TwoMaps(double seconds, int timer, int ticks) =>
        Ev(seconds, "maps", MapsLine.Fields(timer, [new MapReading(0, ticks, 3, 6), new MapReading(1, ticks, 3, 6)])
            .Select(f => (f.Key, f.Value)).ToArray());

    [Test]
    public void StopAtJoin()
    {
        var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(105, 4000, 1.2), Stop(110, 4400, 0.8) };
        var b = new[] { Ev(100, "connecting"), Ev(103, "playing", ("timer", "4000")) };
        var report = Of(a, b);
        report.M1.Should().ContainSingle();
        var join = report.M1[0];
        join.Joiner.Should().Be("b");
        join.Count.Should().Be(2);
        join.SumSeconds.Should().BeApproximately(2.0, 1e-9);
        join.MaxSeconds.Should().BeApproximately(1.2, 1e-9);
        join.Ok.Should().BeTrue();
        report.Findings.Should().BeEmpty();
    }

    [Test]
    public void SingleStopOverFiveSeconds_AtAJoin_IsAFinding()
    {
        var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(108, 4000, 5.5) };
        var b = new[] { Ev(100, "connecting"), Ev(103, "playing", ("timer", "4000")) };
        var report = Of(a, b);
        report.M1.Should().ContainSingle().Which.Ok.Should().BeFalse();
        report.Findings.Should().Equal("feel: M1 stop 5.5 s at the join of b (threshold 5 s)");
    }

    [Test]
    public void StopThatStartsInTheJoinWindowAndEndsAfterIt_IsCounted()
    {
        // The window runs from connecting at 100 s to 30 s after playing at 103 s. The stop starts at 130 s.
        var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(140, 4000, 10.0) };
        var b = new[] { Ev(100, "connecting"), Ev(103, "playing", ("timer", "4000")) };
        Of(a, b).M1.Should().ContainSingle().Which.Count.Should().Be(1);
    }

    [Test]
    public void InProcessRejoin_OpensAJoinWindowAtItsStep()
    {
        var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(108, 4000, 2.0) };
        var b = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Ev(100, "step", ("n", "3"), ("verb", "rejoin"), ("ok", "true")), Ev(103, "playing", ("timer", "4000"))
        };
        var join = Of(a, b).M1.Should().ContainSingle().Subject;
        (join.Joiner, join.Count, join.SumSeconds).Should().Be(("b", 1, 2.0));
    }

    [Test]
    public void ExtraPlayingEvent_DoesNotCountPlayingTimeTwice()
    {
        var a = new[]
        {
            Ev(1, "playing", ("timer", "100")), Ev(400, "playing", ("timer", "9000")), Ev(1000, "done")
        };
        Of(a).M3Share.Should().ContainSingle().Which.PlayingSeconds.Should().BeApproximately(999, 1e-9);
    }

    [Test]
    public void StopAtAQuitSavesJoinPoint_IsToldApart()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Mark(30, "Quit save: asked the server for a join point."),
            Mark(40, "MpTiming join point at timer 12000: total 400 ms"), Stop(41, 12000, 1.0),
            Mark(80, "MpTiming join point at timer 12400: total 400 ms"), Stop(81, 12400, 1.0)
        };
        Of(a).M3.Select(s => (s.Timer, s.Kind)).Should().Equal((12000, "quit save"), (12400, "join point"));
    }

    [Test]
    public void TimerRate_BucketWithTwoWindows_HasNoMedian()
    {
        var a = new[] { Maps(0, 600, 0), Maps(10, 1100, 3000), Maps(20, 1600, 6000) };
        var report = Of(a);
        var bucket = report.M4Timer.Should().ContainSingle().Subject;
        (bucket.Windows, bucket.Median).Should().Be((2, (double?)null));
        report.Findings.Should().NotContain(f => f.Contains("timer ran"));
    }

    [Test]
    public void StopAtAutosave_ByTimer()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Mark(40, "MpTiming autosave at timer 16319: total 400 ms"),
            Stop(41, 16319, 1.0),
            Stop(60, 16400, 1.0)
        };
        var report = Of(a);
        report.M2.Should().ContainSingle().Which.Timer.Should().Be(16319);
        report.M3.Should().BeEmpty();
    }

    [Test]
    public void StopOverThreshold_AddsAFinding()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Mark(40, "MpTiming join point at timer 12000: total 400 ms"),
            Stop(46, 12000, 6.0)
        };
        // The server's L503 carries the completion tick, 62 ticks after the start the client's stop timer names.
        var worlds = new[] { new WorldSizeLine(12062, "autosave", "HarnessA", 80, 1000, 4, "written") };
        var report = Of(a, null, worlds, ["Join point started at tick 12000 by HarnessA."]);
        report.Findings.Should().Contain("feel: M3 stop 6.0 s at join point 12000 (threshold 5 s)");
        report.M3.Should().ContainSingle().Which.Cause.Should().Be("autosave");
    }

    [Test]
    public void Cause_IsTheNextL503AfterTheStart()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Mark(40, "MpTiming join point at timer 12000: total 400 ms"), Stop(41, 12000, 1.0),
            Mark(80, "MpTiming join point at timer 12400: total 400 ms"), Stop(81, 12400, 1.0)
        };
        var worlds = new[]
        {
            new WorldSizeLine(12900, "console", "HarnessA", 80, 1000, 4, "written"),
            new WorldSizeLine(12500, "autosave", "HarnessA", 80, 1000, 4, "written")
        };
        var report = Of(a, null, worlds,
            ["Join point started at tick 12000 by HarnessA.", "Join point started at tick 12400 by HarnessA."]);
        report.M3.Select(s => (s.Timer, s.Cause)).Should().Equal((12000, null), (12400, "autosave"));
    }

    [Test]
    public void StopsOfSeveralJoins_OverEightSecondsInSum_IsAFinding()
    {
        FeelReport Join(double each, int count)
        {
            var a = new List<HarnessEvent>();
            for (var i = 0; i < count; i++)
                a.Add(Stop(105 + i * 3, 4000 + i, each));
            var b = new[] { Ev(100, "connecting"), Ev(103, "playing", ("timer", "4000")) };
            return Of(a, b);
        }

        Join(3.0, 3).Findings.Should().Equal("feel: M1 stops of 9.0 s at the join of b (threshold 8 s)");
        Join(2.0, 4).Findings.Should().BeEmpty();
        Join(2.0, 4).M1[0].Ok.Should().BeTrue();
    }

    [Test]
    public void StopAtAutosave_OverFiveSeconds_IsAFinding()
    {
        FeelReport At(double seconds) => Of([
            Ev(0, "playing", ("timer", "100")), Mark(40, "MpTiming autosave at timer 16319: total 400 ms"),
            Stop(46, 16319, seconds)
        ]);

        At(5.1).Findings.Should().Equal("feel: M2 stop 5.1 s at autosave 16319 (threshold 5 s)");
        At(5.0).Findings.Should().BeEmpty();
    }

    [Test]
    public void JoinAfterAQuitSave_HasATwentySecondLimit()
    {
        FeelReport Return(double seconds, params HarnessEvent[] extra)
        {
            var a = new List<HarnessEvent> { Ev(0, "playing", ("timer", "100")) };
            a.AddRange(extra);
            var b = new[]
            {
                Ev(0, "connecting"), Ev(3, "playing", ("timer", "100")),
                Ev(200, "connecting"), Ev(200 + seconds, "playing", ("timer", "9000"))
            };
            return Of(a, b);
        }

        var quit = Mark(190, "Quit save: ended as Done after 3.2 seconds.");
        Return(25, quit).Findings.Should().Equal("feel: M5 join of b took 25.0 s (threshold 20 s)");
        Return(15, quit).Findings.Should().BeEmpty();
        // Without a quit save, or when an autosave follows it, the replayed stretch allows 60 s.
        Return(25).Findings.Should().BeEmpty();
        Return(25, quit, Mark(195, "MpTiming autosave at timer 5: total 1 ms")).Findings.Should().BeEmpty();
        Return(65).Findings.Should().Equal("feel: M5 join of b took 65.0 s (threshold 60 s)");
        // Only a quit save that ended Done sets the short limit.
        Return(25, Mark(190, "Quit save: ended as Refused after 1.0 seconds.")).Findings.Should().BeEmpty();
    }

    [Test]
    public void StopShare_NeedsTenMinutesOfPlaying()
    {
        FeelReport Hour(double playing) => Of([
            Ev(0, "playing", ("timer", "100")), Mark(5, "MpTiming autosave at timer 1: total 1 ms"),
            Stop(11, 1, 30.0), Ev(playing, "done")
        ]);

        Hour(500).Findings.Should().NotContain(f => f.StartsWith("feel: M3 a's stops took"));
        Hour(700).Findings.Should().Contain(f => f.StartsWith("feel: M3 a's stops took"));
        Hour(500).M3Share.Should().ContainSingle().Which.StoppedSeconds.Should().BeApproximately(30, 1e-9);
    }

    [Test]
    public void Stall_StopAndCatchUp_AreMeasured()
    {
        FeelReport Stall(double stop, double catchUp)
        {
            var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(125, 0, stop) };
            var b = new[]
            {
                Ev(0, "playing", ("timer", "100")), Ev(100, "stall", ("seconds", "40")),
                Ev(145, "catchup", ("seconds", catchUp.ToString("F1")))
            };
            return Of(a, b);
        }

        var over = Stall(23.0, 16.0);
        over.M6.Should().ContainSingle().Which.StopMax.Should().BeApproximately(23.0, 1e-9);
        over.Findings.Should().Contain("feel: M6 stop 23.0 s during the stall of b (threshold 22 s)")
            .And.Contain("feel: M6 catch-up of b took 16.0 s after a 40 s stall (threshold 15 s)");
        Stall(21.0, 14.0).Findings.Should().NotContain(f => f.Contains("M6"));
    }

    [Test]
    public void Memory_Leak_ServerLimitAndHourlyGrowth()
    {
        const long mib = 1048576;
        ResourceBlock Block(double ratio, long serverMib, long lateHour) => new(
            [
                new ProcessFigures("client", 1, T0, 100, null, null, null, ratio, ratio),
                new ProcessFigures("server", 2, T0, 100, new Medians(serverMib * mib, 1), null, null, null, null)
            ],
            [
                new HourBaseline("client", 0, 1, new Medians(100 * mib, 100 * mib)),
                new HourBaseline("client", 3, 1, new Medians(lateHour * mib, lateHour * mib))
            ], []);

        var a = new[] { Ev(0, "playing", ("timer", "1")) };
        Of(a, null, null, null, Block(1.25, 512, 125)).Findings.Should().BeEmpty();
        Of(a, null, null, null, Block(1.26, 513, 126)).Findings.Should().Equal(
            "feel: M9 client process 1 working set grew 1.26 x (threshold 1.25 x)",
            "feel: M9 client process 1 private bytes grew 1.26 x (threshold 1.25 x)",
            "feel: M9 the server held 513 MiB (threshold 512 MiB)",
            "feel: M9 client's fresh-process working set grew from 100 MiB in hour 0 to 126 MiB in hour 3 " +
            "(threshold 1.25 x)",
            "feel: M9 client's fresh-process private bytes grew from 100 MiB in hour 0 to 126 MiB in hour 3 " +
            "(threshold 1.25 x)");
    }

    [Test]
    public void TimerRate_DropsOnlyTheWindowsThatHoldAStop()
    {
        // Four windows at 50 timer ticks a second; the third holds a stop.
        var a = new[]
        {
            Maps(0, 600, 0), Maps(10, 1100, 3000), Maps(20, 1600, 6000), Stop(25, 9999, 1.0), Maps(30, 2100, 9000),
            Maps(40, 2600, 12000)
        };
        var report = Of(a);
        report.Findings.Should().Contain(f => f.Contains("M4") && f.Contains("timer ran 50.0 a second"));
        var bucket = report.M4Timer.Should().ContainSingle().Subject;
        (bucket.Role, bucket.MapId, bucket.Windows, bucket.Median).Should().Be(("a", 0, 3, 50.0));
        report.M4Windows.Should().HaveCount(4);
        report.M4Windows[0].MapPerTimer.Should().BeApproximately(6, 1e-9);
        report.M4Windows[0].WithinRate.Should().BeTrue();
    }

    [Test]
    public void JoinTime_GrowthRule()
    {
        var b = new[]
        {
            Ev(0, "connecting"), Ev(3, "playing", ("timer", "100")),
            Ev(3700, "connecting"), Ev(3710, "playing", ("timer", "9000")),
            Ev(7 * 3600 + 100, "connecting"), Ev(7 * 3600 + 125, "playing", ("timer", "99000"))
        };
        var report = Of([Ev(0, "playing", ("timer", "100"))], b);
        report.Findings.Should().ContainSingle(f => f.StartsWith("feel: M5"))
            .Which.Should().Contain("hour 7").And.Contain("threshold 20.0 s");
        report.M5.Should().HaveCount(2);
    }

    [Test]
    public void SuperfastWindow_NotAMiss()
    {
        // 60 timers a second; 7.5, 11 and 7.5 map ticks a timer tick at speed 3, whose rate is 6 or 12.
        var a = new[]
        {
            Maps(0, 600, 0), Maps(10, 1200, 4500), Maps(20, 1800, 11100), Maps(30, 2400, 15600)
        };
        Of(a).Findings.Should().NotContain(f => f.Contains("M4"));
    }

    [Test]
    public void SlowSuperfastWindow_IsAMiss()
    {
        var a = new[] { Maps(0, 600, 0), Maps(10, 1200, 3000) };
        Of(a).Findings.Should().ContainSingle(f => f.Contains("M4") && f.Contains("speed 3"));
    }

    [Test]
    public void SlowTimer_IsAMiss()
    {
        var a = new[] { Maps(0, 600, 0), Maps(10, 1100, 3000), Maps(20, 1600, 6000), Maps(30, 2100, 9000) };
        Of(a).Findings.Should().Contain(f => f.Contains("M4") && f.Contains("timer ran 50.0 a second"));
    }

    [Test]
    public void LargeWorld_IsFlagged()
    {
        var worlds = new[]
        {
            new WorldSizeLine(10000, "autosave", "HarnessA", 80, 1000000, 4, "written"),
            new WorldSizeLine(226000, "autosave", "HarnessA", 80, 17 * 1048576L, 4, "written")
        };
        var report = Of([Ev(0, "playing", ("timer", "1"))], null, worlds);
        report.Findings.Should().ContainSingle(f => f.StartsWith("feel: M7"));
        report.M7!.GrowthPerHour.Should().BeGreaterThan(0);
        report.M7.HoursToCap.Should().BeGreaterThan(0);
    }

    [Test]
    public void StopShare_OverThreePercentOfAnHour_IsAFinding()
    {
        var a = new List<HarnessEvent> { Ev(0, "playing", ("timer", "100")) };
        for (var i = 0; i < 30; i++)
        {
            a.Add(Mark(100 + i * 100, $"MpTiming autosave at timer {1000 + i}: total 1 ms"));
            a.Add(Stop(105 + i * 100, 1000 + i, 4.0));
        }
        a.Add(Ev(3500, "done"));
        var report = Of(a);
        report.Findings.Should().Contain(f => f.StartsWith("feel: M3 a's stops took") && f.Contains("hour 0"));
        var share = report.M3Share.Should().ContainSingle().Subject;
        (share.Role, share.Hour, share.StoppedSeconds, share.PlayingSeconds).Should().Be(("a", 0, 120.0, 3500.0));
    }

    [Test]
    public void FailedRejoinStep_OpensNoJoinWindow()
    {
        var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(108, 4000, 2.0) };
        var b = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Ev(100, "step", ("n", "3"), ("verb", "rejoin"), ("ok", "false")), Ev(103, "playing", ("timer", "4000"))
        };
        Of(a, b).M1.Should().BeEmpty();
    }

    [Test]
    public void RejoinStepThenConnecting_OpensOneJoinWindow()
    {
        // The rejoin fell back to a reconnect: the window opens at `connecting`, once.
        var a = new[] { Ev(0, "playing", ("timer", "100")), Stop(108, 4000, 2.0) };
        var b = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Ev(100, "step", ("n", "3"), ("verb", "rejoin"), ("ok", "true")), Ev(101, "connecting"),
            Ev(103, "playing", ("timer", "4000"))
        };
        var join = Of(a, b).M1.Should().ContainSingle().Subject;
        join.ConnectingUtc.Should().Be(T0.AddSeconds(101));
    }

    [Test]
    public void StopAtAJoinPoint_CountsInTheHourlyShare()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")), Mark(5, "MpTiming join point at timer 1: total 1 ms"),
            Stop(11, 1, 30.0), Ev(500, "done")
        };
        Of(a).M3Share.Should().ContainSingle().Which.StoppedSeconds.Should().BeApproximately(30, 1e-9);
    }

    [Test]
    public void CatchUpBeforeTheStall_IsNotTheStallsCatchUp()
    {
        var b = new[]
        {
            Ev(0, "playing", ("timer", "100")), Ev(50, "catchup", ("seconds", "99.0")),
            Ev(100, "stall", ("seconds", "40"))
        };
        var report = Of([Ev(0, "playing", ("timer", "100"))], b);
        report.M6.Should().ContainSingle().Which.CatchUpSeconds.Should().BeNull();
        report.Findings.Should().NotContain(f => f.Contains("M6"));
    }

    [Test]
    public void QuitSaveThatGotNoJoinPoint_DoesNotLabelALaterOne()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Mark(30, "Quit save: asked the server for a join point."),
            Mark(35, "Quit save: ended as TimedOut after 20.0 seconds."),
            Ev(60, "connecting"), Ev(63, "playing", ("timer", "200")),
            Mark(80, "MpTiming join point at timer 12400: total 400 ms"), Stop(81, 12400, 1.0)
        };
        Of(a).M3.Should().ContainSingle().Which.Kind.Should().Be("join point");
    }

    [Test]
    public void QuitSaveLabel_EndsAtANewConnectionOrAnEndWithoutAJoinPoint()
    {
        string KindAfter(params HarnessEvent[] between)
        {
            var a = new List<HarnessEvent>
            {
                Ev(0, "playing", ("timer", "100")), Mark(30, "Quit save: asked the server for a join point.")
            };
            a.AddRange(between);
            a.Add(Mark(80, "MpTiming join point at timer 12400: total 400 ms"));
            a.Add(Stop(81, 12400, 1.0));
            return Of(a).M3.Should().ContainSingle().Subject.Kind;
        }

        // The process died in its quit save and a new one connected.
        KindAfter(Ev(60, "connecting"), Ev(63, "playing", ("timer", "200"))).Should().Be("join point");
        // The server dropped the request, so the quit save got no join point.
        KindAfter(Mark(35, "Quit save: ended as TimedOut after 20.0 seconds.")).Should().Be("join point");
        // Another player's join point served the quit save.
        KindAfter(Mark(35, "Quit save: ended as OtherIssuer after 2.0 seconds.")).Should().Be("quit save");
    }

    [Test]
    public void TimeBetweenAQuitAndTheNextProcess_IsNoPlayingTime()
    {
        var a = new[]
        {
            Ev(0, "connecting"), Ev(1, "playing", ("timer", "100")), Ev(500, "done"),
            Ev(900, "boot"), Ev(1000, "connecting"), Ev(1003, "playing", ("timer", "9000")), Ev(1500, "done")
        };
        Of(a).M3Share.Should().ContainSingle().Which.PlayingSeconds.Should().BeApproximately(996, 1e-9);
    }

    [Test]
    public void SlowTimer_OnTwoMaps_IsOneFinding()
    {
        var a = new[]
        {
            TwoMaps(0, 600, 0), TwoMaps(10, 1100, 3000), TwoMaps(20, 1600, 6000), TwoMaps(30, 2100, 9000)
        };
        var report = Of(a);
        report.M4Timer.Select(t => (t.MapId, t.Median)).Should().Equal((0, 50.0), (1, 50.0));
        report.Findings.Where(f => f.Contains("timer ran")).Should().Equal(
            "feel: M4 a's timer ran 50.0 a second in the 10 minutes from 03:00:00 (threshold 54)");
    }

    [Test]
    public void TimerRate_EachBucketStartsTenMinutesAfterTheOneBefore()
    {
        // A reading every 10 s for 21 minutes at 60 timers a second.
        var a = Enumerable.Range(0, 127).Select(i => Maps(i * 10, 600 + i * 600, i * 3600)).ToArray();
        Of(a).M4Timer.Select(t => t.From).Should().Equal(T0, T0.AddMinutes(10), T0.AddMinutes(20));
    }

    [Test]
    public void SlowSuperfastWindows_OnOneMap_AreOneFindingWithTheirCount()
    {
        var a = new[] { Maps(0, 600, 0), Maps(10, 1200, 3000), Maps(20, 1800, 6000) };
        Of(a).Findings.Where(f => f.Contains("map ticks a timer tick")).Should().Equal(
            "feel: M4 a map 0 ran 5.00 map ticks a timer tick at speed 3 between timers 600 and 1200, " +
            "outside 6 to 12 (2 windows)");
    }

    [Test]
    public void Cause_AFarL503_CountsOnlyBeforeAnotherStart()
    {
        FeelReport With(params string[] server) => Of(
            [
                Ev(0, "playing", ("timer", "100")),
                Mark(40, "MpTiming join point at timer 12000: total 400 ms"), Stop(41, 12000, 1.0)
            ], null, [new WorldSizeLine(14500, "console", "HarnessA", 80, 1000, 4, "written")], server);

        // A later started line bounds the search, so an upload of 2,500 ticks still finds its L503.
        With("Join point started at tick 12000 by HarnessA.", "Join point started at tick 20000 by HarnessA.")
            .M3.Should().ContainSingle().Which.Cause.Should().Be("console");
        // With no later start, an L503 more than 2,000 ticks after the start is not taken for that join point.
        With("Join point started at tick 12000 by HarnessA.").M3.Should().ContainSingle().Which.Cause.Should().BeNull();
    }

    [Test]
    public void JoinAfterAQuitSave_TheOtherClientsMarkOfTheSameJoinPoint_KeepsTheShortLimit()
    {
        // b's quit save ended Done at 190 s and a logs the same join point at 191 s. b returns at 200 s and takes 25 s.
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")), Mark(191, "MpTiming join point at timer 9000: total 400 ms")
        };
        var b = new[]
        {
            Ev(0, "connecting"), Ev(3, "playing", ("timer", "100")),
            Mark(190, "Quit save: ended as Done after 3.2 seconds."), Ev(200, "connecting"),
            Ev(225, "playing", ("timer", "9000"))
        };
        Of(a, b).Findings.Should().Contain("feel: M5 join of b took 25.0 s (threshold 20 s)");
    }
}
