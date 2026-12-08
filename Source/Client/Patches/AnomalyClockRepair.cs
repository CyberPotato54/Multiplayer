using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-9 (A5), step 1 of ColonyClockRepair: the stamps of the monolith in a world saved by 0.1.2.
//
// In 0.1.2 the four stamps (fireLevelIncidentTick, fireGrayPallTick, nextHarbingerTreeCheckTick, lastLevelChangeTick) were made on the
// clock in force where they were written, a map's with async time, and judged on the world clock. One behind the world fired within
// one world tick, so a saved stamp is wrong only when it is AHEAD of the world (a map ahead of the world by up to a year). From load
// on the world clock is what every stamp is written and judged on (AnomalyLevelClock), so a stamp ahead is brought down to the longest
// its rule allows from now (MonolithRepairRule). An unset stamp (zero or less) stays.
//
// The metalhorror implant wait was one game wide stamp. Every real colony inherits it, clamped to now (so no colony waits longer than a
// fresh wait), and the game's own field is put back to its unset value, because a client game no longer reads it. A stamp that is unset,
// or whose 30 days are over, copies nothing: a missing row means the same.
//
// Everything is read from the saved anomaly component and RepairContext, so every client that loads the same bytes makes the same
// change. A new world has nothing to change: its stamps are unset or in the past and its table is empty.
static class AnomalyClockRepair
{
    public static void Run(RepairContext context)
    {
        var anomaly = Find.Anomaly;
        if (anomaly == null) return;

        Apply(context, anomaly);
    }

    internal static void Apply(RepairContext context, GameComponent_Anomaly anomaly)
    {
        var now = context.WorldNow;

        anomaly.fireLevelIncidentTick = MonolithRepairRule.LevelIncident(anomaly.fireLevelIncidentTick, now);
        anomaly.fireGrayPallTick = MonolithRepairRule.GrayPall(anomaly.fireGrayPallTick, now);
        anomaly.nextHarbingerTreeCheckTick = MonolithRepairRule.HarbingerCheck(anomaly.nextHarbingerTreeCheckTick, now);
        anomaly.lastLevelChangeTick = MonolithRepairRule.LastLevelChange(anomaly.lastLevelChangeTick, now);

        var inherited = MonolithRepairRule.Biosignature(anomaly.newestMetalhorrorBiosignatureTick, now);
        if (inherited != null)
            foreach (var colony in context.Colonies)
                context.Table.Set(colony, ColonyStampKeys.AnomalyBiosignature, inherited.Value);

        // While the two metalhorror patches are off (a target changed in a game update) the game's own check reads this field: leave it.
        if (MetalhorrorCooldownColony.TargetsPresent)
            anomaly.newestMetalhorrorBiosignatureTick = MetalhorrorCooldown.Unset;
    }
}
