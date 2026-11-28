using System;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Verse;

namespace Multiplayer.Client.Networking
{
    public class ClientLiteNetConnection : LiteNetConnection, ITickableConnection
    {
        private readonly NetManager netManager;

        private ClientLiteNetConnection(NetPeer peer, NetManager netManager) : base(peer) =>
            this.netManager = netManager;

        ~ClientLiteNetConnection()
        {
            if (netManager.IsRunning)
            {
                Log.Error("[ClientLiteNetConnection] NetManager did not get stopped");
                netManager.Stop();
            }
        }

        public static ClientLiteNetConnection Connect(string address, int port, string username)
        {
            var netClient = new NetManager(new NetListener(username))
            {
                EnableStatistics = true,
                IPv6Enabled = MpUtil.SupportsIPv6(),
                ReconnectDelay = 300,
                MaxConnectAttempts = 8
            };
            netClient.Start();
            var peer = netClient.Connect(address, port, "");
            var conn = new ClientLiteNetConnection(peer, netClient);
            peer.SetConnection(conn);
            return conn;
        }

        public void Tick() => netManager.PollEvents();

        public void OnDisconnect(SessionDisconnectInfo disconnectInfo)
        {
            if (State == ConnectionStateEnum.Disconnected) return;
            ConnectionStatusListeners.TryNotifyAll_Disconnected(disconnectInfo);
            Multiplayer.StopMultiplayer();
        }

        protected override void OnClose(ServerDisconnectPacket? goodbye)
        {
            base.OnClose(goodbye);
            netManager.Stop();
        }

        private class NetListener(string username) : INetEventListener
        {
            private ClientLiteNetConnection GetConnection(NetPeer peer) =>
                peer.GetConnection() as ClientLiteNetConnection ?? throw new Exception("Can't get connection");

            public void OnPeerConnected(NetPeer peer)
            {
                var conn = GetConnection(peer);
                conn.ChangeState(new ClientJoiningState(conn, username));
                MpLog.Log("Net client connected");
            }

            public void OnNetworkError(IPEndPoint endPoint, SocketError error)
            {
                MpLog.Warn($"Net client error {error}");
            }

            public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod method)
            {
                byte[] data = reader.GetRemainingBytes();
                GetConnection(peer).HandleReceiveRaw(new ByteReader(data), method == DeliveryMethod.ReliableOrdered);
            }

            public void OnPeerDisconnected(NetPeer peer, DisconnectInfo netInfo)
            {
                MpDisconnectReason reason;
                ByteReader reader;
                byte[] bytes = null; // the server's disconnect data; stays null when the disconnect carried none

                if (netInfo.AdditionalData.EndOfData)
                {
                    if (netInfo.Reason is DisconnectReason.DisconnectPeerCalled or DisconnectReason.RemoteConnectionClose)
                        reason = MpDisconnectReason.Generic;
                    else if (Multiplayer.Client == null)
                        reason = MpDisconnectReason.ConnectingFailed;
                    else
                        reason = MpDisconnectReason.NetFailed;

                    reader = new ByteReader(ByteWriter.GetBytes(netInfo.Reason));
                }
                else
                {
                    bytes = netInfo.AdditionalData.GetRemainingBytes();
                    reader = new ByteReader(bytes);
                    reason = reader.ReadEnum<MpDisconnectReason>();
                }

                MpLog.Log($"Net client disconnected {netInfo.Reason}");
                var conn = GetConnection(peer);
                var info = SessionDisconnectInfo.From(reason, reader);
                if (conn.StateObj is ClientJoiningState joining)
                {
                    // Each fills a line and a button of info; the disconnect goes on. A login button comes first.
                    // OfferGetMods runs on every disconnect while joining (refusals, timeouts) on purpose.
                    // OfferKeepTrying only marks info for Keep trying, after the refusal saved a proved key.
                    joining.OnLoginRefused(bytes, ref info);
                    joining.OfferGetMods(ref info);
                    joining.OfferKeepTrying(ref info);
                }
                else if (bytes != null)
                    ClientJoiningState.OnLoginResetInGame(bytes, ref info); // T12 in game: the Set up button
                conn.OnDisconnect(info);
            }

            public void OnConnectionRequest(ConnectionRequest request)
            {
            }

            public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
            {
            }

            public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader,
                UnconnectedMessageType messageType)
            {
            }
        }
    }

    public class LiteNetLogger : INetLogger
    {
        public static void Install() => NetDebug.Logger = new LiteNetLogger();

        public void WriteNet(NetLogLevel level, string str, params object[] args)
        {
            if (level == NetLogLevel.Error)
                ServerLog.Error(string.Format(str, args));
            else
                ServerLog.Log(string.Format(str, args));
        }
    }
}
