using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The rules of the economy seeds that ruling A96 pins: the wall cells, the difficulty, the colonists at home, the
/// medicine and the world the seed-making runs store.
[TestFixture]
public class EconSeedRulesTest
{
    // The five wall cells (A96 a): the first cells in the given order that are free and accept the steel wall.

    [Test]
    public void WallCells_KeepTheOrderAndSkipACellTheWallRefuses()
    {
        var cells = Enumerable.Range(1, 20).ToList();

        var picked = WallCells.Pick(cells, c => c != 2, c => c % 2 == 1 || c > 10, 5);

        // 2 is not free, 4 6 8 10 refuse the wall: the first five that pass are 1 3 5 7 9.
        picked.Should().Equal(1, 3, 5, 7, 9);
    }

    [Test]
    public void WallCells_AskTheWallOnlyOfFreeCells_AndStopAtTheCount()
    {
        var asked = new List<int>();

        var picked = WallCells.Pick(Enumerable.Range(1, 100), c => c % 3 != 0, c =>
        {
            asked.Add(c);
            return true;
        }, 4);

        picked.Should().Equal(1, 2, 4, 5);
        asked.Should().Equal(1, 2, 4, 5);
    }

    [Test]
    public void WallCells_ReturnFewerWhenTheCandidatesRunOut()
    {
        WallCells.Pick(Enumerable.Range(1, 10), _ => true, c => c > 8, 5).Should().Equal(9, 10);
        WallCells.Pick(Enumerable.Range(1, 10), _ => true, _ => false, 5).Should().BeEmpty();
    }

    [Test]
    public void WallCells_TheSeedTakesFive()
    {
        WallCells.Count.Should().Be(5);
    }

    // The difficulty and the storyteller (A96 b).

    [Test]
    public void TheEconomySeeds_UsePeacefulAndKeepCassandra()
    {
        EconSeedRules.DifficultyDefName.Should().Be("Peaceful");
        EconSeedRules.StorytellerDefName.Should().Be("Cassandra");
    }

    [TestCase("econ-a")]
    [TestCase("econ-a-sync")]
    public void TheEconomySeedPlans_PassTheDifficultyToTheSeedVerb(string name)
    {
        var run = Path.Combine("runs", "r");
        var (mf, async) = SeedCommand.Seeds[name];
        var outZip = Path.Combine(run, "seed", "out.zip");

        var text = PlanText.Format(SeedCommand.SeedPlan(run, name));

        text.Should().Contain(
            $"econ-seed-a harness 120 0.05 {(mf ? 1 : 0)} {(async ? 1 : 0)} {outZip} Peaceful");
        PlanParser.Parse(text).Steps[0].Args[6].Should().Be(EconSeedRules.DifficultyDefName);
        SeedCommand.SeedTimeControls.Should().NotContainKey(name);
    }

