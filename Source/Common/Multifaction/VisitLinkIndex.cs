using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The derived group cache of a record. It is never saved. It rebuilds on first use after the state's Revision changed,
/// so a census, a hold mark and a load each make it current without a call of their own, and it is valid on the first
/// read after a load.
/// </summary>
public sealed class VisitLinkIndex
{
    private readonly Dictionary<int, int[]> grouped = new();
    private readonly Dictionary<int, int[]> alone = new();
    private IReadOnlyList<int[]> groups = Array.Empty<int[]>();
    private bool built;
    private int builtRevision;

    public VisitLinkIndex(VisitLinkState state)
    {
        State = state;
    }

    public VisitLinkState State { get; }

    /// <summary>
    /// The map's group, sorted: one shared array per group and build. A map in no group gets a one-element array that
    /// is cached per map id for the build.
    /// </summary>
    public int[] GroupOf(int mapId)
    {
        Refresh();
        if (grouped.TryGetValue(mapId, out var group)) return group;
        if (!alone.TryGetValue(mapId, out var single))
        {
            single = [mapId];
            alone[mapId] = single;
        }

        return single;
    }

    /// <summary>The components of size 2 or more, by lowest id.</summary>
    public IReadOnlyList<int[]> Groups
    {
        get
        {
            Refresh();
            return groups;
        }
    }

    public bool IsLinked(int mapId) => GroupOf(mapId).Length > 1;

    private void Refresh()
    {
        if (built && builtRevision == State.Revision) return;

        grouped.Clear();
        alone.Clear();
        groups = VisitLinkRules.Groups(State);
        foreach (var group in groups)
            foreach (var m in group)
                grouped[m] = group;

        builtRevision = State.Revision;
        built = true;
    }
}
