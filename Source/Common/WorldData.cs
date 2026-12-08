using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace Multiplayer.Common;

public class WorldData
{
    public int hostFactionId;
    public int spectatorFactionId;
    public byte[]? savedGame; // Compressed game save
    public byte[]? sessionData; // Compressed semi persistent data
    public Dictionary<int, byte[]> mapData = new(); // Map id to compressed map data

    public Dictionary<int, List<byte[]>> mapCmds = new(); // Map id to serialized cmds list
    public Dictionary<int, List<byte[]>>? tmpMapCmds;
    public int lastJoinPointAtTick = -1;

    /// <summary>
    /// The faction ids and the id counter that the last join point's upload listed; null until one does, and null again
    /// whenever the stored world is replaced some other way (see <see cref="ForgetFactionList"/>). A standalone server saves it
    /// with the world (Saved/factions.bin, see <see cref="FactionListFile"/>) and loads it at start for the world it loads.
    /// </summary>
    public FactionList? factionList;

    /// <summary>
    /// Drops the faction list. Every path that puts a stored world in place other than a join point upload calls it:
    /// the list belongs to the world it was sent with, and an older world (a rollback, a restored checkpoint, a loaded
    /// Saved/) has a lower id counter. The load of Saved/ then reads back the list that was saved with that world.
    /// </summary>
    public void ForgetFactionList() => factionList = null;

    /// <summary>How many join points ended with an upload since the server started. The drift healer waits on it.</summary>
    public int JoinPointsCompleted { get; private set; }

    public List<byte[]> syncInfos = new();

    public StandaloneWorldSnapshotState standaloneWorldSnapshot = new();
    public Dictionary<int, StandaloneMapSnapshotState> standaloneMapSnapshots = new();

    private TaskCompletionSource<WorldData>? dataSource;

    public bool CreatingJoinPoint => tmpMapCmds != null;

    // On a standalone server, the id of the player that the running join point was issued to; null otherwise.
    public int? JoinPointIssuerId { get; private set; }

    // Server.NetTimer when the running join point started.
    private int joinPointStartedAt;

    /// The least number of seconds after its start that a join point without completion raises joinpoint.stuck.
    public const int JoinPointStuckMinSeconds = 120;

    /// What the upload of a world is expected to need, in bytes a second: 0.5 Mbit/s, a slow home uplink.
    public const int JoinPointExpectedUploadBytesPerSecond = 62_500;

    /// Seconds after its start that a join point without completion raises joinpoint.stuck: 120, or the time that
    /// the last world needs at 0.5 Mbit/s when that is longer, and at most half of the abort timeout. With the default
    /// timeout the event comes well before the abort. The 120 s floor wins over that half, so with a timeout under 240 s
    /// the event comes after half of it, and with one of 120 s or less the abort comes first and no event is raised.
    /// A friend on a slow uplink with a large world is not reported as stuck.
    public static int JoinPointStuckSecondsFor(long worldBytes, int abortTimeoutSeconds)
    {
        var upload = (int)Math.Min(int.MaxValue, (worldBytes + JoinPointExpectedUploadBytesPerSecond - 1) /
                                                 JoinPointExpectedUploadBytesPerSecond);
        return Math.Max(JoinPointStuckMinSeconds, Math.Min(upload, abortTimeoutSeconds / 2));
    }

    // True once joinpoint.stuck was raised for the running join point.
    private bool joinPointStuckRaised;

    // The highest of the 50, 75 and 90 % world.size steps raised so far in this run, 0 before the first.
    private int worldSizePercentRaised;

    // The running join point's cause (JoinPointCauses); "" when none runs.
    public string JoinPointCause { get; private set; } = "";
    private long joinPointStartedMs;
    private int joinPointStartTick;
    private string joinPointIssuerName = "";
    private string joinPointLabel = "";

    private bool LogsTimings => Server.IsStandaloneServer && Server.timings != null;

    // True when the last join point could not be written completely, so Saved/ holds a base save of unknown age.
    public bool JoinPointWriteFailed { get; private set; }

    // 1 when EndJoinPointCreation writes; +1 per RetryJoinPointWrite.
    public int JoinPointWriteAttempts { get; private set; }

    public MultiplayerServer Server { get; }

    public WorldData(MultiplayerServer server)
    {
        Server = server;
    }

    private int CurrentJoinPointTick => Server.IsStandaloneServer ? Server.gameTimer : Server.workTicks;

