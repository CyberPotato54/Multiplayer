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

    [Test]
    public void TheCaravanCountSummary_SitsAboveItsOwnMember()
    {
        var text = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "Source", "HarnessDriver", "Mp.cs"));
        var summary = text.IndexOf("/// <summary>The count of caravans of the player colonies", StringComparison.Ordinal);
        var member = text.IndexOf("public static string CaravanCount()", StringComparison.Ordinal);
        text.Substring(summary, member - summary).Should().NotContain("public static");
    }
}
