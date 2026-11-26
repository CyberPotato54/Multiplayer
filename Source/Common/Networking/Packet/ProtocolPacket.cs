namespace Multiplayer.Common.Networking.Packet;

/// <summary>
/// What a standalone server asks of a joining player. Unspecified is a hosted game and an older server. The byte is an
/// optional trailing field of Server_ProtocolOk: an older client logs the leftover byte and goes on, and an older
/// server never sends it. The unsafe actions flag follows it as a second optional byte.
/// </summary>
public enum LoginMode : byte { Unspecified, None, SharedPassword, Accounts }

[PacketDefinition(Packets.Server_ProtocolOk)]
public record struct ServerProtocolOkPacket(bool hasPassword, bool isStandaloneServer = false) : IPacket
{
    public bool hasPassword = hasPassword;
    public bool isStandaloneServer = isStandaloneServer;
    public float autosaveInterval;
    public AutosaveUnit autosaveUnit;
    public LoginMode loginMode;
    public bool allowUnsafeActions;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref hasPassword);
        buf.Bind(ref isStandaloneServer);
        buf.Bind(ref autosaveInterval);
        buf.BindEnum(ref autosaveUnit);
        BindTrailingBytes(buf);
    }

    // Two optional bytes: the login mode, then the unsafe actions flag. With the flag on, the mode byte is always written
    // (0 is Unspecified) so the flag has a fixed place; with the flag off the bytes are as before the flag existed.
    // The mode byte is written only for a mode other than Unspecified or with the flag on, so a hosted game's bytes stay
    // as they were. ByteReader.ReadEnum does not check the range, so the reader maps a byte outside 1 to 3 to
    // Unspecified by hand. The flag reads as on only for the byte 1.
    private void BindTrailingBytes(PacketBuffer buf)
    {
        if (buf.isWriting)
        {
            if (loginMode == LoginMode.Unspecified && !allowUnsafeActions) return;
            var written = (byte)loginMode;
            buf.Bind(ref written);
            if (!allowUnsafeActions) return;
            byte flag = 1;
            buf.Bind(ref flag);
        }
        else if (buf.DataRemaining)
        {
            byte read = 0;
            buf.Bind(ref read);
            loginMode = read is >= (byte)LoginMode.None and <= (byte)LoginMode.Accounts
                ? (LoginMode)read
                : LoginMode.Unspecified;

            if (!buf.DataRemaining) return;
            byte flag = 0;
            buf.Bind(ref flag);
            allowUnsafeActions = flag == 1;
        }
    }
}


[PacketDefinition(Packets.Client_Protocol)]
public record struct ClientProtocolPacket(int protocolVersion) : IPacket
{
    public int protocolVersion = protocolVersion;

    public static ClientProtocolPacket Current() => new(MpVersion.Protocol);

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref protocolVersion);
    }
}
