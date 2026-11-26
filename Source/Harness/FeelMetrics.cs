using System.Globalization;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// <summary>What the feel figures read: each role's events, the server's lines and the Task 9 blocks.</summary>
public sealed record FeelFacts(
    IReadOnlyDictionary<string, IReadOnlyList<HarnessEvent>> Events,
    IReadOnlyList<string> ServerLines,
    IReadOnlyList<WorldSizeLine>? WorldSizes = null,
    ResourceBlock? Resources = null,
    IReadOnlyList<TimedLine>? ServerTimed = null,
    DateTime? RunStart = null);

/// <summary>M1: the in-player's stops around one join. Joiner: the role that connected.</summary>
public sealed record JoinStops(string Joiner, DateTime ConnectingUtc, int Count, double SumSeconds, double MaxSeconds,
    bool Ok);

/// <summary>M2 and M3: one stop matched to its cause. Kind is "autosave" or "join point". Cause: the cause of the
/// server's L503 line for the tick, when there is one.</summary>
public sealed record StopAt(string Role, int Timer, double Seconds, string Kind, string? Cause,
    DateTime Utc = default);

/// <summary>M5: one return's join time. Limit is 20 s after a quit save, else 60 s.</summary>
public sealed record JoinTime(string Role, DateTime ConnectingUtc, double Seconds, double Limit, int Hour);

/// <summary>M6: one stall. StopMax: the longest stop of the other roles that began in the stall; CatchUpSeconds: the
/// stalled role's first catch-up after it.</summary>
public sealed record StallFigure(string Role, int Seconds, double StopMax, double? CatchUpSeconds);

/// <summary>M7: the largest world, and the growth per hour of the timer when two join points exist.</summary>
public sealed record WorldFigure(long MaxBytes, double? GrowthPerHour, double? HoursToCap);

/// <summary>M3: one role's stops at autosaves and join points in one hour of the run, against its playing time in that
/// hour (hours with no playing time are left out).</summary>
public sealed record StopShareFigure(string Role, int Hour, double StoppedSeconds, double PlayingSeconds, double Share);

/// <summary>M4: one window between two readings of a map. MapPerTimer: map ticks per timer tick; RateLow and RateHigh:
/// the band its speed allows; WithinRate is null for a Mixed window (speed or rate changed in it).</summary>
public sealed record RateFigure(string Role, int MapId, int TimerFrom, int TimerTo, int Speed, double MapPerTimer,
    double RateLow, double RateHigh, bool? WithinRate, bool Mixed);

/// <summary>M4: the timer rate of one 10-minute bucket of one map's windows. Windows: those that hold no stop; Median:
/// the median timer ticks a second of them, null below the minimum count.</summary>
public sealed record TimerRateFigure(string Role, int MapId, DateTime From, int Windows, double? Median);

public sealed record FeelReport(
    IReadOnlyList<JoinStops> M1,
    IReadOnlyList<StopAt> M2,
    IReadOnlyList<StopAt> M3,
    IReadOnlyList<StopShareFigure> M3Share,
    IReadOnlyList<RateFigure> M4Windows,
    IReadOnlyList<TimerRateFigure> M4Timer,
    IReadOnlyList<JoinTime> M5,
    IReadOnlyList<StallFigure> M6,
    WorldFigure? M7,
    IReadOnlyList<string> Findings,
    DateTime? RunStart = null,
    IReadOnlyList<ServerHourFigure>? ServerHours = null);

/// <summary>M1 to M7 and M9 of the plan's section 4 (M8 is the hold check's leak). Every miss is a `feel:` finding;
/// none changes the result. The server's L501, L502 and L508 lines (clock stops and slow passes) come in as
/// FeelFacts.ServerTimed with the rig's read time and leave as FeelReport.ServerHours, the per-hour counts of the
/// soak table (SoakHours).</summary>
public static class FeelMetrics
{
    /// <summary>Each L503 line is paired with the started line before it. With no later started line to bound the
    /// search, an L503 more than this many ticks after the start is not taken for that join point: the upload of a
    /// large world can take that long (the server log of a held reload shows 48 to 51 ticks from start to completion,
    /// ledger A96's 850 to 1,199 ticks were gaps from the rig's console mark).</summary>
    private const int JoinPointGapTicks = 2000;

