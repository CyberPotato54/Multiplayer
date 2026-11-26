using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// Command routing under C15 (addendum 3.8, Task 20). Under [offline] mapSpeed = "Owners" the server refuses a speed
/// command for a map the sender does not own, and it does not know the visit link. So while the viewed map is in a group,
/// a speed input names the player's own map of the group, and the handler writes the whole group. The vote display reads
/// the votes of every map of the group.
/// </summary>
public static class VisitLinkRouting
{
    /// <summary>
    /// The map a speed input names. group is GroupOf(viewedMapId). While the viewed map is in a group of two or more, the
    /// lowest id of the group whose parent faction is myFactionId. Otherwise, and when the player owns no map of the
    /// group (an admin, a spectator or a third faction), the viewed map. A map whose parent is unknown is never chosen.
    /// The lowest id is the target also when the player views another map of their own, so their votes stay under one id.
    /// </summary>
    public static int TargetMapId(int viewedMapId, IReadOnlyList<int> group, Func<int, int?> parentFactionOf,
        int myFactionId)
    {
        if (group.Count < 2 || !Holds(group, viewedMapId)) return viewedMapId;

        var target = viewedMapId;
        var found = false;
        foreach (var m in group)
        {
            if (found && m >= target) continue;
            if (parentFactionOf(m) != myFactionId) continue;
            target = m;
            found = true;
        }

        return target;
    }

    /// <summary>
    /// The ids whose votes apply to the viewed map: its group, or the viewed map alone. The group comes back as it was
    /// passed, so a lookup of the index allocates nothing.
    /// </summary>
    public static IReadOnlyList<int> VoteIds(int viewedMapId, IReadOnlyList<int> group) =>
        Holds(group, viewedMapId) ? group : new[] { viewedMapId };

    /// <summary>
    /// The lowest vote one player holds under any of the ids, or null when none. The display counts each player once, at
    /// this vote.
    /// </summary>
    public static TimeVote? PlayerVote(IReadOnlyDictionary<int, TimeVote> playerVotes, IReadOnlyList<int> ids)
    {
        TimeVote? lowest = null;
        foreach (var id in ids)
            if (playerVotes.TryGetValue(id, out var vote) && (lowest == null || vote < lowest))
                lowest = vote;
        return lowest;
    }

    private static bool Holds(IReadOnlyList<int> group, int mapId)
    {
        foreach (var m in group)
            if (m == mapId)
                return true;
        return false;
    }
}
