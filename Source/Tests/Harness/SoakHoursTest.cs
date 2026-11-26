using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The overnight soak's hourly table (solo sessions plan, section 3.6): the server's clock stops and slow passes, the
/// feel figures cut by hour, and the text and growth lines the lead reads in the morning.
[TestFixture]
public class SoakHoursTest
{
    private static readonly DateTime T0 = new(2026, 11, 17, 22, 0, 0, DateTimeKind.Utc);

    private static TimedLine Line(double seconds, string text) => new(T0.AddSeconds(seconds), text);

    private static HarnessEvent Ev(double seconds, string name, params (string, string)[] fields) =>
        HarnessEvent.Create(T0.AddSeconds(seconds), name, fields);

    private static HarnessEvent Stop(double endSeconds, int timer, double seconds) =>
        Ev(endSeconds, "stop", ("timer", timer.ToString()), ("seconds", seconds.ToString("F2")), ("longevent", "0"));

    private static HarnessEvent Mark(double seconds, string text) => Ev(seconds, "logmark", ("text", text));

    private static FeelReport Feel(IReadOnlyList<HarnessEvent> a, IReadOnlyList<TimedLine>? timed = null,
        IReadOnlyList<WorldSizeLine>? worlds = null, ResourceBlock? resources = null,
        IReadOnlyList<HarnessEvent>? b = null)
    {
        var events = new Dictionary<string, IReadOnlyList<HarnessEvent>> { ["a"] = a };
        if (b != null) events["b"] = b;
        return FeelMetrics.Of(new FeelFacts(events, [], worlds, resources, timed, T0));
    }

    // The server's lines.

    [Test]
    public void ServerHours_CountClockStopsAndSlowPassesByHour()
    {
        var lines = new[]
        {
            Line(10, "Clock stopped at tick 100: waiting for HarnessB."),
            Line(12, "Clock ran again at tick 100 after 2500 ms (waited for HarnessB; join point no)."),
            Line(20, "Clock stopped at tick 400: the server is frozen; a join point is in progress."),
            Line(24, "Clock stop ended at tick 400 after 4000 ms: no player is playing (waited for nobody; " +
                     "join point yes)."),
            Line(30, "Timing: a server loop pass took 80 ms (passes over 50 ms since the last such line: 3)."),
            Line(40, "Timing: a server loop pass took 61 ms (passes over 50 ms since the last such line: 1)."),
            Line(3700, "Clock stopped at tick 9000: no player is within 40 ticks."),
            Line(3703, "Clock ran again at tick 9000 after 1200 ms (waited for nobody; join point no)."),
            Line(9000, "Timing: join point at tick 5 (autosave, issuer HarnessA): upload after 1 ms, world bytes 2, " +
                       "write 3 ms (written).")
        };

        var hours = ServerHours.Of(lines, T0);

        hours.Should().HaveCount(2);
        hours[0].Should().Be(new ServerHourFigure(0, 2, 6.5, 4.0, 2, 4));
        hours[1].Should().Be(new ServerHourFigure(1, 1, 1.2, 1.2, 0, 0));
    }

    [Test]
    public void ServerHours_AreEmptyWithoutLines()
    {
        ServerHours.Of([], T0).Should().BeEmpty();
    }

    // The feel figures carry their times.