    private static string F1(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

    private static string D(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>The start of the run's hours: the rig's start when it gave one, else the first event of any role.
    /// Null when there is neither.</summary>
    private static DateTime? RunStartOf(FeelFacts f)
    {
        if (f.RunStart != null)
            return f.RunStart;
        var all = f.Events.Values.SelectMany(e => e).Select(e => e.Utc).ToList();
        return all.Count == 0 ? null : all.Min();
    }

    private static double Seconds(HarnessEvent e) =>
        double.TryParse(e.Get("seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 0;

    public static FeelReport Of(FeelFacts f)
    {
        var findings = new List<string>();
        var roles = f.Events.Keys.OrderBy(r => r, StringComparer.Ordinal).ToList();

        // M1.
        var m1 = new List<JoinStops>();
        foreach (var joiner in roles)
        {
            var events = f.Events[joiner];
            for (var i = 0; i < events.Count; i++)
            {
                // A join opens at `connecting`, or at the `rejoin` step of an in-process rejoin, which keeps the client
                // and writes no `connecting`.
                var rejoin = events[i].Name == "step" && events[i].Get("verb") == "rejoin"
                             && events[i].Get("ok") == "true";
                if (events[i].Name != "connecting" && !rejoin)
                    continue;
                var playingAt = events.Skip(i + 1).Select((e, k) => (e, k: k + i + 1))
                    .FirstOrDefault(x => x.e.Name == "playing");
                var playing = playingAt.e;
                if (playing == null)
                    continue;
                if (rejoin && events.Skip(i + 1).Take(playingAt.k - i - 1).Any(e => e.Name == "connecting"))
                    continue;
                var from = events[i].Utc;
                var to = playing.Utc.AddSeconds(FeelThresholds.JoinTailSeconds);
                var seconds = new List<double>();
                foreach (var other in roles.Where(r => r != joiner))
                    foreach (var s in f.Events[other].Where(e => e.Name == "stop"))
                    {
                        var start = s.Utc.AddSeconds(-Seconds(s));
                        if (start >= from && start <= to)
                            seconds.Add(Seconds(s));
                    }

                var sum = seconds.Sum();
                var max = seconds.Count == 0 ? 0 : seconds.Max();
                var ok = max <= FeelThresholds.StopSeconds && sum <= FeelThresholds.JoinStopSumSeconds;
                m1.Add(new JoinStops(joiner, from, seconds.Count, sum, max, ok));
                if (max > FeelThresholds.StopSeconds)
                    findings.Add($"feel: M1 stop {F1(max)} s at the join of {joiner} " +
                                 $"(threshold {FeelThresholds.StopSeconds:0} s)");
                if (sum > FeelThresholds.JoinStopSumSeconds)
                    findings.Add($"feel: M1 stops of {F1(sum)} s at the join of {joiner} " +
                                 $"(threshold {FeelThresholds.JoinStopSumSeconds:0} s)");
            }
        }

        // M2 and M3.
        var m2 = new List<StopAt>();
        var m3 = new List<StopAt>();
        var joinStopSeconds = new List<(string Role, DateTime Utc, double Seconds)>();
        var starts = HoldCheck.ReloadTicks(f.ServerLines);
        foreach (var role in roles)
        {
            var autosave = MarkTimers(f.Events[role], "MpTiming autosave at timer");
            var joinPoint = MarkTimers(f.Events[role], "MpTiming join point at timer");
            var quitSaves = QuitSaveTimers(f.Events[role]);
            foreach (var s in f.Events[role].Where(e => e.Name == "stop"))
            {
                var timer = s.GetInt("timer");
                if (timer == null)
                    continue;
                var seconds = Seconds(s);
                if (autosave.Contains(timer.Value))
                {
                    m2.Add(new StopAt(role, timer.Value, seconds, "autosave", CauseOf(f, starts, timer.Value),
                        s.Utc.AddSeconds(-seconds)));
                    joinStopSeconds.Add((role, s.Utc.AddSeconds(-seconds), seconds));
                    if (seconds > FeelThresholds.StopSeconds)
                        findings.Add($"feel: M2 stop {F1(seconds)} s at autosave {timer} " +
                                     $"(threshold {FeelThresholds.StopSeconds:0} s)");
                }
                else if (joinPoint.Contains(timer.Value))
                {
                    var kind = quitSaves.Contains(timer.Value) ? "quit save" : "join point";
                    m3.Add(new StopAt(role, timer.Value, seconds, kind, CauseOf(f, starts, timer.Value),
                        s.Utc.AddSeconds(-seconds)));
                    joinStopSeconds.Add((role, s.Utc.AddSeconds(-seconds), seconds));
                    if (seconds > FeelThresholds.StopSeconds)
                        findings.Add($"feel: M3 stop {F1(seconds)} s at {kind} {timer} " +
                                     $"(threshold {FeelThresholds.StopSeconds:0} s)");
                }
            }
        }

        var m3Share = Shares(f, roles, joinStopSeconds, findings);

        // M4.
        var m4Windows = new List<RateFigure>();
        var m4Timer = new List<TimerRateFigure>();
        foreach (var role in roles)
            Rates(role, f.Events[role], m4Windows, m4Timer, findings);

        // M5.
        var m5 = JoinTimes(f, roles, findings);

        // M6.
        var m6 = Stalls(f, roles, findings);

        // M7.
        var m7 = World(f, findings);

        // M9.
        if (f.Resources != null)
            Memory(f.Resources, findings);

        var runStart = RunStartOf(f);
        var serverHours = f.ServerTimed == null || runStart == null
            ? null
            : ServerHours.Of(f.ServerTimed, runStart.Value);
        return new FeelReport(m1, m2, m3, m3Share, m4Windows, m4Timer, m5, m6, m7, findings, runStart, serverHours);
    }

    private static HashSet<int> MarkTimers(IReadOnlyList<HarnessEvent> events, string prefix)
    {
        var set = new HashSet<int>();
        foreach (var e in events)
        {
            if (e.Name != "logmark")
                continue;
            var text = e.Get(EventLine.TextKey);
            if (text == null || !text.Contains(prefix, StringComparison.Ordinal))
                continue;
            var t = LogMarks.TimerOf(text);
            if (t != null)
                set.Add(t.Value);
        }
        return set;
    }

    /// <summary>The timers of the join point marks that follow a `Quit save: asked the server` mark of the role, with
    /// no other join point mark between the two: the join point a quit save asked for.</summary>
    private static HashSet<int> QuitSaveTimers(IReadOnlyList<HarnessEvent> events)
    {
        var set = new HashSet<int>();
        var requested = false;
        foreach (var e in events)
        {
            if (e.Name == "connecting" || e.Name == "done")
                requested = false;
            if (e.Name != "logmark")
                continue;
            var text = e.Get(EventLine.TextKey);
            if (text == null)
                continue;
            if (text.Contains("Quit save: asked the server", StringComparison.Ordinal))
                requested = true;
            else if (text.Contains("Quit save: ended as", StringComparison.Ordinal)
                     && !text.Contains("Quit save: ended as Done", StringComparison.Ordinal)
                     && !text.Contains("Quit save: ended as OtherIssuer", StringComparison.Ordinal))
                requested = false;
            else if (text.Contains("MpTiming join point at timer", StringComparison.Ordinal))
            {
                if (requested && LogMarks.TimerOf(text) is { } t)
                    set.Add(t);
                requested = false;
            }
        }
        return set;
    }

    /// <summary>The cause of the join point whose start is `start`: the first L503 line at or after the start that
    /// comes before the next started tick. The client's stop timer is the start tick, and L503 carries the completion
    /// tick.</summary>
    private static string? CauseOf(FeelFacts f, List<int> starts, int start)
    {
        var next = starts.Where(t => t > start).Select(t => (int?)t).FirstOrDefault() ?? int.MaxValue;
        return f.WorldSizes?.Where(w => w.Tick >= start && w.Tick < next
                                        && (next != int.MaxValue || w.Tick - start <= JoinPointGapTicks))
            .OrderBy(w => w.Tick).FirstOrDefault()?.Cause;
    }

    // M3: the stops at join points as a share of the role's playing time in each hour of the run.
    private static List<StopShareFigure> Shares(FeelFacts f, List<string> roles,
        List<(string Role, DateTime Utc, double Seconds)> stops, List<string> findings)
    {
        var result = new List<StopShareFigure>();
        if (RunStartOf(f) is not { } runStart)
            return result;
        foreach (var role in roles)
        {
            var events = f.Events[role];
            var playing = new Dictionary<int, double>();
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].Name != "playing")
                    continue;
                var end = events.Skip(i + 1)
                              .FirstOrDefault(e => e.Name == "playing" || e.Name == "connecting" || e.Name == "done")
                              ?.Utc
                          ?? events[^1].Utc;
                for (var t = events[i].Utc; t < end;)
                {
                    var hour = (int)((t - runStart).TotalHours);
                    var next = runStart.AddHours(hour + 1);
                    var stop = next < end ? next : end;
                    playing[hour] = playing.GetValueOrDefault(hour) + (stop - t).TotalSeconds;
                    t = stop;
                }
            }

            foreach (var (hour, seconds) in playing.OrderBy(kv => kv.Key))
            {
                if (seconds <= 0)
                    continue;
                var stopped = stops.Where(s => s.Role == role && (int)((s.Utc - runStart).TotalHours) == hour)
                    .Sum(s => s.Seconds);
                var share = stopped / seconds;
                result.Add(new StopShareFigure(role, hour, stopped, seconds, share));
                if (seconds >= FeelThresholds.ShareMinPlayingSeconds && share > FeelThresholds.StopShare)
                    findings.Add($"feel: M3 {role}'s stops took {D(share * 100, "F1")} % of its playing time in " +
                                 $"hour {hour} (threshold {D(FeelThresholds.StopShare * 100, "0")} %)");
            }
        }
        return result;
    }

    private static void Rates(string role, IReadOnlyList<HarnessEvent> events, List<RateFigure> figures,
        List<TimerRateFigure> timerFigures, List<string> findings)
    {
        var windows = RateSeries.Of(role, events);
        if (windows.Count == 0)
            return;

        foreach (var w in windows)
            figures.Add(new RateFigure(role, w.MapId, w.TimerFrom, w.TimerTo, w.Speed, w.MapPerTimer, w.RateLow,
                w.RateHigh, w.WithinRate, w.Mixed));

        var reported = new HashSet<int>();
        foreach (var w in windows.Where(w => w.WithinRate == false))
            if (reported.Add(w.MapId))
            {
                var count = windows.Count(x => x.MapId == w.MapId && x.WithinRate == false);
                findings.Add($"feel: M4 {role} map {w.MapId} ran {D(w.MapPerTimer, "F2")} map ticks a timer tick at " +
                             $"speed {w.Speed} between timers {w.TimerFrom} and {w.TimerTo}, outside " +
                             $"{D(w.RateLow, "0.##")} to {D(w.RateHigh, "0.##")} ({count} windows)");
            }

        // The timer rate is the same for every map, so the lowest map's buckets give the findings. A window that
        // holds a stop is left out of its bucket, and the bucket keeps its other windows.
        var firstMap = windows.Min(w => w.MapId);
        foreach (var map in windows.GroupBy(w => w.MapId).OrderBy(g => g.Key))
        {
            var own = map.ToList();
            var start = own[0].From;
            foreach (var group in own.GroupBy(w => (int)((w.From - start).Ticks / FeelThresholds.RateWindow.Ticks))
                         .OrderBy(g => g.Key))
            {
                var kept = group.Where(w => !w.HoldsStop).ToList();
                var from = start.AddTicks(group.Key * FeelThresholds.RateWindow.Ticks);
                double? median = kept.Count >= FeelThresholds.RateWindowMinReadings
                    ? Median(kept.Select(w => w.TimerPerSecond))
                    : null;
                timerFigures.Add(new TimerRateFigure(role, map.Key, from, kept.Count, median));
                if (map.Key == firstMap && median < FeelThresholds.TimerRateMin)
                    findings.Add($"feel: M4 {role}'s timer ran {F1(median.Value)} a second in the 10 minutes from " +
                                 $"{from.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} " +
                                 $"(threshold {D(FeelThresholds.TimerRateMin, "0")})");
            }
        }
    }

    /// <summary>The times of the logmark events, over every role, whose text holds one of the needles.</summary>
    private static IEnumerable<DateTime> MarkTimes(FeelFacts f, params string[] needles) =>
        f.Events.Values.SelectMany(e => e).Where(e => e.Name == "logmark")
            .Where(e => e.Get(EventLine.TextKey) is { } t && needles.Any(n => t.Contains(n, StringComparison.Ordinal)))
            .Select(e => e.Utc);

    /// <summary>Another client logs the same join point a moment after the quitting client's own end line.</summary>
    private static readonly TimeSpan SameJoinPoint = TimeSpan.FromSeconds(2);

    private static List<JoinTime> JoinTimes(FeelFacts f, List<string> roles, List<string> findings)
    {
        var runStart = RunStartOf(f) ?? DateTime.MinValue;
        var quits = MarkTimes(f, "Quit save: ended as Done").OrderBy(u => u).ToList();
        var joinPoints = MarkTimes(f, "MpTiming join point at timer", "MpTiming autosave at timer").ToList();
        var result = new List<JoinTime>();
        foreach (var role in roles)
        {
            var events = f.Events[role];
            var returned = false;
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].Name != "connecting")
                    continue;
                var playing = events.Skip(i + 1).FirstOrDefault(e => e.Name == "playing");
                var isReturn = returned;
                returned = true;
                if (!isReturn || playing == null)
                    continue;
                var seconds = (playing.Utc - events[i].Utc).TotalSeconds;
                // The 20 s limit holds when the last join point before the return is a quit save, whoever made it.
                var connecting = events[i].Utc;
                var quit = quits.Where(u => u <= connecting).Select(u => (DateTime?)u).LastOrDefault();
                var afterQuit = quit != null
                                && !joinPoints.Any(u => u > quit.Value + SameJoinPoint && u <= connecting);
                var limit = afterQuit ? FeelThresholds.JoinAfterQuitSaveSeconds : FeelThresholds.JoinAfterReplaySeconds;
                var hour = (int)((connecting - runStart).TotalHours);
                result.Add(new JoinTime(role, connecting, seconds, limit, hour));
                if (seconds > limit)
                    findings.Add($"feel: M5 join of {role} took {F1(seconds)} s (threshold {D(limit, "0")} s)");
            }
        }

