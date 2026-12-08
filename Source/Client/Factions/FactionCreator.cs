using Multiplayer.Common.Social;
using System;
using System.Collections.Generic;
using System.Linq;
using JetBrains.Annotations;
using Multiplayer.API;
using Multiplayer.Client.Guardrails;
using Multiplayer.Client.Patches;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

public static class FactionCreator
{
    private static Dictionary<int, List<Pawn>> pawnStore = new();
    public static bool generatingMap;
    public const string preventSpecialCalculationPathInGenTicksTicksAbs = "dummy";

    public static void ClearData()
    {
        pawnStore.Clear();
    }

    [SyncMethod(exposeParameters = new[] { 1 })]
    public static void SendPawn(int playerId, Pawn p)
    {
        pawnStore.GetOrAddNew(playerId).Add(p);
    }

    [SyncMethod]
    public static void ChangeFactionColor(Faction faction, Color color)
    {
        if (faction is not { IsPlayer: true })
            return;

        faction.color = color;
    }

    [SyncMethod]
    public static void CreateFaction(int playerId, FactionCreationData creationData)
    {
        var executingOnlyOnIssuer = TickPatch.currentExecutingCmdIssuedBySelf;

        // ODY-10: a scenario that the server blocks (The Gravship, while unsafe actions are off) starts no colony. A command
        // that names no scenario gets the world's scenario, which is judged by its saved parts (WorldScenarioBlock). The verdict
        // reads the command's own scenario, the world's scenario and the flag the world holds on every PC, so every PC refuses
        // alike and nothing is made. The pawns the issuer sent for this player are dropped so they do not join the next
        // creation. Only the issuer reads the message; the refusal itself runs on every PC.
        if (ScenarioGuard.Refuses(creationData.scenarioDef?.defName, UnsafeActions.Allowed,
                creationData.scenarioDef == null && WorldScenarioBlock.IsBlocked(Current.Game.Scenario)))
        {
            pawnStore.Remove(playerId);
            Log.Message(creationData.scenarioDef == null
                ? ScenarioTexts.RefusedNoScenarioLog
                : ScenarioTexts.RefusedLog(creationData.scenarioDef.defName));
            ShowRefusalToIssuer(executingOnlyOnIssuer);
            return;
        }

        // Two players who both pressed Create colony on one tile: the creator's window checks the tile only when its button is
        // pressed, so the second command finds the first colony's settlement there. Every PC refuses it alike (the tile is synced
        // world state), the pawns the issuer sent are dropped, and only the issuer reads the message.
        if (creationData.generateMap && SettleGuard.RefusesColonyTile(creationData.startingTile))
        {
            pawnStore.Remove(playerId);
            SettleGuard.TellTheIssuer(SettleTexts.ColonyTileRefusedMessage);
            return;
        }

        // The command runs under its issuer's faction, the same faction on every PC. The long event below runs after
        // the command has ended, outside any tick, where each PC has its own faction and that faction's world data
        // (research, story watcher, history). So the creation pushes each faction with its world data
        // (MpScope.PushFaction): the issuer's faction while it prepares and makes the new faction, then the new faction
        // while it generates the map and starts the colony (A157; design-sync 2a step 2).
        var issuerFaction = Faction.OfPlayer;

        LongEventHandler.QueueLongEvent(() =>
        {
            var scenario = creationData.scenarioDef?.scenario ?? Current.Game.Scenario;
            Map newMap = null;
            Faction newFaction;

            using (MpScope.PushFaction(issuerFaction))
            {
                PrepareGameInitData(playerId, scenario, executingOnlyOnIssuer, creationData.startingPossessions);

                newFaction = NewFactionWithIdeo(
                    PlayerText.NewColonyName(creationData.factionName),
                    creationData.factionColor,
                    scenario.playerFaction.factionDef,
                    creationData.chooseIdeoInfo
                );
            }

            if (creationData.generateMap)
                using (MpScope.PushFaction(newFaction))
                {
                    foreach (var pawn in StartingPawnUtility.StartingAndOptionalPawns)
                        pawn.ideo.SetIdeo(newFaction.ideos.PrimaryIdeo);

                    newMap = GenerateNewMap(creationData.startingTile, scenario, creationData.setupNextMapFromTickZero,
                        creationData.mapSize);
                }

            foreach (Map map in Find.Maps)
                foreach (var f in Find.FactionManager.AllFactions.Where(f => f.IsPlayer))
                    map.attackTargetsCache.Notify_FactionHostilityChanged(f, newFaction);

            using (MpScope.PushFaction(newFaction))
                InitNewGame(scenario);

            if (executingOnlyOnIssuer)
            {
                // Runs on the issuer only: e.g. archived dialogs take unique ids
                using var localOnly = LocalOnlyScope.Enter();

                ClearPortraitCacheFromPawnConfigPage();

                Current.Game.CurrentMap = newMap;

                Multiplayer.game.ChangeRealPlayerFaction(newFaction);

                InitLocalVisuals(scenario, newMap);

                // todo setting faction of self
                Multiplayer.Client.Send(new ClientSetFactionPacket(Multiplayer.session.playerId, newFaction.loadID));
                // The server's world gets the colony only through a join point. The set-faction packet goes first on
                // the same connection, so the server can match the request to it.
                Autosaving.SendCreatedRequest();
            }
        }, "GeneratingMap", doAsynchronously: true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
    }

    private static void ClearPortraitCacheFromPawnConfigPage()
    {
        PortraitsCache.Clear();
    }

    private static void InitLocalVisuals(Scenario scenario, Map generatedMap)
    {
        // TODO #587: There may be other logical ScenParts (e.g., ScenPart_StartingResearch) that
        // need to be executed by all players in the game.
        var onlyVisualScenParts = new HashSet<Type>() { typeof(ScenPart_GameStartDialog) };

        // Only the creating PC runs these parts. ScenPart_GameStartDialog makes an ArchivedDialog, which takes an id
        // from the shared counter and is archived in the current history. With local ids the dialog takes a negative
        // id and ArchiveAddPatch keeps it out of the archive, so the game start dialog stays on screen only (A157).
        var prevLocalIds = UniqueIdsPatch.useLocalIdsOverride;
        UniqueIdsPatch.useLocalIdsOverride = true;
        try
        {
            PostGameStart(scenario, onlyVisualScenParts);
        }
        finally
        {
            UniqueIdsPatch.useLocalIdsOverride = prevLocalIds;
        }

        CameraJumper.TryJump(MapGenerator.playerStartSpotInt, generatedMap);
    }

    private static Map GenerateNewMap(PlanetTile tile, Scenario scenario, bool setupNextMapFromTickZero, int size)
    {
        // The size travels in the command; the command decides an out-of-range size alike on every PC (design-sync 2c).
        var mapSize = MapSizeRules.InCommand(size);

        // This has to be null, otherwise, during map generation, Faction.OfPlayer returns it which breaks FactionContext
        Find.GameInitData.playerFaction = null;

        // PrepForMapGen adds the custom xenotypes of the static starting pawn requests, which only the creating PC
        // holds. Every PC clears them, so the world's list stays the same everywhere. The pawns keep their genes.
        // The list is put back afterwards, because another player on this PC may be in the middle of creating a colony.
        var startingRequests = StartingPawnUtility.StartingAndOptionalPawnGenerationRequests;
        var savedRequests = new List<PawnGenerationRequest>(startingRequests);
        startingRequests.Clear();
        try
        {
            Find.GameInitData.PrepForMapGen();
        }
        finally
        {
            startingRequests.Clear();
            startingRequests.AddRange(savedRequests);
        }

        // ScenPart_PlayerFaction --> PreMapGenerate

        Settlement settlement = (Settlement)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Settlement);
        settlement.Tile = tile;
        settlement.SetFaction(Faction.OfPlayer);
        Find.WorldObjects.Add(settlement);

        // ^^^^ Duplicate Code here ^^^^
        Scenario prevScenario = Find.Scenario;
        PlanetTile prevStartingTile = Find.GameInfo.startingTile;

        Current.Game.Scenario = scenario;
        Find.GameInfo.startingTile = tile;
        Find.GameInitData.startingTile = tile;

        MapSetup.SetupNextMapFromTickZero = setupNextMapFromTickZero;

        generatingMap = true;

        try
        {
            Map map = GetOrGenerateMapUtility.GetOrGenerateMap(
                tile,
                new IntVec3(mapSize, 1, mapSize),
                null
            );

            return map;
        }
        finally
        {
            generatingMap = false;
            Current.Game.Scenario = prevScenario;
            Find.GameInfo.startingTile = prevStartingTile;
            Find.GameInitData.startingTile = prevStartingTile;
        }
    }

