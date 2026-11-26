using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Item 4 part 1: the quit request reason, its timing cause and the server's answer packet.
[TestFixture]
public class QuitSavePacketTest
{
    [Test]
    public void QuitReason_HasItsOwnNumber()
    {
        Assert.That((byte)JoinPointRequestReason.Quit, Is.EqualTo(3));
        Assert.That((byte)JoinPointRequestReason.Save, Is.EqualTo(1));
        Assert.That((byte)JoinPointRequestReason.WorldTravel, Is.EqualTo(2));
    }

    [Test]
    public void QuitReason_RoundTripsInTheAutosavingPacket()
    {
        var bytes = new ClientAutosavingPacket(JoinPointRequestReason.Quit).Serialize().data;
        var packet = new ClientAutosavingPacket();
        packet.Bind(new PacketReader(new ByteReader(bytes)));

        Assert.That(packet.reason, Is.EqualTo(JoinPointRequestReason.Quit));
    }

    [Test]
    public void QuitReason_HasItsOwnTimingCause()
    {
        Assert.That(JoinPointCauses.Of(JoinPointRequestReason.Quit), Is.EqualTo("quit save"));
        Assert.That(JoinPointCauses.QuitSave, Is.EqualTo("quit save"));
        Assert.That(JoinPointCauses.Of(JoinPointRequestReason.Save), Is.EqualTo("save request"));
    }

    [TestCase(QuitSaveAnswer.Started, 0, "")]
    [TestCase(QuitSaveAnswer.Joined, 0, "")]
    [TestCase(QuitSaveAnswer.NotNeeded, 0, "The server keeps every order.")]
    [TestCase(QuitSaveAnswer.Refused, 0, "already saving")]
    [TestCase(QuitSaveAnswer.Stored, 123456, "")]
    [TestCase(QuitSaveAnswer.Failed, 0, "the join point was not written")]
    public void ServerQuitSavePacket_RoundTrips(QuitSaveAnswer answer, int tick, string text)
    {
        var serialized = new ServerQuitSavePacket(answer, tick, text).Serialize();
        Assert.That(serialized.id, Is.EqualTo(Packets.Server_QuitSave));

        var packet = new ServerQuitSavePacket();
        packet.Bind(new PacketReader(new ByteReader(serialized.data)));

        Assert.That(packet.answer, Is.EqualTo(answer));
        Assert.That(packet.tick, Is.EqualTo(tick));
        Assert.That(packet.text, Is.EqualTo(text));
    }

    [Test]
    public void ServerQuitSavePacket_IsAServerPacket_AfterRequestRejoin()
    {
        Assert.That(Packets.Server_QuitSave, Is.EqualTo(Packets.Server_RequestRejoin + 1));
    }
}
