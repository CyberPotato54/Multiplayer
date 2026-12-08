using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The claim rows walked through the plan's own cursor rule (PlanCursor.Holds), one step per frame as the runner does, with
/// a model of the few verbs the rows use: a watcher that fires or never does, the keep and the pre-bind of a signal name, and
/// the end read. A row must pass on the right product and fail on the wrong one, and must get to its order and its end.
/// </summary>
[TestFixture]
public class ClaimRowsCursorTest
{
    private const int Start = 39000;

    private static ScenarioPlan Build(string name) =>
        Scenarios.Build(new ScenarioOptions(name,
            new SeedInfo("two-colony-trade", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542),
            "/runs/r", Scenarios.DefaultTicks(name),
            Facts: new SeedFacts(new Dictionary<string, string>
            {
                ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "100", ["bTile"] = "200",
            }), DebugMode: true));

    private sealed record Ran(int Timer, PlanStep Step, bool Ok);

    private sealed class Walked
    {
        public List<Ran> Steps { get; } = [];
        public Dictionary<string, string> Binds { get; } = [];
        public int Cursor { get; set; }
        public int Count { get; set; }
        public bool Finished => Cursor >= Count;
        public bool Passed => Finished && Steps.All(s => s.Ok);
    }

    /// <summary>Walks the plan frame by frame (the timer is one a frame). A `wait-read` raises its signal and binds it to the
    /// timer when `fires` and the timer is 40 past its start, unless a cancel came first; every `pawn-job` read reads 0.</summary>
    private static Walked Walk(Plan plan, bool fires)
    {
        var w = new Walked { Count = plan.Steps.Count };
        var raised = new HashSet<string> { "end" }; // the orchestrator raises `end` itself
        var watchers = new List<(string Signal, int Start)>();
        var last = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Max(s => s.Condition.Number) + 200;
        for (var timer = Start - 100; timer <= last && !w.Finished; timer++)
        {
            foreach (var watcher in watchers.Where(x => fires && timer >= x.Start + 40).ToList())
            {
                w.Binds[watcher.Signal] = timer.ToString();
                raised.Add(watcher.Signal);
                watchers.Remove(watcher);
            }
            var step = plan.Steps[w.Cursor];
            if (!PlanCursor.Holds(step.Condition, true, timer, Start, raised.Contains))
                continue;
            var ok = true;
            if (step.Verb == "wait-read")
                watchers.Add((step.Args[3], timer));
            else if (step.Verb == "cancel-read")
                watchers.RemoveAll(x => x.Signal == step.Args[0]);
            else if (step.Verb == "expect-read" && step.Args[0] == "pawn-job")
            {
                var expected = PlanText.Substitute(step.Args[2], w.Binds);
                ok = DlcChecks.ReadHolds(expected, "0");
                if (DlcChecks.ReadBindName(expected) is { } keep)
                    w.Binds[keep] = "0";
            }
            w.Steps.Add(new Ran(timer, step, ok));
            w.Cursor++;
        }
        return w;
    }

    private static bool Reached(Walked w, string verb) => w.Steps.Any(s => s.Step.Verb == verb);

    [Test]
    public void TheCursorRule_AnEventStepBlocksEveryStepAfterItUntilItsSignal()
    {
        var plan = new Plan("a", "/e",
        [
            new PlanStep(new PlanCondition(ConditionKind.Playing), "mark", ["start"]),
            new PlanStep(new PlanCondition(ConditionKind.Event, 0, "never"), "expect-read", ["x"]),
            new PlanStep(new PlanCondition(ConditionKind.TimerAtLeast, Start + 10), "order-pawn", ["$pawn"]),
        ]);

        var w = Walk(plan, fires: false);

        w.Steps.Select(s => s.Step.Verb).Should().Equal("mark");
        w.Finished.Should().BeFalse();
        PlanCursor.Holds(new PlanCondition(ConditionKind.Event, 0, "never"), true, 1, 0, _ => true).Should().BeTrue();
        PlanCursor.Holds(new PlanCondition(ConditionKind.TimerAtLeast, 10), false, 99, 0, _ => true).Should().BeFalse();
        PlanCursor.Holds(new PlanCondition(ConditionKind.TimerAfter, 10), true, 15, 10, _ => true).Should().BeFalse();
    }

