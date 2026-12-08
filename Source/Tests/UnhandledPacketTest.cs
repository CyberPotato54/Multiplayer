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

    // A cursor packet as a client sends it: the id byte, then the serialized payload (map 1, an icon, a position).
    private static ByteReader RealCursor()
    {
        var packet = new ClientCursorPacket(1) { map = 1, icon = 1, x = 5, z = 6 }.Serialize();
        return new ByteReader([(byte)Packets.Client_Cursor, ..packet.data]);
    }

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

    // Rig round 4 (cd-rejoin) logged "No handler for packet Client_Cursor in state ServerLoading" about 0.2 s before a join
    // point completed, around a rejoin: the rejoin request moves the server to ServerLoading and the client's cursor
    // packets (every 50 ms, unreliable, so not ordered with the reliable request) can still arrive.
    // A joiner stays in ServerLoading while a join point is being created, which these tests start.
    private static ServerPlayer LoadingJoiner(MultiplayerServer server)
    {
        var issuer = server.playerManager.OnConnected(new RecordingConnection("issuer"));
        issuer.conn.ChangeState(ConnectionStateEnum.ServerPlaying);
        Assert.That(server.worldData.TryStartJoinPointCreation(true, issuer), Is.True);

        var bob = server.playerManager.OnConnected(new RecordingConnection("bob"));
        bob.conn.ChangeState(ConnectionStateEnum.ServerLoading);
        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerLoading));
        return bob;
    }

    [Test]
    public void CursorPacket_InTheLoadingState_IsDroppedWithoutALogLine_AndNothingIsRelayed()
    {
        var server = TestServers.Standalone();
        var bob = LoadingJoiner(server);
        var watcher = new RecordingConnection("watcher");
        var other = new ServerPlayer(2, watcher);
        watcher.serverPlayer = other;
        watcher.ChangeState(ConnectionStateEnum.ServerPlaying);
        server.playerManager.Players.Add(other);

        for (var i = 0; i < 20; i++)
            bob.HandleReceive(RealCursor(), reliable: false);

        Assert.That(errors, Is.Empty, "no 'No handler' line and no 'Packet was not fully consumed' line");
        Assert.That(bob.conn.State, Is.EqualTo(ConnectionStateEnum.ServerLoading));
        Assert.That(watcher.SentPackets, Does.Not.Contain(Packets.Server_Cursor));
    }

    [Test]
    public void OtherUnhandledPackets_InTheLoadingState_AreStillLogged()
    {
        var server = TestServers.Standalone();
        var bob = LoadingJoiner(server);

        bob.HandleReceive(new ByteReader([(byte)Packets.Client_WorldReady]), reliable: false);

        Assert.That(errors, Is.EqualTo(new[] { "No handler for packet Client_WorldReady in state ServerLoading" }));
    }
}
