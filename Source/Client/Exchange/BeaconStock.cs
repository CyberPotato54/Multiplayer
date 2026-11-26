#nullable enable
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Exchange;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Exchange;

/// <summary>Which beacons of a colony a read takes: those with power (or without a power comp), or all of them.</summary>
public enum BeaconSet { Powered, All }

/// <summary>Collects the items on the orbital trade beacons of one colony. It runs in the interface only.</summary>
public static class BeaconStock
{
    // A beacon is unpowered when it has a power comp whose PowerOn is false (switched off and broken down included).
    public static bool IsUnpowered(Building_OrbitalTradeBeacon beacon)
    {
        var power = beacon.GetComp<CompPowerTrader>();
        return power != null && !power.PowerOn;
    }

    // Beacons of the colony on the map in the set, sorted by thingIDNumber. No region read.
    public static List<Building_OrbitalTradeBeacon> Beacons(Map map, Faction colony, BeaconSet set)
    {
        var result = new List<Building_OrbitalTradeBeacon>();
        foreach (var b in map.listerBuildings.AllBuildingsColonistOfClass<Building_OrbitalTradeBeacon>())
        {
            if (b.Faction != colony) continue;
            if (set == BeaconSet.Powered && IsUnpowered(b)) continue;
            result.Add(b);
        }
        return result.OrderBy(b => b.thingIDNumber).ToList();
    }

    // False, and 'into' untouched, when the interface would have to rebuild regions to read the beacon cells.
    public static bool Collect(Map map, Faction colony, BeaconSet set, List<Thing> into)
    {
        if (Multiplayer.InInterface && map.regionAndRoomUpdater.AnythingToRebuild)
            return false;

        var beacons = Beacons(map, colony, set);
        var seen = new HashSet<int>();
        var found = new List<Thing>();
        foreach (var beacon in beacons)
        {
            var cells = new List<IntVec3>(Building_OrbitalTradeBeacon.TradeableCellsAround(beacon.Position, map));
            foreach (var cell in cells)
            {
                foreach (var t in new List<Thing>(map.thingGrid.ThingsListAtFast(cell)))
                {
                    if (t.def.category != ThingCategory.Item) continue;
                    if (seen.Contains(t.thingIDNumber)) continue;
                    if (t is MinifiedThing { InnerThing: null }) continue;
                    if (!TradeUtility.PlayerSellableNow(t, null)) continue;
                    seen.Add(t.thingIDNumber);
                    found.Add(t);
                }
            }
        }

        into.AddRange(found);
        return true;
    }

    public static StockItem ToRecord(Thing t, Faction colony)
    {
        var inner = t is MinifiedThing { InnerThing: not null } m ? m.InnerThing : t;
        var maxHp = inner.def.useHitPoints ? inner.MaxHitPoints : 0;
        return new StockItem(
            t.thingIDNumber,
            inner.def.defName,
            inner.Stuff?.defName,
            GenLabel.ThingLabel(inner.def, inner.Stuff, 1),
            inner.TryGetQuality(out var q) ? (int)q : -1,
            maxHp > 0 ? inner.HitPoints : 0,
            maxHp,
            t.stackCount,
            t is MinifiedThing,
            t.IsForbidden(colony));
    }
}
