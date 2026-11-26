using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common.Util;

namespace Multiplayer.Common;

public static class HistoryText
{
    /// <summary>
    /// Cuts text to max characters and replaces with a question mark each control character, the line and paragraph
    /// separators (U+2028, U+2029) and the bidi controls (U+061C, U+200E, U+200F, U+202A to U+202E, U+2066 to U+2069),
    /// which could break a log line or reorder it on screen. Null gives "".
    /// </summary>
    public static string Clean(string? text, int max = HistoryLimits.ClientTextChars)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var length = Math.Min(text!.Length, max);
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
            sb.Append(Hidden(text[i]) ? '?' : text[i]);
        return sb.ToString();
    }

    private static bool Hidden(char c) => char.IsControl(c) || IsSeparatorOrBidi(c);

    /// <summary>
    /// The line and paragraph separators U+2028 and U+2029 and the Unicode Bidi_Control set: U+061C, U+200E, U+200F,
    /// U+202A to U+202E and U+2066 to U+2069. HistoryText.Clean replaces them and EventText.Clean removes them, so log
    /// lines, events, webhook messages and status.json keep the same set out (F-7 of the round 1 final review).
    /// </summary>
    internal static bool IsSeparatorOrBidi(char c) =>
        c is (char)0x061C or (char)0x200E or (char)0x200F || c is >= (char)0x2028 and <= (char)0x202E ||
        c is >= (char)0x2066 and <= (char)0x2069;

    public static string Utc(DateTime utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm \"UTC\"", CultureInfo.InvariantCulture);

    public static string MiB1(long bytes) =>
        ((double)bytes / HistoryLimits.MiB).ToString("0.0", CultureInfo.InvariantCulture);

    public static long MiBUp(long bytes) => (bytes + HistoryLimits.MiB - 1) / HistoryLimits.MiB;

    public static long MiBRound(long bytes) => (bytes + HistoryLimits.MiB / 2) / HistoryLimits.MiB;

    public static string Sha256Hex(byte[] data)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(data).ToHexString();
    }
}
