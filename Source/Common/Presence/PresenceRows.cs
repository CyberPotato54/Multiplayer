using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Presence;

/// <summary>One online player of a colony and the map index the player looks at (255 is the world map, -1 is not known yet).</summary>
public sealed record PlayerLook(string Name, int MapId);

/// <summary>
/// One player colony as the client read it. HomeMapId is -1 when the colony has no map; the fields from Ticks on are then
/// not used. MapIds lists every map of the colony, so that a player looking at any of them is placed. DateText comes from
/// the game and AwayText from the optional last visit source.
/// </summary>
public sealed record ColonyFacts(int FactionId, string Name, int Color, bool IsOwn, IReadOnlyList<PlayerLook> Players,
    int HomeMapId, IReadOnlyList<int> MapIds, long Ticks, byte Speed, bool Held, string DateText, string? AwayText = null, int HomeMapUniqueId = -1);

/// <summary>Everything the Who is on window shows, as plain data. The spectator faction is never in it.</summary>
public sealed record PresenceFacts(long WorldTicks, IReadOnlyList<ColonyFacts> Colonies);

/// <summary>One printed row. Players and Looking line up by index.</summary>
public sealed record PresenceRow(int FactionId, string Colony, int Color, bool IsOwn, bool Online,
    IReadOnlyList<string> Players, IReadOnlyList<string> Looking, string Speed, bool Held, string Date, string Clock,
    string? Away, int HomeMapId = -1, int HomeMapUniqueId = -1)
{
    // The display strings are built once, when the row is built (the window rebuilds its rows once a second).
    public string PlayersText { get; } = Online ? string.Join(", ", Players) : PresenceTexts.Nobody;

    public string LookingText { get; } = string.Join(", ", Looking);

    /// <summary>The colony cell: the name, then who is on, then the last visit of an empty colony.</summary>
    public string Line { get; } = Colony + "  " + (Online ? string.Join(", ", Players) : PresenceTexts.Nobody) +
                                  (!Online && Away != null ? " (" + Away + ")" : "");

    /// <summary>The line of the chat list tooltip.</summary>
    public string Tip { get; } = PresenceTexts.RowTip(Colony, Speed, Clock);
}

public static class PresenceRows
{
    public static string WorldClockLine(PresenceFacts facts) => PresenceTexts.WorldClock(ClockRules.DayOf(facts.WorldTicks));

    /// <summary>The rows: the own colony first, then colonies with someone online, then the others, each by name.</summary>
    public static List<PresenceRow> Build(PresenceFacts facts)
    {
        var own = facts.Colonies.FirstOrDefault(c => c.IsOwn);
        var rows = new List<PresenceRow>();
        foreach (var c in facts.Colonies) rows.Add(RowOf(c, own, facts.Colonies));

        return rows
            .OrderBy(r => r.IsOwn ? 0 : r.Online ? 1 : 2)
            .ThenBy(r => r.Colony, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.FactionId)
            .ToList();
    }

    private static PresenceRow RowOf(ColonyFacts c, ColonyFacts? own, IReadOnlyList<ColonyFacts> all)
    {
        var hasMap = c.HomeMapId >= 0;
        var speed = !hasMap ? PresenceTexts.Missing : c.Held ? PresenceTexts.SpeedHeld : PresenceTexts.SpeedWord(c.Speed);
        var date = hasMap ? c.DateText : PresenceTexts.Missing;
        var clock = !hasMap ? PresenceTexts.Missing
            : own == null || own.HomeMapId < 0 ? PresenceTexts.Missing
            : c.IsOwn ? PresenceTexts.ClockSame
            : ClockRules.ClockText(own.Ticks, c.Ticks);

        var online = c.Players.Count > 0;
        return new PresenceRow(c.FactionId, c.Name, c.Color, c.IsOwn, online,
            c.Players.Select(p => p.Name).ToList(),
            c.Players.Select(p => LookingAt(p, own, all)).ToList(),
            speed, hasMap && c.Held, date, clock, online ? null : c.AwayText, c.HomeMapId, c.HomeMapUniqueId);
    }

    private static string LookingAt(PlayerLook p, ColonyFacts? own, IReadOnlyList<ColonyFacts> all)
    {
        if (p.MapId == 255) return PresenceTexts.LookingWorld;
        if (p.MapId < 0) return PresenceTexts.LookingNothing;
        if (own != null && own.MapIds.Contains(p.MapId)) return PresenceTexts.LookingOwn;
        var owner = all.FirstOrDefault(c => c.MapIds.Contains(p.MapId));
        return owner == null ? PresenceTexts.LookingNothing : PresenceTexts.LookingOther(owner.Name);
    }
}
