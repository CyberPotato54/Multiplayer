namespace Multiplayer.Harness;

/// When a delayed or chained instance restart is due (solo plan, Task 7).
public static class RestartDue
{
    /// ownExit: when this role's process exited after done. otherExit and otherPlaying: the other role's latest exit
    /// and playing event. A trigger counts only when it is later than ownExit. The delay runs from the latest event
    /// needed: the own exit and each trigger the restart asks for (afterExit, afterPlaying).
    public static bool Of(DateTime? ownExit, DateTime? otherExit, DateTime? otherPlaying, bool afterExit,
        bool afterPlaying, int delaySeconds, DateTime now)
    {
        if (ownExit is not { } own) return false;
        var latest = own;
        if (afterExit)
        {
            if (otherExit is not { } exit || exit <= own) return false;
            if (exit > latest) latest = exit;
        }

        if (afterPlaying)
        {
            if (otherPlaying is not { } playing || playing <= own) return false;
            if (playing > latest) latest = playing;
        }

        return now >= latest + TimeSpan.FromSeconds(delaySeconds);
    }
}
