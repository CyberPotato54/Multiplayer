using System;
using System.Text;

namespace Multiplayer.Common.Social;

/// <summary>What a server tells a stranger about its state. Off is not a state: it is no answer at all.</summary>
public enum ProbeState : byte { Up = 1, Starting = 2 }

/// <summary>What the answer reveals: the count of players too, or the state and the build only.</summary>
public enum ProbeReveal : byte { Counts = 0, State = 1 }

/// <summary>A decoded answer. Count is null when the server did not reveal it.</summary>
public sealed class ProbeAnswer
{
    public ProbeAnswer(ProbeState state, ProbeReveal reveal, int? count, int protocol, string version)
    {
        State = state;
        Reveal = reveal;
        Count = count;
        Protocol = protocol;
        Version = version;
    }

    public ProbeState State { get; }
    public ProbeReveal Reveal { get; }
    public int? Count { get; }
    public int Protocol { get; }
    public string Version { get; }
}

/// <summary>
/// The pre-login status probe: the bytes of the request and of the answer, in LiteNetLib unconnected messages. The
/// request is exactly 48 bytes: magic RWMPQ, format 1, the client's protocol (int32, little endian), a nonce (8 bytes)
/// and zero padding. The answer is at most 40 bytes: magic RWMPR, format 1, the nonce echoed, the state, the reveal
/// level, the count (uint16, 0xFFFF when not revealed), the protocol (int32) and the version (a length byte, then up
/// to 16 ASCII bytes). The answer is always smaller than the request, so a forged source address gains no
/// amplification. It carries no name of a player, a colony, a server or a game, and no mod list. Pure.
/// </summary>
public static class StatusProbe
{
    public const int RequestLength = 48, MaxAnswerLength = 40, MaxVersionLength = 16, NonceLength = 8;
    public const byte Format = 1;
    public const ushort NoCount = 0xFFFF, MaxCount = 0xFFFE;

    private static readonly byte[] RequestMagic = { (byte)'R', (byte)'W', (byte)'M', (byte)'P', (byte)'Q' };
    private static readonly byte[] AnswerMagic = { (byte)'R', (byte)'W', (byte)'M', (byte)'P', (byte)'R' };

    public static byte[] EncodeRequest(int clientProtocol, byte[] nonce)
    {
        if (nonce == null || nonce.Length != NonceLength) throw new ArgumentException("The nonce has 8 bytes.");
        var bytes = new byte[RequestLength];
        Array.Copy(RequestMagic, bytes, 5);
        bytes[5] = Format;
        PutInt(bytes, 6, clientProtocol);
        Array.Copy(nonce, 0, bytes, 10, NonceLength);
        return bytes;
    }

    /// <summary>The nonce of a well formed request, else null. Exactly 48 bytes, the magic and format 1.</summary>
    public static byte[]? DecodeRequest(byte[] data, int offset, int length)
    {
        if (data == null || length != RequestLength || offset < 0 || offset + length > data.Length) return null;
        for (var i = 0; i < 5; i++)
            if (data[offset + i] != RequestMagic[i])
                return null;
        if (data[offset + 5] != Format) return null;
        var nonce = new byte[NonceLength];
        Array.Copy(data, offset + 10, nonce, 0, NonceLength);
        return nonce;
    }

    public static byte[]? DecodeRequest(byte[] data) => data == null ? null : DecodeRequest(data, 0, data.Length);

