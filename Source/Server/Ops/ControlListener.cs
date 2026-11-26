using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Multiplayer.Server.Ops;

public sealed record ControlTimings(TimeSpan Read, TimeSpan Take, TimeSpan Run, TimeSpan Poll)
{
    public static readonly ControlTimings Default = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(100));
}

/// <summary>The chat source of a control channel request: private, named "control", records failures.</summary>
public sealed class ControlSource : IChatSource, IPrivateChatSource, INamedChatSource, ICommandFailureSink
{
    private readonly List<string> lines = [];
    private int bytes;

    public string SourceName => "control";
    public IReadOnlyList<string> Lines => lines;
    public bool Truncated { get; private set; }
    public bool Failed { get; private set; }

    public void SendMsg(string msg) => Append(msg);
    public void SendRawMsg(string msg) => Append(msg);
    public void MarkFailed() => Failed = true;

    private void Append(string text)
    {
        foreach (var line in (text ?? "").Split('\n'))
        {
            var size = Encoding.UTF8.GetByteCount(line) + 3;
            // One reply line is kept for the truncation marker.
            if (Truncated || lines.Count >= ControlListener.MaxReplyLines - 1 ||
                bytes + size > ControlListener.MaxReplyBytes)
            {
                Truncated = true;
                return;
            }

            lines.Add(line);
            bytes += size;
        }
    }
}

/// <summary>The control channel: one Unix domain socket, one request per connection, served on its own thread.</summary>
public sealed class ControlListener
{
    public const string EnvVar = "MP_CTL_SOCKET";
    public const int MaxPathBytes = 100, MaxLineBytes = 4096, MaxReplyLines = 256, MaxReplyBytes = 65536, Backlog = 4;

    private const UnixFileMode GroupOrOther = UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                                              UnixFileMode.GroupExecute | UnixFileMode.OtherRead |
                                              UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private readonly MultiplayerServer server;
    private readonly OpsLog log;
    private readonly ControlTimings timings;
    private readonly object sync = new();
    private readonly HashSet<string> logged = [];
    private Socket? listening;
    private bool stopped;
    private bool boundFile;
    private bool bindFaultLogged;
    private bool probeFault;

    public ControlListener(MultiplayerServer server, string socketPath, OpsLog log, ControlTimings? timings = null)
    {
        this.server = server;
        SocketPath = socketPath;
        this.log = log;
        this.timings = timings ?? ControlTimings.Default;
    }

    public string SocketPath { get; }
    public Action? BeforeAccept { get; set; }
    public Action? AfterEnqueue { get; set; }

    /// <summary>Test seam: runs right after the socket directory was created by this listener.</summary>
    public Action? AfterCreateDirectory { get; set; }

    public static string ResolvePath(string dataDir, string? env) =>
        string.IsNullOrWhiteSpace(env) ? Path.Combine(dataDir, "run", "ctl.sock") : Path.Combine(dataDir, env);

    /// <summary>Applies the path and directory rules and removes a stale entry. Logs L303 and returns false on refusal.</summary>
    public bool Prepare()
    {
        lock (sync) return Guarded();
    }

    /// <summary>CheckPath with I/O faults turned into a refusal, so the operator reads L303 and not a module fault.</summary>
    private bool Guarded()
    {
        try
        {
            return CheckPath();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SocketException
                                      or NotSupportedException or ArgumentException)
        {
            return Refuse($"{e.GetType().Name} while preparing {SocketPath}");
        }
    }

    public void Step(CancellationToken stop)
    {
        Socket? listen = null;
        lock (sync)
        {
            if (!stopped && !stop.IsCancellationRequested)
            {
                if (listening == null) Bind();
                listen = listening;
            }
        }

        if (listen == null)
        {
            // Stopped: wait instead of spinning until the thread's token is cancelled.
            stop.WaitHandle.WaitOne(timings.Poll);
            return;
        }

        if (!listen.Poll((int)Math.Min(int.MaxValue, timings.Poll.Ticks / 10), SelectMode.SelectRead)) return;

        Socket conn;
        try
        {
            BeforeAccept?.Invoke();
            conn = listen.Accept();
        }
        catch
        {
            lock (sync) CloseListening();
            throw;
        }

        Serve(conn, stop);
    }

    public void Stop()
    {
        lock (sync)
        {
            stopped = true;
            CloseListening();
        }
    }

    // ---- path rules ----

    private bool Refuse(string cause)
    {
        if (logged.Add(cause))
            ServerLog.Error($"Control channel not started: {cause}.");
        return false;
    }

