using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;

namespace Multiplayer.Common;

public class ServerLoadingState : AsyncConnectionState
{
    public ServerLoadingState(ConnectionBase connection) : base(connection)
    {
    }

    [TypedPacketHandler]
    public void HandleClientKeepAlive(ClientKeepAlivePacket packet)
    {
        Player.ticksBehind = packet.ticksBehind;
        Player.ticksBehindReceivedAt = Server.gameTimer;
        Player.simulating = packet.simulating;
        Player.keepAliveAt = Server.NetTimer;

        if (Player.IsHost)
            Server.workTicks = packet.workTicks;

        var idMatched = Player.keepAliveId == packet.id;
        connection.OnKeepAliveArrived(idMatched);
        if (idMatched)
            Player.keepAliveId++;
    }

    /// <summary>
    /// A client sends its cursor every 50 ms on the unreliable channel. A rejoin moves the server to this state
    /// (ServerPlayingState.HandleRejoin) while cursor packets sent before the client's own state change are still on
    /// their way, and the unreliable channel does not keep the order of the reliable one. The cursor is cosmetic and
    /// the playing state would relay it to the others, which are not to see a player who is loading: it is dropped
    /// here without a line in the log. The packet is read, as ServerPlayingState.HandleCursor reads it, so that no
    /// "Packet was not fully consumed" line follows. Every other packet that this state does not handle is still logged.
    /// </summary>
    [TypedPacketHandler]
    public void HandleClientCursor(ClientCursorPacket _)
    {
    }

    protected override async Task RunState()
    {
        // On a standalone server every joiner waiting for the join point resumes on the server thread, which ends it.
        await Server.worldData.WaitJoinPoint().ResumeInline(Server.IsStandaloneServer);
        await EndIfDead();

        SendWorldData();

        Player.SendPlayerList();
        connection.ChangeState(ConnectionStateEnum.ServerPlaying);
    }

    public void SendWorldData()
    {
        var buildStart = TimingClock.Timestamp();
        connection.Send(Packets.Server_WorldDataStart);

        ByteWriter writer = new ByteWriter();

        writer.WriteInt32(Player.FactionId);
        writer.WriteInt32(Server.gameTimer);
        writer.WriteInt32(Server.commands.SentCmds);
        writer.WriteBool(Server.freezeManager.Frozen);
        writer.WritePrefixedBytes(Server.worldData.savedGame);
        writer.WritePrefixedBytes(Server.worldData.sessionData);

        writer.WriteInt32(Server.worldData.mapCmds.Count);

        foreach (var kv in Server.worldData.mapCmds)
        {
            int mapId = kv.Key;

            //MultiplayerServer.instance.SendCommand(CommandType.CreateMapFactionData, ScheduledCommand.NoFaction, mapId, ByteWriter.GetBytes(factionId));

            List<byte[]> mapCmds = kv.Value;

            writer.WriteInt32(mapId);

            writer.WriteInt32(mapCmds.Count);
            foreach (var arr in mapCmds)
                writer.WritePrefixedBytes(arr);
        }

        writer.WriteInt32(Server.worldData.mapData.Count);

        foreach (var kv in Server.worldData.mapData)
        {
            int mapId = kv.Key;
            byte[] mapData = kv.Value;

            writer.WriteInt32(mapId);
            writer.WritePrefixedBytes(mapData);
        }

        writer.WriteInt32(Server.worldData.syncInfos.Count);
        foreach (var syncInfo in Server.worldData.syncInfos)
            writer.WritePrefixedBytes(syncInfo);

        byte[] packetData = writer.ToArray();
        connection.SendFragmented(Packets.Server_WorldData, packetData);

        ServerLog.Log("World response sent: " + packetData.Length);

        if (Server.IsStandaloneServer && Server.timings != null)
        {
            var buildMs = (long)Math.Round(TimingClock.Ms(buildStart, TimingClock.Timestamp()),
                MidpointRounding.AwayFromZero);
            ServerLog.Log(ServerTimingText.WorldForJoiner(Player.Username, buildMs, packetData.Length));
        }
    }
}
