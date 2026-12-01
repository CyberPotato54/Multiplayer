using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>
/// Writes an export on its own thread. It reads files and writes files, and touches no server state. The archive is
/// created with mode 600 from its first byte (the mode is a creation option, never a chmod after the write), in a
/// folder of mode 700. Nothing here logs or prints a path or a byte of the archive.
/// </summary>
public sealed class GenerationExporter : IGenerationExporter
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>The folder listing of the export thread: (folder, pattern) to full paths. A test replaces it.</summary>
    public Func<string, string, string[]> ListFiles { get; set; } = (dir, pattern) => Directory.GetFiles(dir, pattern);

    /// <summary>
    /// Runs the export on its own thread. Nothing can leave the thread: every exception is turned into a failed
    /// outcome, and done runs once, also when it throws (its exception is dropped).
    /// </summary>
    public void Start(ExportPlan plan, Action<ExportOutcome> done)
    {
        var thread = new Thread(() =>
        {
            ExportOutcome outcome;
            try { outcome = Run(plan); }
            catch (Exception e)
            {
                outcome = new ExportOutcome(false, plan.Id, plan.Seq, plan.Tick, 0, GenerationExport.FailureReason(e),
                    DateTime.UtcNow);
            }
            try { done(outcome); }
            catch (Exception) { }
        }) { IsBackground = true, Name = "rwmp-export" };
        thread.Start();
    }

    internal ExportOutcome Run(ExportPlan plan)
    {
        string reason;
        long bytes = 0;
        var ok = false;
        try
        {
            bytes = Write(plan);
            ok = true;
            reason = "";
        }
        catch (ExportRefused e)
        {
            reason = e.Message;
        }
        catch (Exception e)
        {
            reason = GenerationExport.FailureReason(e);
        }

        // A failed trim never fails the export: the new archive stays and the note says so.
        var trimFailed = false;
        IReadOnlyList<string>? notDeleted = null;
        if (ok)
        {
            try { notDeleted = Trim(plan.ExportDir, GenerationExport.ArchiveName(plan.Id)); }
            catch (Exception) { trimFailed = true; }
        }

        var note = GenerationExport.Note(plan.LeftOut, trimFailed, notDeleted);
        var outcome = new ExportOutcome(ok, plan.Id, plan.Seq, plan.Tick, bytes, reason, DateTime.UtcNow, note);
        try { WriteLast(plan.ExportDir, outcome); }
        catch (Exception) { /* the outcome still reaches the caller; last.json is written again by the next export */ }
        return outcome;
    }

    private sealed class ExportRefused(string reason) : Exception(reason);

    private static void EnsureDirectory(string dir)
    {
        if (!Directory.Exists(dir))
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
            else Directory.CreateDirectory(dir, OwnerFolder);
        }
        if (OperatingSystem.IsWindows()) return;
        // A folder made by hand or by an older start may be wider. It holds secrets, so it is tightened.
        try { File.SetUnixFileMode(dir, OwnerFolder); }
        catch (Exception) { }
    }

    private static FileStream CreateSecret(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = OwnerOnly;
        return new FileStream(path, options);
    }

    private static bool IsOurTemp(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(".tmp", StringComparison.Ordinal) &&
               GenerationExport.IsArchiveName(name.Substring(0, name.Length - ".tmp".Length));
    }

    private long Write(ExportPlan plan)
    {
        EnsureDirectory(plan.ExportDir);
        foreach (var stale in ListFiles(plan.ExportDir, "*.tmp").Where(IsOurTemp)) TryDelete(stale);

        var name = GenerationExport.ArchiveName(plan.Id);
        var final = Path.Combine(plan.ExportDir, name);
        var tmp = final + ".tmp";
        try
        {
            using (var file = CreateSecret(tmp))
            {
                using (var gzip = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true))
                using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
                {
                    AddGeneration(tar, plan);
                    foreach (var live in plan.LiveFiles)
                        AddBytes(tar, live.EntryName, live.Data, live.ModifiedUtc);
                }
                file.Flush(true);
            }
            File.Move(tmp, final, overwrite: true);
            return new FileInfo(final).Length;
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    private static void AddGeneration(TarWriter tar, ExportPlan plan)
    {
        var manifestPath = Path.Combine(plan.GenerationDir, GenerationManifest.FileName);
        AddBytes(tar, plan.Id + "/" + GenerationManifest.FileName, File.ReadAllBytes(manifestPath),
            File.GetLastWriteTimeUtc(manifestPath));
        foreach (var listed in plan.Manifest.Files)
        {
            // The paths passed GenerationManifest.CheckPath when the manifest was read, so each is a plain relative path.
            var full = Path.Combine(plan.GenerationDir, listed.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) throw new ExportRefused($"{listed.Path} is missing");
            using var source = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length != listed.Bytes)
                throw new ExportRefused($"{listed.Path} has another size than the manifest says");
            var hashing = new HashingStream(source, listed.Path, listed.Sha256);
            var entry = new PaxTarEntry(TarEntryType.RegularFile, plan.Id + "/" + listed.Path)
            {
                Mode = OwnerOnly,
                ModificationTime = new DateTimeOffset(DateTime.SpecifyKind(File.GetLastWriteTimeUtc(full), DateTimeKind.Utc)),
                DataStream = hashing,
            };
            tar.WriteEntry(entry);
            hashing.Verify();
        }
    }

    private static void AddBytes(TarWriter tar, string entryName, byte[] data, DateTime modifiedUtc)
    {
        var entry = new PaxTarEntry(TarEntryType.RegularFile, entryName)
        {
            Mode = OwnerOnly,
            ModificationTime = new DateTimeOffset(DateTime.SpecifyKind(modifiedUtc, DateTimeKind.Utc)),
            DataStream = new MemoryStream(data),
        };
        tar.WriteEntry(entry);
    }

    private static void WriteLast(string dir, ExportOutcome outcome)
    {
        EnsureDirectory(dir);
        AtomicFile.WriteText(Path.Combine(dir, GenerationExport.LastFileName), GenerationExport.LastJson(outcome),
            durable: true, secret: true, restrictToOwner: RestrictFile);
    }

    // Runs on the empty temp file of the secret write, before its first byte.
    private static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(path, OwnerOnly);
    }

    // Keeps the archive just written and the newest others, by write time. Only strict archive names are looked at, and
    // a link (a symlink or another reparse point) is never one of them: it is neither counted nor deleted. Returns the
    // names of the archives that could not be deleted.
    private IReadOnlyList<string> Trim(string dir, string justWritten)
    {
        var archives = ListFiles(dir, "*.tar.gz")
            .Select(Path.GetFileName).Where(n => n != null && GenerationExport.IsArchiveName(n!))
            .Where(n => !IsLink(Path.Combine(dir, n!)))
            .Select(n => (Name: n!, Utc: File.GetLastWriteTimeUtc(Path.Combine(dir, n!)))).ToList();
        var failed = new List<string>();
        foreach (var name in GenerationExport.ToDelete(archives, justWritten, HistoryLimits.ExportsKept))
        {
            var path = Path.Combine(dir, name);
            // Looked at again at the delete, so a file that became a link since the listing is left alone.
            if (IsLink(path)) continue;
            if (!TryDelete(path)) failed.Add(name);
        }

        return failed;
    }

    // True for a symlink or any reparse point. A path that cannot be looked at counts as one: it is left alone.
    private static bool IsLink(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception) { return true; }
    }

    // False when the file is still there because the delete failed (a file that is already gone counts as deleted).
    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads through to the inner stream and hashes what passes; Verify compares with the manifest's SHA-256. The tar
    /// writer needs a seekable data stream when its archive stream (here a gzip stream) is not seekable, so this stream
    /// seeks like its inner file stream. A byte is hashed once, when it is read at the position after the last hashed one.
    /// </summary>
    private sealed class HashingStream(Stream inner, string path, string expected) : Stream
    {
        private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long hashedTo;

        public void Verify()
        {
            if (hashedTo != inner.Length) throw new ExportRefused($"{path} was not read to its end");
            var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new ExportRefused($"{path} has another SHA-256");
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var start = inner.Position;
            var n = inner.Read(buffer);
            if (n > 0 && start == hashedTo)
            {
                hash.AppendData(buffer[..n]);
                hashedTo += n;
            }
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
