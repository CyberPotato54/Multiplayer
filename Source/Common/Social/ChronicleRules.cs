using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Multiplayer.Common.Social;

/// <summary>
/// What one week holds, as counts only. There is no pawn name, no account's mail and no text a player wrote: the input has
/// no field for one, so a chronicle can never publish them.
/// </summary>
public sealed class ChronicleWeek
{
    /// <summary>The end of the week: the moment the chronicle is written.</summary>
    public DateTime EndUtc { get; set; }

    public int Players { get; set; }
    public int Joins { get; set; }
    public long SecondsPlayed { get; set; }

    /// <summary>Big threats by colony id, then by <see cref="ColonyReportKind"/> index (the six threat kinds).</summary>
    public Dictionary<int, int[]> Threats { get; } = new Dictionary<int, int[]>();

    public Dictionary<int, int> Fallen { get; } = new Dictionary<int, int>();
    public int PlayDates { get; set; }
    public int BoardLines { get; set; }
    public int Rollbacks { get; set; }

    public int TotalThreats => Threats.Values.Sum(a => a.Sum());
    public int TotalFallen => Fallen.Values.Sum();

    public bool IsQuiet => Players == 0 && Joins == 0 && SecondsPlayed == 0 && TotalThreats == 0 && TotalFallen == 0 &&
                           PlayDates == 0 && BoardLines == 0 && Rollbacks == 0;
}

/// <summary>Writes a week as chat lines. Pure.</summary>
public static class ChronicleRules
{
    public const int MaxLineLength = 150, MaxColoniesPerLine = 4, MaxChronicleBytes = 1200, PageLineLength = 110, MaxRowBytes = 120;

    private static readonly string[] KindWords = { "raid", "siege", "manhunter pack", "mechanoid cluster", "infestation", "major threat" };

    /// <summary>
    /// The lines of a chronicle, each at most 150 characters (a list is cut on a name, with "and N more"). A line with
    /// nothing to say is left out; a week with nothing at all reads <c>A quiet week: nobody was online.</c>
    /// </summary>
    public static List<string> Render(ChronicleWeek week, Func<int, string> rawLabelOf)
    {
        Func<int, string> labelOf = id => PlayerText.Show(rawLabelOf(id));
        var lines = new List<string>();
        if (week.IsQuiet)
        {
            lines.Add(ChatPrefixes.Chronicle + ChronicleTexts.Quiet);
            return lines;
        }

        var head = new List<string>();
        if (week.Players > 0) head.Add(week.Players + (week.Players == 1 ? " player" : " players"));
        if (week.Joins > 0) head.Add(week.Joins + (week.Joins == 1 ? " join" : " joins"));
        if (week.SecondsPlayed > 0) head.Add(Played(week.SecondsPlayed));
        if (head.Count > 0)
            lines.Add(Cap(ChatPrefixes.Chronicle + "Week ending " + week.EndUtc.ToString("ddd d MMM", CultureInfo.InvariantCulture) + ". " +
                          string.Join(", ", head) + "."));

        if (week.TotalThreats > 0)
        {
            var parts = week.Threats.Where(p => p.Value.Sum() > 0).OrderByDescending(p => p.Value.Sum()).ThenBy(p => p.Key)
                .Select(p => labelOf(p.Key) + " " + Times(p.Value.Sum()) + (p.Value.Sum() > 1 ? Kinds(p.Value) : "")).ToList();
            lines.Add(ListLine("Under attack: ", parts, ";", "."));
        }

        if (week.TotalFallen > 0)
        {
            var total = week.TotalFallen;
            var parts = week.Fallen.Where(p => p.Value > 0).OrderByDescending(p => p.Value).ThenBy(p => p.Key)
                .Select(p => labelOf(p.Key) + " " + p.Value).ToList();
            lines.Add(ListLine("Fallen: " + total + (total == 1 ? " colonist (" : " colonists ("), parts, ",", ")."));
        }

        var tail = new List<string>();
        if (week.PlayDates > 0) tail.Add(week.PlayDates + (week.PlayDates == 1 ? " play date held" : " play dates held"));
        if (week.BoardLines > 0) tail.Add(week.BoardLines + (week.BoardLines == 1 ? " board line" : " board lines"));
        if (week.Rollbacks > 0)
            tail.Add("the world was rolled back " + (week.Rollbacks == 1 ? "once" : week.Rollbacks + " times"));
        if (tail.Count > 0) lines.Add(Cap(ChatPrefixes.Chronicle + Capital(string.Join(", ", tail)) + "."));
        return lines;
    }

