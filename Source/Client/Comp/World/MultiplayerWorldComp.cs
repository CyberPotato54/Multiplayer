using RimWorld;
using RimWorld.Planet;
using System.Collections.Generic;
using System.Linq;
using Verse;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Saving;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;

namespace Multiplayer.Client;

public class MultiplayerWorldComp : IHasSessionData
{
    // SortedDictionary to ensure determinism
    public SortedDictionary<int, FactionWorldData> factionData = new();

    public World world;

    public TileTemperaturesComp uiTemperatures;
    public List<MpTradeSession> trading = new(); // Should only be modified from MpTradeSession in PostAdd/Remove and ExposeData
    public SessionManager sessionManager = new(null);
    public VisitLinkComp visitLinks = new();
    public QuestOwnerComp questOwners = new();
    public ColonyOnceComp colonyOnce = new();
    public QuestHandOffComp questHandOffs = new();
    public PawnClaimComp pawnClaims = new();
    public ColonyDifficultyComp colonyDifficulty = new();
    public ColonyStampComp colonyStamps = new();

    // The spectator-only marks (spec 6.8, W5), written by ArchiveRouting.TryRedirect inside ticks and commands.
    public SpectatorNewsMarks spectatorOnlyNews = new();

    // The saved marks. The list holds values only while ExposeSpectatorOnlyNews runs.
    private List<string> savedSpectatorOnlyNews;

    // The answered letters (W5 safety, lead ruling 2a), written only by letter-choice commands (LetterAnswers).
    public AnsweredLetters answeredLetters = new();

    // The saved ids. The list holds values only while ExposeAnsweredLetters runs.
    private List<int> savedAnsweredLetters;

    public Faction spectatorFaction;

    private int currentFactionId;

    public MultiplayerWorldComp(World world)
    {
        this.world = world;
        uiTemperatures = new TileTemperaturesComp(world);
    }

    // Called from AsyncWorldTimeComp.ExposeData (for backcompat)
    public void ExposeData()
    {
        ExposeFactionData();
        visitLinks.Expose();
        questOwners.Expose();
        ExposeSpectatorOnlyNews();
        ExposeAnsweredLetters();
        questHandOffs.Expose();
        pawnClaims.Expose();
        colonyDifficulty.Expose();
        colonyStamps.Expose();
        colonyOnce.Expose();
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            colonyDifficulty.DropMissingFactions();

        sessionManager.ExposeSessions();
        // Ensure a pause lock session exists if there's any pause locks registered
        if (!PauseLockSession.pauseLocks.NullOrEmpty() && Scribe.mode == LoadSaveMode.PostLoadInit)
            sessionManager.AddSession(new PauseLockSession(null));

        DoBackCompat();

        // The load step of colony difficulty: after the back-compat (which may add the spectator) and with every faction's
        // storyteller loaded, so every client that loads holds the world-wide dials the running clients hold live.
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            ColonyDifficulty.PinAfterLoad(this);
    }

    // Saved right after the quest owners, under the label "spectatorOnlyNews". The world comp is read with Scribe_Deep in
    // LoadingVars, so this also runs in ResolvingCrossRefs and PostLoadInit. A list reads empty there, so only Saving
    // writes the marks and only LoadingVars reads them, as QuestOwnerComp does. A save without the node has no marks.
    private void ExposeSpectatorOnlyNews()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            savedSpectatorOnlyNews = spectatorOnlyNews.ToSaved();

        Scribe_Collections.Look(ref savedSpectatorOnlyNews, "spectatorOnlyNews", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            spectatorOnlyNews = SpectatorNewsMarks.FromSaved(savedSpectatorOnlyNews);

        savedSpectatorOnlyNews = null;
    }

    // Saved right after the spectator-only marks, under the label "answeredLetters", in the same way: only Saving writes
    // the ids and only LoadingVars reads them. A save without the node has no answered letters.
    private void ExposeAnsweredLetters()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
            savedAnsweredLetters = answeredLetters.ToSaved();

        Scribe_Collections.Look(ref savedAnsweredLetters, "answeredLetters", LookMode.Value);

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            answeredLetters = AnsweredLetters.FromSaved(savedAnsweredLetters);

