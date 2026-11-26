using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Exchange;

/// <summary>Items of one kind on the beacons. The shares are 0 when HasHitPoints is false.</summary>
public sealed record StockGroup(string DefName, string? StuffDefName, string Label, int Quality, bool Minified,
    int Count, bool HasHitPoints, int MinHitPointShare, int MaxHitPointShare);

public sealed record StockSummary(IReadOnlyList<StockGroup> Groups, int KeptStacks)
{
    public static readonly StockSummary Empty = new(Array.Empty<StockGroup>(), 0);
}

/// <summary>One line of a colony's resource readout. Priority is the ResourceCountPriority as an int.</summary>
public sealed record ReadoutRow(string DefName, string Label, int Priority, int Count);

public enum StockState { Listed, NoBeacon, Updating, Failed }

/// <summary>
/// BeaconCount is every trade beacon of the colony on the map; UnpoweredBeacons is the part of them that has a power
/// comp whose power is off (a switched-off or broken-down beacon counts as unpowered).
/// </summary>
public sealed record SettlementStock(int SettlementId, string Name, StockState State, StockSummary Beacons,
    IReadOnlyList<ReadoutRow> Readout, int BeaconCount = 0, int UnpoweredBeacons = 0);

public sealed record StockSnapshot(int FactionId, string FactionName, bool Gone,
    IReadOnlyList<SettlementStock> Settlements)
{
    public static StockSnapshot Empty(int factionId) =>
        new(factionId, "", false, Array.Empty<SettlementStock>());

    public static StockSnapshot GoneFor(int factionId) =>
        new(factionId, "", true, Array.Empty<SettlementStock>());

    public SettlementStock? Find(int settlementId)
    {
        foreach (var s in Settlements)
            if (s.SettlementId == settlementId)
                return s;
        return null;
    }
}
