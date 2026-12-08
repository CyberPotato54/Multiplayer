using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ANO (pit gate): the dreadmeld dies in the undercave's tick (CompDreadmeld.Notify_KilledPawn) and calls
// PitGate.BeginCollapsing, which stamps collapseTick = TicksGame + 25000 to 27500 on the clock in force there, the
// undercave's. PitGate.Tick runs in the tick of the map the gate stands on (the source map) and judges the stamp on that
// map's clock, and Collapse() then kills every pawn in the undercave. An undercave that runs behind its source by D
// (it was paused while home ran on, or home ran at 12 asleep against its 6) made the collapse come D early, and at once with
// the squad inside when D is about 25000 or more. A pocket map starts on its source's clock only at its creation
// (MapSetup); the clocks drift apart afterwards with every rate difference.
//
// The postfix moves the stamp onto the pit gate's own map clock when it is made, by the same remaining time
// (ClockStamp.Rebase), so the collapse comes 25000 to 27500 ticks of the gate's time after the begin whatever the undercave's
// clock reads. collapseTick is saved state and is set the same way on every PC, so a joiner reads the moved stamp.
// In a map's tick (the dreadmeld) the clock in force is that map's mapTicks, and the gate's map reads mapTicks in between its
// ticks; in the world's own tick (nothing in the game calls it there) the clock in force is the world's in-tick clock and the
// same moment on the map is mapTicks + 1, as in GrayPallConditionClock. The dev gizmo (a synced map command of the gate)
// runs with the gate's own clock in force, so nothing moves.
//
// The readers: PitGate.TicksUntilCollapse and PitGate.CollapseStage read the clock in force (TicksGame), which is the clock of
// the map that is viewed or ticking, not the gate's. With the stamp on the gate's map clock, the alert
// (Alert_UndercaveUnstable, the viewed map), the undercave's shake schedule (UndercaveMapComponent.MapComponentTick, and the
// roof-drop draw of DeterministicUndercaveRockCollapse in the undercave's tick) and the stage effects read the time left off by
// the gap between the two maps. PitGateTicksLeftClock and PitGateStageClock postfix both getters to count from the gate's own
// map clock (collapseTick minus its mapTicks, a synced state that every PC has, in the interface as well), so the displayed
// time, the stage, the shake rate and the roof drops follow the real time left on every PC. PitGate.Tick judges on its own
// clock, which is the gate's map clock too, so the getters and the judgement agree and nothing is shifted twice. Stage 2
// is the last 3600 ticks and the collapse comes when the time left is 0 or less, as in vanilla. PitGateShakeDraw does not read
// the clock. With async time off, or with no map, the getters keep the game's own value.
//
// Fail case: when the game has no private field collapseTick, Prepare logs one error and the patch is not applied (the two getter
// patches are off as well, silently), which
// is 0.1.2's behavior. Nothing else depends on this patch, so nothing is left half done.
[HarmonyPatch(typeof(PitGate), nameof(PitGate.BeginCollapsing))]
static class PitGateCollapseClock
{
    internal const string StampField = "collapseTick";

    static bool Prepare()
    {
        if (AccessTools.Field(typeof(PitGate), StampField) != null) return true;

        Log.Error($"PitGateCollapseClock: PitGate has no field {StampField}. Was the game changed? The patch is off.");
        return false;
    }

    static void Postfix(PitGate __instance)
    {
        // In the interface the sync prefix of BeginCollapsing sends the command and skips the original, and the postfix still
        // runs: a stamp that was not made here is not moved.
        if (Multiplayer.Client == null || Multiplayer.InInterface) return;
        if (Multiplayer.game?.gameComp is not { asyncTime: true }) return;

        var map = __instance.Map;
        var comp = map == null ? null : map.AsyncTime();
        if (comp == null) return;

        var tickManager = Find.TickManager;
        var inForce = tickManager.TicksGame;
        var target = comp.mapTicks + (AsyncWorldTimeComp.tickingWorld && inForce == ClockStamps.WorldClock(tickManager) ? 1 : 0);
        Move(__instance, inForce, target);
    }

    // The stamp was made on contextClock and the gate's map reads it on targetClock. An unset stamp stays unset.
    internal static void Move(PitGate gate, int contextClock, int targetClock)
    {
        ref var stamp = ref PitGateReadClock.CollapseTick(gate);
        stamp = ClockStamp.Rebase(stamp, contextClock, targetClock);
    }
}

// TicksUntilCollapse on the gate's own map clock (see the header of PitGateCollapseClock).
[HarmonyPatch(typeof(PitGate), nameof(PitGate.TicksUntilCollapse), MethodType.Getter)]
static class PitGateTicksLeftClock
{
    static bool Prepare() => AccessTools.Field(typeof(PitGate), PitGateCollapseClock.StampField) != null;

    static void Postfix(PitGate __instance, ref int __result)
    {
        if (PitGateReadClock.TryTicksLeft(__instance, out var left)) __result = left;
    }
}

// CollapseStage from that time left, with vanilla's threshold.
[HarmonyPatch(typeof(PitGate), nameof(PitGate.CollapseStage), MethodType.Getter)]
static class PitGateStageClock
{
    static bool Prepare() => AccessTools.Field(typeof(PitGate), PitGateCollapseClock.StampField) != null;

    static void Postfix(PitGate __instance, ref int __result)
    {
        if (PitGateReadClock.TryTicksLeft(__instance, out var left)) __result = PitGateReadClock.Stage(left);
    }
}

static class PitGateReadClock
{
    // Vanilla's CollapseStageTwoDurationTicks (decompile RimWorld/PitGate.cs:22)
    internal const int StageTwoTicks = 3600;

    // Built once: FieldRefAccess generates a new dynamic method on every call, and these getters are read several times
    // a tick and every frame while the gate collapses. Only touched after a Prepare found the field, so it cannot throw.
    internal static readonly AccessTools.FieldRef<PitGate, int> CollapseTick =
        AccessTools.FieldRefAccess<PitGate, int>(PitGateCollapseClock.StampField);

    internal static bool TryTicksLeft(PitGate gate, out int left)
    {
        left = 0;
        if (Multiplayer.Client == null) return false;
        if (Multiplayer.game?.gameComp is not { asyncTime: true }) return false;

        var map = gate.Map;
        var comp = map == null ? null : map.AsyncTime();
        if (comp == null) return false;

        left = Left(CollapseTick(gate), comp.mapTicks);
        return true;
    }

    internal static int Left(int stamp, int mapClock) => stamp - mapClock;

    internal static int Stage(int left) => left >= StageTwoTicks ? 1 : 2;
}

