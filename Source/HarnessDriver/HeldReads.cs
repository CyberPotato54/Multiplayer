using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Client.Factions;
using RimWorld;
using RimWorld.Planet;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies. These are the pure reads of the held caravan rows (A5): the
    // hook flag, the held counts, a caravan's position, its members' food and health, the rot of what it carries, and the pods
    // in flight. They send nothing, write nothing and draw no random number. Every value is text without a space, so a kept
    // reading (`*>name`) can stand in an expected text of a later read.
    internal static partial class Mp
    {
        private static string F(float value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>1 when the pawn tick hook of the held caravans is in place (HeldCaravans.PawnHoldActive), else 0. The hold
        /// is whole or not at all: with the flag at 0 nothing is held, and a row that passes then proves nothing.</summary>
        public static string HeldActive() => HeldCaravans.PawnHoldActive ? "1" : "0";

        /// <summary>The caravans and the transport pods in flight that the hold stops now (HeldCaravans.IsHeld), as a count.</summary>
        public static string HeldObjects()
        {
            if (Find.WorldObjects == null)
                return "none";
            var count = 0;
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (HeldCaravans.IsHeld(caravan))
                    count++;
            foreach (var pods in Find.WorldObjects.TravellingTransporters)
                if (HeldCaravans.IsHeld(pods))
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The map ids the server's pause has marked held on this PC, sorted and joined by commas, or none.</summary>
        public static string HeldMapsText()
        {
            var held = MP.game?.worldComp?.visitLinks?.State?.HeldMaps;
            if (held == null || held.Count == 0)
                return "none";
            return string.Join(",", held.OrderBy(id => id).Select(id => id.ToString(CultureInfo.InvariantCulture)));
        }

        private static Caravan CaravanById(int id)
        {
            if (Find.WorldObjects == null)
                return null;
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (caravan.ID == id)
                    return caravan;
            return null;
        }

        /// <summary>`tile=<n>,next=<n>,left=<cost>`: the tile the caravan stands on, the next tile of its path and the movement
        /// cost left to it, which falls every tick the caravan walks. none without the caravan.</summary>
        public static string CaravanPos(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            var pather = caravan.pather;
            return "tile=" + caravan.Tile.tileId.ToString(CultureInfo.InvariantCulture) + ",next=" +
                   pather.nextTile.tileId.ToString(CultureInfo.InvariantCulture) + ",left=" + F(pather.nextTileCostLeft, "F3");
        }

        /// <summary>The food level of each member (0 to 1, four places), in the order of the caravan's pawn list, joined by `/`.</summary>
        public static string CaravanFood(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            var parts = new List<string>();
            foreach (var pawn in caravan.PawnsListForReading)
                parts.Add(pawn.needs?.food == null ? "-" : F(pawn.needs.food.CurLevel, "F4"));
            return parts.Count == 0 ? "none" : string.Join("/", parts);
        }

        /// <summary>`hediffs=<n>,sev=<total severity>,hp=<total health percent>` over the members.</summary>
        public static string CaravanHealth(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            int hediffs = 0;
            float severity = 0f, percent = 0f;
            foreach (var pawn in caravan.PawnsListForReading)
            {
                if (pawn.health == null)
                    continue;
                foreach (var hediff in pawn.health.hediffSet.hediffs)
                {
                    hediffs++;
                    severity += hediff.Severity;
                }

                percent += pawn.health.summaryHealth.SummaryHealthPercent;
            }

            return "hediffs=" + hediffs.ToString(CultureInfo.InvariantCulture) + ",sev=" + F(severity, "F3") + ",hp=" + F(percent, "F3");
        }

        /// <summary>`n=<items that rot>,rot=<total rot progress in ticks>` over what the caravan carries (its members' inventories
        /// and the items it holds), so a held caravan's cargo that still rots moves the number.</summary>
        public static string CaravanRot(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            var count = 0;
            var rot = 0f;
            foreach (var item in CaravanInventoryUtility.AllInventoryItems(caravan))
            {
                var comp = item.TryGetComp<CompRottable>();
                if (comp == null)
                    continue;
                count++;
                rot += comp.RotProgress;
            }

            return "n=" + count.ToString(CultureInfo.InvariantCulture) + ",rot=" + F(rot, "F1");
        }

        /// <summary>The walking ticks the caravan has left on its path, as a whole number: the cost left to the next tile plus the cost of
        /// each later node of the path (Caravan_PathFollower.CostToMove, the game's own movement cost). 0 when it does not move or has
        /// no path, none without the caravan. An estimate: the cost reads the weather of the viewed map's clock, which differs a little
        /// between PCs; the rows use it only as a bound (a caravan with at least some thousand ticks of path left).</summary>
        public static string CaravanPath(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            var pather = caravan.pather;
            if (!caravan.Spawned || !pather.Moving || pather.curPath == null || !pather.curPath.Found)
                return "0";
            float ticks = pather.nextTileCostLeft;
            var previous = pather.nextTile;
            for (var i = 0; i < pather.curPath.NodesLeftCount; i++)
            {
                var node = pather.curPath.Peek(i);
                ticks += Caravan_PathFollower.CostToMove(caravan, previous, node);
                previous = node;
            }

            return ((int)ticks).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The ticks the caravan can walk before its night rest (22:00 to 6:00 at its tile's longitude), as a whole number from
        /// the world's own clock (the game's start tick plus the world ticks, not the viewed map's clock, which differs per PC); 0
        /// while the hour is in the rest. none without the caravan. A caravan whose pawns need no rest does not rest, so 0 can be too
        /// cautious: the row then ends inconclusive, never red.</summary>
        public static string CaravanRest(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            long abs = (long)Find.TickManager.gameStartAbsTick + WorldTicks();
            return CaravanNightRestUtility.LeftNonRestTicksAt(caravan.Tile, abs).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The number of items the caravan carries that rot (the n of caravan-rot), as a whole number, none without the caravan.</summary>
        public static string CaravanRotting(int id)
        {
            var caravan = CaravanById(id);
            if (caravan == null)
                return "none";
            var count = 0;
            foreach (var item in CaravanInventoryUtility.AllInventoryItems(caravan))
                if (item.TryGetComp<CompRottable>() != null)
                    count++;
            return count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The free colonists spawned on the map (MapPawns.FreeColonistsSpawnedCount: no prisoners, guests or animals), as a whole
        /// number, none without the map. The rows that form a caravan from one colonist need a second one to stay.</summary>
        public static string ColonistCount(int mapId)
        {
            foreach (var map in Find.Maps)
                if (map.uniqueID == mapId)
                    return map.mapPawns.FreeColonistsSpawnedCount.ToString(CultureInfo.InvariantCulture);
            return "none";
        }

        /// <summary>`leaving=<n>,flying=<n>,ids=<id/id>,fac=<faction/faction>,held=<n>,incoming=<n>`: where the launched transporters are.
        /// A launched pod is first a FlyShipLeaving thing on its map (a Skyfaller that rises for LeaveMapAfterTicks, 220 map ticks by
        /// default, and only then makes the world object in FlyShipLeaving.LeaveMap), so a map that is paused while it rises holds pods
        /// that are not in flight yet. leaving counts those on every map; flying counts the TravellingTransporters of any faction, with
        /// their ids and their factions (a flight of the wrong faction is not held), held the ones the hold stops now, and incoming the
        /// Skyfallers that are not leaving (pods that arrived and are landing). `-` stands for an empty list. Every part is a count or
        /// an id, no space.</summary>
        public static string PodsState()
        {
            if (Find.WorldObjects == null)
                return "none";
            var leaving = 0;
            var incoming = 0;
            foreach (var map in Find.Maps)
            {
                var things = map.listerThings.AllThings;
                for (var i = 0; i < things.Count; i++)
                {
                    if (things[i] is FlyShipLeaving)
                        leaving++;
                    else if (things[i] is Skyfaller)
                        incoming++;
                }
            }

            var ids = new List<int>();
            var factions = new List<string>();
            var held = 0;
            foreach (var pods in Find.WorldObjects.TravellingTransporters)
            {
                ids.Add(pods.ID);
                factions.Add(pods.Faction == null ? "none" : pods.Faction.loadID.ToString(CultureInfo.InvariantCulture));
                if (HeldCaravans.IsHeld(pods))
                    held++;
            }

            ids.Sort();
            var inv = CultureInfo.InvariantCulture;
            return "leaving=" + leaving.ToString(inv) + ",flying=" + ids.Count.ToString(inv) + ",ids=" +
                   (ids.Count == 0 ? "-" : string.Join("/", ids.Select(id => id.ToString(inv)))) + ",fac=" +
                   (factions.Count == 0 ? "-" : string.Join("/", factions)) + ",held=" + held.ToString(inv) + ",incoming=" +
                   incoming.ToString(inv);
        }

        /// <summary>`n=<pods of the player colonies in flight>,pct=<traveled share of the first, four places>`, or none while no
        /// pods of a player colony are in flight.</summary>
        public static string PodsProgress()
        {
            if (Find.WorldObjects == null)
                return "none";
            TravellingTransporters first = null;
            var count = 0;
            foreach (var pods in Find.WorldObjects.TravellingTransporters)
            {
                if (pods.Faction == null || !pods.Faction.IsPlayer)
                    continue;
                count++;
                if (first == null || pods.ID < first.ID)
                    first = pods;
            }

            if (first == null)
                return "none";
            return "n=" + count.ToString(CultureInfo.InvariantCulture) + ",pct=" + F(first.traveledPct, "F4");
        }
    }
}
