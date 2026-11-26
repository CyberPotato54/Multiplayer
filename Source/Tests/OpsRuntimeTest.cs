using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Server.Modules;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class OpsRuntimeTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private string dir = null!;
    private string socket = null!;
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
        socket = Path.Combine(dir, "run", "ctl.sock");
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

    private OpsRuntime Start(MultiplayerServer server)
    {
        running = new RunningServer(server);
        runtime = new OpsRuntime(server, dir, socket);
        runtime.AfterLoad();
        runtime.Started();
        return runtime;
    }

    private int Health()
    {
        using var o = new StringWriter();
        using var e = new StringWriter();
        return ControlClient.Run(["--health"], socket, o, e);
    }

    [Test]
    public void Constructor_RefusesAHostedServer()
    {
        Assert.Throws<ArgumentException>(() => new OpsRuntime(TestServers.Hosted("host"), dir, socket));
    }

    [Test]
    public void Started_ServesHealth_AndLogsTheBuild()
    {
        Start(TestServers.Standalone());

        Assert.That(info.WaitFor($"Control channel listening on {socket}.", Wait), Is.True);
        Assert.That(Health(), Is.EqualTo(0));
        Assert.That(info.Snapshot(), Does.Contain(
            $"Build {MpVersion.Version}, protocol {MpVersion.Protocol}. Clients with sameBuildOnly join with this build only."));
    }

    [Test]
    public void Stopped_RemovesTheSocketWithinTheBudget()
    {
        Start(TestServers.Standalone());
        Assert.That(info.WaitFor("Control channel listening on ", Wait), Is.True);

        running!.Dispose();
        running = null;
        var clock = Stopwatch.StartNew();
        runtime!.Stopped();
        stopped = true;

        // The budget is 1.5 s; the margin is 0.5 s.
        Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        Assert.That(File.Exists(socket), Is.False);
    }

    [Test]
    public void RefusedPath_KeepsTheServerRunning()
    {
        var run = Path.GetDirectoryName(socket)!;
        Directory.CreateDirectory(run);
        File.WriteAllText(Path.Combine(run, "other.txt"), "x");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(run, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Start(TestServers.Standalone());

        Assert.That(errors.Snapshot().Any(l => l.StartsWith("Control channel not started: the directory ")), Is.True);
        Assert.That(Health(), Is.EqualTo(1));
        Assert.That(running, Is.Not.Null);
        var marker = new ManualResetEventSlim();
        MultiplayerServer.instance!.Enqueue(marker.Set);
        Assert.That(marker.Wait(Wait), Is.True, "the server thread is alive");
    }

    [Test]
    public void Module_OnANotRunningServer_DoesNothing()
    {
        var server = TestServers.Standalone();
        server.running = false;
        var host = new ServerHost(server, dir, []);

        OpsModule.AfterLoad(host);
        OpsModule.Started(host);
        OpsModule.Stopped(host);

        Assert.That(Directory.GetFileSystemEntries(dir), Is.Empty);
        Assert.That(info.Snapshot().Any(l => l.Contains("Control channel")), Is.False);
        // The static runtime is cleared: a second Stopped has nothing to stop.
        Assert.DoesNotThrow(() => OpsModule.Stopped(host));
    }
}