    // The refusal runs on every PC; only the player who issued the creation reads its message.
    private static void ShowRefusalToIssuer(bool executingOnlyOnIssuer)
    {
        if (!executingOnlyOnIssuer) return;
        Messages.Message(ScenarioTexts.GravshipBlocked, MessageTypeDefOf.RejectInput, historical: false);
    }

    private static void InitNewGame(Scenario scenario)
    {
        PawnUtility.GiveAllStartingPlayerPawnsThought(ThoughtDefOf.NewColonyOptimism);

        ResearchUtility.ApplyPlayerStartingResearch();

        // TODO #587: There may be other only visual ScenParts (e.g., ScenPart_GameStartDialog) that only need to
        // be executed by the local client (the issuer/creator of the new faction).
        PostGameStart(scenario, new HashSet<Type>() { typeof(ScenPart_StartingResearch) });

        // Initialize anomaly. Since the Anomaly comp is currently shared by all players,
        // we need to ensure that any new factions have access to anomaly research if
        // anomaly content was started.
        Find.ResearchManager.Notify_MonolithLevelChanged(Find.Anomaly.Level);

        // Vanilla makes this call from Game.FinalizeInit; a colony created in a running game never reached it, so its
        // Scarification and Blinding obligations waited for a member event. Faction.OfPlayer is the pushed new colony.
        // IdeoDialogBlind makes vanilla's believer count read no Dialog_ConfigureIdeo window (the Archonexus colony move's
        // dialog, open on one PC at most), so the result is the same on every PC.
        if (ModsConfig.IdeologyActive && !Find.IdeoManager.classicMode && Faction.OfPlayer.ideos != null)
            foreach (var ideo in Faction.OfPlayer.ideos.AllIdeos)
                IdeoDialogBlind.NotifyGameStarted(ideo);
    }

