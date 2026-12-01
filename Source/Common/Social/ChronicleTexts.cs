using System;
using System.Globalization;

namespace Multiplayer.Common.Social;

/// <summary>The texts of the weekly chronicle. The [Chronicle] lines are built from <see cref="ChatPrefixes.Chronicle"/>.</summary>
public static class ChronicleTexts
{
    public const string Quiet = "A quiet week: nobody was online.";
    public const string Description = "Reads the last weekly chronicle and the week so far.";
    public const string WeekSoFar = "The week so far:";
    public const string WindowTitle = "Chronicle";
    public const string ChronicleButton = "Chronicle";

    /// <summary>"No chronicle yet. The first one comes on Sun at 18:00 UTC."</summary>
    public static string Empty(DayOfWeek day, int hourUtc) =>
        "No chronicle yet. The first one comes on " + DayName(day) + " at " + hourUtc.ToString(CultureInfo.InvariantCulture) +
        ":00 UTC.";

    public static string DayName(DayOfWeek day) => day.ToString().Substring(0, 3);

    /// <summary>The text of the chronicle.weekly event: the lines without their prefix, joined.</summary>
    public static string WeeklyEvent(System.Collections.Generic.IEnumerable<string> lines) =>
        string.Join(" ", System.Linq.Enumerable.Select(lines, StripPrefix));

    public static string StripPrefix(string line) =>
        line.StartsWith(ChatPrefixes.Chronicle, StringComparison.Ordinal) ? line.Substring(ChatPrefixes.Chronicle.Length) : line;
}
