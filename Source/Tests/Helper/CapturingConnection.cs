using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// A server-side connection that keeps every packet it sends and the goodbye it closes with.
public sealed class CapturingConnection : ConnectionBase
{
    public CapturingConnection(string username)
    {
        this.username = username;
    }

    public List<(Packets Id, byte[] Data)> Sent { get; } = [];

    /// Kept by OnClose.
    public ServerDisconnectPacket? Goodbye { get; private set; }

    public MpDisconnectReason? CloseReason => Goodbye?.reason;

    /// The GenericKeyed string, else null.
    public string? CloseText
    {
        get
        {
            if (Goodbye is not { reason: MpDisconnectReason.GenericKeyed } goodbye) return null;
            return new ByteReader(goodbye.data).ReadString();
        }
    }

    /// ServerChatPacket.msg of each Server_Chat.
    public IReadOnlyList<string> ChatMessages => Sent
        .Where(p => p.Id == Packets.Server_Chat)
        .Select(p =>
        {
            var packet = new ServerChatPacket();
            packet.Bind(new PacketReader(new ByteReader(p.Data)));
            return packet.msg;
        })
        .ToList();

    /// The payloads of the Server_SetFaction packets.
    public IReadOnlyList<(int PlayerId, int FactionId)> FactionPackets => Sent
        .Where(p => p.Id == Packets.Server_SetFaction)
        .Select(p =>
        {
            var packet = new ServerSetFactionPacket();
            packet.Bind(new PacketReader(new ByteReader(p.Data)));
            return (packet.playerId, packet.factionId);
        })
        .ToList();

    /// The payloads of the Server_QuitSave packets.
    public IReadOnlyList<ServerQuitSavePacket> QuitSavePackets => Sent
        .Where(p => p.Id == Packets.Server_QuitSave)
        .Select(p =>
        {
            var packet = new ServerQuitSavePacket();
            packet.Bind(new PacketReader(new ByteReader(p.Data)));
            return packet;
        })
        .ToList();

    /// What QueuedReliablePackets reports, for a test of the rejoin queue check.
    public int Queued { get; set; }

    /// A test of a failing connection: every send throws.
    public bool ThrowOnSend { get; set; }

    public override int QueuedReliablePackets => Queued;

    public override int Latency { get => 0; set { } }

    protected override void SendRaw(byte[] raw, bool reliable)
    {
        if (ThrowOnSend) throw new InvalidOperationException("send failed");
        if (raw.Length == 0)
            return;

        Sent.Add(((Packets)(raw[0] & 0x3F), raw.AsSpan(1).ToArray()));
    }

    protected override void OnClose(ServerDisconnectPacket? goodbye)
    {
        if (goodbye != null) Goodbye = goodbye;
    }
}
