using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Desyncs;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Patches;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Saving;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.AsyncTime;

public class AsyncWorldTimeComp : IExposable, ITickable
{
    public static bool tickingWorld;

    // True only while the world's TickManager.DoSingleTick runs inside Tick: the game has counted the tick (TicksGame) and
    // worldTicks has not yet, so the clock the world's code reads there is worldTicks + 1 (ClockStamps.WorldClock).
    public static bool inWorldDoSingleTick;
    private TimeSpeed timeSpeedInt;

    public float TimeToTickThrough { get; set; }

    public float TickRateMultiplier(TimeSpeed speed)
    {
        if (PausedBySession())
            return 0f;

        return speed switch
        {
            TimeSpeed.Paused => 0f,
            TimeSpeed.Normal => 1f,
            TimeSpeed.Fast => 3f,
            TimeSpeed.Superfast => 6f,
            TimeSpeed.Ultrafast => 15f,
            _ => -1f
        };
    }

    // Whether a pausing world session stops the world clock: only while async time is on. TickRateMultiplier decides with
    // this and so does the speed reason of the interface, so the two cannot disagree.
    public bool PausedBySession() =>
        Multiplayer.GameComp.asyncTime && Multiplayer.WorldComp.sessionManager.IsAnySessionCurrentlyPausing(null);

    // Run at the speed of the fastest map or at chosen speed if there are no maps
    public TimeSpeed DesiredTimeSpeed
    {
        get => !Find.Maps.Any()
            ? timeSpeedInt
            : Find.Maps.Select(m => m.AsyncTime())
                .Where(a => a.ActualRateMultiplier(a.DesiredTimeSpeed) != 0f)
                .Max(a => a?.DesiredTimeSpeed) ?? TimeSpeed.Paused;
        set => timeSpeedInt = value;
    }

    // The speed the world command last set. It is the same on every client, unlike the global speed, and with async
    // time off it is the speed every map shares.
    public TimeSpeed StoredTimeSpeed => timeSpeedInt;

    public Queue<ScheduledCommand> Cmds => cmds;
    public Queue<ScheduledCommand> cmds = new();

    public int CurrentPlayerCount { get; private set; }
    public int VTR => CurrentPlayerCount > 0 ? VTRSync.MinimumVtr : VTRSync.MaximumVtr;

    // Only ViewerCountCarry, after an in-process reload, puts a count back.
    public void RestorePlayerCount(int count) => CurrentPlayerCount = count;

    public int TickableId => -1;

    public World world;
    public ulong randState;

    public int worldTicks;

    public AsyncWorldTimeComp(World world)
    {
        this.world = world;

        // Use the world's constant rand seed as our initial randState.
        // Only fill the seed part, leave the iterations out.
        randState = (uint)world.ConstantRandSeed;
    }

    public void ExposeData()
    {
        var timer = TickPatch.Timer;
        Scribe_Values.Look(ref timer, "timer");
        TickPatch.SetTimer(timer);

        Scribe_Values.Look(ref timeSpeedInt, "timeSpeed");
        Scribe_Custom.LookULong(ref randState, "randState", 2);

        // A second Look under the label "timeSpeed" read the game's global speed. Both Looks resolve to the first
        // node on load, so it only ever restored timeSpeedInt, and on save it wrote whatever speed the viewer had
        // installed, which differs per client. One node holds the world's speed; the load installs it.
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Find.TickManager.curTimeSpeed = timeSpeedInt;

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            Multiplayer.game.worldComp = new MultiplayerWorldComp(world);

        Multiplayer.game.worldComp.ExposeData();

        if (Scribe.mode == LoadSaveMode.LoadingVars)
            worldTicks = Find.TickManager.TicksGame;
    }

