using System.Globalization;
using Multiplayer.Common;

namespace Multiplayer.Server.Notes;

/// <summary>The "welcome back" lines of a returning account. A pure function of the journal.</summary>
public static class JournalDigest
{
    public const int MinAwayMinutes = 10, MaxNames = 4;

    /// <summary>
    /// The lines of a welcome back: (text, raw). Empty when the account was away under ten minutes or nothing happened.
    /// </summary>
    public static IReadOnlyList<(string Text, bool Raw)> Lines(IReadOnlyList<JournalEntry> entries, DateTime before,
        DateTime now, string viewerName)
    {
        var lines = new List<(string, bool)>();
        if (now - before < TimeSpan.FromMinutes(MinAwayMinutes)) return lines;

        var viewer = EventText.Clean(viewerName, 40);
        var names = new List<string>();
        foreach (var e in entries.Where(e => e.Kind == "joined" && e.Utc > before))
            if (e.Name.Length > 0 && !string.Equals(e.Name, viewer, StringComparison.OrdinalIgnoreCase) &&
                !names.Contains(e.Name, StringComparer.OrdinalIgnoreCase))
                names.Add(e.Name);

        // What changed in the world is the record that the per-colony summary carries too.
        var world = ColonySummaries.World(entries, before);
        var newBuild = world.NewBuild;
        var rolled = world.RolledBack;
        var rollbacks = rolled.Count;
        var mods = world.ModsChanged;

        var parts = new List<string>();
        if (newBuild != null) parts.Add($"the server moved to build {newBuild}");
        if (rollbacks > 0) parts.Add("the world was rolled back " + Times(rollbacks) + WentBack(rolled));
        if (mods) parts.Add("the mod list changed");

        if (names.Count == 0 && parts.Count == 0) return lines;

        lines.Add(($"[Back] Last visit {RelativeTime.Ago(now, before)}.", false));
        if (names.Count > 0)
        {
            var shown = string.Join(", ", names.Take(MaxNames));
            var more = names.Count - MaxNames;
            lines.Add(($"[Back] Played since: {shown}" +
                       (more > 0 ? $" and {more.ToString(CultureInfo.InvariantCulture)} more" : "") + ".", true));
        }

        if (parts.Count > 0) lines.Add(("[Back] Since then: " + string.Join("; ", parts) + ".", false));
        return lines;
    }

    // " (3 game days 4 hours of play went back)" when every rollback entry carries its text; an entry written by 0.1.2
    // has none, and then the line keeps its old words.
    private static string WentBack(IReadOnlyList<JournalEntry> rolled)
    {
        long ticks = 0;
        foreach (var e in rolled)
        {
            var m = System.Text.RegularExpressions.Regex.Match(e.Text, @"^(\d{1,9}) game days (\d{1,2}) hours\z");
            if (!m.Success) return "";
            ticks += long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * OwnerSafetyTexts.TicksPerDay +
                     long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * OwnerSafetyTexts.TicksPerHour;
        }
        return $" ({OwnerSafetyTexts.GameSpan(ticks)} of play went back)";
    }

    private static string Times(int n) =>
        n == 1 ? "once" : n == 2 ? "twice" : n.ToString(CultureInfo.InvariantCulture) + " times";
}
