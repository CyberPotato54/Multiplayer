using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;
using static Tests.Harness.DlcRowsScenariosTest;

namespace Tests.Harness;

/// <summary>
/// Row `upgrade-012` (the client side of the upgrade from a world saved by 0.1.2) and the change of `dlc-qcd3` that lets it run on the
/// seed with the hand made quest: the plan, what it refuses, and the wiring of the docs. The row runs on `two-colony-012`, a world
/// that a 0.1.2 build saved on `two-colony-trade` and that `derive-upgrade-seed` edited (docs/harness.md, "The upgrade row"). The model
/// checks the plan's logic, not the game.
/// </summary>
[TestFixture]
public class UpgradeRowTest
{
    private const string Row = "upgrade-012", Seed = "two-colony-012", Qcd3 = "dlc-qcd3", Root = "SanguophageShip";

    private static string T(int t) => $"timer >= {Start + t}";

    // What the seed's world save holds: colony A's (the game's) and B's storyteller as the derive tool writes them, and no 0.1.3 repair marker.
    private static SeedInfo Old(string name = Seed, string bTeller = "Randy/Rough", bool clockRules = false, string aTeller = "Cassandra/Custom") =>
        new(name, true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542,
            new SeedWorld(clockRules, new Dictionary<int, string> { [17] = "Cassandra/Peaceful", [18] = bTeller }, aTeller));

    [Test]
    public void TheRow_IsRegistered_OnItsSeed_WithDebugMode_AndAJoinPointTimeBudget()
    {
        DlcRowsScenarios.Names.Should().Contain(Row);
        Scenarios.AllNames.Should().Contain(Row);
        DlcRowsScenarios.SeedOf(Row).Should().Be(Seed);
        DlcRowsScenarios.NeedsDebugMode(Row).Should().BeTrue();
        Scenarios.NeedsDebugMode(Row).Should().BeTrue();
        DlcRowsScenarios.DefaultTicks(Row).Should().Be(DlcRowsScenarios.UpgradeTicks)
            .And.BeGreaterThan(DlcRowsScenarios.UpgradeAfterJoin + 1000);
        DlcRowsScenarios.ExtraMinutes(Row).Should().Be(DlcRowsScenarios.ExtraMinutes(DlcRowsScenarios.QcdJoinRow), "one console join point and a rejoin");
        Scenarios.PlannedMinutes(Row, DlcRowsScenarios.UpgradeTicks).Should().BeLessThanOrEqualTo(15);
        Build(Row).Name.Should().Be(Row);
    }

    [Test]
    public void TheRow_RunsOnASeedThatTheDeriveToolEdited_AndRefusesTheOthers()
    {
        Scenarios.Refusal(Row, Old()).Should().BeNull();
        Scenarios.Refusal(Row, Old("dlc-two-colony")).Should().Contain(Seed);
        // The control: a world that this tree saved carries the repair marker, which a 0.1.2 save never has.
        Scenarios.Refusal(Row, Old(clockRules: true)).Should().Contain("repair marker");
        // A seed that the derive tool did not edit: B is still on the world default's storyteller.
        Scenarios.Refusal(Row, Old(bTeller: "Cassandra/Peaceful")).Should().Contain("derive-upgrade-seed").And.Contain("Randy/Rough");
        Scenarios.Refusal(Row, Old(aTeller: "Cassandra/Peaceful")).Should().Contain("derive-upgrade-seed").And.Contain("Cassandra/Custom");
        // A seed that says nothing of its world (no save to read) is not refused: the run reads it.
        Scenarios.Refusal(Row, Old() with { World = null }).Should().BeNull();
        var one = Old() with { Colonies = [new SeedColony(16, 0)] };
        Scenarios.Refusal(Row, one).Should().Contain("two colonies");
    }

    [Test]
    public void TheOldQuestRow_AcceptsTheSeedWithTheHandMadeQuestToo_AndStillTheOne_ItWasWrittenFor()
    {
        Scenarios.Refusal(Qcd3, Old("dlc-two-colony-qcd-old")).Should().BeNull();
        Scenarios.Refusal(Qcd3, Old("two-colony-012q")).Should().BeNull("the seed that holds the hand made quest");
        Scenarios.Refusal(Qcd3, Old("dlc-two-colony")).Should().Contain("dlc-two-colony-qcd-old").And.Contain("two-colony-012q");
        Scenarios.Refusal(Qcd3, Old("two-colony-012")).Should().Contain("two-colony-012q", "the main seed holds no old quest");
        // The derived-from-0.1.2 seed is checked for the repair marker as upgrade-012 does: a world this tree's 0.1.3 line saved is no old world. A hand made old seed is not read.
        Scenarios.Refusal(Qcd3, Old("two-colony-012q", clockRules: true)).Should().Contain("colonyClockRules");
        Scenarios.Refusal(Qcd3, Old("two-colony-012q") with { World = null }).Should().BeNull();
        DlcRowsScenarios.SeedOf(Qcd3).Should().Be("dlc-two-colony-qcd-old");
    }

