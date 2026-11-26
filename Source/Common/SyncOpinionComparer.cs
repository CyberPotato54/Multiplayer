using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// Compares two sync opinions the way <c>ClientSyncOpinion.CheckForDesync</c> does on the client: same checks, same
/// order, same wording. Pure: no mutable state, no logging, no I/O. Missing lists (a default struct or a malformed
/// opinion) count as empty, so it never throws.
/// </summary>
public static class SyncOpinionComparer
{
    private static readonly List<uint> NoUInts = new();
    private static readonly List<int> NoInts = new();
    private static readonly List<MapRandomState> NoMaps = new();

    /// <returns>null when the opinions agree, else the first difference.</returns>
    public static string? FindMismatch(SyncOpinion reference, SyncOpinion other)
    {
        if (reference.roundMode != other.roundMode)
            return $"FP round mode doesn't match: {reference.roundMode} != {other.roundMode}";

        var maps1 = reference.mapRandomStates ?? NoMaps;
        var maps2 = other.mapRandomStates ?? NoMaps;

        if (!maps1.Select(m => m.mapId).SequenceEqual(maps2.Select(m => m.mapId)))
            return "Map instances don't match";

        foreach (var g in
                 from map1 in maps1
                 join map2 in maps2 on map1.mapId equals map2.mapId
                 select (map1, map2))
        {
            if (!(g.map1.randomStates ?? NoUInts).SequenceEqual(g.map2.randomStates ?? NoUInts))
                return $"Wrong random state on map {g.map1.mapId}";
        }

        if (!(reference.worldRandomStates ?? NoUInts).SequenceEqual(other.worldRandomStates ?? NoUInts))
            return "Wrong random state for the world";

        if (!(reference.commandRandomStates ?? NoUInts).SequenceEqual(other.commandRandomStates ?? NoUInts))
            return "Random state from commands doesn't match";

        var traces1 = reference.traceHashes ?? NoInts;
        var traces2 = other.traceHashes ?? NoInts;

        if (!reference.simulating && !other.simulating && traces1.Any() && traces2.Any() &&
            !traces1.SequenceEqual(traces2))
            return "Trace hashes don't match";

        return null;
    }
}
