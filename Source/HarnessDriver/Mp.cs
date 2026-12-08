using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using Multiplayer.Client;
using Multiplayer.Client.Util;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Multiplayer.Client.Exchange;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Persistent;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Presence;
using Multiplayer.Harness.Shared;
using System;
using MP = Multiplayer.Client.Multiplayer;
using Census = Multiplayer.Client.AsyncTime.VisitLinkCensus;
using Panel = Multiplayer.Client.AsyncTime.VisitLinkPanel;

namespace Multiplayer.Harness.Driver
{
    /// <summary>The driver's only door to the multiplayer mod. Types of Multiplayer.Client and Multiplayer.Common
    /// appear in method bodies of this class and nowhere else (the loading rule: RimWorld calls GetTypes() on a mod
    /// assembly before MultiplayerLoader has loaded Multiplayer.dll). That covers compiler-made fields as well, so no
    /// lambda in this class takes or captures a mod type.</summary>
    internal static partial class Mp
    {
        public static string Version() => MpVersion.Version;

        /// <summary>The synced TryLaunch with the plain land action, as the world targeter calls it. The note window of a
        /// gift would open for a friend's map, so the call goes through its proceeding flag, as a window button does.</summary>
        public static void LaunchPods(CompLaunchable launchable, PlanetTile destTile, MapParent destination, IntVec3 cell,
            int? forgedSender = null, string note = null)
        {
            Dialog_GiftNote.proceeding = true;
            try
            {
                TransportersArrivalAction action = note == null
                    ? new TransportersArrivalAction_LandInSpecificCell(destination, cell)
                    : new TransportersArrivalAction_LandWithNote(destination, cell, Rot4.North, false, forgedSender ?? -1, note);
                launchable.TryLaunch(destTile, action);
            }
            finally
            {
                Dialog_GiftNote.proceeding = false;
            }
        }

        public static string ClientState()
        {
            var client = MP.Client;
            return client == null ? "none" : client.State.ToString();
        }

        public static bool HasClient() => MP.Client != null;

        /// <summary>
        /// How often the client's quit gate (Application.wantsToQuit) was asked, and what it decided last.
        /// </summary>
        public static int QuitGateCalls() => QuitSave.GateCalls;

        public static string QuitGateLast() => QuitSave.LastGate;

        public static string QuitFlowStep() => QuitSave.Flow?.Step.ToString() ?? "none";

        // The probe's definition. A standalone join point leaves it true (SaveAndReloadCore runs inside one
        // synchronous long event and no TickPatch.SetSimulation follows). A rejoin, a process start and a connect make
        // it fall and rise.
        public static bool Playing()
        {
            var client = MP.Client;
            return client != null && client.State == ConnectionStateEnum.ClientPlaying && !TickPatch.Simulating &&
                   MP.game != null;
        }

        // The client is in its playing state with a game, whether or not it simulates. Playing() is false during the
        // auto catch-up's simulation (TickPatch.Simulating), and the catch-up tracker has to see those frames.
        public static bool ClientPlaying()
        {
            var client = MP.Client;
            return client != null && client.State == ConnectionStateEnum.ClientPlaying && MP.game != null;
        }

        public static bool InLongEvent() => LongEventHandler.AnyEventNowOrWaiting;

        /// <summary>Whether a plan step may begin or be polled now (CanActRule). The mod's synced designators, SyncMethods and
        /// SyncFields send a command only while Multiplayer.InInterface holds; with a long event current (a join point's or an
        /// autosave's) or a reload running they run the vanilla method locally on this PC only. A client that is not playing
        /// has no interface and is not held.</summary>
        public static bool CanAct() =>
            CanActRule.Allowed(ClientPlaying(), MP.InInterface, LongEventHandler.AnyEventNowOrWaiting);

        /// <summary>The belt of the root fix: a verb that writes through a synced designator or field throws when the mod would
        /// run it locally, so a local write ends the row as `error plan` and never as a desync. Tick steps run in their own long
        /// event and call no such verb.</summary>
        public static void RequireInterface(string what)
        {
            if (CanActRule.RequireThrows(MP.Client != null, MP.InInterface))
                throw new InvalidOperationException(what + " outside the interface (a long event, a reload or a tick is current): " +
                                                    "the mod would run it on this PC only");
        }

        public static int Timer() => TickPatch.Timer;

        public static int TickUntil() => TickPatch.tickUntil;

        public static int LastValidTick() => MP.game == null ? -1 : MP.game.sync.lastValidTick;

        /// <summary>The session's chat lines after the one in <paramref name="lastSeen"/> (a chat message object kept
        /// by the caller, so no mod type shows in the caller's fields). The seen message is found by reference from the
        /// end of the list; all lines are new when it is null or no longer in the list, because the list drops its
        /// oldest lines.</summary>
        public static List<string> NewChatLines(ref object lastSeen)
        {
            var result = new List<string>();
            var session = MP.session;
            if (session == null)
            {
                lastSeen = null;
                return result;
            }

            var messages = session.messages;
            var first = 0;
            if (lastSeen is ChatMsg seen)
                for (var i = messages.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(messages[i], seen))
                    {
                        first = i + 1;
                        break;
                    }

            for (var i = first; i < messages.Count; i++)
                result.Add(messages[i].Msg);
            lastSeen = messages.Count == 0 ? null : messages[messages.Count - 1];
            return result;
        }

        /// <summary>The main menu's own quit to main menu: on a standalone server it starts the quit save, or goes
        /// to the main menu at once when QuitSave.TryBegin returns false.</summary>
        public static void BeginQuitSave() => MainMenuPatch.AskQuitToMainMenu();

        public static bool QuitSaveRunning() => QuitSave.Flow != null;

        /// <summary>Sends the text as chat, as the claim reporter does.</summary>
        public static void SendChat(string text)
        {
            MP.Client.Send(ClientChatPacket.Create(text));
        }

        public static bool Desynced()
        {
            var session = MP.session;
            return session != null && session.desynced;
        }

        public static string DesyncsDir() => MP.DesyncsDir;

        // What TimeControlUI.SendTimeChange sends: the global speed, or one map's speed.
        public static void SendSpeed(int speed, int? mapId)
        {
            var data = new[] { (byte)speed };
            if (mapId.HasValue)
                MP.Client.SendCommand(CommandType.MapTimeSpeed, mapId.Value, data);
            else
                MP.Client.SendCommand(CommandType.GlobalTimeSpeed, ScheduledCommand.Global, data);
        }

        /// <summary>A tickable's DesiredTimeSpeed as 0 (Paused) to 4, or -1 when the map is gone. A null map id is the
        /// world: the highest DesiredTimeSpeed among the maps, or the world's own speed when none is open. It reads
        /// the speeds only: a session pause stops the clock and leaves the speed as it was.</summary>
        public static int DesiredSpeed(int? mapId)
        {
            if (mapId.HasValue)
            {
                var tickable = TickPatch.TickableById(mapId.Value);
                return tickable == null ? -1 : (int)tickable.DesiredTimeSpeed;
            }

            // The world comp's own getter skips a map whose ActualRateMultiplier is 0, and a session that pauses a map
            // gives it 0 while its speed stays, so that getter would read Paused for a trade or a ritual. The raw
            // speeds of the maps do not. Without async time every speed command sets every map, so they agree.
            var highest = -1;
            foreach (var map in Find.Maps)
                highest = Math.Max(highest, (int)map.AsyncTime().DesiredTimeSpeed);
            return highest >= 0 ? highest : (int)MP.AsyncWorldTime.DesiredTimeSpeed;
        }

        /// <summary>The tickable's own tick count: a map's mapTicks, the world's worldTicks. -1 when the map is
        /// gone.</summary>
        public static int TickableTicks(int? mapId)
        {
            if (!mapId.HasValue)
                return MP.AsyncWorldTime.worldTicks;
            foreach (var map in Find.Maps)
            {
                if (map.uniqueID == mapId.Value)
                    return map.AsyncTime().mapTicks;
            }

            return -1;
        }

        /// <summary>The map ids of the visit link group of the map (the map itself included), or none.</summary>
        public static int[] LinkGroup(int mapId)
        {
            var links = MP.game == null ? null : MP.WorldComp?.visitLinks;
            return links == null ? new int[0] : links.GroupOf(mapId);
        }

        /// <summary>The archive a map's own tick pushes: its parent faction's history under multifaction, else the
        /// local one. Null when the map is gone.</summary>
        public static Archive ArchiveOfMap(int mapId)
        {
            foreach (var map in Find.Maps)
            {
                if (map.uniqueID != mapId)
                    continue;
                var comp = MP.WorldComp;
                var faction = map.ParentFaction;
                if (MP.game != null && MP.GameComp.multifaction && comp != null && faction is { IsPlayer: true } &&
                    comp.factionData.TryGetValue(faction.loadID, out var data) && data.history != null)
                    return data.history.archive;
                if (MP.game != null && MP.GameComp.multifaction && comp != null && comp.spectatorFaction != null &&
                    comp.factionData.TryGetValue(comp.spectatorFaction.loadID, out var spectator) &&
                    spectator.history != null && !(faction is { IsPlayer: true }))
                    return spectator.history.archive;
                return Find.Archive;
            }

            return null;
        }

