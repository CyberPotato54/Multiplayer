using System;
using System.IO;

namespace Multiplayer.Common;

/// <summary>
/// The only way StandaloneHistory changes the disk. Every operation is counted, so tests can fail one or two of them,
/// every one from some point on, or every one on a file of a given name, stop the process after one of them, and
/// follow the run after each one.
/// </summary>
public sealed class HistoryFiles
{
    /// <summary>0 = off. From operation k on (1-based) every operation throws and changes nothing.</summary>
    internal int FailFrom;

    /// <summary>0 = off. Only operation k throws (a disk error the process survives).</summary>
    internal int FailOnly;

    /// <summary>
    /// Null = off. Every operation whose path (for a rename, its target) has this file name throws and changes nothing:
    /// a file that cannot be written, whichever operation reaches it first.
    /// </summary>
    internal string? FailName;

    /// <summary>
    /// Null = off. Every deletion of a file with this name throws and changes nothing, while its writes succeed: a file
    /// that can be overwritten in a directory that refuses the deletion.
    /// </summary>
    internal string? FailDeleteName;

    /// <summary>0 = off. Only operation k throws, as with FailOnly: a second disk error in the same run.</summary>
    internal int FailAlso;

    /// <summary>
    /// -1 = off. The process stops after operation k (0: before the first one). Operation k + 1 and every later one
    /// throw and change nothing, exactly as with FailFrom = k + 1 (the same exception), and Crashed turns true when
    /// operation k + 1 begins. The code under test goes on running in the test process, so a test drops everything it
    /// does from that moment: its log lines, its events and the load. A stopped process does none of it. A test that
    /// keeps all of it has the run with FailFrom = k + 1.
    /// </summary>
    internal int CrashAfter = -1;

    /// <summary>True from the moment the operation after CrashAfter began.</summary>
    internal bool Crashed { get; private set; }

    /// <summary>
    /// Null = off. Called after each operation that completed with its number, what it did and each path it changed
    /// (both paths of a rename). A test reads the disk there to follow the run operation by operation.
    /// </summary>
    internal Action<int, string, string>? Completed;

    /// <summary>Operations attempted, failed ones included.</summary>
    internal int Operations { get; private set; }

    private void Begin(string path, bool deletion = false)
    {
        var n = ++Operations;
        if (CrashAfter >= 0 && n > CrashAfter) Crashed = true;
        var name = Path.GetFileName(path);
        if ((FailFrom > 0 && n >= FailFrom) || (CrashAfter >= 0 && n > CrashAfter) || n == FailOnly || n == FailAlso ||
            (FailName != null && name == FailName) || (deletion && FailDeleteName != null && name == FailDeleteName))
            throw new IOException($"injected failure at operation {n}");
    }

    private void Done(string what, string path) => Completed?.Invoke(Operations, what, path);

    /// <summary>Atomic: AtomicFile.Write. Otherwise create, write, flush to disk. Creates the parent directory.</summary>
    public void WriteFile(string path, byte[] data, bool atomic)
    {
        Begin(path);
        var parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        if (atomic)
        {
            AtomicFile.Write(path, data);
        }
        else
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(data, 0, data.Length);
            stream.Flush(true);
        }
        Done("write", path);
    }

    /// <summary>Replaces "to" when it exists.</summary>
    public void RenameFile(string from, string to)
    {
        Begin(to);
        if (File.Exists(to))
            File.Replace(from, to, null);
        else
            File.Move(from, to);
        Done("rename", from);
        Done("rename", to);
    }

    public void RenameDirectory(string from, string to)
    {
        Begin(to);
        Directory.Move(from, to);
        Done("rename", from);
        Done("rename", to);
    }

    /// <summary>A missing file is fine.</summary>
    public void DeleteFile(string path)
    {
        Begin(path, true);
        File.Delete(path);
        Done("delete", path);
    }

    /// <summary>Recursive. A missing directory is fine.</summary>
    public void DeleteDirectory(string path)
    {
        Begin(path);
        if (Directory.Exists(path)) Directory.Delete(path, true);
        Done("delete", path);
    }

    /// <summary>Overwrites the first nine bytes of a marker with the word and flushes.</summary>
    public void OverwriteMarkerWord(string path, MarkerWord word)
    {
        Begin(path);
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            var bytes = GenerationMarker.WordBytes(word);
            stream.Position = 0;
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(true);
        }
        Done("set the word of", path);
    }
}
