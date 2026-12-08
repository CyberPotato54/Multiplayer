using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. These verbs call the game's own designators, which
    // the mod syncs the way it does for the interface, and plain loops only. They are the verbs of the stock-paused
    // scenario (economy item 6, design-econ.md section 8).

    /// <summary>stockpile mapId target: a stockpile designator over the cells the target names that accept one. The
    /// target is a beacon (a thing id: the cells around it, as its own make-matching-stockpile gizmo takes them),
    /// goods:DefName (the cells that hold things of that def), one cell x,z or the rectangle x1,z1,x2,z2. It finishes
    /// when the first of those cells lies in a stockpile zone of the colony.</summary>
    internal sealed class StockpileVerb : Verb
    {
        private int mapId;
        private IntVec3 cell;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("stockpile needs a playing client, state is " + Mp.ClientState());
            mapId = VerbArgs.Int("map id", args[0]);
            var map = PodArgs.FindMap(mapId);
            var around = TargetCells(map, args[1]);

            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var designator = new Designator_ZoneAddStockpile_Resources();
            var accepted = new List<IntVec3>();
            for (var i = 0; i < around.Count; i++)
                if (around[i].InBounds(map) && designator.CanDesignateCell(around[i]).Accepted)
                    accepted.Add(around[i]);
            if (accepted.Count == 0)
                throw new InvalidOperationException("no cell of " + args[1] + " accepts a stockpile");
            cell = accepted[0];
            Mp.RequireInterface("stockpile designation");
            designator.DesignateMultiCell(accepted);
        }

        private static List<IntVec3> TargetCells(Map map, string target)
        {
            const string goods = "goods:";
            var cells = new List<IntVec3>();
            if (target.StartsWith(goods, StringComparison.Ordinal))
            {
                var def = PodArgs.ThingDefNamed(target.Substring(goods.Length));
                var things = map.listerThings.ThingsOfDef(def);
                for (var i = 0; i < things.Count; i++)
                    if (!cells.Contains(things[i].Position))
                        cells.Add(things[i].Position);
                if (cells.Count == 0)
                    throw new InvalidOperationException("no " + def.defName + " on map " +
                                                        map.uniqueID.ToString(CultureInfo.InvariantCulture));
                return cells;
            }

            if (target.IndexOf(',') >= 0)
            {
                var p = target.Split(',');
                var x1 = VerbArgs.Int("x", p[0]);
                var z1 = VerbArgs.Int("z", p[1]);
                var x2 = p.Length == 4 ? VerbArgs.Int("x2", p[2]) : x1;
                var z2 = p.Length == 4 ? VerbArgs.Int("z2", p[3]) : z1;
                for (var x = Math.Min(x1, x2); x <= Math.Max(x1, x2); x++)
                    for (var z = Math.Min(z1, z2); z <= Math.Max(z1, z2); z++)
                        cells.Add(new IntVec3(x, 0, z));
                return cells;
            }

            var beaconId = VerbArgs.Int("beacon id", target);
            var beacon = PodArgs.FindThing(map, beaconId) as Building_OrbitalTradeBeacon;
            if (beacon == null)
                throw new InvalidOperationException("no trade beacon " + beaconId.ToString(CultureInfo.InvariantCulture) +
                                                    " on map " + map.uniqueID.ToString(CultureInfo.InvariantCulture));
            // TradeableCells hands out one static list that the next call clears, so the cells are copied first.
            return new List<IntVec3>(beacon.TradeableCells);
        }

        public override bool Poll()
        {
            // The map is found again each frame: a join point may have replaced the Map object.
            var map = PodArgs.TryFindMap(mapId);
            if (map == null)
                return false;
            return map.zoneManager.ZoneAt(cell) is Zone_Stockpile;
        }
    }

    /// <summary>deconstruct mapId defName: god mode must be on. The game's deconstruct designator on each building of
    /// that def that belongs to the colony of this client; god mode destroys each at once. It finishes when none is
    /// left.</summary>
    internal sealed class DeconstructVerb : Verb
    {
        private int mapId;
        private ThingDef def;

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("deconstruct needs a playing client, state is " + Mp.ClientState());
            if (!DebugSettings.godMode)
                throw new InvalidOperationException("deconstruct needs god mode: run god-mode on first");
            mapId = VerbArgs.Int("map id", args[0]);
            var map = PodArgs.FindMap(mapId);
            def = PodArgs.ThingDefNamed(args[1]);

            if (Current.Game.CurrentMap != map)
                Current.Game.CurrentMap = map;
            var designator = new Designator_Deconstruct();
            var targets = Mine(map);
            if (targets.Count == 0)
                throw new InvalidOperationException("no " + def.defName + " of this colony on map " +
                                                    mapId.ToString(CultureInfo.InvariantCulture));
            for (var i = 0; i < targets.Count; i++)
            {
                var report = designator.CanDesignateThing(targets[i]);
                if (!report.Accepted)
                    throw new InvalidOperationException("cannot deconstruct " + def.defName + " " +
                                                        targets[i].thingIDNumber.ToString(CultureInfo.InvariantCulture) +
                                                        ": " + report.Reason);
                Mp.RequireInterface("deconstruct designation");
                designator.DesignateThing(targets[i]);
            }
        }

        private List<Thing> Mine(Map map)
        {
            var result = new List<Thing>();
            var all = map.listerBuildings.allBuildingsColonist;
            for (var i = 0; i < all.Count; i++)
                if (all[i].def == def && all[i].Faction == Faction.OfPlayer)
                    result.Add(all[i]);
            return result;
        }

        public override bool Poll()
        {
            var map = PodArgs.TryFindMap(mapId);
            if (map == null)
                return false;
            return Mine(map).Count == 0;
        }
    }

    /// <summary>expect-stock factionId minReadout minGroups [minUnpowered]: refreshes a new stock view of the colony
    /// and writes one check event. It holds when the view reads at least minReadout stockpile rows and minGroups
    /// beacon groups over its settlements, and, when the fourth argument is given, at least minUnpowered trade beacons
    /// without power. A refresh that hit the region guard keeps the previous goods, so a check that fails on such a
    /// refresh looks again on the next frames (up to GuardRetries) before it is judged. The text names the guard hits
    /// and the state of each settlement.</summary>
    internal class ExpectStockVerb : Verb
    {
        internal const int GuardRetries = 5;

        private readonly PlanRunner runner;
        private object view = null!;
        private int factionId, minReadout, minGroups, minUnpowered, retries;
        private int startTimer, frames;

        /// <summary>How many timers a check that does not hold yet may wait before it is judged: 0 for expect-stock,
        /// which judges at once; wait-stock sets it.</summary>
        protected int WaitTimers { get; set; }

        public override float LimitSeconds => WaitTimers > 0 ? 400f : base.LimitSeconds;

        public ExpectStockVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("expect-stock needs a playing client, state is " + Mp.ClientState());
            factionId = VerbArgs.Int("faction id", args[0]);
            minReadout = VerbArgs.Int("least readout", args[1]);
            minGroups = VerbArgs.Int("least groups", args[2]);
            minUnpowered = args.Count > 3 ? VerbArgs.Int("least unpowered", args[3]) : -1;
            view = Mp.NewStockView(factionId);
            retries = 0;
            startTimer = Mp.Timer();
            frames = 0;
        }

        // The runner polls in the frame of Begin, so the first refresh and the check belong to Poll: a Begin that
        // judged as well would write each check twice.
        public override bool Poll()
        {
            // While it waits the view is read about twice a second, not on every frame.
            if (WaitTimers > 0 && Mp.Timer() - startTimer < WaitTimers && frames++ % 30 != 0)
                return false;
            return Judge();
        }

        // Refreshes the view once and writes the check, or waits for the next frame after a guard hit that failed it.
        // Returns whether the check is written.
        private bool Judge()
        {
            var text = "stock of faction " + factionId.ToString(CultureInfo.InvariantCulture) + " at timer " +
                       Mp.Timer().ToString(CultureInfo.InvariantCulture) + ": ";
            var before = retries == 0 ? 0 : Mp.StockCounts(view).GuardHits;
            if (!Mp.RefreshStock(view))
            {
                Checks.Write(runner, "expect-stock", false, text + "the view did not refresh (it reads in the interface only)");
                return true;
            }

            var c = Mp.StockCounts(view);
            var ok = c.Settlements > 0 && c.Readout >= minReadout && c.Groups >= minGroups &&
                     (minUnpowered < 0 || c.Unpowered >= minUnpowered);
            if (!ok && c.GuardHits > before && retries < GuardRetries)
            {
                retries++;
                return false;
            }

            // A wait-stock check that does not hold yet looks again until its wait is over.
            if (!ok && WaitTimers > 0 && Mp.Timer() - startTimer < WaitTimers)
                return false;

            var expected = "expected readout " + Cmp(minReadout) + " and groups " + Cmp(minGroups);
            var found = ", found readout " + c.Readout.ToString(CultureInfo.InvariantCulture) + ", groups " +
                        c.Groups.ToString(CultureInfo.InvariantCulture);
            if (minUnpowered >= 0)
            {
                expected += " and unpowered " + Cmp(minUnpowered);
                found += ", unpowered " + c.Unpowered.ToString(CultureInfo.InvariantCulture) + " of " +
                         c.Beacons.ToString(CultureInfo.InvariantCulture) + " beacons";
            }
            Checks.Write(runner, "expect-stock", ok,
                text + expected + found + " in " + c.Settlements.ToString(CultureInfo.InvariantCulture) +
                " settlements (" + Mp.StockStates(view) + "), guard hits " +
                c.GuardHits.ToString(CultureInfo.InvariantCulture) + " in " +
                (retries + 1).ToString(CultureInfo.InvariantCulture) + " refreshes");
            return true;
        }

        private static string Cmp(int least) => "at least " + least.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>wait-stock faction minReadout minGroups waitTimers: expect-stock that looks again until the check holds or
    /// waitTimers timers have passed, then judges. The row stock-paused reads B's colony from A, and B may play tens of
    /// seconds after A on a slow rig, so A waits for B's stockpile instead of judging at a fixed timer (rig round 1, B7).
    /// The check is written under the name expect-stock.</summary>
    internal sealed class WaitStockVerb : ExpectStockVerb
    {
        public WaitStockVerb(PlanRunner runner) : base(runner)
        {
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            WaitTimers = VerbArgs.Int("wait timers", args[3]);
            base.Begin(new[] { args[0], args[1], args[2] });
        }
    }
}
