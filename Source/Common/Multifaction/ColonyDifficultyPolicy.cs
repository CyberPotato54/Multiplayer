#nullable enable
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The three owner decisions of colony difficulty, each kept in one named place so a change is one edit. The working defaults
/// are the plan's recommendations; the owner may overrule them.
/// <list type="number">
/// <item>Default mode: <see cref="DefaultMode"/>.</item>
/// <item>Which dials are shared by the whole world: <see cref="WorldWideDials"/> and <see cref="AnomalyPlaystyleIsWorldWide"/>.
/// Every other dial of the picker belongs to the colony.</item>
/// <item>A map follows its owner's dials, caravans and temporary maps follow the world default: <c>AsyncTimeComp.PreContext</c>
/// pushes <c>map.ParentFaction</c> for a player faction and the spectator otherwise, for the ticks of the map; and the map
/// generation that runs in a queued long event, outside any tick, installs the same owner's world data
/// (<c>MapGenFactionPatch</c>, by <see cref="MapGenOwnerRule"/>). So it has no switch here; the reader table in
/// docs/maintainer-ops.md names every reader of it.</item>
/// </list>
/// </summary>
public static class ColonyDifficultyPolicy
{
    /// <summary>The mode of a new world when nothing else says (the server key <c>colonyDifficulty</c> defaults to it).</summary>
    public const ColonyDifficultyMode DefaultMode = ColonyDifficultyMode.Free;

    /// <summary>
    /// The public fields of <c>Difficulty</c> that every colony holds at the world default's value. Classic mortars: the recipe
    /// ingredient lists are shared def data that depend on it.
    /// </summary>
    public static readonly IReadOnlyList<string> WorldWideDials = new[] { "classicMortars" };

    /// <summary>
    /// The Anomaly playstyle (one monolith per world, and the game does not let it change in game) is copied from the colony's
    /// current storyteller and fixed when the colony is made.
    /// </summary>
    public const bool AnomalyPlaystyleIsWorldWide = true;

    public static bool IsWorldWide(string field)
    {
        foreach (var dial in WorldWideDials)
            if (dial == field) return true;

        return false;
    }
}
