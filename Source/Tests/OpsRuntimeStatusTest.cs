using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class OpsRuntimeStatusTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private string dir = null!;
    private RunningServer? running;
    private OpsRuntime? runtime;
    private bool stopped;

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        running = null;
        runtime = null;
        stopped = false;
    }

    [TearDown]
    public void TearDown()
    {
        running?.Dispose();
        running = null;
        if (runtime != null && !stopped) runtime.Stopped();
        try { Directory.Delete(dir, true); } catch (IOException) { }
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private string StatusPath => Path.Combine(dir, "status.json");

    private OpsRuntime Runtime(MultiplayerServer server)
    {
        runtime = new OpsRuntime(server, dir, Path.Combine(dir, "run", "ctl.sock"));
        runtime.AfterLoad();
        return runtime;
    }

    [Test]
    public void Started_WritesRunning_AndStopped_WritesStopped()
    {
        var server = TestServers.Standalone();
        running = new RunningServer(server);
        var ops = Runtime(server);
        ops.Started();

        using var marker = new ManualResetEventSlim();
        server.Enqueue(() => marker.Set());
        Assert.That(marker.Wait(Wait), Is.True);
        ops.StatusWriter!.TryWritePending();
        Assert.That(File.ReadAllText(StatusPath), Does.Contain("\"state\": \"running\""));

        running.Dispose();
        running = null;
        ops.Stopped();
        stopped = true;
        Assert.That(File.ReadAllText(StatusPath), Does.Contain("\"state\": \"stopped\""));
        if (OperatingSystem.IsLinux())
            Assert.That(File.GetUnixFileMode(StatusPath),
                Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead |
                           UnixFileMode.OtherRead));
    }

    private string JoinPointLastUtc(OpsRuntime ops)
    {
        ops.StatusWriter!.TryWritePending();
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(StatusPath));
        return doc.RootElement.GetProperty("world").GetProperty("joinPoint").GetProperty("lastUtc").GetString()!;
    }

    // Runs the status region as the server does: AfterLoad on the main thread before the server thread starts, then
    // Started, and waits until the first snapshot (queued by Started) ran on the server thread.
    private OpsRuntime StartRunning(MultiplayerServer server)
    {
        var ops = Runtime(server);
        running = new RunningServer(server);
        ops.Started();
        using var marker = new ManualResetEventSlim();
        server.Enqueue(() => marker.Set());
        Assert.That(marker.Wait(Wait), Is.True);
        return ops;
    }

    // The base generation is a join point's: a start that rewrote Saved/ from it made the file's time later than the
    // generation, and the generation's time is the join point's.
    [Test]
    public void LastJoinPoint_AfterAStartThatRewroteSaved_IsTheBaseGenerationsTime()
    {
        var server = Worlds.WithHistory(dir);
        var stored = server.history!.StoreJoinPoint(server.worldData, 100, new JoinPointMeta("alice", "ok"));
        Assert.That(stored.Outcome, Is.EqualTo(JoinPointWrite.Kept));
        server.history.AdoptIfUnknown(server.worldData);
        Assert.That(server.history.BaseGeneration, Is.EqualTo(stored.Id));
        // The start rewrote Saved/ later than the generation was made.
        File.SetLastWriteTimeUtc(Path.Combine(dir, "Saved", "world.dat"), Worlds.Now.AddHours(5));
        var ops = StartRunning(server);

        Assert.That(JoinPointLastUtc(ops), Is.EqualTo("2026-11-14T20:30:15Z"));
    }

    // F-6 of the round 1 final review (FinalReviewProbe.AdoptedSaved_StatusGivesTheStartTime_AsTheLastJoinPoint). A
    // start that adopts Saved/ (a backup restored by hand, the first start with history) makes the base generation at
    // that start, so its time is the start's. status.json gave it as the last join point; the world was written five
    // hours before. The time of Saved/world.dat is the world's, as spec P3's status table gives it.
    [Test]
    public void LastJoinPoint_AfterAStartThatAdoptedSaved_IsTheWorldFilesTime()
    {
        var server = Worlds.WithHistory(dir);
        File.SetLastWriteTimeUtc(Path.Combine(dir, "Saved", "world.dat"), Worlds.Now.AddHours(-5));
        server.history!.AdoptIfUnknown(server.worldData);
        Assert.That(server.history.List().Single(g => g.Id == server.history.BaseGeneration).Kind, Is.EqualTo("adopted"));
        var ops = StartRunning(server);

        Assert.That(JoinPointLastUtc(ops), Is.EqualTo("2026-11-14T15:30:15Z"));
    }

    // A rollback to an adopted generation rewrites Saved/, so world.dat is newer than the generation, which was made at
    // an earlier start from a world of unknown age. Neither time is the world's: lastUtc is null.
    [Test]
    public void LastJoinPoint_AfterARollbackToAnAdoptedGeneration_IsUnknown()
    {
        var server = Worlds.WithHistory(dir);
        server.history!.AdoptIfUnknown(server.worldData);
        Assert.That(server.history.List().Single(g => g.Id == server.history.BaseGeneration).Kind, Is.EqualTo("adopted"));
        File.SetLastWriteTimeUtc(Path.Combine(dir, "Saved", "world.dat"), Worlds.Now.AddHours(5));
        var ops = StartRunning(server);

        Assert.That(JoinPointLastUtc(ops), Is.Null);
    }

    // F-9 of the round 1 final review: Started ran on the main thread while the server thread ran, and read the history
    // there (BaseSaveUtc enumerated List()). The history belongs to the server thread, and List() now reports a call
    // from another thread while the server thread runs. The first snapshot reads it on the server thread.
    [Test]
    public void Started_ReadsTheHistoryOnTheServerThreadOnly()
    {
        var server = Worlds.WithHistory(dir);
        File.SetLastWriteTimeUtc(Path.Combine(dir, "Saved", "world.dat"), Worlds.Now.AddHours(-1));
        server.history!.AdoptIfUnknown(server.worldData);
        var ops = StartRunning(server);

        Assert.That(server.OffThreadCalls, Is.Zero);
        Assert.That(errors.Snapshot(), Has.None.Contains("called outside the server thread"));
        Assert.That(JoinPointLastUtc(ops), Is.EqualTo("2026-11-14T19:30:15Z"), "the time the first snapshot read");
    }

    [Test]
    public void LastJoinPoint_WithoutAHistory_IsTheWorldFilesTime()
    {
        var server = Worlds.Server(dir);
        Worlds.Seed(server);
        File.SetLastWriteTimeUtc(Path.Combine(dir, "Saved", "world.dat"), Worlds.Now.AddHours(5));
        running = new RunningServer(server);
        var ops = Runtime(server);
        ops.Started();
        using var marker = new ManualResetEventSlim();
        server.Enqueue(() => marker.Set());
        Assert.That(marker.Wait(Wait), Is.True);

        Assert.That(JoinPointLastUtc(ops), Is.EqualTo("2026-11-15T01:30:15Z"));
    }

    [Test]
    public void EverySecond_WithAConnection_PostsOnTheFifthSecond()
    {
        var server = TestServers.Standalone();
        var ops = Runtime(server);
        TestServers.AddPlayingPlayer(server, "alice");

        for (var i = 0; i < 4; i++) server.RaiseEverySecond();
        Assert.That(ops.StatusWriter!.TryWritePending(), Is.False);
        server.RaiseEverySecond();
        Assert.That(ops.StatusWriter.TryWritePending(), Is.True);
        Assert.That(File.ReadAllText(StatusPath), Does.Contain("\"connections\": 1"));
    }

    [Test]
    public void EverySecond_WithACountdownRunning_PostsOnTheFifthSecond()
    {
        var server = TestServers.Standalone();
        var ops = Runtime(server);
        server.shutdown = new ShutdownCountdown(server, () => 0);
        server.shutdown.Start(600, ShutdownMode.Exit, "", "console");

        for (var i = 0; i < 4; i++) server.RaiseEverySecond();
        Assert.That(ops.StatusWriter!.TryWritePending(), Is.False);
        server.RaiseEverySecond();
        Assert.That(ops.StatusWriter.TryWritePending(), Is.True);
    }

    [Test]
    public void EverySecond_Idle_PostsOnTheSixtiethSecond()
    {
        var server = TestServers.Standalone();
        var ops = Runtime(server);

        for (var i = 0; i < 59; i++) server.RaiseEverySecond();
        Assert.That(ops.StatusWriter!.TryWritePending(), Is.False);
        server.RaiseEverySecond();
        Assert.That(ops.StatusWriter.TryWritePending(), Is.True);
    }

    [Test]
    public void AfterLoad_SetsHostStatusExtras_WithTheWebhookHostOnly()
    {
        var server = TestServers.Standalone();
        server.UtcNow = () => new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
        OpsToml.Apply(server, "[webhook]" + Environment.NewLine +
                              "url = \"http://127.0.0.1:9/hook/TOKENSECRET\"" + Environment.NewLine);
        Runtime(server);

        var extras = server.hostStatusExtras!();

        Assert.That(extras.WebhookHost, Is.EqualTo("127.0.0.1"));
        Assert.That(extras.WebhookLast, Is.EqualTo("none"));
        Assert.That(extras.ToString(), Does.Not.Contain("TOKENSECRET"));
    }

    [Test]
    public void AfterLoad_WithoutAWebhook_SetsExtrasThatSayOff()
    {
        var server = TestServers.Standalone();
        Runtime(server);

        var extras = server.hostStatusExtras!();

        Assert.That(extras.WebhookHost, Is.Null);
        Assert.That(extras.WebhookLast, Is.EqualTo("off"));
    }
}
