using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

public enum LagStateKind { Waited, SkippedByRule, SkippedByAdmin }

public readonly record struct LagState(LagStateKind Kind, int HeldSeconds, long SkippedSeconds, string? By);

/// <summary>
/// The lag rules of a standalone server: the limits the clock applies, whom it waits for and what it logs about a
/// stall. Built by the lag module; a hosted game never has one.
/// </summary>
public sealed class LagPolicy
{
    public const int CloseTicks = 40, HoldingLogSeconds = 10;
    public const int CatchUpSeconds = 3, FreeSecondsPerHeldSecond = 3, NoticeSeconds = 60;
    // The clock counts as slowed at or below this share of its normal rate, after this many seconds in a row.
    public const double SlowSpeed = 0.8;
    public const int SlowSeconds = 10;
    public const string RuleName = "the wait rule";

    private sealed class PlayerState
    {
        public int Held;
        public int Free;
        public bool Skipped;
        public bool ByAdmin;
        public string? By;
        public long SkippedAt;
        public bool NewlySkipped;
        public int CatchUp;
        public int LastKeepAlive;
        public long LastSkipNotice = long.MinValue;
        public long LastCaughtUpNotice = long.MinValue;
        public long LastSlowNotice = long.MinValue;
    }

    private readonly MultiplayerServer server;
    private readonly HashSet<int> loggedIds = [];
    private readonly HashSet<int> ignoredFrameTimeIds = [];
    private readonly Dictionary<int, PlayerState> states = [];
    private readonly HashSet<int> heldIds = [];
    private int advancedSteps;
    private int heldSteps;
    private bool secondBlocked;
    private bool inEverySecond;
    private bool stalling;
    private long stallStart;
    private bool stallLogged;
    private long lastLogSecond = long.MinValue;
    private int clockPercent = 100;
    private int slowSteps;
    private int otherSteps;
    private int slowRun;
    private ServerPlayer? slowCulprit;
    private bool slowByFrameTime;
    private int slowTicks;
    private float slowFrameTime;
    private double slowSpeedSum;
    private double slowLowest = double.MaxValue;
    private bool stepHeld;
    private ServerPlayer? heldCulprit;
    private bool clockAdvanced;

    public LagPolicy(MultiplayerServer server)
    {
        this.server = server;
        Gate = new CommandGate(server, () => Seconds);
    }

    /// <summary>The command rules G1, G3 and G4.</summary>
    public CommandGate Gate { get; }

    public LagLimits Limits => LagSettings.Of(server).Limits;

    /// <summary>The speed of the game clock in whole percent of its normal rate, as of the last clock step.</summary>
    public int ClockSpeedPercent => clockPercent;

    /// <summary>True when the last clock step advanced the game; false for a hold, a freeze or an empty server.</summary>
    public bool ClockAdvanced => clockAdvanced;

    /// <summary>EverySecond calls so far.</summary>
    public long Seconds { get; private set; }

    public bool IsWaitedFor(ServerPlayer p) => !(states.TryGetValue(p.id, out var st) && st.Skipped);

    public IEnumerable<ServerPlayer> Waited(IEnumerable<ServerPlayer> players) => players.Where(IsWaitedFor);

    public bool MayIssueJoinPoint(ServerPlayer p) => IsWaitedFor(p);

    public static int BehindOf(ServerPlayer p)
    {
        long behind = (long)p.ticksBehind + ((long)p.Server.gameTimer - p.ticksBehindReceivedAt);
        return (int)Math.Max(0L, Math.Min(behind, int.MaxValue));
    }

    private PlayerState Get(ServerPlayer p)
    {
        if (!states.TryGetValue(p.id, out var st))
            states[p.id] = st = new PlayerState { LastKeepAlive = p.keepAliveAt };
        return st;
    }

    public LagState StateOf(ServerPlayer p)
    {
        if (!states.TryGetValue(p.id, out var st))
            return new LagState(LagStateKind.Waited, 0, 0, null);
        if (!st.Skipped)
            return new LagState(LagStateKind.Waited, st.Held, 0, null);
        return new LagState(st.ByAdmin ? LagStateKind.SkippedByAdmin : LagStateKind.SkippedByRule, st.Held,
            Seconds - st.SkippedAt, st.By);
    }

    // True when a notice of this kind may go out now; the window then starts.
    private bool OpenNotice(ref long last)
    {
        if (last != long.MinValue && Seconds - last < NoticeSeconds)
            return false;
        last = Seconds;
        return true;
    }

