using System.Collections.Generic;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.AsyncTime;

/// <summary>
/// Command routing under C15 (addendum 3.8, Task 20), the client side of VisitLinkRouting. While the viewed map is in a
/// visit link group, a speed input names the player's own map of the group, because under [offline] mapSpeed = "Owners"
/// the server refuses a command for a map the sender does not own. The vote display reads the votes of the whole group.
/// The viewed map may be null: the time controls then show the world tickable, which is not routed.
/// </summary>
static class TimeControlRouting
{
    /// <summary>The tickable id a speed input names. viewed may be null (the world).</summary>
    public static int TargetFor(Map viewed)
    {
        if (viewed == null) return Multiplayer.AsyncWorldTime.TickableId;
        return VisitLinkRouting.TargetMapId(viewed.uniqueID, GroupOf(viewed), ParentFactionOf,
            Multiplayer.RealPlayerFaction?.loadID ?? -1);
    }

    /// <summary>The tickable ids whose votes apply to the viewed tickable. viewed may be null (the world).</summary>
    public static IReadOnlyList<int> VoteIdsFor(Map viewed)
    {
        if (viewed == null) return new[] { Multiplayer.AsyncWorldTime.TickableId };
        return VisitLinkRouting.VoteIds(viewed.uniqueID, GroupOf(viewed));
    }

    /// <summary>True while the map is in a group of two or more maps. map may be null.</summary>
    public static bool IsLinked(Map map) => map != null && GroupOf(map).Length > 1;

    // The record's derived index; the map alone when no world comp is there yet.
    private static int[] GroupOf(Map map) =>
        Multiplayer.game?.worldComp?.visitLinks?.GroupOf(map.uniqueID) ?? new[] { map.uniqueID };

    // A map that is gone, or has no parent, has no faction to compare.
    private static int? ParentFactionOf(int mapId) => Find.Maps.GetById(mapId)?.ParentFaction?.loadID;
}
