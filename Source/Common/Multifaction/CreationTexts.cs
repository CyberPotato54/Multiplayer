namespace Multiplayer.Common.Multifaction;

/// <summary>The texts that the fork adds to the Create Faction tab, as literal English (design-sync 2a step 6).
/// </summary>
public static class CreationTexts
{
    /// <summary>The line under the scenario button: the picked scenario sets the new colony's start (pawns, items,
    /// research, arrival, map), and the world's scenario sets the ongoing rules for every colony.</summary>
    public static string ScenarioNote(string worldScenario) =>
        "Your scenario sets your start. The world's rules come from " + worldScenario + ".";

    /// <summary>The label of the map size row (design-sync 2c).</summary>
    public const string MapSizeLabel = "Map size";

    /// <summary>The line under the map size row.</summary>
    public const string MapSizeNote = "A smaller map runs faster on every PC.";

    /// <summary>One size in the map size menu and on its button.</summary>
    public static string MapSizeOption(int size) => size + " x " + size;
}
