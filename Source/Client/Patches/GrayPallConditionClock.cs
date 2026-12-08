using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO-9 (A2): GameComponent_Anomaly.GameComponentTick makes the gray pall in the world tick
// (GameConditionMaker.MakeCondition, then monolith.MapHeld.GameConditionManager.RegisterCondition), so the condition's
// startTick is the clock in force there, the world's (TicksGame, one more than the world comp's counter inside the world's
// DoSingleTick). The condition is judged where its map ticks: GameConditionManager.GameConditionManagerTick asks
// GameCondition.Expired (TicksGame > startTick + Duration) in the map's tick, on the map's clock, and the condition's
// TicksLeft and TicksPassed read the clock of whatever map is viewed. A map behind the world by G kept the pall G ticks
// longer than its 1 to 3 days, a map ahead by more than its duration lost it at once.
//
// The postfix moves the start onto the map's clock by the same offset when a condition for a map is registered in the
// world tick (ClockStamp.Rebase from the clock in force to the map's in-tick clock, mapTicks + 1, the same moment on the map's clock). Any condition registered that way has the
// same defect, so the patch is general; the gray pall is the one such caller in the game code read (quest parts register in
// the cached map's tick, incidents in the map's tick, where the clock in force is already the map's and the rebase moves
// nothing). A permanent condition is never judged by its start (Expired is false), so it keeps the stamp it was made with.
// The world's own manager has no map and its conditions are judged in the world tick, so nothing moves. A game without
// async time, or with no client, is unchanged.
//
// Fail case: when the game has no field ownerMap or no RegisterCondition on GameConditionManager, Prepare logs one error and the patch is not
// applied, which is 0.1.2's behavior. Nothing else depends on this patch, so nothing is left half done.
[HarmonyPatch(typeof(GameConditionManager), nameof(GameConditionManager.RegisterCondition))]
static class GrayPallConditionClock
{
    static bool Prepare()
    {
        if (AccessTools.Field(typeof(GameConditionManager), "ownerMap") != null &&
            AccessTools.Method(typeof(GameConditionManager), "RegisterCondition") != null) return true;

        Log.Error("GrayPallConditionClock: GameConditionManager has no field ownerMap or no RegisterCondition. Was the game changed? The patch is off.");
        return false;
    }

    static void Postfix(GameConditionManager __instance, GameCondition cond)
    {
        if (Multiplayer.Client == null || !AsyncWorldTimeComp.tickingWorld) return;
        if (Multiplayer.game?.gameComp is not { asyncTime: true }) return;
        if (cond.Permanent) return;

        var map = __instance.ownerMap;
        var comp = map == null ? null : map.AsyncTime();
        if (comp == null) return;

        // In the world's own tick the clock in force is the world's in-tick clock (worldTicks + 1, ClockStamps.WorldClock). The same
        // moment on the map's clock is the map's in-tick clock, mapTicks + 1, which is what the map's tick reads when it judges the
        // condition. Inside a bracket of the map (a quest part of a cached map) the clock in force is already the map's, mapTicks,
        // and the rebase moves nothing. The two are told apart by value (the clock in force is the world's in-tick clock); a bracket
        // whose map clock is exactly that value is shifted by one tick, once.
        var tickManager = Find.TickManager;
        var inForce = tickManager.TicksGame;
        var target = comp.mapTicks + (inForce == ClockStamps.WorldClock(tickManager) ? 1 : 0);
        cond.startTick = ClockStamp.Rebase(cond.startTick, inForce, target);
    }
}
