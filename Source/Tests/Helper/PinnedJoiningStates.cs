using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// A joiner that expects no init data request: the server holds a pinned reference.
/// It derives from TestJoiningState because the connection states keep one process-wide handler table per state enum.
public class PinnedJoiningState(ConnectionBase connection) : TestJoiningState(connection)
{
    public static volatile string? Reached;
    public static volatile KeyedDefInfo[] DefInfos = [];
    public static volatile bool ExpectJoin;
    public static volatile string? Password;

    protected override async Task RunState()
    {
        connection.Send(ClientProtocolPacket.Current());
        var ok = await TypedPacket<ServerProtocolOkPacket>();

        if (!await LogIn(new LoginClientOptions(connection.username!, Password), ok)) return;

        var p = await Packet(Packets.Server_UsernameOk);
        p.Seek(p.Length);
        Reached = "usernameOk";

        connection.Send(new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = DefInfos
        });

        await TypedPacket<ServerJoinDataPacket>();
        Reached = "joinData";

        if (!ExpectJoin)
        {
            connection.Close(MpDisconnectReason.Generic);
            return;
        }

        connection.Send(Packets.Client_WorldRequest);
        p = await Packet(Packets.Server_WorldDataStart);
        p.Seek(p.Length);
        p = await Packet(Packets.Server_WorldData).Fragmented();
        p.Seek(p.Length);
        Reached = "worldData";

        await new TaskCompletionSource().Task;
    }
}

/// A joiner that closes its connection when the init data request arrives and never answers it.
public class LeavingJoiningState(ConnectionBase connection) : TestJoiningState(connection)
{
    public static volatile string? Reached;

    protected override async Task RunState()
    {
        connection.Send(ClientProtocolPacket.Current());
        await TypedPacket<ServerProtocolOkPacket>();

        connection.Send(new ClientUsernamePacket(connection.username!));
        await TypedPacket<ServerInitDataRequestPacket>();

        Reached = "left";
        connection.Close(MpDisconnectReason.Generic);
    }
}

/// A joiner that supplies its mod list, reads the join data and leaves before Client_WorldRequest, as a client of
/// another build does when its build check stops it.
public class SupplyingLeavingJoiningState(ConnectionBase connection) : TestJoiningState(connection)
{
    public static volatile string? Reached;

    protected override async Task RunState()
    {
        connection.Send(ClientProtocolPacket.Current());
        await TypedPacket<ServerProtocolOkPacket>();

        connection.Send(new ClientUsernamePacket(connection.username!));
        await TypedPacket<ServerInitDataRequestPacket>();

        connection.Send(new ClientInitDataPacket
        {
            rwVersion = GameLine.Name + ".0",
            debugOnlySyncCmds = [],
            hostOnlySyncCmds = [],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [],
            rawMods = ClientInitDataPacket.ModData.ListBinder.Serialize([])
        });

        var p = await Packet(Packets.Server_UsernameOk);
        p.Seek(p.Length);

        connection.Send(new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest, defInfos = []
        });

        await TypedPacket<ServerJoinDataPacket>();
        Reached = "joinData";
        connection.Close(MpDisconnectReason.Generic);
    }
}

/// A joiner that answers the init data request with a mod list the server cannot decode.
public class BadModsJoiningState(ConnectionBase connection) : TestJoiningState(connection)
{
    protected override async Task RunState()
    {
        connection.Send(ClientProtocolPacket.Current());
        await TypedPacket<ServerProtocolOkPacket>();

        connection.Send(new ClientUsernamePacket(connection.username!));
        await TypedPacket<ServerInitDataRequestPacket>();

        connection.Send(new ClientInitDataPacket
        {
            rwVersion = GameLine.Name + ".0",
            debugOnlySyncCmds = [],
            hostOnlySyncCmds = [],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [],
            rawMods = [1, 2, 3, 4, 5]
        });

        await new TaskCompletionSource().Task;
    }
}

/// Registers the joining state the way LoginNetListener does: under a gate it swaps the ClientJoining table entry to
/// the derived type for the ChangeState call and restores TestJoiningState afterwards.
public sealed class PinnedNetListener(Type stateType, Func<ConnectionBase, MpConnectionState> create) : INetEventListener
{
    private static readonly object SwapGate = new();
    private ConnectionBase? conn;
    private readonly List<Packets> received = [];

    public byte[]? RefusalBytes { get; private set; }

    /// The id of every packet and fragment the server sent, in arrival order, whether the state reads it or not.
    public Packets[] Received
    {
        get { lock (received) return received.ToArray(); }
    }
    public volatile bool Disconnected;

    public void OnPeerConnected(NetPeer peer)
    {
        conn = new LiteNetConnection(peer);
        conn.username = "test1";
        conn.Lenient = true;

        lock (SwapGate) SetClientJoining(typeof(TestJoiningState));
        var state = create(conn);
        lock (SwapGate)
        {
            SetClientJoining(stateType);
            try
            {
                conn.ChangeState(state);
            }
            finally
            {
                SetClientJoining(typeof(TestJoiningState));
            }
        }
    }

    private static void SetClientJoining(Type type)
    {
        try
        {
            MpConnectionState.SetImplementation(ConnectionStateEnum.ClientJoining, type);
        }
        catch (Exception e) when (e.Message.Contains("already has a handler"))
        {
        }
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
    {
        RefusalBytes = info.AdditionalData.AvailableBytes > 0 ? info.AdditionalData.GetRemainingBytes() : null;
        Disconnected = true;
    }

    public void OnNetworkError(IPEndPoint endPoint, SocketError socketError) { }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod method)
    {
        var bytes = reader.GetRemainingBytes();
        // The low six bits of the first byte are the packet id; the high two mark fragments.
        if (bytes.Length > 0)
            lock (received) received.Add((Packets)(bytes[0] & 0x3F));

        try
        {
            conn!.HandleReceiveRaw(new ByteReader(bytes), method == DeliveryMethod.ReliableOrdered);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Exception in OnNetworkReceive: {e}");
        }
    }

    public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType) { }
    public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }
    public void OnConnectionRequest(ConnectionRequest request) { }
}