        public static bool Connect(string address)
        {
            if (!ConnectorRegistry.TryParse(address, out var connector) &&
                !LiteNetConnector.TryParse(address, out connector))
                return false;
            ClientUtil.TryConnectWithWindow(connector, false);
            return true;
        }

        /// <summary>The local server runs and the host's own client exists.</summary>
        public static bool Hosting()
        {
            var server = MP.LocalServer;
            return server != null && server.running && MP.Client != null;
        }

        public static bool Host(string gameName, bool multifaction, bool asyncTime) =>
            Host(gameName, multifaction, asyncTime, null);

        /// <summary>The hosting settings carry the time control into the game and its save (HostUtil copies it into
        /// the game comp). Null keeps the default.</summary>
        public static bool Host(string gameName, bool multifaction, bool asyncTime, string timeControl)
        {
            var settings = new ServerSettings
            {
                gameName = gameName,
                maxPlayers = 2,
                direct = false,
                lan = false,
                steam = false,
                arbiter = false,
                multifaction = multifaction,
                asyncTime = asyncTime
            };
            if (timeControl != null)
                settings.timeControl = (TimeControl)System.Enum.Parse(typeof(TimeControl), timeControl);
            return HostWindow.HostProgrammatically(settings);
        }

        // The settings of a hosted replay, kept as object: a field of a mod type would break the loading rule.
        private static object pendingSettings;

        /// <summary>What HostWindow.HostFromReplay does with fixed settings (G64): starts the local server, loads the
        /// replay to its end and hosts it. Null when started, else the refusal.</summary>
        public static string HostReplay(string zipPath, int port, bool debug)
        {
            var file = new FileInfo(zipPath);
            var replay = Replay.ForLoading(file);
            if (!replay.LoadInfo())
                return "the replay zip " + zipPath + " has no info entry";
            var settings = new ServerSettings
            {
                gameName = "Harness",
                maxPlayers = 2,
                direct = true,
                directAddress = "127.0.0.1:" + port,
                lan = false,
                steam = false,
                arbiter = false,
                pauseOnJoin = false,
                autosaveInterval = 0f,
                multifaction = replay.info.multifaction,
                asyncTime = replay.info.asyncTime,
                debugMode = debug
            };
            if (!HostWindow.TryStartLocalServer(settings))
                return "could not start the local server on 127.0.0.1:" + port;
            pendingSettings = settings;
            Replay.LoadReplay(file, true, HostLoadedReplay, GenScene.GoToMainMenu, "MpSimulatingServer");
            return null;
        }

        private static void HostLoadedReplay() => HostUtil.HostServer((ServerSettings)pendingSettings, true);

        /// <summary>Saves the replay zip the way the bootstrap does and returns its path.</summary>
        public static string SaveReplay(string name)
        {
            if (!Autosaving.SaveGameToFile_Overwrite(name, false))
                throw new InvalidOperationException("SaveGameToFile_Overwrite returned false");
            return Path.Combine(MP.ReplaysDir, name + ".zip");
        }

        // What the sidebar's Join button does: the faction's home map becomes the current map, then the packet.
        public static void JoinFaction(int factionId)
        {
            var faction = Find.FactionManager.GetById(factionId);
            if (faction == null)
                throw new InvalidOperationException("no faction with id " + factionId);
            var home = Find.Maps.FirstOrDefault(m => m.ParentFaction == faction);
            if (home != null)
            {
                Current.Game.CurrentMap = home;
                Find.World.renderer.wantedMode = WorldRenderMode.None;
            }
            MP.Client.Send(new ClientSetFactionPacket(MP.session.playerId, factionId));
        }

        public static Faction FactionById(int id) => Find.FactionManager.GetById(id);

        public static bool Multifaction() => MP.GameComp.multifaction;

        public static bool AsyncTime() => MP.GameComp.asyncTime;

        /// <summary>The server's allowUnsafeActions as this PC's world holds it (MultiplayerGameComp, set by the
        /// server's UnsafeActions command; plan U).</summary>
        public static bool UnsafeActionsAllowed() => MP.GameComp.unsafeActionsAllowed;

        /// <summary>The tooltip the guard of this unsafe action gives the gizmo it greys out
        /// (UnsafeActionTable.TooltipOf), or null for no id.</summary>
        public static string UnsafeActionTooltip(string id) => id == null ? null : UnsafeActionTable.TooltipOf(id);

        public static int SpectatorFactionId() => MP.WorldComp.spectatorFaction.loadID;

        /// <summary>The spectator faction's id, or null without a game, outside multifaction or before the world
        /// has one (the read key queue's subject spectator).</summary>
        public static int? SpectatorFactionIdOrNull() =>
            MP.game == null || !MP.GameComp.multifaction ? null : MP.WorldComp?.spectatorFaction?.loadID;

        /// <summary>What the sidebar's Settle button and its pages do, with the scenario picked on the Create Faction
        /// tab. Without a preset the pawn page opens alone and the command carries no preset, as the rig's creation
        /// always did. With a preset the pages open as the Settle button stitches them, the ideoligion page takes the
        /// preset and the structure (null is Random), and its Next opens the pawn page. The map size is the one picked
        /// on the tab (design-sync 2c). Null when started, else the refusal.</summary>
        public static string StartCreateFaction(string name, ScenarioDef scenario, IdeoPresetDef preset,
            MemeDef structure, int mapSize, ThingDef item = null, int count = 0)
        {
            FactionSidebar.factionNameTextField = name;
            FactionSidebar.chosenScenario = scenario;
            FactionSidebar.chosenMapSize = mapSize;
            if (preset == null)
            {
                FactionSidebar.InitializeDataForGameConfigurationPages();
                var page = new Page_ConfigureStartingPawns_Multifaction { nextAct = CreateFactionNext };
                Find.WindowStack.Add(page);
                return FinishPawnPage(page, item, count);
            }

            FactionSidebar.OpenConfigurationPages();
            var ideoPage = OpenIdeoPage();
            if (ideoPage == null)
            {
                CloseCreationPages();
                return "the ideoligion page did not open: Ideology is off or the game is in classic mode";
            }
            ideoPage.pageChooseIdeo.selectedIdeo = preset;
            ideoPage.pageChooseIdeo.selectedStructure = structure;
            if (!ideoPage.CanDoNext())
            {
                CloseCreationPages();
                return "the ideoligion page refused the preset " + preset.defName;
            }
            ideoPage.DoNext();
            var pawnPage = OpenPawnPage();
            if (pawnPage == null)
                return "the starting pawns page did not open after the ideoligion page";
            return FinishPawnPage(pawnPage, item, count);
        }

        private static string FinishPawnPage(Page_ConfigureStartingPawns_Multifaction page, ThingDef item, int count)
        {
            if (!page.CanDoNext())
            {
                page.Close();
                return "the starting pawns page refused the pawns";
            }
            // FactionCreationData.startingPossessions travels in the synced CreateFaction command, so every client
            // drops the same pods (ledger ruling A93 c).
            if (item != null)
                AddStartingPossession(item, count);
            page.DoNext();
            return null;
        }

        /// <summary>What a player who looks at a scenario's pages and cancels does: the scenario picked on the Create
        /// Faction tab, Settle, then Back on the first page. Returns the number of pages closed.</summary>
        public static int OpenAndCancelCreationPages(string name, ScenarioDef scenario)
        {
            FactionSidebar.factionNameTextField = name;
            FactionSidebar.chosenScenario = scenario;
            FactionSidebar.OpenConfigurationPages();
            return CloseCreationPages();
        }

        // Back on the open creation page until none is open; Back on a later page opens the page before it.
        private static int CloseCreationPages()
        {
            var closed = 0;
            for (var round = 0; round < 4; round++)
            {
                Page page = OpenPawnPage();
                if (page == null)
                    page = OpenIdeoPage();
                if (page == null)
                    break;
                page.DoBack();
                closed++;
            }
            return closed;
        }

        // Plain loops: a lambda over a mod type would put it into a compiler-made field.
        private static Page_ChooseIdeo_Multifaction OpenIdeoPage()
        {
            var windows = Find.WindowStack.Windows;
            for (var i = windows.Count - 1; i >= 0; i--)
                if (windows[i] is Page_ChooseIdeo_Multifaction page)
                    return page;
            return null;
        }

        private static Page_ConfigureStartingPawns_Multifaction OpenPawnPage()
        {
            var windows = Find.WindowStack.Windows;
            for (var i = windows.Count - 1; i >= 0; i--)
                if (windows[i] is Page_ConfigureStartingPawns_Multifaction page)
                    return page;
            return null;
        }

        // The item goes to the first starting pawn's possessions, in stacks of at most the def's stack limit.
        private static void AddStartingPossession(ThingDef item, int count)
        {
            var init = Find.GameInitData;
            var first = init.startingAndOptionalPawns[0];
            if (!init.startingPossessions.TryGetValue(first, out var list))
            {
                list = new List<ThingDefCount>();
                init.startingPossessions[first] = list;
            }
            for (var left = count; left > 0;)
            {
                var stack = Math.Min(left, item.stackLimit);
                list.Add(new ThingDefCount(item, stack));
                left -= stack;
            }
        }

