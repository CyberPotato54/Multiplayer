using System.IO.Compression;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The marks of a plan count from the seed's start timer. A seed opens at the timer where the run that made it ended
/// (state.bin, loaded as the server's gameTimer), and a step `timer >= N` or a console action at tick N compares with
/// the absolute timer; a plan of 18,000 ticks written with absolute marks would find its frame already past on a seed
/// that starts at 20,400.
public partial class ExchangeScenariosTest
{
    private const int Start = 20400;

    private static readonly string[] LegacyOnTheTradeSeed =
    [
        "pair-run", "fault-trace", "fault-count", "fault-state", "joinpoint", "autosave", "rejoin", "restart", "aa",
        "hook-one-sided", "stock-view"
    ];

    private static readonly string[] MarkedEconomyRuns =
    [
        "stock-read", "pods-usable", "stock-paused"
    ];

    private static ScenarioPlan BuildAt(string name, SeedInfo seed, int start, int ticks)
    {
        var at = seed with { StartTimer = start };
        var o = new ScenarioOptions(name, at, RunDir, Ticks: ticks, Facts: AllFacts(),
            DebugMode: name is "stock-read" or "stock-paused");
        return Scenarios.Build(o);
    }

    private static bool IsMark(PlanCondition c) => c.Kind is ConditionKind.TimerAtLeast or ConditionKind.TickEquals;

    // Every step of the shifted plan is the step of the plan from zero, with its timer mark moved by the start.
    private static void AssertShifted(Plan zero, Plan shifted, int start, int ticks, string what)
    {
        shifted.Steps.Should().HaveCount(zero.Steps.Count, what);
        shifted.Role.Should().Be(zero.Role, what);
        shifted.DigestPath.Should().Be(zero.DigestPath, what);
        shifted.Sample.Should().Be(zero.Sample, what);
        var marks = new List<int>();
        for (var i = 0; i < zero.Steps.Count; i++)
        {
            var z = zero.Steps[i];
            var s = shifted.Steps[i];
            s.Verb.Should().Be(z.Verb, what);
            s.Args.Should().Equal(z.Args, what);
            s.Condition.Kind.Should().Be(z.Condition.Kind, what);
            s.Condition.Name.Should().Be(z.Condition.Name, what);
            if (IsMark(z.Condition))
            {
                s.Condition.Number.Should().Be(z.Condition.Number + start, $"{what}: step {i + 1} {z.Verb}");
                s.Condition.Number.Should().BeInRange(start, start + ticks, $"{what}: step {i + 1} {z.Verb}");
                marks.Add(s.Condition.Number);
            }
            else
                s.Condition.Number.Should().Be(z.Condition.Number, what);
        }

        // The marks that were in order are still in order.
        marks.Should().Equal(zero.Steps.Where(x => IsMark(x.Condition)).Select(x => x.Condition.Number + start), what);
    }

    private static void AssertActionsShifted(ScenarioPlan zero, ScenarioPlan shifted, int start, int ticks, string what)
    {
        shifted.Actions.Should().HaveCount(zero.Actions.Count, what);
        for (var i = 0; i < zero.Actions.Count; i++)
            switch (zero.Actions[i])
            {
                case ConsoleAt z:
                    var s = shifted.Actions[i].Should().BeOfType<ConsoleAt>(what).Subject;
                    s.Command.Should().Be(z.Command, what);
                    s.Tick.Should().Be(z.Tick + start, what);
                    s.Tick.Should().BeInRange(start, start + ticks, what);
                    break;
                case RestartInstanceAfterQuit z:
                    var r = shifted.Actions[i].Should().BeOfType<RestartInstanceAfterQuit>(what).Subject;
                    r.Role.Should().Be(z.Role, what);
                    AssertShifted(z.Plan, r.Plan, start, ticks, what + " (restart plan)");
                    break;
                default:
                    shifted.Actions[i].Should().Be(zero.Actions[i], what);
                    break;
            }
    }

    [Test]
    public void ASeedStartingAt20400_GetsEveryMarkOfTheEconomyRunsInOrderAndInRange()
    {
        foreach (var seed in new[] { Trade, TradeSync })
            foreach (var name in MarkedEconomyRuns)
            {
                // stock-paused holds B's map at speed 0, which a seed without async time cannot do.
                if (name == "stock-paused" && !seed.AsyncTime) continue;
                var ticks = ExchangeScenarios.DefaultTicks(name);
                var zero = BuildAt(name, seed, 0, ticks);
                var shifted = BuildAt(name, seed, Start, ticks);
                var what = $"{name} on {seed.Name}";

                AssertShifted(zero.PlanA, shifted.PlanA, Start, ticks, what + " A");
                AssertShifted(zero.PlanB, shifted.PlanB, Start, ticks, what + " B");
                AssertActionsShifted(zero, shifted, Start, ticks, what);
                shifted.EndTick.Should().Be(ticks, what);
                Lines(shifted.PlanA).Should().Contain($"when timer >= {Start + ticks} do mark end", what);
                // B of the restart scenarios ends in the plan its restart runs.
                if (Lines(zero.PlanB).Contains($"when timer >= {ticks} do mark end"))
                    Lines(shifted.PlanB).Should().Contain($"when timer >= {Start + ticks} do mark end", what);
            }
    }

