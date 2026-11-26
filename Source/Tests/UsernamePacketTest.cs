using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class UsernamePacketTest
{
    [Test]
    public void ToString_HidesThePassword()
    {
        var text = new ClientUsernamePacket("Alice", "MARKER-PW").ToString();

        Assert.That(text, Does.Contain("Alice"));
        Assert.That(text, Does.Not.Contain("MARKER-PW"));
    }

    [Test]
    public void Packet_BytesAreUnchanged()
    {
        Assert.That(Serialize(new ClientUsernamePacket("Alice")), Is.EqualTo(ByteWriter.GetBytes("Alice")));
        Assert.That(Serialize(new ClientUsernamePacket("Alice", "pw")), Is.EqualTo(ByteWriter.GetBytes("Alice", "pw")));
    }

    private static byte[] Serialize(ClientUsernamePacket packet)
    {
        var writer = new ByteWriter();
        packet.Bind(new PacketWriter(writer));
        return writer.ToArray();
    }
}
