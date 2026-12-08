using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `dlc-gravship-block` (ODY-10: a colony creation that names The Gravship is refused while unsafe actions are off, and the pawns its issuer
/// sent for it do not join the next creation), the verb `forge-create-faction` and the keys `creation-refused` and `colony-pawns`: the pure
/// rules, the plan, a model run against a product that refuses and against products that do not, and the wiring.
/// </summary>
[TestFixture]
public class DlcRowsGravshipTest
{
    [Test]
    public void TheRefusalLine_IsTheProductsOwn_AndTheLogWatchMatchesIt()
    {
        GravshipRows.CreationRefusedLine("TheGravship").Should().Be(ScenarioTexts.RefusedLog("TheGravship"));
        GravshipRows.CreationRefusedLine("TheAnomaly").Should().Be(ScenarioTexts.RefusedLog("TheAnomaly"));
        ScenarioTexts.RefusedLog("TheGravship").Should().StartWith(GravshipRows.CreationRefusedPrefix);
        ScenarioTexts.RefusedNoScenarioLog.Should().StartWith(GravshipRows.CreationRefusedPrefix, "the other refusal is a mark line as well");
        LogMarks.Matches(GravshipRows.CreationRefusedLine("TheGravship")).Should().BeTrue();
        LogMarks.Matches("name 1234 " + GravshipRows.CreationRefusedLine("TheGravship")).Should().BeTrue();
        LogMarks.Matches("Colony creation was accepted").Should().BeFalse();
        GravshipRows.TheGravship.Should().Be(ScenarioGuard.TheGravship);
    }

    [TestCase("HarnessColonyG TheGravship", null)]
    [TestCase("HarnessColonyG", "forge-create-faction takes 2 arguments, got 1")]
    [TestCase("--x TheGravship", "forge-create-faction: the faction name is missing before '--x'")]
    [TestCase("HarnessColonyG The,Gravship", "forge-create-faction: the scenario must be one def name, got 'The,Gravship'")]
    public void TheVerb_TakesANameAndAScenarioDef(string args, string? reason)
    {
        GravshipRows.CheckForge(args.Split(' ')).Should().Be(reason);
        var plan = () => PlanParser.Parse("role = a\nevents = X:\\e.log\nwhen playing do forge-create-faction " + args + "\n");
        if (reason == null) plan.Should().NotThrow();
        else plan.Should().Throw<PlanException>();
    }

    [TestCase("creation-refused TheGravship 1", null)]
    [TestCase("creation-refused The.Gravship 1", "expect-read: creation-refused needs a scenario def name, got 'The.Gravship'")]
    [TestCase("colony-pawns newest 3", null)]
    [TestCase("colony-pawns $bFaction 3", null)]
    [TestCase("colony-pawns x 3", "expect-read: colony-pawns needs a faction id, spectator or newest, got 'x'")]
    public void TheKeys_TakeTheirSubjects(string args, string? reason) =>
        DlcChecks.CheckRead("expect-read", args.Split(' ')).Should().Be(reason);

    [Test]
    public void TheVerbAndTheKeys_AreWiredAndTheReadsSendNothing()
    {
        PlanVerbs.ArgCounts["forge-create-faction"].Should().Be((2, 2));
        File.ReadAllText(Root("Source/HarnessDriver/Verbs.cs")).Should().Contain("[\"forge-create-faction\"] = runner => new ForgeCreateFactionVerb(runner)");
        var text = File.ReadAllText(Root("Source/HarnessDriver/CreationForgeVerbs.cs"));
        text.Should().Contain("FactionCreator.SendPawn(").And.Contain("FactionCreator.CreateFaction(playerId, data)")
            .And.Contain("data.scenarioDef = forgedScenario").And.Contain("class ForgeCreateFactionVerb")
            .And.Contain("Mp.ForgedCreationSent").And.Contain("GravshipRows.CreationRefusedLine(");
        // The reads: colony-pawns and creation-refused change nothing.
        var reads = text.Substring(text.IndexOf("public static string ColonyPawnsText", StringComparison.Ordinal),
            text.IndexOf("internal sealed class ForgeCreateFactionVerb", StringComparison.Ordinal) - text.IndexOf("public static string ColonyPawnsText", StringComparison.Ordinal));
        reads.Should().NotContain("CreateFaction(").And.NotContain("SendPawn(").And.NotContain("Rand.");
        var keys = File.ReadAllText(Root("Source/HarnessDriver/DevActionVerbs.cs"));
        keys.Should().Contain("case \"colony-pawns\":").And.Contain("case \"creation-refused\":");
        File.ReadAllText(Root("docs/harness.md")).Should().Contain("| `forge-create-faction` |");
    }

    [Test]
    public void ThePlan_ForgesTheCreationThenCreatesHonestly_AndReadsTheRefusalTheColoniesAndThePawns()
    {
        var plan = Build("dlc-gravship-block");
        DlcRowsScenarios.SeedOf("dlc-gravship-block").Should().Be("mf");
        Scenarios.PlannedMinutes("dlc-gravship-block", 12000).Should().Be(Scenarios.PlannedMinutes("pair-run", 12000) + 3);
        Scenarios.Refusal("dlc-gravship-block", new SeedInfo("two", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 1))
            .Should().Contain("exactly one colony");
        string T(int t) => $"timer >= {Start + t}";
        var a = Lines(plan.PlanA);
        var b = Lines(plan.PlanB);
        b.Should().Contain(l => l.EndsWith("select-tile 6 12"));
        b.Should().Contain($"{T(DlcRowsScenarios.GravshipForgeAt)} forge-create-faction HarnessColonyG TheGravship");
        b.Should().Contain($"{T(DlcRowsScenarios.GravshipHonestAt)} create-faction HarnessColonyB");
        a.Should().NotContain(l => l.Contains("create-faction"));
        foreach (var lines in new[] { a, b })
        {
            lines.Should().Contain($"{T(600)} precondition unsafe-actions - off unsafe-actions-off");
            lines.Should().Contain($"{T(DlcRowsScenarios.GravshipRefusedRead)} expect-read creation-refused TheGravship 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.GravshipRefusedRead)} expect-read colonies - 1");
            lines.Should().Contain($"{T(DlcRowsScenarios.GravshipEndRead)} expect-read colonies - 2");
            lines.Should().Contain($"{T(DlcRowsScenarios.GravshipEndRead)} expect-read colony-pawns newest 3");
            lines.Should().Contain($"{T(DlcRowsScenarios.GravshipEndRead)} expect-read creation-refused TheGravship 1");
        }

        new[] { 600, DlcRowsScenarios.GravshipForgeAt, DlcRowsScenarios.GravshipRefusedRead, DlcRowsScenarios.GravshipHonestAt, DlcRowsScenarios.GravshipEndRead }
            .Should().BeInAscendingOrder();
        DlcRowsScenarios.GravshipEndRead.Should().BeLessThan(DlcRowsScenarios.DefaultTicks("dlc-gravship-block") - 1000);
        GravshipRows.StartingPawns.Should().Be(3);
    }

    private enum Wrong { None, NoRefusal, KeepsPawns, HonestNeverLands }

    private sealed class Model(Wrong wrong)
    {
        private static int At(int t) => Start + t + 100;

        public string Read(int timer, string key, string subject)
        {
            switch (key)
            {
                case "unsafe-actions": return "off";
                case "creation-refused":
                    return timer >= At(DlcRowsScenarios.GravshipForgeAt) && wrong != Wrong.NoRefusal ? "1" : "0";
                case "colonies":
                    var colonies = 1;
                    // A creation that is not refused makes a Gravship colony some time after the command.
                    if (wrong == Wrong.NoRefusal && timer >= At(DlcRowsScenarios.GravshipForgeAt) + 1500) colonies++;
                    if (wrong != Wrong.HonestNeverLands && timer >= At(DlcRowsScenarios.GravshipHonestAt) + 3000) colonies++;
                    return colonies.ToString();
                case "colony-pawns":
                    return wrong == Wrong.KeepsPawns ? "6" : "3";
                default: return "x";
            }
        }
    }

    private static RowWalker.Walked Walk(Plan plan, Wrong wrong) => RowWalker.Walk(plan, Start, new Model(wrong).Read);

    private static string Why(RowWalker.Walked w) => string.Join("; ", w.Failed.Select(f => f.Text));

    [Test]
    public void TheRow_PassesWhenTheCreationIsRefused_AndFailsOnEachWrongProduct()
    {
        var plan = Build("dlc-gravship-block");
        foreach (var p in new[] { plan.PlanA, plan.PlanB })
        {
            var good = Walk(p, Wrong.None);
            good.Finished.Should().BeTrue();
            good.Passed.Should().BeTrue(Why(good));

            // No refusal: the log line is missing, and a colony is made from the forged creation (three at the end).
            var through = Walk(p, Wrong.NoRefusal);
            through.Failed.Select(f => f.Text).Should().Contain(t => t.Contains("creation-refused TheGravship: expected 1, read 0"))
                .And.Contain(t => t.Contains("colonies -: expected 2, read 3"));

            // The pawns of the refused creation stay in the store: the honest colony starts with six.
            Walk(p, Wrong.KeepsPawns).Failed.Select(f => f.Text).Should().ContainSingle().Which.Should().Contain("colony-pawns newest: expected 3, read 6");

            // The honest creation did not land in the time of the row (raise --ticks): the end read says so.
            Walk(p, Wrong.HonestNeverLands).Failed.Select(f => f.Text).Should().Contain(t => t.Contains("colonies -: expected 2, read 1"));
        }
    }

    [Test]
    public void TheDocs_NameTheVerbTheKeysAndTheRow()
    {
        var docs = File.ReadAllText(Root("docs/harness.md")).Replace("\r\n", "\n");
        var section = docs.Substring(docs.IndexOf("## DLC small fixes rows (v0.1.3)", StringComparison.Ordinal));
        foreach (var key in new[] { "colony-pawns", "creation-refused" })
            section.Should().Contain($"| `{key}` |", key);
        var line = section.Split('\n').Single(l => l.StartsWith("| ", StringComparison.Ordinal) && l.Contains("`dlc-gravship-block`") && l.Split('|').Length >= 8);
        line.Split('|').Length.Should().Be(8);
    }
}