    [Test]
    public void ASeedStartingAt20400_GetsEveryMarkOfTheOlderScenariosToo()
    {
        foreach (var name in LegacyOnTheTradeSeed)
        {
            var ticks = Scenarios.DefaultTicks(name);
            var zero = BuildAt(name, Trade, 0, ticks);
            var shifted = BuildAt(name, Trade, Start, ticks);

            AssertShifted(zero.PlanA, shifted.PlanA, Start, ticks, name + " A");
            AssertShifted(zero.PlanB, shifted.PlanB, Start, ticks, name + " B");
            AssertActionsShifted(zero, shifted, Start, ticks, name);
        }
    }

    [Test]
    public void StockRead_OnASeedStartingAt20400_HasItsFrameInsideTheRun()
    {
        var p = BuildAt("stock-read", Trade, Start, 18000);

        var builds = Lines(p.PlanA).Where(l => l.Contains("do build ")).ToArray();
        builds.Select(l => l.Split(' ')[3]).Should().Equal("23400", "26400", "29400", "32400", "35400");
        p.Actions.Should().Equal(new ConsoleAt(Start + 4500, "joinpoint"));
        Lines(p.PlanB).Should().Contain("when timer >= 29400 do rejoin");
        Lines(p.PlanB).Should().Contain("when timer >= 38400 do mark end");
        // B's speed steps at a quarter and at a half of the run.
        Lines(p.PlanB).Should().Contain("when timer >= 24900 do speed 2");
        Lines(p.PlanB).Should().Contain("when timer >= 29400 do speed 3");
    }

    [Test]
    public void PodsUsable_OnASeedStartingAt20400_LaunchesAfterTheStart()
    {
        var p = BuildAt("pods-usable", Trade, Start, 18000);

        Lines(p.PlanA).Should().Contain("when timer >= 21600 do launch-pods 501 7 0 40,50");
        Lines(p.PlanA).Should().Contain("when timer >= 21900 do launch-pods 502 9 1 60,61");
        p.Actions.Should().Equal(new ConsoleAt(Start + 6000, "joinpoint"));
    }

    [Test]
    public void ASeedStartingAtZero_IsLeftAlone()
    {
        foreach (var name in MarkedEconomyRuns)
        {
            var ticks = ExchangeScenarios.DefaultTicks(name);
            var plain = ExchangeScenarios.Build(new ScenarioOptions(name, Trade, RunDir, Ticks: ticks,
                Facts: AllFacts(), DebugMode: name is "stock-read" or "stock-paused"));

            Lines(BuildAt(name, Trade, 0, ticks).PlanA).Should().Equal(Lines(plain.PlanA), name);
            Lines(BuildAt(name, Trade, 0, ticks).PlanB).Should().Equal(Lines(plain.PlanB), name);
        }
    }

    [Test]
    public void TheSeedChainRuns_KeepTheirAbsoluteMarks()
    {
        // The runs that make the seeds end at a fixed timer (CaravanRunTicks and the grace, 15 planned minutes
        // against the limit of 15), so a late start of their own seed does not stretch them.
        foreach (var (name, seed) in new[] { ("econ-seed-b", EconA), ("econ-seed-c", Trade) })
        {
            var ticks = ExchangeScenarios.DefaultTicks(name);
            var zero = BuildAt(name, seed, 0, ticks);
            var late = BuildAt(name, seed, Start, ticks);

            Lines(late.PlanA).Should().Equal(Lines(zero.PlanA), name);
            Lines(late.PlanB).Should().Equal(Lines(zero.PlanB), name);
            late.Actions.Should().Equal(zero.Actions);
        }

        Lines(BuildAt("econ-seed-c", Trade, Start, 36000).PlanA).Should().Contain("when timer >= 39000 do mark end");
    }

    // The trade seed now opens at the stop tick after the clients' end mark, 39,000 or a little more (A96 d): the
    // later scenarios shift every mark by it, and the frame stays inside the run.
    [Test]
    public void StockRead_OnASeedStartingAtTheTradeSeedsNewTimer_ShiftsItsFrame()
    {
        const int start = 39212;
        var p = BuildAt("stock-read", Trade, start, 18000);

        var builds = Lines(p.PlanA).Where(l => l.Contains("do build ")).ToArray();
        builds.Select(l => l.Split(' ')[3]).Should()
            .Equal("42212", "45212", "48212", "51212", "54212");
        p.Actions.Should().Equal(new ConsoleAt(start + 4500, "joinpoint"));
        Lines(p.PlanB).Should().Contain($"when timer >= {start + 18000} do mark end");
        p.EndTick.Should().Be(18000);
    }

