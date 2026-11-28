using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// The data directory's game line. line.txt names the line whose server uses the folder; a server writes it at the
/// first start of a new folder. A folder without line.txt that holds a server's state is a 1.6 folder: the 1.6 line
/// never wrote the marker, so the live folder has none. A 1.6 server refuses a folder of the 1.7 line with a text
/// that names both lines, and before it writes anything into the folder. The file keeps the names of the 1.7 line's
/// file of the same name. The carry of a 1.6 folder into a 1.7 data directory is the 1.7 server's work, so the carry
/// options only get an answer here.
/// </summary>
public static class ServerDataLine
{
    public const string FileName = "line.txt";
    public const string CarryFileName = "carry.txt";
    public const string PartialFileName = "carry.partial";
    public const string CarryFromFlag = "--carry-from=";
    public const string CarrySourceFlag = "--carry-source=";
    private const string Fail = "Data directory check failed: ";
    private const string Doc = "See \"Going back to RimWorld 1.6\" in docs/hosting-unraid.md.";

    // What a running server writes into its data directory. settings.toml and save.zip are written by hand when a
    // server is set up, and a start script may send the log into the folder, so they alone do not make a folder a
    // server's.
    private static readonly string[] StateFiles =
        { "players.toml", ModPin.FileName, ModPin.BuildFileName, ModPin.PrevFileName, ModPin.BadFileName, "mailbox.toml", "status.json" };
    private static readonly string[] StateDirs = { "Saved", "history", "desyncs" };

    /// <summary>
    /// The read-only part of the check, for the start before ServerDataDirCheck's probe: a folder this server refuses
    /// gets no file written into it. Null when the server may go on to the probe and to <see cref="Prepare"/>; a
    /// missing or unreadable folder is the probe's to report.
    /// </summary>
    public static string? CheckBeforeUse(string dataDir, IReadOnlyList<string> args)
    {
        try
        {
            if (!Directory.Exists(dataDir)) return null;
            var line = LineOf(dataDir, out var problem);
            if (problem != null) return Fail + problem;
            return line == null || line == GameLine.Name ? null : OtherLine(dataDir, line, HasCarryOptions(args));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Null when the server may use dataDir (marking a new folder), else the line to log before the server stops. Runs
    /// after ServerDataDirCheck, so dataDir exists and is writable.
    /// </summary>
    public static string? Prepare(string dataDir, IReadOnlyList<string> args)
    {
        var line = LineOf(dataDir, out var problem);
        if (problem != null) return Fail + problem;
        if (line != null && line != GameLine.Name) return OtherLine(dataDir, line, HasCarryOptions(args));

        if (line == null)
        {
            WriteMarker(dataDir);
            ServerLog.Log($"Data directory: {dataDir} is new, marked for RimWorld {GameLine.Name} ({FileName}).");
        }

        if (HasCarryOptions(args))
            ServerLog.Log($"Data directory: this server runs RimWorld {GameLine.Name} and carries nothing; " +
                          $"{CarryFromFlag.TrimEnd('=')} and {CarrySourceFlag.TrimEnd('=')} are ignored.");
        return null;
    }

    private static bool HasCarryOptions(IReadOnlyList<string> args) =>
        args.Any(arg => arg.StartsWith(CarryFromFlag, StringComparison.Ordinal) ||
                        arg.StartsWith(CarrySourceFlag, StringComparison.Ordinal));

    /// <summary>
    /// The line of a folder: its marker, else "1.6" for an unmarked folder that holds a server's state, else null for a
    /// new folder. A marker that names no known line, or an unfinished carry, is a problem.
    /// </summary>
    public static string? LineOf(string dir, out string? problem)
    {
        problem = null;
        var partial = Path.Combine(dir, PartialFileName);
        if (File.Exists(partial))
        {
            problem = Interrupted(dir, partial);
            return null;
        }

        var marker = Path.Combine(dir, FileName);
        if (Directory.Exists(marker))
        {
            problem = $"{marker} is a folder. It should be a file that holds one line such as \"{GameLine.Name}\". " +
                      $"Find out which server used {dir}: restore the folder from a backup, or, if it is this " +
                      $"server's, remove {marker} and write \"{GameLine.Name}\" into a new {FileName}.";
            return null;
        }

        if (File.Exists(marker))
        {
            string text;
            try
            {
                text = File.ReadAllText(marker).Replace("\r", "");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = $"cannot read {marker}: {e.Message} The server does not start on a folder whose line it cannot read.";
                return null;
            }
            var name = text.EndsWith("\n", StringComparison.Ordinal) ? text.Substring(0, text.Length - 1) : text;
            if (!GameLines.IsLine(name))
            {
                problem = $"{marker} does not name a RimWorld line (it should hold one line such as \"{GameLine.Name}\"). " +
                          $"Find out which server used {dir}: restore the folder from a backup, or, if it is this " +
                          $"server's, write \"{GameLine.Name}\" into {FileName}.";
                return null;
            }
            return name;
        }

        return HoldsServerState(dir) ? "1.6" : null;
    }

    private static bool HoldsServerState(string dir) =>
        StateFiles.Any(f => File.Exists(Path.Combine(dir, f))) || StateDirs.Any(d => Directory.Exists(Path.Combine(dir, d)));

    private static string OtherLine(string dataDir, string line, bool carryOptions)
    {
        var carried = ReadRecord(Path.Combine(dataDir, CarryFileName));
        var carriedNote = carried != null && carried.TryGetValue("source", out var from)
            ? $" (this folder was carried from {from} on {Value(carried, "carried", "an unknown day")})"
            : "";
        return $"{Fail}{dataDir} holds the data of a RimWorld {line} server (its {FileName} says {line}). This server " +
               $"runs RimWorld {GameLine.Name} and does not start on it. A RimWorld {line} world does not load on " +
               $"RimWorld {GameLine.Name}. To go back to RimWorld {GameLine.Name}, give this server the " +
               $"{GameLine.Name} data directory again{carriedNote}." +
               (carryOptions ? $" Remove {CarryFromFlag.TrimEnd('=')} and {CarrySourceFlag.TrimEnd('=')} from the start command." : "") +
               $" {Doc}";
    }

    private static string Interrupted(string dir, string partial)
    {
        var record = ReadRecord(partial);
        var from = Value(record, "source", "an unknown source");
        var started = Value(record, "started", "an unknown time");
        return $"{dir} holds {PartialFileName}: an interrupted copy for RimWorld 1.7 (from {from}, started {started}). " +
               $"This data folder is not usable. Restore the backup from before the switch. {Doc}";
    }

    private static string Value(Dictionary<string, string>? record, string key, string fallback) =>
        record != null && record.TryGetValue(key, out var value) ? value : fallback;

    private static string? NotEmpty(string dest)
    {
        var blocking = Directory.EnumerateFileSystemEntries(dest)
            .Select(Path.GetFileName)
            .Where(n => !n!.EndsWith(".log", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        return blocking.Count == 0
            ? null
            : $"{Fail}the data directory {dest} must be empty (a .log file may stay); it holds " +
              $"{string.Join(", ", blocking)}.";
    }

    private static void WriteMarker(string dataDir) =>
        AtomicFile.WriteText(Path.Combine(dataDir, FileName), GameLine.Name + "\n");

    private static Dictionary<string, string>? ReadRecord(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var values = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(path))
            {
                var split = line.IndexOf('=');
                if (split > 0) values[line.Substring(0, split)] = line.Substring(split + 1);
            }
            return values;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The refusal text goes on with its "unknown" wording.
            return null;
        }
    }
}
