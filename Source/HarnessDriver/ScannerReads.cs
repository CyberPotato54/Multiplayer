using HarmonyLib;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The read key `scanner-signal` (v0.1.3, ODY-9) is a pure read of
    // the scanner's private stamp, its power and its map's clock.
    internal static partial class Mp
    {
        public static string ScannerSignalText(int thingId)
        {
            var scanner = DlcReads.FindAnyThing(thingId) as ThingWithComps;
            var comp = scanner == null ? null : scanner.GetComp<CompOrbitalScanner>();
            if (comp == null || scanner.Map == null)
                return ScannerRows.SignalText(false, false, 0, 0);
            var power = scanner.GetComp<CompPowerTrader>();
            var stamp = (int)AccessTools.Field(typeof(CompOrbitalScanner), "locateSignalTick").GetValue(comp);
            return ScannerRows.SignalText(true, power == null || power.PowerOn, stamp, MapTicks(scanner.Map));
        }
    }
}