        private static void CreateFactionNext() => FactionSidebar.DoCreateFaction(new IdeologyData(), true);

        public static int MyFactionId() => MP.session == null ? -1 : MP.session.myFactionId;

        /// <summary>What the world button does: wantedMode takes Planet or None, then one read of the getter, so the
        /// mod's postfix on CurrentWorldRenderMode sees the switch and makes the same request as the UI.</summary>
        public static void SetWorldView(bool on)
        {
            Find.World.renderer.wantedMode = on ? WorldRenderMode.Planet : WorldRenderMode.None;
            _ = WorldRendererUtility.CurrentWorldRenderMode;
        }

        /// <summary>The world view with no current map: the view a player who views no map has, which the client
        /// restores after a map command for such a player (AsyncTimeComp.TrySetCurrentMap, ViewRestore.NoMap). The view
        /// is turned on first, so the render mode patch reports the move to the world as it does for world-view on; the
        /// index is then written directly, as NoMap does, so MapSwitchPatch sends no second report. A synced action that
        /// reads Find.CurrentMap then reads null on this PC.</summary>
        public static void SetNoMap()
        {
            SetWorldView(true);
            Current.Game.currentMapIndex = -1;
            Find.World.renderer.wantedMode = WorldRenderMode.Planet;
        }

        public static void Rejoin() => Rejoiner.DoRejoin();

        public static void RequestJoinPoint() => Autosaving.SendAutosavingRequest(JoinPointRequestReason.Save);

        public static ulong WorldRandState() => MP.AsyncWorldTime.randState;

        public static void SetWorldRandState(ulong value) => MP.AsyncWorldTime.randState = value;

        public static MethodInfo ConstantTickerTick() => AccessTools.Method(typeof(ConstantTicker), nameof(ConstantTicker.Tick));

        public static bool TickingOrExecuting() => MP.Ticking || MP.ExecutingCmds;

        public static int WorldTicks() => MP.AsyncWorldTime.worldTicks;

        // A map without an async time comp reads as -1.
        public static int MapTicks(Map map)
        {
            var comp = map.AsyncTime();
            return comp == null ? -1 : comp.mapTicks;
        }

        /// <summary>The pit gate's collapseTick, a private field that the begin of the collapse set on the gate's map
        /// clock (PitGate.BeginCollapsing).</summary>
        public static int PitCollapseTick(PitGate gate) => FieldInt(gate, "collapseTick");

        // Per map in ascending uniqueID: its ticks, its desired speed as the TimeSpeed number and the tick rate
        // multiplier of that speed. A map without an async time comp is left out. A foreach loop builds the list: the
        // comp is a mod type.
        public static List<MapReading> MapReadings()
        {
            var list = new List<MapReading>();
            foreach (var map in Find.Maps)
            {
                var comp = map.AsyncTime();
                if (comp == null)
                    continue;
                var speed = comp.DesiredTimeSpeed;
                list.Add(new MapReading(map.uniqueID, comp.mapTicks, (int)speed, comp.TickRateMultiplier(speed)));
            }
            list.Sort((x, y) => x.MapId.CompareTo(y.MapId));
            return list;
        }

        public static ulong MapRandState(Map map)
        {
            var comp = map.AsyncTime();
            return comp == null ? 0UL : comp.randState;
        }

        // The research manager of each entry of MP.WorldComp.factionData, by ascending faction id. A foreach loop
        // builds the list: the dictionary's values are a mod type, so a LINQ lambda over it would break the loading
        // rule above.
        public static List<KeyValuePair<int, ResearchManager>> FactionResearch()
        {
            var list = new List<KeyValuePair<int, ResearchManager>>();
            var comp = MP.WorldComp;
            if (comp == null || comp.factionData == null)
                return list;
            foreach (var entry in comp.factionData)
                list.Add(new KeyValuePair<int, ResearchManager>(entry.Key, entry.Value.researchManager));
            list.Sort((x, y) => x.Key.CompareTo(y.Key));
            return list;
        }

        // The zone manager of each faction of the map, by ascending faction id. The mod swaps map.zoneManager to the
        // current faction's, and the digest runs outside any faction scope, so the map's own field would differ between
        // PCs. MultiplayerMapComp.factionData holds every faction once, the local one included (ExposeFactionData adds
        // the current faction on load). In MP factionData always holds the player and spectator factions; only a map
        // with no MpComp falls back to the map's own manager under faction id -1. Plain loops: the dictionary's values are a mod type (ruling A188).
        public static List<KeyValuePair<int, ZoneManager>> FactionZones(Map map)
        {
            var list = new List<KeyValuePair<int, ZoneManager>>();
            var comp = map.MpComp();
            if (comp == null || comp.factionData == null || comp.factionData.Count == 0)
            {
                list.Add(new KeyValuePair<int, ZoneManager>(FactionScope.NoFaction, map.zoneManager));
                return list;
            }
            foreach (var entry in comp.factionData)
                list.Add(new KeyValuePair<int, ZoneManager>(entry.Key, entry.Value.zoneManager));
            return list;
        }

        // The same walk for the designation managers.
        public static List<KeyValuePair<int, DesignationManager>> FactionDesignations(Map map)
        {
            var list = new List<KeyValuePair<int, DesignationManager>>();
            var comp = map.MpComp();
            if (comp == null || comp.factionData == null || comp.factionData.Count == 0)
            {
                list.Add(new KeyValuePair<int, DesignationManager>(FactionScope.NoFaction, map.designationManager));
                return list;
            }
            foreach (var entry in comp.factionData)
                list.Add(new KeyValuePair<int, DesignationManager>(entry.Key, entry.Value.designationManager));
            return list;
        }

        /// <summary>Replay.LoadReplay with toEnd set: the log is simulated to its end, then afterLog runs.</summary>
        public static void LoadReplay(string zipPath, Action afterLog) =>
            Replay.LoadReplay(new FileInfo(zipPath), true, afterLog, null, null, false);

        public static int ReplayLogEnd() => MP.session.replayTimerEnd;

        // A foreach loop: ITickable is a mod type, so no lambda takes it.
        public static void SetAllSpeeds(int speed)
        {
            foreach (var tickable in TickPatch.AllTickables)
                tickable.DesiredTimeSpeed = (TimeSpeed)speed;
        }

        public static void SimulateTo(int target, Action onFinish)
        {
            TickPatch.tickUntil = target;
            TickPatch.SetSimulation(target, onFinish: onFinish);
        }

        public static bool Simulating() => TickPatch.Simulating;

        /// <summary>The save document and the session bytes, as a reload's save makes them. With multifaction the
        /// real player faction is the first player faction while saving, as a join point does (SaveLoad.cs:64-69),
        /// and the local faction comes back in the finally.</summary>
        public static KeyValuePair<XmlDocument, byte[]> CanonicalSaveDocument()
        {
            var multifaction = MP.GameComp.multifaction;
            var local = MP.RealPlayerFaction;
            try
            {
                if (multifaction)
                    MP.game.ChangeRealPlayerFaction(Find.FactionManager.AllFactions.First(f => f.IsPlayer), false);
                var data = SaveLoad.SaveGameData();
                return new KeyValuePair<XmlDocument, byte[]>(data.SaveData, data.SessionData);
            }
            finally
            {
                if (multifaction)
                    MP.game.ChangeRealPlayerFaction(local, false);
            }
        }

        public static void SaveAndReload() => SaveLoad.SaveAndReload();

        public static void TriggerDesync() => MpDebugActions.TriggerDesync();

        // The stock view (economy stage 0). The view is an object here so no Client type reaches a field or a
        // signature of another driver class. Plain loops only: a lambda over a mod type would put it into a
        // compiler-made cache field.
        public static object NewStockView(int factionId) => new StockView(factionId);

        public static bool RefreshStock(object view) => ((StockView)view).Refresh();

        public static (int Refreshes, int Skipped, int GuardHits, int Failures, int Settlements, int Groups, int Readout,
            int Beacons, int Unpowered) StockCounts(object view)
        {
            var v = (StockView)view;
            var groups = 0;
            var readout = 0;
            var beacons = 0;
            var unpowered = 0;
            var settlements = v.Snapshot.Settlements;
            for (var i = 0; i < settlements.Count; i++)
            {
                groups += settlements[i].Beacons.Groups.Count;
                readout += settlements[i].Readout.Count;
                beacons += settlements[i].BeaconCount;
                unpowered += settlements[i].UnpoweredBeacons;
            }
            return (v.Refreshes, v.Skipped, v.GuardHits, v.Failures, settlements.Count, groups, readout, beacons,
                unpowered);
        }

        // The state of each settlement of the view, in the snapshot's order: "Listed, NoBeacon".
        public static string StockStates(object view)
        {
            var settlements = ((StockView)view).Snapshot.Settlements;
            var text = "";
            for (var i = 0; i < settlements.Count; i++)
                text += (i == 0 ? "" : ", ") + settlements[i].State.ToString();
            return text.Length == 0 ? "no settlement" : text;
        }

        public static bool StockWindowOpen(int factionId)
        {
            var windows = Find.WindowStack.Windows;
            for (var i = 0; i < windows.Count; i++)
            {
                if (windows[i] is StockViewWindow w && w.FactionId == factionId)
                    return true;
            }
            return false;
        }

