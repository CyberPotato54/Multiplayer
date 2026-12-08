using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

/// <summary>The files of one generation: the world files and the other files of Saved/ that are kept with them.</summary>
public static class GenerationSet
{
    public sealed record Entry(string Path, byte[] Data, string Sha256);

    public sealed record Set(IReadOnlyList<Entry> WorldFiles, IReadOnlyList<Entry> OtherFiles)
    {
        public IEnumerable<Entry> All => WorldFiles.Concat(OtherFiles);
        public long Bytes => All.Sum(e => (long)e.Data.Length);
    }

    /// <summary>A file the set leaves out, with the G27 reason.</summary>
    public sealed record LeftOut(string Path, string Reason);

    private static readonly Regex WorldPattern = new(@"^(world\.dat|session\.dat|world_cmds\.dat|state\.bin|cut\.bin|factions\.bin|maps/[0-9]+\.dat|maps/[0-9]+_cmds\.dat)\z");
    private static readonly Regex MapSavePattern = new(@"^maps/([0-9]+)\.dat\z");
    private static readonly Regex MapCmdsPattern = new(@"^maps/([0-9]+)_cmds\.dat\z");

    public static bool IsWorldFile(string relativePath) => WorldPattern.IsMatch(relativePath);

    /// <summary>*.tmp, *.bad, the marker and the write probes of the server.</summary>
    public static bool IsWalkSkipped(string relativePath)
    {
        var name = relativePath.Substring(relativePath.LastIndexOf('/') + 1);
        return name.EndsWith(".tmp", StringComparison.Ordinal) ||
               name.EndsWith(".bad", StringComparison.Ordinal) ||
               name.EndsWith(StandalonePersistence.OtherBuildSuffix, StringComparison.Ordinal) ||
               relativePath == StandalonePersistence.IncompleteJoinPointMarker ||
               relativePath == StandalonePersistence.SetAsideTickFile ||
               name.StartsWith(".mp-write-check-", StringComparison.Ordinal);
    }

    private static Entry MakeEntry(string path, byte[] data) => new(path, data, HistoryText.Sha256Hex(data));

    public static IReadOnlyList<Entry> WalkOtherFiles(string savedDir, List<LeftOut> leftOut)
    {
        var found = new List<string>();
        if (Directory.Exists(savedDir)) Collect(savedDir, savedDir.TrimEnd(Path.DirectorySeparatorChar).Length, found, leftOut);
        found.Sort(StringComparer.Ordinal);

        var taken = new List<Entry>();
        long total = 0;
        foreach (var relative in found)
        {
            if (IsWorldFile(relative) || IsWalkSkipped(relative)) continue;
            var full = Path.Combine(savedDir, relative.Replace('/', Path.DirectorySeparatorChar));
            long length;
            try { length = new FileInfo(full).Length; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                leftOut.Add(new LeftOut(relative, CannotRead(e)));
                continue;
            }
            if (length > HistoryLimits.MaxOtherFileBytes)
            {
                leftOut.Add(new LeftOut(relative, "it is over 1 MiB"));
                continue;
            }
            if (GenerationManifest.CheckPath(relative) != null)
            {
                leftOut.Add(new LeftOut(relative, "its path breaks the path rule"));
                continue;
            }
            if (taken.Count >= HistoryLimits.MaxOtherFiles)
            {
                leftOut.Add(new LeftOut(relative, "64 other files are already taken"));
                continue;
            }
            if (total + length > HistoryLimits.MaxOtherBytes)
            {
                leftOut.Add(new LeftOut(relative, "8 MiB of other files are already taken"));
                continue;
            }
            byte[] bytes;
            try { bytes = File.ReadAllBytes(full); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                leftOut.Add(new LeftOut(relative, CannotRead(e)));
                continue;
            }
            taken.Add(MakeEntry(relative, bytes));
            total += length;
        }
        return taken;
    }

    private static string CannotRead(Exception e) => $"it cannot be read: {e.GetType().Name}";

