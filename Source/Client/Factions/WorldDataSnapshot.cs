using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The references MultiplayerWorldComp.SetFaction swaps on the game, taken as they are and put back as they were. Used where
/// a colony's data is installed for a stretch of code with no PushFaction/PopFaction pair (the pop restores nothing when the
/// faction pushed was null or the acting one). Keep the fields in step with SetFaction (MapGenOwnerWiringTest compares them).
/// </summary>
public readonly struct WorldDataSnapshot
{
    private readonly ResearchManager researchManager;
    private readonly DrugPolicyDatabase drugPolicyDatabase;
    private readonly OutfitDatabase outfitDatabase;
    private readonly FoodRestrictionDatabase foodRestrictionDatabase;
    private readonly PlaySettings playSettings;
    private readonly History history;
    private readonly Storyteller storyteller;
    private readonly StoryWatcher storyWatcher;

    private WorldDataSnapshot(Game game)
    {
        researchManager = game.researchManager;
        drugPolicyDatabase = game.drugPolicyDatabase;
        outfitDatabase = game.outfitDatabase;
        foodRestrictionDatabase = game.foodRestrictionDatabase;
        playSettings = game.playSettings;
        history = game.history;
        storyteller = game.storyteller;
        storyWatcher = game.storyWatcher;
    }

    public static WorldDataSnapshot Capture() => Current.Game == null ? default : new WorldDataSnapshot(Current.Game);

    /// <summary>Puts back the saved references. Does nothing for a default snapshot (taken with no game).</summary>
    public void Restore()
    {
        var game = Current.Game;
        if (game == null || storyteller == null && researchManager == null) return;

        game.researchManager = researchManager;
        game.drugPolicyDatabase = drugPolicyDatabase;
        game.outfitDatabase = outfitDatabase;
        game.foodRestrictionDatabase = foodRestrictionDatabase;
        game.playSettings = playSettings;
        game.history = history;
        game.storyteller = storyteller;
        game.storyWatcher = storyWatcher;
    }
}
