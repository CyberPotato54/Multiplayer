using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;

namespace Multiplayer.Common.Presence;

/// <summary>One colony row of the summary page (kind 3). SecondsSinceSeen is -1 when the colony is online or never seen.</summary>
public sealed record ColonyAwayRow(int FactionId, string Label, bool Online, long SecondsSinceSeen, int JoinsSince,
    int Distress, string LastDistressKind);

/// <summary>The world row of the summary page: rollbacks since, whether the mod list changed, the build the server moved to.</summary>
public sealed record WorldAwayRow(int RolledBack, bool ModsChanged, string NewBuild);

public sealed record AwayPage(IReadOnlyDictionary<int, ColonyAwayRow> Colonies, WorldAwayRow? World);

/// <summary>
/// Reads the summary page of the social stream (page kind 3): <c>f0</c> faction id, <c>f1</c> label, <c>f2</c> "1" when
/// online, <c>f3</c> seconds since last seen (-1 when online or never seen), <c>f4</c> joins since, <c>f5</c> "distress|last
/// kind". The world row has <c>f0 = world</c> and the server puts it first, but it is found by its name, never by its place.
/// Pure: no clock (the caller passes the seconds since the page arrived) and no game.
/// </summary>
public static class ColonyAwayRows
{
    public const int MaxRows = 64;
    public const string WorldMark = "world";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static AwayPage Parse(IReadOnlyList<PageRow>? rows)
    {
        var colonies = new Dictionary<int, ColonyAwayRow>();
        WorldAwayRow? world = null;
        if (rows == null) return new AwayPage(colonies, null);

        for (var i = 0; i < rows.Count && i < MaxRows; i++)
        {
            var r = rows[i];
            if (r.f0 == WorldMark)
            {
                if (world == null) world = ParseWorld(r);
                continue;
            }

            if (!int.TryParse(r.f0, NumberStyles.Integer, Inv, out var id)) continue;
            if (!long.TryParse(r.f3, NumberStyles.Integer, Inv, out var seen)) continue;

            int.TryParse(r.f4, NumberStyles.Integer, Inv, out var joins);
            var (distress, kind) = ParseDistress(r.f5);
            colonies[id] = new ColonyAwayRow(id, PlayerText.Show(r.f1), r.f2 == "1", seen, Math.Max(0, joins), distress, kind);
        }

        return new AwayPage(colonies, world);
    }

    private static WorldAwayRow ParseWorld(PageRow r)
    {
        int.TryParse(r.f1, NumberStyles.Integer, Inv, out var rolled);
        return new WorldAwayRow(Math.Max(0, rolled), r.f2 == "1", PlayerText.Show(r.f3));
    }

    private static (int, string) ParseDistress(string? f5)
    {
        if (string.IsNullOrEmpty(f5)) return (0, "");
        var bar = f5!.IndexOf('|');
        var count = bar < 0 ? f5 : f5.Substring(0, bar);
        var kind = bar < 0 ? "" : PlayerText.Show(f5.Substring(bar + 1));
        return int.TryParse(count, NumberStyles.Integer, Inv, out var n) && n > 0 ? (n, kind) : (0, "");
    }

    /// <summary>
    /// The Who is on window's last visit text of an empty colony: null for a colony not on the page or online, "not seen yet"
    /// when the server never saw it, else "last seen {ago}". The age is the stored age plus the seconds since the page arrived.
    /// </summary>
    public static string? AwayText(AwayPage? page, int factionId, double elapsedSeconds)
    {
        if (page == null || !page.Colonies.TryGetValue(factionId, out var row) || row.Online) return null;
        if (row.SecondsSinceSeen < 0) return PresenceTexts.NotSeenYet;
        var age = row.SecondsSinceSeen + Math.Max(0, elapsedSeconds);
        return PresenceTexts.LastSeen(PresenceTexts.Ago(TimeSpan.FromSeconds(age)));
    }

    /// <summary>True when the card of this colony has news from the page: joins or distress calls since the visit.</summary>
    public static bool Changed(ColonyAwayRow row) => row.JoinsSince > 0 || row.Distress > 0;

    /// <summary>The lines this page adds to a colony's card in the While you were away window.</summary>
    public static List<string> CardLines(ColonyAwayRow row, double elapsedSeconds)
    {
        var lines = new List<string>();
        if (!Changed(row)) return lines;

        if (!row.Online && row.SecondsSinceSeen >= 0)
            lines.Add(AwayTexts.LastSeenLine(PresenceTexts.Ago(TimeSpan.FromSeconds(row.SecondsSinceSeen + Math.Max(0, elapsedSeconds)))));
        if (row.JoinsSince > 0) lines.Add(AwayTexts.JoinsLine(row.JoinsSince));
        if (row.Distress > 0) lines.Add(AwayTexts.DistressLine(row.Distress, row.LastDistressKind));
        return lines;
    }

    /// <summary>
    /// True when one of the collected server lines is a [Back] line. Only those say what changed in the world; a note, mail,
    /// plan or board line does not, so it must not hide the page's world lines.
    /// </summary>
    public static bool HasBackLine(IEnumerable<string> serverLines)
    {
        foreach (var line in serverLines)
            if (line != null && line.StartsWith(ChatPrefixes.Back, StringComparison.Ordinal))
                return true;
        return false;
    }

    /// <summary>What the world did while you were away: rollbacks, a changed mod list, a new build.</summary>
    public static List<string> WorldLines(WorldAwayRow? world)
    {
        var lines = new List<string>();
        if (world == null) return lines;
        if (world.RolledBack > 0) lines.Add(AwayTexts.RolledBackLine(world.RolledBack));
        if (world.ModsChanged) lines.Add(AwayTexts.ModsChangedLine);
        if (world.NewBuild.Length > 0) lines.Add(AwayTexts.NewBuildLine(world.NewBuild));
        return lines;
    }
}
