using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Exchange;

/// <summary>Turns the items found on beacon cells into the groups the stock window lists.</summary>
public static class StockGrouping
{
    private sealed class Acc
    {
        public StockItem First = null!;
        public int Count;
        public bool HasHitPoints;
        public int Min = int.MaxValue;
        public int Max = int.MinValue;
    }

    /// <summary>
    /// Drops repeated ThingIds (the first is kept). Forbidden items go to KeptStacks only. The rest are grouped by
    /// def, stuff, quality and minified, with the summed count and the lowest and highest hit point share of the items
    /// that have one. Order: label, def name, stuff name (null first), quality (best first), minified last.
    /// </summary>
    public static StockSummary Group(IReadOnlyList<StockItem> items)
    {
        var seen = new HashSet<int>();
        var groups = new Dictionary<(string, string?, int, bool), Acc>();
        var kept = 0;
        foreach (var item in items)
        {
            if (!seen.Add(item.ThingId)) continue;
            if (item.Forbidden)
            {
                kept++;
                continue;
            }

            var key = (item.DefName, item.StuffDefName, item.Quality, item.Minified);
            if (!groups.TryGetValue(key, out var acc))
                groups[key] = acc = new Acc { First = item };
            acc.Count += item.Count;
            var share = StockRules.HitPointShare(item.HitPoints, item.MaxHitPoints);
            if (share is { } s)
            {
                acc.HasHitPoints = true;
                if (s < acc.Min) acc.Min = s;
                if (s > acc.Max) acc.Max = s;
            }
        }

        var ordered = groups
            .Select(kv => new StockGroup(kv.Key.Item1, kv.Key.Item2, kv.Value.First.Label, kv.Key.Item3, kv.Key.Item4,
                kv.Value.Count, kv.Value.HasHitPoints,
                kv.Value.HasHitPoints ? kv.Value.Min : 0, kv.Value.HasHitPoints ? kv.Value.Max : 0))
            .OrderBy(g => g.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.DefName, StringComparer.Ordinal)
            .ThenBy(g => g.StuffDefName != null)
            .ThenBy(g => g.StuffDefName ?? "", StringComparer.Ordinal)
            .ThenByDescending(g => g.Quality)
            .ThenBy(g => g.Minified)
            .ToList();
        return new StockSummary(ordered, kept);
    }

    /// <summary>
    /// Sums the pieces by def name (the first piece names the label and priority), drops the defs whose total is not
    /// above 0 and orders the rest as <see cref="Readout"/> does.
    /// </summary>
    public static IReadOnlyList<ReadoutRow> Tally(IEnumerable<ReadoutRow> pieces)
    {
        var totals = new Dictionary<string, ReadoutRow>();
        foreach (var piece in pieces)
            totals[piece.DefName] = totals.TryGetValue(piece.DefName, out var sum)
                ? sum with { Count = sum.Count + piece.Count }
                : piece;
        return Readout(totals.Values);
    }

    /// <summary>Keeps rows with a count above 0. Order: priority (highest first), label, def name.</summary>
    public static IReadOnlyList<ReadoutRow> Readout(IEnumerable<ReadoutRow> rows) =>
        rows.Where(r => r.Count > 0)
            .OrderByDescending(r => r.Priority)
            .ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.DefName, StringComparer.Ordinal)
            .ToList();
}
