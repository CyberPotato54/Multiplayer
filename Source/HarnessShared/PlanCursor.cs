namespace Multiplayer.Harness.Shared;

/// <summary>The rule of the plan's one sequential cursor: the step the cursor stands on runs when its condition holds, and no
/// step after it runs before. The driver's PlanRunner calls it for every condition but the menu, and a test walks a plan
/// through it, so a plan that can never get past a step (an Event step whose signal only a later step raises) shows up
/// without a game.</summary>
public static class PlanCursor
{
    /// <summary>Whether the condition holds now. `baseline` is the timer when the previous step finished (the TimerAfter
    /// base, already taken); `raised` says whether a signal has been raised. A tick step never holds here: it leaves the
    /// cursor (TickSchedule). `canAct` false (a long event is current or waiting, or a reload runs: CanActRule) holds every
    /// step, so no step begins while a synced write would run locally.</summary>
    public static bool Holds(PlanCondition condition, bool playing, int timer, int baseline, Func<string, bool> raised,
        bool canAct = true)
    {
        if (!canAct)
            return false;
        switch (condition.Kind)
        {
            case ConditionKind.Playing:
                return playing;
            case ConditionKind.TimerAtLeast:
                return playing && timer >= condition.Number;
            case ConditionKind.TimerAfter:
                return playing && timer >= baseline + condition.Number;
            case ConditionKind.Event:
                return condition.Name != null && raised(condition.Name);
            default:
                return false;
        }
    }
}
