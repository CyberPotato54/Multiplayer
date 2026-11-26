using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Tests;

public sealed record HookRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>A webhook receiver on 127.0.0.1 with scripted answers (204 when none is queued).</summary>
public sealed class LoopbackHook : IDisposable
{
    private sealed record Scripted(int Status, (string, string)[] Headers, bool Hang);

    private readonly TcpListener listener;
    private readonly CancellationTokenSource cts = new();
    private readonly object sync = new();
    private readonly List<HookRequest> requests = [];
    private readonly Queue<Scripted> script = new();
    private readonly List<TcpClient> clients = [];
    private readonly Thread acceptThread;

    public LoopbackHook()
    {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "loopback-hook" };
        acceptThread.Start();
    }

    public int Port { get; }

    public string Url(string pathAndQuery = "/hook/SECRETPATH?q=SECRETQUERY") =>
        $"http://127.0.0.1:{Port}{pathAndQuery}";

    public void Respond(int status, params (string, string)[] headers)
    {
        lock (sync) script.Enqueue(new Scripted(status, headers, false));
    }

    public void Hang()
    {
        lock (sync) script.Enqueue(new Scripted(0, [], true));
    }

    public IReadOnlyList<HookRequest> Requests
    {
        get
        {
            lock (sync) return [..requests];
        }
    }

    /// <summary>True as soon as at least count requests have arrived; false after the timeout.</summary>
    public bool WaitForRequests(int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (sync)
        {
            while (requests.Count < count)
            {
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return false;
                Monitor.Wait(sync, left);
            }

            return true;
        }
    }

    private void AcceptLoop()
    {
        while (!cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = listener.AcceptTcpClient();
            }
            catch
            {
                return;
            }

            lock (sync) clients.Add(client);
            new Thread(() => Serve(client)) { IsBackground = true, Name = "loopback-hook-conn" }.Start();
        }
    }

    private void Serve(TcpClient client)
    {
        try
        {
            using var stream = client.GetStream();
            var data = new List<byte>();
            var buffer = new byte[4096];
            var headerEnd = -1;
            while (headerEnd < 0)
            {
                var n = stream.Read(buffer, 0, buffer.Length);
                if (n <= 0) return;
                data.AddRange(buffer.AsSpan(0, n).ToArray());
                headerEnd = IndexOfHeaderEnd(data);
            }

            var head = Encoding.ASCII.GetString(data.GetRange(0, headerEnd).ToArray());
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0) headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
            }

            var length = headers.TryGetValue("Content-Length", out var cl) ? int.Parse(cl) : 0;
            var bodyStart = headerEnd + 4;
            while (data.Count - bodyStart < length)
            {
                var n = stream.Read(buffer, 0, buffer.Length);
                if (n <= 0) break;
                data.AddRange(buffer.AsSpan(0, n).ToArray());
            }

            var body = Encoding.UTF8.GetString(data.GetRange(bodyStart, Math.Min(length, data.Count - bodyStart))
                .ToArray());
            Scripted answer;
            lock (sync)
            {
                requests.Add(new HookRequest(first[0], first[1], headers, body));
                answer = script.Count > 0 ? script.Dequeue() : new Scripted(204, [], false);
                Monitor.PulseAll(sync);
            }

            if (answer.Hang)
            {
                cts.Token.WaitHandle.WaitOne();
                return;
            }

            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(answer.Status).Append(" X\r\nConnection: close\r\nContent-Length: 0\r\n");
            foreach (var (k, v) in answer.Headers) sb.Append(k).Append(": ").Append(v).Append("\r\n");
            sb.Append("\r\n");
            var bytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(bytes, 0, bytes.Length);
        }
        catch
        {
            // A closed or reset connection ends the handler.
        }
        finally
        {
            client.Dispose();
        }
    }

    private static int IndexOfHeaderEnd(List<byte> data)
    {
        for (var i = 0; i + 3 < data.Count; i++)
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        return -1;
    }

    public void Dispose()
    {
        cts.Cancel();
        try
        {
            listener.Stop();
        }
        catch
        {
            // Already stopped.
        }

        lock (sync)
            foreach (var c in clients)
                try
                {
                    c.Dispose();
                }
                catch
                {
                    // Already closed.
                }

        acceptThread.Join(TimeSpan.FromSeconds(1));
        cts.Dispose();
    }
}