    // Regular files only: a link (reparse point) is not followed and not taken. With leftOut, a subdirectory that
    // cannot be listed is left out (G27); without it, the failure propagates (the world files must be readable).
    internal static void Collect(string dir, int rootLength, List<string> found, List<LeftOut>? leftOut = null)
    {
        FileSystemInfo[] entries;
        try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); }
        catch (Exception e) when (leftOut != null && dir.Length > rootLength && (e is IOException or UnauthorizedAccessException))
        {
            leftOut.Add(new LeftOut(dir.Substring(rootLength + 1).Replace(Path.DirectorySeparatorChar, '/'), CannotRead(e)));
            return;
        }
        foreach (var entry in entries)
        {
            try
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch (Exception e) when (leftOut != null && (e is IOException or UnauthorizedAccessException))
            {
                leftOut.Add(new LeftOut(entry.FullName.Substring(rootLength + 1).Replace(Path.DirectorySeparatorChar, '/'), CannotRead(e)));
                continue;
            }
            if (entry is DirectoryInfo sub)
                Collect(sub.FullName, rootLength, found, leftOut);
            else
                found.Add(entry.FullName.Substring(rootLength + 1).Replace(Path.DirectorySeparatorChar, '/'));
        }
    }

    public static Set FromJoinPoint(WorldData data, int tick, string savedDir, List<LeftOut> leftOut)
    {
        var files = StandalonePersistence.JoinPointFiles(data, tick);
        foreach (var mapId in files.LeftOutMapLogs)
            leftOut.Add(new LeftOut($"maps/{mapId}_cmds.dat",
                $"it is the command file of map {mapId}, which has no save, beyond the {HistoryLimits.MaxUnsavedMapLogs} kept"));
        var world = files.Files.Select(f => MakeEntry(f.Path, f.Data)).ToList();
        // The generation holds the build record of the running build, which wrote its command files. Saved/ may not hold
        // it yet: a store runs before the join point writes Saved/, and with history on the join point writes only the
        // world files, so the record reaches Saved/ with the next save of the command log. Until then a crash lets the
        // next start set aside the join point's own few commands, which is the safe direction. A restored generation
        // names the build that played it, and a generation of 0.1.2 has none.
        var other = WalkOtherFiles(savedDir, leftOut).Where(e => e.Path != StandalonePersistence.BuildRecordFile).ToList();
        other.Add(MakeEntry(StandalonePersistence.BuildRecordFile, System.Text.Encoding.UTF8.GetBytes(StandalonePersistence.CurrentBuildRecord())));
        other.Sort((x, y) => string.CompareOrdinal(x.Path, y.Path));
        return new Set(world, other);
    }

    /// <summary>The world files from disk (cut.bin included), with the same cap on command files of unsaved maps.</summary>
    public static Set FromSaved(string savedDir, List<LeftOut> leftOut)
    {
        var present = new List<string>();
        if (Directory.Exists(savedDir)) Collect(savedDir, savedDir.TrimEnd(Path.DirectorySeparatorChar).Length, present);
        present.RemoveAll(p => !IsWorldFile(p));

        var saves = new HashSet<int>();
        foreach (var p in present)
        {
            var m = MapSavePattern.Match(p);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var id)) saves.Add(id);
        }

        var unsavedKept = 0;
        var kept = new List<string>();
        foreach (var p in present.OrderBy(p => MapOrder(p)).ThenBy(p => p, StringComparer.Ordinal))
        {
            var cmds = MapCmdsPattern.Match(p);
            if (cmds.Success && int.TryParse(cmds.Groups[1].Value, out var id) && !saves.Contains(id))
            {
                if (unsavedKept >= HistoryLimits.MaxUnsavedMapLogs)
                {
                    leftOut.Add(new LeftOut(p,
                        $"it is the command file of map {id}, which has no save, beyond the {HistoryLimits.MaxUnsavedMapLogs} kept"));
                    continue;
                }
                unsavedKept++;
            }
            kept.Add(p);
        }

        var world = kept.Select(p => MakeEntry(p, File.ReadAllBytes(Path.Combine(savedDir, p.Replace('/', Path.DirectorySeparatorChar))))).ToList();
        return new Set(world, WalkOtherFiles(savedDir, leftOut));
    }

    // Plain files first, then maps by id, so the lowest unsaved map ids are the ones kept.
    private static long MapOrder(string path)
    {
        var m = Regex.Match(path, @"^maps/([0-9]+)");
        if (!m.Success) return -1;
        return long.TryParse(m.Groups[1].Value, out var id) ? id : long.MaxValue;
    }
}
