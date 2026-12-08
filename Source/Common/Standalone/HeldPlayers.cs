using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

/// <summary>
/// Players a standalone server holds in a faction the join point list calls an NPC faction and the server has no record
/// of as a colony (FactionIdRules.IsServerKnownColony). A move into such an id can be
/// accepted before the first list exists (the server cannot tell an NPC id from a new colony then); the moment the server
/// takes a list it moves those players to the spectator faction, with a packet the game can install, so the server and the
/// game agree again and the player's commands are no longer dropped.
/// </summary>
public static class HeldPlayers
{
    /// <summary>
    /// For each faction the list marks NPC (never the host or spectator faction) that a joined player or the faction memory
    /// holds: when the server knows it as a colony (FactionIdRules.IsServerKnownColony), nothing changes and one log line
    /// says the list contradicts the records; otherwise the joined players in it move to the spectators for this session. The faction memory is never
    /// changed: a list comes from one client, so nothing persistent is lost to a false one.
    /// </summary>
    public static void MoveToSpectators(MultiplayerServer server)
    {
        if (!server.IsStandaloneServer) return;

        var spectators = server.worldData.spectatorFactionId;
        var joined = server.playerManager.Players.Where(p => p.hasJoined).ToList();
        var ids = joined.Select(p => p.FactionId).Concat(server.factionMemory?.FactionIds ?? new int[0])
            .Distinct().Where(id => FactionIdRules.IsListedNpc(server, id)).ToList();
        foreach (var id in ids)
        {
            if (FactionIdRules.IsServerKnownColony(server, id))
            {
                if (server.listContradictionLogged.Add(id))
                    ServerLog.Log(FactionTexts.ListContradictsLog(id));
                continue;
            }

            foreach (var player in joined.Where(p => p.FactionId == id))
            {
                // The packet first: if the send throws, the server still holds the player where the clients think he is.
                server.SendToPlaying(new ServerSetFactionPacket(player.id, spectators));
                player.FactionId = spectators;
                server.sitters?.OnFactionChanged(player, id);
                ServerLog.Log(FactionTexts.HeldPlayerMovedLog(player.Username, id));
                player.SendMsg(FactionTexts.HeldPlayerMoved);
            }
        }
    }
}
