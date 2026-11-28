using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The colony that dumped toxic wastepacks (BIO-4). The game settles their goodwill loss in the world tick with
/// <c>Faction.OfPlayer</c>, which in a multifaction game is the spectator there. The client keeps this owner with each
/// pending event and settles each colony's events under that colony.
/// </summary>
public static class WastepackOwnerRule
{
    /// <summary>
    /// The map's routing owner when it is a real player faction; else the holder's faction (a caravan or a pawn that
    /// carried the pack) when real; else the faction of the context the event was added in when real; else null.
    /// The context is the commanding faction in a command and the world object's faction in a world object's tick.
    /// </summary>
    public static int? Owner(int? mapOwnerId, int? holderFactionId, int? contextFactionId,
        IReadOnlyCollection<int> realPlayerIds)
    {
        if (mapOwnerId is { } map && realPlayerIds.Contains(map)) return map;
        if (holderFactionId is { } holder && realPlayerIds.Contains(holder)) return holder;
        if (contextFactionId is { } context && realPlayerIds.Contains(context)) return context;
        return null;
    }
}
