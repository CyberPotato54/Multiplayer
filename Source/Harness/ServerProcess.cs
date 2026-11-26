using System.Globalization;
using System.Threading.Channels;

namespace Multiplayer.Harness;

public sealed record ServerLine(DateTime Utc, bool IsError, string Text);

/// The standalone server as a child process with its stdin held open (G21).
public sealed class ServerProcess : IDisposable
{
    private readonly Channel<ServerLine> channel = Channel.CreateBounded<ServerLine>(
        new BoundedChannelOptions(10000) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private readonly StreamWriter log;
    private readonly object logGate = new();
    private bool disposed;

    private ServerProcess(IChildProcess child, StreamWriter log)
    {
        Child = child;
        this.log = log;
    }

    public IChildProcess Child { get; }

    public static ServerProcess Start(IProcessRunner runner, string exe, string dataDir, string logPath, PidFile pids)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(logPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var writer = new StreamWriter(new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            { AutoFlush = true };

        var env = new Dictionary<string, string> { ["MP_SERVER_DATA"] = dataDir, ["MP_REQUIRE_SETTINGS"] = "1" };
        IChildProcess child;
        try { child = runner.Start(exe, Array.Empty<string>(), env, null); }
        catch
        {
            writer.Dispose();
            throw;
        }

        var server = new ServerProcess(child, writer);
        child.OutputLine += server.OnLine;
        pids.Add("server", child);
        return server;
    }

    private void OnLine(string text, bool isError)
    {
        WriteLog(isError ? "ERR " + text : text);
        if (Volatile.Read(ref disposed)) return;
        // A full channel blocks this reader thread until the control thread drains (FullMode Wait).
        channel.Writer.WriteAsync(new ServerLine(DateTime.UtcNow, isError, text)).AsTask().GetAwaiter().GetResult();
    }

    private void WriteLog(string text)
    {
        var line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text;
        lock (logGate)
        {
            if (!disposed) log.WriteLine(line);
        }
    }

    public void Send(string command)
    {
        WriteLog("> " + command);
        Child.WriteLine(command);
    }

    /// Never blocks.
    public IReadOnlyList<ServerLine> Drain()
    {
        var lines = new List<ServerLine>();
        while (channel.Reader.TryRead(out var line)) lines.Add(line);
        return lines;
    }

    /// Sends "stop", then sleeps step by step until the server exited or grace passed on the clock, else kills it.
    /// True when it exited by itself.
    public bool Stop(IClock clock, TimeSpan grace, TimeSpan step)
    {
        try { Send("stop"); }
        catch (IOException) { }
        catch (InvalidOperationException) { }

        var deadline = clock.UtcNow + grace;
        while (!Child.HasExited && clock.UtcNow < deadline) clock.Sleep(step);
        if (Child.HasExited) return true;
        Child.Kill();
        return false;
    }

    public void Dispose()
    {
        lock (logGate)
        {
            if (disposed) return;
            Volatile.Write(ref disposed, true);
            log.Dispose();
        }

        channel.Writer.TryComplete();
        Child.Dispose();
    }
}
