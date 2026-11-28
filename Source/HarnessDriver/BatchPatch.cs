using HarmonyLib;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The Harmony patch of S0 (rule 6). In batch mode nothing is drawn, so a synchronous long event that shows
    /// a window never starts (LongEventHandler waits for the window's first repaint). The driver has two more Harmony
    /// patches: TickHook and the culture override of -mpculture (CultureOverride).</summary>
    internal static class BatchPatch
    {
        public static void Apply()
        {
            new Harmony("rwmt.multiplayer.harness").Patch(
                AccessTools.Method(typeof(LongEventHandler), nameof(LongEventHandler.LongEventsUpdate)),
                prefix: new HarmonyMethod(typeof(BatchPatch), nameof(LongEventsPrefix)));
        }

        private static void LongEventsPrefix()
        {
            var ev = LongEventHandler.currentEvent;
            if (ev != null)
                ev.alreadyDisplayed = true;
        }
    }
}
