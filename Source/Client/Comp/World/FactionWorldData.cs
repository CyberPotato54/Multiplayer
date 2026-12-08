using Multiplayer.Client.Factions;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

public class FactionWorldData : IExposable
{
    public int factionId;

    public ResearchManager researchManager;
    public OutfitDatabase outfitDatabase;
    public DrugPolicyDatabase drugPolicyDatabase;
    public FoodRestrictionDatabase foodRestrictionDatabase;
    public PlaySettings playSettings;

    public History history;
    public Storyteller storyteller;
    public StoryWatcher storyWatcher;

    public FactionWorldData() { }

    public void ExposeData()
    {
        Scribe_Values.Look(ref factionId, "factionId");

        Scribe_Deep.Look(ref researchManager, "researchManager");
        Scribe_Deep.Look(ref drugPolicyDatabase, "drugPolicyDatabase");
        Scribe_Deep.Look(ref outfitDatabase, "outfitDatabase");
        Scribe_Deep.Look(ref foodRestrictionDatabase, "foodRestrictionDatabase");
        Scribe_Deep.Look(ref playSettings, "playSettings");

        Scribe_Deep.Look(ref history, "history");
        Scribe_Deep.Look(ref storyteller, "storyteller");
        Scribe_Deep.Look(ref storyWatcher, "storyWatcher");

        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            researchManager ??= new ResearchManager();
            drugPolicyDatabase ??= new DrugPolicyDatabase();
            outfitDatabase ??= new OutfitDatabase();
            foodRestrictionDatabase ??= new FoodRestrictionDatabase();
            playSettings ??= new PlaySettings();

            history ??= new History();
            storyteller ??= NewStoryteller(Find.Storyteller);
            storyWatcher ??= new StoryWatcher();
        }
    }

    public void ReassignIds()
    {
        foreach (DrugPolicy p in drugPolicyDatabase.policies)
            p.id = Find.UniqueIDsManager.GetNextThingID();

        foreach (ApparelPolicy o in outfitDatabase.outfits)
            o.id = Find.UniqueIDsManager.GetNextThingID();

        foreach (FoodPolicy o in foodRestrictionDatabase.foodRestrictions)
            o.id = Find.UniqueIDsManager.GetNextThingID();
    }

    /// <summary>
    /// A storyteller with the def and the dials of <paramref name="source"/> and no object shared with it. The constructor of
    /// <c>Storyteller</c> keeps the <c>Difficulty</c> it is given, so the dials are copied first.
    /// </summary>
    private static Storyteller NewStoryteller(Storyteller source) =>
        new Storyteller(source.def, source.difficultyDef, DifficultyCopy.Of(source.difficulty, source.difficultyDef));

    /// <summary>
    /// The data of a new faction. <paramref name="source"/> is the storyteller its own storyteller starts from (the world
    /// default, the spectator's), or null for the current one. Nothing is shared with the source.
    /// </summary>
    public static FactionWorldData New(int factionId, Storyteller source = null)
    {
        source ??= Find.Storyteller;

        return new FactionWorldData()
        {
            factionId = factionId,

            researchManager = new ResearchManager(),
            drugPolicyDatabase = new DrugPolicyDatabase(),
            outfitDatabase = new OutfitDatabase(),
            foodRestrictionDatabase = new FoodRestrictionDatabase(),
            playSettings = new PlaySettings(),

            history = new History(),
            storyteller = NewStoryteller(source),
            storyWatcher = new StoryWatcher()
        };
    }

    public static FactionWorldData FromCurrent(int factionId)
    {
        return new FactionWorldData()
        {
            factionId = factionId == int.MinValue ? Faction.OfPlayer.loadID : factionId,

            researchManager = Find.ResearchManager,
            drugPolicyDatabase = Current.Game.drugPolicyDatabase,
            outfitDatabase = Current.Game.outfitDatabase,
            foodRestrictionDatabase = Current.Game.foodRestrictionDatabase,
            playSettings = Current.Game.playSettings,

            history = Find.History,
            storyteller = Find.Storyteller,
            storyWatcher = Find.StoryWatcher
        };
    }
}
