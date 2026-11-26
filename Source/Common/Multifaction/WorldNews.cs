using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The History view's merge (spec 6.8, W5): a colony player's own archive together with the spectator's entries whose
/// route at display time is that colony or world-wide, in id order. Display only; it reads the values it is given.
/// </summary>
public static class WorldNewsMerge
{
    /// <summary>
    /// Whether the viewer <paramref name="viewerId"/> sees a spectator entry with this display route. A marked entry
    /// (spectator-only news) and a spectator-only route show for nobody; a colony route shows for that colony; a
    /// world-wide route shows for everyone.
    /// </summary>
    public static bool Shows(ArchiveRoute route, bool markedSpectatorOnly, int viewerId)
    {
        if (markedSpectatorOnly) return false;

        return route.Kind switch
        {
            RouteKind.Colony => route.ColonyId == viewerId,
            RouteKind.WorldWide => true,
            _ => false,
        };
    }

    /// <summary>
    /// A stable merge of two lists sorted by ascending <paramref name="key"/>. On equal keys the own entry comes first.
    /// Every own entry is kept; a spectator entry is kept when <paramref name="shows"/> is true, which is asked once
    /// for each spectator entry.
    /// </summary>
    public static List<T> Merge<T>(IReadOnlyList<T> own, IReadOnlyList<T> spectator, Func<T, int> key,
        Func<T, bool> shows)
    {
        var merged = new List<T>(own.Count + spectator.Count);
        var o = 0;
        var s = 0;
        while (o < own.Count || s < spectator.Count)
        {
            if (s >= spectator.Count || (o < own.Count && key(own[o]) <= key(spectator[s])))
            {
                merged.Add(own[o++]);
                continue;
            }

            var entry = spectator[s++];
            if (shows(entry))
                merged.Add(entry);
        }

        return merged;
    }
}

/// <summary>
/// The spectator-only marks (spec 6.8, W5): the unique load ids of the items raised inside a goodwill or relation change
/// in which the spectator is one side. Such an item stays in the spectator's archive and the shared view leaves it out.
/// The marks are saved world state, written only inside ticks and commands, so the PCs hold the same list, except for
/// a message that one PC refuses (Messages.AcceptsMessage reads that PC's live messages): that PC does not mark it.
/// The effect is display only. They keep their insertion order; above <see cref="Cap"/> the oldest drops, and a mark already present is not added twice.
/// </summary>
public sealed class SpectatorNewsMarks
{
    public const int Cap = 500;

    private readonly List<string> order = new();
    private readonly HashSet<string> present = new();

    /// <summary>Adds a mark at the end. A null or present mark changes nothing; above the cap the oldest drops.</summary>
    public void Add(string loadId)
    {
        if (loadId == null || !present.Add(loadId)) return;

        order.Add(loadId);
        while (order.Count > Cap)
        {
            present.Remove(order[0]);
            order.RemoveAt(0);
        }
    }

    public bool Contains(string loadId) => loadId != null && present.Contains(loadId);

    /// <summary>The marks in insertion order, oldest first.</summary>
    public List<string> ToSaved() => new(order);

    /// <summary>
    /// The marks of a saved list, added in its order. A save without the node reads null, which gives no marks; a repeat
    /// is read once, and above the cap the newest are kept.
    /// </summary>
    public static SpectatorNewsMarks FromSaved(IReadOnlyList<string>? saved)
    {
        var marks = new SpectatorNewsMarks();
        if (saved == null) return marks;

        foreach (var loadId in saved)
            marks.Add(loadId);

        return marks;
    }
}
