using System;
using System.Collections.Generic;
using System.IO;
using Multiplayer.Common;

namespace Multiplayer.Server.Modules;

/// <summary>The history module: wires the standalone history into the start phases.</summary>
public static class HistoryModule
{
    public static EvidenceWriter? Writer { get; private set; }

    public static void BeforeLoad(ServerHost host)
    {
        var history = new StandaloneHistory(host.Server, host.DataDir) { FreeBytes = FreeSpace };
        host.Server.history = history;
        if (File.Exists(Path.Combine(host.DataDir, "settings.toml")))
            history.PrepareForLoad(Environment.GetEnvironmentVariable("MP_RESTORE"));
        else
            history.LoadIndexOnly();
    }

    public static void AfterLoad(ServerHost host)
    {
        var server = host.Server;
        if (server.history is null) return;
        server.history.AfterLoad();
        server.exporter = new Multiplayer.Server.Ops.GenerationExporter();
        server.auditor = new Multiplayer.Server.Ops.WorldAuditor();
        server.joinPointLimiter = new JoinPointRequestLimiter(server);
        server.EverySecond += server.joinPointLimiter.OnSecond;
        server.events.Raised += server.joinPointLimiter.OnEvent;
        server.autosave = new ServerAutosave(server);
        server.EverySecond += server.autosave.OnSecond;
        if (HistorySettings.Of(server).AutosaveWarning(server.settings.autosaveInterval) is { } autosaveWarning)
            ServerLog.Log("Warning: " + autosaveWarning);
        server.modPin = new ModPin(server, host.DataDir);
        server.EverySecond += server.modPin.OnSecond;
        server.modPin.LoadAtStart();
        server.modPin.LogNeedsAccounts();
        server.readySignal = new ReadySignal(server);
        server.EverySecond += server.readySignal.OnSecond;
        server.plannedMods = new PlannedModList(server, host.DataDir);
        server.plannedMods.Load();
        var store = new EvidenceStore(host.DataDir);
        server.evidence = new EvidencePolicy(server);
        server.evidence.LoadAtStart(store);
        server.EverySecond += server.evidence.OnSecond;
        Writer = new EvidenceWriter(server, store);
        server.events.Raised += Writer.OnEvent;
    }

    public static void Started(ServerHost host)
    {
        if (host.Server.history is null) return;
        host.Server.history.RaiseStartEvents();
        Writer?.Start();
    }

    public static void Stopped(ServerHost host)
    {
        Writer?.Stop(TimeSpan.FromSeconds(0.5));
        Writer = null;
    }

    /// <summary>
    /// The free bytes of the mount that holds path: the mount whose root is the longest prefix of the full path
    /// (at a directory boundary), or null when no mount holds it.
    /// </summary>
    public static long? FreeSpaceOf(string path, IEnumerable<(string Root, long Free)> mounts)
    {
        var full = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        long? best = null;
        var bestLength = -1;
        foreach (var (root, free) in mounts)
        {
            if (root.Length <= bestLength || !full.StartsWith(root, comparison)) continue;
            var boundary = root.EndsWith('/') || root.EndsWith(Path.DirectorySeparatorChar) ||
                           full.Length == root.Length ||
                           full[root.Length] == '/' || full[root.Length] == Path.DirectorySeparatorChar;
            if (!boundary) continue;
            best = free;
            bestLength = root.Length;
        }
        return best;
    }

    private static long? FreeSpace(string path)
    {
        try
        {
            var mounts = new List<(string Root, long Free)>();
            foreach (var drive in DriveInfo.GetDrives())
                if (drive.IsReady)
                    mounts.Add((drive.RootDirectory.FullName, drive.AvailableFreeSpace));
            return FreeSpaceOf(path, mounts);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
