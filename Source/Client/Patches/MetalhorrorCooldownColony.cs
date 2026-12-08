using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-9 (A4): the 30 day wait between two new metalhorror implants is one colony's, on the world clock. The game keeps one
// stamp for the whole game (GameComponent_Anomaly.newestMetalhorrorBiosignatureTick), written by
// Notify_NewMetalhorrorBiosignatureImplanted from MetalhorrorUtility.Infect in whatever map tick the infection happens, and read
// by the property CanNewMetalhorrorBiosignatureImplantOccur from the two incident workers (IncidentWorker_MetalhorrorImplantation
// and IncidentWorker_CreepJoiner_Metalhorror) in the target colony's storyteller tick. One colony's implant therefore blocked every
// other colony, for thirty days of whichever clock was in force.
//
// Now the stamp is a row of the colony stamp table (ColonyStampKeys.AnomalyBiosignature) holding the world clock. The writer
// takes the acting colony (ColonyContext.Actor(): the map's owner in a tick, the command's faction in a command, null in the
// interface, where no simulated value is written for the viewer). The reader takes ColonyContext.Current(): inside the incident
// worker that is the same colony as the writer's, because the incident enters the target map's context. The game's own field stays
// in the save but is no longer written by a client game.
//
// Fail cases. A missing target logs one error in Prepare and BOTH patches are off (the stamp and the check always move together:
// a write into the table that no check reads would never block anything). With no client, or with no colony to act for, both
// prefixes run the original, so the game's own field is written and read the way it was in 0.1.2.
internal static class MetalhorrorCooldownColony
{
    private static bool reported;

    internal static MethodBase NotifyTarget() =>
        AccessTools.Method(typeof(GameComponent_Anomaly), "Notify_NewMetalhorrorBiosignatureImplanted");

    internal static MethodBase CanOccurTarget() =>
        AccessTools.PropertyGetter(typeof(GameComponent_Anomaly), "CanNewMetalhorrorBiosignatureImplantOccur");

    // Both targets exist, so both patches apply (Prepare). The load repair asks it: while it is false the game's own check reads the game's
    // field, so the repair must leave it.
    internal static bool TargetsPresent => NotifyTarget() != null && CanOccurTarget() != null;

    // Both targets must exist, or neither patch applies. The getter is one line; Mono could inline it into its two callers and
    // bypass the prefix, so both targets are kept out of inlining.
    internal static bool Prepare()
    {
        var notify = NotifyTarget();
        var canOccur = CanOccurTarget();
        if (notify == null || canOccur == null)
        {
            if (!reported)
                Log.Error("MetalhorrorCooldownColony: GameComponent_Anomaly has no Notify_NewMetalhorrorBiosignatureImplanted or no " +
                          "CanNewMetalhorrorBiosignatureImplantOccur. Was the game changed? Both patches are off, so the wait stays the game's.");
            reported = true;
            return false;
        }

        MpUtil.MarkNoInlining(notify);
        MpUtil.MarkNoInlining(canOccur);
        return true;
    }

    // True when the stamp went into the colony's row (the original is then skipped).
    internal static bool Stamp()
    {
        if (Multiplayer.Client == null) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Actor();
        if (table == null || colony == null) return false;

        table.Set(colony.loadID, ColonyStampKeys.AnomalyBiosignature, ClockStamps.WorldClock());
        return true;
    }

    // True when the colony's own row answered (the original is then skipped).
    internal static bool Check(out bool occurs)
    {
        occurs = false;
        if (Multiplayer.Client == null) return false;

        var table = ColonyStamps.Table;
        var colony = ColonyContext.Current();
        if (table == null || colony == null) return false;

        var last = table.GetOr(colony.loadID, ColonyStampKeys.AnomalyBiosignature, MetalhorrorCooldown.Unset);
        occurs = MetalhorrorCooldown.Occurs(ClockStamps.WorldClock(), last);
        return true;
    }
}

[HarmonyPatch]
static class MetalhorrorNotifyColony
{
    static MethodBase TargetMethod() => MetalhorrorCooldownColony.NotifyTarget();

    static bool Prepare() => MetalhorrorCooldownColony.Prepare();

    static bool Prefix() => !MetalhorrorCooldownColony.Stamp();
}

[HarmonyPatch]
static class MetalhorrorCanOccurColony
{
    static MethodBase TargetMethod() => MetalhorrorCooldownColony.CanOccurTarget();

    static bool Prepare() => MetalhorrorCooldownColony.Prepare();

    static bool Prefix(ref bool __result)
    {
        if (!MetalhorrorCooldownColony.Check(out var occurs)) return true;

        __result = occurs;
        return false;
    }
}