    [Test]
    public void TheSecondColonyRun_KeepsItsAbsoluteMarks()
    {
        var zero = BuildAt("second-colony", Trade, 0, 9000);
        var late = BuildAt("second-colony", Trade, Start, 9000);

        Lines(late.PlanB).Should().Equal(Lines(zero.PlanB));
        Lines(late.PlanA).Should().Contain("when timer >= 9000 do mark end");
    }

    // The seed's start timer is the one the server loads the seed at.
    [Test]
    public void SeedInfo_FromZip_ReadsTheTimerTheServerLoadsTheSeedAt()
    {
        using var f = new SavedFixture();
        var export = f.In("export.zip");
        SavedExport.ToReplayZip(f.SeedSaved(f.BuildReplayZip()), export);

        var seed = SeedInfo.FromZip("x", export);

        seed.StartTimer.Should().Be(1200);
        var loaded = f.SeedSaved(export, "second");
        BitConverter.ToInt32(File.ReadAllBytes(Path.Combine(loaded, "state.bin"))).Should().Be(seed.StartTimer);
    }

    [Test]
    public void SeedInfo_FromZip_TakesTheLaterEndOfTheLastSection()
    {
        using var f = new SavedFixture();
        var zipPath = f.In("late.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var bytes = SavedFixture.Info(900, 700);
            using var s = zip.CreateEntry("info").Open();
            s.Write(bytes, 0, bytes.Length);
        }

        SeedInfo.FromZip("x", zipPath).StartTimer.Should().Be(900);
    }

    // A client-saved replay holds a section that ends after it starts, and a zip may hold several sections.
    [Test]
    public void SeedInfo_FromZip_TakesTheEndOfASectionThatEndsAfterItStarts()
    {
        using var f = new SavedFixture();

        SeedInfo.FromZip("x", f.BuildReplayZip()).StartTimer.Should().Be(1200);
    }

    [Test]
    public void SeedInfo_FromZip_TakesTheLaterEndOfTheLastOfSeveralSections()
    {
        using var f = new SavedFixture();
        var zipPath = f.In("two.zip");
        var info = ReplayInfo.Write(new ReplayInfo
        {
            name = "Harness", playerFaction = 16, multifaction = true, asyncTime = true,
            sections = [new ReplaySection(0, 5000), new ReplaySection(300, 800)]
        });
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using var s = zip.CreateEntry("info").Open();
            s.Write(info, 0, info.Length);
        }

        SeedInfo.FromZip("x", zipPath).StartTimer.Should().Be(800);
    }
    // G62: the rig names the save-<timer>.sha files of a --checkpoints run by the timers of the plan's savehash steps.
    [TestCase("joinpoint")]
    [TestCase("rejoin")]
    [TestCase("fault-count")]
    public void CheckpointTimers_AreTheTimersOfTheSavehashStepsOfTheShiftedPlan(string name)
    {
        var seed = Trade with { StartTimer = 9119 };
        var o = new ScenarioOptions(name, seed, RunDir, Ticks: 18000, Checkpoints: 3000);
        var p = Scenarios.Build(o);

        var timers = Scenarios.CheckpointTimers(name, seed, 3000, 18000);

        timers.Should().Equal(12119, 15119, 18119, 21119, 24119);
        var steps = p.PlanA.Steps.Where(s => s.Verb == "savehash").Select(s => s.Condition.Number);
        steps.Should().Equal(timers);
        p.PlanB.Steps.Where(s => s.Verb == "savehash").Select(s => s.Condition.Number).Should().Equal(timers);
    }

    [Test]
    public void CheckpointTimers_OfASeedMakingRun_AreNotShifted()
    {
        var seed = Trade with { StartTimer = 9119 };

        Scenarios.CheckpointTimers("second-colony", seed, 3000, 9000).Should().Equal(3000, 6000);
        Scenarios.CheckpointTimers("joinpoint", seed with { StartTimer = 0 }, 3000, 9000).Should().Equal(3000, 6000);
    }

    [Test]
    public void SeedInfo_WithoutASection_StartsAtZero()
    {
        using var f = new SavedFixture();
        var zipPath = f.In("none.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var bytes = ReplayInfo.Write(new ReplayInfo { name = "Harness", playerFaction = 16, multifaction = true });
            using var s = zip.CreateEntry("info").Open();
            s.Write(bytes, 0, bytes.Length);
        }

        SeedInfo.FromZip("x", zipPath).StartTimer.Should().Be(0);
        new SeedInfo("x", true, true, 16, [0]).StartTimer.Should().Be(0);
    }
}
