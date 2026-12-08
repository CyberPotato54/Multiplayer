using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The faction a game may take as its own for an id that came over the wire (the server's move packet, the session's
/// recorded faction). An id that names no faction, an NPC faction or a faction without world data gives null, and the
/// caller keeps the faction it has (FactionMoveRule).
/// </summary>
public static class FactionMoves
{
    /// <summary>For a live game: a player faction that has its data in the world comp.</summary>
    public static Faction InstallableOrNull(int factionId)
    {
        var faction = Find.FactionManager.GetById(factionId);
        var found = faction != null;
        return FactionMoveRule.CanInstall(found, found && faction.def?.isPlayer == true,
            found && Multiplayer.WorldComp.factionData.ContainsKey(faction.loadID))
            ? faction
            : null;
    }

    /// <summary>For a game that is loading: a player faction. The joiner falls back to the spectator faction on null.</summary>
    public static Faction PlayerFactionOrNull(int factionId)
    {
        var faction = Find.FactionManager.GetById(factionId);
        var found = faction != null;
        return FactionMoveRule.CanStartIn(found, found && faction.def?.isPlayer == true) ? faction : null;
    }
}
