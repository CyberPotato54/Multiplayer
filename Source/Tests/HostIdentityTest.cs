using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class HostIdentityTest
{
    [TearDown]
    public void TearDown() => MultiplayerServer.instance = null;

    [Test]
    public void ConnectionWithoutUsername_IsNotHost_OnStandalone()
    {
        var server = TestServers.Standalone();
        var pending = TestServers.AddUnauthenticated(server);

        Assert.That(server.hostUsername, Is.Null);
        Assert.That(pending.Username, Is.Null);
        Assert.That(pending.IsHost, Is.False);
    }

    [Test]
    public void UnauthenticatedDisconnectDuringJoinPoint_DoesNotAbortIt()
    {
        var server = TestServers.Standalone();
        TestServers.AddPlayingPlayer(server, "alice");
        Assert.That(server.worldData.TryStartJoinPointCreation(true), Is.True);
        var pending = TestServers.AddUnauthenticated(server);

        pending.Disconnect(MpDisconnectReason.BadGamePassword);

        Assert.That(server.worldData.CreatingJoinPoint, Is.True);
    }

    [Test]
    public void HostedServer_HostIsStillRecognised()
    {
        var server = TestServers.Hosted("host");
        var host = TestServers.AddPlayingPlayer(server, "host");
        var guest = TestServers.AddPlayingPlayer(server, "guest");
        var pending = TestServers.AddUnauthenticated(server);

        Assert.That(host.IsHost, Is.True);
        Assert.That(guest.IsHost, Is.False);
        Assert.That(pending.IsHost, Is.False);
    }
}
