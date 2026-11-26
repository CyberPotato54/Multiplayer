using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;
using Multiplayer.Server.Ops;

namespace Tests;

// The Unix mode calls below run only on Linux: SetUp ignores every test elsewhere.
[SupportedOSPlatform("linux")]
[TestFixture]
[NonParallelizable]
public class ControlListenerTest
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private sealed class EchoCommand : ChatCommand
    {
        public int Runs;

        public override void Execute(ChatCommandContext context)
        {
            Interlocked.Increment(ref Runs);
            context.Source.SendRawMsg(string.Join(" ", context.RawArgs));
        }
    }

    private sealed class BoomCommand : ChatCommand
    {
        public override void Execute(ChatCommandContext context) =>
            throw new InvalidOperationException("SECRET-MESSAGE");
    }

    private sealed class RefuseCommand : ChatCommand
    {
        public override void Execute(ChatCommandContext context) => CommandReply.Fail(context, "nope");
    }

    private sealed class ManyCommand : ChatCommand
    {
        public override void Execute(ChatCommandContext context)
        {
            for (var i = 0; i < 300; i++) context.Source.SendRawMsg($"line {i}");
        }
    }

    private sealed class HangCommand(ManualResetEventSlim gate) : ChatCommand
    {
        public override void Execute(ChatCommandContext context) => gate.Wait();
    }

    private LogCapture info = null!;
    private LogCapture errors = null!;
    private MultiplayerServer server = null!;
    private EchoCommand echo = null!;
    private RunningServer? running;
    private string dir = null!;
    private string socket = null!;
    private OpsLog log = null!;
    private ControlListener listener = null!;
    private CancellationTokenSource cts = null!;
    private Thread? thread;
    private readonly List<ManualResetEventSlim> gates = [];
    private readonly List<(ControlListener, CancellationTokenSource, Thread)> extra = [];

    private static readonly ControlTimings Short = new(TimeSpan.FromMilliseconds(300),
        TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(20));

    private ManualResetEventSlim Gate()
    {
        var g = new ManualResetEventSlim();
        gates.Add(g);
        return g;
    }

    [SetUp]
    public void SetUp()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("The control channel does not run on Windows.");
        info = new LogCapture();
        errors = new LogCapture();
        ServerLog.info = info.Add;
        ServerLog.error = errors.Add;
        gates.Clear();
        extra.Clear();
        server = TestServers.Standalone();
        echo = new EchoCommand();
        server.RegisterChatCommand(new[] { "echo" }, echo);
        server.RegisterChatCommand(new[] { "boom" }, new BoomCommand());
        server.RegisterChatCommand(new[] { "refuse" }, new RefuseCommand());
        server.RegisterChatCommand(new[] { "many" }, new ManyCommand());
        server.RegisterChatCommand(new[] { "hang" }, new HangCommand(Gate()));
        running = new RunningServer(server);
        dir = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        socket = Path.Combine(dir, "run", "ctl.sock");
        log = new OpsLog();
        cts = new CancellationTokenSource();
    }

    /// <summary>Starts the standard listener on the standard path; tests that probe Prepare do not call it.</summary>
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
        foreach (var (l, c, t) in extra)
        {
            c.Cancel();
            l.Stop();
            t.Join(TimeSpan.FromSeconds(2));
            c.Dispose();
        }

        running?.Dispose();
        running = null;
        cts.Dispose();
        foreach (var g in gates) g.Dispose();
        try { Directory.Delete(dir, true); } catch (IOException) { }
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
        listener = null!;
        thread = null;
    }

    private List<string> Ask(string line) =>
        ControlSocket.Request(socket, Encoding.UTF8.GetBytes(line), Wait);

    [Test]
    public void Ping_AnswersPongAndOk()
    {
        StartListener();
        var reply = ControlSocket.Request(socket, "@ping\n"u8.ToArray(), TimeSpan.FromSeconds(5));
        Assert.That(reply, Is.EqualTo(new[] { $"| pong state=running tick={server.gameTimer} players=0", "OK" }));
    }

    [Test]
    public void HeldServerThread_ReturnsErrBusy_AndTheCommandNeverRuns()
    {
        StartListener();
        var gate = Gate();
        var held = new ManualResetEventSlim();
        server.Enqueue(() => { held.Set(); gate.Wait(); });
        Assert.That(held.Wait(TimeSpan.FromSeconds(5)), Is.True);
        var reply = ControlSocket.Request(socket, "echo x\n"u8.ToArray(), TimeSpan.FromSeconds(5));
        gate.Set();
        // The queue runs in order: once the marker ran, the withdrawn request's action ran too, and skipped.
        var marker = new ManualResetEventSlim();
        server.Enqueue(marker.Set);
        Assert.That(marker.Wait(TimeSpan.FromSeconds(5)), Is.True);
        Assert.That(reply.Last(), Is.EqualTo("ERR busy the server thread did not take the request within 10 seconds"));
        Assert.That(echo.Runs, Is.Zero);
        Assert.That(info.Snapshot(), Does.Contain("Control request refused: busy."));
    }

    [Test]
    public void RegisteredCommand_ReturnsItsLinesAndOk()
    {
        StartListener();
        Assert.That(Ask("echo hello world\n"), Is.EqualTo(new[] { "| hello world", "OK" }));
    }

    [Test]
    public void UnknownCommand_ReturnsErrUnknownCommand()
    {
        StartListener();
        Assert.That(Ask("nosuch\n").Last(), Is.EqualTo("ERR unknown-command the first word is no registered command"));
        Assert.That(info.Snapshot(), Does.Contain("Control request refused: unknown-command."));
    }

    [Test]
    public void UnclosedQuote_ReturnsErrBadSyntax_AndRunsNothing()
    {
        StartListener();
        Assert.That(Ask("echo \"a\n").Last(), Is.EqualTo("ERR bad-syntax Invalid command arguments: missing closing quote."));
        Assert.That(echo.Runs, Is.Zero);
        Assert.That(info.Snapshot(), Does.Contain("Control request refused: bad-syntax."));
    }

    [Test]
    public void EmptyLine_ReturnsErrEmpty()
    {
        StartListener();
        Assert.That(Ask("   \n"), Is.EqualTo(new[] { "ERR empty the line holds no command" }));
    }

    [Test]
    public void LongLine_ReturnsErrTooLong()
    {
        StartListener();
        var reply = Ask(new string('a', 5000) + "\n");
        Assert.That(reply, Is.EqualTo(new[] { "ERR too-long the request is longer than 4096 bytes" }));
    }

    [Test]
    public void InvalidUtf8_ReturnsErrBadEncoding()
    {
        StartListener();
        var reply = ControlSocket.Request(socket, [0xFF, 0xFE, 0x0A], Wait);
        Assert.That(reply, Is.EqualTo(new[] { "ERR bad-encoding the request is not valid UTF-8" }));
    }

    [Test]
    public void SilentClient_IsDropped_AndTheNextClientIsServed()
    {
        StartListener();
        using var silent = ControlSocket.Open(socket);
        silent.ReceiveTimeout = 5000;
        Assert.That(ControlSocket.Request(socket, "@ping\n"u8.ToArray(), Wait).Last(), Is.EqualTo("OK"));
        Assert.That(ControlSocket.ReadAll(silent), Is.EqualTo(new[] { "ERR empty the line holds no command" }));
        Assert.That(info.Snapshot(), Does.Contain("Control request refused: empty."));
    }

    [Test]
    public void FailingCommand_ReturnsErrFailed()
    {
        StartListener();
        Assert.That(Ask("refuse\n"), Is.EqualTo(new[] { "| nope", "ERR failed the command refused the request" }));
    }

    [Test]
    public void ThrowingCommand_ReturnsErrException_LogsL305WithoutTheMessage_AndTheNextRequestWorks()
    {
        StartListener();
        var reply = Ask("boom\n");
        Assert.That(reply, Is.EqualTo(new[] { "ERR exception InvalidOperationException" }));
        Assert.That(reply.Any(l => l.Contains("SECRET-MESSAGE")), Is.False);
        var failures = errors.Snapshot().Where(l => l.StartsWith("Control command boom failed: ")).ToList();
        Assert.That(failures, Has.Count.EqualTo(1));
        Assert.That(failures[0], Does.StartWith("Control command boom failed: InvalidOperationException."));
        Assert.That(errors.Snapshot().Concat(info.Snapshot()).Any(l => l.Contains("SECRET-MESSAGE")), Is.False);
        Assert.That(Ask("@ping\n").Last(), Is.EqualTo("OK"));
    }

    [Test]
    public void CommandThatDoesNotReturn_ReturnsErrTimeout()
    {
        StartListener();
        Assert.That(Ask("hang\n").Last(), Is.EqualTo("ERR timeout the command did not return within 10 seconds"));
    }

    [Test]
    public void LongReply_IsCut()
    {
        StartListener();
        var reply = Ask("many\n");
        Assert.That(reply, Has.Count.EqualTo(257));
        Assert.That(reply[255], Is.EqualTo("| (output truncated)"));
        Assert.That(reply[256], Is.EqualTo("OK"));
        Assert.That(reply[0], Is.EqualTo("| line 0"));
    }

    [Test]
    public void Replies_NeverReachTheServerLog()
    {
        StartListener();
        Assert.That(Ask("echo MARKER-42\n"), Is.EqualTo(new[] { "| MARKER-42", "OK" }));
        var logged = info.Snapshot().Concat(errors.Snapshot()).ToList();
        Assert.That(logged, Is.Not.Empty);
        Assert.That(logged.Any(l => l.Contains("MARKER-42")), Is.False);
    }

    [Test]
    public void AcceptFault_LogsL326_RebindsAndServes()
    {
        listener = new ControlListener(server, socket, log, Short);
        var thrown = 0;
        listener.BeforeAccept = () =>
        {
            if (Interlocked.Increment(ref thrown) == 1) throw new IOException("SECRET");
        };
        Assert.That(listener.Prepare(), Is.True);
        thread = OpsThread.Start("control", listener.Step, cts.Token, log, _ => TimeSpan.FromMilliseconds(50));
        Assert.That(info.WaitFor("Control channel listening on ", Wait), Is.True);
        using (ControlSocket.Open(socket))
        {
            Assert.That(info.WaitFor("Control channel listening on ", Wait, count: 2), Is.True);
        }

        Assert.That(Ask("@ping\n").Last(), Is.EqualTo("OK"));
        Assert.That(errors.Snapshot().Any(l => l.StartsWith("Operations fault in control: IOException.")), Is.True);
        Assert.That(errors.Snapshot().Any(l => l.Contains("SECRET")), Is.False);
    }

    [Test]
    public void StopWhileRequestPending_RepliesStopping()
    {
        var stopDir = Path.Combine(dir, "stop");
        var path = Path.Combine(stopDir, "ctl.sock");
        var own = new ControlListener(server, path, log, ControlTimings.Default);
        var ownCts = new CancellationTokenSource();
        Assert.That(own.Prepare(), Is.True);
        var ownThread = OpsThread.Start("control", own.Step, ownCts.Token, log, _ => TimeSpan.FromMilliseconds(50));
        extra.Add((own, ownCts, ownThread));
        Assert.That(info.WaitFor("Control channel listening on " + path, Wait), Is.True);

        var gate = Gate();
        var held = new ManualResetEventSlim();
        server.Enqueue(() => { held.Set(); gate.Wait(); });
        Assert.That(held.Wait(Wait), Is.True);

        var enqueued = new ManualResetEventSlim();
        own.AfterEnqueue = enqueued.Set;
        var task = Task.Run(() => ControlSocket.Request(path, "echo x\n"u8.ToArray(), Wait));
        Assert.That(enqueued.Wait(Wait), Is.True);
        ownCts.Cancel();
        own.Stop();
        // The 10 s Take of the defaults is the bound the stop must beat; 5 s leaves the margin.
        Assert.That(task.Wait(Wait), Is.True);
        Assert.That(task.Result.Last(), Is.EqualTo("ERR stopping the server is stopping"));

        gate.Set();
        var marker = new ManualResetEventSlim();
        server.Enqueue(marker.Set);
        Assert.That(marker.Wait(Wait), Is.True);
        Assert.That(echo.Runs, Is.Zero);
    }

    [Test]
    public void ResolvePath_Null_GivesTheDefault() =>
        Assert.That(ControlListener.ResolvePath("/data", null), Is.EqualTo(Path.Combine("/data", "run", "ctl.sock")));

    [Test]
    public void ResolvePath_EmptyAndWhitespace_GiveTheDefault()
    {
        var expected = Path.Combine("/data", "run", "ctl.sock");
        Assert.That(ControlListener.ResolvePath("/data", ""), Is.EqualTo(expected));
        Assert.That(ControlListener.ResolvePath("/data", "  "), Is.EqualTo(expected));
    }

    [Test]
    public void ResolvePath_Absolute_StaysAsItIs() =>
        Assert.That(ControlListener.ResolvePath("/data", "/tmp/x/ctl.sock"), Is.EqualTo("/tmp/x/ctl.sock"));

    [Test]
    public void ResolvePath_Relative_IsUnderTheDataDir() =>
        Assert.That(ControlListener.ResolvePath("/data", "sock/c.sock"), Is.EqualTo(Path.Combine("/data", "sock/c.sock")));

    [Test]
    public void CreatedDirectoryIs700_AndSocketIs600()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        StartListener();
        Assert.That(File.GetUnixFileMode(Path.GetDirectoryName(socket)!),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        Assert.That(File.GetUnixFileMode(socket), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void OpenDirectory_IsRefused_AndKeepsItsMode()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        var open = Path.Combine(dir, "open");
        Directory.CreateDirectory(open);
        const UnixFileMode mode755 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                     UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                     UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        File.SetUnixFileMode(open, mode755);
        var l = new ControlListener(server, Path.Combine(open, "ctl.sock"), log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(),
            Does.Contain($"Control channel not started: the directory {open} is open to other users."));
        Assert.That(File.GetUnixFileMode(open), Is.EqualTo(mode755));
    }

    [Test]
    public void DirectoryWithAnotherFile_IsRefused_AndTheFileStays()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        var held = Path.Combine(dir, "held");
        Directory.CreateDirectory(held);
        File.SetUnixFileMode(held, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(held, "settings.toml"), "x");
        var l = new ControlListener(server, Path.Combine(held, "ctl.sock"), log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain($"Control channel not started: the directory {held} holds other files."));
        Assert.That(File.Exists(Path.Combine(held, "settings.toml")), Is.True);
    }

    [Test]
    public void StaleEntryAlone_IsReplaced()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        var own = Path.Combine(dir, "run");
        Directory.CreateDirectory(own);
        File.SetUnixFileMode(own, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(socket, "stale");
        StartListener();
        Assert.That(Ask("@ping\n").Last(), Is.EqualTo("OK"));
    }

    [Test]
    public void SecondListenerOnALiveSocket_IsRefused()
    {
        StartListener();
        var second = new ControlListener(server, socket, log, Short);
        Assert.That(second.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain($"Control channel not started: another server answers on {socket}."));
        Assert.That(Ask("@ping\n").Last(), Is.EqualTo("OK"));
    }

    [Test]
    public void PathOver100Bytes_IsRefused()
    {
        var path = "/tmp/" + new string('p', 101 - "/tmp/".Length - "/c.sock".Length) + "/c.sock";
        Assert.That(Encoding.UTF8.GetByteCount(path), Is.EqualTo(101));
        var l = new ControlListener(server, path, log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain("Control channel not started: the socket path is longer than 100 bytes."));
    }

    [Test]
    public void Stop_DeletesTheSocketFile()
    {
        StartListener();
        Assert.That(File.Exists(socket), Is.True);
        cts.Cancel();
        listener.Stop();
        thread!.Join(TimeSpan.FromSeconds(2));
        Assert.That(File.Exists(socket), Is.False);
    }

    private string OwnDir()
    {
        var own = Path.Combine(dir, "run");
        Directory.CreateDirectory(own);
        File.SetUnixFileMode(own, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return own;
    }

    [Test]
    public void SymlinkAtTheSocketPath_IsRefused_AndItsTargetStays()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Symlinks.");
        var own = OwnDir();
        var target = Path.Combine(dir, "precious.txt");
        File.WriteAllText(target, "x");
        File.CreateSymbolicLink(socket, target);
        var l = new ControlListener(server, socket, log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain($"Control channel not started: {socket} is a symbolic link."));
        Assert.That(File.Exists(target), Is.True);
        Assert.That(new FileInfo(socket).LinkTarget, Is.EqualTo(target));
        Assert.That(own, Is.Not.Null);
    }

    [Test]
    public void SymlinkAsTheDirectory_IsRefused()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Symlinks.");
        var real = Path.Combine(dir, "real");
        Directory.CreateDirectory(real);
        File.SetUnixFileMode(real, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var link = Path.Combine(dir, "link");
        Directory.CreateSymbolicLink(link, real);
        var l = new ControlListener(server, Path.Combine(link, "ctl.sock"), log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain($"Control channel not started: the directory {link} is a symbolic link."));
    }

    [Test]
    public void ProbeFaultOtherThanRefused_KeepsTheEntry_AndRefuses()
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root") Assert.Ignore("Needs a non-root Linux user.");
        OwnDir();
        File.WriteAllText(socket, "x");
        File.SetUnixFileMode(socket, UnixFileMode.None);
        var l = new ControlListener(server, socket, log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(File.Exists(socket), Is.True);
        Assert.That(errors.Snapshot(),
            Does.Contain($"Control channel not started: the entry {socket} could not be probed and stays in place."));
    }

    [Test]
    public void FileAppearingInTheNewDirectory_IsRefused_AndStays()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        var made = Path.GetDirectoryName(socket)!;
        var intruder = Path.Combine(made, "intruder.txt");
        var l = new ControlListener(server, socket, log, Short) { AfterCreateDirectory = () => File.WriteAllText(intruder, "x") };
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain($"Control channel not started: the directory {made} holds other files."));
        Assert.That(File.Exists(intruder), Is.True);
    }

    [Test]
    public void DirectoryOpenedUpAfterItsCreation_IsRefused()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Unix file modes.");
        var made = Path.GetDirectoryName(socket)!;
        var l = new ControlListener(server, socket, log, Short)
        {
            AfterCreateDirectory = () => File.SetUnixFileMode(made, UnixFileMode.UserRead | UnixFileMode.UserWrite |
                UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute)
        };
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot(), Does.Contain($"Control channel not started: the directory {made} is open to other users."));
    }

    [Test]
    public void RebindAfterAnAcceptFault_WithAnIoFaultInThePathChecks_LogsTheRefusal()
    {
        if (!OperatingSystem.IsLinux() || Environment.UserName == "root") Assert.Ignore("Needs a non-root Linux user.");
        listener = new ControlListener(server, socket, log, Short);
        var runDir = Path.GetDirectoryName(socket)!;
        var thrown = 0;
        listener.BeforeAccept = () =>
        {
            if (Interlocked.Increment(ref thrown) != 1) return;
            File.SetUnixFileMode(runDir, UnixFileMode.None);
            throw new IOException("SECRET");
        };
        Assert.That(listener.Prepare(), Is.True);
        thread = OpsThread.Start("control", listener.Step, cts.Token, log, _ => TimeSpan.FromMilliseconds(50));
        Assert.That(info.WaitFor("Control channel listening on ", Wait), Is.True);
        try
        {
            using (ControlSocket.Open(socket))
            {
                Assert.That(errors.WaitFor($"Control channel not started: UnauthorizedAccessException while preparing {socket}.",
                    Wait), Is.True);
            }

            Assert.That(errors.Snapshot().Any(l => l.Contains("SECRET")), Is.False);
        }
        finally
        {
            File.SetUnixFileMode(runDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Test]
    public void PrepareIoFault_LogsTheRefusal_InsteadOfThrowing()
    {
        var blocker = Path.Combine(dir, "blocker");
        File.WriteAllText(blocker, "x");
        var l = new ControlListener(server, Path.Combine(blocker, "sub", "ctl.sock"), log, Short);
        Assert.That(l.Prepare(), Is.False);
        Assert.That(errors.Snapshot().Any(l => l.StartsWith("Control channel not started: ") &&
                                               l.Contains(" while preparing ")), Is.True);
    }
}

/// <summary>Pins the Windows refusal of ruling A44. CI runs on Linux only, so this runs on a Windows machine.</summary>
[TestFixture]
[NonParallelizable]
public class ControlListenerWindowsTest
{
    [Test]
    public void Prepare_OnWindows_RefusesWithItsText()
    {
        if (!OperatingSystem.IsWindows()) Assert.Ignore("Windows only.");
        var errors = new LogCapture();
        ServerLog.error = errors.Add;
        try
        {
            var server = TestServers.Standalone();
            var path = Path.Combine(Path.GetTempPath(), $"mp-ops-{Guid.NewGuid():N}", "ctl.sock");
            var l = new ControlListener(server, path, new OpsLog());
            Assert.That(l.Prepare(), Is.False);
            Assert.That(errors.Snapshot(), Is.EqualTo(new[]
            {
                "Control channel not started: the control channel does not run on Windows."
            }));
            Assert.That(Directory.Exists(Path.GetDirectoryName(path)), Is.False);
        }
        finally
        {
            ServerLog.error = null;
            MultiplayerServer.instance = null;
        }
    }
}