    /// <summary>Builds the answer. The count is written only at reveal Counts, and at most 65534.</summary>
    public static byte[] EncodeAnswer(byte[] nonce, ProbeState state, ProbeReveal reveal, int playerCount, int protocol,
        string version)
    {
        if (nonce == null || nonce.Length != NonceLength) throw new ArgumentException("The nonce has 8 bytes.");
        var text = Ascii(version);
        var bytes = new byte[5 + 1 + NonceLength + 1 + 1 + 2 + 4 + 1 + text.Length];
        Array.Copy(AnswerMagic, bytes, 5);
        bytes[5] = Format;
        Array.Copy(nonce, 0, bytes, 6, NonceLength);
        bytes[14] = (byte)state;
        bytes[15] = (byte)reveal;
        var count = reveal == ProbeReveal.Counts ? (ushort)Math.Max(0, Math.Min(playerCount, MaxCount)) : NoCount;
        bytes[16] = (byte)(count & 0xFF);
        bytes[17] = (byte)(count >> 8);
        PutInt(bytes, 18, protocol);
        bytes[22] = (byte)text.Length;
        Array.Copy(text, 0, bytes, 23, text.Length);
        return bytes;
    }

    /// <summary>The answer, or null when it is malformed, too long or does not echo the nonce.</summary>
    public static ProbeAnswer? DecodeAnswer(byte[] data, int offset, int length, byte[] nonce)
    {
        if (data == null || nonce == null || nonce.Length != NonceLength) return null;
        if (offset < 0 || length < 23 || length > MaxAnswerLength || offset + length > data.Length) return null;
        for (var i = 0; i < 5; i++)
            if (data[offset + i] != AnswerMagic[i])
                return null;
        if (data[offset + 5] != Format) return null;
        for (var i = 0; i < NonceLength; i++)
            if (data[offset + 6 + i] != nonce[i])
                return null;

        var state = data[offset + 14];
        var reveal = data[offset + 15];
        if (state != (byte)ProbeState.Up && state != (byte)ProbeState.Starting) return null;
        if (reveal > (byte)ProbeReveal.State) return null;
        var versionLength = data[offset + 22];
        if (versionLength > MaxVersionLength || length != 23 + versionLength) return null;

        var count = data[offset + 16] | (data[offset + 17] << 8);
        var version = new StringBuilder();
        for (var i = 0; i < versionLength; i++)
        {
            var b = data[offset + 23 + i];
            if (!IsVersionByte(b)) return null;
            version.Append((char)b);
        }

        return new ProbeAnswer((ProbeState)state, (ProbeReveal)reveal, count == NoCount ? (int?)null : count,
            GetInt(data, offset + 18), version.ToString());
    }

    public static bool ReadsAsSameBuild(ProbeAnswer answer, int protocol, string version) =>
        answer.Protocol == protocol && string.Equals(answer.Version, Clean(version), StringComparison.Ordinal);

    /// <summary>The version as it travels: printable ASCII, at most 16 characters.</summary>
    public static string Clean(string version) => Encoding.ASCII.GetString(Ascii(version));

    /// <summary>
    /// The only bytes a version text may hold: digits, letters and . + _ - . A client draws the text in a label that renders
    /// rich text, so anything else makes the answer malformed.
    /// </summary>
    public static bool IsVersionByte(byte b) =>
        b >= (byte)'0' && b <= (byte)'9' || b >= (byte)'A' && b <= (byte)'Z' || b >= (byte)'a' && b <= (byte)'z' ||
        b == (byte)'.' || b == (byte)'+' || b == (byte)'_' || b == (byte)'-';

    private static byte[] Ascii(string version)
    {
        var text = version ?? "";
        var length = Math.Min(text.Length, MaxVersionLength);
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
            bytes[i] = text[i] <= 0x7E && IsVersionByte((byte)text[i]) ? (byte)text[i] : (byte)'_';
        return bytes;
    }

    private static void PutInt(byte[] bytes, int at, int value)
    {
        bytes[at] = (byte)value;
        bytes[at + 1] = (byte)(value >> 8);
        bytes[at + 2] = (byte)(value >> 16);
        bytes[at + 3] = (byte)(value >> 24);
    }

    private static int GetInt(byte[] bytes, int at) =>
        bytes[at] | (bytes[at + 1] << 8) | (bytes[at + 2] << 16) | (bytes[at + 3] << 24);
}
