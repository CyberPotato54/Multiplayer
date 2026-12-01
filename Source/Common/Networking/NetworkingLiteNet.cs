using System;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common
{
    public class MpServerNetListener(MultiplayerServer server, bool arbiter) : INetEventListener
    {
        /// <summary>The manager this listener belongs to, set where it is made. Used only to answer a status probe.</summary>
        public NetManager? Net { get; set; }

        public void OnConnectionRequest(ConnectionRequest req)
        {
            if (server.playerManager.OnPreConnect(req.RemoteEndPoint.Address) is { } disconnectReason)
            {
                req.Reject(new ServerDisconnectPacket { reason = disconnectReason, data = [] }.Serialize().data);
                return;
            }

            req.Accept();
        }

        public void OnPeerConnected(NetPeer peer)
        {
            var conn = new LiteNetConnection(peer);
            conn.ChangeState(ConnectionStateEnum.ServerJoining);
            peer.SetConnection(conn);

            var player = server.playerManager.OnConnected(conn);
            if (arbiter)
            {
                player.type = PlayerType.Arbiter;
                player.color = new ColorRGB(128, 128, 128);
            }
        }

        public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
        {
            ConnectionBase conn = peer.GetConnection();
            var reason = disconnectInfo.Reason switch
            {
                // we (the server) closed the connection
                DisconnectReason.DisconnectPeerCalled => MpDisconnectReason.ClientLeft,
                // the client closed the connection
                DisconnectReason.RemoteConnectionClose => MpDisconnectReason.ClientLeft,
                _ => MpDisconnectReason.NetFailed
            };
            if (reason != MpDisconnectReason.ClientLeft)
                ServerLog.Log($"Peer {conn} disconnected unexpectedly: " +
                              $"{disconnectInfo.Reason}/{disconnectInfo.SocketErrorCode}");
            server.playerManager.SetDisconnected(conn, reason);
        }

        public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
        {
            peer.GetConnection().Latency = latency;
        }

        public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod method)
        {
            byte[] data = reader.GetRemainingBytes();
            peer.GetConnection().serverPlayer.HandleReceive(new ByteReader(data), method == DeliveryMethod.ReliableOrdered);
        }

        public void OnNetworkError(IPEndPoint endPoint, SocketError socketError) { }
        public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
        {
            // Only a standalone server answers, and only a plain message. The answerer drops anything malformed or over
            // its limits without a word; nothing here logs, so a flood cannot fill the log.
            var probe = server.statusProbe;
            var net = Net;
            if (probe == null || net == null || messageType != UnconnectedMessageType.BasicMessage) return;
            if (reader.AvailableBytes > 64) return;

            var data = reader.GetRemainingBytes();
            try
            {
                var answer = probe(remoteEndPoint, data, 0, data.Length);
                if (answer != null) net.SendUnconnectedMessage(answer, remoteEndPoint);
            }
            catch (Exception)
            {
                // Nothing may escape into PollEvents, which runs on the server thread.
            }
        }
    }
}
