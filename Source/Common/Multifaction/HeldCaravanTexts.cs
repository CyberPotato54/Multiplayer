namespace Multiplayer.Common.Multifaction;

/// <summary>The words of the lock and the inspect line of a held caravan or a set of pods in flight.</summary>
public static class HeldCaravanTexts
{
    public static string Marker(string? colony) =>
        $"Held while the players of {Name(colony)} are away. This caravan does not travel, eat, get hungry, bleed or rot, and no new event is aimed at it. " +
        "Days on the calendar still count for it. It waits until they play again or an admin releases the colony.";

    public static string MarkerPods(string? colony) =>
        $"Held while the players of {Name(colony)} are away. These transport pods stay where they are until they play again " +
        "or an admin releases the colony.";

    public static string InspectLine(string? colony) => $"Held: the players of {Name(colony)} are away. It does not travel, eat, get hungry or bleed.";

    private static string Name(string? colony) =>
        string.IsNullOrWhiteSpace(colony) ? HeldTexts.ThisColony : colony!.Trim();
}
