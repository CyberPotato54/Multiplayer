using System.Text;

namespace Multiplayer.Harness;

/// Reads a growing text file line by line. Only complete lines come back; a partial last line waits for its end.
public sealed class LogTail
{
    private readonly string path;
    private readonly List<byte> partial = new();
    private long position;

    /// fromEnd: start at the file's length now, so the lines already there are never read.
    public LogTail(string path, bool fromEnd = false)
    {
        this.path = path;
        if (fromEnd && File.Exists(path)) position = new FileInfo(path).Length;
    }

    public IReadOnlyList<string> ReadNew()
    {
        var lines = new List<string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < position) position = 0;
            stream.Seek(position, SeekOrigin.Begin);
            var buffer = new byte[8192];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                position += read;
                for (var i = 0; i < read; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        var length = partial.Count > 0 && partial[^1] == (byte)'\r' ? partial.Count - 1 : partial.Count;
                        lines.Add(Encoding.UTF8.GetString(partial.ToArray(), 0, length));
                        partial.Clear();
                    }
                    else partial.Add(buffer[i]);
                }
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }

        return lines;
    }
}
