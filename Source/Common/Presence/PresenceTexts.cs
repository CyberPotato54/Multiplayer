using System;

namespace Multiplayer.Common.Presence;

/// <summary>The words of the Who is on window and of the relative times the presence windows print.</summary>
public static class PresenceTexts
{
    public const string Button = "Who is on";

    public const string HeadColony = "Colony";
    public const string HeadLooking = "Looking at";
    public const string HeadSpeed = "Speed";
    public const string HeadDate = "Date";
    public const string HeadClock = "Clock";

    public const string Nobody = "nobody is on";
    public const string LookingOwn = "your colony";
    public const string LookingWorld = "the world map";
    public const string LookingNothing = "nothing yet";

    public const string SpeedHeld = "held";
    public const string ClockSame = "same day";

    /// <summary>The cell of a value the colony has no map for.</summary>
    public const string Missing = "-";

    public const string NotSeenYet = "not seen yet";

    public static string LastSeen(string ago) => $"last seen {ago}";

    public const string Footer =
        "The clock of a colony is the clock of its first map. Days ahead or behind compare it with your colony.";

    public const string NoColonies = "No colony has been created yet.";

    public static string WorldClock(int day) => $"World clock: day {day}";

    public static string LookingOther(string colony) => colony;

    /// <summary>The words for a time speed byte: 0 paused, 1 normal, 2 fast, 3 superfast, 4 ultrafast.</summary>
    public static string SpeedWord(byte speed)
    {
        switch (speed)
        {
            case 0: return "paused";
            case 1: return "normal";
            case 2: return "fast";
            case 3: return "superfast";
            case 4: return "ultrafast";
            default: return Missing;
        }
    }

    public static string ClockAhead(int days) => $"{days} {(days == 1 ? "day" : "days")} ahead";

    public static string ClockBehind(int days) => $"{days} {(days == 1 ? "day" : "days")} behind";

    public static string RowTip(string colony, string speed, string clock) => $"{colony}: {speed}, {clock}";

    public static string LeftAgo(string ago) => $"left {ago}";

    /// <summary>"a moment ago", "12 minutes ago", "1 hour ago", "4 days ago".</summary>
    public static string Ago(TimeSpan span)
    {
        var minutes = (long)span.TotalMinutes;
        if (minutes < 1) return "a moment ago";
        if (minutes < 60) return Plural(minutes, "minute");
        var hours = minutes / 60;
        if (hours < 24) return Plural(hours, "hour");
        return Plural(hours / 24, "day");
    }

    private static string Plural(long n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")} ago";
}
