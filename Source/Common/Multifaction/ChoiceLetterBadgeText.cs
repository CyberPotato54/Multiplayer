using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>One open choice letter as the badge lists it. TicksLeft is null for a letter with no time limit.</summary>
public readonly record struct ChoiceLetterRow(string Label, int? TicksLeft);

/// <summary>The words and rules of the badge of open choice letters (Q3). Pure.</summary>
public static class ChoiceLetterBadgeText
{
    public const int TicksPerHour = 2500;
    public const int TicksPerDay = 60000;
    public const int MaxRows = 8;

    /// <summary>The box turns amber at this many ticks left or fewer (6 hours).</summary>
    public const int UrgentTicks = 6 * TicksPerHour;

    public const float BoxWidth = 70f;
    public const float Gap = 10f;
    public const float ScreenMargin = 4f;
    public const float VerticalPadding = 3f;

    /// <summary>
    /// Where the badge box goes, from the right edge and top of the last colonist group's frame. The frame can start at or
    /// above the screen's top edge, so the top is never above ScreenMargin; otherwise the box stays level with the frame.
    /// The box sits Gap to the right of the frame (clear of the time buttons below it), inside the screen's right edge,
    /// and is tall enough for its lines of text plus padding.
    /// </summary>
    public static (float x, float y, float w, float h) Place(float frameXMax, float frameY, float screenWidth,
        float lineHeight, int lines)
    {
        var h = Math.Max(1, lines) * lineHeight + 2f * VerticalPadding;
        var x = Math.Max(0f, Math.Min(frameXMax + Gap, screenWidth - BoxWidth - ScreenMargin));
        var y = Math.Max(frameY, ScreenMargin);
        return (x, y, BoxWidth, h);
    }

    public static string Short(int count) => $"{count} open";

    public static string TimeLeft(int? ticksLeft)
    {
        if (ticksLeft == null) return "no time limit";

        var t = ticksLeft.Value;
        if (t <= 0) return "ending now";
        var total = LabelHours(t);
        if (total < 1) return "under 1 h";
        if (total < HoursPerDay) return $"{total} h";

        var days = total / HoursPerDay;
        var hours = total % HoursPerDay;
        return hours == 0 ? $"{days} d" : $"{days} d {hours} h";
    }

    public const int HoursPerDay = 24;

    /// <summary>
    /// The hours the game's own letter label shows: LetterWithTimeout.PostProcessedLabel writes
    /// Mathf.RoundToInt(ticksLeft / 2500f), which rounds halves to the even number. The badge uses the same number so that
    /// it never reads one hour away from the letter. Mathf.RoundToInt is (int)Math.Round(float), the same rounding.
    /// </summary>
    public static int LabelHours(int ticksLeft) => (int)Math.Round((double)(ticksLeft / (float)TicksPerHour));

    /// <summary>The fewest ticks left among the rows that have a limit; null when none has one.</summary>
    public static int? ShortestTicks(IReadOnlyList<ChoiceLetterRow> rows)
    {
        int? best = null;
        foreach (var row in rows)
            if (row.TicksLeft != null && (best == null || row.TicksLeft < best))
                best = row.TicksLeft;
        return best;
    }

    public static bool IsUrgent(int? shortestTicks) => shortestTicks != null && shortestTicks <= UrgentTicks;

    /// <summary>Soonest first, a letter with no limit last, ties by label.</summary>
    public static List<ChoiceLetterRow> SoonestFirst(IEnumerable<ChoiceLetterRow> rows) =>
        rows.OrderBy(r => r.TicksLeft ?? int.MaxValue).ThenBy(r => r.Label, StringComparer.Ordinal).ToList();

    public static string Tooltip(IReadOnlyList<ChoiceLetterRow> rows)
    {
        if (rows.Count == 0) return "";

        var sorted = SoonestFirst(rows);
        var lines = new List<string> { "Open choices in your colony:" };
        foreach (var row in sorted.Take(MaxRows))
            lines.Add($"{row.Label}: {TimeLeft(row.TicksLeft)}");
        if (sorted.Count > MaxRows)
            lines.Add($"and {sorted.Count - MaxRows} more");
        return string.Join("\n", lines);
    }
}
