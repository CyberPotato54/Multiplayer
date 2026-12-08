using System;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common
{
    public class ServerPlayer : IChatSource
    {
        public int id;
        public ConnectionBase conn;
        public PlayerType type = PlayerType.Normal;
        public PlayerStatus status = PlayerStatus.Simulating;
        public ColorRGB color;
        public bool hasJoined;
        public int connectedAtNetTimer;
        // Standalone server: when the login was accepted, and whether the server accepted the client's protocol.
        public int loggedInAtNetTimer;
        public bool protocolAccepted;
        // Standalone server: the player's budgets for commands, relays and rejoins (final sweep M-4).
        public readonly PlayerTraffic traffic = new();
        public bool simulating;
        public float frameTime;

        public int ticksBehind;
        public int ticksBehindReceivedAt;
        public int ExtrapolatedTicksBehind => ticksBehind + (Server.gameTimer - ticksBehindReceivedAt);

        public ulong steamId;
        public string steamPersonaName = "";

        public int lastCursorTick = -1;

        public int keepAliveId;
        public int keepAliveAt;

        public bool frozen;
        public int unfrozenAt;

        // Track which map the player is currently on
        public int currentMapId = -1;
        public bool hasReportedCurrentMap;
        public bool helpOnlyUsableCommands;

        // Standalone server: a command of this player was refused for its map id and that was logged.
        public bool mapIdRefusalLogged;

        // Hosted game: a command type only the server sends came from this player and that was logged.
        public bool serverOnlyRefusalLogged;

        /// <summary>The faction whose command drop was logged for this player (FactionIdRules.IsHeldNpc), or -1.</summary>
        public int npcDropLoggedFaction = -1;

        public string Username => conn.username;
        public int Latency => conn.Latency;
        public int FactionId { get; set; }
        public bool HasJoined => conn.State is ConnectionStateEnum.ServerLoading or ConnectionStateEnum.ServerPlaying;
        public bool IsPlaying => conn.State == ConnectionStateEnum.ServerPlaying;
        public bool IsHost => Server.hostUsername != null && Server.hostUsername == Username;
        // Who this login is. Set when the username is accepted and for the host; null before that.
        public PlayerIdentity? Identity;
        // True once the server has greeted the player (a plan sets it; F0 never reads it).
        public bool greeted;
        // The host is the only admin of a hosted game. A standalone server has no host, so there a verified admin identity decides.
        // A connection without a game name was not admitted (a setup refusal waiting for its planned list answer), so it
        // is no admin even when the account becomes one meanwhile.
        public bool IsAdmin => IsHost || (Server.IsStandaloneServer && Username != null &&
                                          Identity is { Verified: true, Admin: true });
        public bool IsArbiter => type == PlayerType.Arbiter;

        public MultiplayerServer Server => MultiplayerServer.instance!;

        public ServerPlayer(int id, ConnectionBase connection)
        {
            this.id = id;
            conn = connection;
        }

        public void HandleReceive(ByteReader data, bool reliable)
        {
            try
            {
                conn.HandleReceiveRaw(data, reliable);
            }
            catch (Exception e)
            {
                // Before login on a standalone server, one short line: anyone who reaches the port gets here.
                if (Server.IsStandaloneServer && conn.username == null)
                    ServerLog.Error($"Closed {conn} before login: {e.Message}");
                else
                    ServerLog.Error($"Error handling packet by {conn}: {e}");
                Disconnect(MpDisconnectReason.ServerPacketRead);
            }
        }

        public void Disconnect(string reasonKey)
        {
            Disconnect(MpDisconnectReason.GenericKeyed, ByteWriter.GetBytes(reasonKey));
        }

        public void Disconnect(MpDisconnectReason reason, byte[]? data = null)
        {
            conn.Close(reason, data);
            Server.playerManager.SetDisconnected(conn, reason);
        }

        public void SendPacket<T>(T packet, bool reliable = true) where T : struct, IPacket =>
            conn.Send(packet, reliable);

        public void SendKeepAlivePacket() =>
            SendPacket(new ServerKeepAlivePacket(keepAliveId), false);

        public void SendPlayerList() =>
            SendPacket(ServerPlayerListPacket.List(Server.JoinedPlayers.Select(p => p.PlayerInfoPacket())));

        public ServerPlayerListPacket.PlayerInfo PlayerInfoPacket() => new()
        {
            id = id,
            username = Username ?? "",
            latency = Latency,
            type = type,

            status = status,

            steamId = steamId,
            steamPersonaName = steamPersonaName,

            ticksBehind = ticksBehind,
            simulating = simulating,

            r = color.r,
            g = color.g,
            b = color.b,

            factionId = FactionId,
        };

        public ServerPlayerListPacket.PlayerLatency LatencyPacket() => new()
        {
            playerId = id, latency = Latency, ticksBehind = ticksBehind, simulating = simulating,frameTime = frameTime
        };

        public void UpdateStatus(PlayerStatus newStatus)
        {
            if (status == newStatus) return;
            status = newStatus;
            Server.SendToPlaying(ServerPlayerListPacket.Status(id, newStatus));
        }

        public void ResetTimeVotes()
        {
            Server.commands.Send(
                CommandType.TimeSpeedVote,
                ScheduledCommand.NoFaction,
                ScheduledCommand.Global,
                ByteWriter.GetBytes(TimeVote.PlayerResetGlobal, -1),
                fauxSource: this
            );
        }

        public void SendMsg(string msg) => SendPacket(ServerChatPacket.Create(msg));
        public void SendRawMsg(string msg) => SendPacket(ServerChatPacket.CreateRaw(msg));
    }

    public enum PlayerStatus : byte
    {
        Simulating,
        Playing,
        Desynced
    }

    public enum PlayerType : byte
    {
        Normal,
        Steam,
        Arbiter
    }
}