    [Test]
    public void TheSeedsConstants_AreTheEconomySeedsOwn_AndTheToolsEdit_SoTheRecipeAndTheRowCannotDrift()
    {
        DlcRowsScenarios.UpgradeDifficulty.Should().Be(EconSeedRules.DifficultyDefName).And.Be("Peaceful");
        DlcRowsScenarios.UpgradeADifficulty.Should().Be(DifficultyRig.CustomDefName).And.Be("Custom");
        UpgradeSeed.CustomDifficultyDef.Should().Be(DlcRowsScenarios.UpgradeADifficulty);
        UpgradeSeed.CustomDials.Select(d => (d.Field, DifficultyRig.FormatFloat(d.Value))).Should().Equal(DlcRowsScenarios.UpgradeADials);
        DlcRowsScenarios.UpgradeStoryteller.Should().Be(EconSeedRules.StorytellerDefName).And.Be("Cassandra");
        UpgradeSeed.Storyteller.Should().Be(DlcRowsScenarios.UpgradeBStoryteller).And.Be("Randy");
        UpgradeSeed.Difficulty.Should().Be(DlcRowsScenarios.UpgradeBDifficulty).And.Be("Rough");
        UpgradeSeed.FromStoryteller.Should().Be(DlcRowsScenarios.UpgradeStoryteller);
        UpgradeSeed.FromDifficulty.Should().Be(DlcRowsScenarios.UpgradeDifficulty);
    }

