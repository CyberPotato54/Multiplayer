using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The four rules of PlanCheck.UnrunTickSteps (S1 Task 7). The fourth, that only the latest process's events count,
/// lives in Rig.CheckTickSteps, which hands in that slice of the events; RigRestartTest covers it.
[TestFixture]
public class PlanCheckTest
{
    private static PlanStep Tick(int tick, string verb) =>
        new(new PlanCondition(ConditionKind.TickEquals, tick), verb, Array.Empty<string>());

    private static HarnessEvent Event(string name, int n) =>
        HarnessEvent.Create(DateTime.UnixEpoch, name, ("n", n.ToString()));

    private static Plan PlanOf(params PlanStep[] steps) => new("a", "events.log", steps);

    [Test]
    public void AStepNoEventNames_IsUnrun()
    {
        var plan = PlanOf(Tick(100, "savehash"), Tick(200, "mark"));

        var unrun = PlanCheck.UnrunTickSteps(plan, new[] { Event("step", 1) }, 1000);

        unrun.Should().Equal(new UnrunTickStep(2, "mark", 200));
    }

    [Test]
    public void ASkipEventNamesItsStep()
    {
        var plan = PlanOf(Tick(100, "fault-state"));

        PlanCheck.UnrunTickSteps(plan, new[] { Event("skip", 1) }, 1000).Should().BeEmpty();
    }

    [Test]
    public void TheQuitStep_IsLeftOut()
    {
        var plan = PlanOf(Tick(100, "quit"));

        PlanCheck.UnrunTickSteps(plan, Array.Empty<HarnessEvent>(), 1000).Should().BeEmpty();
    }

    [Test]
    public void AStepAtOrAfterTheEndTimer_IsLeftOut()
    {
        var plan = PlanOf(Tick(999, "mark"), Tick(1000, "mark"), Tick(1001, "mark"));

        var unrun = PlanCheck.UnrunTickSteps(plan, Array.Empty<HarnessEvent>(), 1000);

        unrun.Should().Equal(new UnrunTickStep(1, "mark", 999));
    }

    [Test]
    public void AStepWithAnotherCondition_IsLeftOut()
    {
        var plan = PlanOf(new PlanStep(new PlanCondition(ConditionKind.Playing), "mark", Array.Empty<string>()));

        PlanCheck.UnrunTickSteps(plan, Array.Empty<HarnessEvent>(), 1000).Should().BeEmpty();
    }
}
