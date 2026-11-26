namespace Multiplayer.Common.Networking.Packet;

/// <summary>What the server tells a leaving player about their quit save.</summary>
public enum QuitSaveAnswer : byte
{
    Started,
    Joined,
    NotNeeded,
    Refused,
    Stored,
    Failed
}

/// <summary>
/// The server's answers to a <see cref="JoinPointRequestReason.Quit"/> request. Started, Joined, NotNeeded and Refused
/// answer the request at once, and exactly one of them is sent. After Started or Joined, one of Stored and Failed ends
/// the wait. <see cref="tick"/> is the tick of the stored join point (0 in the other answers) and
/// <see cref="text"/> the reason for NotNeeded, Refused and Failed.
/// </summary>
[PacketDefinition(Packets.Server_QuitSave)]
public record struct ServerQuitSavePacket(QuitSaveAnswer answer, int tick, string text) : IPacket
{
    public QuitSaveAnswer answer = answer;
    public int tick = tick;
    public string text = text;

    public void Bind(PacketBuffer buf)
    {
        buf.BindEnum(ref answer);
        buf.Bind(ref tick);
        buf.Bind(ref text);
    }
}
