using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

// ODY-9: OrbitalScannerWorldComponent.WorldComponentTick picks a working scanner in the world tick and calls
// CompOrbitalScanner.ReceiveSignal, which stamps locateSignalTick with the world clock plus 8 to 10 days (480000 to 600000
// ticks). CompTick, in the scanner map's tick, compares the stamp with that map's clock. With the world ahead the signal came later by the
// gap, with the map ahead earlier, and the inspect string read the viewed map's clock. The postfix moves the stamp onto
// the scanner's own map clock when it is made, by the same remaining time. In a map command (the debug Find Signal
// gizmo) both clocks are equal and nothing moves. The cooldown between signals stays the world's, as in vanilla.
//
// Fail case: when the game has no private field locateSignalTick, Prepare logs one error and the patch is not applied,
// which is 0.1.2's behavior. Nothing else depends on this patch, so nothing is left half done.
[HarmonyPatch(typeof(CompOrbitalScanner), nameof(CompOrbitalScanner.ReceiveSignal))]
static class OrbitalScannerClock
{
    internal const string StampField = "locateSignalTick";

    static bool Prepare()
    {
        if (AccessTools.Field(typeof(CompOrbitalScanner), StampField) != null) return true;

        Log.Error($"OrbitalScannerClock: CompOrbitalScanner has no field {StampField}. Was the game changed? The patch is off.");
        return false;
    }

    static void Postfix(CompOrbitalScanner __instance)
    {
        if (Multiplayer.Client == null || !Multiplayer.GameComp.asyncTime) return;

        var map = __instance.parent.Map;
        var comp = map == null ? null : map.AsyncTime();
        if (comp == null) return;

        Move(__instance, Find.TickManager.TicksGame, comp.mapTicks);
    }

    // The stamp was made on contextClock and the scanner's map reads it on mapClock. An unset stamp stays unset.
    internal static void Move(CompOrbitalScanner scanner, int contextClock, int mapClock)
    {
        ref var stamp = ref AccessTools.FieldRefAccess<CompOrbitalScanner, int>(StampField)(scanner);
        stamp = ClockStamp.Rebase(stamp, contextClock, mapClock);
    }
}
