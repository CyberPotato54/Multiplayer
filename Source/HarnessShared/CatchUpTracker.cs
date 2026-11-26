namespace Multiplayer.Harness.Shared;

/// <summary>One catch-up: the largest number of ticks the client was behind, when the first reading over StartBehind
/// came, how long it took to fall under DoneBehind, and the timer at that reading.</summary>
public sealed record CatchUpRecord(int MaxBehind, double StartSeconds, double Seconds, int Timer);

/// <summary>Finds the client's catch-ups from its frames: a catch-up starts at the first reading over StartBehind
/// (also when it is the very first reading) and ends at the first reading under DoneBehind.</summary>
public sealed class CatchUpTracker
{
    public const int StartBehind = 90, DoneBehind = 30;

    private bool open;
    private int maxBehind;
    private double startSeconds;

    /// <summary>One frame: behind is TickUntil minus Timer. A record comes back on the frame that ends a catch-up.
    /// </summary>
    public CatchUpRecord? Observe(double realSeconds, int timer, int behind)
    {
        if (!open)
        {
            if (behind <= StartBehind)
                return null;
            open = true;
            maxBehind = behind;
            startSeconds = realSeconds;
            return null;
        }
        if (behind > maxBehind)
            maxBehind = behind;
        if (behind >= DoneBehind)
            return null;
        open = false;
        return new CatchUpRecord(maxBehind, startSeconds, realSeconds - startSeconds, timer);
    }
}
