using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// The join point request reasons as bytes on the wire and as causes in the timing lines. Created is the request of a
/// new colony (A234, OD2-SAVE-1).
/// </summary>
[TestFixture]
public class JoinPointReasonTest
{
    // The bytes on the wire: an old byte never changes meaning.
    [TestCase(JoinPointRequestReason.Save, 1)]
    [TestCase(JoinPointRequestReason.WorldTravel, 2)]
    [TestCase(JoinPointRequestReason.Quit, 3)]
    [TestCase(JoinPointRequestReason.Created, 4)]
    public void Reasons_KeepTheirBytes(JoinPointRequestReason reason, int value) =>
        Assert.That((byte)reason, Is.EqualTo((byte)value));

    [Test]
    public void Created_IsNamedInTheTimingLines() =>
        Assert.That(JoinPointCauses.Of(JoinPointRequestReason.Created), Is.EqualTo("colony created")
            .And.EqualTo(JoinPointCauses.Created));

    [Test]
    public void ACreatedPacket_RoundTripsAsByteFour()
    {
        // The same writer and reader PacketTest uses for its byte checks (WriteProtocolOk, ReadProtocolOk).
        var original = new ClientAutosavingPacket(JoinPointRequestReason.Created);
        var writer = new ByteWriter();
        original.Bind(new PacketWriter(writer));
        var bytes = writer.ToArray();

        var read = new ClientAutosavingPacket();
        read.Bind(new PacketReader(new ByteReader(bytes)));

        Assert.That(bytes, Is.EqualTo(new byte[] { 4 }));
        Assert.That(read.reason, Is.EqualTo(JoinPointRequestReason.Created));
    }
}
