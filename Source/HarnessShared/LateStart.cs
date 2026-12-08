namespace Multiplayer.Harness.Shared;

/// <summary>A role that began playing long after its plan's first absolute timed step was due. Step: the step's
/// number (1-based). Due: its `timer >=` value. Timer: the timer of the role's first playing frame.</summary>
public sealed record LateStart(int Step, int Due, int Timer);

/// <summary>Rig B: the joining role can finish its catch-up many thousands of timers after the timers its plan was written
/// for. Every `timer >= N` step already due then runs at once, so the role runs its whole plan in one burst and reads
/// state after the other role's actions. The check runs once, at the process's first playing frame (a step that waits
/// for a slow verb is not a late start, and a restarted process is not judged). Only the first absolute timed step counts,
/// and only when no event step gates it. A `timer +=` step before it only delays it, so it does not hide a late start
/// (rig-1207 b: `timer += 600` then `timer >= 45095`, played at 55798). A plan that waits on an event stays unjudged.</summary>
public static class LateStartGuard
{
    public const string EventName = "latestart";

    /// <summary>How many timers past a step's value the role may begin playing without a flag. Healthy rig A runs reach +557
    /// (the role plays 557 timers after its first step) and the smallest true late start measured on rig B is +2354, so 1200 sits
    /// between them: lag of a few hundred timers changes nothing a plan reads, and rig B's gap was 14,000 or more.</summary>
    public const int Slack = 1200;

    public static LateStart? Check(IReadOnlyList<PlanStep> steps, int playingTimer)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var condition = steps[i].Condition;
            switch (condition.Kind)
            {
                case ConditionKind.TimerAtLeast:
                    return playingTimer > condition.Number + Slack ? new LateStart(i + 1, condition.Number, playingTimer) : null;
                case ConditionKind.Event:
                    return null;
            }
        }

        return null;
    }

    /// <summary>Whether the rig sent a console join point more than Slack timers after its tick: the row's timeline did not run
    /// as written (rig B: b played 16,700 timers late, so both join points went out together). Only a join point is judged: the
    /// healthy rig A sends it at most +573 late and a true late start from +2,781, but a start-shifted `faction add` is sent only
    /// after both roles play, so it is always +1,211 to +2,892 late on a healthy rig.</summary>
    public static bool ActionIsLate(string command, int dueTick, int clock) =>
        command == "joinpoint" && clock > dueTick + Slack;

    public static string ActionText(string command, int dueTick, int clock) =>
        $"rig action '{command}' for tick {dueTick} was sent at clock {clock}, {clock - dueTick} timers late (slack {Slack}); " +
        "the row's timeline did not run as written, so the run ends inconclusive (its checks still ran)";
}