    public void Tick()
    {
        tickingWorld = true;
        int randDepth = Rand.stateStack.Count;
        PreContext();

        try
        {
            inWorldDoSingleTick = true;
            Find.TickManager.DoSingleTick();
            inWorldDoSingleTick = false;
            worldTicks++;
            Multiplayer.WorldComp.TickWorldSessions();

            if (ModsConfig.BiotechActive)
            {
                // Vanilla puts those into a separate try/catch blocks
                try
                {
                    CompDissolutionEffect_Goodwill.WorldUpdate();
                }
                catch (Exception e)
                {
                    Log.Error(e.ToString());
                }
                try
                {
                    CompDissolutionEffect_Pollution.WorldUpdate();
                }
                catch (Exception e)
                {
                    Log.Error(e.ToString());
                }
            }
        }
        finally
        {
            AsyncTimeComp.RestoreRandStack(randDepth + 1, this);
            PostContext();
            inWorldDoSingleTick = false;
            tickingWorld = false;

            Multiplayer.game.sync.TryAddWorldRandomState(randState);
        }
    }

    // The time speed is one global on TickManager but one value per tickable here. The world's bracket installs the
    // speed of the fastest running map, and without a restore that speed stayed installed after the tick: a client
    // viewing a paused map then read Paused = true from the viewed map and TickRateMultiplier = 3 from the global, a
    // pair the game cannot produce, and its tweeners and UI animations went wrong. The field is written on restore
    // because the property refuses writes while the player cannot control time.
    private readonly ContextValueStack<TimeSpeed> savedSpeeds = new();

    public void PreContext()
    {
        savedSpeeds.Save(Find.TickManager.curTimeSpeed);
        Find.TickManager.CurTimeSpeed = DesiredTimeSpeed;
        Rand.PushState();
        Rand.StateCompressed = randState;

        if (Multiplayer.GameComp.multifaction)
        {
            FactionExtensions.PushFaction(null, Multiplayer.WorldComp.spectatorFaction, force: true);
            foreach (var map in Find.Maps)
                map.MpComp().SetFaction(Multiplayer.WorldComp.spectatorFaction);
        }
    }

    public void PostContext()
    {
        if (Multiplayer.GameComp.multifaction)
        {
            var f = FactionExtensions.PopFaction();
            foreach (var map in Find.Maps)
                map.MpComp().SetFaction(f);
        }

        randState = Rand.StateCompressed;
        Rand.PopState();

        if (savedSpeeds.TryRestore(out var saved))
            Find.TickManager.curTimeSpeed = saved;
    }