        savedAnsweredLetters = null;
    }

    private void DoBackCompat()
    {
        if (Scribe.mode != LoadSaveMode.PostLoadInit)
            return;

        if (spectatorFaction == null)
        {
            void AddSpectatorFaction()
            {
                spectatorFaction = HostUtil.AddNewFaction("Spectator", FactionDefOf.PlayerColony);

                factionData[spectatorFaction.loadID] = FactionWorldData.New(spectatorFaction.loadID);
                factionData[spectatorFaction.loadID].ReassignIds();

                foreach (var map in Find.Maps)
                    MapSetup.InitNewFactionData(map, spectatorFaction);
            }

            void RemoveOpponentFaction()
            {
                // Test faction left in by mistake in version 0.7
                var opponent =
                    Find.FactionManager.AllFactions.FirstOrDefault(f => f.Name == "Opponent" && f.IsPlayer);

                if (opponent is not null)
                {
                    opponent.RemoveAllRelations();
                    Find.FactionManager.allFactions.Remove(opponent);
                    Log.Warning("Multiplayer removed dummy Opponent faction");
                }
            }

            AddSpectatorFaction();
            RemoveOpponentFaction();
        }

        // Fix old save files by ensuring all factions have access to Anomaly research if
        // it was enabled. This needs to be done since Anomaly state is shared by all players.
        var anomaly = Find.Anomaly;
        // Don't use anomaly.Level, as it'll return 0 due to monolith not being
        // spawned. If we want to include that check then we'd need to move this
        // code into a postfix to Building_VoidMonolith:SpawnSetup.
        if (anomaly.level > 0 && anomaly.monolith != null)
        {
            foreach (var (_, data) in factionData)
                data.researchManager.Notify_MonolithLevelChanged(anomaly.level);
        }
    }

    private void ExposeFactionData()
    {
        Scribe_References.Look(ref spectatorFaction, "spectatorFaction");

        if (Scribe.mode == LoadSaveMode.Saving)
        {
            int currentFactionId = GetFactionId(Find.ResearchManager);
            Scribe_Custom.LookValue(currentFactionId, "currentFactionId");

            var savedFactionData = new SortedDictionary<int, FactionWorldData>(factionData);
            savedFactionData.Remove(currentFactionId);

            Scribe_Custom.LookValueDeep(ref savedFactionData, "factionData");
        }
        else
        {
            // The faction whose data is currently set
            Scribe_Values.Look(ref currentFactionId, "currentFactionId");

            Scribe_Custom.LookValueDeep(ref factionData, "factionData");
            factionData ??= new SortedDictionary<int, FactionWorldData>();
        }

        if (Scribe.mode == LoadSaveMode.LoadingVars && Multiplayer.session != null && Multiplayer.game != null)
        {
            Multiplayer.game.myFactionLoading =
                FactionMoves.PlayerFactionOrNull(Multiplayer.session.myFactionId) ?? spectatorFaction;
        }

        if (Scribe.mode == LoadSaveMode.LoadingVars)
        {
            // Game manager order?
            factionData[currentFactionId] = FactionWorldData.FromCurrent(currentFactionId);
        }
    }

    public void WriteSessionData(ByteWriter writer)
    {
        sessionManager.WriteSessionData(writer);
    }

    public void ReadSessionData(ByteReader data)
    {
        sessionManager.ReadSessionData(data);
    }

    public void TickWorldSessions()
    {
        sessionManager.TickSessions();
    }

    public void RemoveTradeSession(MpTradeSession session)
    {
        // Cleanup and removal from `trading` field is handled in PostRemoveSession
        sessionManager.RemoveSession(session);
    }

    // Keep the fields in step with WorldDataSnapshot, which puts back what this swaps.
    public void SetFaction(Faction faction)
    {
        if (!factionData.TryGetValue(faction.loadID, out FactionWorldData data))
            return;

        Game game = Current.Game;
        game.researchManager = data.researchManager;
        game.drugPolicyDatabase = data.drugPolicyDatabase;
        game.outfitDatabase = data.outfitDatabase;
        game.foodRestrictionDatabase = data.foodRestrictionDatabase;
        game.playSettings = data.playSettings;

        game.history = data.history;
        game.storyteller = data.storyteller;
        game.storyWatcher = data.storyWatcher;
    }

    public void DirtyColonyTradeForMap(Map map)
    {
        if (map == null) return;
        foreach (MpTradeSession session in trading)
            if (session.playerNegotiator.Map == map)
                session.deal.recacheColony = true;
    }

    public void DirtyTraderTradeForTrader(ITrader trader)
    {
        if (trader == null) return;
        foreach (MpTradeSession session in trading)
            if (session.trader == trader)
                session.deal.recacheTrader = true;
    }

    public void DirtyTradeForSpawnedThing(Thing t)
    {
        if (t is not { Spawned: true }) return;
        foreach (MpTradeSession session in trading)
            if (session.playerNegotiator.Map == t.Map)
                session.deal.recacheThings.Add(t);
    }

    public bool AnyTradeSessionsOnMap(Map map)
    {
        foreach (MpTradeSession session in trading)
            if (session.playerNegotiator.Map == map)
                return true;
        return false;
    }

    public int GetFactionId(ResearchManager researchManager)
    {
        return factionData.First(kv => kv.Value.researchManager == researchManager).Key;
    }

    public override string ToString()
    {
        return $"{nameof(MultiplayerWorldComp)}_{world}";
    }
}
