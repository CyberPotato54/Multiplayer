using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The colony of each quest (spec 6.6, W3): quest id to faction id. It is saved world state, written inside quest
/// generation, the accept command and quest removal, so every PC holds the same entries. The pairs are kept and saved
/// in ascending quest id order.
/// </summary>
public sealed class QuestOwnerTable
{
    private readonly SortedDictionary<int, int> owners = new();

    public int Count => owners.Count;

    public int? OwnerOf(int questId) => owners.TryGetValue(questId, out var factionId) ? factionId : null;

    public void Set(int questId, int factionId) => owners[questId] = factionId;

    public bool Remove(int questId) => owners.Remove(questId);

    /// <summary>Removes every entry whose quest id <paramref name="drop"/> accepts.</summary>
    public void DropWhere(Func<int, bool> drop)
    {
        foreach (var questId in owners.Keys.Where(drop).ToList())
            owners.Remove(questId);
    }

    /// <summary>The entries as quest, faction pairs in ascending quest id order.</summary>
    public List<int> ToSaved()
    {
        var saved = new List<int>(owners.Count * 2);
        foreach (var pair in owners)
        {
            saved.Add(pair.Key);
            saved.Add(pair.Value);
        }

        return saved;
    }

    /// <summary>
    /// The table of a saved list of pairs. A save without the node reads null, which gives an empty table; an odd last
    /// value has no faction and is ignored.
    /// </summary>
    public static QuestOwnerTable FromSaved(IReadOnlyList<int>? saved)
    {
        var table = new QuestOwnerTable();
        if (saved == null) return table;

        for (var i = 0; i + 1 < saved.Count; i += 2)
            table.Set(saved[i], saved[i + 1]);

        return table;
    }
}

/// <summary>
/// Who owns a quest (spec 6.6). A colony is a real player faction: a candidate counts only when it is in the real set,
/// and the spectator is never in it.
/// </summary>
public static class QuestOwnerRule
{
    /// <summary>
    /// The owner at generation: the context faction when real, else the first real owner among the map parents the
    /// quest parts name, in part order, else none (a public quest).
    /// </summary>
    public static int? AtGeneration(int? contextFactionId, IReadOnlyList<int?> mapParentOwnerIds,
        IReadOnlyCollection<int> real)
    {
        if (contextFactionId is { } context && real.Contains(context)) return context;

        foreach (var owner in mapParentOwnerIds)
            if (owner is { } id && real.Contains(id))
                return id;

        return null;
    }

    /// <summary>
    /// The owner the accept command writes: the accepter's colony for a public quest. Null means no write: the quest
    /// already has an owner, or the context is not a real colony.
    /// </summary>
    public static int? AtAccept(int? existingOwner, int? contextFactionId, IReadOnlyCollection<int> real)
    {
        if (existingOwner != null) return null;
        return contextFactionId is { } context && real.Contains(context) ? context : null;
    }
}
