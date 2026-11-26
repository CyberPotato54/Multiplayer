using System.Globalization;
using System.Text.RegularExpressions;

namespace Multiplayer.Harness;

/// <summary>A server line with the rig's read time.</summary>
public sealed record TimedLine(DateTime Utc, string Text);

/// <summary>The server's clock stops (L501, L502) and slow passes (L508) in one hour of the run. ClockStops counts the
/// stops the server logged; StoppedSeconds and MaxStopSeconds sum and bound the stops whose end the server logged.
/// SlowLines counts the L508 lines and SlowPasses the passes over 50 ms they report.</summary>
public sealed record ServerHourFigure(int Hour, int ClockStops, double StoppedSeconds, double MaxStopSeconds,
    int SlowLines, int SlowPasses);

/// <summary>Reads the server's L501, L502 and L508 lines by hour of the run (solo sessions plan, section 3.6).
/// </summary>
public static class ServerHours
{
    private const string Stopped = "Clock stopped at tick ";
    private const string Ran = "Clock ran again at tick ";
    private const string Ended = "Clock stop ended at tick ";
    private const string Slow = "Timing: a server loop pass took ";

    private static readonly Regex After = new(@"after (\d+) ms", RegexOptions.CultureInvariant);

    private static readonly Regex Passes = new(@"since the last such line: (\d+)\)", RegexOptions.CultureInvariant);

    /// <summary>Whether the line is one of the three kinds the hourly table counts.</summary>
    public static bool Relevant(string text) =>
        text.StartsWith(Stopped, StringComparison.Ordinal) || text.StartsWith(Ran, StringComparison.Ordinal)
        || text.StartsWith(Ended, StringComparison.Ordinal) || text.StartsWith(Slow, StringComparison.Ordinal);

    public static IReadOnlyList<ServerHourFigure> Of(IReadOnlyList<TimedLine> lines, DateTime runStart)
    {
        var hours = new SortedDictionary<int, (int Stops, double Seconds, double Max, int Slow, int Passes)>();
        foreach (var line in lines)
        {
            var text = line.Text;
            var hour = Math.Max(0, (int)Math.Floor((line.Utc - runStart).TotalHours));
            var h = hours.GetValueOrDefault(hour);
            if (text.StartsWith(Stopped, StringComparison.Ordinal))
                h.Stops++;
            else if (text.StartsWith(Ran, StringComparison.Ordinal) || text.StartsWith(Ended, StringComparison.Ordinal))
            {
                var m = After.Match(text);
                if (!m.Success)
                    continue;
                var seconds = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;
                h.Seconds += seconds;
                h.Max = Math.Max(h.Max, seconds);
            }
            else if (text.StartsWith(Slow, StringComparison.Ordinal))
            {
                h.Slow++;
                var m = Passes.Match(text);
                if (m.Success)
                    h.Passes += int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            else
                continue;
            hours[hour] = h;
        }

        return hours.Select(kv => new ServerHourFigure(kv.Key, kv.Value.Stops, kv.Value.Seconds, kv.Value.Max,
            kv.Value.Slow, kv.Value.Passes)).ToList();
    }
}

/// <summary>A count with the median and the largest of its figures (seconds).</summary>
public sealed record KindFigure(int Count, double Median, double Max);

/// <summary>A role's fresh-process baseline in the hour, in MiB.</summary>
public sealed record RoleBaseline(string Role, long WorkingSetMiB, long PrivateMiB);

/// <summary>One hour of the soak. M1: per join, the sum of the other role's stops. M2: stops at autosaves. M3: stops at
/// join points and at quit saves. M5: join times of the hour's returns. StopShare: the largest role's share of its
/// playing time. TimerRate: the median of the 10-minute timer rates. World*: the largest world a join point wrote in
/// the hour and how many were written. Saved and History: the server's directories at the hour's last sample.</summary>
public sealed record SoakHour(int Hour, double PlayingSeconds, KindFigure M1, KindFigure M2, KindFigure M3JoinPoint,
    KindFigure M3QuitSave, double? StopShare, double? TimerRate, KindFigure M5, long? WorldMax, int WorldJoinPoints,
    long? Saved, long? History, IReadOnlyList<RoleBaseline> Baselines, int ClockStops, double StoppedSeconds,
    int SlowLines, int SlowPasses);

/// <summary>The hourly table and the growth lines for the lead.</summary>
public sealed record SoakTable(IReadOnlyList<SoakHour> Hours, IReadOnlyList<string> Growth);

/// <summary>The soak's hourly table (solo sessions plan, section 3.6): the feel figures cut by hour of the run, the
/// server's clock stops and slow passes, and the growth between the first and the last hour. The figures are the ones
/// FeelMetrics already measures; a hour that holds none stays a blank row.</summary>
public static class SoakHours
{
    private const string SavedDir = "server/Saved", HistoryDir = "server/history";

