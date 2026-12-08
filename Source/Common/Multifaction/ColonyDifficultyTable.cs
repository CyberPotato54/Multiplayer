#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The cooldown record of colony difficulty: faction id to the world tick of the colony's last change. Saved world state, so
/// every PC, a joiner and a reloaded save hold the same table. Only the synced change command writes it. It is kept and saved in
/// ascending faction id order.
/// </summary>
public sealed class ColonyDifficultyTable
{
    private readonly SortedDictionary<int, int> lastChange = new();

    public int Count => lastChange.Count;

    public void Set(int factionId, int tick) => lastChange[factionId] = tick;

    public bool TryGet(int factionId, out int tick) => lastChange.TryGetValue(factionId, out tick);

    /// <summary>The tick of the last change, or null when the colony has none on record.</summary>
    public int? Get(int factionId) => lastChange.TryGetValue(factionId, out var tick) ? tick : null;

    /// <summary>The entries as two parallel lists, in ascending faction id order.</summary>
    public (List<int> factions, List<int> ticks) ToSaved() => (lastChange.Keys.ToList(), lastChange.Values.ToList());

    /// <summary>
    /// The table of two saved lists. A save without the node reads null, and lists of unequal length are not trusted: both give an
    /// empty table (every colony may change once). A faction that appears twice keeps the later entry.
    /// </summary>
    public static ColonyDifficultyTable FromSaved(IReadOnlyList<int>? factions, IReadOnlyList<int>? ticks)
    {
        var table = new ColonyDifficultyTable();
        if (factions == null || ticks == null || factions.Count != ticks.Count) return table;

        for (var i = 0; i < factions.Count; i++)
            table.Set(factions[i], ticks[i]);

        return table;
    }

    /// <summary>Removes the record of every faction that is not in <paramref name="alive"/>.</summary>
    public void DropMissing(IEnumerable<int> alive)
    {
        var keep = new HashSet<int>(alive);
        foreach (var id in lastChange.Keys.Where(id => !keep.Contains(id)).ToList())
            lastChange.Remove(id);
    }
}
