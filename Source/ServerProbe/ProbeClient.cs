using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace ServerProbe;

public enum ProbeResult { Answered, NoAnswer }

/// <summary>
/// One protocol handshake as a friend's game starts one: connect over UDP, send the protocol packet, and stop at the
/// server's answer (Server_ProtocolOk, or a refusal that carries the server's own reason, as a protocol mismatch or a
/// pre-login refusal does). The probe sends no name and no world request, so the server never counts it as a player,
/// and it hangs up as soon as it has the answer.
/// </summary>
public static class ProbeClient
{
    public static ProbeResult Run(string host, int port, TimeSpan timeout)
    {
        var listener = new ProbeListener();
        var manager = new NetManager(listener) { IPv6Enabled = true, ReconnectDelay = 300, MaxConnectAttempts = 8 };
        try
        {
            if (!manager.Start()) return ProbeResult.NoAnswer;
            manager.Connect(host, port, "");
            var deadline = DateTime.UtcNow + timeout;
            while (!listener.Finished && DateTime.UtcNow < deadline)
            {
                manager.PollEvents();
                Thread.Sleep(10);
            }
            return listener.Answered ? ProbeResult.Answered : ProbeResult.NoAnswer;
        }
        catch (Exception)
        {
            // An address that does not resolve, or a socket that cannot open: the server was not reached.
            return ProbeResult.NoAnswer;
        }
        finally
        {
            try { manager.DisconnectAll(); } catch (Exception) { }
            // A few polls let the disconnect packet go out before the socket closes.
            for (var i = 0; i < 5; i++)
            {
                try { manager.PollEvents(); } catch (Exception) { }
                Thread.Sleep(10);
            }
            manager.Stop();
        }
    }

    private sealed class ProbeListener : INetEventListener
    {
        public volatile bool Answered;
        public volatile bool Finished;

        public void OnPeerConnected(NetPeer peer)
        {
            // The wire form of a packet is its id in the low six bits of one byte, then its body.
            var packet = ClientProtocolPacket.Current().Serialize();
            var framed = new byte[1 + packet.data.Length];
            framed[0] = (byte)((byte)packet.id & 0x3F);
            packet.data.CopyTo(framed, 1);
            peer.Send(framed, DeliveryMethod.ReliableOrdered);
        }

        public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod method)
        {
            var data = reader.GetRemainingBytes();
            if (data.Length > 0 && (data[0] & 0x3F) == (byte)Packets.Server_ProtocolOk)
            {
                Answered = true;
                Finished = true;
            }
        }

        public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            // A refusal that carries the server's reason is an answer: a close after the connection opened
            // (RemoteConnectionClose, as a protocol mismatch gives) and a refusal at the connection request
            // (ConnectionRejected, as ServerStarting, ServerFull and Throttled give). A timeout, an unreachable port
            // or a connection that never opened carries none.
            if (info.Reason is DisconnectReason.RemoteConnectionClose or DisconnectReason.ConnectionRejected
                && info.AdditionalData.AvailableBytes > 0)
                Answered = true;
            Finished = true;
        }

        public void OnNetworkError(IPEndPoint endPoint, SocketError socketError) { }
        public void OnConnectionRequest(ConnectionRequest request) { }
        public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }

        public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader,
            UnconnectedMessageType messageType) { }
    }
}
