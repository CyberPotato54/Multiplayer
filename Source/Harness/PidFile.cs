using System.Globalization;
using System.Text.Json;

namespace Multiplayer.Harness;

public sealed record PidRow(string Role, int Pid, string ImagePath, DateTime StartTimeUtc);

/// The run's list of started processes, one row "role|pid|image|startUtc(O)" per line.
public sealed class PidFile(string path)
{
    private readonly object gate = new();

    public void Add(string role, IChildProcess child)
    {
        var line = string.Join("|", role, child.Id.ToString(CultureInfo.InvariantCulture), child.ImagePath,
            child.StartTimeUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        lock (gate)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(path, line + "\n");
        }
    }

    public static IReadOnlyList<PidRow> Read(string path)
    {
        var rows = new List<PidRow>();
        var text = SharedText.Read(path);
        if (text == null) return rows;
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            // The image path is the only field that may hold a '|', so the role and pid come from the left and the
            // time from the right.
            var first = line.IndexOf('|');
            var second = first < 0 ? -1 : line.IndexOf('|', first + 1);
            var last = line.LastIndexOf('|');
            if (first <= 0 || second < 0 || last <= second) continue;
            if (!int.TryParse(line.AsSpan(first + 1, second - first - 1), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var pid)) continue;
            if (!DateTime.TryParse(line.AsSpan(last + 1), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var start)) continue;
            rows.Add(new PidRow(line.Substring(0, first), pid, line.Substring(second + 1, last - second - 1), start));
        }

        return rows;
    }
}

/// The text of a file another harness process may write at the same time: with two runs at once a run reads the other
/// run's pid file once a second (design-parallel-rig.md section 7). The read shares the file for reading, writing and
/// deleting, so on Windows neither the reader nor a writer that appends with FileShare.Read meets a sharing violation.
public static class SharedText
{
    /// Null when the file or its folder does not exist.
    public static string? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}

public static class Cleaner
{
    /// The reason Clean gives for a live process that started at another time than its row.
    public const string ReusedId = "started at a different time (id reused)";

    /// Ends a row's process only when the live process with that id has the same image path (ordinal, ignoring
    /// case), that path is under root, and its start time is within one second of the row's. A live process whose
    /// image cannot be read is skipped as "image unreadable", apart from one whose image is another path.
    public static IReadOnlyList<string> Clean(IProcessTable table, IEnumerable<PidRow> rows, string root)
    {
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var lines = new List<string>();
        foreach (var row in rows)
        {
            var who = $"{row.Role} pid {row.Pid}";
            var process = table.ById(row.Pid);
            if (process == null)
                lines.Add($"skipped {who}: gone");
            else if (process.ImagePath == null)
                lines.Add($"skipped {who}: image unreadable");
            else if (!string.Equals(process.ImagePath, row.ImagePath, StringComparison.OrdinalIgnoreCase))
                lines.Add($"skipped {who}: image differs");
            else if (!Path.GetFullPath(process.ImagePath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                lines.Add($"skipped {who}: outside the root");
            else if (process.StartTimeUtc == null
                     || (process.StartTimeUtc.Value - row.StartTimeUtc).Duration() > TimeSpan.FromSeconds(1))
                lines.Add($"skipped {who}: {ReusedId}");
            else if (table.Kill(row.Pid))
                lines.Add($"ended {who}");
            else
                lines.Add($"skipped {who}: gone");
        }

        return lines;
    }

    /// Deletes everything but run.txt and verdict.json in the run folders older than olderThan (by the time stamp in
    /// the name) whose verdict.json has "result": "pass". Returns one "pruned <folder>" line per folder.
    public static IReadOnlyList<string> PruneRuns(RunLayout layout, DateTime utcNow, TimeSpan olderThan)
    {
        var lines = new List<string>();
        if (!Directory.Exists(layout.RunsDir)) return lines;
        foreach (var dir in Directory.GetDirectories(layout.RunsDir).OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(dir);
            if (name.Length < 15 || !DateTime.TryParseExact(name.Substring(0, 15), "yyyyMMdd-HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var stamp)) continue;
            if (utcNow - stamp <= olderThan || !IsPass(Path.Combine(dir, "verdict.json"))) continue;

            foreach (var entry in Directory.GetFileSystemEntries(dir))
            {
                var entryName = Path.GetFileName(entry);
                if (entryName is "run.txt" or "verdict.json") continue;
                if (Directory.Exists(entry)) Directory.Delete(entry, true);
                else File.Delete(entry);
            }

            lines.Add($"pruned {name}");
        }

        return lines;
    }

    private static bool IsPass(string verdictPath)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(verdictPath));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("result", out var result)
                   && result.ValueKind == JsonValueKind.String && result.GetString() == "pass";
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