    private bool CheckPath()
    {
        // Ruling A44: on Windows the directory and socket would carry default ACLs, so the channel stays off.
        if (OperatingSystem.IsWindows())
            return Refuse("the control channel does not run on Windows");

        if (Encoding.UTF8.GetByteCount(SocketPath) > MaxPathBytes)
            return Refuse("the socket path is longer than 100 bytes");

        var dir = Path.GetDirectoryName(SocketPath);
        if (string.IsNullOrEmpty(dir)) dir = ".";
        var name = Path.GetFileName(SocketPath);

        if (new DirectoryInfo(dir).LinkTarget != null)
            return Refuse($"the directory {dir} is a symbolic link");

        if (!Directory.Exists(dir))
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(dir, owner);
            AfterCreateDirectory?.Invoke();
        }

        // The checks also run on a directory this call just created: another process may have made it first, or
        // put something into it, between the existence check and here.
        if (new DirectoryInfo(dir).LinkTarget != null)
            return Refuse($"the directory {dir} is a symbolic link");
        if ((File.GetUnixFileMode(dir) & GroupOrOther) != 0)
            return Refuse($"the directory {dir} is open to other users");
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
            if (Path.GetFileName(entry) != name)
                return Refuse($"the directory {dir} holds other files");

        if (new FileInfo(SocketPath).LinkTarget != null)
            return Refuse($"{SocketPath} is a symbolic link");

        if (File.Exists(SocketPath) || Directory.Exists(SocketPath))
        {
            if (Answers())
                return Refuse(probeFault
                    ? $"the entry {SocketPath} could not be probed and stays in place"
                    : $"another server answers on {SocketPath}");
            File.Delete(SocketPath);
        }

