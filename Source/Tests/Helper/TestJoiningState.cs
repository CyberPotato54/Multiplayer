using System.Collections.Concurrent;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

public class TestJoiningState : AsyncConnectionState
{
    public TestJoiningState(ConnectionBase connection) : base(connection)
    {
    }

    [TypedPacketHandler]
    public void HandleKeepAlive(ServerKeepAlivePacket packet) { }

    private const string RwVersion = GameLine.Name + ".0";

    private readonly ConcurrentQueue<Packets> received = new();

    /// True after a Server_LoginResult whose signature checked.
    public volatile bool Proved;

    /// The proved exchange's key to save, as the game's saved login keeps it. Null before a proved result.
    public volatile SavedKey? KeyToSave;

    /// The id of every packet and fragment the server sent this state, in arrival order, whether it reads it or not.
    public Packets[] Received => received.ToArray();

    public override PacketHandlerInfo? GetPacketHandler(Packets packet)
    {
        received.Enqueue(packet);
        return base.GetPacketHandler(packet);
    }

    /// <summary>
    /// The login after Server_ProtocolOk: the bare Client_Username on a server without a password, else the start, the
    /// proof for the challenge and the check of Server_LoginResult. False when the server refused the login before a
    /// result, or the result did not check (the connection is closed then). With SkipResultCheck the state goes on
    /// right after the proof.
    /// </summary>
    protected async Task<bool> LogIn(LoginClientOptions options, ServerProtocolOkPacket ok)
    {
        if (!ok.hasPassword)
        {
            connection.Send(new ClientUsernamePacket(options.Username));
            return true;
        }

        var exchange = TestLogin.Exchange(options.Username, options.Intent, ok.loginMode, options.Password,
            options.NewPassword, options.DeviceKey, options.Saved, options.Protocol);
        connection.Send(exchange.Start);
        if (await TypedPacketOrNull<ServerLoginChallengePacket>() is not { } challenge) return false;
        if (exchange.Answer(challenge) is not { } proof)
        {
            connection.Close(MpDisconnectReason.Generic);
            return false;
        }

        connection.Send(proof);
        if (options.SkipResultCheck) return true;

        if (await TypedPacketOrNull<ServerLoginResultPacket>() is not { } result) return false;
        if (!exchange.CheckResult(result))
        {
            connection.Close(MpDisconnectReason.Generic);
            return false;
        }

        Proved = exchange.Proved;
        KeyToSave = exchange.KeyToSave;
        return true;
    }

    protected override async Task RunState()
    {
        connection.Send(ClientProtocolPacket.Current());
        var ok = await TypedPacket<ServerProtocolOkPacket>();

        if (!await LogIn(new LoginClientOptions(connection.username!, null), ok)) return;
        await TypedPacket<ServerInitDataRequestPacket>();

        connection.Send(new ClientInitDataPacket
        {
            rwVersion = RwVersion,
            debugOnlySyncCmds = [],
            hostOnlySyncCmds = [],
            modCtorRoundMode = RoundModeEnum.ToNearest,
            staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = [],
            rawMods = ClientInitDataPacket.ModData.ListBinder.Serialize([])
        });

        var p = await Packet(Packets.Server_UsernameOk);
        p.Seek(p.Length); // Pretend to read to avoid an error about not fully reading a packet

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

        connection.Close(MpDisconnectReason.Generic);
        connection.ChangeState(ConnectionStateEnum.Disconnected);
    }
}
