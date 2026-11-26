using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class ProtocolRefusalTest
{
    private const string Hint = "Ask the server owner for the group's mod build.";
    private List<string> info = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static (ServerPlayer Player, CapturingConnection Conn) Refuse(MultiplayerServer server,
        List<ServerEvent>? raised = null)
    {
        if (raised != null) server.events.Raised += raised.Add;
        var conn = new CapturingConnection(null!);
        var player = server.playerManager.OnConnected(conn);
        player.conn.ChangeState(ConnectionStateEnum.ServerJoining);
        var p = new ClientProtocolPacket(50).Serialize();
        player.HandleReceive(new ByteReader([(byte)p.id, .. p.data]), reliable: true);
        return (player, conn);
    }

    [Test]
    public void Hosted_SendsTodaysBytes_AndLogsNothingNew()
    {
        var server = TestServers.Hosted("host");
        OpsToml.Apply(server, "[onboarding]\nbuildHint = \"" + Hint + "\"\n");
        var (_, conn) = Refuse(server);

        Assert.That(conn.CloseReason, Is.EqualTo(MpDisconnectReason.Protocol));
        Assert.That(conn.Goodbye!.Value.data, Is.EqualTo(ByteWriter.GetBytes(MpVersion.Version, MpVersion.Protocol)));
        Assert.That(info.Any(l => l.StartsWith("Refused ")), Is.False);
    }

    [Test]
    public void Standalone_NoHint_SendsTodaysBytes_AndLogsL322()
    {
        var server = TestServers.Standalone();
        var (player, conn) = Refuse(server);

        Assert.That(conn.CloseReason, Is.EqualTo(MpDisconnectReason.Protocol));
        Assert.That(conn.Goodbye!.Value.data, Is.EqualTo(ByteWriter.GetBytes(MpVersion.Version, MpVersion.Protocol)));
        Assert.That(info, Does.Contain($"Refused {player.conn}: client protocol 50, this server uses {MpVersion.Protocol}."));
    }

    [Test]
    public void Standalone_WithHint_AppendsIt()
    {
        var server = TestServers.Standalone();
        OpsToml.Apply(server, "[onboarding]\nbuildHint = \"" + Hint + "\"\n");
        var (_, conn) = Refuse(server);

        var reader = new ByteReader(conn.Goodbye!.Value.data);
        Assert.That(reader.ReadString(), Is.EqualTo($"{MpVersion.Version}; {Hint}"));
        Assert.That(reader.ReadInt32(), Is.EqualTo(MpVersion.Protocol));
    }

    [Test]
    public void NoEventIsRaised()
    {
        var server = TestServers.Standalone();
        var raised = new List<ServerEvent>();
        var (_, conn) = Refuse(server, raised);

        Assert.That(conn.CloseReason, Is.EqualTo(MpDisconnectReason.Protocol));
        Assert.That(raised, Is.Empty);
    }

    [Test]
    public void ProtocolRefusalVersion_IsPure()
    {
        Assert.That(ServerJoiningState.ProtocolRefusalVersion(false, "x"), Is.EqualTo(MpVersion.Version));
        Assert.That(ServerJoiningState.ProtocolRefusalVersion(true, ""), Is.EqualTo(MpVersion.Version));
        Assert.That(ServerJoiningState.ProtocolRefusalVersion(true, "x"), Is.EqualTo($"{MpVersion.Version}; x"));
    }
}