    /// <summary>False when an admin skip was already in force (or a rule skip, for a skip by the rule).</summary>
    public bool Skip(ServerPlayer p, string by, bool byAdmin)
    {
        var st = Get(p);
        if (st.Skipped && (st.ByAdmin || !byAdmin))
            return false;

        if (!st.Skipped)
        {
            st.Skipped = true;
            st.SkippedAt = Seconds;
            st.NewlySkipped = inEverySecond;
            st.CatchUp = 0;
        }

        st.ByAdmin = byAdmin;
        st.By = by;

        var ticks = BehindOf(p);
        var line = LagTexts.L403(p.Username, st.Held, ticks, by);
        if (!OpenNotice(ref st.LastSkipNotice))
        {
            ServerLog.Detail(line);
            return true;
        }

        ServerLog.Log(line);
        p.SendMsg(LagTexts.R1(ticks / 60));
        server.SendToPlaying(ServerChatPacket.Create(LagTexts.R2(p.Username)), excluding: p);
        if (!server.Stopping)
            server.events.Raise("lag.skipped", line, p.Username, new Dictionary<string, string>
            {
                ["ticksBehind"] = ticks.ToString(),
                ["heldSeconds"] = st.Held.ToString(),
                ["by"] = by
            });
        return true;
    }

    /// <summary>False when the player was waited for.</summary>
    public bool WaitFor(ServerPlayer p, string by)
    {
        if (!states.TryGetValue(p.id, out var st) || !st.Skipped)
            return false;

        var skippedSeconds = Seconds - st.SkippedAt;
        st.Skipped = false;
        st.ByAdmin = false;
        st.By = null;
        st.CatchUp = 0;

        var line = LagTexts.L404(p.Username, BehindOf(p), by);
        if (!OpenNotice(ref st.LastCaughtUpNotice))
        {
            ServerLog.Detail(line);
            return true;
        }

        ServerLog.Log(line);
        server.SendToPlaying(ServerChatPacket.Create(LagTexts.R3(p.Username)));
        if (!server.Stopping)
            server.events.Raise("lag.caught_up", line, p.Username, new Dictionary<string, string>
            {
                ["skippedSeconds"] = skippedSeconds.ToString()
            });
        return true;
    }

    /// <summary>A disconnect: drops every state of this id.</summary>
    public void Forget(ServerPlayer p) => states.Remove(p.id);

    /// <summary>
    /// A rejoin: an admin skip becomes a skip by the rule, with no line and no notice, so the rule's catch-up ends it.
    /// Held, a rule skip and the notice windows stay.
    /// </summary>
    public void EndAdminSkip(ServerPlayer p)
    {
        if (!states.TryGetValue(p.id, out var st) || !st.Skipped || !st.ByAdmin)
            return;
        st.ByAdmin = false;
        st.By = RuleName;
        st.CatchUp = 0;
    }

    public void NoteHolding(IReadOnlyList<ServerPlayer> behind, bool onlyReason)
    {
        // A second counts as held only while the lag is the one reason the clock stands still.
        if (onlyReason)
        {
            heldSteps++;
            foreach (var p in behind)
                heldIds.Add(p.id);
            stepHeld = true;
            heldCulprit = behind.OrderByDescending(BehindOf).First();
        }
        else
            secondBlocked = true;

        if (!stalling)
        {
            stalling = true;
            stallStart = Seconds;
            stallLogged = false;
        }

        var ids = new HashSet<int>(behind.Select(p => p.id));
        if (ids.SetEquals(loggedIds))
            return;
        if (lastLogSecond != long.MinValue && Seconds - lastLogSecond < HoldingLogSeconds)
            return;

        var names = string.Join(", ", behind.Select(p => p.Username));
        ServerLog.Log($"Simulation paused because some players are too far behind: {names}");

        var largest = behind.Max(BehindOf);
        server.events.Raise("lag.waiting", $"The simulation waits for {names}.", behind[0].Username,
            new Dictionary<string, string> { ["players"] = names, ["ticksBehind"] = largest.ToString() });

        loggedIds.Clear();
        loggedIds.UnionWith(ids);
        lastLogSecond = Seconds;
        stallLogged = true;
    }

    public void NoteAdvanced()
    {
        advancedSteps++;

        if (!stalling)
            return;

        if (stallLogged)
            ServerLog.Log($"Simulation resumed after {Seconds - stallStart} s.");

        stalling = false;
        stallLogged = false;
        loggedIds.Clear();
    }

    /// <summary>
    /// Called by ClockStep after it has decided. It only reads: the rate comes from the slowdown factor and the time
    /// per tick that the clock used. A step that stood still because of the lag alone counts as a slow step at 0 %; any
    /// other step that did not advance (a freeze, a blocked clock) counts as no slowdown.
    /// </summary>
    public void NoteClockStep(bool advanced, IReadOnlyList<ServerPlayer> counted, float slowdown, float timePerTick)
    {
        var frameFactor = Math.Max(1.0, timePerTick / MultiplayerServer.StandardTimePerTick);
        var speed = 1.0 / (slowdown * frameFactor);
        clockPercent = advanced ? (int)Math.Round(speed * 100.0, MidpointRounding.AwayFromZero) : 0;
        clockAdvanced = advanced;

        var held = stepHeld && !advanced;
        var heldBy = heldCulprit;
        stepHeld = false;
        heldCulprit = null;
        if (held && heldBy != null)
        {
            RecordSlowStep(heldBy, 0.0, false);
            return;
        }

        if (!advanced || counted.Count == 0 || speed > SlowSpeed + 1e-4)
        {
            otherSteps++;
            return;
        }

        var byFrameTime = frameFactor > slowdown;
        var culprit = counted[0];
        foreach (var p in counted)
            if (byFrameTime ? p.frameTime > culprit.frameTime : p.ticksBehind > culprit.ticksBehind)
                culprit = p;

        RecordSlowStep(culprit, speed, byFrameTime);
    }

