using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// One difference between two digest streams. Kind is pair, repeat-a or repeat-b.
public sealed record DigestDiff(int Tick, int Level, string Field, string A, string B, string Kind);

public sealed record DigestSummary(int Level0Ticks, int Level1Ticks, int LinesA, int LinesB, int BadLines,
    int RepeatsA, int RepeatsB, DigestDiff? FirstDiff, int RepeatsUnchecked = 0);

/// Compares the digest lines of two instances (spec 3.4, G54). Level 0 and level 1 lines are separate streams keyed by
/// timer. The first difference is the one with the smallest (timer, level, field position).
public sealed class DigestComparer
{
    public const string Missing = "<missing>";

    /// The window of a long run (36,000 timers when the plan ends after LongRunTicks), applied by ForEnd.
    public const int LongRunTicks = 200000;
    public const int LongWindow = 36000;

    private readonly SortedDictionary<int, DigestRecord>[][] held =
        { new[] { new SortedDictionary<int, DigestRecord>(), new SortedDictionary<int, DigestRecord>() },
          new[] { new SortedDictionary<int, DigestRecord>(), new SortedDictionary<int, DigestRecord>() } };

    // The highest timer each side has read, per level. A side with no record at a level holds eviction back.
    private readonly int?[][] high = { new int?[2], new int?[2] };
    private readonly int window;
    private int uncheckedRepeats;

    private readonly int[] ticks = new int[2];
    private readonly int[] lines = new int[2];
    private readonly int[] repeats = new int[2];
    private int bad;
    private (int Tick, int Level, int Pos)? firstKey;

    /// window 0 keeps every record. Otherwise records more than `window` timers below the lower of the two sides'
    /// highest timers are dropped, and a repeat whose first line was dropped counts in RepeatsUnchecked.
    public DigestComparer(int window = 0)
    {
        if (window < 0)
            throw new ArgumentOutOfRangeException(nameof(window), window, "the window cannot be negative");
        this.window = window;
    }

    /// The comparer for a plan that ends at endTick: windowed on a long run, else keeping everything.
    public static DigestComparer ForEnd(int endTick) => new(endTick > LongRunTicks ? LongWindow : 0);

    public DigestDiff? FirstDiff { get; private set; }

    /// The records held now, over both levels and both sides.
    public int HeldRecords => held[0][0].Count + held[0][1].Count + held[1][0].Count + held[1][1].Count;

    public void Add(string side, string line)
    {
        if (side != "a" && side != "b")
            throw new ArgumentException($"side must be 'a' or 'b', got '{side}'", nameof(side));
        var s = side == "a" ? 0 : 1;
        lines[s]++;
        if (!DigestLine.TryParse(line, out var rec))
        {
            bad++;
            return;
        }

        var level = rec.Sampled ? 1 : 0;
        var mine = held[level][s];
        var theirs = held[level][1 - s];
        if (window > 0)
        {
            var cutoff = Cutoff(level);
            if (cutoff != null && rec.Timer < cutoff.Value && !mine.ContainsKey(rec.Timer))
            {
                // Older than the window: it is a repeat of a dropped line or a stale arrival. Neither is compared.
                uncheckedRepeats++;
                return;
            }
        }

        if (mine.TryGetValue(rec.Timer, out var old))
        {
            repeats[s]++;
            Compare(rec.Timer, level, old, rec, "repeat-" + side);
        }

        mine[rec.Timer] = rec;
        if (theirs.TryGetValue(rec.Timer, out var other))
        {
            if (old == null)
                ticks[level]++;
            Compare(rec.Timer, level, s == 0 ? rec : other, s == 0 ? other : rec, "pair");
        }

        if (window > 0)
        {
            if (high[level][s] is not { } h || rec.Timer > h)
                high[level][s] = rec.Timer;
            Evict(level);
        }
    }

    private int? Cutoff(int level) =>
        high[level][0] is { } a && high[level][1] is { } b ? Math.Min(a, b) - window : null;

    private void Evict(int level)
    {
        if (Cutoff(level) is not { } cutoff)
            return;
        foreach (var dict in held[level])
            while (dict.Count > 0)
            {
                using var e = dict.Keys.GetEnumerator();
                e.MoveNext();
                var first = e.Current;
                if (first >= cutoff)
                    break;
                dict.Remove(first);
            }
    }

    private void Compare(int timer, int level, DigestRecord a, DigestRecord b, string kind)
    {
        var bValues = new Dictionary<string, string>();
        foreach (var f in b.Fields)
            bValues[f.Key] = f.Value;
        var aKeys = new HashSet<string>();
        var pos = 0;
        foreach (var f in a.Fields)
        {
            aKeys.Add(f.Key);
            var bv = bValues.TryGetValue(f.Key, out var v) ? v : Missing;
            if (bv != f.Value)
                Keep(timer, level, pos, new DigestDiff(timer, level, f.Key, f.Value, bv, kind));
            pos++;
        }

        foreach (var f in b.Fields)
        {
            if (aKeys.Add(f.Key))
                Keep(timer, level, pos, new DigestDiff(timer, level, f.Key, Missing, f.Value, kind));
            pos++;
        }
    }

    private void Keep(int timer, int level, int pos, DigestDiff diff)
    {
        var key = (timer, level, pos);
        if (firstKey == null || key.CompareTo(firstKey.Value) < 0)
        {
            firstKey = key;
            FirstDiff = diff;
        }
    }

    public DigestSummary Summary() =>
        new(ticks[0], ticks[1], lines[0], lines[1], bad, repeats[0], repeats[1], FirstDiff, uncheckedRepeats);

    public static DigestSummary FromText(string a, string b)
    {
        var c = new DigestComparer();
        Feed(c, "a", a);
        Feed(c, "b", b);
        return c.Summary();
    }

    public static DigestSummary FromFiles(string pathA, string pathB) =>
        FromText(File.ReadAllText(pathA), File.ReadAllText(pathB));

    private static void Feed(DigestComparer c, string side, string text)
    {
        var parts = text.Split('\n');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var line = parts[i].TrimEnd('\r');
            if (line.Length > 0)
                c.Add(side, line);
        }
    }

    public static string Describe(DigestDiff d) =>
        $"tick {d.Tick} level {d.Level} {d.Field}: {d.A} | {d.B} ({d.Kind})";
}

public static class CompareVerb
{
    public const string Usage = "compare two digest logs: compare <a> <b>";

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        if (args.Positional.Count != 2)
        {
            output.WriteLine("usage: " + Usage);
            return ExitCodes.Error;
        }

        foreach (var path in args.Positional)
            if (!File.Exists(path))
            {
                output.WriteLine($"cannot read {path}");
                return ExitCodes.Error;
            }

        DigestSummary s;
        try
        {
            s = DigestComparer.FromFiles(args.Positional[0], args.Positional[1]);
        }
        catch (IOException e)
        {
            output.WriteLine($"cannot read {args.Positional[0]} or {args.Positional[1]}: {e.Message}");
            return ExitCodes.Error;
        }

        if (s.FirstDiff != null)
        {
            output.WriteLine("first difference at " + DigestComparer.Describe(s.FirstDiff));
            return ExitCodes.Desync;
        }

        output.WriteLine($"equal over {s.Level0Ticks} ticks at level 0 and {s.Level1Ticks} at level 1" +
                         (s.BadLines > 0 ? $"; {s.BadLines} lines did not parse" : ""));
        return ExitCodes.Pass;
    }
}
