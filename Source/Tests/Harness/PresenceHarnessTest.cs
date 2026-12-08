using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class PresenceHarnessTest
{
    private const string Header = "role = a\nevents = X:\\harness-root\\runs\\r\\a\\harness\\events.log\n";

    private static readonly SeedInfo Mf = new("mf", true, true, 11, new[] { 0, 1 });

    private static ScenarioPlan Build(string name) =>
        Scenarios.Build(new ScenarioOptions(name, Mf, Path.GetTempPath(), Ticks: 18000));

    private static List<string> Lines(Plan p) => PlanText.Format(p).Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    [Test]
    public void TheVerbs_HaveTheirArgumentCounts()
    {
        PlanVerbs.ArgCounts["presence-read"].Should().Be((1, 1));
        PlanVerbs.ArgCounts["view-recall"].Should().Be((0, 0));
    }

    [Test]
    public void TheVerbs_AreParsedFromAPlan()
    {
        var plan = PlanParser.Parse(Header + "when playing do presence-read 1\nwhen playing do view-recall\n");
        plan.Steps.Select(s => s.Verb).Should().Equal("presence-read", "view-recall");
        var bad = () => PlanParser.Parse(Header + "when playing do presence-read\n");
        bad.Should().Throw<PlanException>();
    }

    [Test]
    public void TheDriverTable_HasAFactoryForEachNewVerb()
    {
        var text = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source", "HarnessDriver", "Verbs.cs"));
        text.Should().Contain("[\"presence-read\"] = runner => new PresenceReadVerb(runner)");
        text.Should().Contain("[\"view-recall\"] = runner => new ViewRecallVerb(runner)");
    }

    [TestCase("presence")]
    [TestCase("presence-rejoin")]
    [TestCase("presence-restart")]
    [TestCase("presence-late")]
    public void ThePresenceScenarios_ReadOnB_AndNotOnA(string name)
    {
        Scenarios.Names.Should().Contain(name);
        var p = Build(name);
        Lines(p.PlanB).Should().Contain("when playing do presence-read 1").And.Contain("when playing do view-recall");
        Lines(p.PlanA).Should().NotContain(l => l.Contains("presence-read"));
    }

    [Test]
    public void ThePresenceScenario_IsTheJoinPointScenarioPlusTheVerbs()
    {
        Build("presence").Actions.Cast<ConsoleAt>().Select(a => a.Tick).Should().Equal(Enumerable.Range(1, 9).Select(k => 1800 * k));
    }

    [Test]
    public void TheRejoinAndRestartVariants_KeepTheirReturn()
    {
        Lines(Build("presence-rejoin").PlanB).Should().Contain(l => l.EndsWith("do rejoin"));
        Build("presence-restart").Actions.Should().ContainItemsAssignableTo<RestartServerAfterMark>();
    }

    [Test]
    public void TheControls_AreCompiledOutOfTheNormalBuild()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        var csproj = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "HarnessDriver.csproj"));
        csproj.Should().Contain("HARNESS_CONTROL_");
        var verbs = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "PresenceVerbs.cs"));
        verbs.Should().Contain("#if HARNESS_CONTROL_PRESENCE_ADVANCE");
    }

    [Test]
    public void TheRejoinVariant_ReadsAfterBsRestart_TooAndTheRestartVariantKeepsItsPlan()
    {
        var restart = Build("presence-rejoin").Actions.OfType<RestartInstanceAfterQuit>().Single();
        var lines = Lines(restart.Plan);
        lines.Should().Contain("when playing do presence-read 1").And.Contain("when playing do view-recall");
        Lines(Build("rejoin").PlanB).Should().NotContain(l => l.Contains("view-recall"));
    }

    [Test]
    public void TheRecallDirectControl_ReplacesTheRestoresSetter_InTheClientToo()
    {
        var root = DriverRulesTest.FindRepositoryRoot();
        File.ReadAllText(Path.Combine(root, "Source", "Client", "Multiplayer.csproj")).Should().Contain("HARNESS_CONTROL_");
        var client = File.ReadAllText(Path.Combine(root, "Source", "Client", "UI", "ViewRecallClient.cs"));
        client.Should().Contain("#if HARNESS_CONTROL_RECALL_DIRECT").And.Contain("#else").And.Contain("#endif");
    }

    // R-PRES2 has no control that can fail on this rig (task 10 of the v0.1.3 harness plan: nothing in the code lets a
    // read of the viewer count tell the restore's setter from the control's field write). The docs say why, and no cell
    // promises a result "to be confirmed".
    [Test]
    public void TheDocs_SayWhyNoControlOfTheRestoresSetterCanFail_AndPromiseNothingUnconfirmed()
    {
        var docs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "docs", "harness.md")).Replace("\r\n", "\n");
        var row = docs.Split('\n').Single(l => l.StartsWith("| R-PRES2 |", StringComparison.Ordinal));
        row.Should().Contain("none: see the paragraph below").And.NotContain("to be confirmed");
        var start = docs.IndexOf("**Why no control of the restore's setter can fail on this rig.**", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        // The paragraph, its numbered facts and the closing paragraph are the end of the file.
        var paragraph = docs.Substring(start);
        paragraph.Should().Contain("CurrentPlayerCount").And.Contain("is not saved").And.Contain("lastMovedToMapId")
            .And.Contain("`viewers`").And.Contain("`view` event").And.Contain("seed `mf`");
        docs.Should().NotContain("to be confirmed on the first run");
    }

    [TestCase("presence-rejoin")]
    [TestCase("presence-restart")]
    [TestCase("presence-late")]
    [TestCase("presence")]
    public void ThePresenceRows_ReadNoViewerCount_AndMoveNoView(string name)
    {
        var two = new SeedInfo("two", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(17, 1)]);
        foreach (var seed in new[] { Mf, two })
        {
            var p = Scenarios.Build(new ScenarioOptions(name, seed, Path.GetTempPath(), Ticks: 18000));
            Lines(p.PlanA).Concat(Lines(p.PlanB)).Should().NotContain(l => l.Contains("viewers"));
            // A view-map with a cell moves the camera on the map B already views (the view memory needs a camera away from the
            // default); one without a cell, or on another map, would move the viewed map and its count.
            Lines(p.PlanA).Should().NotContain(l => l.Contains("view-map"));
            Lines(p.PlanB).Where(l => l.Contains("view-map")).Should().OnlyContain(l => l.EndsWith(" 40,40"));
        }
    }

    [Test]
    public void TheCaravanCountSummary_SitsAboveItsOwnMember()
    {
        var text = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source", "HarnessDriver", "Mp.cs"));
        var summary = text.IndexOf("/// <summary>The count of caravans of the player colonies", StringComparison.Ordinal);
        var member = text.IndexOf("public static string CaravanCount()", StringComparison.Ordinal);
        text.Substring(summary, member - summary).Should().NotContain("public static");
    }
}
