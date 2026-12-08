using System.Globalization;

namespace Multiplayer.Harness.Shared;

/// <summary>The mod's own log lines that the driver turns into logmark events: the auto catch-up's two lines, the quit
/// save's lines, the client timing lines for an autosave and a join point, and the unsafe action cancel line
/// (DlcChecks.CancelLine), which the read key `cancels` counts.</summary>
public static class LogMarks
{
    public static readonly IReadOnlyList<string> Prefixes = new[]
    {
        "Multiplayer: catching up by itself",
        "Multiplayer: left the catch-up",
        "Quit save:",
        "MpTiming autosave at timer",
        "MpTiming join point at timer",
        "Unsafe action ",
        GravshipRows.CreationRefusedPrefix,
    };

    private const string TimerMarker = "at timer ";

    /// <summary>True when the line, or the line after its first two words when the second is a whole number (the
    /// `MpLog.Log` form `username timer message`), starts with one of the prefixes.</summary>
    public static bool Matches(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return false;
        if (StartsWithPrefix(line))
            return true;

        var first = line.IndexOf(' ');
        if (first <= 0)
            return false;
        var second = line.IndexOf(' ', first + 1);
        if (second < 0)
            return false;
        var number = line.Substring(first + 1, second - first - 1);
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return false;
        return StartsWithPrefix(line.Substring(second + 1));
    }

    /// <summary>T from `at timer T`, or null when the line has no such text.</summary>
    public static int? TimerOf(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return null;
        var at = line.IndexOf(TimerMarker, StringComparison.Ordinal);
        if (at < 0)
            return null;
        var start = at + TimerMarker.Length;
        var end = start;
        while (end < line.Length && line[end] >= '0' && line[end] <= '9')
            end++;
        if (end == start)
            return null;
        return int.TryParse(line.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture,
            out var timer) ? timer : null;
    }

    private static bool StartsWithPrefix(string text)
    {
        foreach (var prefix in Prefixes)
            if (text.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        return false;
    }
}
