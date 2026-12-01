using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

/// <summary>A small live file of the data folder, read on the server thread and kept in memory for the archive.</summary>
public sealed record ExportFile(string EntryName, byte[] Data, DateTime ModifiedUtc);

/// <summary>What the export thread needs. Built on the server thread; the thread reads no server state.</summary>
public sealed record ExportPlan(string Id, int Seq, int Tick, string GenerationDir, GenerationManifest Manifest,
    IReadOnlyList<ExportFile> LiveFiles, string ExportDir, long NeedBytes, IReadOnlyList<string>? LeftOut = null);

public sealed record ExportOutcome(bool Ok, string Id, int Seq, int Tick, long ArchiveBytes, string Reason, DateTime UtcAtEnd,
    string Note = "");

/// <summary>Set on the server by the server project. Start returns at once; done runs on the export thread.</summary>
public interface IGenerationExporter
{
    void Start(ExportPlan plan, Action<ExportOutcome> done);
}

public static class GenerationExport
{
    public const string FolderName = "exports", LastFileName = "last.json";

    private static readonly Regex ArchivePattern = new(@"^[0-9]{6,9}-[0-9]{8}T[0-9]{6}Z\.tar\.gz\z");

    /// <summary>The only way an archive name is made: from a generation id. Throws for anything else.</summary>
    public static string ArchiveName(string id)
    {
        if (id == null || !GenerationId.Pattern.IsMatch(id)) throw new ArgumentException("not a generation id");
        return id + ".tar.gz";
    }

    public static bool IsArchiveName(string name) => name != null && ArchivePattern.IsMatch(name);

    /// <summary>
    /// The archives to delete. The archive just written is always kept; of the others the keep - 1 newest by write time
    /// stay (a tie goes to the higher name), the rest are listed. Names that are not archive names are never listed.
    /// </summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<(string Name, DateTime Utc)> archives, string justWritten,
        int keep) =>
        archives.Where(a => IsArchiveName(a.Name) && a.Name != justWritten)
            .OrderByDescending(a => a.Utc).ThenByDescending(a => a.Name, StringComparer.Ordinal)
            .Skip(Math.Max(0, keep - 1)).Select(a => a.Name).ToList();

    /// <summary>
    /// The reason text of an export that failed with an exception: fixed words and the exception type, never the
    /// exception's message, which can hold a path.
    /// </summary>
    public static string FailureReason(Exception e)
    {
        if (e is System.IO.FileNotFoundException or System.IO.DirectoryNotFoundException)
            return "a file of the export vanished";
        if (e is UnauthorizedAccessException) return "the folder cannot be written";
        if (e is System.IO.IOException io)
        {
            if (IsDiskFull(io.HResult, CurrentPlatform())) return "the disk is full";
            return "could not write the export (" + io.GetType().Name + ")";
        }
        return "could not write the export (" + e.GetType().Name + ")";
    }

    public enum ExportPlatform { Unknown, Windows, Linux }

    /// <summary>The platform the server runs on, by the runtime's own check. Anything else is Unknown.</summary>
    public static ExportPlatform CurrentPlatform()
    {
        if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
            return ExportPlatform.Windows;
        if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux))
            return ExportPlatform.Linux;
        return ExportPlatform.Unknown;
    }

    /// <summary>
    /// Whether an IOException's HResult means "no room left" on that platform. Windows: ERROR_DISK_FULL (112) or
    /// ERROR_HANDLE_DISK_FULL (39), as the plain code or as the HRESULT of a Win32 error (0x8007xxxx). Linux: ENOSPC
    /// (28), which the runtime reports as the raw errno. The same numbers mean other things on the other system (39 is
    /// ENOTEMPTY and 112 is EHOSTDOWN on Linux), so nothing else is checked; an unknown platform is never "full".
    /// </summary>
    public static bool IsDiskFull(int hResult, ExportPlatform platform)
    {
        switch (platform)
        {
            case ExportPlatform.Windows:
                var asHResult = (hResult >> 16) == unchecked((short)0x8007);
                var asPlainCode = hResult >= 0 && hResult <= 0xFFFF;
                if (!asHResult && !asPlainCode) return false;
                var code = hResult & 0xFFFF;
                return code == 112 || code == 39;
            case ExportPlatform.Linux:
                return hResult == 28;
            default:
                return false;
        }
    }

    private static readonly Regex NoteChars = new(@"[^A-Za-z0-9 ._,;()-]");

    /// <summary>The note of an outcome: the names of live files left out, and a trim problem. Plain words only.</summary>
    public static string Note(IReadOnlyList<string>? leftOut, bool trimFailed,
        IReadOnlyList<string>? notDeleted = null)
    {
        var parts = new List<string>();
        if (leftOut != null && leftOut.Count > 0)
            parts.Add("left out (over " + (HistoryLimits.MaxExportLiveFileBytes / HistoryLimits.MiB) + " MiB): " +
                      string.Join(", ", leftOut.Select(n => NoteChars.Replace(n, "?"))));
        // The names are archive names (a strict pattern), so they hold no path.
        if (notDeleted != null && notDeleted.Count > 0)
            parts.Add("old archives could not be trimmed (could not delete " +
                      string.Join(", ", notDeleted.Select(n => NoteChars.Replace(n, "?"))) + ")");
        else if (trimFailed) parts.Add("old archives could not be trimmed");
        return string.Join("; ", parts);
    }

    /// <summary>Null when the export may run; else the refusal text.</summary>
    public static string? RoomProblem(long? freeBytes, long needBytes, int minFreeMiB)
    {
        if (freeBytes == null) return null;
        var floor = (long)minFreeMiB * HistoryLimits.MiB;
        if (freeBytes.Value - needBytes >= floor) return null;
        return $"Not enough free space for the export: {HistoryText.MiBRound(freeBytes.Value)} MiB free, it needs up to " +
               $"{HistoryText.MiBUp(needBytes)} MiB and the floor is {minFreeMiB} MiB.";
    }

    public static string LastJson(ExportOutcome o)
    {
        var epoch = new DateTimeOffset(DateTime.SpecifyKind(o.UtcAtEnd, DateTimeKind.Utc)).ToUnixTimeSeconds();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return "{\"time\":" + epoch.ToString(inv) + ",\"id\":\"" + o.Id + "\",\"tick\":" + o.Tick.ToString(inv) +
               ",\"bytes\":" + (o.Ok ? o.ArchiveBytes : 0).ToString(inv) + ",\"result\":\"" + (o.Ok ? "ok" : "fail") + "\"" +
               (o.Note.Length > 0 ? ",\"note\":\"" + NoteChars.Replace(o.Note, "?") + "\"" : "") + "}\n";
    }
}
