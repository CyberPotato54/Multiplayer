using Multiplayer.Common.Multifaction;

namespace Multiplayer.Common.Networking.Packet;

[PacketDefinition(Packets.Server_Bootstrap)]
public record struct ServerBootstrapPacket(bool bootstrap, bool settingsMissing = false, bool saveMissing = false) : IPacket
{
    /// <summary>The longest refusal, in UTF-8 bytes: the reader counts a string's bytes.</summary>
    public const int MaxRefusalLength = 1024;

    public bool bootstrap = bootstrap;
    public bool settingsMissing = settingsMissing;
    public bool saveMissing = saveMissing;

    /// <summary>
    /// The world rules of the server's settings: the world a client creates for this server takes them. Null from a
    /// server that sent none, which is a server of an older build.
    /// </summary>
    public BootstrapWorldRules? rules;

    /// <summary>Why the server did not take the last save upload. Empty when there is nothing to say.</summary>
    public string refusal = "";

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref bootstrap);
        buf.Bind(ref settingsMissing);
        buf.Bind(ref saveMissing);
        BindRules(buf);
    }

    // The longest start of text that fits into maxBytes of UTF-8 and does not end inside a surrogate pair.
    private static string CutToBytes(string text, int maxBytes)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;

        var bytes = 0;
        var length = 0;
        while (length < text.Length)
        {
            var pair = char.IsHighSurrogate(text[length]) && length + 1 < text.Length && char.IsLowSurrogate(text[length + 1]);
            var size = System.Text.Encoding.UTF8.GetByteCount(text.Substring(length, pair ? 2 : 1));
            if (bytes + size > maxBytes) break;
            bytes += size;
            length += pair ? 2 : 1;
        }

        return text.Substring(0, length);
    }

    // The rules and the refusal follow the three flags as one optional block. A server of an older build ends the
    // packet after the flags, and the reader then leaves the rules null. ByteReader.ReadEnum does not check the range,
    // so the time control and the colony difficulty mode (protocol 5712, one byte after the time control) travel as bytes
    // and a value outside the enum reads as no rules.
    private void BindRules(PacketBuffer buf)
    {
        if (buf.isWriting)
        {
            if (rules is not { } sent) return;

            var asyncTime = sent.AsyncTime;
            var multifaction = sent.Multifaction;
            var timeControl = (byte)sent.TimeControl;
            var colonyDifficulty = (byte)sent.ColonyDifficulty;
            var text = CutToBytes(refusal ?? "", MaxRefusalLength);

            buf.Bind(ref asyncTime);
            buf.Bind(ref multifaction);
            buf.Bind(ref timeControl);
            buf.Bind(ref colonyDifficulty);
            buf.Bind(ref text, MaxRefusalLength);
        }
        else
        {
            rules = null;
            refusal = "";
            if (!buf.DataRemaining) return;

            bool asyncTime = false, multifaction = false;
            byte timeControl = 0, colonyDifficulty = 0;
            var text = "";

            buf.Bind(ref asyncTime);
            buf.Bind(ref multifaction);
            buf.Bind(ref timeControl);
            buf.Bind(ref colonyDifficulty);
            buf.Bind(ref text, MaxRefusalLength);

            if (timeControl > (byte)TimeControl.HostOnly) return;
            // The mode is advisory (never compared), so a value this build does not know reads as the default and the rest of
            // the rules stay.
            var mode = ColonyDifficultyModes.FromByte(colonyDifficulty) ?? ColonyDifficultyPolicy.DefaultMode;
            rules = new BootstrapWorldRules(asyncTime, multifaction, (TimeControl)timeControl, mode);
            refusal = text ?? "";
        }
    }
}
