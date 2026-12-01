using System.Diagnostics;
using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class StatusFileWriterTest
{
    private LogCapture info = null!;
    private LogCapture errors = null!;
    private string dir = null!;
    private string path = null!;

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        path = Path.Combine(dir, "status.json");
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(dir, true); } catch (IOException) { }
        ServerLog.info = null;
        ServerLog.error = null;
    }

    private static readonly DateTime T0 = new(2026, 11, 20, 19, 3, 15, DateTimeKind.Utc);

    private static StatusSnapshot Snapshot(string state = "running", int tick = 1234, string text = "bob joined.")
    {
        var events = new List<EventKindStatus>
        {
            new("player.joined", 7, T0, 1834410, text),
            new("desync.detected", 0, null, null, null)
        };
        return new StatusSnapshot(T0, 5,
            new StatusServer("Example Rim", "0.11.5+f1e2b37", 57, state, T0.AddHours(-14)),
            new StatusClock(tick, true, false),
            new StatusWorld(true, 3, 412, false, T0.AddMinutes(-22), 1830000, false),
            new StatusPlayers(2, 8, new List<StatusPlayer>
            {
                new("alice", "Playing", true, 14, 0, 48, 2),
                new("bob", "Playing", false, 31, 2, 95, 6)
            }),
            new StatusDesync("Log", "alice"),
            new StatusNet(48211934, 97120455, 412007, 655210, 37),
            new StatusShutdown("counting", "exit", 540, "update"),
            new StatusWebhook(true, 0, 41, 0, 0, "ok", null),
            events);
    }

    private StatusFileWriter Writer(Action<string, string>? write = null, Action<string>? setMode = null) =>
        new(path, new OpsLog(), write ?? ((_, _) => { }), setMode ?? (_ => { }));

    [Test]
    public void WrittenFile_ParsesAndHoldsEveryFieldOfTheExample()
    {
        using var doc = JsonDocument.Parse(StatusFileWriter.Serialize(Snapshot()));
        var r = doc.RootElement;
        Assert.That(r.GetProperty("schema").GetInt32(), Is.EqualTo(1));
        Assert.That(r.GetProperty("updatedUtc").GetString(), Is.EqualTo("2026-11-20T19:03:15Z"));
        Assert.That(r.GetProperty("nextUpdateSeconds").GetInt32(), Is.EqualTo(5));
        var s = r.GetProperty("server");
        Assert.That(s.GetProperty("name").GetString(), Is.EqualTo("Example Rim"));
        Assert.That(s.GetProperty("version").GetString(), Is.EqualTo("0.11.5+f1e2b37"));
        Assert.That(s.GetProperty("protocol").GetInt32(), Is.EqualTo(57));
        Assert.That(s.GetProperty("state").GetString(), Is.EqualTo("running"));
        Assert.That(s.GetProperty("startedUtc").GetString(), Is.EqualTo("2026-11-20T05:03:15Z"));
        var c = r.GetProperty("clock");
        Assert.That(c.GetProperty("tick").GetInt32(), Is.EqualTo(1234));
        Assert.That(c.GetProperty("advancing").GetBoolean(), Is.True);
        Assert.That(c.GetProperty("frozen").GetBoolean(), Is.False);
        var w = r.GetProperty("world");
        Assert.That(w.GetProperty("loaded").GetBoolean(), Is.True);
        Assert.That(w.GetProperty("maps").GetInt32(), Is.EqualTo(3));
        Assert.That(w.GetProperty("commandsSinceJoinPoint").GetInt32(), Is.EqualTo(412));
        var jp = w.GetProperty("joinPoint");
        Assert.That(jp.GetProperty("creating").GetBoolean(), Is.False);
        Assert.That(jp.GetProperty("lastUtc").GetString(), Is.EqualTo("2026-11-20T18:41:15Z"));
        Assert.That(jp.GetProperty("lastTick").GetInt32(), Is.EqualTo(1830000));
        Assert.That(jp.GetProperty("writeFailed").GetBoolean(), Is.False);
        var p = r.GetProperty("players");
        Assert.That(p.GetProperty("connections").GetInt32(), Is.EqualTo(2));
        Assert.That(p.GetProperty("max").GetInt32(), Is.EqualTo(8));
        var alice = p.GetProperty("list")[0];
        Assert.That(alice.GetProperty("name").GetString(), Is.EqualTo("alice"));
        Assert.That(alice.GetProperty("state").GetString(), Is.EqualTo("Playing"));
        Assert.That(alice.GetProperty("admin").GetBoolean(), Is.True);
        Assert.That(alice.GetProperty("factionId").GetInt32(), Is.EqualTo(14));
        Assert.That(alice.GetProperty("mapId").GetInt32(), Is.EqualTo(0));
        Assert.That(alice.GetProperty("pingMs").GetInt32(), Is.EqualTo(48));
        Assert.That(alice.GetProperty("ticksBehind").GetInt32(), Is.EqualTo(2));
        Assert.That(p.GetProperty("list").GetArrayLength(), Is.EqualTo(2));
        Assert.That(r.GetProperty("desync").GetProperty("mode").GetString(), Is.EqualTo("Log"));
        Assert.That(r.GetProperty("desync").GetProperty("reference").GetString(), Is.EqualTo("alice"));
        var n = r.GetProperty("net");
        Assert.That(n.GetProperty("bytesReceived").GetInt64(), Is.EqualTo(48211934));
        Assert.That(n.GetProperty("bytesSent").GetInt64(), Is.EqualTo(97120455));
        Assert.That(n.GetProperty("packetsReceived").GetInt64(), Is.EqualTo(412007));
        Assert.That(n.GetProperty("packetsSent").GetInt64(), Is.EqualTo(655210));
        Assert.That(n.GetProperty("packetsLost").GetInt64(), Is.EqualTo(37));
        var sd = r.GetProperty("shutdown");
        Assert.That(sd.GetProperty("state").GetString(), Is.EqualTo("counting"));
        Assert.That(sd.GetProperty("mode").GetString(), Is.EqualTo("exit"));
        Assert.That(sd.GetProperty("secondsLeft").GetInt32(), Is.EqualTo(540));
        Assert.That(sd.GetProperty("reason").GetString(), Is.EqualTo("update"));
        var wh = r.GetProperty("webhook");
        Assert.That(wh.GetProperty("enabled").GetBoolean(), Is.True);
        Assert.That(wh.GetProperty("queued").GetInt32(), Is.EqualTo(0));
        Assert.That(wh.GetProperty("sent").GetInt64(), Is.EqualTo(41));
        Assert.That(wh.GetProperty("failed").GetInt64(), Is.EqualTo(0));
        Assert.That(wh.GetProperty("dropped").GetInt64(), Is.EqualTo(0));
        Assert.That(wh.GetProperty("lastResult").GetString(), Is.EqualTo("ok"));
        Assert.That(wh.GetProperty("lastUtc").ValueKind, Is.EqualTo(JsonValueKind.Null));
        var ev = r.GetProperty("events");
        var joined = ev.GetProperty("player.joined");
        Assert.That(joined.GetProperty("count").GetInt32(), Is.EqualTo(7));
        Assert.That(joined.GetProperty("lastUtc").GetString(), Is.EqualTo("2026-11-20T19:03:15Z"));
        Assert.That(joined.GetProperty("lastTick").GetInt32(), Is.EqualTo(1834410));
        Assert.That(joined.GetProperty("lastText").GetString(), Is.EqualTo("bob joined."));
        var desync = ev.GetProperty("desync.detected");
        Assert.That(desync.GetProperty("count").GetInt32(), Is.EqualTo(0));
        Assert.That(desync.GetProperty("lastUtc").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(desync.GetProperty("lastTick").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(desync.GetProperty("lastText").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void Desync_WritesTheHealFields()
    {
        var s = Snapshot() with { Desync = new StatusDesync("Log", "alice", true, 2) };
        using var doc = JsonDocument.Parse(StatusFileWriter.Serialize(s));
        var desync = doc.RootElement.GetProperty("desync");
        Assert.That(desync.GetProperty("heal").GetBoolean(), Is.True);
        Assert.That(desync.GetProperty("healed").GetInt32(), Is.EqualTo(2));
    }

    [Test]
    public void IdleShutdown_WritesNulls()
    {
        var s = Snapshot() with { Shutdown = new StatusShutdown("idle", null, null, null) };
        using var doc = JsonDocument.Parse(StatusFileWriter.Serialize(s));
        var sd = doc.RootElement.GetProperty("shutdown");
        Assert.That(sd.GetProperty("mode").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(sd.GetProperty("secondsLeft").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(sd.GetProperty("reason").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void Serialize_UsesTheExampleLayout()
    {
        var text = StatusFileWriter.Serialize(Snapshot());
        Assert.That(text, Does.Contain("\"state\": \"running\""));
        Assert.That(text, Does.Contain("\"tick\": 1234"));
        Assert.That(text, Does.Contain("\"version\": \"0.11.5+f1e2b37\""));
        Assert.That(text, Does.Not.Contain("\r"));
    }

    [Test]
    public void NewerSnapshot_ReplacesAnUnwrittenOne()
    {
        var writes = new List<string>();
        var w = Writer((_, text) => writes.Add(text));
        w.Post(Snapshot(tick: 1));
        w.Post(Snapshot(tick: 2));
        Assert.That(w.TryWritePending(), Is.True);
        Assert.That(w.TryWritePending(), Is.False);
        Assert.That(writes, Has.Count.EqualTo(1));
        Assert.That(writes[0], Does.Contain("\"tick\": 2"));
    }

    [Test]
    public void FinalWrite_IsNeverReplaced()
    {
        var writes = new List<string>();
        var w = Writer((_, text) => writes.Add(text));
        w.Post(Snapshot(tick: 1));
        w.WriteFinal(Snapshot("stopped", tick: 9));
        w.Post(Snapshot(tick: 2));
        Assert.That(w.TryWritePending(), Is.False);
        Assert.That(writes, Has.Count.EqualTo(1));
        Assert.That(writes[0], Does.Contain("\"state\": \"stopped\""));
    }

    [Test]
    public void Start_LogsL306()
    {
        Writer().Start();
        Assert.That(info.Snapshot(), Does.Contain($"Status file: {path}, every 5 s, every 60 s when idle."));
    }

    [Test]
    public void StaleTmp_IsDeletedAtStart()
    {
        File.WriteAllText(path + ".tmp", "old");
        Writer().Start();
        Assert.That(File.Exists(path + ".tmp"), Is.False);
    }

    [Test]
    public void ThrowingWrite_LogsL307OnceWithoutTheMessage_AndTheNextSnapshotIsWritten()
    {
        var calls = 0;
        var writes = new List<string>();
        var w = Writer((_, text) =>
        {
            if (calls++ == 0) throw new IOException("SECRET");
            writes.Add(text);
        });
        w.Post(Snapshot(tick: 1));
        w.TryWritePending();
        Assert.That(errors.Snapshot(), Is.EqualTo(new[] { "Could not write the status file: IOException." }));
        w.Post(Snapshot(tick: 2));
        w.Step(CancellationToken.None);
        Assert.That(writes, Has.Count.EqualTo(1));
        Assert.That(writes[0], Does.Contain("\"tick\": 2"));
        Assert.That(string.Concat(errors.Snapshot()), Does.Not.Contain("SECRET"));
    }

    [Test]
    public void ThrowingSetMode_LogsL328Once_AndTheFileIsThere()
    {
        var w = new StatusFileWriter(path, new OpsLog(), null, _ => throw new UnauthorizedAccessException("SECRET"));
        w.Post(Snapshot());
        w.TryWritePending();
        w.Post(Snapshot(tick: 2));
        w.TryWritePending();
        Assert.That(errors.Snapshot(),
            Is.EqualTo(new[] { "Could not set the mode of the status file: UnauthorizedAccessException." }));
        Assert.That(File.ReadAllText(path), Does.Contain("\"tick\": 2"));
    }

    [Test]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public void File_IsMode644()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        var w = new StatusFileWriter(path, new OpsLog());
        w.WriteFinal(Snapshot());
        Assert.That(File.GetUnixFileMode(path),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead |
                       UnixFileMode.OtherRead));
    }

    [Test]
    public void WriteFinal_TakesUnder200ms()
    {
        var w = new StatusFileWriter(path, new OpsLog());
        w.WriteFinal(Snapshot());
        var clock = Stopwatch.StartNew();
        w.WriteFinal(Snapshot("stopped"));
        // A test write takes a few ms; the margin is 200 ms, the spec's bound.
        Assert.That(clock.ElapsedMilliseconds, Is.LessThan(200));
    }

    [Test]
    public void TextWithQuotesBackslashAndNonAscii_RoundTrips()
    {
        const string text = "say \"hi\" \\ grüße ✓";
        var s = StatusFileWriter.Serialize(Snapshot(text: text));
        Assert.That(s, Does.Contain("grüße"));
        using var doc = JsonDocument.Parse(s);
        Assert.That(doc.RootElement.GetProperty("events").GetProperty("player.joined").GetProperty("lastText")
            .GetString(), Is.EqualTo(text));
    }

    [Test]
    public void Status_HoldsThePresetName()
    {
        var s = Snapshot() with { Server = new StatusServer("Example Rim", "0.11.5+f1e2b37", 57, "running", T0, "dropin") };

        using var doc = JsonDocument.Parse(StatusFileWriter.Serialize(s));

        Assert.That(doc.RootElement.GetProperty("server").GetProperty("preset").GetString(), Is.EqualTo("dropin"));
        Assert.That(StatusFileWriter.Serialize(s), Does.Contain("\"preset\": \"dropin\""));
        using var none = JsonDocument.Parse(StatusFileWriter.Serialize(Snapshot()));
        Assert.That(none.RootElement.GetProperty("server").GetProperty("preset").GetString(), Is.EqualTo(""));
    }

    [Test]
    public void StormUntil_IsWrittenInTheDesyncObject_AndEmptyByDefault()
    {
        using var plain = JsonDocument.Parse(StatusFileWriter.Serialize(Snapshot()));
        Assert.That(plain.RootElement.GetProperty("desync").GetProperty("stormUntil").GetString(), Is.EqualTo(""));

        var s = Snapshot() with { Desync = new StatusDesync("Log", "alice", true, 2, "2026-11-14T23:00:00Z") };
        using var doc = JsonDocument.Parse(StatusFileWriter.Serialize(s));
        Assert.That(doc.RootElement.GetProperty("desync").GetProperty("stormUntil").GetString(), Is.EqualTo("2026-11-14T23:00:00Z"));
    }
}