    public bool TryStartJoinPointCreation(bool force = false, ServerPlayer? sourcePlayer = null,
        string cause = JoinPointCauses.Other, string label = "")
    {
        int currentTick = CurrentJoinPointTick;

        if (!force && lastJoinPointAtTick >= 0 && currentTick - lastJoinPointAtTick < 30)
        {
            ServerLog.Detail($"Join point skipped: cooldown active at tick={currentTick}, last={lastJoinPointAtTick}, standalone={Server.IsStandaloneServer}");
            return false;
        }

        if (CreatingJoinPoint)
        {
            ServerLog.Detail("Join point skipped: already creating one");
            return false;
        }

        var issuingPlayer = sourcePlayer;
        // A player the clock no longer waits for may not issue a join point; the election chooses (plan 4, J1).
        if (Server.IsStandaloneServer && issuingPlayer != null && Server.lagPolicy?.MayIssueJoinPoint(issuingPlayer) == false)
            issuingPlayer = null;
        if (Server.IsStandaloneServer && issuingPlayer == null)
        {
            // The reference client, else the first playing player whose status is Playing (not loading, not desynced),
            // whose keep-alive says it is not simulating (catching up), and that is not an arbiter. Never HostPlayer: a
            // standalone server has no host.
            bool CanIssue(ServerPlayer player) =>
                player.IsPlaying && player.status == PlayerStatus.Playing && !player.simulating && !player.IsArbiter
                && !(Server.joinPointLimiter?.IsExcludedIssuer(player) ?? false)
                && Server.lagPolicy?.MayIssueJoinPoint(player) != false;

            var reference = Server.syncMonitor.Reference;
            issuingPlayer = reference != null && CanIssue(reference)
                ? reference
                : Server.PlayingPlayers.FirstOrDefault(CanIssue);

            if (issuingPlayer == null)
            {
                ServerLog.Detail("Join point skipped: no playing player available for standalone creation");
                return false;
            }
        }

        // On a standalone server no map command comes before CreateJoinPoint in its tick. The log keeps the command
        // when the join point aborts, and a client that replays it from there (a joiner) runs a tick's world commands
        // before its map commands. A map command stamped earlier in the same tick would run after the replayed reload
        // on that client and before it on the players who executed the join point live. A world command stamped
        // earlier in the same tick (the PauseAll before a desync's forced join point) runs before it on both.
        if (Server.IsStandaloneServer && LogHasMapCommandAt(Server.gameTimer))
        {
            Server.AdvanceGameTimer();
            currentTick = CurrentJoinPointTick;
            ServerLog.Log(
                $"Join point moved to tick {currentTick}: the log holds a map command of tick {currentTick - 1}.");
        }

        if (Server.IsStandaloneServer)
            ServerLog.Log($"Join point started at tick {currentTick} by {issuingPlayer!.Username}.");
        else
            ServerLog.Detail($"Join point started at tick={currentTick}, force={force}, standalone={Server.IsStandaloneServer}");
        Server.SendChat("Creating a join point...");

        // Every client reloads at this tick, so its sync windows there may not line up with the reference's.
        if (Server.IsStandaloneServer)
            Server.syncMonitor.NoteJoinPoint(currentTick);

        Server.commands.Send(CommandType.CreateJoinPoint, ScheduledCommand.NoFaction, ScheduledCommand.Global, Array.Empty<byte>(),
            sourcePlayer: Server.IsStandaloneServer ? issuingPlayer : null);
        tmpMapCmds = new Dictionary<int, List<byte[]>>();

        // The command log of this join point starts with who looks at which map. The counts are in no save: the clients
        // that executed the CreateJoinPoint above carry theirs across their own reload (SaveLoad.SaveAndReloadCore),
        // and a joiner replays these, so it counts what they do. They are stored but not sent: nobody counts them twice.
        foreach (var payload in ViewerBaseline.Payloads(Server.playerManager.Players
                     .Where(p => p.hasJoined && !p.IsArbiter).Select(p => (p.id, p.currentMapId))))
            Server.commands.AddToJoinPointLog(CommandType.PlayerCount, ScheduledCommand.NoFaction,
                ScheduledCommand.Global, payload);
        JoinPointIssuerId = Server.IsStandaloneServer ? issuingPlayer!.id : null;
        joinPointStartedAt = Server.NetTimer;
        joinPointStuckRaised = false;
        dataSource = new TaskCompletionSource<WorldData>();
        JoinPointCause = cause;
        joinPointLabel = label;
        joinPointStartedMs = TimingClock.NowMs();
        joinPointStartTick = currentTick;
        joinPointIssuerName = Server.IsStandaloneServer ? issuingPlayer!.Username : "";

        return true;
    }

