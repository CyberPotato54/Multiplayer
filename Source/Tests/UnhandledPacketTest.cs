using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// A packet with no handler in the connection's state. On a standalone server, a connection that has not passed the
// password is closed by the first one, and a logged-in player's unhandled unreliable packets are logged a few times only.
[TestFixture]
public class UnhandledPacketTest
{
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        errors = new List<string>();
        ServerLog.info = _ => { };
        ServerLog.error = errors.Add;
    }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    private static ByteReader Cursor() => new([(byte)Packets.Client_Cursor]);

    [Test]
    public void UnauthenticatedConnection_OnAStandaloneServer_IsClosedByAnUnreliableUnhandledPacket()
    {
        var server = TestServers.Standalone();
        var stranger = TestServers.AddUnauthenticated(server);
        stranger.conn.ChangeState(ConnectionStateEnum.ServerJoining);

        stranger.HandleReceive(Cursor(), reliable: false);

        Assert.That(stranger.conn.State, Is.EqualTo(ConnectionStateEnum.Disconnected));
        Assert.That(server.playerManager.Players, Does.Not.Contain(stranger));
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Not.Contain(" at ")); // one short line, no stack trace
    }

    [Test]
    public void LoggedInPlayer_OnAStandaloneServer_StaysAndIsLoggedAtMostFiveTimes()
    {
        var server = TestServers.Standalone();
        var bob = server.playerManager.OnConnected(new RecordingConnection("bob")); // past the password
        bob.conn.ChangeState(ConnectionStateEnum.ServerJoining);

        for (var i = 0; i < 10; i++)
            bob.HandleReceive(Cursor(), reliable: false);

        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerJoining));
        Assert.That(errors.Count(e => e.StartsWith("No handler for packet")), Is.EqualTo(5));
    }

    private class ClientSideConnection : ConnectionBase
    {
        protected override void SendRaw(byte[] raw, bool reliable) { }
        protected override void OnClose(ServerDisconnectPacket? goodbye) { }
    }

    [Test]
    public void ClientSideConnection_IsNotClosedByAnUnreliableUnhandledPacket()
    {
        TestServers.Standalone(); // a standalone server instance in the same process must not matter
        var conn = new ClientSideConnection(); // no serverPlayer and no username, as on a client

        Assert.DoesNotThrow(() => conn.HandleReceiveRaw(Cursor(), reliable: false));
        Assert.That(errors, Has.Count.EqualTo(1));
    }

    [Test]
    public void HostedServer_KeepsAnUnauthenticatedConnectionAndLogsEveryUnhandledPacket()
    {
        var server = TestServers.Hosted("host");
        var stranger = TestServers.AddUnauthenticated(server);
        stranger.conn.ChangeState(ConnectionStateEnum.ServerJoining);

        for (var i = 0; i < 10; i++)
            stranger.HandleReceive(Cursor(), reliable: false);

        Assert.That(stranger.conn.State, Is.EqualTo(ConnectionStateEnum.ServerJoining));
        Assert.That(errors.Count(e => e.StartsWith("No handler for packet")), Is.EqualTo(10));
    }
}
