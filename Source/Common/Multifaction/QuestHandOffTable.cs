#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The quests that were handed to another colony (G5): quest id to the faction id of the colony that gave it. It is
/// saved world state, written by the synced hand-off and dropped when the quest leaves the quest manager, so every PC
/// holds the same entries. A quest is handed once. The pairs are kept and saved in ascending quest id order, in the
/// shape of <see cref="QuestOwnerTable"/>.
/// </summary>
public sealed class QuestHandOffTable
{
    private readonly SortedDictionary<int, int> givers = new();

    public int Count => givers.Count;

    public int? GiverOf(int questId) => givers.TryGetValue(questId, out var giver) ? giver : null;

    public bool Contains(int questId) => givers.ContainsKey(questId);

    public void Set(int questId, int giverFactionId) => givers[questId] = giverFactionId;

    public bool Remove(int questId) => givers.Remove(questId);

    /// <summary>Removes every entry whose quest id <paramref name="drop"/> accepts.</summary>
    public void DropWhere(Func<int, bool> drop)
    {
        foreach (var questId in givers.Keys.Where(drop).ToList())
            givers.Remove(questId);
    }

    /// <summary>
    /// How many handed quests wait with <paramref name="recipient"/>: the entries whose quest is open and whose owner
    /// record is the recipient.
    /// </summary>
    public int OpenFor(int recipient, Func<int, int?> ownerOf, Func<int, bool> open)
    {
        var count = 0;
        foreach (var questId in givers.Keys)
            if (ownerOf(questId) == recipient && open(questId))
                count++;
        return count;
    }

    /// <summary>The entries as quest, giver pairs in ascending quest id order.</summary>
    public List<int> ToSaved()
    {
        var saved = new List<int>(givers.Count * 2);
        foreach (var pair in givers)
        {
            saved.Add(pair.Key);
            saved.Add(pair.Value);
        }

        return saved;
    }

    /// <summary>
    /// The table of a saved list of pairs. A save without the node reads null, which gives an empty table; an odd last
    /// value has no giver and is ignored.
    /// </summary>
    public static QuestHandOffTable FromSaved(IReadOnlyList<int>? saved)
    {
        var table = new QuestHandOffTable();
        if (saved == null) return table;

        for (var i = 0; i + 1 < saved.Count; i += 2)
            table.Set(saved[i], saved[i + 1]);

        return table;
    }
}
