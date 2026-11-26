using System.Linq;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class ByteReaderBoundsTest
{
    private const int Allowed = 1_000_000; // bytes a refused read may allocate on this thread

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(part => part).ToArray();
    private static byte[] Int(int value) => BitConverter.GetBytes(value);

    private static void AssertRefusedWithoutAllocating(Action read)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<ReaderException>(() => read());
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(Allowed));
    }

    [Test]
    public void ReadRaw_MoreThanLeft_ThrowsWithoutAllocating()
    {
        var reader = new ByteReader([1, 2, 3]);
        AssertRefusedWithoutAllocating(() => reader.ReadRaw(0x40000000));
        Assert.That(reader.Position, Is.EqualTo(0));
    }

    [Test]
    public void ReadRaw_NegativeLength_Throws()
    {
        var reader = new ByteReader([1, 2, 3]);
        Assert.Throws<ReaderException>(() => reader.ReadRaw(-1));
    }

    [Test]
    public void ReadRaw_ExactlyWhatIsLeft_Works()
    {
        var reader = new ByteReader([1, 2, 3]);
        Assert.That(reader.ReadRaw(3), Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(reader.ReadRaw(0), Is.Empty);
    }

    [Test]
    public void ReadPrefixedBytes_ClaimingMoreThanLeft_ThrowsWithoutAllocating()
    {
        var reader = new ByteReader(Concat(Int(0x40000000), [1, 2]));
        AssertRefusedWithoutAllocating(() => reader.ReadPrefixedBytes());
    }

    [Test]
    public void ReadPrefixedBytes_RoundTripsAndKeepsTheNullConvention()
    {
        var writer = new ByteWriter();
        writer.WritePrefixedBytes([5, 6, 7]);
        writer.WritePrefixedBytes(null);
        writer.WritePrefixedBytes([]);
        var reader = new ByteReader(writer.ToArray());

        Assert.That(reader.ReadPrefixedBytes(), Is.EqualTo(new byte[] { 5, 6, 7 }));
        Assert.That(reader.ReadPrefixedBytes(), Is.Null);
        Assert.That(reader.ReadPrefixedBytes(), Is.Empty);
        Assert.That(reader.Left, Is.EqualTo(0));
    }

    [Test]
    public void ReadPrefixedBytes_StillHonoursMaxLen()
    {
        var reader = new ByteReader(Concat(Int(4), [1, 2, 3, 4]));
        Assert.Throws<ReaderException>(() => reader.ReadPrefixedBytes(4));
    }

    [Test]
    public void PrefixedArrays_ClaimingMoreThanLeft_ThrowWithoutAllocating()
    {
        var claim = Concat(Int(0x20000000), [1, 2, 3, 4]);
        AssertRefusedWithoutAllocating(() => new ByteReader(claim).ReadPrefixedInts());
        AssertRefusedWithoutAllocating(() => new ByteReader(claim).ReadPrefixedUInts());
        AssertRefusedWithoutAllocating(() => new ByteReader(claim).ReadPrefixedULongs());
        AssertRefusedWithoutAllocating(() => new ByteReader(claim).ReadPrefixedStrings());
        AssertRefusedWithoutAllocating(() => new ByteReader(Concat(Int(-5))).ReadPrefixedUInts());
    }

    [Test]
    public void PrefixedArraysAndStrings_RoundTrip()
    {
        var writer = new ByteWriter();
        writer.WritePrefixedInts([1, -2, 3]);
        writer.WritePrefixedUInts([4u, 5u]);
        writer.WriteString("héllo");
        writer.WriteString(null);
        var reader = new ByteReader(writer.ToArray());

        Assert.That(reader.ReadPrefixedInts(), Is.EqualTo(new[] { 1, -2, 3 }));
        Assert.That(reader.ReadPrefixedUInts(), Is.EqualTo(new[] { 4u, 5u }));
        Assert.That(reader.ReadString(), Is.EqualTo("héllo"));
        Assert.That(reader.ReadStringNullable(), Is.Null);
        Assert.That(reader.Left, Is.EqualTo(0));

        var strings = new ByteReader(Concat(Int(2), Int(1), [65], Int(0)));
        Assert.That(strings.ReadPrefixedStrings(), Is.EqualTo(new[] { "A", "" }));
    }

    [Test]
    public void ReadString_ClaimingMoreThanLeft_Throws()
    {
        var reader = new ByteReader(Concat(Int(100), [65]));
        Assert.Throws<ReaderException>(() => reader.ReadString());
    }

    [Test]
    public void BindBytes_RefusesOverMaxLength()
    {
        var reader = new PacketReader(new ByteReader(Concat(Int(100), new byte[100])));
        var bytes = Array.Empty<byte>();
        Assert.Throws<ReaderException>(() => reader.BindBytes(ref bytes, maxLength: 32));
    }

    [Test]
    public void BindBytes_UnlimitedStillRefusesMoreThanLeftWithoutAllocating()
    {
        AssertRefusedWithoutAllocating(() =>
        {
            var reader = new PacketReader(new ByteReader(Concat(Int(0x40000000), [1, 2, 3])));
            var bytes = Array.Empty<byte>();
            reader.BindBytes(ref bytes, maxLength: -1);
        });
    }

    [Test]
    public void BindBytes_RoundTripsWithinAndWithoutALimit()
    {
        var payload = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        var writer = new ByteWriter();
        var toWrite = payload;
        new PacketWriter(writer).BindBytes(ref toWrite, 100);
        new PacketWriter(writer).BindBytes(ref toWrite, -1);

        var reader = new PacketReader(new ByteReader(writer.ToArray()));
        var first = Array.Empty<byte>();
        var second = Array.Empty<byte>();
        reader.BindBytes(ref first, 100);
        reader.BindBytes(ref second, -1);

        Assert.That(first, Is.EqualTo(payload));
        Assert.That(second, Is.EqualTo(payload));
    }

    [Test]
    public void ListBind_DeclaringMoreItemsThanBytesLeft_ThrowsWithoutAllocating()
    {
        AssertRefusedWithoutAllocating(() =>
        {
            var reader = new PacketReader(new ByteReader(Int(1 << 21)));
            var list = new List<int>();
            reader.Bind(ref list, BinderOf.Int(), maxLength: 1 << 21);
        });
    }

    [Test]
    public void ArrayAndDictionaryBinds_DeclaringMoreItemsThanBytesLeft_ThrowWithoutAllocating()
    {
        AssertRefusedWithoutAllocating(() =>
        {
            var reader = new PacketReader(new ByteReader(Concat(Int(1 << 21), [1, 2, 3, 4])));
            var array = Array.Empty<int>();
            reader.Bind(ref array, BinderOf.Int(), maxLength: -1);
        });
        AssertRefusedWithoutAllocating(() =>
        {
            var reader = new PacketReader(new ByteReader(Concat(Int(1 << 21), [1, 2, 3, 4])));
            var dict = new Dictionary<int, int>();
            reader.Bind(ref dict, BinderOf.Int(), BinderOf.Int(), maxLength: -1);
        });
    }

    [Test]
    public void CollectionBinds_WithANegativeCount_ThrowReaderException()
    {
        var list = new List<int>();
        var array = Array.Empty<int>();
        var dict = new Dictionary<int, int>();
        Assert.Throws<ReaderException>(() => new PacketReader(new ByteReader(Int(-1))).Bind(ref list, BinderOf.Int()));
        Assert.Throws<ReaderException>(() => new PacketReader(new ByteReader(Int(-1))).Bind(ref array, BinderOf.Int()));
        Assert.Throws<ReaderException>(() =>
            new PacketReader(new ByteReader(Int(-1))).Bind(ref dict, BinderOf.Int(), BinderOf.Int()));
    }

    [Test]
    public void SyncOpinion_WithRealTraceHashes_StillRoundTrips()
    {
        var opinion = SyncOpinions.Opinion(30) with { traceHashes = Enumerable.Range(0, 100_000).ToList() };

        var read = new ClientSyncInfoPacket { rawSyncOpinion = SyncOpinions.Raw(opinion) }.SyncOpinion;

        Assert.That(read.traceHashes, Is.EqualTo(opinion.traceHashes));
        Assert.That(read.mapRandomStates.Single().randomStates, Is.EqualTo(new uint[] { 7 }));
    }

    [Test]
    public void TracesPacket_LargerThanTheDefaultLimit_StillRoundTrips()
    {
        var packet = new ClientTracesPacket
        {
            playerId = 3,
            rawTraces = Enumerable.Repeat((byte)7, 200_000).ToArray(),
            rawJittedMethods = Enumerable.Repeat((byte)9, 50_000).ToArray(),
        };
        var writer = new ByteWriter();
        packet.Bind(new PacketWriter(writer));

        var read = default(ClientTracesPacket);
        read.Bind(new PacketReader(new ByteReader(writer.ToArray())));

        Assert.That(read.playerId, Is.EqualTo(3));
        Assert.That(read.rawTraces, Has.Length.EqualTo(200_000));
        Assert.That(read.rawJittedMethods, Has.Length.EqualTo(50_000));
    }
}
