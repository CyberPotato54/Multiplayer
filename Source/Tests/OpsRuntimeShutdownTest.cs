using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class OpsRuntimeShutdownTest
{
    private List<string> infos = null!, errors = null!;
    private string dir = null!;
    private OpsRuntime? runtime;
    private DateTime now;
    private bool faulty;

    [SetUp]
    public void SetUp()
    {
        infos = [];
        errors = [];
        ServerLog.info = infos.Add;
        ServerLog.error = errors.Add;
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        now = new DateTime(2026, 11, 15, 12, 0, 0, DateTimeKind.Utc);
        faulty = false;
        runtime = null;
    }

    [TearDown]
    public void TearDown()
    {
        runtime?.Stopped();
        try { Directory.Delete(dir, true); } catch (IOException) { }
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private MultiplayerServer NewServer()
    {
        var server = TestServers.Standalone();
        server.UtcNow = () => faulty ? throw new InvalidOperationException("SECRET") : now;
        return server;
    }

    private OpsRuntime Runtime(MultiplayerServer server)
    {
        // The log's rate limiter reads its own clock, so a faulty server clock cannot hide the fault lines.
        runtime = new OpsRuntime(server, dir, Path.Combine(dir, "run", "ctl.sock"), new OpsLog(() => now));
        runtime.AfterLoad();
        return runtime;
    }

    [Test]
    public void Register_KeepsAnExistingCommand_AndLogsL325()
    {
        var server = NewServer();
        var old = new RecordingCommand();
        server.RegisterChatCommand(new[] { "shutdown" }, old, requiresHost: true);

        Runtime(server);

        Assert.That(errors, Does.Contain(
            "Command shutdown is already registered; the operations module left it in place."));
        var source = new ControlSource();
        server.HandleChatCommand(source, "shutdown 5");
        Assert.That(old.Runs, Is.EqualTo(1));
        Assert.That(source.Failed, Is.False);
        Assert.That(server.shutdown!.Active, Is.False);
    }

    [Test]
    public void HandlerFault_LogsL326_AndTheNextSecondCountsDown()
    {
        var server = NewServer();
        Runtime(server);
        server.HandleChatCommand(new ControlSource(), "shutdown 60s");
        Assert.That(server.shutdown!.SecondsLeft, Is.EqualTo(60));

        faulty = true;
        server.RaiseEverySecond();
        faulty = false;

        Assert.That(errors.Any(e => e.StartsWith("Operations fault in countdown: InvalidOperationException.")),
            Is.True);
        Assert.That(errors.Any(e => e.StartsWith("Operations fault in capture: InvalidOperationException.")),
            Is.True);
        Assert.That(errors.Any(e => e.Contains("SECRET")), Is.False);

        now = now.AddSeconds(1);
        server.RaiseEverySecond();
        Assert.That(server.shutdown!.SecondsLeft, Is.EqualTo(59));
    }

    private sealed class RecordingCommand : ChatCommand
    {
        public int Runs;
        public override void Execute(ChatCommandContext context) => Runs++;
    }
}