    private static void PostGameStart(Scenario scenario, IEnumerable<Type> scenPartTypesToInvoke)
    {
        foreach (ScenPart part in scenario.AllParts)
        {
            if (scenPartTypesToInvoke.Contains(part.GetType()))
            {
                part.PostGameStart();
            }
        }
    }

    private static void PrepareGameInitData(int sessionId, Scenario scenario, bool self, List<ThingDefCount> startingPossessions)
    {
        // The creating client keeps the InitData its pages made, unless a join point reloaded its game between the
        // click and this command (audit R6): then it builds the one every other client builds.
        if (!self || Current.Game.InitData == null)
        {
            Current.Game.InitData = new GameInitData()
            {
                startingPawnCount = GetStartingPawnsCountForScenario(scenario),
                gameToLoad = preventSpecialCalculationPathInGenTicksTicksAbs
            };
        }

        if (pawnStore.TryGetValue(sessionId, out var pawns))
        {
            Pawn firstPawn = pawns.First();

            GameInitData gameInitData = Current.Game.InitData;
            gameInitData.startingAndOptionalPawns = pawns;
            gameInitData.startingPossessions = new Dictionary<Pawn, List<ThingDefCount>>();

            foreach (var pawn in pawns)
            {
                gameInitData.startingPossessions[pawn] = new List<ThingDefCount>();
            }

            foreach (var possesion in startingPossessions)
            {
                gameInitData.startingPossessions[firstPawn].Add(possesion);
            }

            pawnStore.Remove(sessionId);
        }
    }

    /// <summary>
    /// The storyteller a new colony starts from: the spectator's, the world default. Null when the spectator has no data yet
    /// (a world from before the spectator existed), which gives the storyteller of the faction in context, as before.
    /// </summary>
    private static Storyteller WorldDefault()
    {
        var comp = Multiplayer.WorldComp;
        var spectator = comp.spectatorFaction;
        if (spectator != null && comp.factionData.TryGetValue(spectator.loadID, out var data))
            return data.storyteller;

        return null;
    }

