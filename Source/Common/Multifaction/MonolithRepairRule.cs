using System;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The old world clamp of the monolith's stamps (v0.1.3 DLC clocks). In a world saved by 0.1.2 each stamp was written on the clock of
/// a map and judged on the world clock. One that was behind the world fired within one world tick, so no such stamp is in a save;
/// one that is AHEAD of the world is wrong, and is brought down to the longest its rule allows from now. Pure.
/// Limits (game 1.6.4871, GameComponent_Anomaly): the level incident comes 12 to 36 hours after a level change (36 h is 90,000 ticks), the
/// gray pall 300 ticks after it, the harbinger tree check 6 to 18 hours after a spawn (a died tree adds 480,000 ticks: 525,000 in all,
/// the longest of the three writes), and lastLevelChangeTick is a past tick, so nothing may be ahead of now.
/// </summary>
public static class MonolithRepairRule
{
    public const int LevelIncidentMaxAhead = 90000;
    public const int GrayPallMaxAhead = 300;
    public const int HarbingerCheckMaxAhead = 525000;
    public const int LastLevelChangeMaxAhead = 0;

    public static int LevelIncident(int stamp, int now) => ClockRepairRule.Clamp(stamp, now, LevelIncidentMaxAhead);

    public static int GrayPall(int stamp, int now) => ClockRepairRule.Clamp(stamp, now, GrayPallMaxAhead);

    public static int HarbingerCheck(int stamp, int now) => ClockRepairRule.Clamp(stamp, now, HarbingerCheckMaxAhead);

    public static int LastLevelChange(int stamp, int now) => ClockRepairRule.Clamp(stamp, now, LastLevelChangeMaxAhead);

    /// <summary>
    /// The metalhorror biosignature stamp each colony inherits from the game's one stamp: the stamp clamped to now, or null when
    /// there is nothing to inherit (unset, or the 30 days are already over at <paramref name="now"/>, so a missing row means the same).
    /// </summary>
    public static int? Biosignature(int stamp, int now)
    {
        if (stamp <= 0) return null;

        var clamped = ClockRepairRule.Clamp(stamp, now, 0);
        return MetalhorrorCooldown.Occurs(now, clamped) ? null : clamped;
    }
}
