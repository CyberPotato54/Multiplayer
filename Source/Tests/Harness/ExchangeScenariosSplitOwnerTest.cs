using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

// v0.1.2 (plan-harness-ext Task 7), row split-owner: the owner of the seed's caravan splits it the way the dialog does,
// so the owner's count and accept pass the session checks. Both roles read two caravans at the end, the moved pawn in
// another caravan than the kept one.
public partial class ExchangeScenariosTest
{
    [Test]
    public void SplitOwner_PlanA_HasTheSplitSequenceInOrder()
    {
        var p = Build("split-owner");

        Lines(p.PlanA).SkipWhile(l => !l.Contains("bind-caravan-pawn")).Should().Equal(
            "when timer >= 3600 do bind-caravan-pawn mover 21 last",
            "when playing do bind-caravan-pawn stayer 21 first",
            "when playing do expect-read caravan-of $mover *>origin",
            "when playing do expect-read caravan-of $stayer $origin",
            "when playing do expect-read caravans - 1",
            "when playing do split-open 21",
            "when playing do transfer-count $mover 1",
            "when playing do wait-read transfer-count $mover 1 counted",
            "when event counted do expect-read transfer-count $mover 1",
            "when timer += 600 do split-accept",
            "when playing do wait-read caravans - 2 split",
            "when timer >= 4800 do expect-read caravans - 2",
            "when event split do expect-read caravan-of $mover !$origin",
            "when event split do expect-read caravan-of $stayer $origin",
            "when event split do expect-read caravans - 2",
            "when timer >= 5880 do expect-no-error unknown",
            "when timer >= 6000 do mark end",
            "when event end do quit");
    }

    [Test]
    public void SplitOwner_PlanB_WaitsForTwoCaravans()
    {
        var p = Build("split-owner");

        Lines(p.PlanB).Should().ContainInOrder(
            "when playing do join-faction 17",
            "when timer >= 3600 do bind-caravan-pawn mover 21 last",
            "when playing do wait-read transfer-count $mover 1 counted",
            "when playing do wait-read caravans - 2 split",
            "when timer >= 4800 do expect-read caravans - 2",
            "when event split do expect-read caravan-of $mover !$origin",
            "when event split do expect-read caravans - 2",
            "when timer >= 5880 do expect-no-error unknown",
            "when timer >= 6000 do mark end",
            "when event end do quit");
        Lines(p.PlanB).Should().NotContain(l => l.Contains("split-accept") || l.Contains("split-open") ||
                                                l.Contains("transfer-count $mover 1") && !l.Contains("wait-read"));
    }

    // The check at a known timer comes before the steps that wait for the split signal, so a split that never happens
    // fails that check on each role instead of ending the run inconclusive.
    [Test]
    public void SplitOwner_ReadsTheResultAtAKnownTimer_BeforeAnyStepThatWaitsForTheSplit()
    {
        var p = Build("split-owner");

        foreach (var plan in new[] { p.PlanA, p.PlanB })
        {
            var lines = Lines(plan);
            var check = Array.IndexOf(lines, "when timer >= 4800 do expect-read caravans - 2");
            check.Should().BeGreaterThan(-1, plan.Role);
            lines.Take(check).Should().NotContain(l => l.StartsWith("when event split"), plan.Role);
        }
    }

    [Test]
    public void SplitOwner_RefusesASeedWithAOnePawnCaravan()
    {
        var values = AllFacts().Values.ToDictionary(kv => kv.Key, kv => kv.Value);
        values["caravanPawns"] = "1";

        var act = () => Build("split-owner", facts: new SeedFacts(values));

        act.Should().Throw<ArgumentException>();
        ExchangeScenarios.CaravanRefusal("split-owner", Trade, new SeedFacts(values)).Should().NotBeNull();
        ExchangeScenarios.CaravanRefusal("split-owner", Trade, AllFacts()).Should().BeNull();
    }

    [Test]
    public void SplitOwner_NeedsNoDebugMode()
    {
        ExchangeScenarios.NeedsDebugMode("split-owner").Should().BeFalse();
        Scenarios.NeedsDebugMode("split-owner").Should().BeFalse();
        Build("split-owner").Settings.DebugMode.Should().BeFalse();
        Lines(Build("split-owner").PlanA).Should().NotContain(l => l.Contains("god-mode") || l.Contains("devaction"));
    }

    [Test]
    public void SplitOwner_IsInTheNameList_AndDefaultTicksIs6000()
    {
        ExchangeScenarios.Names.Should().Contain("split-owner");
        Scenarios.AllNames.Should().Contain("split-owner");
        ExchangeScenarios.DefaultTicks("split-owner").Should().Be(6000);
        ExchangeScenarios.MinTicks("split-owner").Should().Be(6000);
        ExchangeScenarios.MissingFact("split-owner", null).Should().Be("aFaction");
        var without = new SeedFacts(AllFacts().Values.Where(kv => kv.Key != "caravanPawns")
            .ToDictionary(kv => kv.Key, kv => kv.Value));
        ExchangeScenarios.MissingFact("split-owner", without).Should().Be("caravanPawns");
    }
}
