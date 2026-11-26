using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

public sealed record UnrunTickStep(int Index, string Verb, int Tick);

/// Checks of a finished run against its plan.
public static class PlanCheck
{
    /// Each tick step of the plan with N below endTimer, other than quit, that no step or skip event with its n names.
    public static IReadOnlyList<UnrunTickStep> UnrunTickSteps(Plan plan, IReadOnlyList<HarnessEvent> events,
        int endTimer)
    {
        var named = new HashSet<int>();
        foreach (var e in events)
            if ((e.Name == "step" || e.Name == "skip") && e.GetInt("n") is { } n)
                named.Add(n);

        var result = new List<UnrunTickStep>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            if (step.Condition.Kind != ConditionKind.TickEquals || step.Verb == "quit") continue;
            if (step.Condition.Number >= endTimer || named.Contains(i + 1)) continue;
            result.Add(new UnrunTickStep(i + 1, step.Verb, step.Condition.Number));
        }

        return result;
    }
}
