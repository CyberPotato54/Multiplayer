using System.IO;
using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>Lines buffered for append-only files, flushed on request. A failed flush keeps its lines, each with the
/// path it was added under (G50). Main thread only.</summary>
public sealed class AppendBuffer
{
    private readonly List<KeyValuePair<string, string>> pending = new List<KeyValuePair<string, string>>();

    public AppendBuffer(string path)
    {
        Path = path;
    }

    public string Path { get; private set; }

    public void Add(string line)
    {
        pending.Add(new KeyValuePair<string, string>(Path, line + "\n"));
    }

    /// <summary>Creates the folder, appends the lines in order and clears them. A failed write keeps the lines that
    /// were not written: an IOException, an UnauthorizedAccessException, or an ArgumentException or
    /// NotSupportedException from a malformed path. The first batch that fails stops the flush.</summary>
    public void Flush()
    {
        while (pending.Count > 0)
        {
            var path = pending[0].Key;
            var count = 0;
            var text = new StringBuilder();
            while (count < pending.Count && pending[count].Key == path)
            {
                text.Append(pending[count].Value);
                count++;
            }
            try
            {
                var dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(text.ToString());
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            catch (ArgumentException)
            {
                return;
            }
            catch (NotSupportedException)
            {
                return;
            }
            pending.RemoveRange(0, count);
        }
    }

    /// <summary>Flushes, then sends later lines to the new path. Lines a failed flush kept stay with the old path.</summary>
    public void SwitchTo(string path)
    {
        Flush();
        Path = path;
    }
}
