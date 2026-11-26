using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
[NonParallelizable]
public class ControlClientTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private sealed class EchoCommand : ChatCommand
    {
        public override void Execute(ChatCommandContext context) =>
            context.Source.SendRawMsg(string.Join(" ", context.RawArgs));
    }

    private static readonly ControlTimings Short = new(TimeSpan.FromMilliseconds(300),
        TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(20));

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private MultiplayerServer server = null!;
    private RunningServer? running;
    private string dir = null!;
    private string socket = null!;
    private OpsLog log = null!;
    private ControlListener? listener;
    private CancellationTokenSource cts = null!;
    private Thread? thread;
    private readonly List<ManualResetEventSlim> gates = [];

    private ManualResetEventSlim Gate()
    {
        var g = new ManualResetEventSlim();
        gates.Add(g);
        return g;
    }

    [SetUp]
    public void SetUp()
    {
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        gates.Clear();
        server = TestServers.Standalone();
        server.RegisterChatCommand(new[] { "echo" }, new EchoCommand());
        running = new RunningServer(server);
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        socket = Path.Combine(dir, "run", "ctl.sock");
        log = new OpsLog();
        cts = new CancellationTokenSource();
    }

    private void StartListener()
    {
        listener = new ControlListener(server, socket, log, Short);
        Assert.That(listener.Prepare(), Is.True);
        thread = OpsThread.Start("control", listener.Step, cts.Token, log, _ => TimeSpan.FromMilliseconds(50));
        Assert.That(info.WaitFor("Control channel listening on ", Wait), Is.True);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var g in gates) g.Set();
        cts.Cancel();
        listener?.Stop();
        thread?.Join(TimeSpan.FromSeconds(2));
        running?.Dispose();
        running = null;
        cts.Dispose();
        foreach (var g in gates) g.Dispose();
        try { Directory.Delete(dir, true); } catch (IOException) { }
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        listener = null;
        thread = null;
    }

    private (int code, string stdout, string stderr) Run(string[] args, ControlClientTimings? timings = null,
        string? path = null)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = ControlClient.Run(args, path ?? socket, o, e, timings);
        return (code, o.ToString().Replace("\r\n", "\n"), e.ToString().Replace("\r\n", "\n"));
    }

    [TestCase("shutdown|5m|nightly|backup", "shutdown 5m nightly backup")]
    [TestCase("say|a b", null)]
    [TestCase("say|a\"b", null)]
    [TestCase("say|a\\b", null)]
    [TestCase("say|", null)]
    public void JoinWords_RoundTripsThroughTheTokenizer(string spec, string? joined)
    {
        var words = spec.Split('|');
        var line = ControlClient.JoinWords(words);
        if (joined != null) Assert.That(line, Is.EqualTo(joined));
        Assert.That(CommandTokenizer.TryTokenize(line, out var parts, out _), Is.True);
        Assert.That(parts, Is.EqualTo(words));
    }

    [Test]
    public void Ok_ExitsZero_AndPrintsReplyLinesWithoutThePrefix()
    {
        StartListener();
        var (code, stdout, _) = Run(["--ctl", "echo", "hi"]);
        Assert.That(code, Is.EqualTo(0));
        Assert.That(stdout, Is.EqualTo("hi\n"));
    }

    [Test]
    public void Err_ExitsOne_AndPrintsTheErrText()
    {
        StartListener();
        var (code, _, stderr) = Run(["--ctl", "nosuch"]);
        Assert.That(code, Is.EqualTo(1));
        Assert.That(stderr, Is.EqualTo("unknown-command the first word is no registered command\n"));
    }

    [Test]
    public void NoSocket_ExitsTwoWithinThreeSeconds()
    {
        var path = Path.Combine(dir, "none", "ctl.sock");
        var clock = Stopwatch.StartNew();
        var (code, _, stderr) = Run(["--ctl", "echo", "hi"], path: path);
        Assert.That(code, Is.EqualTo(2));
        Assert.That(clock.Elapsed, Is.LessThan(TimeSpan.FromSeconds(3)));
        Assert.That(stderr.TrimEnd('\n'), Is.EqualTo($"The control channel at {path} is not reachable."));
    }

    [Test]
    public void NoWords_ExitsSixtyFour()
    {
        var (code, _, stderr) = Run(["--ctl"]);
        Assert.That(code, Is.EqualTo(64));
        Assert.That(stderr, Does.Contain("usage: dotnet Server.dll --ctl <command words...> | --health"));
    }

    [Test]
    public void Health_ExitsZeroAgainstAListener_AndOneWithout()
    {
        StartListener();
        var (code, stdout, _) = Run(["--health"]);
        Assert.That(code, Is.EqualTo(0));
        Assert.That(stdout, Does.StartWith("pong state=running"));

        var none = Run(["--health"], path: Path.Combine(dir, "none", "ctl.sock"));
        Assert.That(none.code, Is.EqualTo(1));
    }

    [Test]
    public void Health_ExitsOne_WhenTheServerThreadIsHeld()
    {
        StartListener();
        var gate = Gate();
        var held = new ManualResetEventSlim();
        server.Enqueue(() => { held.Set(); gate.Wait(); });
        Assert.That(held.Wait(Wait), Is.True);
        var timings = new ControlClientTimings(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(25),
            TimeSpan.FromMilliseconds(500));
        var (code, _, stderr) = Run(["--health"], timings);
        Assert.That(code, Is.EqualTo(1));
        Assert.That(stderr, Is.Not.Empty);
    }

    [Test]
    public void Handles_OnlyCtlAndHealth()
    {
        Assert.That(ControlClient.Handles(["--ctl"]), Is.True);
        Assert.That(ControlClient.Handles(["--health"]), Is.True);
        Assert.That(ControlClient.Handles([]), Is.False);
        Assert.That(ControlClient.Handles(["x"]), Is.False);
    }
}
