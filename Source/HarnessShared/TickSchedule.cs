namespace Multiplayer.Harness.Shared;

/// <summary>A tick step with its 1-based place in the plan's step list (G49's n).</summary>
public sealed record TickStep(int Index, PlanStep Step);

/// <summary>What one tick hook call has to do: write skip for each skipped step, run each due step.</summary>
public sealed record TickCall(IReadOnlyList<TickStep> Skipped, IReadOnlyList<TickStep> Due);

/// <summary>The `tick == N` steps of a plan, outside the sequential cursor (G47). Each runs once per process.</summary>
public sealed class TickSchedule
{
    private readonly List<TickStep> pending = new List<TickStep>();
    private readonly bool any;

    public TickSchedule(IReadOnlyList<PlanStep> steps)
    {
        for (var i = 0; i < steps.Count; i++)
            if (steps[i].Condition.Kind == ConditionKind.TickEquals)
                pending.Add(new TickStep(i + 1, steps[i]));
        any = pending.Count > 0;
    }

    /// <summary>The plan has a tick step.</summary>
    public bool Any => any;

    /// <summary>Skipped: pending steps with N below the timer. Due: pending steps with N equal to it, in file
    /// order. Both leave the pending list, so each step runs once.</summary>
    public TickCall OnTick(int timer)
    {
        var skipped = new List<TickStep>();
        var due = new List<TickStep>();
        foreach (var step in pending)
        {
            var n = step.Step.Condition.Number;
            if (n < timer)
                skipped.Add(step);
            else if (n == timer)
                due.Add(step);
        }
        foreach (var step in skipped)
            pending.Remove(step);
        foreach (var step in due)
            pending.Remove(step);
        return new TickCall(skipped, due);
    }

    public static bool SampledAt(int timer, int sample) => sample > 0 && timer % sample == 0;
}
