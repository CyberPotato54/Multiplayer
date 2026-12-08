namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The mech boss summon wait of one colony on the world clock (v0.1.3 DLC clocks). Pure. The game's rule is "120,000 ticks (two days)
/// between two summons"; only the stamp it is judged against changes (one per colony instead of one for the game).
/// </summary>
public static class BossgroupRule
{
    /// <summary>The game's BossgroupWorker.TimeBetweenAllBossgroups: two days.</summary>
    public const int TimeBetween = 120000;

    /// <summary>The game's start value of lastBossgroupCalled: never called.</summary>
    public const int Unset = -9999999;

    /// <summary>The summon is on cooldown while less than <see cref="TimeBetween"/> ticks have passed since <paramref name="last"/>.</summary>
    public static bool OnCooldown(int now, int last) => (long)now - last < TimeBetween;

    /// <summary>
    /// Whether a stamp holds a call (the game's own test of the first-call letter: above zero). The unset value and a stamp of zero or
    /// less mean the colony never called.
    /// </summary>
    public static bool IsSet(int last) => last > 0;

    /// <summary>
    /// The summon stamp a colony inherits from the game's old shared stamp (old world repair): null when it was never set, else the stamp
    /// clamped to now, so the wait that is left is at most a fresh wait. A stamp whose wait is over is still inherited, because it also
    /// tells the colony that the first call letter is behind it.
    /// </summary>
    public static int? InheritStamp(int last, int now) => IsSet(last) ? ClockRepairRule.Clamp(last, now, 0) : null;
}
