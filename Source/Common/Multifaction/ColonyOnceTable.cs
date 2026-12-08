using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The once-only record of the colonies (Stage 2): for each colony (faction id) the incident defs it was already
/// offered once. It is saved world state written inside the storyteller turn of the colony, so every PC holds the same
/// entries. It saves as <c>"16:GiveQuest_Intro_Deserter"</c> strings in ascending colony id, then ordinal def name.
/// </summary>
public sealed class ColonyOnceTable
{
    private readonly SortedDictionary<int, SortedSet<string>> marks = new();

    /// <summary>The number of (colony, def) entries.</summary>
    public int Count => marks.Values.Sum(set => set.Count);

    public bool Has(int colonyId, string defName) =>
        marks.TryGetValue(colonyId, out var set) && set.Contains(defName);

    public void Mark(int colonyId, string defName)
    {
        if (!marks.TryGetValue(colonyId, out var set))
            marks[colonyId] = set = new SortedSet<string>(StringComparer.Ordinal);

        set.Add(defName);
    }

    /// <summary>Removes every colony's entries whose id <paramref name="drop"/> accepts.</summary>
    public void DropWhere(Func<int, bool> drop)
    {
        foreach (var colonyId in marks.Keys.Where(drop).ToList())
            marks.Remove(colonyId);
    }

    public List<string> ToSaved()
    {
        var saved = new List<string>(Count);
        foreach (var pair in marks)
            foreach (var name in pair.Value)
                saved.Add(pair.Key + ":" + name);

        return saved;
    }

    /// <summary>
    /// The table of saved strings. A save without the node reads null, which gives an empty table; a string without a
    /// numeric id before the first colon, or without a name after it, is skipped and the rest load.
    /// </summary>
    public static ColonyOnceTable FromSaved(IReadOnlyList<string>? saved)
    {
        var table = new ColonyOnceTable();
        if (saved == null) return table;

        foreach (var entry in saved)
        {
            if (entry == null) continue;

            var colon = entry.IndexOf(':');
            if (colon <= 0 || colon == entry.Length - 1) continue;
            if (!int.TryParse(entry.Substring(0, colon), out var colonyId)) continue;

            table.Mark(colonyId, entry.Substring(colon + 1));
        }

        return table;
    }
}
