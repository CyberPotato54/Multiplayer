using System;
using System.IO;

namespace Multiplayer.Common;

// Start-up check of the standalone server's data directory. In a container that runs as a fixed non-root user, a data
// directory or files created by another user (root, before the image dropped root) would otherwise show up as an
// unhandled exception at start, or worse, as failed saves after the server has started.
public static class ServerDataDirCheck
{
    public const string RunbookHint = "See \"Moving to the hardened container\" in docs/hosting-unraid.md.";

    public const string OtherErrorHint = "See \"If the data directory check fails\" in docs/hosting-unraid.md.";

    private const string ProbePrefix = ".mp-write-check-";

    // Returns null when the server can use dataDir, else the line to log before exiting. Creates dataDir when it is
    // missing. Checks that the server can list and write in the data directory, can read settings.toml, save.zip,
    // players.toml, modpin.bin, mailbox.toml, journal.toml, server-secret.bin and restore.request when they exist, and can list and write in Saved/,
    // history/ and desyncs/ and their subdirectories and read every file there. Other entries of the data directory
    // (old copies set aside by hand) are left alone, since the server never opens them.
    // user describes who the server runs as ("uid 99, gid 100"), or is null when that is not known.
    public static string? Check(string dataDir, string? user)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Failure("create", dataDir, e, user);
        }

        var error = CheckDirectory(dataDir, user);
        if (error != null) return error;

        foreach (var name in new[]
                 {
                     "settings.toml", "save.zip", "players.toml", "modpin.bin", "mailbox.toml", "journal.toml",
                     "restore.request", LoginSecret.FileName
                 })
        {
            var path = Path.Combine(dataDir, name);
            if (File.Exists(path) && (error = CheckReadable(path, user)) != null)
                return error;
        }

        foreach (var name in new[] { "Saved", "history", "desyncs" })
        {
            var tree = Path.Combine(dataDir, name);
            if (Directory.Exists(tree) && (error = CheckTree(tree, user)) != null)
                return error;
        }

        return null;
    }

    private static string? CheckTree(string dir, string? user)
    {
        var error = CheckDirectory(dir, user);
        if (error != null) return error;

        foreach (var file in Directory.GetFiles(dir))
            if ((error = CheckReadable(file, user)) != null)
                return error;

        foreach (var sub in Directory.GetDirectories(dir))
            if ((error = CheckTree(sub, user)) != null)
                return error;

        return null;
    }

    // Lists the directory, then creates and deletes a file in it.
    private static string? CheckDirectory(string dir, string? user)
    {
        try
        {
            Directory.GetFileSystemEntries(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Failure("read", dir, e, user);
        }

        var probe = Path.Combine(dir, ProbePrefix + Guid.NewGuid().ToString("N"));
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
            }
            File.Delete(probe);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Failure("write in", dir, e, user);
        }
    }

    private static string? CheckReadable(string file, string? user)
    {
        try
        {
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Failure("read", file, e, user);
        }
    }

    // EROFS on Linux. The runtime raises errors other than EACCES and EPERM as an IOException whose HResult is the errno.
    private const int ErrnoReadOnlyFileSystem = 30;

    internal static string Failure(string what, string path, Exception e, string? user)
    {
        var start = $"Data directory check failed: cannot {what} {path} ({Reason(e)}).";

        // A denied access (EACCES, EPERM) or a read-only mount is what a wrong owner or a wrong mount looks like.
        // Anything else (a full disk, an exhausted quota, an I/O error) needs another fix.
        if (e is not UnauthorizedAccessException && e.HResult != ErrnoReadOnlyFileSystem)
            return $"{start} This error does not come from ownership or file modes. Fix it on the host, then start " +
                   $"the server again. {OtherErrorHint}";

        var owner = user != null
            ? $"The server runs as {user}. That user must own"
            : "The user the server runs as must own";
        return $"{start} {owner} the data directory and everything in it, and the directory must not be mounted " +
               $"read-only. {RunbookHint}";
    }

    // The system error alone ("Permission denied", "Read-only file system"). The runtime wraps it in an
    // UnauthorizedAccessException whose own message only repeats the path, or puts it in an IOException message
    // followed by " : '<path>'".
    internal static string Reason(Exception e)
    {
        var message = (e.InnerException ?? e).Message;
        var pathStart = message.LastIndexOf(" : '", StringComparison.Ordinal);
        return pathStart > 0 && message.EndsWith("'", StringComparison.Ordinal) ? message.Substring(0, pathStart) : message;
    }

    // Who the server runs as, from /proc/self/status on Linux, or null elsewhere.
    public static string? ProcessUser()
    {
        try
        {
            return File.Exists("/proc/self/status") ? ParseProcStatus(File.ReadAllText("/proc/self/status")) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // "uid U, gid G" with the effective ids (the second field of the Uid: and Gid: lines), or null if either is
    // missing or not a number.
    public static string? ParseProcStatus(string status)
    {
        string? uid = null, gid = null;
        foreach (var line in status.Split('\n'))
        {
            var fields = line.Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || !uint.TryParse(fields[2], out _)) continue;
            if (fields[0] == "Uid:") uid = fields[2];
            else if (fields[0] == "Gid:") gid = fields[2];
        }

        return uid != null && gid != null ? $"uid {uid}, gid {gid}" : null;
    }
}
