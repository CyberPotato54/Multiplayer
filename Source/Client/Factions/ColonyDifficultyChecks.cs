#nullable enable
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The checks at the top of the colony difficulty commands. They read the arguments and the def database only, so every client
/// reaches the same verdict from the same arguments: a missing part, a storyteller the picker does not list, and a def that is
/// not the object the def database holds under its name (a sender can name a def that only exists on its side, or a copy).
/// </summary>
public static class ColonyDifficultyChecks
{
    /// <summary>
    /// The refusal text, or null when the command may go on. <paramref name="multifaction"/> is the saved game rule:
    /// a game without colonies refuses everything. <paramref name="current"/> is the storyteller def the colony holds
    /// now (null when it has none): a change TO a def the picker does not list is refused, but the colony's own
    /// current def is allowed even when it is hidden, so a colony whose saved storyteller is hidden can still change
    /// its dials.
    /// </summary>
    public static string? Problem(bool multifaction, Faction? colony, StorytellerDef? def, DifficultyDef? difficultyDef, Difficulty? values,
        StorytellerDef? current)
    {
        // Colony difficulty exists only in a game with colonies; the flag is the saved game rule, so every client
        // agrees.
        if (!multifaction)
            return ColonyDifficultyTexts.NotMultifaction;

        if (colony == null || def == null || difficultyDef == null || values == null)
            return ColonyDifficultyTexts.IncompleteCommand;

        if (!def.listVisible && def != current)
            return ColonyDifficultyTexts.StorytellerNotListed;

        // Notify_DefChanged builds the comps from this list, after the def was assigned: a def without it must not get that far.
        if (def.comps == null)
            return ColonyDifficultyTexts.UnknownDef;

        if (!ReferenceEquals(DefDatabase<StorytellerDef>.GetNamedSilentFail(def.defName), def) ||
            !ReferenceEquals(DefDatabase<DifficultyDef>.GetNamedSilentFail(difficultyDef.defName), difficultyDef))
            return ColonyDifficultyTexts.UnknownDef;

        return null;
    }
}
