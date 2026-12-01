using System.Collections.Generic;
using System.Text;

namespace Multiplayer.Common.Presence;

/// <summary>The lines of one other colony's card, and whether anything changed.</summary>
public sealed record ColonyCompare(IReadOnlyList<string> Lines, bool Changed);

/// <summary>When the While you were away window opens, and what it says. Pure: no clock and no game.</summary>
public static class AwayRules
{
    /// <summary>The same ten minutes as the server's own away digest.</summary>
    public const long MinAwaySeconds = 600;

    public const double MinSecondsAfterReady = 3;
    public const double MinQuietSeconds = 2;
    public const double CollectorSeconds = 90;

    public static bool ShouldOpen(long awaySeconds, bool hasContent, bool settingOn) =>
        settingOn && hasContent && awaySeconds >= MinAwaySeconds;

    /// <summary>
    /// True at the first quiet moment: three seconds after the world is ready, with no server line in the last two
    /// seconds and no dialog open. After the collector's 90 seconds the lines no longer matter, but a dialog still does.
    /// </summary>
    public static bool ReadyToOpen(double secondsSinceReady, double secondsSinceLastLine, bool dialogOpen)
    {
        if (dialogOpen) return false;
        if (secondsSinceReady < MinSecondsAfterReady) return false;
        return secondsSinceReady >= CollectorSeconds || secondsSinceLastLine >= MinQuietSeconds;
    }

    /// <summary>The card lines of another colony: its snapshot at the last leave against now. Null on a side means absent.</summary>
    public static ColonyCompare Compare(ColonySnapshot? before, ColonySnapshot? now)
    {
        if (before == null && now == null) return new ColonyCompare(new[] { AwayTexts.NoChange }, false);
        if (before == null) return new ColonyCompare(new[] { AwayTexts.NewColony }, true);
        if (now == null) return new ColonyCompare(new[] { AwayTexts.GoneColony }, true);

        var addedGraves = now.Graves - before.Graves;
        var changed = now.Colonists != before.Colonists || now.Graves != before.Graves || now.Held != before.Held;
        if (!changed) return new ColonyCompare(new[] { AwayTexts.NoChange }, false);

        var lines = new List<string> { AwayTexts.Colonists(now.Colonists, before.Colonists) };
        if (addedGraves != 0 || now.Graves > 0) lines.Add(AwayTexts.Graves(now.Graves, addedGraves));
        if (now.Held != before.Held) lines.Add(now.Held ? AwayTexts.HeldShort : AwayTexts.Playing);
        if (now.AgeDays > before.AgeDays) lines.Add(AwayTexts.Age(now.AgeDays, now.AgeDays - before.AgeDays));
        return new ColonyCompare(lines, true);
    }

    /// <summary>The lines of the own colony block. before is null on a PC with no earlier visit.</summary>
    public static List<string> Own(ColonySnapshot now, ColonySnapshot? before, int openChoices)
    {
        var lines = new List<string>();
        if (openChoices > 0) lines.Add(AwayTexts.Choices(openChoices));
        if (now.Held) lines.Add(AwayTexts.Held);

        if (before == null)
        {
            lines.Add(AwayTexts.NoEarlierVisit);
            return lines;
        }

        lines.Add(AwayTexts.Colonists(now.Colonists, before.Colonists));
        if (now.HistoryCount > before.HistoryCount) lines.Add(AwayTexts.History(now.HistoryCount - before.HistoryCount));
        if (now.AgeDays > before.AgeDays) lines.Add(AwayTexts.Age(now.AgeDays, now.AgeDays - before.AgeDays));
        return lines;
    }

    /// <summary>
    /// Whether the own colony block has news: choice letters waiting, a hold, or a change since the last leave. Without an
    /// earlier visit there is nothing to compare, so only letters and a hold count.
    /// </summary>
    public static bool OwnHasNews(ColonySnapshot now, ColonySnapshot? before, int openChoices)
    {
        if (openChoices > 0 || now.Held) return true;
        return before != null && (now.Colonists != before.Colonists || now.HistoryCount > before.HistoryCount);
    }

    /// <summary>
    /// The memory file text under the 8 KiB limit the reader keeps: colonies are dropped from the end until it fits, so
    /// the view and the times always survive. The colony with ownFactionId is kept as long as any room is left.
    /// </summary>
    public static string WriteBounded(ServerMemory memory, int ownFactionId = -1)
    {
        var text = ServerMemoryFile.Write(memory);
        if (Encoding.UTF8.GetByteCount(text) <= ServerMemoryFile.MaxBytes) return text;

        var copy = new ServerMemory
        {
            LastLeaveUnix = memory.LastLeaveUnix, LastJoinSeconds = memory.LastJoinSeconds, View = memory.View,
            Colonies = new List<ColonySnapshot>(memory.Colonies)
        };
        // Other colonies go first, from the end of the list; the viewer's own colony goes last of all.
        while (copy.Colonies.Count > 0)
        {
            var drop = copy.Colonies.FindLastIndex(c => c.FactionId != ownFactionId);
            copy.Colonies.RemoveAt(drop >= 0 ? drop : copy.Colonies.Count - 1);
            text = ServerMemoryFile.Write(copy);
            if (Encoding.UTF8.GetByteCount(text) <= ServerMemoryFile.MaxBytes) return text;
        }

        return text;
    }
}
