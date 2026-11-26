using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The create-faction verb mirrors the real pages (design-sync 2.7): the scenario of the Create Faction tab, the preset
/// and the structure of the ideoligion page, and a cancelled look at another scenario's pages first.
[TestFixture]
public class CreateFactionArgsTest
{
    private const string Header = "role=b\nevents=/tmp/e.log\n";

    [Test]
    public void TheNameAlone_IsTodaysCreation()
    {
        var args = CreateFactionArgs.Parse(["HarnessColonyB"]);

        args.Should().Be(new CreateFactionArgs("HarnessColonyB"));
        args.ToArgs().Should().Equal("HarnessColonyB");
    }

    [Test]
    public void EveryOption_RoundTrips()
    {
        var args = new CreateFactionArgs("HarnessColonyB", "MealSurvivalPack:40", "TheAnomaly", "Unity_Family",
            "random", "LostTribe", 200);

        args.ToArgs().Should().Equal("HarnessColonyB", "MealSurvivalPack:40", "--scenario", "TheAnomaly", "--ideo",
            "Unity_Family", "--structure", "random", "--cancel-first", "LostTribe", "--map-size", "200");
        CreateFactionArgs.Parse(args.ToArgs()).Should().Be(args);
    }

    [Test]
    public void TheMapSize_DefaultsTo250()
    {
        CreateFactionArgs.Parse(["B"]).MapSizeOrDefault.Should().Be(250);
        CreateFactionArgs.Parse(["B", "--map-size", "225"]).MapSizeOrDefault.Should().Be(225);
        CreateFactionArgs.Parse(["B", "--map-size", "225"]).ToArgs().Should().Equal("B", "--map-size", "225");
    }

    [Test]
    public void TheOptionsMayComeInAnyOrder()
    {
        CreateFactionArgs.Parse(["B", "--cancel-first", "TheAnomaly", "--scenario", "Crashlanded"]).Should()
            .Be(new CreateFactionArgs("B", Scenario: "Crashlanded", CancelFirst: "TheAnomaly"));
    }

    [TestCase(new[] { "B", "--map" },
        "'--map' is not one of --scenario, --ideo, --structure, --cancel-first, --map-size")]
    [TestCase(new[] { "B", "Meal:1", "Meal:2" },
        "'Meal:2' is not one of --scenario, --ideo, --structure, --cancel-first, --map-size")]
    [TestCase(new[] { "B", "--map-size", "300" }, "--map-size must be one of 200, 225, 250, got '300'")]
    [TestCase(new[] { "B", "--map-size", "big" }, "--map-size must be one of 200, 225, 250, got 'big'")]
    [TestCase(new[] { "B", "--scenario" }, "--scenario needs a value")]
    [TestCase(new[] { "B", "--scenario", "--ideo", "X" }, "--scenario needs a value")]
    [TestCase(new[] { "B", "--scenario", "A", "--scenario", "B" }, "--scenario is given twice")]
    [TestCase(new[] { "B", "--structure", "random" },
        "--structure needs --ideo: the structure is picked on the ideoligion page")]
    [TestCase(new[] { "B", "--scenario", "The-Anomaly" }, "--scenario needs a def name, got 'The-Anomaly'")]
    [TestCase(new[] { "--scenario", "X" }, "the faction name is missing before '--scenario'")]
    [TestCase(new[] { "B", "Meal" }, "the starting item must be Def:count with a count of 1 or more, got 'Meal'")]
    public void BadArguments_AreRefused(string[] args, string refusal)
    {
        CreateFactionArgs.Check(args).Should().Be(refusal);
        var act = () => CreateFactionArgs.Parse(args);
        act.Should().Throw<ArgumentException>().WithMessage(refusal);
    }

    [Test]
    public void ThePlanParser_TakesTheOptions()
    {
        var plan = PlanParser.Parse(Header +
            "when playing do create-faction HarnessColonyB --scenario Crashlanded --ideo Unity_Family --structure random\n");

        plan.Steps[0].Args.Should().Equal("HarnessColonyB", "--scenario", "Crashlanded", "--ideo", "Unity_Family",
            "--structure", "random");
    }

    [Test]
    public void ThePlanParser_RefusesABadOption()
    {
        var act = () => PlanParser.Parse(Header + "when playing do create-faction HarnessColonyB --structure random\n");

        act.Should().Throw<PlanException>().Where(e => e.Line == 3 &&
            e.Reason == "create-faction: --structure needs --ideo: the structure is picked on the ideoligion page");
    }

    [TestCase("when tick == 600 do scenario-read")]
    [TestCase("when tick == 600 do ideo-read")]
    [TestCase("when tick == 600 do static-read RaidDelayTicks")]
    [TestCase("when playing do scenario-read")]
    [TestCase("when playing do cctor CompCableConnection")]
    [TestCase("when playing do cctor CompCableConnection 3000")]
    [TestCase("when playing do cctor QuestNode_Root_AncientSignalActivation")]
    [TestCase("when timer >= 3000 do build-free 0 Electroharvester -")]
    [TestCase("when timer >= 3000 do build-free $aMap Electroharvester -")]
    public void ThePlanParser_TakesTheReadAndHookVerbs(string line)
    {
        PlanParser.Parse(Header + line + "\n").Steps.Should().HaveCount(1);
    }

    [TestCase("when tick == 600 do static-read Other",
        "static-read: the static must be one of RaidDelayTicks, got 'Other'")]
    [TestCase("when playing do cctor Text",
        "cctor: the class must be one of CompCableConnection, QuestNode_Root_AncientSignalActivation, got 'Text'")]
    [TestCase("when playing do cctor CompCableConnection soon",
        "cctor: the timer bound must be an integer >= 0, got 'soon'")]
    [TestCase("when playing do build-free x Electroharvester -", "build-free: the map must be a map id or a $name, got 'x'")]
    [TestCase("when tick == 600 do cctor CompCableConnection", "cctor cannot run at tick == N")]
    [TestCase("when tick == 600 do build-free 0 Electroharvester -", "build-free cannot run at tick == N")]
    public void ThePlanParser_RefusesBadReadAndHookSteps(string line, string reason)
    {
        var act = () => PlanParser.Parse(Header + line + "\n");

        act.Should().Throw<PlanException>().Where(e => e.Line == 3 && e.Reason == reason);
    }

    [Test]
    public void TheTribeSeed_PassesLostTribeToTheSeedVerb()
    {
        var run = Path.Combine("runs", "r");
        var outZip = Path.Combine(run, "seed", "out.zip");

        SeedCommand.Seeds["mf-tribe"].Should().Be((true, true));
        var text = PlanText.Format(SeedCommand.SeedPlan(run, "mf-tribe"));
        text.Should().Contain($"when menu do seed harness 120 0.05 1 1 {outZip} LostTribe");
        PlanParser.Parse(text).Steps[0].Args.Should().HaveCount(7);
        SeedCommand.SeedPlan(run, "mf").Steps[0].Args.Should().HaveCount(6);
    }
}
