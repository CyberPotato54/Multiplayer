using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class SetFactionTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    [Test]
    public void NonHost_CannotMoveAnotherPlayer()
    {
        var (_, host, guest, other) = MakeServerWithPlayers();

        Send(guest, new ClientSetFactionPacket(other.id, 2));

        Assert.That(other.FactionId, Is.EqualTo(0));
        Assert.That(host.FactionId, Is.EqualTo(0));
    }

    [Test]
    public void NonHost_CanMoveThemself()
    {
        var (_, _, guest, other) = MakeServerWithPlayers();

        Send(guest, new ClientSetFactionPacket(guest.id, 2));

        Assert.That(guest.FactionId, Is.EqualTo(2));
        Assert.That(other.FactionId, Is.EqualTo(0));
    }

    [Test]
    public void Host_CanMoveAnotherPlayer()
    {
        var (_, host, guest, _) = MakeServerWithPlayers();

        Send(host, new ClientSetFactionPacket(guest.id, 2));

        Assert.That(guest.FactionId, Is.EqualTo(2));
    }

    private static void Send(ServerPlayer sender, ClientSetFactionPacket packet) =>
        ((ServerPlayingState)sender.conn.StateObj!).HandleSetFaction(packet);

    private static (MultiplayerServer, ServerPlayer host, ServerPlayer guest, ServerPlayer other) MakeServerWithPlayers()
    {
        var server = TestServers.Hosted("host");

        return (server, TestServers.AddPlayingPlayer(server, "host"), TestServers.AddPlayingPlayer(server, "guest"),
            TestServers.AddPlayingPlayer(server, "other"));
    }
}