    // Whether the log holds a map command stamped with the tick or later. Every list is in sending order, so its last
    // command has its newest tick. The world's list is left out.
    private bool LogHasMapCommandAt(int tick) =>
        mapCmds.Any(entry => entry.Key >= 0 && entry.Value.Count > 0 &&
            ScheduledCommand.Deserialize(new ByteReader(entry.Value[entry.Value.Count - 1])).ticks >= tick);

    public void EndJoinPointCreation()
    {
        int currentTick = CurrentJoinPointTick;
        var uploadMs = TimingClock.NowMs() - joinPointStartedMs;
        if (Server.IsStandaloneServer)
            ServerLog.Log($"Join point completed at tick {currentTick}.");
        else
            ServerLog.Detail($"Join point completed at tick={currentTick}, standalone={Server.IsStandaloneServer}");
        mapCmds = tmpMapCmds!;
        tmpMapCmds = null;
        var issuer = JoinPointIssuerId is { } issuerId ? Server.GetPlayer(issuerId) : null;
        var label = joinPointLabel;
        joinPointLabel = "";
        var meta = new JoinPointMeta(issuer?.Identity?.Key ?? issuer?.Username?.ToLowerInvariant() ?? "",
            Server.syncMonitor.StandingOf(JoinPointIssuerId), label);
        JoinPointIssuerId = null;
        lastJoinPointAtTick = currentTick;
        JoinPointsCompleted++;

        bool? written = null;
        var generation = "";
        string? bytes = null;
        var reason = "";
        var writeStart = TimingClock.Timestamp();
        if (Server.IsStandaloneServer && Server.persistence != null)
        {
            JoinPointWriteAttempts = 1;
            if (Server.history != null && HistorySettings.Of(Server).History.Enabled)
            {
                var outcome = Server.history.WriteJoinPoint(this, currentTick, meta, out var id);
                var report = Server.history.LastReport;
                JoinPointWriteFailed = outcome == JoinPointWrite.Failed;
                written = !JoinPointWriteFailed;
                generation = id ?? "";
                reason = report.Reason;
                if (report.Bytes > 0 || !JoinPointWriteFailed)
                    bytes = report.Bytes.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                Server.history?.ForgetPending();
                try
                {
                    Server.persistence.WriteJoinPoint(this, currentTick);
                    JoinPointWriteFailed = false;
                    written = true;
                }
                catch (Exception e)
                {
                    JoinPointWriteFailed = true;
                    written = false;
                    reason = e.Message;
                    ServerLog.Error($"Failed to persist standalone join point at tick={currentTick}: {e}");
                }
            }
        }

        if (label.Length > 0 && written != null && Server.history != null && HistorySettings.Of(Server).History.Enabled)
        {
            string line, chat;
            if (written == true && generation.Length > 0 && GenerationId.TryParse(generation, out var keptSeq, out _))
                line = chat = $"Server: checkpoint \"{label}\" saved as generation {keptSeq.ToString(CultureInfo.InvariantCulture)}.";
            else if (written == true)
                line = chat = $"Server: checkpoint \"{label}\" was not kept as a generation: {HistoryText.Clean(Server.history.LastStagedReason, 160)}.";
            else
            {
                // The full reason can hold a path of the data folder, so only the log gets it. Players get the
                // exception type, when the reason starts with one.
                line = $"Server: checkpoint \"{label}\" could not be stored yet: {HistoryText.Clean(reason, 160)}. The server tries again.";
                var colon = reason.IndexOf(':');
                var type = colon > 0 ? reason.Substring(0, colon) : "";
                var typed = type.Length > 0 && type.Length <= 64 && type.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '_');
                chat = $"Server: checkpoint \"{label}\" could not be stored yet{(typed ? " (" + type + ")" : "")}. The server tries again.";
            }
            ServerLog.Log(line);
            Server.SendChat(chat);
        }