    public void ExecuteCmd(ScheduledCommand cmd)
    {
        CommandType cmdType = cmd.type;
        LoggingByteReader data = new LoggingByteReader(cmd.data);
        data.Log.Node($"{cmdType} Global");

        AutoCatchUp.BeforeWorldCommand(cmd);
        TickPatch.currentExecutingCmdIssuedBySelf = cmd.IsIssuedBySelf() && !TickPatch.Simulating;
        TickPatch.currentExecutingCmdType = cmdType;
        // The command's own faction id for the session owner checks (SessionIssuer). The previous value is taken here and
        // the id is entered as the first statement of the try, so the finally puts it back even if the setup throws
        var previousIssuer = SessionIssuer.executingFactionId;
        var previousIssuerPlayer = SessionIssuer.executingPlayerId;

        int randDepth = Rand.stateStack.Count;
        PreContext();
        FactionExtensions.PushFaction(null, cmd.GetFaction());

        bool prevDevMode = Prefs.data.devMode;
        var prevGodMode = DebugSettings.godMode;
        Multiplayer.GameComp.playerData.GetValueOrDefault(cmd.playerId)?.SetContext();

        var randCalls1 = DeferredStackTracing.randCalls;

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

            if (cmdType == CommandType.GlobalTimeSpeed)
            {
                HandleTimeSpeed(cmd, data);
            }

            if (cmdType == CommandType.TimeSpeedVote)
            {
                HandleTimeVote(cmd, data);
            }

            if (cmdType == CommandType.PauseAll)
            {
                SetTimeEverywhere(TimeSpeed.Paused);
            }

            if (cmdType == CommandType.CreateJoinPoint)
            {
                // Every client saves and reloads here, also on a standalone server where only the issuer uploads. The
                // reload is part of the simulation: queueing this long event draws from the world's random state
                // (SeedLongEvents) and the load ends with one tick of every running tickable (LoadPatch.TickAfterLoad; a
                // paused or held map takes none, see LoadTickPolicy). A client that skipped it would be one tick and
                // one random draw behind the others and the players who join later.
                var issuedBySelf = TickPatch.currentExecutingCmdIssuedBySelf;
                LongEventHandler.QueueLongEvent(() => CreateJoinPointAndUpload(issuedBySelf), "MpCreatingJoinPoint", false, null);
                QuitSave.NotifyJoinPointCommand(issuedBySelf);
            }

            if (cmdType == CommandType.InitPlayerData)
            {
                var playerId = data.ReadInt32();
                var canUseDevMode = data.ReadBool();
                Multiplayer.GameComp.playerData[playerId] = new PlayerData { canUseDevMode = canUseDevMode };
            }

            if (cmdType == CommandType.UnsafeActions)
            {
                var wasAllowed = Multiplayer.GameComp.unsafeActionsAllowed;
                Multiplayer.GameComp.unsafeActionsAllowed = data.ReadBool();
                Persistent.GravshipTravelUtils.OnUnsafeActionsSet(wasAllowed, Multiplayer.GameComp.unsafeActionsAllowed);
            }

            if (cmdType == CommandType.Sitters)
            {
                // The server's whole table of sitting players, written at this point of the command order on every client
                SitterGuard.Apply(cmd);
            }

            if (cmdType == CommandType.PlayerCount)
                ApplyPlayerCount(data);
        }
        catch (Exception e)
        {
            Log.Error($"World cmd exception ({cmdType}): {e}");
        }
        finally
        {
            DebugSettings.godMode = prevGodMode;
            Prefs.data.devMode = prevDevMode;

            MpLog.Debug($"rand calls {DeferredStackTracing.randCalls - randCalls1}");
            MpLog.Debug("rand state " + Rand.StateCompressed);

            AsyncTimeComp.RestoreRandStack(randDepth + 1, this);
            FactionExtensions.PopFaction();
            PostContext();
            TickPatch.currentExecutingCmdIssuedBySelf = false;
            TickPatch.currentExecutingCmdType = null;
            SessionIssuer.LeaveCommand(previousIssuer);
            SessionIssuer.LeavePlayer(previousIssuerPlayer);

            // Not for a PlayerCount command, see ViewerBaseline.RecordsCommandRandomState
            if (ViewerBaseline.RecordsCommandRandomState(cmdType))
                Multiplayer.game.sync.TryAddCommandRandomState(randState);

            if (cmdType != CommandType.GlobalTimeSpeed)
                Multiplayer.ReaderLog.AddCurrentNode(data);
        }
    }

    /// <summary>
    /// A player's move from one map to another: the previous map loses a viewer (not below 0), the new one gains one. The
    /// ids are the server's record (see ViewerBaseline). Draws no random numbers and touches no sync window.
    /// </summary>
    private static void ApplyPlayerCount(ByteReader data)
    {
        int previousMapId = data.ReadInt32();
        int newMapId = data.ReadInt32();
        int mapCount = Find.Maps.Count;

        var prev = -1;
        if (previousMapId >= 0)
            prev = Find.Maps.FirstOrDefault(x => x.uniqueID == previousMapId)?.AsyncTime()?.DecreasePlayerCount() ?? -1;
        else if (previousMapId == VTRSync.WorldMapId)
            prev = Multiplayer.AsyncWorldTime.CurrentPlayerCount = Math.Max(0, Multiplayer.AsyncWorldTime.CurrentPlayerCount - 1);

        var curr = -1;
        if (newMapId >= 0)
            curr = Find.Maps.FirstOrDefault(x => x.uniqueID == newMapId)?.AsyncTime()?.IncreasePlayerCount() ?? -1;
        else if (newMapId == VTRSync.WorldMapId)
            curr = Multiplayer.AsyncWorldTime.CurrentPlayerCount += 1;

        MpLog.Debug($"Player count change: previousMapId={previousMapId} ({prev}), newMapId={newMapId} ({curr}), mapCount={mapCount}");
    }

    private static void CreateJoinPointAndUpload(bool issuedBySelf)
    {
        var ticks = ClientTiming.Ticks.TakeLine();
        if (ticks != null) ClientTiming.Log(ticks);

        var timer = TickPatch.Timer;
        var heapBefore = System.GC.GetTotalMemory(false);
        var times = new PhaseTimes();

        // The reload starts a new SyncCoordinator, which does not take over the window in building. A window that
        // began before this timer value is finished, sent and checked here, on every client at the same point of the
        // simulation: right after the command, before any later command or tick.
        ConstantTicker.FinishSyncWindowBeforeJoinPoint();

        Multiplayer.session.dataSnapshot = SaveLoad.SaveReloadAndCreateSnapshot(
            Multiplayer.GameComp.multifaction,
            ReloadOptimizationMode.ForJoinPointSnapshot,
            times
        );

        // The new snapshot's held commands are the queues' (SaveLoad.CreateGameDataSnapshot). Every command still to
        // run sits in the world queue, also one for a map that a later logged command creates (Loader.PostLoad,
        // MultiplayerSession.ScheduleCommand), so the snapshot keeps it.

        var standalone = Multiplayer.session?.ConnectedToStandaloneServer == true;
        var upload = JoinPointPolicy.ShouldUpload(TickPatch.Simulating, Multiplayer.IsReplay, standalone,
            issuedBySelf, Multiplayer.LocalServer != null, Multiplayer.arbiterInstance);

        if (upload)
        {
            SaveLoad.SendGameData(Multiplayer.session.dataSnapshot, true, ClientTiming.LinesOn ? timer : -1);

            if (standalone)
            {
                var snapshotsStart = TimingClock.Timestamp();

                // Standalone: the issuer also uploads the individual map and world snapshots
                SaveLoad.SendStandaloneMapSnapshots(Multiplayer.session.dataSnapshot);
                SaveLoad.SendStandaloneWorldSnapshot(Multiplayer.session.dataSnapshot);

                times.Lap("snapshots", snapshotsStart);
            }
        }

        ClientTiming.Log(ClientTimingText.Phases("join point", timer, upload ? "issuer" : "other", times,
            ClientTiming.RawBytes(Multiplayer.session.dataSnapshot), heapBefore, System.GC.GetTotalMemory(false)));
    }

    public void SetTimeEverywhere(TimeSpeed speed)
    {
        foreach (var map in Find.Maps)
            map.AsyncTime().DesiredTimeSpeed = speed;
        DesiredTimeSpeed = speed;
    }

    public static float lastSpeedChange;

    private void HandleTimeSpeed(ScheduledCommand cmd, ByteReader data)
    {
        TimeSpeed speed = (TimeSpeed)data.ReadByte();
        DesiredTimeSpeed = speed;

        if (!Multiplayer.GameComp.asyncTime)
        {
            SetTimeEverywhere(speed);

            if (!cmd.IsIssuedBySelf())
                lastSpeedChange = Time.realtimeSinceStartup;
        }

        MpLog.Debug($"Set world speed {speed} {TickPatch.Timer} {Find.TickManager.TicksGame}");
    }

    private void HandleTimeVote(ScheduledCommand cmd, ByteReader data)
    {
        TimeVote vote = (TimeVote)data.ReadByte();
        int tickableId = data.ReadInt32();

        // Update the vote
        if (vote >= TimeVote.ResetTickable)
            Multiplayer.GameComp.playerData.Do(p => p.Value.SetTimeVote(tickableId, vote));
        else if (Multiplayer.GameComp.playerData.GetValueOrDefault(cmd.playerId) is { } playerData)
            playerData.SetTimeVote(tickableId, vote);

        // Update the time speed. A vote for a map goes through the visit link's rules, which write its whole group from
        // the union of the group's votes (Task 22). The world tickable keeps its own line: the server's
        // PlayerResetGlobal for -1 (a player left, desynced or asked to rejoin) changes the stored votes and the
        // world's speed and writes no map (ruling A132).
        if (!Multiplayer.GameComp.asyncTime || vote == TimeVote.ResetGlobal)
            SetTimeEverywhere(Multiplayer.GameComp.GetLowestTimeVote(TickableId));
        else if (TickPatch.TickableById(tickableId) is AsyncTimeComp map)
            VisitLinkVotes.OnVote(map, cmd, vote);
        else if (TickPatch.TickableById(tickableId) is { } tickable)
            tickable.DesiredTimeSpeed = Multiplayer.GameComp.GetLowestTimeVote(tickableId);
    }

    public void FinalizeInit()
    {
        Multiplayer.game.SetThingMakerSeed((int)(randState >> 32));
    }
}
