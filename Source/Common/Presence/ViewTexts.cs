namespace Multiplayer.Common.Presence;

/// <summary>The toasts of the view that comes back after a heal reload, a reconnect or a rejoin.</summary>
public static class ViewTexts
{
    public const string BackOnWorld = "Back at the world map.";

    public const string ColonyPaused = "Your colony is paused. Press play to go on.";

    public const string ColonyHeld = "Your colony is held.";

    public static string BackOnMap(string map) => $"Back where you were: {map}.";

    public static string BackWithSelected(string map, string name) => $"Back where you were: {map}. {name} is selected.";

    public static string Reconnected(int seconds) => $"Reconnected after {seconds} {(seconds == 1 ? "second" : "seconds")}.";

    /// <summary>The reconnect toast with the view line after it: "Reconnected after 40 seconds. Back where you were: Home."</summary>
    public static string JoinedBack(int seconds, string back) => $"{Reconnected(seconds)} {back}";
}
