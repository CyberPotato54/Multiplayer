using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// F2 (v0.1.3 DLC clocks): the rule of the old-world repair (which steps run, the marker, the clamp) and the wiring of the
/// repair at the end of Game.LoadGame. The steps themselves are tested with the task that adds each one.
/// </summary>
[TestFixture]
public class ColonyClockRepairTest
{
    private const string RepairFile = "Patches/ColonyClockRepair.cs";
    private const string GameComp = "Comp/Game/MultiplayerGameComp.cs";

    private static string Squash(object node) => string.Concat(node.ToString()!.Where(c => !char.IsWhiteSpace(c)));

    // ---- ClockRepairRule.Clamp ----

    [TestCase(0, 1000, 500, 0)]
    [TestCase(-99999, 1000, 500, -99999)]
    [TestCase(-1, 1000, 0, -1)]
    [TestCase(1400, 1000, 500, 1400)]
    [TestCase(1500, 1000, 500, 1500)]
    [TestCase(1501, 1000, 500, 1500)]
    [TestCase(9000000, 70000, 90000, 160000)]
    [TestCase(70001, 70000, 0, 70000)]
    [TestCase(5, 70000, 0, 5)]
    public void Clamp_KeepsAnUnsetStamp_AndALowerOne_AndLowersAHigherOneToNowPlusTheLimit(int stamp, int now, int maxAhead, int expected) =>
        ClockRepairRule.Clamp(stamp, now, maxAhead).Should().Be(expected);

    [Test]
    public void Clamp_UsesLongArithmetic_SoNowPlusTheLimitNeverOverflows()
    {
        ClockRepairRule.Clamp(int.MaxValue, int.MaxValue - 5, 525000).Should().Be(int.MaxValue);
        ClockRepairRule.Clamp(int.MaxValue, 2_000_000_000, 525000).Should().Be(2_000_525_000);
    }

    [Test]
    public void Clamp_ATooSmallLimit_IsReadAsZero() =>
        ClockRepairRule.Clamp(2000, 1000, -50).Should().Be(1000);

    // ---- which steps run, and the marker ----

    [Test]
    public void Latest_IsTheHighestVersion_AndZeroForNoSteps()
    {
        ClockRepairRule.Latest([]).Should().Be(0);
        ClockRepairRule.Latest([1, 3, 2]).Should().Be(3);
    }

    [Test]
    public void Run_RunsTheStepsAboveTheSavedMarkerInListOrder_AndSetsTheMarkerBeforeTheFirstOfThem()
    {
        var log = new List<string>();

        var ran = ClockRepairRule.Run(1, [1, 2, 2, 3], m => log.Add("marker=" + m), i => log.Add("step" + i));

        ran.Should().Be(3);
        log.Should().Equal("marker=3", "step1", "step2", "step3");
    }

    [Test]
    public void Run_OnAWorldAtTheLatestMarker_DoesNothingAndLeavesTheMarker()
    {
        var log = new List<string>();

        ClockRepairRule.Run(3, [1, 2, 3], m => log.Add("marker=" + m), i => log.Add("step" + i)).Should().Be(0);
        ClockRepairRule.Run(7, [1, 2, 3], m => log.Add("marker=" + m), i => log.Add("step" + i)).Should().Be(0);

        log.Should().BeEmpty("a save from a build with newer rules is neither run nor lowered");
    }

    [Test]
    public void Run_AnOldWorldRunsEveryStep_AndAnEmptyListNeverTouchesTheMarker()
    {
        var log = new List<string>();
        ClockRepairRule.Run(0, [1, 2], m => log.Add("marker=" + m), i => log.Add("step" + i)).Should().Be(2);
        log.Should().Equal("marker=2", "step0", "step1");

        log.Clear();
        ClockRepairRule.Run(0, [], m => log.Add("marker=" + m), i => log.Add("step" + i)).Should().Be(0);
        log.Should().BeEmpty();
    }

    [Test]
    public void Run_ASecondLoadOfTheSameSave_RunsNothing()
    {
        var marker = 0;
        var steps = new List<int> { 1, 2 };
        var runs = 0;

        ClockRepairRule.Run(marker, steps, m => marker = m, _ => runs++);
        ClockRepairRule.Run(marker, steps, m => marker = m, _ => runs++);

        runs.Should().Be(2, "each step ran once");
        marker.Should().Be(2);
    }

    // ---- the wiring ----

    [Test]
    public void TheRepair_IsAPostfixOfGameLoadGame_AndReturnsWithoutAClient()
    {
        var root = ClientSource.Root(RepairFile);
        var patch = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "ColonyClockRepair");
        Squash(patch.AttributeLists).Should().Contain("HarmonyPatch(typeof(Game),nameof(Game.LoadGame))");

        var postfix = ClientSource.Method(RepairFile, "ColonyClockRepair", "Postfix");
        var statements = postfix.Body!.Statements.Select(Squash).ToList();
        statements[0].Should().Be("if(Multiplayer.Client==null)return;");
    }

    [Test]
    public void TheRepair_ReadsTheMarkerFromTheGameComp_AndRunsTheStepsThroughTheRule()
    {
        var text = Squash(ClientSource.Method(RepairFile, "ColonyClockRepair", "Postfix"));
        text.Should().Contain("Multiplayer.game?.gameComp");
        text.Should().Contain("ClockRepairRule.Run(gameComp.colonyClockRules,");
        text.Should().Contain("gameComp.colonyClockRules=");
    }

    [Test]
    public void TheRepair_DropsTheRowsOfFactionsThatAreNotRealColonies_OnEveryLoad()
    {
        var text = Squash(ClientSource.Method(RepairFile, "ColonyClockRepair", "Postfix"));
        text.Should().Contain("DropColoniesNotIn(");
        text.IndexOf("DropColoniesNotIn(", StringComparison.Ordinal)
            .Should().BeLessThan(text.IndexOf("ClockRepairRule.Run(", StringComparison.Ordinal), "orphans go before any step reads the table");
        text.Should().Contain("PlayerFactions.AllReal()");
    }

    [Test]
    public void TheStepsRead_OnlySavedState_NotTheViewer()
    {
        var text = Squash(ClientSource.Root(RepairFile));
        text.Should().NotContain("Faction.OfPlayer").And.NotContain("RealPlayerFaction").And.NotContain("Find.CurrentMap")
            .And.NotContain("Rand.").And.NotContain("DateTime").And.NotContain("Stopwatch");
        text.Should().Contain("ClockStamps.WorldClock(");
    }

    [Test]
    public void TheStepList_IsAnArrayOfVersionAndAction_AndEachStepFailsAlone()
    {
        var text = Squash(ClientSource.Root(RepairFile));
        text.Should().Contain("staticreadonly(intSince,Action<RepairContext>Run)[]Steps");
        text.Should().Contain("Steps.Select(s=>s.Since)");
        text.Should().Contain("catch(Exceptione)");
    }

    [Test]
    public void TheGameComp_SavesTheMarkerWithForceSave_AndStartsANewGameOnTheLatestRules()
    {
        var text = Squash(ClientSource.Method(GameComp, "MultiplayerGameComp", "ExposeData"));
        text.Should().Contain("Scribe_Values.Look(refcolonyClockRules,\"colonyClockRules\",0,true);");

        var field = ClientSource.Root(GameComp).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Select(Squash).Single(f => f.Contains("colonyClockRules="));
        field.Should().Be("publicintcolonyClockRules=ColonyClockRepair.Latest;");
    }
}
