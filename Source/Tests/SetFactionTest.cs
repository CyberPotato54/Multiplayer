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

    [Test]
    public void Hosted_ANegativeId_IsRefused()
    {
        var (_, host, guest, other) = MakeServerWithPlayers();
        var before = ((RecordingConnection)other.conn).SentPackets.Count(p => p == Packets.Server_SetFaction);

        Send(guest, new ClientSetFactionPacket(guest.id, -1));

        Assert.That(guest.FactionId, Is.EqualTo(0));
        Assert.That(((RecordingConnection)other.conn).SentPackets.Count(p => p == Packets.Server_SetFaction), Is.EqualTo(before));
        Assert.That(((RecordingConnection)host.conn).SentPackets, Does.Not.Contain(Packets.Server_SetFaction));
    }

    [Test]
    public void Hosted_AnyLargeId_IsStillAllowed()
    {
        var (_, _, guest, _) = MakeServerWithPlayers();

        Send(guest, new ClientSetFactionPacket(guest.id, 2_000_000_000));

        Assert.That(guest.FactionId, Is.EqualTo(2_000_000_000));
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