        return true;
    }

    private bool Answers()
    {
        probeFault = false;
        using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            probe.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath), cts.Token).AsTask().GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused)
        {
            // Only a refused connection means that nothing listens. Any other fault leaves the entry in place.
            return false;
        }
        catch (SocketException)
        {
            probeFault = true;
            return true;
        }
    }

    private void Bind()
    {
        if (!Guarded())
            throw new IOException("The control channel path was refused.");

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(SocketPath));
            boundFile = true;
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(SocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            socket.Listen(Backlog);
        }
        catch (Exception e)
        {
            try { socket.Dispose(); } catch { /* the original fault matters */ }
            DeleteOwnFile();
            if (!bindFaultLogged)
            {
                bindFaultLogged = true;
                ServerLog.Error($"Control channel not started: {e.GetType().Name} while binding {SocketPath}.");
            }

            throw;
        }

        listening = socket;
        ServerLog.Log($"Control channel listening on {SocketPath}.");
    }

    private void CloseListening()
    {
        var socket = listening;
        listening = null;
        try { socket?.Dispose(); } catch { /* closing must not throw */ }
        DeleteOwnFile();
    }

    private void DeleteOwnFile()
    {
        if (!boundFile) return;
        boundFile = false;
        try
        {
            if (File.Exists(SocketPath)) File.Delete(SocketPath);
        }
        catch
        {
            // A file that cannot be removed is found by the next start's stale probe.
        }
    }

    // ---- serving ----

    private sealed class Request
    {
        // 0 pending, 1 running, 2 withdrawn. The action runs only after pending -> running; the listener withdraws
        // only from pending. So a command never runs after its caller was told busy.
        public int State;
        public readonly ManualResetEventSlim Started = new(), Done = new();
        public string? Refusal;        // "bad-syntax", "unknown-command" or "exception"
        public string? RefusalText;    // the tokenizer's message or the exception type
        public readonly List<string> Lines = [];
        public bool Truncated;
        public bool Failed;
    }

    private void Serve(Socket conn, CancellationToken stop)
    {
        try
        {
            using (conn)
            {
                conn.SendTimeout = (int)timings.Read.TotalMilliseconds;
                if (!Read(conn, out var line, out var refusal)) return;

                var lines = new List<string>();
                var final = refusal != null ? Refused(refusal) : Dispatch(line!, stop, lines);
                Write(conn, lines, final);
                Drain(conn);
            }
        }
        catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException)
        {
            // The client went away or the socket closed: this connection is over.
        }
        catch (Exception e)
        {
            log.Fault("control", e);
        }
    }

    private static string RefusalLine(string code) => code switch
    {
        "empty" => "ERR empty the line holds no command",
        "too-long" => "ERR too-long the request is longer than 4096 bytes",
        "bad-encoding" => "ERR bad-encoding the request is not valid UTF-8",
        "unknown-command" => "ERR unknown-command the first word is no registered command",
        "busy" => "ERR busy the server thread did not take the request within 10 seconds",
        "stopping" => "ERR stopping the server is stopping",
        _ => "ERR " + code
    };

    /// <summary>Logs L304 and gives the final line of a request that did not run.</summary>
    private static string Refused(string code)
    {
        ServerLog.Log($"Control request refused: {code}.");
        return RefusalLine(code);
    }

    /// <summary>False when the client closed without sending a byte: nothing to answer.</summary>
    private bool Read(Socket conn, out string? line, out string? refusal)
    {
        line = null;
        refusal = null;
        var clock = Stopwatch.StartNew();
        var data = new List<byte>();
        var buffer = new byte[8192];
        var lf = -1;
        while (lf < 0)
        {
            var left = timings.Read - clock.Elapsed;
            if (left <= TimeSpan.Zero ||
                !conn.Poll((int)Math.Min(int.MaxValue, left.Ticks / 10), SelectMode.SelectRead))
            {
                refusal = "empty";
                return true;
            }

            var n = conn.Receive(buffer);
            if (n == 0)
            {
                if (data.Count == 0) return false;
                break;
            }

            data.AddRange(new ArraySegment<byte>(buffer, 0, n));
            lf = data.IndexOf((byte)'\n');
            if (lf >= MaxLineBytes || (lf < 0 && data.Count >= MaxLineBytes))
            {
                refusal = "too-long";
                return true;
            }
        }

        var end = lf >= 0 ? lf : data.Count;
        if (end > 0 && data[end - 1] == '\r') end--;
        try
        {
            line = new UTF8Encoding(false, true).GetString(data.GetRange(0, end).ToArray());
        }
        catch (DecoderFallbackException)
        {
            refusal = "bad-encoding";
            return true;
        }

        if (string.IsNullOrWhiteSpace(line)) refusal = "empty";
        return true;
    }

    private string Dispatch(string line, CancellationToken stop, List<string> replyLines)
    {
        line = line.Trim();
        if (line.StartsWith('@') && line != "@ping")
            return Refused("unknown-command");
        if (!server.running)
            return Refused("stopping");

        var request = new Request();
        server.Enqueue(() => RunRequest(request, line));
        AfterEnqueue?.Invoke();

        var which = WaitHandle.WaitAny([request.Started.WaitHandle, stop.WaitHandle], timings.Take);
        if (which != 0 && Interlocked.CompareExchange(ref request.State, 2, 0) == 0)
            return Refused(which == 1 ? "stopping" : "busy");

        if (!request.Done.Wait(timings.Run))
            return "ERR timeout the command did not return within 10 seconds";

        replyLines.AddRange(request.Lines);
        switch (request.Refusal)
        {
            case "exception":
                return "ERR exception " + request.RefusalText;
            case "bad-syntax":
                ServerLog.Log("Control request refused: bad-syntax.");
                return "ERR bad-syntax " + request.RefusalText;
            case { } code:
                return Refused(code);
        }

        if (request.Truncated) replyLines.Add("(output truncated)");
        return request.Failed ? "ERR failed the command refused the request" : "OK";
    }

    /// <summary>Runs on the server thread. Never throws.</summary>
    private void RunRequest(Request request, string line)
    {
        if (Interlocked.CompareExchange(ref request.State, 1, 0) != 0) return;
        request.Started.Set();
        try
        {
            if (line == "@ping")
            {
                var state = server.BootstrapMode ? "bootstrap" : "running";
                request.Lines.Add($"pong state={state} tick={server.gameTimer} players={server.PlayingPlayers.Count()}");
                return;
            }

            if (!CommandTokenizer.TryTokenize(line, out var parts, out var error))
            {
                request.Refusal = "bad-syntax";
                request.RefusalText = error ?? "Invalid command arguments.";
                return;
            }

            if (parts.Length == 0 || !server.chatCmdManager.TryGetCommandInfo(parts[0], out _))
            {
                request.Refusal = "unknown-command";
                return;
            }

            var source = new ControlSource();
            try
            {
                server.HandleChatCommand(source, line);
            }
            catch (Exception e)
            {
                // Type names and frames only: the message may hold what the caller typed.
                ServerLog.Error($"Control command {parts[0]} failed: {OpsLog.Describe(e)}");
                request.Refusal = "exception";
                request.RefusalText = e.GetType().Name;
                return;
            }

            request.Lines.AddRange(source.Lines);
            request.Truncated = source.Truncated;
            request.Failed = source.Failed;
        }
        catch (Exception e)
        {
            request.Refusal = "exception";
            request.RefusalText = e.GetType().Name;
            log.Fault("control", e);
        }
        finally
        {
            request.Done.Set();
        }
    }

    private static void Write(Socket conn, List<string> lines, string final)
    {
        var sb = new StringBuilder();
        foreach (var l in lines) sb.Append("| ").Append(l).Append('\n');
        sb.Append(final).Append('\n');
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var sent = 0;
        while (sent < bytes.Length)
            sent += conn.Send(bytes, sent, bytes.Length - sent, SocketFlags.None);
    }

    private static void Drain(Socket conn)
    {
        var buffer = new byte[8192];
        var left = MaxReplyBytes;
        try
        {
            while (left > 0 && conn.Available > 0)
            {
                var n = conn.Receive(buffer);
                if (n <= 0) break;
                left -= n;
            }
        }
        catch
        {
            // Best effort: unread request bytes must not turn the close into a reset.
        }
    }
}
