namespace Multiplayer.Harness.Shared;

/// <summary>The decision of the resume-paused watcher (ledger ruling A88): when a map that a pausing letter stopped
/// gets the plan's speed again, as a player who read the letter would press play. The gate sees one thing per frame,
/// whether the tickable's DesiredTimeSpeed reads Paused. A session pause stops the clock with the speed unchanged, so
/// it never reads Paused and the gate leaves it alone.
///
/// The gate starts disarmed: while the plan's own speed commands are still in flight a map reads Paused and nothing
/// has paused it. It arms when the speed reads nonzero. A Paused read while armed asks for one send and disarms, so a
/// command in flight sends nothing more; a nonzero read arms it again. A plan speed of 0 holds the gate off until the
/// plan sends a nonzero speed and the map has run.</summary>
public readonly record struct LetterPauseGate(bool Armed, bool PlanHold)
{
    /// <summary>The state of a watcher that has just started.</summary>
    public static LetterPauseGate Start => default;

    /// <summary>The state after one read of the speed, and whether the watcher sends the plan's speed now.</summary>
    public (LetterPauseGate Next, bool Send) Observe(bool paused)
    {
        if (!paused)
            return (this with { Armed = !PlanHold }, false);
        if (Armed && !PlanHold)
            return (this with { Armed = false }, true);
        return (this, false);
    }

    /// <summary>The state after the plan itself set the speed: 0 holds the map, a nonzero speed releases the hold and
    /// leaves the gate disarmed until the map has been read running.</summary>
    public LetterPauseGate PlanSpeed(int speed) => new(false, speed == 0);
}
