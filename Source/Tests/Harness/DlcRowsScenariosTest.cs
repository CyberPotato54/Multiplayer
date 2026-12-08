using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// The rows of the DLC small fixes (DlcRowsScenarios, v0.1.3): registration, the plans' shape and the plan cursor's rule that applies to
/// every row (no step waits for a watcher's signal but the end, every plan reaches its end, the timers only rise). The rules each
/// row's own checks follow, and a model of the product that each row is run against, are in the row's own test file.
/// </summary>
[TestFixture]
public class DlcRowsScenariosTest
{
    internal const string RunDir = "/runs/r";
    internal const int Start = 39000;

    internal static SeedInfo SeedOf(string row) => DlcRowsScenarios.SeedOf(row) switch
    {
        "mf" => new SeedInfo("mf", true, true, 16, [0], [new SeedColony(16, 0)], Start, 1000),
        var name => new SeedInfo(name!, true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542),
    };

    internal static SeedFacts Facts() => new(new Dictionary<string, string>
    {
        ["aFaction"] = "16", ["bFaction"] = "18", ["aMap"] = "0", ["bMap"] = "1", ["aTile"] = "100", ["bTile"] = "200",
        ["pod1"] = "901", ["pod2"] = "902", ["child"] = "903",
    });

    internal static ScenarioPlan Build(string row, SeedInfo? seed = null) =>
        Scenarios.Build(new ScenarioOptions(row, seed ?? SeedOf(row), RunDir, Scenarios.DefaultTicks(row), Facts: Facts(),
            DebugMode: true));

    internal static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    internal static List<string> Lines(Plan plan) => plan.Steps.Select(Line).ToList();

    internal static string Root(string path) => Path.Combine(DriverRulesTest.FindRepositoryRoot(), path);

    private static IEnumerable<string> Rows => DlcRowsScenarios.Names;

    [Test]
    public void TheRows_AreRegistered_AndKnowTheirSeedAndTicks()
    {
        DlcRowsScenarios.Names.Should().OnlyHaveUniqueItems();
        foreach (var row in Rows)
        {
            Scenarios.AllNames.Should().Contain(row);
            Build(row).Name.Should().Be(row);
            Scenarios.DefaultTicks(row).Should().Be(DlcRowsScenarios.DefaultTicks(row));
            Scenarios.NeedsDebugMode(row).Should().Be(DlcRowsScenarios.NeedsDebugMode(row));
            DlcRowsScenarios.SeedOf(row).Should().NotBeNull(row);
        }

        DlcRowsScenarios.SeedOf("pair-run").Should().BeNull();
    }

    [Test]
    public void TheSeeds_ThatCannotCarryARow_AreRefused()
    {
        var plain = new SeedInfo("plain", false, false, 16, [0], null, Start, 1000);
        var sync = new SeedInfo("two-sync", true, false, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1);
        foreach (var row in Rows.Where(r => DlcRowsScenarios.SeedOf(r) != "mf"))
        {
            Scenarios.Refusal(row, plain).Should().Contain("async time, multifaction and two colonies", row);
            Scenarios.Refusal(row, sync).Should().Contain("async time, multifaction and two colonies", row);
            Scenarios.Refusal(row, SeedOf(row)).Should().BeNull(row);
            var act = () => Build(row, plain);
            act.Should().Throw<ArgumentException>(row);
        }

        Scenarios.Refusal("pair-run", plain).Should().BeNull();
    }

    [Test]
    public void TheFacts_TheRowsReadAreNamed()
    {
        foreach (var row in Rows.Where(r => DlcRowsScenarios.Required.ContainsKey(r)))
        {
            DlcRowsScenarios.MissingFact(row, null).Should().Be(DlcRowsScenarios.Required[row][0], row);
            var act = () => Scenarios.Build(new ScenarioOptions(row, SeedOf(row), RunDir, 8000, DebugMode: true));
            act.Should().Throw<ArgumentException>().WithMessage("*" + DlcRowsScenarios.Required[row][0] + "*");
        }

        DlcRowsScenarios.MissingFact("pair-run", null).Should().BeNull();
    }

    [Test]
    public void EveryPlan_ParsesBackThroughThePlanParser_WithItsVerbsAndReadKeysKnown()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB }.Concat(built.Actions.OfType<RestartInstanceAfterQuit>().Select(r => r.Plan)))
            {
                var text = PlanText.Format(plan);
                var parsed = PlanParser.Parse(text);
                parsed.Steps.Count.Should().Be(plan.Steps.Count, row);
            }
        }
    }

    [Test]
    public void EveryPlan_HasNoStepThatWaitsForASignal_AndEndsWithTheCheckAndTheMark()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                // The one signal of the rig that a row waits on: B's rejoin of dlc-qctx3 waits for the join point it reloads from.
                var expected = row is DlcRowsScenarios.QctxThreeRow or DlcRowsScenarios.QcdJoinRow or DlcRowsScenarios.UpgradeRow && ReferenceEquals(plan, built.PlanB)
                    ? new[] { JoinOrderCheck.DoneSignal, "end" }
                    : ["end"];
                plan.Steps.Where(s => s.Condition.Kind == ConditionKind.Event).Select(s => s.Condition.Name).Should()
                    .BeEquivalentTo(expected, $"{row}: no step waits for a watcher's signal, only the end waits for the end mark");
                var lines = Lines(plan);
                lines[^1].Should().Contain("quit");
                lines.Should().Contain(l => l.Contains("expect-no-error"));
            }
        }
    }

    [Test]
    public void EveryTimerStep_StandsInAscendingOrderAndBeforeTheEnd()
    {
        foreach (var row in Rows)
        {
            var built = Build(row);
            foreach (var plan in new[] { built.PlanA, built.PlanB })
            {
                var timers = plan.Steps.Where(s => s.Condition.Kind == ConditionKind.TimerAtLeast).Select(s => s.Condition.Number).ToList();
                timers.Should().BeInAscendingOrder($"{row}: the cursor takes the steps in order, so their timers must not fall");
                timers.Max().Should().BeLessThanOrEqualTo(Start + built.EndTick, row);
            }
        }
    }
}