    private static string Played(long seconds)
    {
        if (seconds < 3600) return Math.Max(1, (int)(seconds / 60)) + " min played";
        return (int)Math.Round(seconds / 3600.0, MidpointRounding.AwayFromZero) + " h played";
    }

    private static string Times(int n) => n == 1 ? "once" : n + " times";

    private static string Kinds(int[] counts)
    {
        var parts = new List<string>();
        for (var i = 0; i < counts.Length && i < KindWords.Length; i++)
            if (counts[i] > 0)
                parts.Add(counts[i] + " " + KindWords[i] + (counts[i] == 1 ? "" : "s"));
        return parts.Count == 0 ? "" : " (" + string.Join(", ", parts) + ")";
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    /// <summary>
    /// "prefix a; b; c." with at most four entries and then "and N more", cut on an entry so that the line is at most 150
    /// characters. The separator sits between entries, the closer ends the line.
    /// </summary>
    private static string ListLine(string lead, List<string> parts, string separator, string closer)
    {
        var shown = Math.Min(parts.Count, MaxColoniesPerLine);
        while (true)
        {
            var sb = new StringBuilder(ChatPrefixes.Chronicle).Append(lead);
            sb.Append(string.Join(separator + " ", parts.Take(shown)));
            if (parts.Count > shown) sb.Append(" and ").Append(parts.Count - shown).Append(" more");
            sb.Append(closer);
            if (sb.Length <= MaxLineLength || shown <= 1) return Cap(sb.ToString());
            shown--;
        }
    }

    private static string Cap(string line) => line.Length <= MaxLineLength ? line : line.Substring(0, MaxLineLength);

    /// <summary>Cuts a text to words of at most <paramref name="width"/> characters, for a page row that holds 120 bytes.</summary>
    public static List<string> Wrap(string text, int width = PageLineLength)
    {
        var rows = new List<string>();
        var rest = text.Trim();
        while (rest.Length > width || Encoding.UTF8.GetByteCount(rest) > MaxRowBytes)
        {
            var cut = rest.Length > width ? rest.LastIndexOf(' ', width) : rest.LastIndexOf(' ');
            if (cut < width / 2) cut = Math.Min(width, rest.Length);

            // A row holds 120 bytes on the page, and a character can take up to three: cut by bytes too, never inside a pair.
            while (cut > 1 && Encoding.UTF8.GetByteCount(rest.Substring(0, cut)) > MaxRowBytes) cut--;
            if (cut > 0 && cut < rest.Length && char.IsLowSurrogate(rest[cut])) cut--;
            if (cut < 1) cut = 1;
            rows.Add(rest.Substring(0, cut).TrimEnd());
            rest = rest.Substring(cut).TrimStart();
        }

        if (rest.Length > 0) rows.Add(rest);
        return rows;
    }

    /// <summary>Cuts the lines so that they take at most <see cref="MaxChronicleBytes"/> bytes of UTF-8.</summary>
    public static List<string> Fit(IEnumerable<string> lines)
    {
        var kept = new List<string>();
        var bytes = 0;
        foreach (var line in lines)
        {
            var size = Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes + size > MaxChronicleBytes) break;
            kept.Add(line);
            bytes += size;
        }

        return kept;
    }

    /// <summary>
    /// The latest moment at or before <paramref name="nowUtc"/> that falls on <paramref name="day"/> at
    /// <paramref name="hour"/>:00 UTC: when the chronicle of the week that just ended is due.
    /// </summary>
    public static DateTime LatestDue(DateTime nowUtc, DayOfWeek day, int hour)
    {
        var now = nowUtc.ToUniversalTime();
        var today = new DateTime(now.Year, now.Month, now.Day, hour, 0, 0, DateTimeKind.Utc);
        var back = ((int)now.DayOfWeek - (int)day + 7) % 7;
        var due = today.AddDays(-back);
        return due > now ? due.AddDays(-7) : due;
    }
}
