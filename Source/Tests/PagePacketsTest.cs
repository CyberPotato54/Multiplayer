using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;

namespace Tests;

[TestFixture]
public class PagePacketsTest
{
    private static PageRow Row(string a, string b = "", string c = "", string d = "", string e = "", string f = "") =>
        new(a, b, c, d, e, f);

    // PacketTest.RoundtripPackets includes these, so SnapshotBinaryRepresentation pins their bytes.
    internal static IEnumerable<IPacket> PagePackets()
    {
        yield return new ClientPageRequestPacket((byte)PageKind.Board);
        yield return new ClientPageRequestPacket((byte)PageKind.Summary);
        yield return new ServerPagePacket((byte)PageKind.Board, []);
        yield return new ServerPagePacket((byte)PageKind.Chronicle,
            [Row("2 days ago", "ann"), Row("1 hour ago", "ben", "needs wood", "x", "y", "z")]);
    }

    [Test]
    public void TheNewIdsAreAppendedAfterTheLoginPackets()
    {
        Assert.That((int)Packets.Server_LoginResult, Is.EqualTo(58));
        Assert.That((int)Packets.Client_PageRequest, Is.EqualTo(59));
        Assert.That((int)Packets.Server_Page, Is.EqualTo(60));
        Assert.That((int)Packets.Count, Is.EqualTo(61));
        Assert.That((int)Packets.Count, Is.LessThan((int)Packets.Max));
    }

    [Test]
    public void TheProtocolIsTheReleasePrepNumber()
    {
        Assert.That(MpVersion.Protocol, Is.EqualTo(GameLine.ProtocolOffset + 5711));
    }

    [Test]
    public void PageKinds_HaveTheirWireNumbers()
    {
        Assert.That((byte)PageKind.Board, Is.EqualTo(1));
        Assert.That((byte)PageKind.Chronicle, Is.EqualTo(2));
        Assert.That((byte)PageKind.Summary, Is.EqualTo(3));
    }

    [TestCaseSource(nameof(PagePackets))]
    public void RoundTrips(IPacket original)
    {
        var binder = PacketTest.RuntimeBinderOf(original);
        var back = binder.Deserialize(binder.Serialize(original));

        back.Should().BeEquivalentTo(original, opts => opts.PreferringRuntimeMemberTypes());
    }

    [Test]
    public void ARowWithUnsetFields_IsWrittenWithEmptyTexts()
    {
        var binder = PacketTest.RuntimeBinderOf(typeof(ServerPagePacket));
        var back = (ServerPagePacket)binder.Deserialize(binder.Serialize(new ServerPagePacket { kind = 2, rows = [default] }));

        Assert.That(back.rows, Has.Length.EqualTo(1));
        Assert.That(new[] { back.rows[0].f0, back.rows[0].f1, back.rows[0].f2, back.rows[0].f3, back.rows[0].f4, back.rows[0].f5 },
            Is.All.EqualTo(""));

        var none = (ServerPagePacket)binder.Deserialize(binder.Serialize(new ServerPagePacket { kind = 1 }));
        Assert.That(none.rows, Is.Empty);
    }

    [Test]
    public void SixtyFourRowsAndAFieldOf120Bytes_AreAccepted()
    {
        var rows = Enumerable.Range(0, ServerPagePacket.MaxRows)
            .Select(_ => Row(new string('a', 120), "", "", "", "", new string('b', 120))).ToArray();
        var binder = PacketTest.RuntimeBinderOf(typeof(ServerPagePacket));

        var back = (ServerPagePacket)binder.Deserialize(binder.Serialize(new ServerPagePacket((byte)PageKind.Board, rows)));

        back.rows.Should().HaveCount(64);
        back.rows[63].f5.Should().HaveLength(120);
    }

