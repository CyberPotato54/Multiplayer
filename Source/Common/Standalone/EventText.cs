using System;
using System.Globalization;
using System.Text;

namespace Multiplayer.Common;

/// <summary>Cleaning of text that goes into an event, a log line or a webhook message.</summary>
public static class EventText
{
    /// <summary>
    /// Removes control characters, the Unicode line and paragraph separators, the bidirectional controls (the set that
    /// HistoryText.Clean replaces, HistoryText.IsSeparatorOrBidi) and every surrogate without its partner, then cuts
    /// the text at max characters without splitting a surrogate pair.
    /// </summary>
    public static string Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text) || max <= 0) return "";

        var sb = new StringBuilder(Math.Min(text!.Length, max));
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    if (sb.Length + 2 > max) break;
                    sb.Append(c).Append(text[i + 1]);
                    i++;
                }

                continue;
            }

            if (char.IsLowSurrogate(c) || char.IsControl(c) || HistoryText.IsSeparatorOrBidi(c)) continue;
            if (sb.Length + 1 > max) break;
            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>The time as UTC to the second. A time of kind Unspecified counts as UTC.</summary>
    public static string Utc(DateTime t)
    {
        var utc = t.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : t.ToUniversalTime();
        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
}
