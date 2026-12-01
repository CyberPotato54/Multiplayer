using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public readonly record struct EventKindStatus(string Kind, int Count, DateTime? LastUtc, int? LastTick, string? LastText);

/// <summary>Counts the events of a run by kind. All calls come from the server thread.</summary>
public sealed class ServerStatusTracker
{
    public const int MaxKinds = 64, MaxTextLength = 200;

    private readonly List<string> order = new();
    private readonly Dictionary<string, EventKindStatus> kinds = new();

    public ServerStatusTracker()
    {
        Seed("desync.detected");
        Seed("joinpoint.failed");
    }

    public DateTime? LastEventUtc { get; private set; }

    /// <summary>The Utc of the last joinpoint.written event.</summary>
    public DateTime? LastJoinPointUtc { get; private set; }

    private void Seed(string kind)
    {
        order.Add(kind);
        kinds[kind] = new EventKindStatus(kind, 0, null, null, null);
    }

    public void OnEvent(ServerEvent e)
    {
        LastEventUtc = e.Utc;
        if (e.Kind == "joinpoint.written")
            LastJoinPointUtc = e.Utc;

        var count = 0;
        if (kinds.TryGetValue(e.Kind, out var old))
            count = old.Count;
        else if (order.Count >= MaxKinds)
            return;
        else
            order.Add(e.Kind);

        kinds[e.Kind] = new EventKindStatus(e.Kind, count + 1, e.Utc, e.Tick, EventText.Clean(e.Text, MaxTextLength));
    }

    /// <summary>A copy in first-seen order.</summary>
    public IReadOnlyList<EventKindStatus> Kinds() => order.Select(k => kinds[k]).ToList();
}

/// <summary>Decides on each second whether a status snapshot is due.</summary>
public sealed class StatusCadence
{
    public const int ActiveSeconds = 5, IdleSeconds = 60, AfterEventSeconds = 5;

    private int sinceLast;

    public int NextUpdateSeconds { get; private set; } = IdleSeconds;

    /// <summary>
    /// Once per EverySecond. busy: a connection exists or the countdown is not idle. An event less than
    /// AfterEventSeconds old counts as busy too; a negative age (the clock moved back) counts as expired.
    /// </summary>
    public bool OnSecond(bool busy, DateTime now, DateTime? lastEventUtc)
    {
        if (!busy && lastEventUtc is { } last)
        {
            var age = (now - last).TotalSeconds;
            busy = age >= 0 && age < AfterEventSeconds;
        }

        NextUpdateSeconds = busy ? ActiveSeconds : IdleSeconds;
        sinceLast++;
        if (sinceLast < NextUpdateSeconds)
            return false;

        sinceLast = 0;
        return true;
    }
}

public sealed record StatusInputs(string State, DateTime StartedUtc, DateTime? BaseSaveUtc, int? PreviousTick,
    int NextUpdateSeconds, StatusWebhook? Webhook);

public static class ServerStatus
{
    public const int MaxPlayers = 64;