    /// <summary>The scenarios whose runs write the table: the soak and the hour-long pair run.</summary>
    public static bool Wanted(string scenario) => scenario is "solo-cycles" or "pair-long";

    private static string F1(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

    private static string Cell(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static double Median(IEnumerable<double> values)
    {
        var s = values.OrderBy(v => v).ToList();
        return s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    private static KindFigure Figure(IEnumerable<double> seconds)
    {
        var list = seconds.ToList();
        return list.Count == 0 ? new KindFigure(0, 0, 0) : new KindFigure(list.Count, Median(list), list.Max());
    }

    public static SoakTable Of(FeelReport feel, ResourceBlock? resources, IReadOnlyList<WorldSizeLine>? worlds)
    {
        if (feel.RunStart is not { } start)
            return new SoakTable([], []);
        int HourOf(DateTime utc) => Math.Max(0, (int)Math.Floor((utc - start).TotalHours));

        var written = (worlds ?? []).Where(w => w.Result == "written" && w.Utc != default).ToList();
        var serverHours = feel.ServerHours ?? [];
        var hourSet = new SortedSet<int>();
        foreach (var h in feel.M1.Select(m => HourOf(m.ConnectingUtc))) hourSet.Add(h);
        foreach (var h in feel.M2.Concat(feel.M3).Select(m => HourOf(m.Utc))) hourSet.Add(h);
        foreach (var h in feel.M3Share.Select(m => m.Hour)) hourSet.Add(h);
        foreach (var h in feel.M4Timer.Select(m => HourOf(m.From))) hourSet.Add(h);
        foreach (var h in feel.M5.Select(m => m.Hour)) hourSet.Add(h);
        foreach (var h in written.Select(w => HourOf(w.Utc))) hourSet.Add(h);
        foreach (var h in serverHours.Select(m => m.Hour)) hourSet.Add(h);
        foreach (var h in (resources?.Hours ?? []).Select(m => m.Hour)) hourSet.Add(h);
        foreach (var h in (resources?.DirHours ?? []).Select(m => m.Hour)) hourSet.Add(h);
        if (hourSet.Count == 0)
            return new SoakTable([], []);

        var rows = new List<SoakHour>();
        for (var hour = 0; hour <= hourSet.Max; hour++)
        {
            var shares = feel.M3Share.Where(m => m.Hour == hour).ToList();
            var rates = feel.M4Timer.Where(m => HourOf(m.From) == hour && m.Median != null)
                .Select(m => m.Median!.Value).ToList();
            var ownWorlds = written.Where(w => HourOf(w.Utc) == hour).ToList();
            long? Dir(string name) =>
                resources?.DirHours?.FirstOrDefault(d => d.Name == name && d.Hour == hour)?.Last;
            var server = serverHours.FirstOrDefault(m => m.Hour == hour);
            rows.Add(new SoakHour(hour, shares.Sum(m => m.PlayingSeconds),
                Figure(feel.M1.Where(m => HourOf(m.ConnectingUtc) == hour).Select(m => m.SumSeconds)),
                Figure(feel.M2.Where(m => HourOf(m.Utc) == hour).Select(m => m.Seconds)),
                Figure(feel.M3.Where(m => HourOf(m.Utc) == hour && m.Kind == "join point").Select(m => m.Seconds)),
                Figure(feel.M3.Where(m => HourOf(m.Utc) == hour && m.Kind == "quit save").Select(m => m.Seconds)),
                shares.Count == 0 ? null : shares.Max(m => m.Share),
                rates.Count == 0 ? null : Median(rates),
                Figure(feel.M5.Where(m => m.Hour == hour).Select(m => m.Seconds)),
                ownWorlds.Count == 0 ? null : ownWorlds.Max(w => w.WorldBytes), ownWorlds.Count,
                Dir(SavedDir), Dir(HistoryDir),
                (resources?.Hours ?? []).Where(m => m.Hour == hour).OrderBy(m => m.Role, StringComparer.Ordinal)
                .Select(m => new RoleBaseline(m.Role, m.Baseline.WorkingSet >> 20, m.Baseline.Private >> 20)).ToList(),
                server?.ClockStops ?? 0, server?.StoppedSeconds ?? 0, server?.SlowLines ?? 0, server?.SlowPasses ?? 0));
        }

        return new SoakTable(rows, GrowthOf(feel, resources, serverHours));
    }

    private static List<string> GrowthOf(FeelReport feel, ResourceBlock? resources,
        IReadOnlyList<ServerHourFigure> serverHours)
    {
        var lines = new List<string>();
        var joinHours = feel.M5.Select(m => m.Hour).Distinct().OrderBy(h => h).ToList();
        if (joinHours.Count >= 2)
        {
            var first = joinHours[0];
            var last = joinHours[^1];
            lines.Add($"M5 median join {F1(Median(feel.M5.Where(m => m.Hour == first).Select(m => m.Seconds)))} s " +
                      $"in hour {first}, {F1(Median(feel.M5.Where(m => m.Hour == last).Select(m => m.Seconds)))} s " +
                      $"in hour {last}");
        }

        foreach (var role in (resources?.Hours ?? []).GroupBy(h => h.Role).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var hours = role.OrderBy(h => h.Hour).ToList();
            if (hours.Count < 2)
                continue;
            var first = hours[0];
            var last = hours[^1];
            void Add(string what, long a, long b)
            {
                if (a > 0)
                    lines.Add($"M9 {role.Key} baseline {what} {a >> 20} MiB in hour {first.Hour}, {b >> 20} MiB in " +
                              $"hour {last.Hour} ({((double)b / a).ToString("F2", CultureInfo.InvariantCulture)} x)");
            }

            Add("working set", first.Baseline.WorkingSet, last.Baseline.WorkingSet);
            Add("private bytes", first.Baseline.Private, last.Baseline.Private);
        }

        if (feel.M7?.GrowthPerHour is { } growth)
        {
            var cap = feel.M7.HoursToCap is { } hoursToCap ? $", {F1(hoursToCap)} hours to the cap" : "";
            lines.Add($"M7 world bytes grow {growth.ToString("F0", CultureInfo.InvariantCulture)} a timer hour{cap}");
        }

        if (feel.ServerHours != null)
            lines.Add($"server: {serverHours.Sum(h => h.ClockStops)} clock stops, " +
                      $"{serverHours.Sum(h => h.SlowLines)} slow pass lines " +
                      $"({serverHours.Sum(h => h.SlowPasses)} passes over 50 ms)");
        return lines;
    }

    /// <summary>The table as text: a header, a line per hour, then the growth lines. Each figure is count/median/max in
    /// seconds; "-" stands for no figure.</summary>
    public static IEnumerable<string> Format(SoakTable table)
    {
        yield return "hour | playing s | m1 n/med/max | m2 autosave | m3 join point | m3 quit save | stop share % | " +
                     "timer rate/s | m5 join | world MiB (n) | saved MiB | history KiB | baseline ws/priv MiB | " +
                     "clock stops (s) | slow lines/passes";
        foreach (var h in table.Hours)
            yield return string.Join(" | ", h.Hour.ToString(CultureInfo.InvariantCulture),
                Cell(Math.Round(h.PlayingSeconds)), Cell(h.M1), Cell(h.M2), Cell(h.M3JoinPoint), Cell(h.M3QuitSave),
                h.StopShare is { } share ? Cell(share * 100) : "-", h.TimerRate is { } rate ? Cell(rate) : "-",
                Cell(h.M5),
                h.WorldMax is { } world ? $"{Cell(world / 1048576.0)} ({h.WorldJoinPoints})" : "-",
                h.Saved is { } saved ? Cell(saved / 1048576.0) : "-",
                h.History is { } history ? Cell(history / 1024.0) : "-",
                h.Baselines.Count == 0
                    ? "-"
                    : string.Join(" ", h.Baselines.Select(b => $"{b.Role} {b.WorkingSetMiB}/{b.PrivateMiB}")),
                $"{h.ClockStops} ({Cell(h.StoppedSeconds)})", $"{h.SlowLines}/{h.SlowPasses}");
        if (table.Growth.Count > 0)
            yield return "";
        foreach (var line in table.Growth)
            yield return line;
    }

    private static string Cell(KindFigure f) =>
        f.Count == 0 ? "-" : $"{f.Count}/{Cell(f.Median)}/{Cell(f.Max)}";
}
