using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common;

public sealed record DesyncEvidence(string Incident, DateTime CreatedUtc, int Tick, int GameTick, string Mismatch,
    string Reference, string Player, string Mode, string ServerVersion, string Generation, string WorldSha256,
    string ModsHash, SyncOpinion ReferenceOpinion, SyncOpinion PlayerOpinion,
    IReadOnlyList<(int MapId, byte[][] Cmds)>? Commands, long CommandBytes);   // Commands null when over 4 MiB

public sealed record TraceEvidence(string Incident, string Reference, byte[] Traces, byte[] Jitted);

public sealed record IncidentInfo(string Id, int Seq, DateTime CreatedUtc, int Tick, string Player,
    string Reference, string Mismatch, long Bytes);

/// <summary>Data is "queued" or "skipped: reason".</summary>
public sealed record EvidenceAdmission(DesyncEvidence? Evidence, string Incident, string Data);

/// <summary>
/// Decides on the server thread which desyncs get an evidence folder (spec 3.7). It counts seconds from OnSecond,
/// so tests drive time by calling it. Nothing is serialized here.
/// </summary>
public sealed class EvidencePolicy
{
    private const int HourSeconds = 3600;

    private readonly MultiplayerServer server;
    private long seconds;
    private readonly List<(long At, string Account)> admitted = [];
    private readonly Dictionary<int, (string Incident, long At)> remembered = new();
    private readonly Dictionary<string, long> loggedSkips = new();
    private IReadOnlyList<IncidentInfo> incidents = [];

    public EvidencePolicy(MultiplayerServer server)
    {
        this.server = server;
        Base = () => (server.history?.BaseGeneration ?? "none", server.history?.WorldSha256 ?? "");
    }

    /// <summary>The generation in memory ("none" when no kept generation holds it) and the hash of its world save.</summary>
    public Func<(string Generation, string WorldSha256)> Base { get; set; }

    public int NextSeq { get; set; } = 1;

    public IReadOnlyList<IncidentInfo> Incidents => incidents;   // newest first

    public long IncidentBytes => incidents.Sum(i => i.Bytes);

    public void SetIncidents(IReadOnlyList<IncidentInfo> value) => incidents = value;

    public void OnSecond()
    {
        seconds++;
        admitted.RemoveAll(a => seconds - a.At >= HourSeconds);
        foreach (var id in remembered.Where(r => seconds - r.Value.At >= HistoryLimits.TraceMemorySeconds)
                     .Select(r => r.Key).ToList())
            remembered.Remove(id);
        foreach (var reason in loggedSkips.Where(r => seconds - r.Value >= HourSeconds).Select(r => r.Key).ToList())
            loggedSkips.Remove(reason);
    }

    /// <summary>Start step: removes unfinished folders, prunes, lists and sets the next sequence number. Creates nothing.</summary>
    public void LoadAtStart(EvidenceStore store)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var options = HistorySettings.Of(server).Evidence;
        store.DeleteTmp();
        var highest = store.HighestSeq();
        var (count, bytes) = store.Prune(options);
        if (count > 0)
            ServerLog.Log($"Evidence: pruned {count.ToString(inv)} incidents ({bytes.ToString(inv)} bytes).");
        SetIncidents(store.List());
        NextSeq = highest + 1;
        ServerLog.Log($"Evidence: holds {incidents.Count.ToString(inv)} incidents, " +
                      $"{HistoryText.MiBRound(IncidentBytes).ToString(inv)} MiB of {options.MaxTotalMiB.ToString(inv)} MiB.");
    }

    public EvidenceAdmission Admit(ServerPlayer player, ServerPlayer reference, int tick, string mismatch,
        SyncOpinion referenceOpinion, int referenceBytes, SyncOpinion playerOpinion, int playerBytes)
    {
        var options = HistorySettings.Of(server).Evidence;
        var account = player.Username.ToLowerInvariant();
        var pairBytes = (long)referenceBytes + playerBytes;

        string? skip = null;
        if (!options.Enabled)
            skip = "evidence is turned off";
        else if (admitted.Count >= options.MaxPerHour)
            skip = $"{options.MaxPerHour} incidents were admitted in the last hour";
        else if (admitted.Count(a => a.Account == account) >= HistoryLimits.IncidentsPerAccountPerHour)
            skip = $"{player.Username} had {HistoryLimits.IncidentsPerAccountPerHour} incidents in the last hour";
        else if (pairBytes > HistoryLimits.MaxOpinionPairBytes)
            skip = $"the two opinions are {pairBytes} bytes, over 8 MiB";

        if (skip != null)
        {
            if (!loggedSkips.ContainsKey(skip))
            {
                loggedSkips[skip] = seconds;
                ServerLog.Log($"Evidence: skipped an incident for {player.Username}: {skip}.");
            }
            return new EvidenceAdmission(null, "", "skipped: " + skip);
        }

        var now = server.UtcNow();
        var id = GenerationId.Format(NextSeq++, now);
        admitted.Add((seconds, account));
        remembered[player.id] = (id, seconds);

        long commandBytes = server.worldData.mapCmds.Values.Sum(list => list.Sum(c => (long)c.Length));
        IReadOnlyList<(int MapId, byte[][] Cmds)>? commands = null;
        if (commandBytes <= HistoryLimits.MaxIncidentCommandBytes)
            commands = server.worldData.mapCmds.OrderBy(e => e.Key)
                .Select(e => (e.Key, e.Value.ToArray())).ToList();

        var (generation, sha) = Base();
        var evidence = new DesyncEvidence(id, now, tick, server.gameTimer, mismatch, reference.Username,
            player.Username, server.settings.standaloneDesyncCheck.ToString(), MpVersion.Version, generation, sha,
            server.InitData?.ModsHash ?? "", referenceOpinion, playerOpinion, commands, commandBytes);
        return new EvidenceAdmission(evidence, id, "queued");
    }

    public TraceEvidence? AdmitTraces(int targetPlayerId, string referenceName, byte[] traces, byte[] jitted)
    {
        if (!HistorySettings.Of(server).Evidence.Enabled) return null;
        if (!remembered.TryGetValue(targetPlayerId, out var entry)) return null;
        if (seconds - entry.At >= HistoryLimits.TraceMemorySeconds) return null;
        if ((long)traces.Length + jitted.Length > HistoryLimits.MaxTraceBytes) return null;
        remembered.Remove(targetPlayerId);
        return new TraceEvidence(entry.Incident, referenceName, traces, jitted);
    }
}
