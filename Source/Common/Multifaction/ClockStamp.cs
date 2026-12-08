namespace Multiplayer.Common.Multifaction;

/// <summary>
/// A tick stamp that was made on one clock and is judged on another keeps its remaining time when it moves to the
/// other clock. The clocks are the world clock and a map's clock, which differ under async time. An unset stamp (zero or
/// less) stays unset, and a set stamp stays at 1 or more so it never reads as unset.
/// </summary>
public static class ClockStamp
{
    public static int Rebase(int stamp, int fromClock, int toClock)
    {
        if (stamp <= 0) return stamp;
        long moved = (long)stamp + toClock - fromClock;
        if (moved < 1) return 1;
        return moved > int.MaxValue ? int.MaxValue : (int)moved;
    }
}