        public static void OpenStockWindow(int factionId) => Find.WindowStack.Add(new StockViewWindow(factionId));

        // Economy stage 1 (Part C). The same rules apply: plain loops, no lambda over a mod type.

        /// <summary>What the debug window does: the local flag changes as the toggle changes it, then the debug-only
        /// synced SetGodMode runs for the local player.</summary>
        public static void SetGodMode(bool on)
        {
            DebugSettings.godMode = on;
            MP.GameComp.SetGodMode(MP.session.playerId, on);
        }

        /// <summary>Whether the thing is in the faction's allowed set (the unforbidden set) of the map.</summary>
        public static bool InAllowedSet(Map map, int factionId, Thing thing)
        {
            if (!map.MpComp().customFactionData.TryGetValue(factionId, out var data))
                return false;
            return data.unforbidden.Contains(thing);
        }

        /// <summary>Whether the faction has an allowed set on the map at all.</summary>
        public static bool HasAllowedSet(Map map, int factionId)
        {
            return map.MpComp().customFactionData.ContainsKey(factionId);
        }

        /// <summary>m&lt;id&gt;.allowed: one object per entry of every faction's allowed set on the map (faction id,
        /// thing id).</summary>
        public static (int Count, ulong Sum, ulong Xor) AllowedSet(Map map)
        {
            var set = new SetHash();
            var comp = map.MpComp();
            if (comp != null && comp.customFactionData != null)
            {
                foreach (var entry in comp.customFactionData)
                {
                    foreach (var thing in entry.Value.unforbidden)
                        set.Add(Fnv64.OfInts(entry.Key, thing.thingIDNumber));
                }
            }
            return (set.Count, set.Sum, set.Xor);
        }

        private static void AddHeld(ref SetHash set, int holderId, ThingOwner container)
        {
            if (container == null)
                return;
            for (var i = 0; i < container.Count; i++)
            {
                var t = container[i];
                set.Add(Fnv64.OfInts(holderId, t.thingIDNumber, unchecked((int)Fnv64.Of(t.def.defName)), t.stackCount));
            }
        }

        /// <summary>m&lt;id&gt;.held: one object per thing inside a spawned DropPodIncoming skyfaller's pod, a spawned
        /// ActiveTransporter or a spawned transporter's container on the map (holder id, thing id, def name hash,
        /// stack count).</summary>
        public static (int Count, ulong Sum, ulong Xor) HeldSet(Map map)
        {
            var set = new SetHash();
            var all = map.listerThings.AllThings;
            for (var i = 0; i < all.Count; i++)
            {
                var t = all[i];
                if (t is DropPodIncoming incoming)
                {
                    var contents = incoming.Contents;
                    if (contents != null)
                        AddHeld(ref set, incoming.thingIDNumber, contents.innerContainer);
                }
                else if (t is ActiveTransporter active)
                {
                    if (active.Contents != null)
                        AddHeld(ref set, active.thingIDNumber, active.Contents.innerContainer);
                }
                else if (t is ThingWithComps withComps)
                {
                    var transporter = withComps.GetComp<CompTransporter>();
                    if (transporter != null)
                        AddHeld(ref set, withComps.thingIDNumber, transporter.innerContainer);
                }
            }
            return (set.Count, set.Sum, set.Xor);
        }

        /// <summary>world.caravanItems: one object per item in the inventory container of each pawn of every caravan
        /// (caravan id, thing id, def name hash, stack count). It never calls
        /// CaravanInventoryUtility.AllInventoryItems, whose static list the game refills (D-4).</summary>
        public static (int Count, ulong Sum, ulong Xor) CaravanItemSet()
        {
            var set = new SetHash();
            var caravans = Find.WorldObjects.Caravans;
            for (var i = 0; i < caravans.Count; i++)
            {
                var pawns = caravans[i].PawnsListForReading;
                for (var j = 0; j < pawns.Count; j++)
                {
                    var inventory = pawns[j].inventory;
                    if (inventory != null)
                        AddHeld(ref set, caravans[i].ID, inventory.innerContainer);
                }
            }
            return (set.Count, set.Sum, set.Xor);
        }

        // The visit link (plan visit link, Task 25a). The same rules apply: plain loops, no lambda over a mod type,
        // and no draw from the game's random state.

        /// <summary>Digest.Level0's visitlink entry: VisitLinkRules.Digest over the record and the desired speed of each
        /// map; the empty state's value on a game without a record.</summary>
        public static int VisitLinkDigest()
        {
            var state = new VisitLinkState();
            var comp = MP.WorldComp;
            if (comp != null && comp.visitLinks != null)
                state = comp.visitLinks.State;
            var speeds = new SortedDictionary<int, byte>();
            var maps = Find.Maps;
            if (maps != null)
            {
                foreach (var map in maps)
                {
                    var time = map.AsyncTime();
                    if (time != null)
                        speeds[map.uniqueID] = (byte)time.DesiredTimeSpeed;
                }
            }
            return VisitLinkRules.Digest(state, speeds);
        }

        /// <summary>The "link" event's reading at the timer: the record's Describe text, the speeds and ticks of every
        /// map, the groups, the route of the viewed map, the census limit, the digest and the counters.</summary>
        public static LinkReading ReadLink(string name, int timer)
        {
            var comp = MP.WorldComp.visitLinks;
            var describe = VisitLinkRules.Describe(comp.State);
            var speeds = new List<(int Map, int Speed)>();
            var ticks = new List<(int Map, int Ticks)>();
            var byMap = new SortedDictionary<int, byte>();
            foreach (var map in Find.Maps)
            {
                var time = map.AsyncTime();
                if (time == null)
                    continue;
                speeds.Add((map.uniqueID, (int)time.DesiredTimeSpeed));
                ticks.Add((map.uniqueID, time.mapTicks));
                byMap[map.uniqueID] = (byte)time.DesiredTimeSpeed;
            }
            speeds.Sort((x, y) => x.Map.CompareTo(y.Map));
            ticks.Sort((x, y) => x.Map.CompareTo(y.Map));

            var groups = new List<int[]>();
            foreach (var group in comp.Index.Groups)
                groups.Add((int[])group.Clone());

            int? route = null;
            if (Find.CurrentMap != null)
                route = Multiplayer.Client.AsyncTime.TimeControlRouting.TargetFor(Find.CurrentMap);

            // Both Stats classes are static: their counters are read by the type's name.
            var stats = new LinkStats(Census.Stats.Runs, Census.Stats.Started, Census.Stats.Ended,
                Census.Stats.Suspended, Census.Stats.Resumed, Census.Stats.FixUps, Census.Stats.Faults,
                Census.Stats.SenderRefused);
            return LinkLine.Reading(name, timer, MP.GameComp.visitLink, describe, speeds, ticks, groups, route,
                Census.MaxRunningOverride ?? VisitLinkRules.MaxRunningTicks, VisitLinkRules.Digest(comp.State, byMap),
                Census.Stats.LastInputHash, stats, Census.Stats.LastEndReason,
                new LinkStrip(Panel.Stats.Draws, Panel.Stats.Messages, Panel.Stats.Faults),
                MP.RealPlayerFaction == null ? -1 : MP.RealPlayerFaction.loadID,
                Panel.IsAdmin, MP.GameComp.timeControl.ToString());
        }

        /// <summary>The free, non-slave, humanlike colonists of the faction that stand on the map, living, in the
        /// map's pawn order. The census reads the same pawns.</summary>
        public static List<Pawn> Visitors(Map map, int factionId)
        {
            var list = new List<Pawn>();
            foreach (var pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (!pawn.Dead && Multiplayer.Client.Patches.ValidatePawnPatch.IsFreeNonSlaveColonistAnyFaction(pawn) &&
                    pawn.Faction.loadID == factionId)
                    list.Add(pawn);
            }
            return list;
        }

        /// <summary>The path of the spawn tool's Colonist node, found the way DebugSync.RecreateGraphAndGetNode walks
        /// the tree, or null. The tool is the spawn-pawn node of a tab and its child named after the pawn kind.</summary>
        public static string SpawnColonistPath()
        {
            foreach (var tab in DebugRoot().children)
            {
                foreach (var node in tab.children)
                {
                    if (!DebugLabels.IsSpawnPawn(node.label))
                        continue;
                    node.TrySetupChildren();
                    foreach (var child in node.children)
                    {
                        if (child.label == "Colonist")
                            return child.NodePath();
                    }
                }
            }
            return null;
        }

        /// <summary>The path of the Destroy tool's node (the map tool of that name), or null.</summary>
        public static string DestroyToolPath()
        {
            foreach (var tab in DebugRoot().children)
            {
                foreach (var node in tab.children)
                {
                    if (node.label == "T: Destroy" || node.label == "Destroy")
                        return node.NodePath();
                }
            }
            return null;
        }

        private static LudeonTK.DebugActionNode DebugRoot()
        {
            if (MP.game.rootDebugActionNode == null)
                DebugSync.TrySetupNodeGraph();
            return MP.game.rootDebugActionNode;
        }

