using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// The rows `dlc-debug-target` (R-DBGT1) and `dlc-debug-target-world` (R-DBGT2): a synced "Do incident" fires at the command's target.
/// B takes the view that used to fire it at the world (no map in the world view, or the world view over its own map) before A, who
/// views its own map, sends `devaction doincident TraderCaravanArrival`; both read the trader on A's map.
/// </summary>
[TestFixture]
public class DebugTargetRowsTest
{
    private const string NoMap = "dlc-debug-target", WorldView = "dlc-debug-target-world";

    private static string T(int t) => $"timer >= {Start + t}";

    [TestCase(NoMap)]
    [TestCase(WorldView)]
    public void TheRow_IsRegistered_OnTheTwoColonySeed_AndNeedsDebugMode(string row)
    {
        DlcRowsScenarios.Names.Should().Contain(row);
        Scenarios.AllNames.Should().Contain(row);
        DlcRowsScenarios.SeedOf(row).Should().Be("dlc-two-colony");
        Scenarios.NeedsDebugMode(row).Should().BeTrue();
        DlcRowsScenarios.DefaultTicks(row).Should().Be(DlcRowsScenarios.DebugTargetTicks);
    }

    [TestCase(NoMap, "nomap")]
    [TestCase(WorldView, "on")]
    public void BTakesTheDivergingViewBeforeASends_AndBothReadTheTraderOnAsMap(string row, string view)
    {
        var plan = Build(row);
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        var send = $"{T(DlcRowsScenarios.DebugTargetSendAt)} devaction doincident TraderCaravanArrival";
        a.Should().Contain(send);
        b.Should().NotContain(l => l.Contains("devaction"), "only A sends");
        b.Should().Contain($"{T(DlcRowsScenarios.DebugTargetViewAt)} world-view {view}");
        a.Where(l => l.Contains("timer") && l.Contains(" world-view ")).Should().BeEmpty("A keeps its own map in view");
        DlcRowsScenarios.DebugTargetViewAt.Should().BeLessThan(DlcRowsScenarios.DebugTargetSendAt);
        DlcRowsScenarios.DebugTargetViewAt.Should().BeGreaterThan(DlcRowsScenarios.ActAt - 1000, "B has taken its own view first");
        foreach (var lines in new[] { a, b })
            lines.Should().Contain($"{T(DlcRowsScenarios.DebugTargetReadAt)} expect-read traders 0 1");
        DlcRowsScenarios.DebugTargetReadAt.Should().BeGreaterThan(DlcRowsScenarios.DebugTargetSendAt + 300);
        DlcRowsScenarios.DebugTargetReadAt.Should().BeLessThan(DlcRowsScenarios.DebugTargetTicks - 500);
    }

    [Test]
    public void TheRows_AreDocumented_AsUnprovenWithTheirControl_AndTheSweepIsListed()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("| R-DBGT1 `dlc-debug-target` |").And.Contain("| R-DBGT2 `dlc-debug-target-world` |");
        docs.Should().Contain("Unproven: not run on a rig").And.Contain("the build before this fix");
        docs.Should().Contain("Global commands that read the sender's view").And.Contain("Add Game Condition");
    }

    [Test]
    public void TheChangelog_NamesTheFix()
    {
        File.ReadAllText(Root("CHANGELOG.md")).Should().Contain("A dev-mode incident (\"Do incident\" and its variants)");
    }
}
