using System.Net.Sockets;
using System.Text;

namespace Tests;

/// <summary>A minimal client of the control channel for tests.</summary>
public static class ControlSocket
{
    public static Socket Open(string path)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(path));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Sends the bytes, reads to EOF and returns the lines without the empty string after the last LF.</summary>
    public static List<string> Request(string path, byte[] request, TimeSpan timeout)
    {
        using var socket = Open(path);
        socket.ReceiveTimeout = (int)timeout.TotalMilliseconds;
        socket.Send(request);
        return ReadAll(socket);
    }

    public static List<string> ReadAll(Socket socket)
    {
        var data = new List<byte>();
        var buffer = new byte[4096];
        while (true)
        {
            int n;
            try
            {
                n = socket.Receive(buffer);
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset)
            {
                break;
            }

            if (n == 0) break;
            data.AddRange(new ArraySegment<byte>(buffer, 0, n));
        }

        var lines = Encoding.UTF8.GetString(data.ToArray()).Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
