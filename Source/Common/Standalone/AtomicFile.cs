using System;
using System.IO;
using System.Text;

namespace Multiplayer.Common;

/// <summary>
/// Atomic file writes: the bytes go to a temp file next to the target and replace it in one step.
/// </summary>
public static class AtomicFile
{
    /// <summary>
    /// Restricts a file to its owner. The server sets it on Unix. It runs on the empty temp file of a secret write,
    /// before the first byte.
    /// </summary>
    public static Action<string>? RestrictToOwner;

    /// <param name="restrictToOwner">Used for a secret write instead of <see cref="RestrictToOwner"/> when set.</param>
    public static void Write(string path, byte[] data, bool durable = true, bool secret = false,
        Action<string>? restrictToOwner = null)
    {
        var tmp = path + ".tmp";
        FileStream? stream = null;
        try
        {
            stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);
            if (secret)
                (restrictToOwner ?? RestrictToOwner)?.Invoke(tmp);
            stream.Write(data, 0, data.Length);
            if (durable)
                stream.Flush(true);
            else
                stream.Flush();
            stream.Close();
            stream = null;

            if (File.Exists(path))
                File.Replace(tmp, path, destinationBackupFileName: null);
            else
                File.Move(tmp, path);
        }
        catch
        {
            // Windows cannot delete an open file, so close the stream first.
            try { stream?.Dispose(); } catch { }
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static void WriteText(string path, string text, bool durable = true, bool secret = false,
        Action<string>? restrictToOwner = null) =>
        Write(path, new UTF8Encoding(false).GetBytes(text.Replace("\r\n", "\n")), durable, secret, restrictToOwner);

    public static void WriteFlushed(string path, byte[] data)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(data, 0, data.Length);
        stream.Flush(true);
    }
}
