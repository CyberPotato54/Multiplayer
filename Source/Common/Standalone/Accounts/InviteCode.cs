namespace Multiplayer.Common;

/// <summary>A new invite code: 16 random bytes (128 bits) as 26 characters of base32 (A-Z, 2-7). Never logged or stored.</summary>
public static class InviteCode
{
    public const int Bytes = 16, Length = 26;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string New() => From(Scram.RandomBytes(Bytes));

    /// <summary>The text of 16 bytes. Public so a test can check the encoding with fixed bytes.</summary>
    public static string From(byte[] bytes)
    {
        var sb = new System.Text.StringBuilder(Length);
        var buffer = 0;
        var bits = 0;
        foreach (var b in bytes)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }
}
