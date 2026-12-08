using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The seed a run writes is known before its plan is built (design-parallel-rig.md section 9), so a run with
/// concurrentRuns 2 takes its writer lock before it starts.
public partial class ScenariosTest
{
    // A property: the order of static field initialisers across the parts of a partial class is unspecified.
    private static SeedInfo[] WrittenSeedInputs => new[]
    {
        Plain, Mf, TwoColonies,
        new("econ-a", true, true, 16, new[] { 0 }), new("econ-a-sync", true, false, 16, new[] { 0 }),
        new("econ-ab", true, true, 16, new[] { 0, 1 }, new[] { new SeedColony(16, 0), new SeedColony(17, 1) }),
        TwoColonies with { Name = "two-colony-lw" },
        // The caravan world news rows need the seed's start tick (A229).
        TwoColonies with { Name = "two-colony-tick", StartTick = 218542 },
        // The DLC rows run on their own seeds by name (A234 L7).
        TwoColonies with { Name = "two-colony-trade", StartTick = 218542 },
        TwoColonies with { Name = "dlc-two-colony", StartTick = 218542 },
        TwoColonies with { Name = "dlc-day6", StartTick = 218542 },
        TwoColonies with { Name = "dlc-two-colony-ri2", StartTick = 627233 },
        // The old world cooldown row (dlc-qcd3) runs on a world saved by a 0.1.2 build.
        TwoColonies with { Name = "dlc-two-colony-qcd-old", StartTick = 218542 },
        // The upgrade row (upgrade-012) runs on a world saved by 0.1.2 (edited by derive-upgrade-seed).
        TwoColonies with { Name = "two-colony-012", StartTick = 218542 },
    };

    [Test]
    public void WrittenSeed_MatchesTheBuiltPlansOutput()
    {
        foreach (var name in Scenarios.AllNames)
        {
            var built = 0;
            foreach (var seed in WrittenSeedInputs)
                foreach (var outSeed in new[] { "two-colony", "other" })
                {
                    ScenarioPlan plan;
                    try
                    {
                        plan = Scenarios.Build(new ScenarioOptions(name, seed, RunDir, Scenarios.DefaultTicks(name),
                            OutSeed: outSeed, Facts: ExchangeScenariosTest.AllFacts(),
                            DebugMode: ExchangeScenarios.NeedsDebugMode(name)));
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }

                    built++;
                    Scenarios.WrittenSeed(name, outSeed, seed).Should().Be(plan.Output?.Name,
                        $"{name} on {seed.Name} with --out-seed {outSeed}");
                }

            built.Should().BePositive($"{name} builds on one of the test seeds");
        }

        Scenarios.WrittenSeed("second-colony", "other", Mf).Should().Be("other");
        Scenarios.WrittenSeed("econ-seed-b", "two-colony", WrittenSeedInputs[4]).Should().Be("econ-ab-sync");
        Scenarios.WrittenSeed("pair-run", "two-colony", Plain).Should().BeNull();
    }
}