        /// <summary>One debug tool command: the node's path, the map and the cell the tool acts on (the forced cell the
        /// sender chose, so every client acts on the same one).</summary>
        public static void SendDebugTool(string path, Map map, IntVec3 cell) =>
            DebugSync.SendCmd(DebugSource.Tree, 0, path, map, cell);

        /// <summary>One TimeSpeedVote of the vote for a tickable id, as the time buttons send it under LowestWins.</summary>
        public static void SendVote(int vote, int tickableId) =>
            MP.Client.SendCommand(CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)vote, tickableId);

        /// <summary>The command stamps the session holds for a map id (ScheduledCommand.Global for the world's): type,
        /// map, the Timer value, the sender's player id and the payload. Ref is the command itself, kept as an object so
        /// no mod type shows in a caller's field.</summary>
        public static List<CommandStamp> CommandStamps(int mapId)
        {
            var list = new List<CommandStamp>();
            var session = MP.session;
            if (session == null || session.dataSnapshot == null)
                return list;
            if (!session.dataSnapshot.MapCmds.TryGetValue(mapId, out var cmds))
                return list;
            foreach (var cmd in cmds)
                list.Add(new CommandStamp(cmd, cmd.type.ToString(), cmd.mapId, cmd.ticks, cmd.playerId, cmd.data));
            return list;
        }

        public static int PlayerId() => MP.session == null ? -1 : MP.session.playerId;

        // The link action verbs (plan visit link, Task 25b). The same rules apply.

