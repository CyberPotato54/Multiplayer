using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Client.Guardrails;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies, and no lambda of Mp takes or captures one. The reads and the one
    // forged send of the orbit travel row (v0.1.3, ODY-12). The reads are pure; the send is the synced CompLaunchable.TryLaunch that the
    // greyed launch option would make, called without the option, as a modified client would.
    internal static partial class Mp
    {
        // The place a launch to orbit lands at: the lowest id of a map parent on a space layer that is no colony's home (a generated
        // location, which the block is for; a colony's own home map in orbit is spared and is not a target of the row).
        private static MapParent OrbitTarget()
        {
            MapParent best = null;
            foreach (var worldObject in Find.WorldObjects.AllWorldObjects)
                if (worldObject is MapParent parent && parent.Tile.Valid && parent.Tile.LayerDef.isSpace &&
                    !OrbitTravelRule.IsColonyHome(parent) && (best == null || parent.ID < best.ID))
                    best = parent;
            return best;
        }

        // Whether the pod can make the forged launch, and the pieces of it.
        private static string OrbitLaunchCheck(int podId, out CompLaunchable launchable, out MapParent target, out PlanetTile tile)
        {
            launchable = null;
            target = null;
            tile = PlanetTile.Invalid;
            var pod = PodArgs.FindThingOnAnyMap(podId, out var map);
            if (pod == null)
                return OrbitRows.NoPod;
            launchable = pod.TryGetComp<CompLaunchable>();
            if (launchable == null)
                return OrbitRows.NoLaunchable;
            var report = launchable.CanLaunch();
            if (!report.Accepted)
                return OrbitRows.CannotLaunch(report.Reason);
            target = OrbitTarget();
            if (target == null)
                return OrbitRows.NoLocation;
            tile = target.Tile;
            var distance = Find.WorldGrid.TraversalDistanceBetween(map.Tile, tile, true, int.MaxValue, true);
            if (distance > launchable.MaxLaunchDistanceAtFuelLevel(launchable.MinFuelLevelInGroup, tile.Layer))
                return OrbitRows.OutOfRange;
            return OrbitRows.Ok;
        }

        /// <summary>`orbit-launch`: `ok` when a forged launch of the pod to the orbit target can be made now (it can launch, a target
        /// exists and is in range of its fuel), else the reason. Both roles read the same.</summary>
        public static string OrbitLaunchText(int podId) => OrbitLaunchCheck(podId, out _, out _, out _);

        /// <summary>`launch-state`: the pod, its fuel and the flights, as OrbitRows.StateText.</summary>
        public static string LaunchStateText(int podId)
        {
            var pod = PodArgs.FindThingOnAnyMap(podId, out _);
            var launchable = pod == null ? null : pod.TryGetComp<CompLaunchable>();
            if (pod == null || !pod.Spawned)
                return OrbitRows.StateText(false, null, 0);
            var flights = 0;
            foreach (var map in Find.Maps)
                foreach (var thing in map.listerThings.AllThings)
                    if (thing is FlyShipLeaving)
                        flights++;
            foreach (var transport in Find.WorldObjects.TravellingTransporters)
                if (transport.Faction != null && transport.Faction.IsPlayer)
                    flights++;
            var refuelable = launchable == null ? null : launchable.Refuelable;
            return OrbitRows.StateText(true, refuelable == null ? (float?)null : refuelable.Fuel, flights);
        }

        /// <summary>Sends the launch to the orbit target when it can be made; returns `ok` and the target, else the reason and
        /// sends nothing.</summary>
        public static string ForgeLaunchToOrbit(int podId, out string target)
        {
            target = "-";
            var verdict = OrbitLaunchCheck(podId, out var launchable, out var parent, out var tile);
            if (verdict != OrbitRows.Ok)
                return verdict;
            target = parent.ID.ToString(CultureInfo.InvariantCulture) + "@" + tile.tileId.ToString(CultureInfo.InvariantCulture);
            launchable.TryLaunch(tile, new TransportersArrivalAction_VisitSpace(parent));
            return OrbitRows.Ok;
        }
    }
}