        if (result.Count > 0)
        {
            var first = result.Min(j => j.Hour);
            var last = result.Max(j => j.Hour);
            if (last > first)
            {
                var early = Median(result.Where(j => j.Hour == first).Select(j => j.Seconds));
                var late = Median(result.Where(j => j.Hour == last).Select(j => j.Seconds));
                var limit = early * FeelThresholds.JoinGrowthFactor + FeelThresholds.JoinGrowthSeconds;
                if (late > limit)
                    findings.Add($"feel: M5 the median join in hour {last} is {F1(late)} s against {F1(early)} s in " +
                                 $"hour {first} (threshold {F1(limit)} s)");
            }
        }
        return result;
    }

    private static double Median(IEnumerable<double> values)
    {
        var s = values.OrderBy(v => v).ToList();
        return s.Count == 0 ? 0 : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    private static List<StallFigure> Stalls(FeelFacts f, List<string> roles, List<string> findings)
    {
        var result = new List<StallFigure>();
        foreach (var role in roles)
        {
            var events = f.Events[role];
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].Name != "stall")
                    continue;
                var seconds = events[i].GetInt("seconds") ?? 0;
                var from = events[i].Utc;
                var to = from.AddSeconds(seconds);
                var stopMax = 0.0;
                foreach (var other in roles.Where(r => r != role))
                    foreach (var s in f.Events[other].Where(e => e.Name == "stop"))
                    {
                        var start = s.Utc.AddSeconds(-Seconds(s));
                        if (start >= from && start <= to)
                            stopMax = Math.Max(stopMax, Seconds(s));
                    }

                var catchUp = events.Skip(i + 1).FirstOrDefault(e => e.Name == "catchup");
                double? catchUpSeconds = catchUp == null ? null : Seconds(catchUp);
                result.Add(new StallFigure(role, seconds, stopMax, catchUpSeconds));
                if (stopMax > FeelThresholds.StallStopSeconds)
                    findings.Add($"feel: M6 stop {F1(stopMax)} s during the stall of {role} " +
                                 $"(threshold {FeelThresholds.StallStopSeconds:0} s)");
                if (catchUpSeconds > FeelThresholds.CatchUpSeconds)
                    findings.Add($"feel: M6 catch-up of {role} took {F1(catchUpSeconds.Value)} s after a " +
                                 $"{seconds} s stall (threshold {FeelThresholds.CatchUpSeconds:0} s)");
            }
        }
        return result;
    }

    private static WorldFigure? World(FeelFacts f, List<string> findings)
    {
        var worlds = f.WorldSizes?.Where(w => w.Result == "written").OrderBy(w => w.Tick).ToList();
        if (worlds == null || worlds.Count == 0)
            return null;
        var max = worlds.Max(w => w.WorldBytes);
        if (max >= FeelThresholds.WorldBytesFlag)
            findings.Add($"feel: M7 world of {(max / 1048576.0).ToString("F1", CultureInfo.InvariantCulture)} MiB " +
                         $"(threshold {FeelThresholds.WorldBytesFlag / 1048576} MiB)");

        double? growth = null;
        double? hours = null;
        var first = worlds[0];
        var last = worlds[^1];
        if (last.Tick > first.Tick)
        {
            growth = (last.WorldBytes - first.WorldBytes) * (double)FeelThresholds.TicksPerHour
                     / (last.Tick - first.Tick);
            if (growth > 0)
                hours = (FeelThresholds.WorldBytesCap - last.WorldBytes) / growth;
        }
        return new WorldFigure(max, growth, hours);
    }

    private static void Memory(ResourceBlock r, List<string> findings)
    {
        var leak = D(FeelThresholds.MemoryLeakRatio, "0.##");
        var growth = D(FeelThresholds.MemoryGrowthRatio, "0.##");
        foreach (var p in r.Processes)
        {
            if (p.WorkingSetRatio > FeelThresholds.MemoryLeakRatio)
                findings.Add($"feel: M9 {p.Role} process {p.Number} working set grew " +
                             $"{D(p.WorkingSetRatio.Value, "F2")} x (threshold {leak} x)");
            if (p.PrivateRatio > FeelThresholds.MemoryLeakRatio)
                findings.Add($"feel: M9 {p.Role} process {p.Number} private bytes grew " +
                             $"{D(p.PrivateRatio.Value, "F2")} x (threshold {leak} x)");
            if (p.Role == "server")
            {
                var biggest = new[] { p.Baseline, p.Early, p.Late }.Where(m => m != null)
                    .Select(m => Math.Max(m!.WorkingSet, m.Private)).DefaultIfEmpty(0).Max();
                if (biggest > FeelThresholds.ServerBytes)
                    findings.Add($"feel: M9 the server held {biggest / 1048576} MiB " +
                                 $"(threshold {FeelThresholds.ServerBytes / 1048576} MiB)");
            }
        }

        foreach (var group in r.Hours.GroupBy(h => h.Role))
        {
            var hours = group.OrderBy(h => h.Hour).ToList();
            if (hours.Count < 2)
                continue;
            var first = hours[0];
            var last = hours[^1];
            if (first.Baseline.WorkingSet > 0
                && last.Baseline.WorkingSet > first.Baseline.WorkingSet * FeelThresholds.MemoryGrowthRatio)
                findings.Add($"feel: M9 {group.Key}'s fresh-process working set grew from " +
                             $"{first.Baseline.WorkingSet / 1048576} MiB in hour {first.Hour} to " +
                             $"{last.Baseline.WorkingSet / 1048576} MiB in hour {last.Hour} (threshold {growth} x)");
            if (first.Baseline.Private > 0
                && last.Baseline.Private > first.Baseline.Private * FeelThresholds.MemoryGrowthRatio)
                findings.Add($"feel: M9 {group.Key}'s fresh-process private bytes grew from " +
                             $"{first.Baseline.Private / 1048576} MiB in hour {first.Hour} to " +
                             $"{last.Baseline.Private / 1048576} MiB in hour {last.Hour} (threshold {growth} x)");
        }
    }
}
