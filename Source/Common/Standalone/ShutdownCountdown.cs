using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public enum ShutdownMode : byte { Exit, Warn }

public enum ShutdownStart : byte { Scheduled, AlreadyScheduled, BadTime }

public enum ShutdownState : byte { Idle, Counting, Finishing, Exiting, Due }

/// <summary>
/// The shutdown countdown of a standalone server. It runs on the server thread: <see cref="Start"/>, <see cref="Cancel"/>
/// and <see cref="Tick"/> (the EverySecond handler) are called there. Exit mode clears <c>server.running</c> one second
/// after the last announcement; warn mode only announces and waits to be stopped from outside.
/// </summary>
public sealed class ShutdownCountdown
{
    public const int MaxSeconds = 86400, JoinPointWaitSeconds = 60, DueLifetimeSeconds = 900;
    public static readonly int[] Marks = [3600, 1800, 900, 600, 300, 120, 60, 30, 10];

    private readonly MultiplayerServer server;
    private readonly Func<int> joinPointLeadSeconds;
    private readonly Action<string> announce;

    private DateTime deadline;
    private int lastLeft;
    private bool joinPointForced;
    private DateTime finishDeadline;
    private DateTime dueDeadline;
    private bool stoppedByCountdown;

    // announce null: chat "[Server] " + text and the notification text, through SendToPlaying.
    public ShutdownCountdown(MultiplayerServer server, Func<int> joinPointLeadSeconds, Action<string>? announce = null)
    {
        this.server = server;
        this.joinPointLeadSeconds = joinPointLeadSeconds;
        this.announce = announce ?? (text =>
        {
            server.SendChat("[Server] " + text);
            server.SendNotification(text);
        });
        Reason = "";
        By = "";
    }

    public bool Active => State != ShutdownState.Idle;
    public ShutdownState State { get; private set; }
    public ShutdownMode Mode { get; private set; }
    public int SecondsLeft => State == ShutdownState.Counting ? Math.Max(lastLeft, 0) : 0;
    public string Reason { get; private set; }
    public string By { get; private set; }

    /// <summary>{reason=external}, or {reason=countdown[, detail]} once a countdown has stopped the server.</summary>
    public IReadOnlyDictionary<string, string> StopData
    {
        get
        {
            if (!stoppedByCountdown)
                return new Dictionary<string, string> { ["reason"] = "external" };
            var data = new Dictionary<string, string> { ["reason"] = "countdown" };
            if (Reason.Length > 0)
                data["detail"] = Reason;
            return data;
        }
    }

