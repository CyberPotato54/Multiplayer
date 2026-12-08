using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// The row `dlc-debug-global` (R-DBGT3): a debug action that reads the sender's current map (Add Game Condition) runs on the
/// sender's map on every PC, also when the sender clicks it in the world view over its own map. A clicks it through the node's own
/// Enter (`devaction ... ui`); both roles read the condition on A's map and none on B's.
/// </summary>
[TestFixture]
public class DebugGlobalRowTest
{
    private const string Row = "dlc-debug-global";

    private static string T(int t) => $"timer >= {Start + t}";

    [Test]
    public void TheRow_IsRegistered_OnTheTwoColonySeed_AndNeedsDebugMode()
    {
        DlcRowsScenarios.Names.Should().Contain(Row);
        Scenarios.AllNames.Should().Contain(Row);
        DlcRowsScenarios.SeedOf(Row).Should().Be("dlc-two-colony");
        Scenarios.NeedsDebugMode(Row).Should().BeTrue();
        DlcRowsScenarios.DefaultTicks(Row).Should().Be(DlcRowsScenarios.DebugGlobalTicks);
        DlcRowsScenarios.Required[Row].Should().Contain(["aMap", "bMap"]);
    }

    [Test]
    public void ATakesTheWorldViewOverItsMap_ThenClicksTheNode_AndBothReadItOnAsMapOnly()
    {
        var plan = Build(Row);
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        a.Should().Contain($"{T(DlcRowsScenarios.DebugGlobalViewAt)} world-view on");
        a.Should().Contain($"{T(DlcRowsScenarios.DebugGlobalSendAt)} devaction addgamecondition... Aurora permanent ui");
        b.Should().NotContain(l => l.Contains("devaction"), "only A clicks");
        b.Should().NotContain(l => l.Contains(" world-view ") && l.Contains("timer"), "B stays on its own map");
        DlcRowsScenarios.DebugGlobalViewAt.Should().BeLessThan(DlcRowsScenarios.DebugGlobalSendAt);
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(DlcRowsScenarios.DebugGlobalReadAt)} expect-read map-condition 0:Aurora 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.DebugGlobalReadAt)} expect-read map-condition 1:Aurora 0");
        }
        DlcRowsScenarios.DebugGlobalReadAt.Should().BeGreaterThan(DlcRowsScenarios.DebugGlobalSendAt + 300);
        DlcRowsScenarios.DebugGlobalReadAt.Should().BeLessThan(DlcRowsScenarios.DebugGlobalTicks - 500);
    }

    [Test]
    public void TheDurationChild_IsPermanent_OrOutlastsTheReadAtTheFastestRate()
    {
        // The 1 hour Aurora (2,500 ticks) ended before the read in rig round 8: 600 timers at 6 map ticks a timer is 3,600 ticks.
        // A timed child would have to exceed (read - send) timers at Ultrafast's 15 ticks a timer (DebugLabels' children: 2,500 steps).
        var duration = DlcRowsScenarios.DebugGlobalDuration;
        DebugLabels.ChildMatches("Permanent", duration).Should().Be(duration == "permanent");
        if (duration != "permanent")
        {
            // The timed children of the debug tree by their normalized label (the ticks of each: vanilla's "1 hour" is 2,500, "1 day" 60,000).
            var ticksOf = new Dictionary<string, int> { ["1hour"] = 2500, ["1day"] = 60000 };
            ticksOf.Should().ContainKey(duration, "a timed child needs its ticks here");
            DebugLabels.IsConditionDuration(ticksOf[duration]).Should().BeTrue();
            ticksOf[duration].Should().BeGreaterThan((DlcRowsScenarios.DebugGlobalReadAt - DlcRowsScenarios.DebugGlobalSendAt) * 15);
        }
        Lines(Build(Row).PlanA).Should().NotContain(l => l.Contains("1hour"));
    }

    [Test]
    public void TheUiScope_ParsesAlone_AndTheReadKeyTakesAMapAndACondition()
    {
        var a = DevActionArgs.Parse("addgamecondition... Aurora permanent ui".Split(' '));
        a.Scope.Should().Be(DevActionScope.Click);
        a.Children.Should().Equal("Aurora", "permanent");
        DevActionArgs.Check("x ui map 0".Split(' ')).Should().Be("devaction: ui excludes at, pawn, map and world");
        DevActionArgs.Check("x world ui".Split(' ')).Should().Be("devaction: ui excludes at, pawn, map and world");
        DevActionArgs.Check("x ui ui".Split(' ')).Should().Be("devaction: ui appears twice");
        DlcChecks.ReadKeys.Should().Contain(new KeyValuePair<string, DlcChecks.ReadSubject>(
            "map-condition", DlcChecks.ReadSubject.MapCondition));
        DlcChecks.CheckRead("expect-read", ["map-condition", "$aMap:Aurora", "1"]).Should().BeNull();
        DlcChecks.CheckRead("expect-read", ["map-condition", "$aMap", "1"])
            .Should().Be("expect-read: map-condition needs <mapId>:<GameConditionDef>, got '$aMap'");
    }

    [Test]
    public void TheRow_IsDocumented_AsUnprovenWithItsControl_AndTheManualNamesTheKeyAndTheScope()
    {
        var docs = File.ReadAllText(Root("docs/harness.md"));
        docs.Should().Contain("| R-DBGT3 `dlc-debug-global` |").And.Contain("`map-condition mapId:GameConditionDef`");
        docs.Should().Contain("Scope ui");
    }
}
