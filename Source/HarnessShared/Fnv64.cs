using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>FNV-1a 64 (G27): offset basis 0xcbf29ce484222325, prime 0x100000001b3.</summary>
public static class Fnv64
{
    public const ulong OffsetBasis = 0xcbf29ce484222325UL;
    public const ulong Prime = 0x100000001b3UL;

    public static ulong Start() => OffsetBasis;

    public static ulong Add(ulong hash, byte value) => unchecked((hash ^ value) * Prime);

    /// <summary>Four bytes, little-endian.</summary>
    public static ulong Add(ulong hash, int value)
    {
        for (var i = 0; i < 4; i++)
            hash = Add(hash, (byte)(value >> (8 * i)));
        return hash;
    }

    /// <summary>Eight bytes, little-endian.</summary>
    public static ulong Add(ulong hash, long value)
    {
        for (var i = 0; i < 8; i++)
            hash = Add(hash, (byte)(value >> (8 * i)));
        return hash;
    }

    /// <summary>Start(), then Add(hash, int) for each value in order.</summary>
    public static ulong OfInts(params int[] values)
    {
        var hash = Start();
        foreach (var value in values)
            hash = Add(hash, value);
        return hash;
    }

    /// <summary>The hash of the UTF-8 bytes of the text.</summary>
    public static ulong Of(string text)
    {
        var hash = Start();
        foreach (var b in Encoding.UTF8.GetBytes(text))
            hash = Add(hash, b);
        return hash;
    }
}