    public static string FormatTime(int seconds)
    {
        if (seconds > 0 && seconds % 60 == 0)
        {
            var minutes = seconds / 60;
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        return seconds == 1 ? "1 second" : $"{seconds} seconds";
    }

    public ShutdownStart Start(int seconds, ShutdownMode mode, string reason, string by)
    {
        if (seconds < 0 || seconds > MaxSeconds)
            return ShutdownStart.BadTime;
        if (Active)
            return ShutdownStart.AlreadyScheduled;

        Mode = mode;
        Reason = reason;
        By = by;
        stoppedByCountdown = false;
        joinPointForced = false;
        deadline = server.UtcNow().AddSeconds(seconds);
        lastLeft = seconds;
        State = ShutdownState.Counting;

        var text = DownIn(seconds);
        announce(text);
        var reasonPart = reason.Length > 0 ? $" Reason: {reason}." : "";
        ServerLog.Log($"Shutdown scheduled by {by}: {ModeName(mode)} in {seconds} s.{reasonPart}");
        server.events.Raise("shutdown.scheduled", text, data: new Dictionary<string, string>
        {
            ["seconds"] = seconds.ToString(),
            ["mode"] = ModeName(mode),
            ["by"] = by
        });
        return ShutdownStart.Scheduled;
    }

    /// <summary>False when nothing is scheduled, or when the stop is already under way.</summary>
    public bool Cancel(string by)
    {
        if (State == ShutdownState.Idle || State == ShutdownState.Exiting)
            return false;

        State = ShutdownState.Idle;
        var text = "The shutdown was cancelled.";
        announce(text);
        ServerLog.Log($"Shutdown cancelled by {by}.");
        server.events.Raise("shutdown.cancelled", text, data: new Dictionary<string, string>
        {
            ["cause"] = "command",
            ["by"] = by
        });
        return true;
    }

    public void Tick()
    {
        var now = server.UtcNow();
        switch (State)
        {
            case ShutdownState.Counting:
                TickCounting(now);
                break;
            case ShutdownState.Finishing:
                TickFinishing(now);
                break;
            case ShutdownState.Exiting:
                stoppedByCountdown = true;
                server.running = false;
                break;
            case ShutdownState.Due:
                TickDue(now);
                break;
        }
    }

    private void TickCounting(DateTime now)
    {
        var left = (int)Math.Ceiling((deadline - now).TotalSeconds);
        if (left > lastLeft)
        {
            // The clock moved back: the countdown keeps the time it had.
            deadline = now.AddSeconds(lastLeft);
            left = lastLeft;
        }

        var previous = lastLeft;
        lastLeft = left;

        // One announcement per tick that passed at least one mark, with the time left: a normal tick lands on the mark,
        // a stalled one says what is left. Marks at or above the start are never passed.
        if (left > 0 && Marks.Any(m => left <= m && m < previous))
            announce(DownIn(left));

        var lead = joinPointLeadSeconds();
        if (lead > 0 && !joinPointForced && left <= lead)
            ForceJoinPoint(Math.Max(left, 0));

        if (left <= 0)
            AtZero(now);
    }

    private void ForceJoinPoint(int secondsBefore)
    {
        joinPointForced = true;
        if (!server.BootstrapMode && server.PlayingIngamePlayers.Any())
        {
            ServerLog.Log($"Shutdown: forcing a join point {secondsBefore} s before the stop.");
            // With no player able to issue it, nothing starts and the countdown goes on without a join point.
            server.worldData.TryStartJoinPointCreation(true, cause: JoinPointCauses.Shutdown);
        }
        else
        {
            ServerLog.Log("Shutdown: no player is playing, no join point.");
        }
    }

    private void AtZero(DateTime now)
    {
        if (Mode == ShutdownMode.Warn)
        {
            var text = "The server is about to be stopped from outside.";
            State = ShutdownState.Due;
            dueDeadline = now.AddSeconds(DueLifetimeSeconds);
            announce(text);
            ServerLog.Log("Shutdown notice: the announced time has passed; waiting to be stopped from outside.");
            server.events.Raise("shutdown.due", text);
            return;
        }

        if (server.worldData.CreatingJoinPoint)
        {
            State = ShutdownState.Finishing;
            finishDeadline = now.AddSeconds(JoinPointWaitSeconds);
            ServerLog.Log($"Shutdown: waiting up to {JoinPointWaitSeconds} s for the join point.");
            return;
        }

        ToExiting();
    }

    private void TickFinishing(DateTime now)
    {
        if (!server.worldData.CreatingJoinPoint)
        {
            ToExiting();
            return;
        }

        var left = (int)Math.Ceiling((finishDeadline - now).TotalSeconds);
        if (left > JoinPointWaitSeconds)
            finishDeadline = now.AddSeconds(JoinPointWaitSeconds);
        else if (left <= 0)
        {
            ServerLog.Error("Shutdown: the join point did not finish in time; stopping with the command log.");
            ToExiting();
        }
    }

    private void ToExiting()
    {
        if (server.worldData.JoinPointWriteFailed)
        {
            // The log alone would not reach back to a base save of known age: keep running and let the owner retry.
            var text = "The shutdown was cancelled: the last join point could not be saved.";
            State = ShutdownState.Idle;
            announce(text);
            ServerLog.Error("Shutdown: not stopping, the last join point could not be written.");
            server.events.Raise("shutdown.cancelled", text,
                data: new Dictionary<string, string> { ["cause"] = "joinpoint-write-failed" });
            return;
        }

        announce("The server is going down now.");
        ServerLog.Log("Shutdown: stopping now.");
        State = ShutdownState.Exiting;
    }

    private void TickDue(DateTime now)
    {
        var left = (int)Math.Ceiling((dueDeadline - now).TotalSeconds);
        if (left > DueLifetimeSeconds)
        {
            dueDeadline = now.AddSeconds(DueLifetimeSeconds);
            return;
        }

        if (left > 0)
            return;

        var text = "The announced stop did not happen.";
        State = ShutdownState.Idle;
        announce(text);
        ServerLog.Log("Shutdown notice expired: nothing stopped the server.");
        server.events.Raise("shutdown.cancelled", text, data: new Dictionary<string, string> { ["cause"] = "expired" });
    }

    private string DownIn(int seconds) =>
        $"The server goes down in {FormatTime(seconds)}." + (Reason.Length > 0 ? $" Reason: {Reason}." : "");

    private static string ModeName(ShutdownMode mode) => mode == ShutdownMode.Exit ? "exit" : "warn";
}
