using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// The marks of a plan count from the seed's start timer. A scenario writes its marks as ticks of play (`timer >= 4500`
/// is 4,500 ticks into the run, `--ticks 18000` is a run of 18,000 ticks), but the game and the rig compare them with
/// the absolute timer, and a seed opens at the timer where the run that made it ended (SeedInfo.StartTimer). A
/// two-colony-trade seed opens at 39,000 or more (36,230 before ruling A96 d), so without the shift every mark of an
/// 18,000-tick frame lies behind the first playing tick: the builds, the join point and the rejoin fire in one burst
/// and the run ends early. The
/// shift adds the start to every `timer >= N` and `tick == N` condition and to every console action; `timer += N`
/// counts from the step itself, events and `playing` have no number, and the end tick that sizes the run's budget
/// stays the count.
public static class StartShift
{
    /// The runs that make a seed end at a fixed timer: the budget of econ-seed-c (CaravanRunTicks) is planned minutes
    /// against the limit of 15, and the seed-making runs write their marks for the seeds they start from.
    private static readonly HashSet<string> SeedMakingRuns = ["econ-seed-b", "econ-seed-c", "second-colony"];

    /// The timers the scenario's marks move by on this seed: the seed's start timer, or 0 for a run that StartShift
    /// leaves alone. The rig uses it to name the timers of the savehash steps it compares (G62).
    public static int StartOf(string scenario, SeedInfo seed) =>
        SeedMakingRuns.Contains(scenario) ? 0 : seed.StartTimer;

    public static ScenarioPlan Apply(ScenarioOptions o, ScenarioPlan plan) =>
        StartOf(o.Scenario, o.Seed) is var start && start == 0
            ? plan
            : plan with
            {
                PlanA = Shift(plan.PlanA, start),
                PlanB = Shift(plan.PlanB, start),
                Actions = plan.Actions.Select(a => Shift(a, start)).ToList(),
                HeldHashes = plan.HeldHashes?.Select(h => h with { TickA = h.TickA + start, TickB = h.TickB + start })
                    .ToList(),
                CheckpointTicks = plan.CheckpointTicks?.Select(t => t + start).ToList(),
            };

    private static Plan Shift(Plan plan, int start) =>
        plan with { Steps = plan.Steps.Select(s => Shift(s, start)).ToList() };

    private static PlanStep Shift(PlanStep step, int start) =>
        step.Condition.Kind is ConditionKind.TimerAtLeast or ConditionKind.TickEquals
            ? step with { Condition = step.Condition with { Number = step.Condition.Number + start } }
            : step;

    private static RigAction Shift(RigAction action, int start) => action switch
    {
        ConsoleAt c => c with { Tick = c.Tick + start },
        RestartInstanceAfterQuit r => r with { Plan = Shift(r.Plan, start) },
        _ => action,
    };
}