        if (LogsTimings)
        {
            long worldBytes = (savedGame?.Length ?? 0) + (sessionData?.Length ?? 0);
            foreach (var map in mapData.Values) worldBytes += map.Length;
            var result = written == null ? ServerTimingText.NotStored
                : written == true ? ServerTimingText.Written : ServerTimingText.Failed;
            var writeMs = (long)Math.Round(TimingClock.Ms(writeStart, TimingClock.Timestamp()),
                MidpointRounding.AwayFromZero);
            ServerLog.Log(ServerTimingText.JoinPoint(currentTick, JoinPointCause, issuer?.Username ?? "(gone)",
                uploadMs, worldBytes, writeMs, result));
        }
        JoinPointCause = "";

        // Cleared before the waiters resume: on a standalone server they resume inside SetResult.
        var source = dataSource!;
        dataSource = null;

        source.SetResult(this);

        if (written == true)
        {
            var data = new Dictionary<string, string>();
            if (Server.history != null && HistorySettings.Of(Server).History.Enabled)
            {
                data["generation"] = generation;
                if (bytes != null) data["bytes"] = bytes;
            }
            else
            {
                data["generation"] = "";
            }
            data["attempts"] = JoinPointWriteAttempts.ToString(CultureInfo.InvariantCulture);
            Server.events.Raise("joinpoint.written", $"Join point written at tick {currentTick}.", data: data);
        }
        else if (written == false)
            Server.events.Raise("joinpoint.failed", $"Join point at tick {currentTick} could not be written.",
                data: new Dictionary<string, string> { ["reason"] = reason });

