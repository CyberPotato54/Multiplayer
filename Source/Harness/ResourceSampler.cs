using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Multiplayer.Harness;

/// What one process uses at one moment.
public readonly record struct ProcessStat(long WorkingSet, long PrivateBytes, double CpuSeconds);

/// Reads a process's figures; null when the process is gone.
public interface IProcessStats
{
    ProcessStat? Read(int pid);
}

public sealed class SystemProcessStats : IProcessStats
{
    public ProcessStat? Read(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return null;
            return new ProcessStat(p.WorkingSet64, p.PrivateMemorySize64, p.TotalProcessorTime.TotalSeconds);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
                                      or NotSupportedException)
        {
            return null;
        }
    }
}

/// A process the sampler watches. Role is `a`, `b` or `server`; Number counts the role's processes from 1 (the
/// server's epoch).
public sealed class TrackedProcess(string role, int number, int pid, DateTime startUtc, Func<bool> hasExited)
{
    public string Role { get; } = role;
    public int Number { get; } = number;
    public int Pid { get; } = pid;
    public DateTime StartUtc { get; } = startUtc;
    public Func<bool> HasExited { get; } = hasExited;

    /// The first playing event of the process (the baseline of a client starts here; the server's starts at StartUtc).
    public DateTime? PlayingUtc { get; set; }

    /// The first join point the server started after this process began.
    public DateTime? FirstJoinUtc { get; set; }
}

public sealed record ResourceRow(DateTime Utc, string Role, int Process, int Pid, long WorkingSet, long PrivateBytes,
    double CpuSeconds);

public sealed record DirRow(DateTime Utc, string Name, long Bytes);

/// A sample every Interval of each running tracked process and of the sizes of the directories it is given
/// (resources.csv). It never sleeps: the rig calls Poll on every pass and the sampler answers only when one is due.
public sealed class ResourceSampler(IClock clock, IProcessStats stats, TimeSpan? interval = null)
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(60);
    public const string CsvHeader = "utc,kind,name,process,pid,workingSet,privateBytes,cpuSeconds,bytes";

    private readonly TimeSpan every = interval ?? DefaultInterval;
    private readonly List<TrackedProcess> processes = new();
    private readonly List<ResourceRow> rows = new();
    private readonly List<DirRow> dirs = new();
    private DateTime? last;

    public IReadOnlyList<TrackedProcess> Processes => processes;
    public IReadOnlyList<ResourceRow> Rows => rows;
    public IReadOnlyList<DirRow> Dirs => dirs;

    public TrackedProcess Track(string role, int number, int pid, DateTime startUtc, Func<bool> hasExited)
    {
        var tracked = new TrackedProcess(role, number, pid, startUtc, hasExited);
        processes.Add(tracked);
        return tracked;
    }

    /// The role's latest process played for the first time.
    public void MarkPlaying(string role, DateTime utc)
    {
        var latest = processes.Where(p => p.Role == role).MaxBy(p => p.Number);
        if (latest != null) latest.PlayingUtc ??= utc;
    }

    /// The server started a join point: every running process that began before it and has none yet gets this as its
    /// first.
    public void MarkJoinPoint(DateTime utc)
    {
        foreach (var p in processes)
            if (p.FirstJoinUtc == null && p.StartUtc <= utc && !p.HasExited())
                p.FirstJoinUtc = utc;
    }

    /// Samples when one is due and returns the new csv lines (none when it is not due).
    public IReadOnlyList<string> Poll(Func<IEnumerable<(string Name, long Bytes)>>? sizes = null)
    {
        var now = clock.UtcNow;
        if (last != null && now - last < every) return Array.Empty<string>();
        last = now;
        var lines = new List<string>();
        foreach (var p in processes)
        {
            if (p.HasExited()) continue;
            if (stats.Read(p.Pid) is not { } s) continue;
            rows.Add(new ResourceRow(now, p.Role, p.Number, p.Pid, s.WorkingSet, s.PrivateBytes, s.CpuSeconds));
            lines.Add(string.Join(",", Stamp(now), "process", p.Role, p.Number.ToString(CultureInfo.InvariantCulture),
                p.Pid.ToString(CultureInfo.InvariantCulture), s.WorkingSet.ToString(CultureInfo.InvariantCulture),
                s.PrivateBytes.ToString(CultureInfo.InvariantCulture),
                s.CpuSeconds.ToString("0.###", CultureInfo.InvariantCulture), ""));
        }

        if (sizes != null)
            foreach (var (name, bytes) in sizes())
            {
                dirs.Add(new DirRow(now, name, bytes));
                lines.Add(string.Join(",", Stamp(now), "dir", name, "", "", "", "", "",
                    bytes.ToString(CultureInfo.InvariantCulture)));
            }

        return lines;
    }

    private static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}

