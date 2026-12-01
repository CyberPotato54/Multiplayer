namespace Multiplayer.Common.Presence;

/// <summary>The lines that say what limits the game speed. Each is one reason of SpeedReason.</summary>
public static class SpeedTexts
{
    public const string SessionPause = "Paused by a window that is open (a trade, a caravan or a dialog).";

    public const string Held = "Paused: nobody plays this colony and the server holds it.";

    public const string ForcedNormal = "Capped to normal for a short time after a big event.";

    public static string LinkedCap(string colony) => $"Capped by a linked colony: {colony}'s map runs slower.";

    /// <summary>The server slows the game because a player is behind. who is a name, or null for the viewer.</summary>
    public static string ServerSlowed(int percent, string? who, int ticksBehind)
    {
        var tail = ticksBehind > 0
            ? $"{(who == null ? "your game is" : who + " is")} {Ticks(ticksBehind)} behind"
            : $"{(who == null ? "your game is" : who + "'s game is")} the slowest";
        return $"The server runs at {percent}% speed because {tail}.";
    }

    public static string ViewerBehind(int ticksBehind) =>
        $"Your game is {Ticks(ticksBehind)} behind the server. It catches up by itself.";

    private static string Ticks(int n) => $"{n} {(n == 1 ? "tick" : "ticks")}";
}
