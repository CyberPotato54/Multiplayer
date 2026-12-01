using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Social;

public enum BoardKind : byte { Need = 1, Spare = 2 }

public enum BoardAddResult : byte { Ok, Empty, TooLong, TooManyOwn, Full }

/// <summary>One line of the request and offer board. It is text the server relays; it holds no game state.</summary>
public sealed class BoardLine
{
    public int Id { get; set; }
    public BoardKind Kind { get; set; }
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime CreatedUtc { get; set; }

    /// <summary>When the poster marked the line filled, or null while it is open.</summary>
    public DateTime? FilledUtc { get; set; }

    public bool IsFilled => FilledUtc != null;
}

/// <summary>The limits and rules of the board. Pure: the caller gives the time.</summary>
public static class BoardRules
{
    public const int MaxText = 60, PerAccount = 3, OnBoard = 40, ExpireDays = 14, FilledHours = 24;

    /// <summary>A line expires 14 days after it was posted, or 24 hours after it was marked filled.</summary>
    public static bool Expired(BoardLine line, DateTime nowUtc) =>
        line.FilledUtc is { } filled ? nowUtc >= filled.AddHours(FilledHours) : nowUtc >= line.CreatedUtc.AddDays(ExpireDays);

    public static BoardAddResult CanAdd(IReadOnlyList<BoardLine> lines, string key, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return BoardAddResult.Empty;
        if (text.Length > MaxText) return BoardAddResult.TooLong;

        var own = 0;
        foreach (var line in lines)
            if (line.Key == key && !line.IsFilled)
                own++;
        if (own >= PerAccount) return BoardAddResult.TooManyOwn;
        return lines.Count >= OnBoard ? BoardAddResult.Full : BoardAddResult.Ok;
    }

    /// <summary>The poster, or an admin, may remove a line. Only the poster marks it filled.</summary>
    public static bool CanRemove(BoardLine line, string key, bool admin) => admin || line.Key == key;

    public static bool CanFill(BoardLine line, string key) => line.Key == key && !line.IsFilled;

    /// <summary>Open lines of other accounts, the number the join line announces.</summary>
    public static int OpenOfOthers(IReadOnlyList<BoardLine> lines, string key, DateTime nowUtc)
    {
        var count = 0;
        foreach (var line in lines)
            if (line.Key != key && !line.IsFilled && !Expired(line, nowUtc))
                count++;
        return count;
    }
}
