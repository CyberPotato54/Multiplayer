using System;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client;

[HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap))]
public static class MapSetup
{
    public static bool SetupNextMapFromTickZero;

    static void Prefix(ref Action<Map> extraInitBeforeContentGen, ref GameInitData __state)
    {
        if (Multiplayer.Client == null) return;
        extraInitBeforeContentGen += map => SetupMap(map);

        // Game.InitData can differ between clients: the "Create faction" pages set it on the creating client from the
        // Settle click until the next reload, and CreateFaction sets it on every client that ran it. Map generation
        // reads it (WeatherDecider.StartInitialWeather, the starting pawns' thoughts in Scenario.PostMapGenerate), so
        // any map generated outside CreateFaction must not see it, or that map differs between clients.
        if (!FactionCreator.generatingMap && Current.Game != null)
        {
            __state = Current.Game.InitData;
            Current.Game.InitData = null;
        }
    }

    static void Finalizer(GameInitData __state)
    {
        if (__state != null && Current.Game != null)
            Current.Game.InitData = __state;
    }

    public static void SetupMap(Map map, bool usingMapTimeFromSingleplayer = false)
    {
        Log.Message("MP: Setting up map " + map.uniqueID);

        // Initialize and store Multiplayer

        var mapComp = new MultiplayerMapComp(map);
        Multiplayer.game.mapComps.Add(mapComp);

        var async = CreateAsyncTimeCompForMap(map, usingMapTimeFromSingleplayer);
        Multiplayer.game.asyncTimeComps.Add(async);

        // Store all current managers for Faction.OfPlayer
        InitFactionDataFromMap(map, Faction.OfPlayer);

        // Add all other (non Faction.OfPlayer) factions to the map. Temporary factions are left out: the "Create
        // faction" pawn page adds one on the creating client only (Page_ConfigureStartingPawns_Multifaction), and its
        // map data would take area ids from the shared counter on that client alone.
        foreach (var faction in Find.FactionManager.AllFactions.Where(f => f.IsPlayer && !f.temporary))
            if (faction != Faction.OfPlayer)
                InitNewFactionData(map, faction);
    }

    private static AsyncTimeComp CreateAsyncTimeCompForMap(Map map, bool usingMapTimeFromSingleplayer)
    {
        int startingMapTicks;
        int gameStartAbsTick;
        TimeSpeed startingTimeSpeed;

        bool startingMapTimeFromBeginning =
            Multiplayer.GameComp.multifaction &&
            Multiplayer.GameComp.asyncTime &&
            SetupNextMapFromTickZero;

        if (usingMapTimeFromSingleplayer)
        {
            startingMapTicks = Find.TickManager.TicksGame;
            gameStartAbsTick = Find.TickManager.gameStartAbsTick;
            startingTimeSpeed = Find.TickManager.CurTimeSpeed;
        }
        else if (startingMapTimeFromBeginning)
        {
            startingMapTicks = 0;
            gameStartAbsTick = GenTicks.ConfiguredTicksAbsAtGameStart;
            startingTimeSpeed = TimeSpeed.Paused;
        }
        else
        {
            var othersMax = Find.Maps.Where(m => m != map).Select(m => m.AsyncTime()?.mapTicks).Max() ?? Find.TickManager.TicksGame;

            // A pocket map (labyrinth, metal hell, undercave) is made inside a tick or a command with nobody to set its
            // speed, so it takes its source map's (PocketMapParent.sourceMap is set before generation, and the map's
            // parent before this runs). Any other map waits paused for its owner. ANO-12.
            //
            // It also starts on its source's clock: pawns walk from the source into the pocket map without passing through
            // the world, so two clocks would make the stamps of every pawn that enters read wrong (M10). That holds only at
            // creation: the two clocks drift apart afterwards with every difference in rate (speeds, pause and the
            // nothing-happening rate are per map). A pawn that crosses later is rebased by TimestampFixer at its spawn
            // (PawnSpawn_FixTimestamp: it remembers the map it left, and shifts its stamps by the gap of the two clocks).
            // Stamps that matter, such as the pit gate's collapse, are rebased where they are made. The source's mapTicks is
            // scribed state, the same on every PC and after a save and load. With async time off the maps share one clock.
            //
            // Its game start tick comes from the source as well (GameStartAbsTickPeek: the saved field, read without caching
            // it), so the pocket map's hour and season (start tick + map ticks) equal its source's. Without it, a pocket map
            // made outside any map bracket (the labyrinth's long event) took the world's start tick with the source's ticks.
            var pocketParent = map.Parent as PocketMapParent;
            var sourceTime = pocketParent?.sourceMap?.AsyncTime();
            startingMapTicks = PocketMapClockRule.StartTicks(pocketParent != null && Multiplayer.GameComp.asyncTime, sourceTime?.mapTicks, othersMax);
            gameStartAbsTick = PocketMapClockRule.StartGameTick(pocketParent != null && Multiplayer.GameComp.asyncTime, sourceTime?.GameStartAbsTickPeek, Find.TickManager.gameStartAbsTick);
            byte? sourceSpeed = sourceTime == null ? null : (byte)sourceTime.DesiredTimeSpeed;
            startingTimeSpeed = (TimeSpeed)PocketMapSpeedRule.StartSpeed(pocketParent != null, sourceSpeed, (byte)TimeSpeed.Paused);
        }

        // With async time off every map shares the world's speed. The global speed is the viewer's between ticks and
        // this can run in a long event outside every time bracket, so the synced stored value is read instead.
        if (!Multiplayer.GameComp.asyncTime && !usingMapTimeFromSingleplayer)
            startingTimeSpeed = Multiplayer.AsyncWorldTime.StoredTimeSpeed;

        var asyncTimeCompForMap = new AsyncTimeComp(map, gameStartAbsTick)
        {
            mapTicks = startingMapTicks,
            DesiredTimeSpeed = startingTimeSpeed
        };

        SetupNextMapFromTickZero = false;

        return asyncTimeCompForMap;
    }

    private static void InitFactionDataFromMap(Map map, Faction f)
    {
        var mapComp = map.MpComp();
        mapComp.factionData[f.loadID] = FactionMapData.NewFromMap(map, f.loadID);

        var customData = mapComp.customFactionData[f.loadID] = CustomFactionMapData.New(f.loadID, map);

        foreach (var t in map.listerThings.AllThings)
            if (t is ThingWithComps tc &&
                tc.GetComp<CompForbiddable>() is { forbiddenInt: false })
                customData.unforbidden.Add(t);
    }

    public static void InitNewFactionData(Map map, Faction f)
    {
        var mapComp = map.MpComp();

        mapComp.factionData[f.loadID] = FactionMapData.New(f.loadID, map);
        mapComp.factionData[f.loadID].areaManager.AddStartingAreas();

        mapComp.customFactionData[f.loadID] = CustomFactionMapData.New(f.loadID, map);
    }
}