        RaiseWorldSizeEvents();
    }

    /// After a join point whose write failed: writes it again from the world held in memory (the uploaded save, session
    /// and maps, which only a join point replaces, and the full log since that join point) at the given tick, the
    /// tick to resume at. Clears JoinPointWriteFailed and returns true on success; logs and returns false otherwise.
    public bool RetryJoinPointWrite(int tick, string trigger, bool logFailure = true)
    {
        var start = TimingClock.Timestamp();
        var ok = RetryJoinPointWriteCore(tick, trigger, logFailure);
        if ((ok || logFailure) && LogsTimings)
            ServerLog.Log(ServerTimingText.JoinPointRetry(trigger,
                (long)Math.Round(TimingClock.Ms(start, TimingClock.Timestamp()), MidpointRounding.AwayFromZero), ok));
        return ok;
    }

    private bool RetryJoinPointWriteCore(int tick, string trigger, bool logFailure)
    {
        JoinPointWriteAttempts++;
        var attempts = new Dictionary<string, string>
            { ["attempts"] = JoinPointWriteAttempts.ToString(CultureInfo.InvariantCulture) };

        if (Server.history != null && (Server.history.HasPendingWrite || HistorySettings.Of(Server).History.Enabled))
        {
            var outcome = Server.history.RetryJoinPoint(this, tick);
            var report = Server.history.LastReport;
            if (outcome == JoinPointWrite.Failed)
            {
                if (logFailure)
                    ServerLog.Error($"Failed to write the last join point to Saved/ again ({trigger}): {report.Reason}");
                return false;
            }

            JoinPointWriteFailed = false;
            var text = $"Wrote the last join point to Saved/ again ({trigger}).";
            ServerLog.Log(text);
            attempts["generation"] = report.Generation;
            if (report.Bytes > 0) attempts["bytes"] = report.Bytes.ToString(CultureInfo.InvariantCulture);
            Server.events.Raise("joinpoint.written", text, data: attempts);
            return true;
        }

        try
        {
            Server.persistence!.WriteJoinPoint(this, tick);
            JoinPointWriteFailed = false;
            var text = $"Wrote the last join point to Saved/ again ({trigger}).";
            ServerLog.Log(text);
            attempts["generation"] = "";
            Server.events.Raise("joinpoint.written", text, data: attempts);
            return true;
        }
        catch (Exception e)
        {
            if (logFailure)
                ServerLog.Error($"Failed to write the last join point to Saved/ again ({trigger}): {e.Message}");
            return false;
        }
    }

    public void AbortJoinPointCreation()
    {
        if (!CreatingJoinPoint)
            return;

        if (LogsTimings)
            ServerLog.Log(ServerTimingText.JoinPointAborted(joinPointStartTick, JoinPointCause, joinPointIssuerName,
                TimingClock.NowMs() - joinPointStartedMs));
        JoinPointCause = "";
        if (joinPointLabel.Length > 0)
        {
            var line = $"Server: checkpoint \"{joinPointLabel}\" was not made: the join point was aborted.";
            joinPointLabel = "";
            ServerLog.Log(line);
            Server.SendChat(line);
        }
        tmpMapCmds = null;
        JoinPointIssuerId = null;
        var source = dataSource;
        dataSource = null;
        source?.SetResult(this);
    }

    /// On a standalone server: aborts the running join point when its issuer has not uploaded the world within
    /// MultiplayerServer.JoinPointTimeoutSeconds of its start, and disconnects the issuer, which is what happens when
    /// the issuer leaves. TickNet calls it once a second.
    public void AbortOverdueJoinPoint(int netTimer)
    {
        if (!Server.IsStandaloneServer || !CreatingJoinPoint) return;
        var timeoutSeconds = HistorySettings.Of(Server).History.JoinPointTimeoutSeconds;
        var limit = timeoutSeconds * MultiplayerServer.NetTicksPerSecond;
        var stuckSeconds = JoinPointStuckSecondsFor(WorldBytes(), timeoutSeconds);
        if (!joinPointStuckRaised &&
            netTimer - joinPointStartedAt >= stuckSeconds * MultiplayerServer.NetTicksPerSecond)
        {
            joinPointStuckRaised = true;
            var starter = JoinPointIssuerId is { } stuckId ? Server.GetPlayer(stuckId) : null;
            Server.events.Raise("joinpoint.stuck",
                $"The join point started by {starter?.Username ?? "(gone)"} at tick {joinPointStartTick} has not " +
                $"completed after {stuckSeconds} seconds.", starter?.Username,
                new Dictionary<string, string>
                {
                    ["seconds"] = stuckSeconds.ToString(CultureInfo.InvariantCulture),
                    ["tick"] = joinPointStartTick.ToString(CultureInfo.InvariantCulture)
                });
        }
        if (netTimer - joinPointStartedAt < limit) return;

        var issuer = JoinPointIssuerId is { } id ? Server.GetPlayer(id) : null;
        // Plan 4, J2: an issuer the clock stopped waiting for is far behind, so the log line and the event reason say
        // so. It is excluded and disconnected like any other overdue issuer (ruling A51).
        var skipped = issuer != null && Server.lagPolicy?.IsWaitedFor(issuer) == false;
        var text = skipped
            ? LagTexts.L406(issuer!.Username, timeoutSeconds)
            : $"Join point aborted: the issuer {issuer?.Username ?? "(gone)"} did not upload the world within " +
              $"{TimeoutText(timeoutSeconds)} and is disconnected.";

        // The abort comes first so that the L510 timing line precedes the reason line.
        AbortJoinPointCreation();
        ServerLog.Log(text);
        Server.events.Raise("joinpoint.aborted", text, issuer?.Username,
            new Dictionary<string, string> { ["reason"] = skipped ? "issuer_behind" : "issuer_timeout" });

        // An issuer that stayed may still be uploading this join point's world. If the server later picked it for the
        // next join point, that late upload would be taken as the new one's and stored against a command log that
        // starts at another tick. Disconnecting it drops the upload; the player can reconnect and load the world.
        if (issuer != null) Server.joinPointLimiter?.ExcludeIssuer(JoinPointRequestLimiter.IssuerKey(issuer));

        issuer?.Disconnect("Your game did not upload the join point in time. Reconnect to keep playing.");
    }

    /// joinPointTimeoutSeconds as the abort line gives it: whole minutes as "15 minutes" or "1 minute", any other value
    /// in seconds ("90 seconds"). Integer division gave "1 minutes" for 90.
    internal static string TimeoutText(int seconds) =>
        seconds % 60 != 0 ? $"{seconds} seconds" : seconds == 60 ? "1 minute" : $"{seconds / 60} minutes";

    private static readonly int[] WorldSizeSteps = [50, 75, 90];

    /// Raises world.size once for each of 50, 75 and 90 % of the packet cap (the largest world one packet can carry)
    /// that the join point's world bytes (the save, the session and every map) have passed. A world that passes two
    /// steps at once raises the higher one. The steps are counted per run, and a world that shrinks and grows back
    /// raises nothing again.
    public void RaiseWorldSizeEvents()
    {
        if (!Server.IsStandaloneServer) return;

        var bytes = WorldBytes();
        var step = WorldSizeStep(bytes);
        if (step <= worldSizePercentRaised) return;

        worldSizePercentRaised = step;
        var cap = ConnectionBase.MaxFragmentPacketTotalSize;
        var mib = (bytes / (double)(1 << 20)).ToString("0.0", CultureInfo.InvariantCulture);
        Server.events.Raise("world.size",
            $"The world holds {mib} MiB, {step} % of the {cap >> 20} MiB that one packet can carry. " +
            "A world past the cap cannot be sent to a joining player.",
            data: new Dictionary<string, string>
            {
                ["percent"] = step.ToString(CultureInfo.InvariantCulture),
                ["bytes"] = bytes.ToString(CultureInfo.InvariantCulture),
                ["capBytes"] = cap.ToString(CultureInfo.InvariantCulture)
            });
        // The 75 and 90 percent steps also start one audit; its event follows when it ends (50 percent starts none).
        WorldAuditRunner.TryStartForSize(Server, step);
    }

    /// Called when the server has loaded Saved/ at start: the step the loaded world already stands at counts as raised,
    /// so a restart (the nightly stop) does not post the same world size again. Only a step crossed during a run raises.
    public void NoteLoadedWorldSize()
    {
        if (!Server.IsStandaloneServer) return;
        worldSizePercentRaised = Math.Max(worldSizePercentRaised, WorldSizeStep(WorldBytes()));
    }

    private long WorldBytes()
    {
        long bytes = (savedGame?.Length ?? 0) + (sessionData?.Length ?? 0);
        foreach (var map in mapData.Values) bytes += map?.Length ?? 0;
        return bytes;
    }

    private static int WorldSizeStep(long bytes)
    {
        const long cap = ConnectionBase.MaxFragmentPacketTotalSize;
        var step = 0;
        foreach (var percent in WorldSizeSteps)
            if (bytes * 100 >= cap * percent) step = percent;
        return step;
    }

    public Task<WorldData> WaitJoinPoint()
    {
        return dataSource?.Task ?? Task.FromResult(this);
    }

    public bool TryAcceptStandaloneWorldSnapshot(ServerPlayer player, int tick, byte[] worldSnapshot,
        byte[] sessionSnapshot, byte[] expectedHash)
    {
        if (tick < standaloneWorldSnapshot.tick)
            return false;

        var actualHash = ComputeHash(worldSnapshot, sessionSnapshot);
        if (expectedHash.Length > 0 && !actualHash.AsSpan().SequenceEqual(expectedHash))
            return false;

        standaloneWorldSnapshot = new StandaloneWorldSnapshotState
        {
            tick = tick,
            producerPlayerId = player.id,
            producerUsername = player.Username,
            sha256Hash = actualHash
        };

        // A snapshot has no command boundary, so join points alone replace the stored world.

        return true;
    }

    public bool TryAcceptStandaloneMapSnapshot(ServerPlayer player, int mapId, int tick,
        byte[] mapSnapshot, byte[] expectedHash)
    {
        // Only maps the server holds, so a player cannot grow the bookkeeping with made-up ids.
        if (mapId < 0 || !mapData.ContainsKey(mapId))
            return false;

        var snapshotState = standaloneMapSnapshots.TryGetValue(mapId, out var existing)
            ? existing
            : new StandaloneMapSnapshotState();
        if (tick < snapshotState.tick)
            return false;

        var actualHash = ComputeHash(mapSnapshot);
        if (expectedHash.Length > 0 && !actualHash.AsSpan().SequenceEqual(expectedHash))
            return false;

        snapshotState.tick = tick;
        snapshotState.producerPlayerId = player.id;
        snapshotState.producerUsername = player.Username;
        snapshotState.sha256Hash = actualHash;
        standaloneMapSnapshots[mapId] = snapshotState;

        // A snapshot has no command boundary, so join points alone replace the stored map.

        return true;
    }

    private static byte[] ComputeHash(params byte[][] payloads)
    {
        using var hasher = SHA256.Create();
        foreach (var payload in payloads)
        {
            hasher.TransformBlock(payload, 0, payload.Length, null, 0);
        }

        hasher.TransformFinalBlock([], 0, 0);
        return hasher.Hash;
    }
}

public struct StandaloneWorldSnapshotState
{
    public StandaloneWorldSnapshotState() { }
    public int tick;
    public int producerPlayerId;
    public string producerUsername = "";
    public byte[] sha256Hash = Array.Empty<byte>();
}

public struct StandaloneMapSnapshotState
{
    public StandaloneMapSnapshotState() { }
    public int tick;
    public int producerPlayerId;
    public string producerUsername = "";
    public byte[] sha256Hash = Array.Empty<byte>();
}
