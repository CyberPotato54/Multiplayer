using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The rows of design-sync 2.7 and 14a: second-colony with the creation options and the reads at its checkpoints, and
/// the two statics rows cable-first-use (D5) and raid-delay (D6).
public partial class ScenariosTest
{
    private static ScenarioPlan BuildCreate(CreateFactionArgs? create, int checkpoints = 0, SeedInfo? seed = null) =>
        Scenarios.Build(new ScenarioOptions("second-colony", seed ?? Mf, RunDir, Ticks: 9000, Checkpoints: checkpoints,
            Create: create));

    [Test]
    public void SecondColony_PassesTheCreationOptionsToBsCreateFaction()
    {
        var p = BuildCreate(new CreateFactionArgs("ignored", Scenario: "Crashlanded", Ideo: "Unity_Family",
            Structure: "random"));

        Lines(p.PlanB).Should().Contain("when playing do create-faction HarnessColonyB --scenario Crashlanded " +
                                        "--ideo Unity_Family --structure random");
        Lines(BuildCreate(new CreateFactionArgs("x", CancelFirst: "TheAnomaly"))
            .PlanB).Should().Contain("when playing do create-faction HarnessColonyB --cancel-first TheAnomaly");
        Lines(BuildCreate(null).PlanB).Should().Contain("when playing do create-faction HarnessColonyB");
        Lines(BuildCreate(new CreateFactionArgs("x", MapSize: 200)).PlanB).Should()
            .Contain("when playing do create-faction HarnessColonyB --map-size 200");
    }

    [Test]
    public void SecondColony_ReadsTheScenarioAndTheIdeoligionsAtEveryCheckpointOnBoth()
    {
        var p = BuildCreate(new CreateFactionArgs("x", Scenario: "TheAnomaly"), checkpoints: 3000);

        foreach (var plan in new[] { p.PlanA, p.PlanB })
            Lines(plan).Where(l => l.Contains("tick ==")).Should().Equal(
                "when tick == 3000 do savehash", "when tick == 3000 do scenario-read", "when tick == 3000 do ideo-read",
                "when tick == 6000 do savehash", "when tick == 6000 do scenario-read", "when tick == 6000 do ideo-read");
        PlanParser.Parse(PlanText.Format(p.PlanA));
        PlanParser.Parse(PlanText.Format(p.PlanB));
        // The other scenarios keep their checkpoints alone.
        Lines(BuildWithCheckpoints("pair-run", Mf, 6000).PlanA).Should().NotContain(l => l.Contains("read"));
        Lines(BuildCreate(null).PlanA).Should().NotContain(l => l.Contains("read"));
    }

    [Test]
    public void CableFirstUse_RunsTheHookOnBThenBuildsTheHarvesterOnA()
    {
        var p = Scenarios.Build(new ScenarioOptions("cable-first-use", TwoColonies, RunDir, Ticks: 9000,
            DebugMode: true));

        Lines(p.PlanB).Take(2).Should().Equal("when playing do join-faction 17",
            "when playing do cctor CompCableConnection 3000");
        var a = Lines(p.PlanA);
        a.Should().Contain("when playing do god-mode on");
        a.Should().Contain("when timer >= 3000 do build-free 0 Electroharvester -");
        a.Should().Contain("when playing do resume-paused 0 3").And.Contain("when playing do resume-paused 1 3");
        a.ToList().IndexOf("when playing do god-mode on").Should()
            .BeLessThan(a.ToList().IndexOf("when timer >= 3000 do build-free 0 Electroharvester -"));
        p.Settings.DebugMode.Should().BeTrue();
        Scenarios.DefaultTicks("cable-first-use").Should().Be(9000);
        Scenarios.NeedsDebugMode("cable-first-use").Should().BeTrue();
    }

    [Test]
    public void CableFirstUse_BoundsTheHookByTheShiftedBuildTimer()
    {
        var seed = TwoColonies with { StartTimer = 9119 };
        var p = Scenarios.Build(new ScenarioOptions("cable-first-use", seed, RunDir, Ticks: 9000, DebugMode: true));

        Lines(p.PlanB).Should().Contain("when playing do cctor CompCableConnection 12119");
        Lines(p.PlanA).Should().Contain("when timer >= 12119 do build-free 0 Electroharvester -");
    }

    [Test]
    public void CableFirstUse_NeedsTwoColonies()
    {
        Scenarios.Refusal("cable-first-use", Mf).Should().Be("cable-first-use needs a seed with two colonies");
        Scenarios.Refusal("cable-first-use", TwoColonies).Should().BeNull();
        Scenarios.Refusal("held-reload", Mf).Should().Be("held-reload needs a seed with two colonies");
    }

    [Test]
    public void RaidDelay_ReadsTheStaticOnBothAtTheSameTick()
    {
        var p = Scenarios.Build(new ScenarioOptions("raid-delay", Mf, RunDir, Ticks: 9000));

        foreach (var plan in new[] { p.PlanA, p.PlanB })
            Lines(plan).Where(l => l.Contains("tick ==")).Should().Equal(
                "when tick == 3000 do static-read RaidDelayTicks");
        Scenarios.Refusal("raid-delay", Plain).Should().BeNull();
        Scenarios.DefaultTicks("raid-delay").Should().Be(9000);
        Scenarios.NeedsDebugMode("raid-delay").Should().BeFalse();
        Scenarios.NeedsDebugMode("pair-run").Should().BeFalse();
        PlanParser.Parse(PlanText.Format(p.PlanA));
        PlanParser.Parse(PlanText.Format(p.PlanB));
    }
}
