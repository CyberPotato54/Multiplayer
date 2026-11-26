using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>Renders summary.txt of a desync incident (spec 3.7).</summary>
public static class DesyncSummary
{
    private const int ListWidth = 24;
    private const int ValueWidth = 12;

    public static string Render(string incident, string player, string reference, int tick, string mismatch,
        SyncOpinion referenceOpinion, SyncOpinion playerOpinion)
    {
        var sb = new StringBuilder();
        sb.Append("Incident ").Append(incident).Append('\n');
        sb.Append(player).Append(" differs from reference ").Append(reference)
            .Append(" in the window starting at tick ").Append(tick).Append(".\n");
        sb.Append("First difference: ").Append(mismatch).Append('\n');
        sb.Append('\n');

        Row(sb, "list", "reference", "player", "first index that differs");

        Row(sb, "round mode", referenceOpinion.roundMode.ToString(), playerOpinion.roundMode.ToString(),
            referenceOpinion.roundMode == playerOpinion.roundMode ? "-" : "differs");

        var refMaps = referenceOpinion.mapRandomStates ?? new List<MapRandomState>();
        var playerMaps = playerOpinion.mapRandomStates ?? new List<MapRandomState>();
        var refIds = refMaps.Select(m => m.mapId).ToList();
        var playerIds = playerMaps.Select(m => m.mapId).ToList();
        Row(sb, "map ids", string.Join(", ", refIds), string.Join(", ", playerIds),
            refIds.SequenceEqual(playerIds) ? "-" : "differs");

        var ids = new List<int>(refIds);
        ids.AddRange(playerIds.Where(id => !refIds.Contains(id)).Distinct().OrderBy(id => id));
        foreach (var id in ids.Distinct())
        {
            var a = MapStates(refMaps, id);
            var b = MapStates(playerMaps, id);
            Row(sb, $"map {id} random states", a == null ? "-" : a.Count.ToString(),
                b == null ? "-" : b.Count.ToString(), FirstIndex(a, b));
        }

        ListRow(sb, "world random states", referenceOpinion.worldRandomStates, playerOpinion.worldRandomStates);
        ListRow(sb, "command random states", referenceOpinion.commandRandomStates, playerOpinion.commandRandomStates);
        ListRow(sb, "trace hashes", referenceOpinion.traceHashes, playerOpinion.traceHashes);
        return sb.ToString();
    }

    // null when the side has no such map; an empty list when the map has no states.
    private static List<uint>? MapStates(List<MapRandomState> maps, int id)
    {
        foreach (var map in maps)
            if (map.mapId == id)
                return map.randomStates ?? new List<uint>();
        return null;
    }

    private static void ListRow<T>(StringBuilder sb, string name, List<T>? a, List<T>? b) =>
        Row(sb, name, a == null ? "missing" : a.Count.ToString(), b == null ? "missing" : b.Count.ToString(),
            FirstIndex(a, b));

    private static string FirstIndex<T>(List<T>? a, List<T>? b)
    {
        var x = a ?? new List<T>();
        var y = b ?? new List<T>();
        var common = Math.Min(x.Count, y.Count);
        for (var i = 0; i < common; i++)
            if (!EqualityComparer<T>.Default.Equals(x[i], y[i]))
                return i.ToString();
        return x.Count == y.Count ? "-" : common.ToString();
    }

    private static void Row(StringBuilder sb, string list, string reference, string player, string index)
    {
        sb.Append(list.PadRight(ListWidth)).Append(reference.PadRight(ValueWidth)).Append(player.PadRight(ValueWidth))
            .Append(index).Append('\n');
    }
}