    // Both roles, both outcomes of the watcher: B orders, every end step is reached, and no Event step is in the plan.
    [TestCase("claim-gate", false)]
    [TestCase("claim-gate", true)]
    [TestCase("claim-slips", false)]
    [TestCase("claim-slips", true)]
    public void TheClaimRows_BReachesItsOrderAndEveryEndStepIsReachable(string row, bool fires)
    {
        var built = Build(row);
        var verb = row == "claim-gate" ? "order-pawn" : "forge-order";
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            plan.Steps.Should().NotContain(s => s.Condition.Kind == ConditionKind.Event && s.Condition.Name != "end", "no step may wait for the watcher's signal");
            var w = Walk(plan, fires);
            w.Finished.Should().BeTrue("the cursor gets to the end of the plan");
            Reached(w, "cancel-read").Should().BeTrue();
        }
        Reached(Walk(built.PlanB, fires), verb).Should().BeTrue("B sends its order");
        Reached(Walk(built.PlanA, fires), verb).Should().BeFalse("only B orders");
    }

    // The four outcomes of each row: the watcher fired (a job appeared) or not, which is the product wrong or right. The
    // gate is right when no job appears; the order that slips is right when it does.
    [TestCase("claim-gate", false, true)]
    [TestCase("claim-gate", true, false)]
    [TestCase("claim-slips", true, true)]
    [TestCase("claim-slips", false, false)]
    public void TheClaimRows_TheWatchersOwnSignalDecidesTheRowOnBothRoles(string row, bool fires, bool passes)
    {
        var built = Build(row);
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            var walked = Walk(plan, fires);
            walked.Finished.Should().BeTrue($"{row}, watcher fired: {fires}: the plan gets to its end");
            walked.Passed.Should().Be(passes, $"{row}, watcher fired: {fires}");
        }
    }

    [TestCase("claim-gate")]
    [TestCase("claim-slips")]
    public void TheClaimRows_PreBindTheSignalBeforeTheWatcher_ReadAtTheWatchersTimer_AndDecideOnOneEndRead(string row)
    {
        var signal = row == "claim-gate" ? "leaked" : "slipped";
        var built = Build(row);
        foreach (var plan in new[] { built.PlanA, built.PlanB })
        {
            plan.Steps.Should().NotContain(s => s.Verb == "job-count");
            var steps = plan.Steps.ToList();
            var watch = steps.FindIndex(s => s.Verb == "wait-read" && s.Args[3] == signal);
            var baseRead = steps.FindIndex(s => s.Verb == "expect-read" && s.Args.Count == 3 && s.Args[2] == "*>base");
            var pre = steps.FindIndex(s => s.Verb == "expect-read" && s.Args[2] == $"*>{signal}");
            var cancel = steps.FindIndex(s => s.Verb == "cancel-read" && s.Args[0] == signal);
            watch.Should().BeGreaterThan(-1);
            baseRead.Should().BeInRange(0, watch - 1, "the base is read first");
            pre.Should().BeInRange(0, watch - 1);
            steps[baseRead].Condition.Number.Should().Be(steps[watch].Condition.Number, "the base is read at the watcher's timer");
            steps[pre].Args[1].Should().EndWith(":NoSuchJob");
            cancel.Should().BeGreaterThan(watch);
            var endReads = steps.Skip(cancel + 1).Where(s => s.Verb == "expect-read" && s.Args[0] == "pawn-job").ToList();
            endReads.Should().Contain(s => s.Args[2] == (row == "claim-gate" ? "$leaked" : "!$slipped"));
        }
    }
}