    [Test]
    public void SixtyFiveRows_AreRefusedByTheWriterAndTheReader()
    {
        var rows = Enumerable.Range(0, ServerPagePacket.MaxRows + 1).Select(_ => Row("a")).ToArray();

        Refused(new ServerPagePacket((byte)PageKind.Board, rows));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void AFieldOf121Bytes_IsRefusedByTheWriterAndTheReader(int field)
    {
        var fields = new string[6];
        Array.Fill(fields, "");
        fields[field] = new string('a', PageRow.MaxFieldBytes + 1);

        Refused(new ServerPagePacket((byte)PageKind.Board,
            [Row(fields[0], fields[1], fields[2], fields[3], fields[4], fields[5])]));
    }

    private static void Refused(ServerPagePacket packet)
    {
        var strict = packet;
        Assert.Throws<WriterException>(() => strict.Serialize());

        var bytes = new ByteWriter();
        var lenient = packet;
        lenient.Bind(new Tests.Fuzz.LenientPacketWriter(bytes));
        var binder = PacketTest.RuntimeBinderOf(typeof(ServerPagePacket));
        Assert.Throws<ReaderException>(() => binder.Deserialize(bytes.ToArray()));
    }

    [Test]
    public void BothPacketsAreUnfragmentedAndKeepTheirIds()
    {
        Assert.That(PacketTypeInfo<ClientPageRequestPacket>.AllowFragmented, Is.False);
        Assert.That(PacketTypeInfo<ServerPagePacket>.AllowFragmented, Is.False);
        Assert.That(PacketTypeInfo<ClientPageRequestPacket>.Id, Is.EqualTo(Packets.Client_PageRequest));
        Assert.That(PacketTypeInfo<ServerPagePacket>.Id, Is.EqualTo(Packets.Server_Page));
    }

    [Test]
    public void AFullPage_FitsInOnePacket()
    {
        var full = new string('a', 120);
        var rows = Enumerable.Range(0, ServerPagePacket.MaxRows).Select(_ => Row(full, full, full, full, full, full)).ToArray();

        // 64 rows of six 124-byte fields is about 48 KB.
        Assert.That(new ServerPagePacket((byte)PageKind.Board, rows).Serialize().data.Length, Is.LessThan(64 * 1024));
    }

    // ---- Clip ----

    [Test]
    public void Clip_KeepsAShortTextAndEmptiesNull()
    {
        Assert.That(PageRow.Clip(null), Is.EqualTo(""));
        Assert.That(PageRow.Clip("ann"), Is.EqualTo("ann"));
        Assert.That(PageRow.Clip(new string('a', 120)), Has.Length.EqualTo(120));
    }

    [Test]
    public void Clip_CutsToTheByteLimit()
    {
        Assert.That(PageRow.Clip(new string('a', 500)), Has.Length.EqualTo(120));
        // 3-byte characters: 40 fit in 120 bytes.
        var clipped = PageRow.Clip(new string('€', 100));
        Assert.That(clipped, Has.Length.EqualTo(40));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount(clipped), Is.EqualTo(120));
    }

    [Test]
    public void Clip_NeverSplitsASurrogatePair()
    {
        // 119 one-byte characters, then a 4-byte pair that does not fit: the pair goes whole or not at all.
        var text = new string('a', 119) + "\U0001F600" + "tail";

        Assert.That(PageRow.Clip(text), Is.EqualTo(new string('a', 119)));
        Assert.That(PageRow.Clip(new string('a', 116) + "\U0001F600" + "tail"),
            Is.EqualTo(new string('a', 116) + "\U0001F600"));
    }

    [Test]
    public void AClippedRowSerializesForAnyInput()
    {
        var wide = new string('é', 300);
        var row = Row(wide, null!, "x", wide, "", wide).Clipped();
        var binder = PacketTest.RuntimeBinderOf(typeof(ServerPagePacket));

        Assert.DoesNotThrow(() => binder.Deserialize(binder.Serialize(new ServerPagePacket((byte)PageKind.Board, [row]))));
    }
}
