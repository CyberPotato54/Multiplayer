using System;
using HarmonyLib;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness.Driver
{
    /// <summary>A Harmony patch of the driver (rule 6), beside BatchPatch and CultureOverride: a postfix on
    /// ConstantTicker.Tick. It writes the digest lines and fires the plan's tick steps. It is installed only when the
    /// plan has a digest header or a tick step.</summary>
    internal static class TickHook
    {
        private static PlanRunner runner;
        private static bool stopped;

        public static void Install(PlanRunner planRunner)
        {
            runner = planRunner;
            try
            {
                new Harmony("rwmt.multiplayer.harness").Patch(Mp.ConstantTickerTick(),
                    postfix: new HarmonyMethod(typeof(TickHook), nameof(Postfix)));
            }
            catch (Exception e)
            {
                // Without the patch the run has no digest and no tick step. The line names the cause for the rig.
                stopped = true;
                runner.Events.Write("hookerror", (EventLine.TextKey, "install: " + PlanRunner.FirstLine(e)));
                runner.Events.Flush();
                Verse.Log.Error("[harness] tick hook install failed: " + e);
            }
        }

        private static void Postfix()
        {
            if (stopped)
                return;
            try
            {
                var timer = Mp.Timer(); // the tick just done; DoTick adds one after this call
                runner.Digest?.OnTick(timer); // the line shows the state before any tick step of this timer
                runner.OnTick(timer);
            }
            catch (Exception e)
            {
                stopped = true; // no digest line and no tick step for the rest of the process
                runner.Events.Write("hookerror", (EventLine.TextKey, PlanRunner.FirstLine(e)));
            }
        }
    }
}
