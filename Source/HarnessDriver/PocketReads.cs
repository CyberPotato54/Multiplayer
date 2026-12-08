using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Multiplayer.Client;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The recorder of `pocket-clock` (rig round 8, R-ANO12): a postfix on PocketMapUtility.GeneratePocketMap stores the pocket map's
    /// clock and date against its source's at the moment the map was made. Two maps' clocks do not stay equal afterwards (an empty pocket
    /// map has nobody awake, so async time runs it at 12 ticks a timer against the source's 6), so a read taken hundreds of timers later
    /// cannot tell a pocket map that started on its source's clock from one that did not. It reads state and writes only the driver's own
    /// table; it is installed only when the plan reads `pocket-clock` (HarnessBoot). The postfix holds no mod type: the store is Mp's.</summary>
    internal static class PocketClockRecorder
    {
        public static bool Wanted(Multiplayer.Harness.Shared.Plan plan)
        {
            foreach (var step in plan.Steps)
                if ((step.Verb == "expect-read" || step.Verb == "wait-read" || step.Verb == "precondition") &&
                    step.Args.Count > 0 && step.Args[0] == "pocket-clock")
                    return true;
            return false;
        }

        public static void Install(EventWriter events)
        {
            try
            {
                // The method group is checked by the compiler against the game's signature, so a change of it breaks the build, not a run.
                Func<IntVec3, MapGeneratorDef, IEnumerable<GenStepWithParams>, Map, Map> generate = PocketMapUtility.GeneratePocketMap;
                new Harmony("rwmt.multiplayer.harness.pocketclock").Patch(generate.Method,
                    postfix: new HarmonyMethod(typeof(PocketClockRecorder), nameof(GeneratePostfix)));
            }
            catch (Exception e)
            {
                events.Write("hookerror", (EventLine.TextKey, "pocket-clock recorder install: " + PlanRunner.FirstLine(e)));
                events.Flush();
            }
        }

        private static void GeneratePostfix(Map __result, object[] __args)
        {
            try
            {
                // The fourth argument is the source map (the parameter names are the game's, so the postfix takes the arguments by position).
                Mp.RecordPocketClock(__result, __args.Length > 3 ? __args[3] as Map : null);
            }
            catch (Exception e)
            {
                Log.Warning("[harness] pocket-clock recorder: " + PlanRunner.FirstLine(e));
            }
        }
    }

    // Rule of Mp.cs: mod types appear only inside Mp method bodies. The read keys `pocket-speed`, `pocket-clock` and `pocket-count` (v0.1.3,
    // ANO-12): pure reads of the newest pocket map (the highest map id with IsPocketMap), the map it came from (the parent's sourceMap) and
    // their async time comps. `pocket-clock` returns what PocketClockRecorder stored when the map was made.
    internal static partial class Mp
    {
        // The `pocket-clock` text of each pocket map by its id, taken when the map was made (PocketClockRecorder).
        private static readonly Dictionary<int, string> pocketClocks = new Dictionary<int, string>();

        public static void RecordPocketClock(Map pocket, Map source)
        {
            if (pocket == null)
                return;
            if (source == null)
                source = PocketSource(pocket);
            var pocketComp = pocket.AsyncTime();
            var sourceComp = source == null ? null : source.AsyncTime();
            if (pocketComp == null || sourceComp == null)
                return;
            pocketClocks[pocket.uniqueID] = PocketRows.ClockText(true, pocketComp.mapTicks, sourceComp.mapTicks,
                pocketComp.GameStartAbsTickPeek, sourceComp.GameStartAbsTickPeek);
        }

        private static Map NewestPocketMap()
        {
            Map newest = null;
            foreach (var map in Find.Maps)
                if (map.IsPocketMap && (newest == null || map.uniqueID > newest.uniqueID))
                    newest = map;
            return newest;
        }

        private static Map PocketSource(Map pocket)
        {
            var parent = pocket == null ? null : pocket.Parent as PocketMapParent;
            return parent == null ? null : parent.sourceMap;
        }

        public static string PocketSpeedText()
        {
            var pocket = NewestPocketMap();
            if (pocket == null)
                return PocketRows.SpeedText(null, null);
            var source = PocketSource(pocket);
            var sourceComp = source == null ? null : source.AsyncTime();
            return PocketRows.SpeedText(pocket.AsyncTime().DesiredTimeSpeed.ToString(),
                sourceComp == null ? null : sourceComp.DesiredTimeSpeed.ToString());
        }

        // The clock of the newest pocket map against its source's AT ITS CREATION, as stored by the recorder; `none` without a pocket map or
        // without a record (a role that joined after the map was made has none).
        public static string PocketClockText()
        {
            var pocket = NewestPocketMap();
            return pocket != null && pocketClocks.TryGetValue(pocket.uniqueID, out var text)
                ? text
                : PocketRows.ClockText(false, 0, 0, 0, 0);
        }

        // The id the next map will get (UniqueIDsManager.nextMapID, read without taking an id). It never falls when a map is removed, so a
        // row that reads it before and after a map was made and removed sees that the map was made.
        public static string NextMapIdText()
        {
            var next = AccessTools.FieldRefAccess<RimWorld.UniqueIDsManager, int>("nextMapID")(Find.UniqueIDsManager);
            return next.ToString(CultureInfo.InvariantCulture);
        }

        public static string PocketCountText()
        {
            var count = 0;
            foreach (var map in Find.Maps)
                if (map.IsPocketMap)
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }
    }
}