    /// <summary>Copies numbers and short strings from the server. Runs on the server thread and does no I/O.</summary>
    public static StatusSnapshot Capture(MultiplayerServer server, ServerStatusTracker tracker, StatusInputs inputs)
    {
        var world = server.worldData;
        var players = server.playerManager.Players;

        var list = new List<StatusPlayer>();
        foreach (var p in players)
        {
            if (list.Count >= MaxPlayers) break;
            if (p.conn.username == null) continue;
            list.Add(new StatusPlayer(p.conn.username, PlayerState(p), p.IsAdmin,
                p.hasJoined ? p.FactionId : null, p.currentMapId == -1 ? null : p.currentMapId,
                p.Latency, p.ticksBehind));
        }

        long bytesIn = 0, bytesOut = 0, packetsIn = 0, packetsOut = 0, lost = 0;
        foreach (var lite in server.netManagers.OfType<LiteNetManager>())
        foreach (var (_, manager) in lite.netManagers)
        {
            var stats = manager.Statistics;
            bytesIn += stats.BytesReceived;
            bytesOut += stats.BytesSent;
            packetsIn += stats.PacketsReceived;
            packetsOut += stats.PacketsSent;
            lost += stats.PacketLoss;
        }

        var commands = 0;
        foreach (var cmds in world.mapCmds.Values)
            commands += cmds.Count;

        var shutdown = server.shutdown;
        StatusShutdown shutdownView;
        if (shutdown == null || shutdown.State == ShutdownState.Idle)
            shutdownView = new StatusShutdown("idle", null, null, null);
        else
            shutdownView = new StatusShutdown(shutdown.State.ToString().ToLowerInvariant(),
                shutdown.Mode == ShutdownMode.Exit ? "exit" : "warn",
                shutdown.State == ShutdownState.Counting ? shutdown.SecondsLeft : 0,
                shutdown.Reason.Length > 0 ? shutdown.Reason : null);

        return new StatusSnapshot(
            server.UtcNow(),
            inputs.NextUpdateSeconds,
            new StatusServer(server.settings.gameName, MpVersion.Version, MpVersion.Protocol, inputs.State,
                inputs.StartedUtc, server.settings.preset),
            new StatusClock(server.gameTimer, inputs.PreviousTick != null && server.gameTimer != inputs.PreviousTick,
                server.freezeManager.Frozen),
            new StatusWorld(world.savedGame != null, world.mapData.Count, commands, world.CreatingJoinPoint,
                tracker.LastJoinPointUtc ?? inputs.BaseSaveUtc,
                world.lastJoinPointAtTick < 0 ? null : world.lastJoinPointAtTick, world.JoinPointWriteFailed),
            new StatusPlayers(players.Count, server.settings.maxPlayers, list),
            new StatusDesync(server.settings.standaloneDesyncCheck.ToString(),
                server.syncMonitor.Reference?.Username, server.driftHealer.Enabled, server.driftHealer.Healed,
                server.driftHealer.StormUntilText),
            new StatusNet(bytesIn, bytesOut, packetsIn, packetsOut, lost),
            shutdownView,
            inputs.Webhook ?? StatusWebhook.Off,
            tracker.Kinds());
    }

    private static string PlayerState(ServerPlayer p) => p.conn.State switch
    {
        ConnectionStateEnum.ServerLoading => "Loading",
        ConnectionStateEnum.ServerPlaying => p.status.ToString(),
        _ => "Joining"
    };
}

public sealed record StatusSnapshot(DateTime UpdatedUtc, int NextUpdateSeconds, StatusServer Server, StatusClock Clock,
    StatusWorld World, StatusPlayers Players, StatusDesync Desync, StatusNet Net, StatusShutdown Shutdown,
    StatusWebhook Webhook, IReadOnlyList<EventKindStatus> Events);

public sealed record StatusServer(string Name, string Version, int Protocol, string State, DateTime StartedUtc,
    string Preset = "");

public sealed record StatusClock(int Tick, bool Advancing, bool Frozen);

public sealed record StatusWorld(bool Loaded, int Maps, int CommandsSinceJoinPoint, bool JoinPointCreating,
    DateTime? JoinPointLastUtc, int? JoinPointLastTick, bool JoinPointWriteFailed);

public sealed record StatusPlayer(string Name, string State, bool Admin, int? FactionId, int? MapId, int PingMs,
    int TicksBehind);

public sealed record StatusPlayers(int Connections, int Max, IReadOnlyList<StatusPlayer> List);

public sealed record StatusDesync(string Mode, string? Reference, bool Heal = false, int Healed = 0, string StormUntil = "");

public sealed record StatusNet(long BytesReceived, long BytesSent, long PacketsReceived, long PacketsSent,
    long PacketsLost);

public sealed record StatusShutdown(string State, string? Mode, int? SecondsLeft, string? Reason);

public sealed record StatusWebhook(bool Enabled, int Queued, long Sent, long Failed, long Dropped, string LastResult,
    DateTime? LastUtc, string? StatusMessage = null)
{
    public static readonly StatusWebhook Off = new(false, 0, 0, 0, 0, "none", null);
}