    [Test]
    public void Feel_StopsCarryTheirStartAndTheReportItsRunStart()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")),
            Mark(30, "MpTiming autosave at timer 700: total 100 ms"), Stop(32, 700, 1.5)
        };

        var report = Feel(a);

        report.RunStart.Should().Be(T0);
        report.M2.Should().ContainSingle().Which.Utc.Should().Be(T0.AddSeconds(30.5));
    }

    /// Kills the mutant that takes the first event for the run start: here the first event lies an hour into the run.
    [Test]
    public void Feel_CountsHoursFromTheRigsRunStart_NotFromTheFirstEvent()
    {
        var a = new[]
        {
            Ev(3700, "playing", ("timer", "100")),
            Mark(3730, "MpTiming autosave at timer 700: total 100 ms"), Stop(3732, 700, 1.5)
        };

        var report = Feel(a);

        report.RunStart.Should().Be(T0);
        Table(report).Hours.Select(h => h.Hour).Should().Equal(0, 1);
        Table(report).Hours[1].M2.Count.Should().Be(1);
    }

    /// Kills the mutant that drops pair-long from Wanted: the soak table is written for these two scenarios only.
    [Test]
    public void Wanted_NamesTheSoakAndThePairLongRunOnly()
    {
        SoakHours.Wanted("solo-cycles").Should().BeTrue();
        SoakHours.Wanted("pair-long").Should().BeTrue();
        SoakHours.Wanted("pair-run").Should().BeFalse();
        SoakHours.Wanted("solo-hold").Should().BeFalse();
    }

    [Test]
    public void Feel_ReadsTheServersTimedLinesIntoHours()
    {
        var a = new[] { Ev(0, "playing", ("timer", "100")) };
        var timed = new[] { Line(5, "Clock stopped at tick 1: waiting for HarnessB.") };

        Feel(a, timed).ServerHours.Should().ContainSingle().Which.ClockStops.Should().Be(1);
        Feel(a).ServerHours.Should().BeNull();
    }

    // The table.

    private static SoakTable Table(FeelReport feel, ResourceBlock? resources = null,
        IReadOnlyList<WorldSizeLine>? worlds = null) => SoakHours.Of(feel, resources, worlds);

    [Test]
    public void Rows_CoverEveryHourOfTheRun_AndAnEmptyHourStaysABlankRow()
    {
        var a = new List<HarnessEvent> { Ev(0, "playing", ("timer", "100")) };
        a.Add(Mark(30, "MpTiming autosave at timer 700: total 100 ms"));
        a.Add(Stop(31, 700, 2.0));
        a.Add(Mark(60, "MpTiming autosave at timer 1400: total 100 ms"));
        a.Add(Stop(61, 1400, 4.0));
        a.Add(Mark(90, "MpTiming join point at timer 2000: total 100 ms"));
        a.Add(Stop(91, 2000, 1.0));
        a.Add(Ev(200, "done"));
        // Hour 1 has nothing. Hour 2 holds one autosave stop.
        a.Add(Ev(2 * 3600 + 10, "connecting"));
        a.Add(Ev(2 * 3600 + 12, "playing", ("timer", "8000")));
        a.Add(Mark(2 * 3600 + 30, "MpTiming autosave at timer 9000: total 100 ms"));
        a.Add(Stop(2 * 3600 + 31, 9000, 3.0));
        a.Add(Ev(2 * 3600 + 100, "done"));

        var table = Table(Feel(a));

        table.Hours.Select(h => h.Hour).Should().Equal(0, 1, 2);
        table.Hours[0].M2.Should().Be(new KindFigure(2, 3.0, 4.0));
        table.Hours[0].M3JoinPoint.Should().Be(new KindFigure(1, 1.0, 1.0));
        table.Hours[0].M3QuitSave.Should().Be(new KindFigure(0, 0, 0));
        table.Hours[1].M2.Count.Should().Be(0);
        table.Hours[1].PlayingSeconds.Should().Be(0);
        table.Hours[2].M2.Should().Be(new KindFigure(1, 3.0, 3.0));
    }

    [Test]
    public void Rows_CarryTheJoinTimesAndTheShareOfPlayingTime()
    {
        var a = new[]
        {
            Ev(0, "connecting"), Ev(1, "playing", ("timer", "100")), Ev(500, "playing", ("timer", "9000")),
            Ev(3500, "done"), Ev(7300, "connecting"), Ev(7310, "playing", ("timer", "20000")), Ev(7400, "done")
        };
        var b = new[]
        {
            Ev(100, "connecting"), Ev(104, "playing", ("timer", "100")), Ev(3590, "done"),
            Ev(7200, "connecting"), Ev(7212, "playing", ("timer", "20000")), Ev(7400, "done")
        };

        var table = Table(Feel(a, b: b));

        table.Hours[0].M5.Count.Should().Be(0, "the first connecting of a role is not a return");
        table.Hours[2].M5.Should().Be(new KindFigure(2, 11.0, 12.0));
        table.Hours[0].PlayingSeconds.Should().BeGreaterThan(3000);
    }

    [Test]
    public void Rows_CarryTheWorldSizesAndDirectoriesOfTheHour()
    {
        var worlds = new[]
        {
            new WorldSizeLine(1000, "autosave", "HarnessA", 10, 4_000_000, 4, "written") { Utc = T0.AddSeconds(100) },
            new WorldSizeLine(2000, "autosave", "HarnessA", 10, 6_000_000, 4, "written") { Utc = T0.AddSeconds(900) },
            new WorldSizeLine(9000, "autosave", "HarnessA", 10, 7_000_000, 4, "written") { Utc = T0.AddSeconds(4000) },
            new WorldSizeLine(9500, "autosave", "HarnessA", 10, 99_000_000, 4, "failed") { Utc = T0.AddSeconds(4100) }
        };
        var resources = new ResourceBlock([], [], [], [
            new DirHour("server/Saved", 0, 3_000_000), new DirHour("server/Saved", 1, 5_000_000),
            new DirHour("server/history", 0, 700), new DirHour("server/history", 1, 1500)
        ]);
        var a = new[] { Ev(0, "playing", ("timer", "1")), Ev(4200, "done") };

        var table = Table(Feel(a), resources, worlds);

        table.Hours[0].WorldMax.Should().Be(6_000_000);
        table.Hours[0].WorldJoinPoints.Should().Be(2);
        table.Hours[1].WorldMax.Should().Be(7_000_000, "a failed write is not a world size");
        table.Hours[0].Saved.Should().Be(3_000_000);
        table.Hours[1].Saved.Should().Be(5_000_000);
        table.Hours[1].History.Should().Be(1500);
    }

    [Test]
    public void Rows_CarryEachRolesFreshProcessBaseline()
    {
        var resources = new ResourceBlock([],
            [
                new HourBaseline("a", 0, 4, new Medians(1_600L << 20, 1_500L << 20)),
                new HourBaseline("server", 0, 2, new Medians(90L << 20, 80L << 20)),
                new HourBaseline("a", 1, 4, new Medians(1_700L << 20, 1_550L << 20))
            ], []);
        var a = new[] { Ev(0, "playing", ("timer", "1")), Ev(4200, "done") };

        var table = Table(Feel(a), resources);

        table.Hours[0].Baselines.Should().Equal(
            new RoleBaseline("a", 1600, 1500), new RoleBaseline("server", 90, 80));
        table.Hours[1].Baselines.Should().Equal(new RoleBaseline("a", 1700, 1550));
    }

    [Test]
    public void Rows_CarryTheServersClockStopsAndSlowPasses()
    {
        var a = new[] { Ev(0, "playing", ("timer", "1")), Ev(4200, "done") };
        var timed = new[]
        {
            Line(5, "Clock stopped at tick 1: waiting for HarnessB."),
            Line(6, "Clock ran again at tick 1 after 3000 ms (waited for HarnessB; join point no)."),
            Line(3700, "Timing: a server loop pass took 90 ms (passes over 50 ms since the last such line: 5).")
        };

        var table = Table(Feel(a, timed));

        table.Hours[0].ClockStops.Should().Be(1);
        table.Hours[0].StoppedSeconds.Should().Be(3.0);
        table.Hours[1].SlowLines.Should().Be(1);
        table.Hours[1].SlowPasses.Should().Be(5);
    }

    [Test]
    public void Format_PrintsOneLinePerHourUnderAHeader()
    {
        var a = new[]
        {
            Ev(0, "playing", ("timer", "100")), Mark(30, "MpTiming autosave at timer 700: total 100 ms"),
            Stop(31, 700, 2.5), Ev(3000, "done")
        };

        var lines = SoakHours.Format(Table(Feel(a))).ToList();

        lines[0].Should().StartWith("hour");
        lines.Should().Contain(l => l.StartsWith("0 ") && l.Contains("1/2.5/2.5"));
        lines.Count(l => l.Length > 0 && char.IsDigit(l[0])).Should().Be(1);
    }

    // The growth figures for the lead.

    [Test]
    public void Growth_GivesTheFirstAndLastHoursJoinMedianAndMemoryBaselines()
    {
        var a = new[]
        {
            Ev(0, "connecting"), Ev(1, "playing", ("timer", "100")), Ev(50, "done"),
            Ev(100, "connecting"), Ev(110, "playing", ("timer", "1")), Ev(3000, "done"),
            Ev(7300, "connecting"), Ev(7318, "playing", ("timer", "2")), Ev(7400, "done")
        };
        var resources = new ResourceBlock([],
            [
                new HourBaseline("a", 0, 4, new Medians(1_000L << 20, 800L << 20)),
                new HourBaseline("a", 2, 4, new Medians(1_200L << 20, 840L << 20))
            ], []);

        var table = Table(Feel(a, resources: resources), resources);

        table.Growth.Should().Contain("M5 median join 10.0 s in hour 0, 18.0 s in hour 2");
        table.Growth.Should().Contain("M9 a baseline working set 1000 MiB in hour 0, 1200 MiB in hour 2 (1.20 x)");
        table.Growth.Should().Contain("M9 a baseline private bytes 800 MiB in hour 0, 840 MiB in hour 2 (1.05 x)");
    }

    [Test]
    public void Growth_GivesTheWorldGrowthAndTheServerTotals()
    {
        var worlds = new[]
        {
            new WorldSizeLine(1000, "autosave", "HarnessA", 10, 4_000_000, 4, "written") { Utc = T0.AddSeconds(100) },
            new WorldSizeLine(217000, "autosave", "HarnessA", 10, 6_000_000, 4, "written") { Utc = T0.AddSeconds(4000) }
        };
        var a = new[] { Ev(0, "playing", ("timer", "1")), Ev(4200, "done") };
        var timed = new[]
        {
            Line(5, "Clock stopped at tick 1: waiting for HarnessB."),
            Line(3700, "Timing: a server loop pass took 90 ms (passes over 50 ms since the last such line: 5).")
        };

        var table = Table(Feel(a, timed, worlds), worlds: worlds);

        table.Growth.Should().Contain(g => g.StartsWith("M7 world bytes grow 2000000 a timer hour"));
        table.Growth.Should().Contain("server: 1 clock stops, 1 slow pass lines (5 passes over 50 ms)");
    }

    [Test]
    public void Growth_IsEmptyForARunWithoutHours()
    {
        var table = Table(Feel([]));

        table.Hours.Should().BeEmpty();
        table.Growth.Should().BeEmpty();
    }
}