    private static Faction NewFactionWithIdeo(string name, Color color, FactionDef def, IdeologyData chooseIdeoInfo)
    {
        var faction = new Faction
        {
            loadID = Find.UniqueIDsManager.GetNextFactionID(),
            def = def,
            Name = name,
            color = color,
            hidden = true,
        };

        faction.ideos = new FactionIdeosTracker(faction);

        if (!ModsConfig.IdeologyActive || Find.IdeoManager.classicMode || chooseIdeoInfo.SelectedIdeo == null)
        {
            faction.ideos.SetPrimary(Faction.OfPlayer.ideos.PrimaryIdeo);
        }
        else
        {
            var newIdeo = GenerateIdeo(def, chooseIdeoInfo);
            faction.ideos.SetPrimary(newIdeo);
            Find.IdeoManager.Add(newIdeo);
        }

        foreach (Faction other in Find.FactionManager.AllFactionsListForReading)
            faction.TryMakeInitialRelationsWith(other);

        Find.FactionManager.AddKeepingOfPlayer(faction);

        var newWorldFactionData = FactionWorldData.New(faction.loadID, WorldDefault());
        Multiplayer.WorldComp.factionData[faction.loadID] = newWorldFactionData;
        newWorldFactionData.ReassignIds();

        // Add new faction to all maps (the new map is handled by map generation code)
        foreach (Map map in Find.Maps)
            MapSetup.InitNewFactionData(map, faction);

        foreach (var f in Find.FactionManager.AllFactions.Where(f => f.IsPlayer))
            if (f != faction)
                faction.SetRelation(new FactionRelation(f, FactionRelationKind.Neutral));

        return faction;
    }

    // The new faction's def decides the structures a Random structure draws from and the culture of the ideoligion,
    // the same def on every client. It is the def of the scenario the command carries, so a tribal start gets a tribal
    // culture (design-sync 2a step 3).
    // The generation picks the icon and colour inside this long event's random state (SeedIdeoIconInLongEvents, A178).
    // The hidden rituals and the style frequencies the generation leaves out are added by each client's first load of
    // the world (Ideo.ExposeData, IdeoStyleTracker.ExposeData). That load draws from SeedGameLoad's Rand.Seed = 1 and
    // the saved id counters, so every client adds the same.
    private static Ideo GenerateIdeo(FactionDef def, IdeologyData chooseIdeoInfo)
    {
        List<MemeDef> list = PresetMemes(chooseIdeoInfo.SelectedIdeo.memes, chooseIdeoInfo.SelectedStructure, def);

        Ideo ideo = IdeoGenerator.GenerateIdeo(new IdeoGenerationParms(def, forceNoExpansionIdeo: false, null, null, list,
            chooseIdeoInfo.SelectedIdeo.classicPlus, forceNoWeaponPreference: true));
        new Page_ChooseIdeoPreset { selectedStyles = chooseIdeoInfo.SelectedStyles }.ApplySelectedStylesToIdeo(ideo);

        return ideo;
    }

    // The preset's memes with one structure (RI-1). Same rule as vanilla Page_ChooseIdeoPreset.DoPreset (decompile
    // :533-546), with the new faction's def: a chosen structure replaces the preset's own, and Random draws a structure
    // only when the preset has none (Void Followers carries Structure_Archist). A preset without a structure draws as
    // before. The preset's list is not changed.
    internal static List<MemeDef> PresetMemes(List<MemeDef> presetMemes, MemeDef selectedStructure, FactionDef def)
    {
        var list = presetMemes.ToList();

        if (selectedStructure != null)
        {
            list.RemoveAll(m => m.category == MemeCategory.Structure);
            list.Add(selectedStructure);
        }
        else if (!list.Any(m => m.category == MemeCategory.Structure) &&
                 DefDatabase<MemeDef>.AllDefsListForReading
                     .Where(m => m.category == MemeCategory.Structure && IdeoUtility.IsMemeAllowedFor(m, def))
                     .TryRandomElement(out var result))
            list.Add(result);

        return list;
    }

    public static int GetStartingPawnsCountForScenario(Scenario scenario)
    {
        foreach (ScenPart part in scenario.AllParts)
        {
            if (part is ScenPart_ConfigPage_ConfigureStartingPawnsBase startingPawnsConfig)
            {
                return startingPawnsConfig.TotalPawnCount;
            }
        }

        MpLog.Error("No starting pawns config found to access startingPawnCount");

        return 0;
    }
}
public record FactionCreationData : ISyncSimple
{
    public string factionName;
    public PlanetTile startingTile;
    public Color factionColor;
    [CanBeNull] public ScenarioDef scenarioDef;
    public IdeologyData chooseIdeoInfo;
    public bool generateMap;
    public List<ThingDefCount> startingPossessions;
    public bool setupNextMapFromTickZero;
    public int mapSize;
}
