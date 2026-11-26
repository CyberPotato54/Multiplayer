namespace Multiplayer.Common;

/// <summary>
/// The shift TimestampFixer applies to an absolute tick stamp when a pawn crosses between two clocks. Each map counts
/// its own ticks, so a stamp such as an ability's cooldown end means "this many ticks from now" only on the clock it
/// was written under. Adding the difference of the two clocks (new minus old) keeps the ticks that remain, and keeps an
/// ended stamp ended. A stamp below <c>firstShiftedStamp</c> is the field's "never set" value and stays as it is.
/// </summary>
public static class TimestampShift
{
    /// <summary>Ability.cooldownEndTick is 0 for an ability that was never used.</summary>
    public const int CooldownFirstStamp = 1;

    /// <summary>Ability.lastCastTick is -99999 until the first cast.</summary>
    public const int LastCastFirstStamp = 0;

    /// <summary>Pawn_SkillTracker.lastXpSinceMidnightResetTimestamp is -1 until the first midnight reset, and the
    /// tracker reads a negative value as "reset now".</summary>
    public const int SkillResetFirstStamp = 0;

    public static int Apply(int stamp, int delta, int firstShiftedStamp = int.MinValue) =>
        stamp < firstShiftedStamp ? stamp : stamp + delta;
}
