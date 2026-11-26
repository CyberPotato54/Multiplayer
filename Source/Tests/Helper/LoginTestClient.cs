using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

public sealed record LoginClientOptions(string Username, string? Password, bool StopAfterUsernameOk = false);

/// A joining client that sends a chosen password field. It derives from TestJoiningState because the connection
/// states keep one process-wide handler table per state enum, so a second unrelated ClientJoining class cannot register.
[PacketHandlerClass]
public sealed class LoginJoiningState : TestJoiningState
{
    private readonly LoginClientOptions options;

    public LoginJoiningState(ConnectionBase connection, LoginClientOptions options) : base(connection)
    {
        this.options = options;
    }

    public volatile bool HasPasswordAsked, UsernameOk, GotWorldData;
    public volatile LoginMode ModeAsked;
    public volatile bool UnsafeAllowed;

    protected override async Task RunState()
    {
        connection.Send(ClientProtocolPacket.Current());
        var protocolOk = await TypedPacket<ServerProtocolOkPacket>();
        HasPasswordAsked = protocolOk.hasPassword;
        ModeAsked = protocolOk.loginMode;
        UnsafeAllowed = protocolOk.allowUnsafeActions;

        connection.Send(new ClientUsernamePacket(options.Username, options.Password));

        var p = await Packet(Packets.Server_UsernameOk);
        p.Seek(p.Length);
        UsernameOk = true;

        if (options.StopAfterUsernameOk)
        {
            await new TaskCompletionSource().Task;
            return;
        }

        connection.Send(new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest, defInfos = []
        });

        await TypedPacket<ServerJoinDataPacket>();

        connection.Send(Packets.Client_WorldRequest);
        p = await Packet(Packets.Server_WorldDataStart);
        p.Seek(p.Length);
        p = await Packet(Packets.Server_WorldData).Fragmented();
        p.Seek(p.Length);
        GotWorldData = true;

        await new TaskCompletionSource().Task;
    }
}

public sealed class LoginNetListener(LoginClientOptions options) : INetEventListener
{
    private byte[]? refusalBytes;
    private volatile bool disconnected;
    private volatile LoginJoiningState? state;
    private ConnectionBase? conn;

    public LoginJoiningState? State => state;
    public byte[]? RefusalBytes => Volatile.Read(ref refusalBytes);
    public bool Disconnected => disconnected;

    public void OnPeerConnected(NetPeer peer)
    {
        conn = new LiteNetConnection(peer);
        conn.username = options.Username;
        conn.Lenient = true; // the server sends the player list and more once the client stays connected

        lock (SwapGate) SetClientJoining(typeof(TestJoiningState));

        var joining = new LoginJoiningState(conn, options);
        state = joining;
        // ChangeState(MpConnectionState) finds the enum by the exact type in the process-wide table, so the table
        // holds LoginJoiningState for this call and TestJoiningState again afterwards (CreateState of other tests
        // builds that type with a connection alone). LoginJoiningState declares no handlers, so registering it
        // adds none, and the keep-alive handler of TestJoiningState serves it through the cast.
        lock (SwapGate)
        {
            SetClientJoining(typeof(LoginJoiningState));
            try
            {
                conn.ChangeState(joining);
            }
            finally
            {
                SetClientJoining(typeof(TestJoiningState));
            }
        }
    }

    private static readonly object SwapGate = new();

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
        Volatile.Write(ref refusalBytes, info.AdditionalData.AvailableBytes > 0 ? info.AdditionalData.GetRemainingBytes() : null);
        disconnected = true;
    }

    public void OnNetworkError(IPEndPoint endPoint, SocketError socketError)
    {
    }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod method)
    {
        try
        {
            var data = reader.GetRemainingBytes();
            conn!.HandleReceiveRaw(new ByteReader(data), method == DeliveryMethod.ReliableOrdered);
        }
        catch (Exception e)
        {
            ServerLog.Error($"Exception in OnNetworkReceive: {e}");
        }
    }

    public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
    {
    }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
    {
    }

    public void OnConnectionRequest(ConnectionRequest request)
    {
    }
}

public static class LoginTestClient
{
    public static LoginNetListener Connect(int port, LoginClientOptions options, List<Action> teardown)
    {
        var listener = new LoginNetListener(options);
        var client = new NetManager(listener);
        client.Start();
        client.Connect("127.0.0.1", port, "");
        teardown.Add(() => client.Stop());

        new Thread(() =>
        {
            while (client.IsRunning)
            {
                client.PollEvents();
                Thread.Sleep(20);
            }
        }) { IsBackground = true }.Start();

        return listener;
    }
}
