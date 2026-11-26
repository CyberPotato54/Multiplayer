using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Multiplayer.Common;

namespace Multiplayer.Server;

/// <summary>
/// Writes desync evidence on its own thread (spec 3.7 "Writing", 3.12). The server thread admits an entry through
/// OnEvent; the thread writes it with the store; every effect on the server goes through server.Enqueue as a closure.
/// The thread reads no server state: the settings travel in the entry.
/// </summary>
public sealed class EvidenceWriter
{
    public const int Capacity = 2;

    private sealed record Entry(DesyncEvidence? Incident, TraceEvidence? Traces, EvidenceOptions Settings);

    private readonly MultiplayerServer server;
    private readonly EvidenceStore store;
    private readonly object gate = new();
    private readonly Queue<Entry> queue = new();
    private readonly SemaphoreSlim wake = new(0);
    private Thread? thread;
    private volatile bool stopping;
    private int dropped;

    public EvidenceWriter(MultiplayerServer server, EvidenceStore store)
    {
        this.server = server;
        this.store = store;
    }

    public int Dropped => Volatile.Read(ref dropped);

    /// <summary>Server thread, inline: queues a DesyncEvidence or TraceEvidence attachment with the settings of now.</summary>
    public void OnEvent(ServerEvent e)
    {
        Entry entry;
        if (e.Attachment is DesyncEvidence incident)
            entry = new Entry(incident, null, HistorySettings.Of(server).Evidence);
        else if (e.Attachment is TraceEvidence traces)
            entry = new Entry(null, traces, HistorySettings.Of(server).Evidence);
        else
            return;

        lock (gate)
        {
            if (queue.Count >= Capacity)
            {
                queue.Dequeue();
                Interlocked.Increment(ref dropped);
            }
            queue.Enqueue(entry);
        }
        wake.Release();
    }

    public void Start()
    {
        if (thread != null) return;
        stopping = false;
        thread = new Thread(Loop) { IsBackground = true, Name = "Evidence writer" };
        thread.Start();
    }

    public void Stop(TimeSpan budget)
    {
        var running = thread;
        stopping = true;
        lock (gate)
        {
            Interlocked.Add(ref dropped, queue.Count);
            queue.Clear();
        }
        if (running == null) return;
        wake.Release();
        running.Join(budget);
        thread = null;
    }

    private void Loop()
    {
        while (!stopping)
        {
            wake.Wait();
            if (stopping) return;
            try
            {
                ProcessOne();
            }
            catch (Exception)
            {
                // ProcessOne reports its own failures; nothing may end this thread.
            }
        }
    }

    /// <summary>Takes one entry and handles it. False when the queue is empty.</summary>
    public bool ProcessOne()
    {
        Entry entry;
        lock (gate)
        {
            if (queue.Count == 0) return false;
            entry = queue.Dequeue();
        }

        var id = entry.Incident?.Incident ?? entry.Traces?.Incident ?? "";
        try
        {
            if (entry.Incident != null)
                WriteIncident(entry.Incident, entry.Settings);
            else if (entry.Traces != null && store.AddTraces(entry.Traces))
            {
                var reference = entry.Traces.Reference;
                server.Enqueue(() => ServerLog.Log($"Evidence: added traces from {reference} to incident {id}."));
            }
        }
        catch (Exception x)
        {
            var reason = x.GetType().Name;
            server.Enqueue(() =>
            {
                var text = $"Evidence: could not write incident {id}: {reason}.";
                ServerLog.Error(text);
                server.events.Raise("evidence.failed", text,
                    data: new Dictionary<string, string> { ["incident"] = id, ["reason"] = reason });
            });
        }
        return true;
    }

    private void WriteIncident(DesyncEvidence e, EvidenceOptions settings)
    {
        var info = store.Write(e);
        var pruned = store.Prune(settings);
        var list = store.List();
        var inv = CultureInfo.InvariantCulture;
        server.Enqueue(() =>
        {
            var text = $"Evidence: wrote incident {info.Id} ({info.Bytes.ToString(inv)} bytes): " +
                       $"{info.Player} differs from {info.Reference} at tick {info.Tick.ToString(inv)}.";
            ServerLog.Log(text);
            if (pruned.Count > 0)
                ServerLog.Log($"Evidence: pruned {pruned.Count.ToString(inv)} incidents ({pruned.Bytes.ToString(inv)} bytes).");
            server.events.Raise("evidence.written", text, info.Player, new Dictionary<string, string>
            {
                ["incident"] = info.Id,
                ["bytes"] = info.Bytes.ToString(inv)
            });
            server.evidence?.SetIncidents(list);
        });
    }
}
