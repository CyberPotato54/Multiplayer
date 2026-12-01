using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>One colony that owns a map: its clock now and in the target world (null: the map file could not be read).</summary>
public sealed record PreviewColony(string Name, long? NowTicks, long? TargetTicks);

/// <summary>Plain values of a rollback preview. AsyncTime false: the colonies share the world clock.</summary>
public sealed record PreviewInput(DateTime TargetUtc, DateTime NowUtc, long TargetTick, long NowTick, bool? AsyncTime,
    IReadOnlyList<PreviewColony> Colonies, IReadOnlyList<string> Joiners, bool ModsChanged, bool JoinersComplete = true);

/// <summary>The lines that the rollback preview adds to the generation and the ticks it already prints. Pure.</summary>
public static class RollbackPreview
{
    public const int MaxJoiners = 4;

    public static IReadOnlyList<string> Build(PreviewInput i)
    {
        var lines = new List<string>();
        var ticks = i.NowTick - i.TargetTick;
        var realHours = (long)Math.Max(0, (i.NowUtc - i.TargetUtc).TotalHours);
        lines.Add(OwnerSafetyTexts.PreviewBack(HistoryText.Utc(i.TargetUtc), ticks, realHours));

        if (i.AsyncTime == false)
            lines.Add(OwnerSafetyTexts.SharedClock);
        else
            foreach (var c in i.Colonies)
            {
                var name = HistoryText.Clean(c.Name, 80);
                if (c.NowTicks is not { } now || c.TargetTicks is not { } target)
                    lines.Add(OwnerSafetyTexts.ColonyUnreadable(name));
                else if (now > target)
                    lines.Add(OwnerSafetyTexts.ColonyLoses(name, now - target));
                else if (now < target)
                    lines.Add(OwnerSafetyTexts.ColonyForward(name, target - now));
                else
                    lines.Add(OwnerSafetyTexts.ColonyNoChange(name));
            }

        if (i.Joiners.Count > 0)
        {
            var shown = ColonyLabel.JoinNames(i.Joiners.Take(MaxJoiners).Select(n => HistoryText.Clean(n)).ToList());
            var more = i.Joiners.Count - MaxJoiners;
            lines.Add(OwnerSafetyTexts.JoinedSince(shown + (more > 0 ? $" and {more.ToString(CultureInfo.InvariantCulture)} more" : "")));
        }

        if (!i.JoinersComplete) lines.Add(OwnerSafetyTexts.JournalShort);
        lines.Add(OwnerSafetyTexts.NotRolledBack);
        if (i.ModsChanged) lines.Add(OwnerSafetyTexts.ModsChanged);
        return lines;
    }
}
