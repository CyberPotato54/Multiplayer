using System;
using System.Text;
using Multiplayer.Common.Social;

namespace Multiplayer.Common.Networking.Packet;

/// <summary>
/// One row of a page: six short text fields whose meaning the page kind sets. The cap of a field is in UTF-8 bytes on the
/// wire; <see cref="Clip"/> cuts a text to it without splitting a character.
/// </summary>
public record struct PageRow : IPacketBufferable
{
    public const int MaxFieldBytes = 120;

    public string f0;
    public string f1;
    public string f2;
    public string f3;
    public string f4;
    public string f5;

    public PageRow(string f0, string f1 = "", string f2 = "", string f3 = "", string f4 = "", string f5 = "")
    {
        this.f0 = f0;
        this.f1 = f1;
        this.f2 = f2;
        this.f3 = f3;
        this.f4 = f4;
        this.f5 = f5;
    }

    public void Bind(PacketBuffer buf)
    {
        // A field left unset goes out as an empty text: the reader refuses a missing string.
        if (buf.isWriting)
        {
            f0 ??= "";
            f1 ??= "";
            f2 ??= "";
            f3 ??= "";
            f4 ??= "";
            f5 ??= "";
        }

        buf.Bind(ref f0, maxLength: MaxFieldBytes);
        buf.Bind(ref f1, maxLength: MaxFieldBytes);
        buf.Bind(ref f2, maxLength: MaxFieldBytes);
        buf.Bind(ref f3, maxLength: MaxFieldBytes);
        buf.Bind(ref f4, maxLength: MaxFieldBytes);
        buf.Bind(ref f5, maxLength: MaxFieldBytes);
    }

    /// <summary>The text cut to at most <see cref="MaxFieldBytes"/> UTF-8 bytes, on a character boundary; null is empty.</summary>
    public static string Clip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        // A char is at most 3 bytes in UTF-8 (a surrogate pair is 4 for two chars), so a short text needs no encoding.
        if (text!.Length * 3 <= MaxFieldBytes || Encoding.UTF8.GetByteCount(text) <= MaxFieldBytes) return text;

        var end = 0;
        var bytes = 0;
        while (end < text.Length)
        {
            var width = char.IsHighSurrogate(text[end]) && end + 1 < text.Length && char.IsLowSurrogate(text[end + 1]) ? 2 : 1;
            var size = Encoding.UTF8.GetByteCount(text.Substring(end, width));
            if (bytes + size > MaxFieldBytes) break;
            bytes += size;
            end += width;
        }

        return text.Substring(0, end);
    }

    /// <summary>The row with every field clipped and no field null.</summary>
    public PageRow Clipped() => new(Clip(f0), Clip(f1), Clip(f2), Clip(f3), Clip(f4), Clip(f5));
}

/// <summary>A player asks for a page. The server answers with <see cref="ServerPagePacket"/> of the same kind, or not at all.</summary>
[PacketDefinition(Packets.Client_PageRequest)]
public record struct ClientPageRequestPacket(byte kind) : IPacket
{
    public byte kind = kind;

    public void Bind(PacketBuffer buf)
    {
        buf.Bind(ref kind);
    }
}

/// <summary>The rows of one page, in the order the server wants them shown. At most <see cref="MaxRows"/> rows.</summary>
[PacketDefinition(Packets.Server_Page)]
public record struct ServerPagePacket : IPacket
{
    public const int MaxRows = 64;

    public byte kind;
    public PageRow[] rows;

    public ServerPagePacket(byte kind, PageRow[] rows)
    {
        this.kind = kind;
        this.rows = rows;
    }

    public void Bind(PacketBuffer buf)
    {
        if (buf.isWriting) rows ??= Array.Empty<PageRow>();

        buf.Bind(ref kind);
        buf.Bind(ref rows, BinderOf.Identity<PageRow>(), maxLength: MaxRows);
    }
}
