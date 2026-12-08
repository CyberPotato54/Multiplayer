using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// V013 (pit gate fleshbeasts, jump packs, jumping mechs, any PawnFlyer): a flyer's Position, which is the thing's cell in the
// thingGrid, is moved along its flight path only by the private PawnFlyer.RecomputePosition (decompile 1.6.4871,
// RimWorld/PawnFlyer.cs:92-105, "Position = groundPos.ToIntVec3()"). Its only callers are the DrawPos getter (line 76) and
// DynamicDrawPhaseAt (line 249): the drawing code. TickInterval (198-219) never calls it. So the client that views the map
// the flyer flies on moves it from cell to cell while a client that views another map does not, and for as long as the
// flyer is in the air the live state differs between the PCs (found in rig round 9: the same fleshbeast one cell apart on
// the two clients). Any simulation code that reads the flyer's Position, or the thingGrid at its cell, in that time could
// then decide differently. This is vanilla behaviour that multiplayer exposed: in a single game the drawing always runs.
//
// The fix makes the position tick-owned. RecomputePosition guards itself with positionLastComputedTick != ticksFlying and
// computes everything from saved state (startVec, destCell, ticksFlying, ticksFlightTime, the held thing's rotation and
// size), so calling it in the simulation computes exactly what the drawing client would. The postfixes call it
//  - after TickInterval, which Thing.Tick calls every tick for a flyer (UpdateRateTicks is 1, so the call is made with the
//    tick's delta and never skipped), right after ticksFlying moved on;
//  - after SpawnSetup of a flyer that was just spawned (also the one carried over by a gravship, which resets
//    positionLastComputedTick in Notify_TransportedOnGravship and is spawned right after), for the time before its first tick.
// From then on positionLastComputedTick equals ticksFlying at every moment but inside TickInterval, so a draw call finds the
// guard shut and changes nothing: the first draw of a flyer on a client that views the map moves no state. ticksFlying is
// only written by TickInterval, SpawnSetup and the load, and the load is covered by the next paragraph.
//
// Load (a joiner, or a reload at a join point): the game saves positionInt ("pos" in Thing.ExposeData) and ticksFlying but
// not positionLastComputedTick, so after a load the guard is open. A save from before this fix may hold a cell that the
// host's drawing moved, and on a map that is paused at load the viewer's first draw would move the flyer alone. So a SpawnSetup
// prefix for a load calls RecomputePosition first. GenSpawn.Spawn has set Position to the saved cell and calls SpawnSetup next
// (GenSpawn.cs:168-173); the thing is not spawned yet, so the setter only writes positionInt (no grid, region or reachability
// work, those are guarded by Spawned), and the base SpawnSetup then registers it at the computed cell on every client. The guard
// is shut from then on, so a draw writes nothing, and every PC agrees from the load on, as for a post-fix save (whose saved
// cell already equals the recompute).
//
// A flyer that is not spawned (landed and destroyed in this very tick, the last TickInterval) or holds nothing (DestinationPos
// reads the held thing) is not recomputed. Single player runs as the game wrote it. Subclasses: the game has none (every flyer
// def, PawnFlyer_Stun among them, uses PawnFlyer itself); a mod's subclass that calls base.TickInterval is covered.
//
// Fail case: when the game has no private PawnFlyer.RecomputePosition, the two Prepares log one error together (the
// answer is kept) and the patches are off, which is 0.1.2's behaviour.
static class PawnFlyerPosition
{
    internal const string RecomputeName = "RecomputePosition";

    private static Action<PawnFlyer> recompute;

    private static bool? available;

    // Asked by both Prepares; the answer is kept so the error is logged once.
    internal static bool Available()
    {
        if (available.HasValue) return available.Value;

        available = AccessTools.Method(typeof(PawnFlyer), RecomputeName) != null;
        if (!available.Value)
            Log.Error($"PawnFlyerPosition: PawnFlyer has no method {RecomputeName}. Was the game changed? The patch is off.");
        return available.Value;
    }

    internal static void Settle(PawnFlyer flyer)
    {
        if (flyer == null || !flyer.Spawned) return;

        Recompute(flyer);
    }

    // The load: the thing is not spawned yet (GenSpawn.Spawn has set its Position and calls SpawnSetup next), so the position
    // setter only writes positionInt and does no grid or region work.
    internal static void SettleBeforeLoadSpawn(PawnFlyer flyer)
    {
        if (flyer == null || flyer.Spawned) return;

        Recompute(flyer);
    }

    private static void Recompute(PawnFlyer flyer)
    {
        if (Multiplayer.Client == null) return;
        if (flyer.GetDirectlyHeldThings().Count == 0) return;

        recompute ??= AccessTools.MethodDelegate<Action<PawnFlyer>>(AccessTools.Method(typeof(PawnFlyer), RecomputeName));
        recompute(flyer);
    }
}

[HarmonyPatch(typeof(PawnFlyer), "TickInterval")]
static class PawnFlyerTickPosition
{
    static bool Prepare() => PawnFlyerPosition.Available();

    static void Postfix(PawnFlyer __instance) => PawnFlyerPosition.Settle(__instance);
}

[HarmonyPatch(typeof(PawnFlyer), nameof(PawnFlyer.SpawnSetup))]
static class PawnFlyerSpawnPosition
{
    static bool Prepare() => PawnFlyerPosition.Available();

    // The load, before the game's SpawnSetup registers the thing in the grids: the cell is moved to the one the flight gives at
    // the saved ticksFlying, so the thing is registered there on every client.
    static void Prefix(PawnFlyer __instance, bool respawningAfterLoad)
    {
        if (!respawningAfterLoad) return;

        PawnFlyerPosition.SettleBeforeLoadSpawn(__instance);
    }

    static void Postfix(PawnFlyer __instance, bool respawningAfterLoad)
    {
        if (respawningAfterLoad) return;

        PawnFlyerPosition.Settle(__instance);
    }
}