public sealed record Medians(long WorkingSet, long Private);

/// One process's figures. Baseline: the medians of its samples 60 to 180 s after its playing (after its start for the
/// server). Early and Late exist for a process that lived 30 minutes or more and saw a join point: the 10 minutes
/// after the first join point and the last 10 minutes, with their ratios (late over early).
public sealed record ProcessFigures(string Role, int Number, DateTime StartUtc, int Samples, Medians? Baseline,
    Medians? Early, Medians? Late, double? WorkingSetRatio, double? PrivateRatio);

/// The median baseline of a role's processes that started in one hour of the run (Hour counts from 0).
public sealed record HourBaseline(string Role, int Hour, int Processes, Medians Baseline);

public sealed record DirFigure(string Name, long Last, long Max);

/// The size of a sampled directory at the last sample of one hour of the run (Hour counts from 0).
public sealed record DirHour(string Name, int Hour, long Last);

public sealed record ResourceBlock(IReadOnlyList<ProcessFigures> Processes, IReadOnlyList<HourBaseline> Hours,
    IReadOnlyList<DirFigure> Dirs, IReadOnlyList<DirHour>? DirHours = null);

public static class ResourceSummary
{
    public static readonly TimeSpan BaselineFrom = TimeSpan.FromSeconds(60), BaselineTo = TimeSpan.FromSeconds(180);
    public static readonly TimeSpan LongRun = TimeSpan.FromMinutes(30), Window = TimeSpan.FromMinutes(10);

    public static ResourceBlock Of(ResourceSampler sampler, DateTime runStart)
    {
        var figures = new List<ProcessFigures>();
        var baselines = new List<(string Role, int Hour, Medians Baseline)>();
        foreach (var p in sampler.Processes)
        {
            var own = sampler.Rows.Where(r => r.Role == p.Role && r.Process == p.Number).OrderBy(r => r.Utc).ToList();
            if (own.Count == 0) continue;
            var from = p.Role == "server" ? p.StartUtc : p.PlayingUtc;
            Medians? baseline = from == null
                ? null
                : MediansOf(own.Where(r => r.Utc >= from + BaselineFrom && r.Utc <= from + BaselineTo));
            Medians? early = null, late = null;
            double? wsRatio = null, pbRatio = null;
            var first = own[0].Utc;
            var lastUtc = own[^1].Utc;
            if (lastUtc - first >= LongRun && p.FirstJoinUtc is { } join)
            {
                early = MediansOf(own.Where(r => r.Utc >= join && r.Utc <= join + Window));
                late = MediansOf(own.Where(r => r.Utc >= lastUtc - Window && r.Utc <= lastUtc));
                if (early != null && late != null)
                {
                    wsRatio = early.WorkingSet > 0 ? (double)late.WorkingSet / early.WorkingSet : null;
                    pbRatio = early.Private > 0 ? (double)late.Private / early.Private : null;
                }
            }

            figures.Add(new ProcessFigures(p.Role, p.Number, p.StartUtc, own.Count, baseline, early, late, wsRatio,
                pbRatio));
            if (baseline != null)
                baselines.Add((p.Role, (int)Math.Floor((p.StartUtc - runStart).TotalHours), baseline));
        }

        var hours = baselines.GroupBy(b => (b.Role, b.Hour)).OrderBy(g => g.Key.Role, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Hour)
            .Select(g => new HourBaseline(g.Key.Role, g.Key.Hour, g.Count(),
                new Medians(Median(g.Select(x => x.Baseline.WorkingSet)), Median(g.Select(x => x.Baseline.Private)))))
            .ToList();
        var dirs = sampler.Dirs.GroupBy(d => d.Name).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new DirFigure(g.Key, g.OrderBy(d => d.Utc).Last().Bytes, g.Max(d => d.Bytes))).ToList();
        var dirHours = sampler.Dirs.GroupBy(d => (d.Name, Hour: (int)Math.Floor((d.Utc - runStart).TotalHours)))
            .OrderBy(g => g.Key.Name, StringComparer.Ordinal).ThenBy(g => g.Key.Hour)
            .Select(g => new DirHour(g.Key.Name, g.Key.Hour, g.OrderBy(d => d.Utc).Last().Bytes)).ToList();
        return new ResourceBlock(figures, hours, dirs, dirHours);
    }

    private static Medians? MediansOf(IEnumerable<ResourceRow> rows)
    {
        var list = rows.ToList();
        return list.Count == 0
            ? null
            : new Medians(Median(list.Select(r => r.WorkingSet)), Median(list.Select(r => r.PrivateBytes)));
    }

    /// The middle value; the mean of the two middle values (rounded down) for an even count.
    public static long Median(IEnumerable<long> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return 0;
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : sorted[mid - 1] + (sorted[mid] - sorted[mid - 1]) / 2;
    }
}
