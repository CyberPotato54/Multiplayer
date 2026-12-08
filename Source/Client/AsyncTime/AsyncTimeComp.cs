using System;
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Patches;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Saving;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client
{
    public class AsyncTimeComp : IExposable, ITickable
    {
        public static Map tickingMap;
        public static Map executingCmdMap;

        // A pausing session on the map or the world stops the map. Otherwise it ticks at its own rate, and while async
        // time is on and the map is in a visit link group, at the lowest own rate of the group's live maps (addendum
        // 3.4). The others' rates have no session check, so a blocking session on another map stops that map only.
        public float TickRateMultiplier(TimeSpeed speed)
        {
            if (PausedBySession())
                return 0f;

            var own = OwnRate(speed);

            if (Multiplayer.game?.gameComp?.asyncTime == true)
            {
                var group = Multiplayer.game?.worldComp?.visitLinks?.GroupOf(map.uniqueID);
                if (group is { Length: > 1 })
                {
                    var others = othersRates ??= new List<float>();
                    others.Clear();
                    foreach (var id in group)
                    {
                        if (id == map.uniqueID) continue;
                        var other = Find.Maps.GetById(id)?.AsyncTime();
                        if (other == null) continue;
                        others.Add(other.OwnRate(speed));
                    }

                    return VisitLinkRules.GroupRate(own, others);
                }
            }

            return own;
        }

        // Whether a pausing session on the map or the world stops it. TickRateMultiplier decides with this and so does
        // the speed reason of the interface, so the two cannot disagree.
        public bool PausedBySession()
        {
            var comp = map.MpComp();

            return comp.sessionManager.IsAnySessionCurrentlyPausing(map) ||
                   Multiplayer.WorldComp.sessionManager.IsAnySessionCurrentlyPausing(map);
        }

        // Whether the time slower holds this map at Normal. OwnRate decides with this and so does the speed reason.
        public bool IsForcedNormal => mapTicks < slower.forceNormalSpeedUntil;

        // The others' own rates for GroupRate, reused so that a linked map allocates nothing on each read of its rate
        // (about 32 reads per map and Timer value at Ultrafast, and every UI frame). One buffer per thread; OwnRate
        // never reads a rate, so nothing refills it while it is in use.
        [ThreadStatic] private static List<float> othersRates;

        // The rate of this map alone: the time slower's forced Normal, then the speed. No session check.
        public float OwnRate(TimeSpeed speed)
        {
            if (IsForcedNormal)
                return speed == TimeSpeed.Paused ? 0 : 1;

            switch (speed)
            {
                case TimeSpeed.Paused:
                    return 0f;
                case TimeSpeed.Normal:
                    return 1f;
                case TimeSpeed.Fast:
                    return 3f;
                case TimeSpeed.Superfast:
                    if (nothingHappeningCached)
                        return 12f;
                    return 6f;
                case TimeSpeed.Ultrafast:
                    return 15f;
                default:
                    return -1f;
            }
        }

        // Speed propagation (addendum 3.5): while async time is on, a write to a map of a visit link group also writes
        // every other live map of the group, alone. The flag stops a write from propagating again. A map in no group (a
        // new map in its initializer included) writes only itself, and the load path writes the field directly and
        // never propagates.
        // Inside a map command (ruling A150) the write of a map that lies in an edge of the record, a suspended edge
        // included, is the map's speed request of the command's Timer value, which TickPatch.Timer holds while a
        // command runs, and the map's current group takes the speed ApplySetterWrite returns, as a MapTimeSpeed takes
        // it. The only writer there is the letter pause, which writes Paused, so the group ends at Paused in every
        // order with a MapTimeSpeed or a vote of that Timer value. The rule decides by the edges, which only the census
        // changes, so a map that a hold pause of the same Timer value cut off records the write too (the Task 21 round
        // 3 review), and a map in no edge gets its value back. A write outside a command reaches no rule: a tick's
        // letter pause runs in one order on every client, and the gravship landing's write from a frame update is a
        // residual the plan names.
        public TimeSpeed DesiredTimeSpeed
        {
            get => timeSpeedInt;
            set
            {
                var speed = value;
                if (!propagatingSpeed && Multiplayer.game?.gameComp?.asyncTime == true)
                {
                    var group = Multiplayer.game?.worldComp?.visitLinks?.GroupOf(map.uniqueID);
                    if (executingCmdMap != null && group != null)
                        speed = (TimeSpeed)VisitLinkRules.ApplySetterWrite(Multiplayer.WorldComp.visitLinks.State,
                            group, map.uniqueID, TickPatch.Timer, (byte)value);

                    if (group is { Length: > 1 })
                    {
                        propagatingSpeed = true;
                        try
                        {
                            foreach (var id in group)
                                if (id != map.uniqueID)
                                    Find.Maps.GetById(id)?.AsyncTime()?.SetSpeedNoPropagation(speed);
                        }
                        finally
                        {
                            propagatingSpeed = false;
                        }
                    }
                }

                timeSpeedInt = speed;
            }
        }

        private static bool propagatingSpeed;

        // Writes this map's speed alone: the setter's propagation, the MapTimeSpeed handler and the census.
        internal void SetSpeedNoPropagation(TimeSpeed speed) => timeSpeedInt = speed;

        public bool Paused => this.ActualRateMultiplier(DesiredTimeSpeed) == 0f;

        public float TimeToTickThrough { get; set; }

        public Queue<ScheduledCommand> Cmds => cmds;

        public int TickableId => map.uniqueID;

        public int GameStartAbsTick
        {
            get
            {
                if (gameStartAbsTickMap == 0)
                {
                    gameStartAbsTickMap = Find.TickManager?.gameStartAbsTick ?? 0;
                }

                return gameStartAbsTickMap;
            }
        }

        // The same value as GameStartAbsTick, read without caching it into the saved field. The interface reads this, so
        // that a window is never the first caller that fills the field of a map that does not tick.
        public int GameStartAbsTickPeek =>
            gameStartAbsTickMap != 0 ? gameStartAbsTickMap : Find.TickManager?.gameStartAbsTick ?? 0;

        public Map map;
        public int mapTicks;
        private int gameStartAbsTickMap;
        private TimeSpeed timeSpeedInt;
        public bool forcedNormalSpeed;
        public int eventCount;

        public TimeSlower slower = new();

        public TickList tickListNormal = new(TickerType.Normal);
        public TickList tickListRare = new(TickerType.Rare);
        public TickList tickListLong = new(TickerType.Long);

        // Shared random state for ticking and commands
        public ulong randState;

        public Queue<ScheduledCommand> cmds = new();

        public int CurrentPlayerCount { get; private set; }
        public int VTR => CurrentPlayerCount > 0 ? VTRSync.MinimumVtr : VTRSync.MaximumVtr;

        public AsyncTimeComp(Map map, int gameStartAbsTick = 0)
        {
            this.map = map;
            this.gameStartAbsTickMap = gameStartAbsTick;

            // Use the world's constant rand seed and map tile ID as our initial randState.
            // Only fill the seed part, leave the iterations out.
            randState = (uint)Gen.HashCombineInt(map.uniqueID, Find.World.ConstantRandSeed);
        }

        // The map was removed from the game, in a tick of its own (a labyrinth's map component, the metal hell closing from
        // a thing tick). Disposed is the end of Game.DeinitAndRemoveMap and stays false when a step after maps.Remove
        // throws (Scenario.MapRemoved, Notify_MyMapRemoved), so a map that left Find.Maps counts too.
        public bool MapGone => map.Disposed || !Find.Maps.Contains(map);

        public void Tick()
        {
            tickingMap = map;
            int randDepth = Rand.stateStack.Count;
            PreContext();

            //SimpleProfiler.Start();

            // The count behind VTR changes only through commands, which run before DoTick, so it is stable here.
            var viewed = VTR == VTRSync.MinimumVtr;

            try
            {
                map.MapPreTick();
                mapTicks++;
                Find.TickManager.ticksGameInt = mapTicks;

                //Either This line or PathFinderPatch can be commented out
                //ForeCompeleScheduledJobs here can prevent all Multithread Races,
                //but also force pathfinder to be done before tick runing
                //PathFinderPatch is the other way try to snapshot everything worker threads are using
                var pathStart = TimingClock.Timestamp();
                map.pathFinder.ForceCompleteScheduledJobs();
                var listsStart = TimingClock.Timestamp();

                tickListNormal.Tick();
                tickListRare.Tick();
                tickListLong.Tick();

                var listsEnd = TimingClock.Timestamp();
                ClientTiming.Ticks.AddMapParts(map.uniqueID, viewed, TimingClock.Ms(pathStart, listsStart),
                    TimingClock.Ms(listsStart, listsEnd));

                // A map that removed itself in its tick lists (the metal hell from a thing tick) gets no more steps: vanilla's
                // storyteller never targets a removed map, and the map's sessions and quests belong to it.
                if (!MapGone)
                {
                    TickMapSessions();

                    Find.Storyteller.StorytellerTick();
                    Find.StoryWatcher.StoryWatcherTick();

                    QuestManagerTickAsyncTime();
                }

                // The map is gone when it removed itself in this tick (a labyrinth's map component in the
                // MapPostTick, the metal hell from a thing tick). Vanilla gives a removed map no more steps; its
                // managers read a disposed map (NREs in TempTerrainManager with Odyssey). The map's own post tick can
                // be the one that removes it, so the steps after it are checked again.
                if (!MapGone)
                    map.MapPostTick();

                if (!MapGone)
                {
                    Find.TickManager.ticksThisFrame = 1;
                    map.postTickVisuals.ProcessPostTickVisuals();
                    Find.TickManager.ticksThisFrame = 0;

                    UpdateManagers();
                    CacheNothingHappening();
                }
            }
            finally
            {
                RestoreRandStack(randDepth + 1, this);
                PostContext();
                Multiplayer.game.sync.TryAddMapRandomState(map.uniqueID, randState);
                eventCount++;
                tickingMap = null;

                //SimpleProfiler.Pause();
            }
        }

        // What the post-load tick sets up that later frames read, for a map that takes no tick after the load (see
        // LoadTickPolicy): the manager updates that CancelMapManagersUpdate blocks in MapUpdate, and the cached
        // nothing-happening flag that TickRateMultiplier reads. No counter, tick list, storyteller or map tick runs.
        public void InitAfterLoad()
        {
            // The same context the tick gave these steps (Multiplayer.Ticking), so they behave as they did after it.
            tickingMap = map;
            PreContext();

            try
            {
                UpdateManagers();
                CacheNothingHappening();
            }
            finally
            {
                PostContext();
                tickingMap = null;
            }
        }

        public void TickMapSessions()
        {
            map.MpComp().sessionManager.TickSessions();
        }

        // These are normally called in Map.MapUpdate() and react to changes in the game state even when the game is paused (not ticking)
        // Update() methods are not deterministic, but in multiplayer all game state changes (which don't happen during ticking) happen in commands
        // Thus these methods can be moved to Tick() and ExecuteCmd() by way of this method
        public void UpdateManagers()
        {
            map.regionGrid.UpdateClean();
            map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();

            map.powerNetManager.UpdatePowerNetsAndConnections_First();
            map.glowGrid.GlowGridUpdate_First();
        }

        // The clocks to put back, one for each open bracket of this map. Brackets nest on one map: a quest cached with
        // this map that is read or cleaned up inside the map's own tick opens the bracket again (SetContextForQuest).
        // A single field let the inner PreContext save the map's clock over the clock the outer one had saved, and the
        // outer PostContext then left the map's tick count in ticksGameInt, which world-context code reads as the world
        // clock (the A219 WMD report). The faction and Rand pushes are already one per bracket and stay balanced.
        private readonly ContextValueStack<TimeSnapshot?> savedTimes = new();

        public void PreContext()
        {
            map.PushFaction(
                !Multiplayer.GameComp.multifaction || map.ParentFaction is { IsPlayer: true }
                    ? map.ParentFaction
                    : Multiplayer.WorldComp.spectatorFaction,
                force: true);

            savedTimes.Save(TimeSnapshot.GetAndSetFromMap(map));

            Rand.PushState();
            Rand.StateCompressed = randState;

            // Reset the effects of SkyManager.SkyManagerUpdate
            map.skyManager.curSkyGlowInt = map.skyManager.CurrentSkyTarget().glow;
        }

        public void PostContext()
        {
            if (savedTimes.TryRestore(out var saved))
                saved?.Set();

            randState = Rand.StateCompressed;
            Rand.PopState();

            map.PopFaction();
        }

        // A Rand push left unpopped by an exception would otherwise be saved as the context's state, orphan the
        // context's own entry and keep the stack too deep (which disables desync traces) for the rest of the session
        public static void RestoreRandStack(int depth, object context)
        {
            int count = Rand.stateStack.Count;
            if (count == depth) return;

            Log.ErrorOnce($"Multiplayer: unbalanced Rand push/pop in {context}: stack depth {count}, expected {depth}", 0x5A3D17 ^ depth);

            while (Rand.stateStack.Count > depth)
                Rand.PopState();
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref mapTicks, "mapTicks");
            Scribe_Values.Look(ref timeSpeedInt, "timeSpeed");

            Scribe_Values.Look(ref gameStartAbsTickMap, "gameStartAbsTickMap");

            Scribe_Custom.LookULong(ref randState, "randState", 1);
        }

        // Only ViewerCountCarry, after an in-process reload, puts a count back.
        public void RestorePlayerCount(int count) => CurrentPlayerCount = count;

        public int IncreasePlayerCount() => CurrentPlayerCount += 1;
        // This should never go below 0, this is just defensive programming. Hopefully not needed anymore, but
        // nevertheless still left.
        public int DecreasePlayerCount() => CurrentPlayerCount = Math.Max(0, CurrentPlayerCount - 1);

        public void FinalizeInit()
        {
            // An asynchronous long event runs this on a worker thread while the main thread handles packets: a load
            // that changes the scene (Loader.ReloadGame), or a map that a tick generates (the labyrinth). The held
            // commands and the world queue are the main thread's. The main thread appends every arriving command to the
            // held lists and adds lists to their dictionary (MultiplayerSession.ScheduleCommand), and a lookup while
            // that dictionary grows can return another map's list or throw; an exception here ends
            // Map.FinalizeLoading before the map's time is put back. So this thread reads neither. The queue is taken
            // on the main thread when the long event ends, and after a load Loader.PostLoad then sets every queue.
            if (!UnityData.IsInMainThread)
            {
                cmds = new Queue<ScheduledCommand>();
                LongEventHandler.ExecuteWhenFinished(TakeHeldCommands);
                return;
            }

            TakeHeldCommands();
        }

        // On the main thread only. A held command that the world queue already holds runs from there
        // (CommandQueues.ForNewMap).
        private void TakeHeldCommands()
        {
            cmds = new Queue<ScheduledCommand>(CommandQueues.ForNewMap(
                Multiplayer.session?.dataSnapshot?.MapCmds.GetValueSafe(map.uniqueID),
                Multiplayer.game?.asyncWorldTimeComp?.cmds ?? new Queue<ScheduledCommand>()
            ));

            Log.Message($"Init map with cmds {cmds.Count}");
        }

        public static bool keepTheMap;
        public static List<object> prevSelected;

        public void ExecuteCmd(ScheduledCommand cmd)
        {
            CommandType cmdType = cmd.type;
            LoggingByteReader data = new LoggingByteReader(cmd.data);
            data.Log.Node($"{cmdType} Map {map.uniqueID}");

            MpContext context = data.MpContext();

            keepTheMap = false;
            var prevMap = Current.Game.CurrentMap;
            Current.Game.currentMapIndex = (sbyte)map.Index;

            executingCmdMap = map;
            TickPatch.currentExecutingCmdIssuedBySelf = cmd.IsIssuedBySelf() && !TickPatch.Simulating;
            TickPatch.currentExecutingCmdType = cmdType;
            // The command's own faction id for the session owner checks (SessionIssuer). The previous value is taken here and
            // the id is entered as the first statement of the try, so the finally puts it back even if the setup throws
            var previousIssuer = SessionIssuer.executingFactionId;
            var previousIssuerPlayer = SessionIssuer.executingPlayerId;

            int randDepth = Rand.stateStack.Count;
            PreContext();
            map.PushFaction(cmd.GetFaction(), force: true);

            context.map = map;

            prevSelected = Find.Selector.selected;
            Find.Selector.selected = new List<object>();

            SelectorDeselectPatch.deselected = new List<object>();

            bool prevDevMode = Prefs.data.devMode;
            bool prevGodMode = DebugSettings.godMode;
            Multiplayer.GameComp.playerData.GetValueOrDefault(cmd.playerId)?.SetContext();

            try
            {
                SessionIssuer.EnterCommand(cmd.factionId);
                SessionIssuer.EnterPlayer(cmd.playerId);
                if (cmdType == CommandType.Sync)
                {
                    var handler = SyncUtil.HandleCmd(data);
                    data.Log.current.text = handler.ToString();
                }

                if (cmdType == CommandType.DebugTools)
                {
                    DebugSync.HandleCmd(data);
                }

                if (cmdType == CommandType.MapTimeSpeed && Multiplayer.GameComp.asyncTime)
                {
                    TimeSpeed speed = (TimeSpeed)data.ReadByte();

                    // The hold marker, the speed request of this Timer value and the group write (Task 17b, ruling
                    // A132). Each listed map takes its speed alone, and an id with no live map is skipped.
                    var suspended = VisitLinkRules.SuspendedKeys(Multiplayer.WorldComp.visitLinks.State);
                    var writes = VisitLinkRules.ApplyMapSpeed(Multiplayer.WorldComp.visitLinks.State, map.uniqueID,
                        cmd.ticks, (byte)speed, cmd.playerId == ScheduledCommand.NoPlayer);
                    foreach (var write in writes)
                        Find.Maps.GetById(write.Key)?.AsyncTime()?.SetSpeedNoPropagation((TimeSpeed)write.Value);

                    // The server's hold pause suspends the edges of its map at once: one VL3 line for each edge it
                    // suspended (Task 22). A reassert of a held map suspends nothing new and logs nothing.
                    VisitLinkCensus.LogNewSuspensions(suspended,
                        VisitLinkRules.SuspendedKeys(Multiplayer.WorldComp.visitLinks.State));

                    MpLog.Debug("Set map time speed " + speed);
                }

                if (cmdType == CommandType.Designator)
                {
                    HandleDesignator(data);
                }

                // A command that removed its own map (Regenerate Current Map, Generate Map With Caves) leaves nothing to update.
                if (!MapGone)
                    UpdateManagers();
            }
            catch (Exception e)
            {
                MpLog.Error($"Map cmd exception ({cmdType}): {e}");
            }
            finally
            {
                DebugSettings.godMode = prevGodMode;
                Prefs.data.devMode = prevDevMode;

                foreach (var deselected in SelectorDeselectPatch.deselected)
                    prevSelected.Remove(deselected);
                SelectorDeselectPatch.deselected = null;

                Find.Selector.selected = prevSelected;
                prevSelected = null;

                // Local UI, depends on the local selection
                using (LocalOnlyScope.Enter())
                    Find.MainButtonsRoot.tabs.Notify_SelectedObjectDespawned();

                RestoreRandStack(randDepth + 1, this);
                map.PopFaction();
                PostContext();

                TickPatch.currentExecutingCmdIssuedBySelf = false;
                TickPatch.currentExecutingCmdType = null;
                SessionIssuer.LeaveCommand(previousIssuer);
                SessionIssuer.LeavePlayer(previousIssuerPlayer);
                executingCmdMap = null;

                if (!keepTheMap)
                    TrySetCurrentMap(prevMap);

                keepTheMap = false;

                Multiplayer.game.sync.TryAddCommandRandomState(randState);

                eventCount++;

                if (cmdType != CommandType.MapTimeSpeed)
                    Multiplayer.ReaderLog.AddCurrentNode(data);
            }
        }

        // ExecuteCmd points the game's map index at the command's map, so the view is put back here. A CurrentMap
        // property set made while the index still points at the command's map makes MapSwitchPatch report that map as
        // the previous one, and the report is a synced PlayerCount command that the player never made. A player who
        // viewed no map therefore goes back to index -1 directly. The render mode goes back to Planet there as well:
        // while a map is current, the getter of CurrentWorldRenderMode returns a mode other than Planet (wantedMode,
        // or Background for a map whose generator asks for the world), so a wantedMode left at None would be stored by
        // WorldRenderModePatch during a command and then read as a switch to the planet view, which sends a WorldTravel
        // autosaving request. A command that sets wantedMode itself, such as a gravship launch, can still cause one
        // such request. Like KeepMap, NoMap puts the view back without a report, so a PlayerCount sent inside the
        // command stays out of step with the restored view.
        private static void TrySetCurrentMap(Map map)
        {
            switch (ViewRestorePolicy.Decide(map != null, map != null && Find.Maps.Contains(map)))
            {
                case ViewRestore.NoMap:
                    Current.Game.currentMapIndex = -1;
                    Find.World.renderer.wantedMode = WorldRenderMode.Planet;
                    break;
                case ViewRestore.KeepMap:
                    Current.Game.currentMapIndex = (sbyte)map.Index;
                    break;
                case ViewRestore.MapRemoved:
                    Current.Game.CurrentMap = Find.Maps.Any() ? Find.Maps[0] : null;
                    Find.World.renderer.wantedMode = WorldRenderMode.Planet;
                    break;
            }
        }

        private void HandleDesignator(ByteReader data)
        {
            Container<Area>? prevArea = null;

            bool SetState(Designator designator)
            {
                if (designator is Designator_AreaAllowed)
                {
                    Area area = SyncSerialization.ReadSync<Area>(data);
                    if (area == null) return false;

                    prevArea = Designator_AreaAllowed.selectedArea;
                    Designator_AreaAllowed.selectedArea = area;
                }

                if (designator is Designator_Install)
                {
                    Thing thing = SyncSerialization.ReadSync<Thing>(data);
                    if (thing == null) return false;

                    DesignatorInstall_SetThingToInstall.thingToInstall = thing;
                }

                if (designator is Designator_Zone)
                {
                    Zone zone = SyncSerialization.ReadSync<Zone>(data);
                    if (zone != null)
                        Find.Selector.selected.Add(zone);
                }

                if (designator is Designator_Plan_Add designatorPlanAdd)
                {
                    designatorPlanAdd.colorDef = SyncSerialization.ReadSync<ColorDef>(data);
                    designator = designatorPlanAdd;
                }

                if (designator is Designator_Plan_Copy designatorPlanCopy)
                {
                    designatorPlanCopy.cells.Clear();
                    designatorPlanCopy.cells.AddRange(SyncSerialization.ReadSync<List<IntVec3>>(data));
                    designator = designatorPlanCopy;
                }

                if (designator is Designator_Plan_CopySelectionPaste pasteDesignator)
                {
                    pasteDesignator.indices = SyncSerialization.ReadSync<CellIndices>(data);
                    pasteDesignator.rotation = SyncSerialization.ReadSync<Rot4>(data);

                    pasteDesignator.grid.Clear();
                    pasteDesignator.grid.AddRange(SyncSerialization.ReadSync<List<ColorDef>>(data));

                    pasteDesignator.colors.Clear();
                    pasteDesignator.colors.AddRange(SyncSerialization.ReadSync<HashSet<ColorDef>>(data));

                    designator = pasteDesignator;
                }

                return true;
            }

            void RestoreState()
            {
                if (prevArea.HasValue)
                    Designator_AreaAllowed.selectedArea = prevArea.Value.Inner;

                DesignatorInstall_SetThingToInstall.thingToInstall = null;
            }

            var mode = SyncSerialization.ReadSync<DesignatorMode>(data);
            var designator = SyncSerialization.ReadSync<Designator>(data);

            try
            {
                if (!SetState(designator)) return;

                if (mode == DesignatorMode.SingleCell)
                {
                    IntVec3 cell = SyncSerialization.ReadSync<IntVec3>(data);

                    designator.DesignateSingleCell(cell);
                    designator.Finalize(true);
                }
                else if (mode == DesignatorMode.MultiCell)
                {
                    IntVec3[] cells = SyncSerialization.ReadSync<IntVec3[]>(data);

                    designator.DesignateMultiCell(cells);
                }
                else if (mode == DesignatorMode.Thing)
                {
                    Thing thing = SyncSerialization.ReadSync<Thing>(data);
                    if (thing == null) return;

                    designator.DesignateThing(thing);
                    designator.Finalize(true);
                }

                SyncMethods.TryDirtyCurrentPawnTable(designator);
            }
            finally
            {
                RestoreState();
            }
        }

        private bool nothingHappeningCached;

        private void CacheNothingHappening()
        {
            nothingHappeningCached = true;
            var list = map.mapPawns.SpawnedPawnsInFaction(Faction.OfPlayer);

            foreach (var pawn in list)
            {
                if (pawn.HostFaction == null && pawn.RaceProps.Humanlike && pawn.Awake())
                    nothingHappeningCached = false;
            }

            if (nothingHappeningCached && map.IsPlayerHome && map.dangerWatcher.DangerRating >= StoryDanger.Low)
                nothingHappeningCached = false;
        }

        public override string ToString()
        {
            return $"{nameof(AsyncTimeComp)}_{map}";
        }

        public void QuestManagerTickAsyncTime()
        {
            if (!Multiplayer.GameComp.asyncTime || Paused) return;

            MultiplayerAsyncQuest.TickMapQuests(this);
        }
    }

    public enum DesignatorMode : byte
    {
        SingleCell,
        MultiCell,
        Thing
    }
}
