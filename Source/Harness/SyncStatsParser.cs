using System.Globalization;

namespace Multiplayer.Harness;

public sealed record MonitorLine(string Mode, string Reference, int LastReferenceTick, int Changes);

public sealed record PlayerLine(string Player, bool IsReference, int Expected, int Compared, int Dropped, int Last,
    bool Diverged, int At);

public sealed record SegmentLine(string Player, string Reference, int First, int Last, int Expected, int Compared,
    int Dropped, string Closed);

public sealed record SyncStatsPoll(int Epoch, int ServerTick, MonitorLine Monitor, IReadOnlyList<PlayerLine> Players,
    IReadOnlyList<SegmentLine> Segments);

/// Reads the block the server's `syncstats` command prints (G23).
public static class SyncStatsParser
{
    private const string Prefix = "syncstats ";

    public static bool IsSyncStatsLine(string text) => text.StartsWith(Prefix, StringComparison.Ordinal);

    public static SyncStatsPoll Parse(int epoch, int serverTick, IReadOnlyList<string> block)
    {
        MonitorLine? monitor = null;
        var players = new List<PlayerLine>();
        var segments = new List<SegmentLine>();
        var endPlayers = -1;
        var endSegments = -1;

        foreach (var raw in block)
        {
            var line = raw.TrimEnd('\r');
            if (!IsSyncStatsLine(line))
                throw new FormatException($"not a syncstats line: {line}");
            if (endPlayers >= 0)
                throw new FormatException("a line follows the end line");

            var parts = line[Prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                throw new FormatException($"empty syncstats line: {line}");

            var kind = parts[0].Contains('=') ? "player" : parts[0];
            var fields = Fields(kind == "player" ? parts : parts.Skip(1));
            switch (kind)
            {
                case "monitor":
                    if (monitor != null)
                        throw new FormatException("two monitor lines");
                    monitor = new MonitorLine(Text(fields, "mode"), Text(fields, "reference"),
                        Int(fields, "lastReferenceTick"), Int(fields, "changes"));
                    break;
                case "player":
                    players.Add(new PlayerLine(Text(fields, "player"), Bool(fields, "reference"),
                        Int(fields, "expected"), Int(fields, "compared"), Int(fields, "dropped"), Int(fields, "last"),
                        Bool(fields, "diverged"), Int(fields, "at")));
                    break;
                case "segment":
                    segments.Add(new SegmentLine(Text(fields, "player"), Text(fields, "reference"),
                        Int(fields, "first"), Int(fields, "last"), Int(fields, "expected"), Int(fields, "compared"),
                        Int(fields, "dropped"), Text(fields, "closed")));
                    break;
                case "end":
                    endPlayers = Int(fields, "players");
                    endSegments = Int(fields, "segments");
                    break;
                default:
                    throw new FormatException($"unknown syncstats line: {line}");
            }
        }

        if (monitor == null)
            throw new FormatException("no monitor line");
        if (endPlayers < 0)
            throw new FormatException("no end line");
        if (endPlayers != players.Count || endSegments != segments.Count)
            throw new FormatException(
                $"the end line counts {endPlayers} players and {endSegments} segments, the block has {players.Count} and {segments.Count}");

        return new SyncStatsPoll(epoch, serverTick, monitor, players, segments);
    }

    private static Dictionary<string, string> Fields(IEnumerable<string> tokens)
    {
        var d = new Dictionary<string, string>();
        foreach (var t in tokens)
        {
            var eq = t.IndexOf('=');
            if (eq <= 0)
                throw new FormatException($"not key=value: {t}");
            d[t[..eq]] = t[(eq + 1)..];
        }
        return d;
    }

    private static string Text(Dictionary<string, string> f, string key) =>
        f.TryGetValue(key, out var v) ? v : throw new FormatException($"missing {key}");

    private static int Int(Dictionary<string, string> f, string key) =>
        int.Parse(Text(f, key), NumberStyles.Integer, CultureInfo.InvariantCulture);

    private static bool Bool(Dictionary<string, string> f, string key) => Text(f, key) switch
    {
        "true" => true,
        "false" => false,
        var other => throw new FormatException($"{key} is not true or false: {other}")
    };
}
