#nullable enable
using System.Collections.Generic;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

public static partial class ColonyDifficulty
{
    /// <summary>
    /// True when the game was hosted with colonies (multifaction), from the saved game rule: the same on every
    /// client, and readable already while a save loads (the game comp is read before the world comp). Colony
    /// difficulty exists only then; a game without colonies behaves as 0.1.2 did.
    /// </summary>
    public static bool MultifactionOn() => Multiplayer.game?.gameComp is { multifaction: true };

    /// <summary>
    /// The one rule for the world-wide dials (<see cref="ColonyDifficultyPolicy.WorldWideDials"/>): each is written into
    /// <paramref name="colony"/> in place from <paramref name="source"/>. Only for a difficulty that no storyteller holds yet (the
    /// normalised one of a command). The command's source is the world default's difficulty, or, when there is no world default,
    /// the colony's own current difficulty (the dial then keeps its value and never takes the command's). True when a dial changed.
    /// </summary>
    public static bool PinWorldWideDials(Difficulty colony, Difficulty source)
    {
        if (ReferenceEquals(colony, source)) return false;

        var changed = false;
        foreach (var name in ColonyDifficultyPolicy.WorldWideDials)
        {
            var field = typeof(Difficulty).GetField(name);
            if (field == null) continue;

            var value = field.GetValue(source);
            if (Equals(field.GetValue(colony), value)) continue;

            field.SetValue(colony, value);
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// The same rule for a storyteller that is installed. The game's cost list caches (<c>CostListForDifficulty</c>,
    /// <c>CostListCalculator</c>) are keyed by the <c>Difficulty</c> reference, so a dial edited in place stays invisible to them
    /// on a client whose cache points at that object. When a dial differs, the storyteller therefore gets a new copy of its
    /// difficulty with the pinned values (the <c>Storyteller</c> object itself is never replaced), and when no dial differs nothing
    /// is touched. Every client holds the new reference, so each cache refreshes on its next read, on a running client and on one
    /// that loaded the same save alike.
    /// </summary>
    public static bool PinInstalledWorldWideDials(Storyteller colony, Difficulty source)
    {
        if (ReferenceEquals(colony.difficulty, source)) return false;

        var copy = DifficultyCopy.Of(colony.difficulty, colony.difficultyDef);
        if (!PinWorldWideDials(copy, source)) return false;

        colony.difficulty = copy;
        return true;
    }

    /// <summary>
    /// Every colony's storyteller takes the world-wide dials from the world default's, then the recipe ingredients are rebuilt under
    /// the world default. Used by the change of the world default and by the load step. Without a world default nothing changes.
    /// </summary>
    public static void PinEveryColony(IEnumerable<Storyteller> colonies, Storyteller? worldDefault)
    {
        if (!MultifactionOn()) return;
        if (worldDefault == null) return;

        foreach (var colony in colonies)
            if (colony != null && !ReferenceEquals(colony, worldDefault))
                PinInstalledWorldWideDials(colony, worldDefault.difficulty);

        ResetRecipesUnder(worldDefault);
    }

    /// <summary>
    /// The recipes are def-global and read <c>Find.Storyteller.difficulty.classicMortars</c>. They are rebuilt with the world
    /// default's storyteller installed, so the result does not depend on the colony a client has installed. Only the game's
    /// storyteller reference is swapped and put back, with no faction context pushed (this also runs in the middle of a load).
    /// </summary>
    public static void ResetRecipesUnder(Storyteller worldDefault)
    {
        var game = Current.Game;
        var previous = game.storyteller;
        game.storyteller = worldDefault;
        try
        {
            RecipeDefGenerator.ResetRecipeIngredientsForDifficulty();
        }
        finally
        {
            game.storyteller = previous;
        }
    }
}