    [Test]
    public void TheDriverKeepsTheDifficultyInArgSixAndNoTimeControl()
    {
        var verbs = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "GameVerbs.cs"));
        var econ = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "EconSeed.cs"));

        var plain = verbs[verbs.IndexOf("string TimeControlFor(", StringComparison.Ordinal)..];
        plain = plain[..plain.IndexOf(';', StringComparison.Ordinal)];
        // The seventh argument is a time control or a scenario, told apart by value (A190 merge with mf-tribe).
        plain.Should().Contain("args.Skip(6)").And.Contain("IsTimeControl");

        econ.Should().Contain("override string TimeControlFor(");
        var over = econ[econ.IndexOf("string TimeControlFor(", StringComparison.Ordinal)..];
        over = over[..over.IndexOf(';', StringComparison.Ordinal)];
        over.Should().Contain("null").And.NotContain("args[6]");
    }

    [TestCase("plain")]
    [TestCase("mf")]
    public void TheOtherSeedPlans_KeepTheirSixArgumentsAndTheirDifficulty(string name)
    {
        var run = Path.Combine("runs", "r");

        var step = SeedCommand.SeedPlan(run, name).Steps[0];

        step.Verb.Should().Be("seed");
        step.Args.Should().HaveCount(6);
    }

    [Test]
    public void TheDriverReadsTheDifficultyFromTheVerbArgument_AndKeepsRoughForTheOthers()
    {
        var verbs = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "GameVerbs.cs"));
        var econ = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "EconSeed.cs"));

        verbs.Should().Contain("DifficultyDefOf.Rough");
        econ.Should().Contain("EconSeedRules.DifficultyDefName").And.Contain("EconSeedRules.StorytellerDefName");
        econ.Should().Contain("args[6]");

        // The statements themselves: the def comes from the argument (not DifficultyDefOf) and is looked up by name.
        var difficulty = econ[econ.IndexOf("DifficultyFor(", StringComparison.Ordinal)..
            econ.IndexOf("StorytellerFor(", StringComparison.Ordinal)];
        difficulty.Should().Contain("var name = args[6];").And.Contain("GetNamedSilentFail(name)")
            .And.NotContain("DifficultyDefOf");
    }

    // A's colonists at home (A96 c).

    [Test]
    public void ASeedWithThreeStartingColonists_AddsOneForTwoAtHome()
    {
        EconSeedRules.CaravanColonists.Should().Be(2);
        EconSeedRules.HomeColonists.Should().Be(2);
        EconSeedRules.ColonistsToAdd(3).Should().Be(1);
        EconSeedRules.ColonistsToAdd(4).Should().Be(0);
        EconSeedRules.ColonistsToAdd(5).Should().Be(0);
        EconSeedRules.ColonistsToAdd(2).Should().Be(2);
    }

    [Test]
    public void TheKitAllowsTheMedicineToo()
    {
        ColonyFood.KitDefs.Should().Equal("MealSurvivalPack", "MedicineIndustrial");
        ColonyFood.CheckDefList(string.Join(",", ColonyFood.KitDefs)).Should().BeNull();
    }

    [Test]
    public void ColonySeedB_AllowsTheWholeKitByTheSyncedVerb()
    {
        var plan = ExchangeScenarios.Build(new ScenarioOptions("econ-seed-b",
            new SeedInfo("econ-a", true, true, 16, [0]), "/runs/r", Ticks: 9000,
            Facts: new SeedFacts(new Dictionary<string, string>()), DebugMode: true));

        var kit = new[] { "$bMap", "MealSurvivalPack,MedicineIndustrial" };
        plan.PlanB.Steps.Should().Contain(s => s.Verb == "unforbid" && s.Args.SequenceEqual(kit));
    }

    [Test]
    public void TheSeedBuilder_AddsAnAdultColonistAndLeavesTheKitForbiddenFlagsAlone()
    {
        var econ = File.ReadAllText(Path.Combine(Root(), "Source", "HarnessDriver", "EconSeed.cs"));

        econ.Should().Contain("EconSeedRules.ColonistsToAdd").And.Contain("DevelopmentalStage.Adult");
        econ.Should().Contain("WallCells.Pick").And.Contain("CanDesignateCell");

        // The statements that matter: the colonist is added before the colony's food, the food loop covers the whole
        // kit, and the wall cells are picked with the designator's own test (not a constant true).
        var add = econ.IndexOf("AddHomeColonists(pawns, landing.Value);", StringComparison.Ordinal);
        var feed = econ.IndexOf("FeedColony(landing.Value);", StringComparison.Ordinal);
        add.Should().BeGreaterThan(0);
        feed.Should().BeGreaterThan(add);
        econ.Should().Contain("foreach (var defName in ColonyFood.KitDefs)")
            .And.Contain("Free, c => wallDesignator.CanDesignateCell(c).Accepted, WallCells.Count")
            .And.Contain("WorkTypeIsDisabled(WorkTypeDefOf.Doctor)");
    }

    // The world a seed-making run stores (A96 d).

    [Test]
    public void TheSeedMakingRuns_AreTheEconomyRunsThatExportASeed()
    {
        SeedGeneration.MakesSeed("econ-seed-b").Should().BeTrue();
        SeedGeneration.MakesSeed("econ-seed-c").Should().BeTrue();
        SeedGeneration.MakesSeed("stock-read").Should().BeFalse();
        SeedGeneration.MakesSeed("second-colony").Should().BeFalse();
    }

    // The server rewrites state.bin at every command-log save and at its stop, so the stored tick is the stop tick,
    // later than the last join point (task-11e: 9397 against 2153, 36230 against 13033, 54543 against 52670).

    [Test]
    public void ALastJoinPointAtOrAfterTheRunsLastTimer_WithTheStopTickAfterIt_Passes()
    {
        SeedGeneration.Refusal(36000, 37500, 36300).Should().BeNull();
        SeedGeneration.Refusal(36000, 36031, 36031).Should().BeNull();
        SeedGeneration.Refusal(36000, 39200, 36000).Should().BeNull();
        SeedGeneration.Refusal(52000, 54543, 52670).Should().BeNull();
    }

    [Test]
    public void ALastJoinPointBeforeTheRunsLastTimer_IsRefusedWithBothTicks()
    {
        var text = SeedGeneration.Refusal(36000, 36230, 13033);

        text.Should().Contain("13033").And.Contain("36000").And.Contain("last timer");
    }

    [Test]
    public void AStoredTickBeforeTheLastJoinPoint_IsRefused()
    {
        SeedGeneration.Refusal(36000, 36000, 36200).Should().Contain("36000").And.Contain("36200");
    }

    [Test]
    public void ARunWithNoStoredWorldOrNoJoinPoint_IsRefusedToo()
    {
        SeedGeneration.Refusal(36000, null, 36000).Should().Contain("state.bin");
        SeedGeneration.Refusal(36000, 36000, null).Should().Contain("join point");
    }

    [Test]
    public void TheLastJoinPoint_IsTheHighestTickOfTheCompletedLines()
    {
        SeedGeneration.LastJoinPointTick(
        [
            "Join point completed at tick 13033.", "something else", "Join point started at tick 40000 by A",
            "ERR Join point completed at tick 50000.", "Join point completed at tick 36012.",
            "Join point completed at tick 20000.",
        ]).Should().Be(36012);
        SeedGeneration.LastJoinPointTick(["nothing"]).Should().BeNull();
    }

    [Test]
    public void TheGraceKeepsTheSeedRunsInsideTheLimitOf15PlannedMinutes()
    {
        SeedGeneration.JoinPointGrace.Should().BeGreaterThanOrEqualTo(3000);
        Scenarios.PlannedMinutes("econ-seed-c", ExchangeScenarios.CaravanRunTicks).Should().BeLessThanOrEqualTo(15);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "HarnessDriver", "EconSeed.cs")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("the repository root is not above the tests");
    }
}
