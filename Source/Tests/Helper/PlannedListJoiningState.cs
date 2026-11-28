using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// A joiner on a server with a planned mod list: it sends its protocol and name, reads the planned list, answers it
/// with Report, then joins as PinnedJoiningState does when ExpectJoin is set. It derives from TestJoiningState because
/// the connection states keep one process-wide handler table per state enum.
public class PlannedListJoiningState(ConnectionBase connection) : TestJoiningState(connection)
{
    public static volatile int Protocol;
    public static volatile string? Reached;
    public static volatile string[]? ReceivedIds;
    public static volatile bool AskIds;
    public static volatile bool Verified;
    public static volatile bool ListVerified;
    public static volatile bool ExpectJoin;
    public static volatile ReportedModCopy[] Report = [];
    public static volatile KeyedDefInfo[] DefInfos = [];
    public static volatile string? Password;
    // The login name; null sends the connection's name.
    public static volatile string? Name;
    // What the client does with the planned list: "ids" answers it, "none" never answers, "joinData" sends
    // Client_JoinData instead.
    public static volatile string Reply = "ids";
    // True after a Server_LoginResult whose signature checked.
    public static volatile bool LoginProved;

    public static void Reset()
    {
        LoginProved = false;
        Protocol = MpVersion.Protocol;
        Reached = null;
        ReceivedIds = null;
        AskIds = false;
        Verified = false;
        ListVerified = false;
        ExpectJoin = true;
        Report = [];
        DefInfos = [];
        Password = null;
        Name = null;
        Reply = "ids";
    }

    protected override async Task RunState()
    {
        connection.Send(new ClientProtocolPacket(Protocol));
        var ok = await TypedPacket<ServerProtocolOkPacket>();

        if (!await LogIn(new LoginClientOptions(Name ?? connection.username!, Password), ok)) return;
        LoginProved = Proved;

        var planned = await TypedPacket<ServerPlannedModListPacket>();
        AskIds = planned.askIds;
        Verified = planned.verified;
        ReceivedIds = planned.mods.Select(m => m.packageId).ToArray();
        if (Reply == "joinData")
            connection.Send(new ClientJoinDataPacket
            {
                modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
                defInfos = DefInfos
            });
        else if (Reply == "ids")
            connection.SendFragmented(new ClientPlannedModIdsPacket { copies = Report }.Serialize());
        Reached = "planned";
        if (Reply != "ids") await new TaskCompletionSource().Task;

        if (!ExpectJoin) return;

        var p = await Packet(Packets.Server_UsernameOk);
        p.Seek(p.Length);
        Reached = "usernameOk";

        connection.Send(new ClientJoinDataPacket
        {
            modCtorRoundMode = RoundModeEnum.ToNearest, staticCtorRoundMode = RoundModeEnum.ToNearest,
            defInfos = DefInfos
        });

        var joinData = await TypedPacket<ServerJoinDataPacket>();
        ListVerified = joinData.listVerified;
        Reached = "joinData";

        connection.Send(Packets.Client_WorldRequest);
        p = await Packet(Packets.Server_WorldDataStart);
        p.Seek(p.Length);
        p = await Packet(Packets.Server_WorldData).Fragmented();
        p.Seek(p.Length);
        Reached = "worldData";

        await new TaskCompletionSource().Task;
    }
}
