using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests.Fuzz;

/// One datagram as the network layer hands it to ServerPlayer.HandleReceive: the header byte (packet id in the low six
/// bits, fragment state in the high two) followed by the payload, and whether it came on the reliable channel.
public readonly record struct Datagram(byte[] Raw, bool Reliable)
{
    public Packets Id => Raw.Length == 0 ? Packets.Count : (Packets)(Raw[0] & 0x3F);
    public int FragState => Raw.Length == 0 ? 0 : Raw[0] & 0xC0;

    public override string ToString() =>
        Raw.Length == 0 ? $"empty datagram, reliable={Reliable}" :
        $"packet {(int)Id} ({Id}), frag 0x{FragState:x2}, reliable={Reliable}, {Raw.Length} bytes";
}

/// A server-side connection that counts what the server sends through it. It keeps no per-packet history unless
/// Capture is set, so a long run does not grow.
public class FuzzConnection : ConnectionBase
{
    public long BytesSent;
    public long PacketsSent;
    public bool Closed;
    public MpDisconnectReason? CloseReason;

    /// Bytes of Server_WorldData datagrams (the whole world for a joiner) and the number of such sends started.
    public long WorldBytesSent;
    public int WorldSends;

    /// When set, every raw datagram sent is appended (the harness sets it on the honest players, per input).
    public List<byte[]>? Capture;

    public FuzzConnection(string? username)
    {
        this.username = username;
    }

    public override int Latency { get => 0; set { } }

    protected override void SendRaw(byte[] raw, bool reliable)
    {
        BytesSent += raw.Length;
        PacketsSent++;
        if (raw.Length > 0 && (Packets)(raw[0] & 0x3F) == Packets.Server_WorldData)
        {
            WorldBytesSent += raw.Length;
            // A send is one unfragmented packet, or fragments from the first to the one marked as the end.
            var frag = raw[0] & 0xC0;
            if (!inWorldSend) WorldSends++;
            inWorldSend = frag == 0x40;
        }

        Capture?.Add(raw);
    }

    private bool inWorldSend;

    protected override void OnClose(ServerDisconnectPacket? goodbye)
    {
        Closed = true;
        CloseReason = goodbye?.reason;
    }

    public override string ToString() => $"FuzzConnection ({username ?? "no username"})";
}

/// Splits a payload into the datagrams ConnectionBase.SendFragmented puts on the wire, using that same method.
public class Fragmenter : ConnectionBase
{
    private readonly List<byte[]> sent = new();

    protected override void SendRaw(byte[] raw, bool reliable) => sent.Add(raw);
    protected override void OnClose(ServerDisconnectPacket? goodbye) { }

    public List<byte[]> Split(Packets id, byte[] payload)
    {
        sent.Clear();
        SendFragmented(id, payload);
        return sent.ToList();
    }
}

/// The packet structs' own Bind methods with every length limit removed, so a well-formed packet can carry strings,
/// arrays and byte fields longer than the reader accepts. Bind(ref T) of nested structs still goes through this writer.
public sealed class LenientPacketWriter(ByteWriter writer) : PacketBuffer(true)
{
    public override ByteWriter Writer => writer;
    public override bool DataRemaining => false;

    public override void Bind(ref byte obj) => writer.WriteByte(obj);
    public override void Bind(ref sbyte obj) => writer.WriteSByte(obj);
    public override void Bind(ref short obj) => writer.WriteShort(obj);
    public override void Bind(ref ushort obj) => writer.WriteUShort(obj);
    public override void Bind(ref int obj) => writer.WriteInt32(obj);
    public override void Bind(ref uint obj) => writer.WriteUInt32(obj);
    public override void Bind(ref long obj) => writer.WriteLong(obj);
    public override void Bind(ref ulong obj) => writer.WriteULong(obj);
    public override void Bind(ref float obj) => writer.WriteFloat(obj);
    public override void Bind(ref double obj) => writer.WriteDouble(obj);
    public override void Bind(ref bool obj) => writer.WriteBool(obj);
    public override void BindEnum<T>(ref T obj) => writer.WriteEnum(obj);
    public override void Bind(ref string obj, int maxLength = DefaultMaxLength) => writer.WriteString(obj);
    public override void BindWith<T>(ref T obj, Action<T> write, Func<T> read) => write(obj);

    public override void BindBytes(ref byte[] obj, int maxLength = DefaultMaxLength)
    {
        writer.WriteInt32(obj.Length);
        writer.WriteRaw(obj);
    }

    public override void Bind<T>(ref T[] obj, Binder<T> bind, int maxLength = DefaultMaxLength)
    {
        writer.WriteInt32(obj.Length);
        for (var i = 0; i < obj.Length; i++)
            bind(this, ref obj[i]);
    }

    public override void BindRemaining(ref byte[] obj, int maxLength = DefaultMaxLength) => writer.WriteRaw(obj);

    public override void Bind<T>(ref List<T> obj, Binder<T> bind, int maxLength = DefaultMaxLength)
    {
        writer.WriteInt32(obj.Count);
        for (var i = 0; i < obj.Count; i++)
        {
            var item = obj[i];
            bind(this, ref item);
        }
    }

    public override void Bind<K, V>(ref Dictionary<K, V> obj, Binder<K> bindKey, Binder<V> bindValue,
        int maxLength = DefaultMaxLength)
    {
        writer.WriteInt32(obj.Count);
        foreach (var (key, value) in obj)
        {
            var k = key;
            bindKey(this, ref k);
            var v = value;
            bindValue(this, ref v);
        }
    }
}
