#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// Which colony a quest is generated for when the faction in force is not a colony (the spectator, or none). A real
/// colony in force is already the answer and nothing is pushed. Otherwise the quest that is starting this one wins, then,
/// in a map's own tick only, the colony that works on the slate's map. No candidate: nobody, and the quest stays public.
/// Pure: every input is synced state the caller reads.
/// </summary>
public static class QuestGenColonyRule
{
    public static int? Pick(int? contextFactionId, int? parentOwnerId, int? slateMapOwnerId, bool inMapTick,
        IReadOnlyCollection<int> real)
    {
        if (contextFactionId is { } context && real.Contains(context)) return null;
        if (parentOwnerId is { } parent && real.Contains(parent)) return parent;
        if (inMapTick && slateMapOwnerId is { } owner && real.Contains(owner)) return owner;
        return null;
    }
}
