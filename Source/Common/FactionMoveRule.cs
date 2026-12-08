namespace Multiplayer.Common;

/// <summary>
/// Which faction a game takes as its own after the server's move packet (the client's side of F4). A faction the world does
/// not know, a faction that is no player faction (an NPC faction) and a faction without its data in the world comp are
/// never installed: the game stays in the faction it has, since an NPC as Faction.OfPlayer breaks the next drawer.
/// The client reads the three facts from its game (Multiplayer.Client.FactionMoves); this is the one rule.
/// </summary>
public static class FactionMoveRule
{
    public static bool CanInstall(bool found, bool isPlayerFaction, bool hasWorldFactionData) =>
        found && isPlayerFaction && hasWorldFactionData;

    /// <summary>The load paths (no world comp data is read there): a player faction, whatever else the world holds.</summary>
    public static bool CanStartIn(bool found, bool isPlayerFaction) => found && isPlayerFaction;
}
