using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The tick order of the quests cached to one map or to the world (G5). A loading client caches the quests in quest
/// manager order, a running client appends a quest when it is generated, accepted or handed over. After a hand-off the
/// recipient's list is put back in manager order, so a live client and a client that joined from a save tick the same
/// quests in the same order.
/// </summary>
public static class QuestCacheOrder
{
    /// <summary>
    /// The cached quest ids in the order of <paramref name="managerOrderIds"/>. Stable: an id the manager does not hold
    /// goes after the others and the ones that are missing keep their relative order. A duplicate keeps its first place
    /// only.
    /// </summary>
    public static List<int> Sorted(IReadOnlyList<int> cachedIds, IReadOnlyList<int> managerOrderIds)
    {
        var position = new Dictionary<int, int>();
        for (var i = 0; i < managerOrderIds.Count; i++)
            if (!position.ContainsKey(managerOrderIds[i]))
                position[managerOrderIds[i]] = i;

        var seen = new HashSet<int>();
        var keyed = new List<(int Id, int Key, int Index)>();
        for (var i = 0; i < cachedIds.Count; i++)
        {
            if (!seen.Add(cachedIds[i])) continue;
            keyed.Add((cachedIds[i], position.TryGetValue(cachedIds[i], out var p) ? p : int.MaxValue, i));
        }

        keyed.Sort((a, b) =>
        {
            var byKey = a.Key.CompareTo(b.Key);
            return byKey != 0 ? byKey : a.Index.CompareTo(b.Index);
        });

        var result = new List<int>(keyed.Count);
        foreach (var item in keyed) result.Add(item.Id);
        return result;
    }
}
