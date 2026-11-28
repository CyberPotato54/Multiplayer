using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class UsernamePacketTest
{
    [Test]
    public void ToString_ShowsTheName()
    {
        Assert.That(new ClientUsernamePacket("Alice").ToString(), Does.Contain("Alice"));
    }

    [Test]
    public void Packet_CarriesTheNameOnly()
    {
        Assert.That(Serialize(new ClientUsernamePacket("Alice")), Is.EqualTo(ByteWriter.GetBytes("Alice")));
    }

    [Test]
    public void Packet_ReadsBackTheName()
    {
        var packet = new ClientUsernamePacket();
        packet.Bind(new PacketReader(new ByteReader(ByteWriter.GetBytes("Alice"))));
        Assert.That(packet.username, Is.EqualTo("Alice"));
    }

    private static byte[] Serialize(ClientUsernamePacket packet)
    {
        var writer = new ByteWriter();
        packet.Bind(new PacketWriter(writer));
        return writer.ToArray();
    }
}
