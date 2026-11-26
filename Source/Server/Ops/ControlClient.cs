using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace Multiplayer.Server.Ops;

public sealed record ControlClientTimings(TimeSpan Connect, TimeSpan Total, TimeSpan Health)
{
    public static readonly ControlClientTimings Default = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(25),
        TimeSpan.FromSeconds(5));
}

/// <summary>The server binary as its own control client: <c>--ctl &lt;words&gt;</c> and <c>--health</c>.</summary>
public static class ControlClient
{
    public const int ExitOk = 0, ExitErr = 1, ExitUnreachable = 2, ExitUsage = 64;

    private const string Usage = "usage: dotnet Server.dll --ctl <command words...> | --health";

    public static bool Handles(string[] args) => args.Length > 0 && (args[0] == "--ctl" || args[0] == "--health");

    public static int Run(string[] args, string socketPath, TextWriter stdout, TextWriter stderr,
        ControlClientTimings? timings = null)
    {
        timings ??= ControlClientTimings.Default;
        if (!Handles(args) || (args[0] == "--ctl" && args.Length < 2) || (args[0] == "--health" && args.Length != 1))
        {
            stderr.WriteLine(Usage);
            return ExitUsage;
        }

        var health = args[0] == "--health";
        var request = health ? "@ping" : JoinWords(args[1..]);
        var total = health ? timings.Health : timings.Total;
        var clock = Stopwatch.StartNew();

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            using var cts = new CancellationTokenSource(timings.Connect);
            socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cts.Token).AsTask().GetAwaiter().GetResult();
            socket.Send(Encoding.UTF8.GetBytes(request + "\n"));
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException
                                      or ObjectDisposedException or ArgumentException)
        {
            stderr.WriteLine($"The control channel at {socketPath} is not reachable.");
            return health ? ExitErr : ExitUnreachable;
        }

        var buffer = new byte[8192];
        var data = new List<byte>();
        var timedOut = false;
        while (true)
        {
            var left = total - clock.Elapsed;
            int n;
            try
            {
                if (left <= TimeSpan.Zero ||
                    !socket.Poll((int)Math.Min(int.MaxValue, left.Ticks / 10), SelectMode.SelectRead))
                {
                    timedOut = true;
                    break;
                }

                n = socket.Receive(buffer);
            }
            catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException)
            {
                break;
            }

            if (n == 0) break;
            data.AddRange(new ArraySegment<byte>(buffer, 0, n));
        }

        var lines = Encoding.UTF8.GetString(data.ToArray()).Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var output = new StringBuilder();
        string? final = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("| ")) output.Append(line, 2, line.Length - 2).Append('\n');
            else if (line == "OK" || line.StartsWith("ERR ")) final = line;
        }

        if (final == null)
        {
            stderr.WriteLine(timedOut
                ? $"The control channel did not answer within {(int)total.TotalSeconds} seconds."
                : "The control channel closed the connection without an answer.");
            return health ? ExitErr : ExitUnreachable;
        }

        if (final == "OK")
        {
            stdout.Write(output.ToString());
            return ExitOk;
        }

        if (!health) stdout.Write(output.ToString());
        stderr.WriteLine(final.Length > 4 ? final[4..] : "");
        return ExitErr;
    }

    public static string JoinWords(IReadOnlyList<string> words) => string.Join(' ', words.Select(Quote));

    private static string Quote(string word)
    {
        if (word.Length > 0 && !word.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '\\')) return word;
        return "\"" + word.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