    [Test]
    public void TheFirstReads_AreRunPreconditionsOnTheWorldDefault_AndChecksOnEveryColonysOwnValues()
    {
        var plan = Build(Row);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var at = T(DlcRowsScenarios.UpgradeReadAt);
            // What the seed carries: a precondition (never a leg), so a seed without it ends inconclusive, not fail.
            lines.Should().Contain($"{at} precondition difficulty-def spectator Peaceful world-default-difficulty");
            lines.Should().Contain($"{at} precondition storyteller-def spectator Cassandra world-default-storyteller");
            lines.Should().Contain($"{at} precondition dial spectator:classicMortars false world-classic-off");
            lines.Where(l => l.Contains(" precondition ")).Should().OnlyContain(l => !l.EndsWith(" leg"));
            // What the product kept: A its Custom difficulty with the dials the seed saved, B the edited built-in one, both colonies read by both roles.
            lines.Should().Contain($"{at} expect-read difficulty-def 16 Custom");
            lines.Should().Contain($"{at} expect-read storyteller-def 16 Cassandra");
            lines.Should().Contain($"{at} expect-read dial 16:threatScale 0.4");
            lines.Should().Contain($"{at} expect-read dial 16:cropYieldFactor 2");
            lines.Should().Contain($"{at} expect-read dial 16:colonistMoodOffset 7");
            lines.Should().Contain($"{at} expect-read dial 16:researchSpeedFactor 1.5");
            lines.Should().Contain($"{at} expect-read dial 16:tradePriceFactorLoss 0.25");
            // Rough's values, which the UI copies when Custom is picked (a rebuild from the Custom def reads 0, 1, 1 and 1 here).
            lines.Should().Contain($"{at} expect-read dial 16:studyEfficiencyFactor 1");
            lines.Should().Contain($"{at} expect-read dial 16:scariaRotChance 0.6");
            lines.Should().Contain($"{at} expect-read dial 16:adaptationEffectFactor 0.9");
            lines.Should().Contain($"{at} expect-read dial 16:nomadicMineableResourcesFactor 0.5");
            lines.Should().Contain($"{at} expect-read difficulty-def 18 Rough");
            lines.Should().Contain($"{at} expect-read storyteller-def 18 Randy");
            lines.Should().Contain($"{at} expect-read dial 18:threatScale 1");
            lines.Should().Contain($"{at} expect-read dial 18:colonistMoodOffset 0");
            lines.Should().Contain($"{at} expect-read dial 18:cropYieldFactor 1");
            foreach (var colony in new[] { "16", "18" })
            {
                // Classic mortars come from the world default (off), also for A, whose saved Custom difficulty has them on: the pin. No colony starts on cooldown.
                lines.Should().Contain($"{at} expect-read dial {colony}:classicMortars false");
                lines.Should().Contain($"{at} expect-read dial {colony}:classicMortars $wdMortars");
                lines.Should().Contain($"{at} expect-read last-change {colony} none");
                lines.Should().Contain($"{at} expect-read cooldown-left {colony} 0");
            }

            lines.Should().Contain($"{at} expect-read dial spectator:classicMortars *>wdMortars");
            lines.Should().Contain($"{at} expect-read difficulty-mode - free");
        }
    }

    [Test]
    public void TheMortarPin_IsRead_OnAColonyWhoseSavedCustomDifficultyHasThemOn_SoATreeWithoutPinAfterLoadFails()
    {
        // The seed saves A's classic mortars on (the Look default of the node: no node), the world default is off. After the load the
        // pin makes A's off. A tree without PinAfterLoad reads true, which the literal `false` and the capture of the world default both refuse.
        UpgradeSeed.ClassicMortars.Should().BeTrue("A's saved Custom difficulty has them on");
        UpgradeSeed.WorldClassicMortars.Should().BeFalse("the world default, and the row's precondition");
        var plan = Build(Row);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var reads = role.Steps.Where(x => x.Verb == "expect-read" && x.Args.Count >= 2 && x.Args[0] == "dial" && x.Args[1] == "16:classicMortars")
                .Select(x => x.Args[2]).ToList();
            reads.Should().Contain("false").And.Contain("$wdMortars");
            reads.Should().NotContain("true");
        }
    }

    [Test]
    public void TheMainRow_NeedsNoOldQuest_SoItsSeedMakesWithNoHandStep()
    {
        var plan = Build(Row);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
            Lines(role).Should().NotContain(l => l.Contains(Root) || l.Contains("quests ") || l.Contains("colony-stamp") || l.Contains("quest-weight"));
    }

    [Test]
    public void ACDifficultyChangeByA_AppliesAtOnce_AndLeavesBAlone()
    {
        var plan = Build(Row);
        Lines(plan.PlanA).Should().Contain($"{T(DlcRowsScenarios.UpgradeChangeAt)} difficulty-set 16 Rough");
        Lines(plan.PlanB).Should().NotContain(l => l.Contains("difficulty-set"));
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var at = T(DlcRowsScenarios.UpgradeChangedAt);
            lines.Should().Contain($"{at} expect-read difficulty-def 16 Rough");
            lines.Should().Contain($"{at} expect-read dial 16:threatScale 1");
            lines.Should().Contain($"{at} expect-read last-change 16 !none");
            lines.Should().Contain($"{at} expect-read cooldown-left 16 >0");
            lines.Should().Contain($"{at} expect-read refusals cooldown 0");
            lines.Should().Contain($"{at} expect-read refusals any 0");
            lines.Should().Contain($"{at} expect-read storyteller-def 16 Cassandra");
            lines.Should().Contain($"{at} expect-read difficulty-def 18 Rough");
            lines.Should().Contain($"{at} expect-read storyteller-def 18 Randy");
            lines.Should().Contain($"{at} expect-read last-change 18 none");
            foreach (var colony in new[] { "16", "18" })
                lines.Should().Contain($"{at} expect-read dial {colony}:classicMortars false", "the pin holds after A's change too");
        }
    }

    [Test]
    public void TheJoinPoint_ComesBeforeBsRejoin_AndTheSameReadsRepeatOnBothRoles()
    {
        var plan = Build(Row);
        plan.JoinPointBeforeRejoin.Should().BeTrue("the rig raises the signal that the join point completed");
        plan.Actions.OfType<ConsoleAt>().Should().ContainSingle().Which.Should()
            .Be(new ConsoleAt(Start + DlcRowsScenarios.UpgradeJoinPointAt, "joinpoint"));
        Lines(plan.PlanB).Should().Contain(l => l.Contains(JoinOrderCheck.DoneSignal) && l.Contains("rejoin"));
        Lines(plan.PlanA).Should().NotContain(l => l.Contains(" rejoin"));
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            var after = T(DlcRowsScenarios.UpgradeAfterJoin);
            foreach (var colony in new[] { "16", "18" })
            {
                lines.Should().Contain($"{after} expect-read dial {colony}:classicMortars $wdMortars");
                lines.Should().Contain($"{after} expect-read dial {colony}:classicMortars false");
            }

            lines.Should().Contain($"{after} expect-read storyteller-def 16 Cassandra");
            lines.Should().Contain($"{after} expect-read storyteller-def 18 Randy");
            lines.Should().Contain($"{after} expect-read difficulty-def 16 Rough");
            lines.Should().Contain($"{after} expect-read dial 16:threatScale 1");
            lines.Should().Contain($"{after} expect-read last-change 16 !none");
            lines.Should().Contain($"{after} expect-read difficulty-def 18 Rough");
            lines.Should().Contain($"{after} expect-read dial 18:colonistMoodOffset 0");
            lines.Should().Contain($"{after} expect-read last-change 18 none");
            lines.Should().Contain($"{after} expect-read difficulty-mode - free");
        }
    }

    [Test]
    public void TheServersFactionListLine_IsExpected_AfterTheJoinPoint()
    {
        var plan = Build(Row);
        plan.FactionList.Should().Be(new FactionListExpect(0, 0), "no forged move; the check then needs the server's list line, which says the join point upload carried the list");
    }

    [Test]
    public void TheRowSendsNothingButTheChange_AndEveryPlanEndsWithTheNoErrorCheck()
    {
        var plan = Build(Row);
        foreach (var role in new[] { plan.PlanA, plan.PlanB })
        {
            var lines = Lines(role);
            lines.Should().NotContain(l => l.Contains("quest-generate") || l.Contains("devaction") || l.Contains("forge-"));
            lines.Should().Contain(l => l.Contains("expect-no-error"));
        }
    }

    [Test]
    public void ARoleThatLacksTheFacts_IsRefused_AndTheDocsNameTheRowTheSeedAndTheControls()
    {
        var facts = new SeedFacts(new Dictionary<string, string> { ["aFaction"] = "16" });
        DlcRowsScenarios.MissingFact(Row, facts).Should().Be("bFaction");

        var docs = File.ReadAllText(Root_("docs/harness.md"));
        docs.Should().Contain("| `" + Row + "` |").And.Contain(Seed).And.Contain("8ddd431");
        docs.Should().Contain("### The upgrade row");
        docs.Should().Contain("Control").And.Contain("PinAfterLoad").And.Contain("derive-upgrade-seed")
            .And.Contain("two-colony-012q").And.Contain("customDifficulty").And.Contain("96 MB");
        Section(docs).Should().Contain("only the first read", "the later mortar reads also pass through Apply").And.Contain("CopyFrom(DifficultyDefOf.Rough)")
            .And.Contain("Difficulties.xml");
        Section(docs).Should().Contain("not saved by this tree's 0.1.3 line", "the marker is worded for what it proves")
            .And.NotContain("dlc-two-colony-012", "the seed was renamed to the base seed's family");
    }

    private static string Section(string docs)
    {
        var start = docs.IndexOf("### The upgrade row", StringComparison.Ordinal);
        var end = docs.IndexOf("\n### ", start + 5, StringComparison.Ordinal);
        return docs[start..end];
    }

    [Test]
    public void EveryRunCommandOfTheRecipe_PassesTheRefusalOfItsSeed_SoTheSeedCanBeMadeAndUsed()
    {
        // The recipe runs `qh-joinpoint` on a 0.1.2 build and the two rows on the derived seeds; each command line must be accepted by the plan's own refusal.
        var docs = File.ReadAllText(Root_("docs/harness.md"));
        var commands = System.Text.RegularExpressions.Regex.Matches(Section(docs), @"mp-harness run (?<row>[a-z0-9-]+) (?<opts>[^`\r\n]*)")
            .Select(m => (Row: m.Groups["row"].Value, Opts: m.Groups["opts"].Value)).ToList();
        commands.Select(c => c.Row).Should().Contain(["qh-joinpoint", Row, Qcd3]);
        foreach (var (row, opts) in commands)
        {
            var seed = System.Text.RegularExpressions.Regex.Match(opts, @"--seed ([a-z0-9-]+)").Groups[1].Value;
            seed.Should().NotBeEmpty($"{row} names its seed in the recipe");
            var info = new SeedInfo(seed, true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(18, 1)], Start, 218542);
            Scenarios.AllNames.Should().Contain(row);
            Scenarios.Refusal(row, info).Should().BeNull($"`run {row} {opts.Trim()}` is the recipe's own line");
        }
    }

    private static string Root_(string path) => DlcRowsScenariosTest.Root(path);
}