    // A slow step adds to the second's mean speed. The culprit is the one of the step with the lowest speed.
    private void RecordSlowStep(ServerPlayer culprit, double speed, bool byFrameTime)
    {
        slowSteps++;
        slowSpeedSum += speed;
        if (speed > slowLowest)
            return;

        slowLowest = speed;
        slowByFrameTime = byFrameTime;
        slowCulprit = culprit;
        slowTicks = Math.Max(0, culprit.ticksBehind);
        slowFrameTime = culprit.frameTime;
    }

    // The end of a second: the count of slow seconds in a row, the notice and the line at the end of a slowdown.
    // A second counts as slow when the lag slowed every step of it and EverySecond does not count it as held (a hold
    // has its own line, L403). The shown speed is the mean over the steps, a held step counting as 0 %.
    private void CheckSlowdown(List<ServerPlayer> players, bool clockHeld)
    {
        var slowSecond = slowSteps > 0 && otherSteps == 0 && !secondBlocked && !clockHeld;
        var culprit = slowCulprit;
        var percent = slowSteps > 0
            ? (int)Math.Round(slowSpeedSum / slowSteps * 100.0, MidpointRounding.AwayFromZero)
            : 0;
        slowSteps = 0;
        otherSteps = 0;
        slowCulprit = null;
        slowSpeedSum = 0;
        slowLowest = double.MaxValue;

        if (!slowSecond)
        {
            if (slowRun >= SlowSeconds)
                ServerLog.Log(LagTexts.L428(slowRun));
            slowRun = 0;
            return;
        }

        slowRun++;
        if (slowRun < SlowSeconds || culprit == null || !players.Contains(culprit) || !IsWaitedFor(culprit))
            return;

        var st = Get(culprit);
        if (!OpenNotice(ref st.LastSlowNotice))
            return;

        var line = slowByFrameTime
            ? LagTexts.L427(culprit.Username, slowFrameTime, percent)
            : LagTexts.L426(culprit.Username, slowTicks, percent);
        ServerLog.Log("Lag: " + line);
        server.SendToPlaying(ServerChatPacket.Create(line));
    }

    public void NoteIgnoredFrameTime(ServerPlayer p, float value)
    {
        if (!ignoredFrameTimeIds.Add(p.id))
            return;

        ServerLog.Log($"Lag: ignored a frame time of {value} from {p.Username}.");
    }

    public void EverySecond()
    {
        Seconds++;
        inEverySecond = true;

        var settings = LagSettings.Of(server);
        // A second is held when the clock stood still in more of its steps than it advanced.
        var clockHeld = !secondBlocked && heldSteps > advancedSteps && heldIds.Count > 0;
        var players = server.playerManager.Players.ToList();

        // 2. Held seconds for the players the clock waited for; free seconds for the others.
        foreach (var p in players)
        {
            var st = Get(p);
            if (st.Skipped)
                continue;

            if (clockHeld && heldIds.Contains(p.id))
            {
                st.Held = Math.Min(st.Held + 1, settings.WaitSeconds);
                if (settings.WaitSeconds > 0 && st.Held >= settings.WaitSeconds)
                    Skip(p, RuleName, false);
            }
            else if (++st.Free >= FreeSecondsPerHeldSecond)
            {
                st.Free = 0;
                st.Held = Math.Max(0, st.Held - 1);
            }
        }

        // 3. Catch-up of the players skipped by the rule.
        foreach (var p in players)
        {
            var st = Get(p);
            if (!st.Skipped || st.ByAdmin || st.NewlySkipped)
                continue;

            var closeAndAlive = p.status == PlayerStatus.Playing && p.keepAliveAt != st.LastKeepAlive &&
                                p.ticksBehind <= settings.CatchUpTicks;
            st.CatchUp = closeAndAlive ? st.CatchUp + 1 : 0;
            if (st.CatchUp >= CatchUpSeconds)
                WaitFor(p, RuleName);
        }

        // The notice for a clock that lag has slowed for a while. It sends text and changes no decision.
        CheckSlowdown(players, clockHeld);

        // 4. Drop the state of ids that left, remember the keep-alives, reset the per-second flags.
        var present = new HashSet<int>(players.Select(p => p.id));
        foreach (var id in states.Keys.Where(id => !present.Contains(id)).ToList())
            states.Remove(id);
        foreach (var p in players)
        {
            var st = Get(p);
            st.LastKeepAlive = p.keepAliveAt;
            st.NewlySkipped = false;
        }

        heldIds.Clear();
        advancedSteps = 0;
        heldSteps = 0;
        secondBlocked = false;
        inEverySecond = false;
    }
}