        /// <summary>Sets the census limit. It refuses when the record already holds an edge, so the instances cannot set
        /// it on different timers around a census.</summary>
        public static void SetVisitLimit(int ticks)
        {
            if (WorldCompMissing())
                throw new InvalidOperationException("visit-limit needs a loaded game, state is " + ClientState());
            var edges = MP.WorldComp.visitLinks.State.Edges.Count;
            if (edges > 0)
                throw new InvalidOperationException(
                    "visit-limit runs before any edge exists, the record holds " +
                    edges.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Census.MaxRunningOverride = ticks;
        }

        public static void EndLink(int hostMapId, int visitorFactionId) =>
            MP.WorldComp.visitLinks.EndLink(hostMapId, visitorFactionId);

        public static void KeepLink(int hostMapId, int visitorFactionId) =>
            MP.WorldComp.visitLinks.KeepLink(hostMapId, visitorFactionId);

        public static void LinkAgain(int hostMapId, int visitorFactionId) =>
            MP.WorldComp.visitLinks.LinkAgain(hostMapId, visitorFactionId);

        /// <summary>queue-incident (R1 lane I2): the client's debug-only synced QueueIncident. Called outside a
        /// command, its sync prefix sends it as a world command and every client queues the entry when it runs.</summary>
        public static void QueueIncident(int factionId, int mapId, int delayTicks, IncidentDef def) =>
            Multiplayer.Client.AsyncTime.QueuedIncidentDebug.QueueIncident(factionId, mapId, delayTicks, def);

        /// <summary>harbinger-check (R-INCIDENT-ROUTE): the client's debug-only synced HarbingerCheckDebug.CheckNow.
        /// Called outside a command, its sync prefix sends it as a world command; on every client it moves the world's
        /// next harbinger tree check to the next world tick, which runs the check itself.</summary>
        public static void ForceHarbingerCheck() => Multiplayer.Client.AsyncTime.HarbingerCheckDebug.CheckNow();

        /// <summary>The read key route-cursor: the game comp's field incidentRouteCursor, the harbinger picker's saved
        /// turn, or none without a game. Read by name, so a control build without the field reads none.</summary>
        public static string IncidentRouteCursorText()
        {
            if (MP.game?.gameComp == null)
                return "none";
            var field = typeof(Multiplayer.Client.Comp.MultiplayerGameComp).GetField("incidentRouteCursor");
            return field == null
                ? "none"
                : ((int)field.GetValue(MP.game.gameComp)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>pit-collapse (R-MONO3): the synced, debug-only PitGate.BeginCollapsing of the pit gate with the
        /// thing id, on any map. Called outside a command, its sync prefix sends it as a command that runs on every PC
        /// (the server drops it for a player without dev rights). Throws when no map holds a pit gate with the id.</summary>
        public static void BeginPitGateCollapse(int thingId)
        {
            if (PodArgs.FindThingOnAnyMap(thingId, out _) is not PitGate gate)
                throw new InvalidOperationException("pit-collapse: no pit gate " + thingId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            gate.BeginCollapsing();
        }

        /// <summary>The entries of the faction's own incident queue (its FactionWorldData storyteller), in the
        /// queue's order; null when the faction has no world data or no storyteller. A target is its map id, world,
        /// caravan or none.</summary>
        public static List<QueueEntry> QueuedIncidents(int factionId)
        {
            var data = MP.game == null ? null : MP.WorldComp?.factionData;
            if (data == null || !data.TryGetValue(factionId, out var factionData))
                return null;
            var queue = factionData?.storyteller?.incidentQueue;
            if (queue == null)
                return null;
            var entries = new List<QueueEntry>();
            foreach (QueuedIncident entry in queue)
            {
                var incident = entry.FiringIncident;
                var target = incident?.parms?.target;
                var text = target is Map map
                    ? map.uniqueID.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : target is World ? "world" : target is Caravan ? "caravan" : "none";
                entries.Add(new QueueEntry(incident?.def?.defName ?? "none", text, entry.FireTick, entry.TriedToFire));
            }
            return entries;
        }

        /// <summary>The private synced SetRelation of the relation gizmo, called by reflection: the local faction's
        /// relation to the faction becomes hostile or neutral.</summary>
        public static void SetRelation(int factionId, string kind)
        {
            Faction other = null;
            foreach (var faction in Find.FactionManager.AllFactions)
            {
                if (faction.loadID == factionId)
                    other = faction;
            }
            if (other == null)
                throw new InvalidOperationException(
                    "no faction " + factionId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var relation = kind == "hostile" ? FactionRelationKind.Hostile : FactionRelationKind.Neutral;
            var method = AccessTools.Method(typeof(Multiplayer.Client.Patches.PawnChangeRelationGizmo), "SetRelation");
            if (method == null)
                throw new InvalidOperationException("PawnChangeRelationGizmo.SetRelation is gone");
            method.Invoke(null, new object[] { other, relation });
        }

        /// <summary>The path of the spawn tool's child with this label (a pawn kind's def name), or null.</summary>
        public static string SpawnKindPath(string kindLabel)
        {
            foreach (var tab in DebugRoot().children)
            {
                foreach (var node in tab.children)
                {
                    if (!DebugLabels.IsSpawnPawn(node.label))
                        continue;
                    node.TrySetupChildren();
                    foreach (var child in node.children)
                    {
                        if (child.label == kindLabel)
                            return child.NodePath();
                    }
                }
            }
            return null;
        }

        /// <summary>The path of the debug action whose label, without spaces and in lower case, is exactly the text, or
        /// null. The walk covers the whole tree (hidden actions sit under "Show more actions", one level deeper) and
        /// never matches a prefix.</summary>
        public static string DebugActionPath(string normalizedLabel)
        {
            foreach (var tab in DebugRoot().children)
            {
                var found = FindAction(tab, normalizedLabel);
                if (found != null)
                    return found.NodePath();
            }
            return null;
        }

        private static LudeonTK.DebugActionNode FindAction(LudeonTK.DebugActionNode node, string normalizedLabel)
        {
            foreach (var child in node.children)
            {
                if (DebugLabels.IsAction(child.label, normalizedLabel))
                    return child;
                var deeper = FindAction(child, normalizedLabel);
                if (deeper != null)
                    return deeper;
            }
            return null;
        }

        /// <summary>One debug tree command with no map: the world-level actions (a map's generation and removal).</summary>
        public static void SendDebugTree(string path) => DebugSync.SendCmd(DebugSource.Tree, 0, path, null);

        /// <summary>The free colonists of the map's parent faction, by thing id: the anchors of a spawned hostile.</summary>
        public static List<Pawn> HomeColonists(Map map)
        {
            var parent = map.ParentFaction;
            var list = parent == null ? new List<Pawn>() : Visitors(map, parent.loadID);
            list.Sort((x, y) => x.thingIDNumber.CompareTo(y.thingIDNumber));
            return list;
        }

        /// <summary>The living spawned pawns on the map whose faction is a permanent enemy (the pirates of the spawn
        /// tool), by thing id.</summary>
        public static List<Pawn> Hostiles(Map map)
        {
            var list = new List<Pawn>();
            foreach (var pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (!pawn.Dead && pawn.Faction != null && pawn.Faction.def.permanentEnemy)
                    list.Add(pawn);
            }
            list.Sort((x, y) => x.thingIDNumber.CompareTo(y.thingIDNumber));
            return list;
        }

        /// <summary>The ids of the home maps of the local faction, for found-home.</summary>
        public static List<int> HomeMapIds()
        {
            var ids = new List<int>();
            var me = MP.RealPlayerFaction;
            foreach (var map in Find.Maps)
            {
                if (map.ParentFaction != null && map.ParentFaction == me && map.IsPlayerHome)
                    ids.Add(map.uniqueID);
            }
            return ids;
        }

        /// <summary>The open debug lister window (the Destroy map list), or null.</summary>
        public static LudeonTK.Dialog_DebugOptionListLister OpenLister()
        {
            foreach (var window in Find.WindowStack.Windows)
            {
                if (window is LudeonTK.Dialog_DebugOptionListLister lister)
                    return lister;
            }
            return null;
        }

        /// <summary>Picks the lister's option for the map (Map-, the id and for a home map "-PlayerHome"), which sends
        /// the lister command, and closes the window. False when the list has no such option.</summary>
        public static bool PickMapOption(LudeonTK.Dialog_DebugOptionListLister lister, int mapId)
        {
            foreach (var option in lister.options)
            {
                if (DebugLabels.IsMapOption(option.label, mapId))
                {
                    option.method();
                    lister.Close();
                    return true;
                }
            }
            return false;
        }

        private static int FieldInt(object target, string name) =>
            (int)AccessTools.Field(target.GetType(), name).GetValue(target);

        /// <summary>The probe event's readings for every free colonist on the map (Task 25b): the fields
        /// TimestampFixer does not touch.</summary>
        public static List<ProbeReading> ReadProbe(string name, Map map)
        {
            var list = new List<ProbeReading>();
            var mapTicks = map.AsyncTime().mapTicks;
            var pawns = new List<Pawn>();
            foreach (var pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (!pawn.Dead && Multiplayer.Client.Patches.ValidatePawnPatch.IsFreeNonSlaveColonistAnyFaction(pawn))
                    pawns.Add(pawn);
            }
            pawns.Sort((x, y) => x.thingIDNumber.CompareTo(y.thingIDNumber));
            foreach (var pawn in pawns)
            {
                var abilities = new List<(string Name, int Tick)>();
                if (pawn.abilities != null)
                {
                    foreach (var ability in pawn.abilities.abilities)
                        abilities.Add((ability.def.defName, FieldInt(ability, "cooldownEndTick")));
                }
                var shots = new List<(string Name, int Tick)>();
                if (pawn.VerbTracker != null)
                {
                    foreach (var verb in pawn.VerbTracker.AllVerbs)
                        shots.Add((verb.GetType().Name, verb.LastShotTick));
                }
                if (pawn.equipment != null)
                {
                    foreach (var verb in pawn.equipment.AllEquipmentVerbs)
                    {
                        var label = verb.EquipmentSource != null ? verb.EquipmentSource.def.defName : verb.GetType().Name;
                        shots.Add((label, verb.LastShotTick));
                    }
                }
                var mind = pawn.mindState;
                list.Add(new ProbeReading(name, map.uniqueID, mapTicks, pawn.thingIDNumber,
                    pawn.ageTracker.AgeChronologicalTicks, mind.canSleepTick, mind.canLovinTick,
                    pawn.guest == null ? -1 : FieldInt(pawn.guest, "ticksWhenAllowedToEscapeAgain"),
                    abilities, pawn.skills == null ? -1 : FieldInt(pawn.skills, "lastXpSinceMidnightResetTimestamp"),
                    pawn.CurJob == null ? -1 : pawn.CurJob.startTick, mind.lastIngestTick,
                    mind.lastTakeCombatEnhancingDrugTick, mind.lastTakeRecreationalDrugTick,
                    pawn.apparel == null ? -1 : FieldInt(pawn.apparel, "lastApparelWearoutTick"), shots));
            }
            return list;
        }

        /// <summary>True until a game with the world's visit link record is loaded.</summary>
        public static bool WorldCompMissing() => MP.game == null || MP.WorldComp == null || MP.WorldComp.visitLinks == null;

        /// <summary>The leave list (item 4 part 2) as [kind name, text] pairs: the open list's items, else the items
        /// the client would show now.</summary>
        public static List<string[]> LeaveItems()
        {
            var list = new List<string[]>();
            var items = LeavePath.ListOpenedAt != null ? LeavePath.ShownItems : LeavePath.ReadItems();
            foreach (var item in items)
                list.Add(new[] { LeaveCheck.KindName(item.Kind), item.Text });
            return list;
        }

        public static bool LeaveListOpen() => LeavePath.ListOpenedAt != null;

        public static void LeaveAnyway() => LeavePath.LeaveAnyway();

        /// <summary>True while the world holds a caravan splitting session.</summary>
        public static bool SplitSessionOpen() =>
            MP.WorldComp?.sessionManager.GetFirstOfType<CaravanSplittingSession>() != null;

        // The archive in a faction's world data (world news design 8.2), or null when the world comp, the faction's
        // entry or its history is missing. The installed Find.Archive is the current faction's only, so the driver
        // reads every faction's through MP.WorldComp.factionData.
        public static Archive FactionArchive(int factionId)
        {
            if (MP.game == null)
                return null;
            var comp = MP.WorldComp;
            if (comp == null || comp.factionData == null || !comp.factionData.TryGetValue(factionId, out var data) ||
                data == null || data.history == null)
                return null;
            return data.history.archive;
        }

        // The archive of each entry of MP.WorldComp.factionData, by ascending faction id; null for an entry without a
        // history. A foreach loop builds the list, as in FactionResearch: the dictionary's values are a mod type.
        public static List<KeyValuePair<int, Archive>> FactionArchives()
        {
            var list = new List<KeyValuePair<int, Archive>>();
            if (MP.game == null)
                return list;
            var comp = MP.WorldComp;
            if (comp == null || comp.factionData == null)
                return list;
            foreach (var entry in comp.factionData)
            {
                var history = entry.Value == null ? null : entry.Value.history;
                list.Add(new KeyValuePair<int, Archive>(entry.Key, history == null ? null : history.archive));
            }
            list.Sort((x, y) => x.Key.CompareTo(y.Key));
            return list;
        }

        // The History view of world news W5 (design 6.8): Multiplayer.Client.Factions.WorldNewsView.ListFor(Archive),
        // looked up by name once, so the driver builds and runs on a build without it (the control build).
        private static MethodInfo historyViewMethod;
        private static bool historyViewLooked;

        private static MethodInfo HistoryViewMethod()
        {
            if (!historyViewLooked)
            {
                historyViewLooked = true;
                var type = AccessTools.TypeByName("Multiplayer.Client.Factions.WorldNewsView");
                historyViewMethod = type == null ? null : AccessTools.Method(type, "ListFor", new[] { typeof(Archive) });
            }
            return historyViewMethod;
        }

        /// <summary>Whether this build has the History view of W5. Without it the History tab reads Find.Archive.
        /// </summary>
        public static bool HasHistoryView() => HistoryViewMethod() != null;

        /// <summary>What this build's History tab lists for the installed archive (this PC's faction outside a tick):
        /// WorldNewsView.ListFor(Find.Archive) when the build has it, else Find.Archive's own entries. A null from the
        /// view or a missing archive gives an empty list.</summary>
        public static List<IArchivable> HistoryView()
        {
            var archive = Find.Archive;
            if (archive == null)
                return new List<IArchivable>();
            var method = HistoryViewMethod();
            if (method == null)
                return archive.ArchivablesListForReading;
            return method.Invoke(null, new object[] { archive }) as List<IArchivable> ?? new List<IArchivable>();
        }

        /// <summary>The path of the node reached from the debug action that DebugActionPath finds for the normalized
        /// label by the children with exactly these labels, one per level (Add Game Condition... / Aurora / 1 hour), or
        /// null. A node that builds its children (a child getter) builds them on first use.</summary>
        public static string DebugNodePath(string normalizedLabel, params string[] labels)
        {
            foreach (var tab in DebugRoot().children)
            {
                var node = FindAction(tab, normalizedLabel);
                if (node == null)
                    continue;
                foreach (var label in labels)
                {
                    node.TrySetupChildren();
                    LudeonTK.DebugActionNode next = null;
                    foreach (var child in node.children)
                    {
                        if (child.label == label)
                        {
                            next = child;
                            break;
                        }
                    }
                    if (next == null)
                        return null;
                    node = next;
                }
                return node.NodePath();
            }
            return null;
        }

        // ---- A234 L7: devaction and the DLC rows ----

        private const int ChildLabelsShown = 12;

        /// <summary>The path of the leaf reached from the first debug action whose label DebugLabels.IsActionLoose
        /// accepts (with or without "..." and "T: ") by one child per token, each matched by DebugLabels.ChildMatches,
        /// or null with the refusal: no node, no child (with the first 12 child labels), two children that match one
        /// token, or a node that still has children (entering it would open the debug window on every PC). Each level
        /// builds its children first, as DebugNodePath does. DebugSync.HandleCmd drops an unknown path without a word,
        /// so the caller never sends a path this method did not return.</summary>
        public static string DebugNodePathMatching(string normalizedLabel, IReadOnlyList<string> childTokens,
            out string refusal)
        {
            refusal = null;
            LudeonTK.DebugActionNode node = null;
            foreach (var tab in DebugRoot().children)
            {
                node = FindActionLoose(tab, normalizedLabel);
                if (node != null)
                    break;
            }
            if (node == null)
            {
                refusal = "no node " + normalizedLabel;
                return null;
            }
            foreach (var token in childTokens)
            {
                node.TrySetupChildren();
                LudeonTK.DebugActionNode next = null;
                foreach (var child in node.children)
                {
                    if (!DebugLabels.ChildMatches(child.label, token))
                        continue;
                    if (next != null)
                    {
                        refusal = "two children match '" + token + "' under " + node.NodePath();
                        return null;
                    }
                    next = child;
                }
                if (next == null)
                {
                    refusal = "no child '" + token + "' under " + node.NodePath() + "; children: " + ChildLabels(node);
                    return null;
                }
                node = next;
            }
            node.TrySetupChildren();
            if (node.children.Count > 0)
            {
                refusal = node.NodePath() + " has children, name one: " + ChildLabels(node);
                return null;
            }
            return node.NodePath();
        }

        /// <summary>The first of the child token lists that leads from the debug node `label` to an action, with the labels of
        /// the children it passes; null with the reason of the last refusal (which names the children of the node it stopped
        /// at) when none does. Nothing is sent.</summary>
        public static IReadOnlyList<string> ResolveQuestChildren(string label, IReadOnlyList<IReadOnlyList<string>> candidates,
            out IReadOnlyList<string> labels, out string refusal)
        {
            labels = new string[0];
            refusal = null;
            foreach (var candidate in candidates)
            {
                LudeonTK.DebugActionNode node = null;
                foreach (var tab in DebugRoot().children)
                {
                    node = FindActionLoose(tab, label);
                    if (node != null)
                        break;
                }
                if (node == null)
                    throw new System.InvalidOperationException("devaction: no node " + label);

                var passed = new List<string>();
                var ok = true;
                foreach (var token in candidate)
                {
                    node.TrySetupChildren();
                    LudeonTK.DebugActionNode next = null;
                    foreach (var child in node.children)
                        if (DebugLabels.ChildMatches(child.label, token))
                        {
                            next = child;
                            break;
                        }
                    if (next == null)
                    {
                        refusal = "no child '" + token + "' under " + node.NodePath() + "; children: " + ChildLabels(node);
                        ok = false;
                        break;
                    }
                    passed.Add(next.label);
                    node = next;
                }
                if (!ok)
                    continue;
                node.TrySetupChildren();
                if (node.children.Count > 0)
                {
                    refusal = node.NodePath() + " has children, name one: " + ChildLabels(node);
                    continue;
                }
                labels = passed;
                return candidate;
            }
            return null;
        }

        private static LudeonTK.DebugActionNode FindActionLoose(LudeonTK.DebugActionNode node, string normalizedLabel)
        {
            foreach (var child in node.children)
            {
                if (DebugLabels.IsActionLoose(child.label, normalizedLabel))
                    return child;
                var deeper = FindActionLoose(child, normalizedLabel);
                if (deeper != null)
                    return deeper;
            }
            return null;
        }

        private static string ChildLabels(LudeonTK.DebugActionNode node)
        {
            var labels = new List<string>();
            foreach (var child in node.children)
            {
                if (labels.Count == ChildLabelsShown)
                {
                    labels.Add("...");
                    break;
                }
                labels.Add(child.label);
            }
            return string.Join(", ", labels.ToArray());
        }

        /// <summary>The actionType name of the node at the path, found the way DebugSync.HandleCmd finds it on every PC
        /// (Action, ToolMap, ToolMapForPawns, ToolWorld), or null when the path does not resolve.</summary>
        public static string DebugNodeActionType(string path)
        {
            var node = DebugSync.RecreateGraphAndGetNode(path);
            return node == null ? null : node.actionType.ToString();
        }

        /// <summary>The click of the debug window on the node of the path: DebugActionNode.Enter, which the mod wraps in
        /// MpDebugAction. A node with children would open the window, so the caller passes a leaf.</summary>
        public static void ClickDebugNode(string path)
        {
            var node = DebugSync.RecreateGraphAndGetNode(path);
            if (node == null)
                throw new InvalidOperationException("the debug tree has no node " + path);
            node.Enter(null);
        }

        /// <summary>The quest's colony as the important quest gate counts it (QuestOwners.ColonyOf, L3): W3's record
        /// when real, else the colony of the map parents its parts name, else the faction of its spawn parts' pawn;
        /// null when none of them names a colony or the game has no multifaction.</summary>
        public static int? QuestColonyOf(Quest quest) => QuestOwners.ColonyOf(quest);

        /// <summary>Whether a GrowthMomentSession for the pawn exists in any map's session manager or the world's. It
        /// walks the sessions itself: GrowthMomentSession.GetSessionFor reads pawn.Map, which is null once the pawn
        /// left its map (R-BIO1 reads it after the kidnap).</summary>
        public static bool HasGrowthSession(Pawn pawn)
        {
            if (MP.game == null)
                return false;
            foreach (var map in Find.Maps)
            {
                var comp = map.MpComp();
                if (comp == null)
                    continue;
                foreach (var session in comp.sessionManager.AllSessions)
                    if (session is GrowthMomentSession growth && growth.Pawn == pawn)
                        return true;
            }
            var world = MP.WorldComp;
            if (world != null)
                foreach (var session in world.sessionManager.AllSessions)
                    if (session is GrowthMomentSession growth && growth.Pawn == pawn)
                        return true;
            return false;
        }

        /// <summary>The read key growth-option (R-BIO2): whether the pawn's growth moment session offers this PC the
        /// colonist bar's option to open the growth window, for an entry on the session's map
        /// (GrowthMomentSession.GetBlockingWindowOptions, the option a player of any faction with a pawn on that map
        /// is offered). "1" or "0", "none" without a session for the pawn on a map. BIO-2 offers it to the child's own
        /// players only.</summary>
        public static string GrowthWindowOption(Pawn pawn)
        {
            if (MP.game == null || pawn == null)
                return "none";
            foreach (var map in Find.Maps)
            {
                var comp = map.MpComp();
                if (comp == null)
                    continue;
                foreach (var session in comp.sessionManager.AllSessions)
                    if (session is GrowthMomentSession growth && growth.Pawn == pawn)
                        return growth.GetBlockingWindowOptions(new ColonistBar.Entry(pawn, growth.Map, 0)) == null
                            ? "0"
                            : "1";
            }
            return "none";
        }

        /// <summary>Sets the zone's "Pause when satisfied" inside a watch of SyncFields.SyncFishingZoneValues, as the
        /// fishing tab's checkbox does, so the change goes out as the synced field command.</summary>
        public static void SetFishingPause(Zone_Fishing zone, bool value)
        {
            RequireInterface("a synced field write");
            SyncFieldUtil.FieldWatchPrefix();
            try
            {
                SyncFields.SyncFishingZoneValues.Watch(zone);
                zone.pauseWhenSatisfied = value;
            }
            finally
            {
                SyncFieldUtil.FieldWatchPostfix();
            }
        }

        /// <summary>The Escape menu's save: a SaveGameWindow with the name and its private Accept, bound by name with
        /// reflection so the driver builds on f1efeada and after L5 changes the window. It takes Accept(bool) with
        /// false (the OK button), else the only Accept without parameters, and throws when neither exists. From 5708
        /// on (L5) the window has only Accept(), which calls Autosaving.SaveFromEscapeMenu, so the second bind runs
        /// (DriverRulesTest.SaveMenu_BindsTheWindowsOnlyAccept).</summary>
        public static void SaveFromMenu(string name)
        {
            var window = new SaveGameWindow(name);
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var withBool = typeof(SaveGameWindow).GetMethod("Accept", flags, null, new[] { typeof(bool) }, null);
            if (withBool != null)
            {
                withBool.Invoke(window, new object[] { false });
                return;
            }
            var bare = typeof(SaveGameWindow).GetMethod("Accept", flags, null, Type.EmptyTypes, null);
            if (bare == null)
                throw new InvalidOperationException("SaveGameWindow.Accept not found");
            bare.Invoke(window, null);
        }

        /// <summary>Whether the replays folder holds &lt;name&gt;.zip, the file the Escape menu's save writes.</summary>
        public static bool ReplayFileExists(string name) => File.Exists(Path.Combine(MP.ReplaysDir, name + ".zip"));

        /// <summary>The psychic ritual's synced CreateSession at the spot (its map must be the current map: the method
        /// syncs with SyncContext.CurrentMap). Throws when the def is not an invocation circle ritual.</summary>
        public static void CreatePsychicRitualSession(PsychicRitualDef ritual, Thing spot)
        {
            if (!(ritual is PsychicRitualDef_InvocationCircle circle))
                throw new InvalidOperationException(ritual.defName + " is not an invocation circle ritual");
            PsychicRitualSession.CreateSession(circle, spot);
        }

        /// <summary>Whether the map holds a psychic ritual session.</summary>
        public static bool HasPsychicRitualSession(Map map)
        {
            var comp = map.MpComp();
            return comp != null && comp.sessionManager.GetFirstOfType<PsychicRitualSession>() != null;
        }

        /// <summary>The synced Start of the map's psychic ritual session with its default role assignment; false when
        /// the map holds none.</summary>
        public static bool StartPsychicRitualSession(Map map)
        {
            var comp = map.MpComp();
            var session = comp == null ? null : comp.sessionManager.GetFirstOfType<PsychicRitualSession>();
            if (session == null)
                return false;
            session.Start();
            return true;
        }

        // ---- the caravan rows (split-owner, dlc-bio1-return): test-only reads and calls ----

        // The one open session that carries transferables: the world's splitting session, else a forming session on any
        // map. Typed object so that no mod type stands in a signature.
        private static object OpenTransferSession()
        {
            var split = MP.WorldComp?.sessionManager.GetFirstOfType<CaravanSplittingSession>();
            if (split != null) return split;
            foreach (var map in Find.Maps)
            {
                var form = map.MpComp()?.sessionManager.GetFirstOfType<CaravanFormingSession>();
                if (form != null) return form;
            }
            return null;
        }

        private static Transferable TransferableOf(object session, int thingId)
        {
            var typed = session as Multiplayer.API.ISessionWithTransferables;
            return typed?.GetTransferableByThingId(thingId);
        }

        /// <summary>The count of the transferable that holds the thing in the open session, or none.</summary>
        public static string TransferCountOf(int thingId)
        {
            if (MP.game == null)
                return "none";
            var tr = TransferableOf(OpenTransferSession(), thingId);
            return tr == null ? "none" : tr.CountToTransfer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Sets the count inside a watch of SyncFields.SyncTradeableCount, as the dialog's count buttons do, so
        /// the change goes out as the synced field command and every PC applies it (the session's issuer check runs on
        /// each). The field buffers its changes, so this PC shows the new value at once, whatever the other PCs do.</summary>
        public static void SetTransferCount(int thingId, int count)
        {
            var session = OpenTransferSession();
            var tr = TransferableOf(session, thingId);
            if (tr == null)
                throw new InvalidOperationException("transfer-count: no open session holds thing " + thingId);
            RequireInterface("a synced field write");
            SyncFieldUtil.FieldWatchPrefix();
            try
            {
                SyncFields.SyncTradeableCount.Watch(new MpTransferableReference((Multiplayer.API.ISessionWithTransferables)session, tr));
                tr.CountToTransfer = count;
            }
            finally
            {
                SyncFieldUtil.FieldWatchPostfix();
            }
        }

        /// <summary>Whether the map holds a caravan forming session.</summary>
        public static bool HasFormingSession(Map map) =>
            map.MpComp()?.sessionManager.GetFirstOfType<CaravanFormingSession>() != null;

        /// <summary>The call the forming dialog's debug button "Send instantly" makes: the session's synced, debug-only
        /// DebugTryFormCaravanInstantly, which forms the caravan from the selected pawns and ends the session.</summary>
        public static void FormInstantly(Map map)
        {
            var session = map.MpComp()?.sessionManager.GetFirstOfType<CaravanFormingSession>();
            if (session == null)
                throw new InvalidOperationException("form-instant: map " + map.uniqueID + " holds no forming session");
            session.DebugTryFormCaravanInstantly();
        }

        /// <summary>The player's Enter click for a caravan standing on the map's own settlement: the option the map
        /// parent offers the caravan (the mod syncs the action of each option when the list is built, SyncActions).
        /// DlcChecks.EnterOptionIndex picks it; a wrong word lists the labels.</summary>
        public static void EnterCaravan(Caravan caravan, Map map)
        {
            var options = new List<FloatMenuOption>(map.Parent.GetFloatMenuOptions(caravan));
            var labels = new List<string>();
            foreach (var option in options)
                labels.Add(option.Label ?? "");
            var at = DlcChecks.EnterOptionIndex(labels, out var refusal);
            if (at < 0)
                throw new InvalidOperationException("caravan-enter: " + refusal);
            if (options[at].Disabled || options[at].action == null)
                throw new InvalidOperationException("caravan-enter: the option is disabled: " + labels[at]);
            options[at].action();
        }

        // ---- the trade row (dlc-trade) ----

        /// <summary>Whether the server lets this player use debug commands: the answer the server gave in InitPlayerData
        /// (PlayerData.canUseDevMode, from CommandHandler.CanUseDevMode, the server's own debugMode and dev mode scope),
        /// which is what the server decides a devaction by. MultiplayerGameComp.debugMode is the flag the world was saved
        /// with and a later change of settings.toml does not touch it.</summary>
        public static bool DebugModeOn() => MP.game != null && (MP.GameComp.LocalPlayerDataOrNull?.canUseDevMode ?? false);

        /// <summary>The count of open trade sessions of the world, or none without a world.</summary>
        public static string TradeSessionCount()
        {
            if (MP.game == null || MP.WorldComp == null)
                return "none";
            return MP.WorldComp.trading.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The number of players this PC counts as looking at the map (AsyncTime().CurrentPlayerCount, which the
        /// PlayerCount command changes), or none without the map. It reads only.</summary>
        public static string ViewerCount(int mapId)
        {
            foreach (var m in Find.Maps)
                if (m.uniqueID == mapId)
                    return m.AsyncTime()?.CurrentPlayerCount.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none";
            return "none";
        }

        /// <summary>`map=<id>,world=<0|1>`: the id of the map the game's own pointer is at (Current.Game.CurrentMap, none when the
        /// player has no map), and 1 while the planet view is shown. It is the map a view step moves the viewer away from: the
        /// view command reports it as the previous map, so a count taken off the wrong map shows in the viewer counts. It reads only.</summary>
        public static string CurrentMapText()
        {
            var game = Current.Game;
            if (game == null)
                return "none";
            var map = game.CurrentMap;
            return "map=" + (map == null ? "none" : map.uniqueID.ToString(System.Globalization.CultureInfo.InvariantCulture)) +
                   ",world=" + (RimWorld.Planet.WorldRendererUtility.WorldSelected ? "1" : "0");
        }

        /// <summary>The count of spawned pawns on the map that can trade now, or none without the map.</summary>
        public static string TraderCount(int mapId)
        {
            Map map = null;
            foreach (var m in Find.Maps)
                if (m.uniqueID == mapId)
                    map = m;
            if (map == null)
                return "none";
            var count = 0;
            foreach (var pawn in map.mapPawns.AllPawnsSpawned)
                if (pawn.CanTradeNow)
                    count++;
            return count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The lowest thing id among the spawned pawns on the map that can trade now, and how many pawns were
        /// spawned there, so a refusal can say what was seen. -1 when none can trade.</summary>
        public static int FirstTraderId(Map map, out int spawned)
        {
            var ids = new List<int>();
            spawned = 0;
            foreach (var pawn in map.mapPawns.AllPawnsSpawned)
            {
                spawned++;
                if (pawn.CanTradeNow)
                    ids.Add(pawn.thingIDNumber);
            }
            return DlcChecks.PickThing(ids, newest: false) ?? -1;
        }

        /// <summary>The trade window's Cancel button: the synced CancelTradeSession of the world's first trade session,
        /// which removes the session and gives a quest-carrying trader's quest on every PC (TRADE-1).</summary>
        public static void CancelTradeSession()
        {
            if (MP.game == null || MP.WorldComp == null || MP.WorldComp.trading.Count == 0)
                throw new InvalidOperationException("trade-cancel: no trade session is open");
            TradingWindow.CancelTradeSession(MP.WorldComp.trading[0]);
        }

        /// <summary>The call the splitting dialog's Accept button makes (a synced method).</summary>
        public static void AcceptSplit()
        {
            var session = MP.WorldComp?.sessionManager.GetFirstOfType<CaravanSplittingSession>();
            if (session == null)
                throw new InvalidOperationException("split-accept: no splitting session is open");
            session.AcceptSplitSession();
        }

        /// <summary>The id of the caravan that holds the pawn, or none.</summary>
        public static string CaravanOfPawn(Pawn pawn)
        {
            if (pawn == null || Find.WorldObjects == null)
                return "none";
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (caravan.PawnsListForReading.Contains(pawn))
                    return caravan.ID.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "none";
        }

        // The presence stream's two readers. Rows is -1 when the reader declined (outside the interface or a thrown read).
        public static (int Rows, int Colonies) ReadPresence()
        {
            var facts = PresenceReader.Read();
            if (facts == null)
                return (-1, -1);
            return (PresenceRows.Build(facts).Count, facts.Colonies.Count);
        }

        public static int ReadSnapshots() => ColonySnapshotReader.Read().Count;

        public static int PresenceFailures() => PresenceReader.Failures;

        public static (int Count, string Restored, int MapId, string Reason) LastRecall() =>
            (ViewRecallClient.Restores, ViewRecallClient.LastRestored, ViewRecallClient.LastMapId, ViewRecallClient.LastReason);

#if HARNESS_CONTROL_PRESENCE_ADVANCE
        // Control build only: adds one tick to the first map from outside the game's tick.
        public static void AdvanceOneMapTick()
        {
            var map = Find.Maps.FirstOrDefault();
            if (map != null)
                map.AsyncTime().mapTicks++;
        }
#endif

        /// <summary>The count of caravans of the player colonies in the world (an NPC faction's caravan is left out, so
        /// the count does not move with the world's own traffic); none without a world.</summary>
        public static string CaravanCount()
        {
            if (Find.WorldObjects == null)
                return "none";
            var count = 0;
            foreach (var caravan in Find.WorldObjects.Caravans)
                if (caravan.Faction != null && caravan.Faction.IsPlayer)
                    count++;
            return count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
