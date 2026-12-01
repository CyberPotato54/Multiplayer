using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>
/// Writes status snapshots to status.json. The mailbox holds one snapshot: a newer one replaces an unwritten one. Every
/// write runs under one lock, so two writes never share the temp file, and the final write is never replaced.
/// </summary>
public sealed class StatusFileWriter
{
    public static readonly TimeSpan FailureEvery = TimeSpan.FromMinutes(10);

    private readonly string path;
    private readonly OpsLog log;
    private readonly Action<string, string> write;
    private readonly Action<string> setMode;
    private readonly object mailbox = new();
    private readonly object writeLock = new();
    private readonly SemaphoreSlim signal = new(0);
    private StatusSnapshot? pending;
    private bool final;
    private bool modeFailureLogged;

    public StatusFileWriter(string path, OpsLog log, Action<string, string>? write = null,
        Action<string>? setMode = null)
    {
        this.path = path;
        this.log = log;
        this.write = write ?? ((p, text) => AtomicFile.WriteText(p, text, durable: false));
        this.setMode = setMode ?? DefaultSetMode;
    }

    private static void DefaultSetMode(string file)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead |
                                   UnixFileMode.OtherRead);
    }

    /// <summary>Deletes a temp file that an earlier run left behind and logs L306.</summary>
    public void Start()
    {
        try { File.Delete(path + ".tmp"); } catch (Exception) { }

        ServerLog.Log($"Status file: {path}, every {StatusCadence.ActiveSeconds} s, every {StatusCadence.IdleSeconds} s when idle.");
    }

    public void Post(StatusSnapshot snapshot)
    {
        lock (mailbox)
        {
            if (final) return;
            pending = snapshot;
        }

        try { signal.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>Writes the posted snapshot if there is one. False when there is none, the writer is final or the write failed.</summary>
    public bool TryWritePending()
    {
        lock (writeLock)
        {
            StatusSnapshot? snapshot;
            lock (mailbox)
            {
                if (final) return false;
                snapshot = pending;
                pending = null;
            }

            return snapshot != null && WriteLocked(snapshot);
        }
    }

    public void Step(CancellationToken stop)
    {
        try
        {
            signal.Wait(TimeSpan.FromMilliseconds(500), stop);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        TryWritePending();
    }

    /// <summary>Writes on the calling thread and marks the writer final.</summary>
    public void WriteFinal(StatusSnapshot snapshot)
    {
        lock (writeLock)
        {
            lock (mailbox)
            {
                final = true;
                pending = null;
            }

            WriteLocked(snapshot);
        }
    }

    private bool WriteLocked(StatusSnapshot snapshot)
    {
        try
        {
            write(path, Serialize(snapshot));
        }
        catch (Exception e)
        {
            if (log.Allow("status-write", FailureEvery))
                ServerLog.Error($"Could not write the status file: {e.GetType().Name}.");
            return false;
        }

        try
        {
            setMode(path);
        }
        catch (Exception e)
        {
            if (!modeFailureLogged)
            {
                modeFailureLogged = true;
                ServerLog.Error($"Could not set the mode of the status file: {e.GetType().Name}.");
            }
        }

        return true;
    }

    public static string Serialize(StatusSnapshot s)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions
               {
                   Indented = true,
                   NewLine = "\n",
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
               }))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", 1);
            Time(w, "updatedUtc", s.UpdatedUtc);
            w.WriteNumber("nextUpdateSeconds", s.NextUpdateSeconds);

            w.WriteStartObject("server");
            w.WriteString("name", s.Server.Name);
            w.WriteString("version", s.Server.Version);
            w.WriteNumber("protocol", s.Server.Protocol);
            w.WriteString("state", s.Server.State);
            Time(w, "startedUtc", s.Server.StartedUtc);
            w.WriteString("preset", s.Server.Preset);
            w.WriteEndObject();

            w.WriteStartObject("clock");
            w.WriteNumber("tick", s.Clock.Tick);
            w.WriteBoolean("advancing", s.Clock.Advancing);
            w.WriteBoolean("frozen", s.Clock.Frozen);
            w.WriteEndObject();

            w.WriteStartObject("world");
            w.WriteBoolean("loaded", s.World.Loaded);
            w.WriteNumber("maps", s.World.Maps);
            w.WriteNumber("commandsSinceJoinPoint", s.World.CommandsSinceJoinPoint);
            w.WriteStartObject("joinPoint");
            w.WriteBoolean("creating", s.World.JoinPointCreating);
            Time(w, "lastUtc", s.World.JoinPointLastUtc);
            Number(w, "lastTick", s.World.JoinPointLastTick);
            w.WriteBoolean("writeFailed", s.World.JoinPointWriteFailed);
            w.WriteEndObject();
            w.WriteEndObject();

            w.WriteStartObject("players");
            w.WriteNumber("connections", s.Players.Connections);
            w.WriteNumber("max", s.Players.Max);
            w.WriteStartArray("list");
            foreach (var p in s.Players.List)
            {
                w.WriteStartObject();
                w.WriteString("name", p.Name);
                w.WriteString("state", p.State);
                w.WriteBoolean("admin", p.Admin);
                Number(w, "factionId", p.FactionId);
                Number(w, "mapId", p.MapId);
                w.WriteNumber("pingMs", p.PingMs);
                w.WriteNumber("ticksBehind", p.TicksBehind);
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject("desync");
            w.WriteString("mode", s.Desync.Mode);
            Text(w, "reference", s.Desync.Reference);
            w.WriteBoolean("heal", s.Desync.Heal);
            w.WriteNumber("healed", s.Desync.Healed);
            w.WriteString("stormUntil", s.Desync.StormUntil);
            w.WriteEndObject();

            w.WriteStartObject("net");
            w.WriteNumber("bytesReceived", s.Net.BytesReceived);
            w.WriteNumber("bytesSent", s.Net.BytesSent);
            w.WriteNumber("packetsReceived", s.Net.PacketsReceived);
            w.WriteNumber("packetsSent", s.Net.PacketsSent);
            w.WriteNumber("packetsLost", s.Net.PacketsLost);
            w.WriteEndObject();

            w.WriteStartObject("shutdown");
            w.WriteString("state", s.Shutdown.State);
            Text(w, "mode", s.Shutdown.Mode);
            Number(w, "secondsLeft", s.Shutdown.SecondsLeft);
            Text(w, "reason", s.Shutdown.Reason);
            w.WriteEndObject();

            w.WriteStartObject("webhook");
            w.WriteBoolean("enabled", s.Webhook.Enabled);
            w.WriteNumber("queued", s.Webhook.Queued);
            w.WriteNumber("sent", s.Webhook.Sent);
            w.WriteNumber("failed", s.Webhook.Failed);
            w.WriteNumber("dropped", s.Webhook.Dropped);
            w.WriteString("lastResult", s.Webhook.LastResult);
            Time(w, "lastUtc", s.Webhook.LastUtc);
            // Only while the Discord status message is on: its last result, ok or the failure class. Never a url or an id.
            if (s.Webhook.StatusMessage != null) w.WriteString("statusMessage", s.Webhook.StatusMessage);
            w.WriteEndObject();

            w.WriteStartObject("events");
            foreach (var e in s.Events)
            {
                w.WriteStartObject(e.Kind);
                w.WriteNumber("count", e.Count);
                Time(w, "lastUtc", e.LastUtc);
                Number(w, "lastTick", e.LastTick);
                Text(w, "lastText", e.LastText);
                w.WriteEndObject();
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan) + "\n";
    }

    private static string Format(DateTime t) => EventText.Utc(t);

    private static void Time(Utf8JsonWriter w, string name, DateTime? t)
    {
        if (t == null) w.WriteNull(name);
        else w.WriteString(name, Format(t.Value));
    }

    private static void Number(Utf8JsonWriter w, string name, int? n)
    {
        if (n == null) w.WriteNull(name);
        else w.WriteNumber(name, n.Value);
    }

    private static void Text(Utf8JsonWriter w, string name, string? text)
    {
        if (text == null) w.WriteNull(name);
        else w.WriteString(name, text);
    }
}
