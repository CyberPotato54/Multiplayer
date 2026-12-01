using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common;

public sealed record AuditOutcome(AuditResult Result, int Tick, long CapBytes, DateTime UtcAtEnd);

/// <summary>Set on the server by the server project. Start returns at once; done runs on the audit thread.</summary>
public interface IWorldAuditor
{
    bool IsRunning { get; }
    void Start(AuditInput input, string auditDir, Action<AuditOutcome> done);

    /// <summary>Writes one report file of the audit folder with mode 600 in a folder of mode 700. Throws when it cannot.</summary>
    void WriteReport(string auditDir, string fileName, string text);
}

/// <summary>
/// Starts an audit from the server thread: the arrays and names are copied here, the worker reads only those, and the
/// outcome comes back through the server's queue. Used by the world command and by the 75 and 90 percent steps.
/// </summary>
public static class WorldAuditRunner
{
    public const string FolderName = "audit", LastTextName = "last.txt", LastJsonName = "last.json";

    /// <summary>Null when an audit started, else the refusal text.</summary>
    public static string? TryStart(MultiplayerServer server, int top, int? sizeStep = null)
    {
        server.CheckServerThread();
        var auditor = server.auditor;
        if (auditor == null || server.history == null) return "World audits are not available on this server.";
        if (server.BootstrapMode || server.worldData.savedGame == null) return WorldAuditTexts.NoWorld;
        if (auditor.IsRunning) return WorldAuditTexts.AlreadyRunning;

        var owners = server.offlinePolicy?.Owners;
        var maps = new List<AuditMap>();
        foreach (var (id, data) in server.worldData.mapData.OrderBy(p => p.Key))
        {
            if (data == null) continue;
            var colony = "";
            if (owners?.OwnerOf(id) is { } faction) colony = ColonyLabel.Of(server, faction).Colony;
            maps.Add(new AuditMap(id, colony, data));
        }

        var input = new AuditInput(server.gameTimer, ConnectionBase.MaxFragmentPacketTotalSize, server.worldData.savedGame,
            server.worldData.sessionData, maps, top);
        var dir = System.IO.Path.Combine(server.history.DataDir, FolderName);
        try
        {
            auditor.Start(input, dir, outcome =>
            {
                try { server.Enqueue(() => Finished(server, outcome, sizeStep)); }
                catch (Exception) { /* the queue refused it: the files are written, the log line is lost */ }
            });
        }
        catch (Exception e)
        {
            return $"The audit could not be started ({e.GetType().Name}).";
        }
        return null;
    }

    /// <summary>The 75 and 90 percent steps start one audit of their own; 50 percent starts none. Never throws.</summary>
    public static void TryStartForSize(MultiplayerServer server, int step)
    {
        if (step < 75) return;
        try
        {
            var refusal = TryStart(server, 3, step);
            if (refusal != null)
                ServerLog.Log($"World audit: none started at the {step.ToString(CultureInfo.InvariantCulture)} percent step. {refusal}");
        }
        catch (Exception) { }
    }

    private static void Finished(MultiplayerServer server, AuditOutcome outcome, int? sizeStep)
    {
        var r = outcome.Result;
        var inv = CultureInfo.InvariantCulture;
        if (!r.Ok)
        {
            ServerLog.Error($"World audit failed: {r.Reason}.");
            return;
        }
        var kinds = string.Join(", ", r.Top.Take(3));
        ServerLog.Log($"World audit done at tick {outcome.Tick.ToString(inv)}: {kinds}. See {FolderName}/{LastTextName}.");
        if (sizeStep == null) return;

        var data = new Dictionary<string, string>
        {
            ["percent"] = r.Percent.ToString(inv),
            ["bytes"] = r.Bytes.ToString(inv),
        };
        for (var i = 0; i < 3; i++) data[$"top{i + 1}"] = i < r.Top.Count ? r.Top[i] : "";
        server.events.Raise("world.audit", WorldAuditTexts.Event(kinds), data: data);
    }
}
