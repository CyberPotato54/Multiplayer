using System.Collections.Generic;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class UnauthenticatedTimeoutTest
{
    private const int Limit = PlayerManager.UnauthenticatedTimeoutSeconds * MultiplayerServer.NetTicksPerSecond;

    private List<string> infoLines = new();

    [SetUp]
    public void SetUp() { infoLines = new(); ServerLog.info = infoLines.Add; ServerLog.error = _ => { }; }

    [TearDown]
    public void TearDown() { ServerLog.info = null; ServerLog.error = null; MultiplayerServer.instance = null; }

    [Test]
    public void UnauthenticatedConnection_AtTheLoginWindow_IsDroppedAfter180Seconds()
    {
        var server = TestServers.Standalone();
        var pending = TestServers.AddUnauthenticated(server);
        pending.protocolAccepted = true;

        server.playerManager.DropUnauthenticated(pending.connectedAtNetTimer + Limit - 1);
        Assert.That(server.playerManager.Players, Does.Contain(pending));

        server.playerManager.DropUnauthenticated(pending.connectedAtNetTimer + Limit);
        Assert.That(server.playerManager.Players, Does.Not.Contain(pending));
        Assert.That(infoLines, Does.Contain($"Disconnected {pending.conn}: no login within 180 seconds."));
    }

    [Test]
    public void UnauthenticatedConnection_WithoutProtocol_IsDroppedAfter20Seconds()
    {
        var server = TestServers.Standalone();
        var pending = TestServers.AddUnauthenticated(server);

        server.playerManager.DropUnauthenticated(pending.connectedAtNetTimer + 20 * MultiplayerServer.NetTicksPerSecond);

        Assert.That(server.playerManager.Players, Does.Not.Contain(pending));
        Assert.That(infoLines,
            Does.Contain($"Disconnected {pending.conn}: no login within 20 seconds (no protocol packet)."));
    }

    [Test]
    public void NamedConnectionThatIsNotPlaying_IsKept()
    {
        var server = TestServers.Standalone();
        var joining = server.playerManager.OnConnected(new RecordingConnection("bob"));
        joining.conn.ChangeState(ConnectionStateEnum.ServerLoading);

        server.playerManager.DropUnauthenticated(joining.connectedAtNetTimer + 10 * Limit);

        Assert.That(server.playerManager.Players, Does.Contain(joining));
    }

    [Test]
    public void LoggedInConnection_IsKept()
    {
        var server = TestServers.Standalone();
        var alice = TestServers.AddPlayingPlayer(server, "alice");

        server.playerManager.DropUnauthenticated(alice.connectedAtNetTimer + 10 * Limit);

        Assert.That(server.playerManager.Players, Does.Contain(alice));
    }

    [Test]
    public void HostedServer_KeepsUnauthenticatedConnections()
    {
        var server = TestServers.Hosted("host");
        var pending = TestServers.AddUnauthenticated(server);

        server.playerManager.DropUnauthenticated(pending.connectedAtNetTimer + 10 * Limit);

        Assert.That(server.playerManager.Players, Does.Contain(pending));
    }
}
