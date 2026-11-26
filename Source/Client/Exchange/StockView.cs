#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Exchange;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Exchange;

/// <summary>One refresh of one colony's stock. It reads in the interface only and holds no game object.</summary>
public sealed class StockView
{
    public StockView(int factionId)
    {
        FactionId = factionId;
        Snapshot = StockSnapshot.Empty(factionId);
    }

    public int FactionId { get; }
    public StockSnapshot Snapshot { get; private set; }
    public int Refreshes { get; private set; }
    public int Skipped { get; private set; }
    public int GuardHits { get; private set; }
    public int Failures { get; private set; }

    public static int ReadFailedKey(int settlementId) => 0x45580000 | (settlementId & 0xFFFF);

    public bool Refresh()
    {
        if (!Multiplayer.InInterface)
        {
            Skipped++;
            return false;
        }

        var faction = Find.FactionManager.GetById(FactionId);
        if (faction == null)
        {
            Snapshot = StockSnapshot.GoneFor(FactionId);
            Refreshes++;
            return true;
        }

        var settlements = Find.WorldObjects.Settlements
            .Where(s => s.Faction == faction && s.HasMap)
            .OrderBy(s => s.ID)
            .ToList();

        var rows = new List<SettlementStock>();
        foreach (var s in settlements)
        {
            try
            {
                var map = s.Map;
                var readout = ReadStockpiles(map, faction);
                var previous = Snapshot.Find(s.ID);

                var beacons = BeaconStock.Beacons(map, faction, BeaconSet.All);
                var unpowered = 0;
                foreach (var beacon in beacons)
                    if (BeaconStock.IsUnpowered(beacon))
                        unpowered++;

                if (beacons.Count == 0)
                {
                    rows.Add(new SettlementStock(s.ID, s.Name, StockState.NoBeacon, StockSummary.Empty, readout));
                    continue;
                }

                var things = new List<Thing>();
                if (!BeaconStock.Collect(map, faction, BeaconSet.All, things))
                {
                    GuardHits++;
                    rows.Add(StockRules.OnGuardHit(previous, s.ID, s.Name, readout, beacons.Count, unpowered));
                    continue;
                }

                var items = things.Select(t => BeaconStock.ToRecord(t, faction)).ToList();
                rows.Add(new SettlementStock(s.ID, s.Name, StockState.Listed, StockGrouping.Group(items), readout,
                    beacons.Count, unpowered));
            }
            catch (Exception e)
            {
                Failures++;
                Log.ErrorOnce(StockTexts.ReadFailedLog(s.Name) + e, ReadFailedKey(s.ID));
                rows.Add(new SettlementStock(s.ID, s.Name, StockState.Failed, StockSummary.Empty,
                    Array.Empty<ReadoutRow>()));
            }
        }

        Snapshot = new StockSnapshot(FactionId, ExchangeFactions.NameOf(faction), false, rows);
        Refreshes++;
        return true;
    }

    // Counts the stockpiles of the colony itself, with the rule of ResourceCounter.UpdateResourceCounts: the things on
    // the cells of the colony's own slot groups that can be stored, the inner thing of a minified one, counted as a
    // resource, fresh and not fogged. The game's counter is not read: a paused or freshly loaded map has not refreshed
    // it. The walk makes no game enumerator call (SlotGroup.HeldThings) and copies each thing list it reads.
    private static IReadOnlyList<ReadoutRow> ReadStockpiles(Map map, Faction faction)
    {
        var comp = map.MpComp();
        if (comp == null || !comp.factionData.TryGetValue(faction.loadID, out var data) ||
            data.haulDestinationManager == null)
            return Array.Empty<ReadoutRow>();

        var pieces = new List<ReadoutRow>();
        var groups = data.haulDestinationManager.AllGroupsListForReading;
        for (var i = 0; i < groups.Count; i++)
        {
            var cells = groups[i].CellsList;
            for (var j = 0; j < cells.Count; j++)
            {
                var cell = cells[j];
                if (map.fogGrid.IsFogged(cell)) continue;
                foreach (var t in new List<Thing>(map.thingGrid.ThingsListAtFast(cell)))
                {
                    if (!t.def.EverStorable(false)) continue;
                    var inner = t is MinifiedThing m ? m.InnerThing : t;
                    if (inner == null) continue;
                    var def = inner.def;
                    if (!def.CountAsResource || inner.IsNotFresh()) continue;
                    pieces.Add(new ReadoutRow(def.defName, (string)def.LabelCap, (int)def.resourceReadoutPriority,
                        inner.stackCount));
                }
            }
        }

        return StockGrouping.Tally(pieces);
    }
}
