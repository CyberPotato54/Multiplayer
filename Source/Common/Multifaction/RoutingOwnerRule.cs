using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>What the routing owner rule reads from one map: its parent faction and the factions with a free colonist on it.</summary>
public readonly record struct MapOwnerFacts(int? ParentFactionId, IReadOnlyCollection<int> FactionsWithFreeColonist);

/// <summary>
/// The routing owner of a map (spec 3.2): the parent faction when it is a real player faction; else the owner of the
/// source map of a pocket map; else the real player faction with the lowest id that has a free colonist on the map;
/// else none. It reads world state only, never the local player.
/// </summary>
public static class RoutingOwnerRule
{
    public const int MaxChainLength = 5;

    /// <summary>
    /// <paramref name="chain"/>[0] is the map and chain[i + 1] the source map of the pocket map chain[i]. At most
    /// <see cref="MaxChainLength"/> entries are read.
    /// </summary>
    public static int? OwnerOf(IReadOnlyList<MapOwnerFacts> chain, IReadOnlyCollection<int> realPlayerFactionIds)
    {
        var real = new HashSet<int>(realPlayerFactionIds);
        return OwnerAt(chain, 0, real);
    }

    private static int? OwnerAt(IReadOnlyList<MapOwnerFacts> chain, int i, HashSet<int> real)
    {
        if (i >= chain.Count || i >= MaxChainLength) return null;

        var facts = chain[i];
        if (facts.ParentFactionId is { } parent && real.Contains(parent)) return parent;

        var fromSource = OwnerAt(chain, i + 1, real);
        if (fromSource != null) return fromSource;

        var candidates = facts.FactionsWithFreeColonist.Where(real.Contains).ToList();
        return candidates.Count == 0 ? null : candidates.Min();
    }

    /// <summary>
    /// The map followed by its source maps. It stops before a map that is already in the list and when the list
    /// holds <see cref="MaxChainLength"/> maps.
    /// </summary>
    public static IReadOnlyList<T> SourceChain<T>(T map, Func<T, T?> sourceOf) where T : class
    {
        var list = new List<T> { map };
        while (list.Count < MaxChainLength)
        {
            var next = sourceOf(list[list.Count - 1]);
            if (next == null || list.Any(m => ReferenceEquals(m, next))) break;
            list.Add(next);
        }

        return list;
    }
}
