using System.Globalization;
using System.Text.RegularExpressions;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// <summary>A save hash pair the rig asked for while a colony was away: the hash files of `Role` at TickA and TickB,
/// read for the elements of map MapId. Required: the row's proof rests on the pair, so a pair H4 cannot judge because
/// it lies outside the absence or lacks the reloads is missing, not skipped, and the run is inconclusive. A pair with no
/// pause or a late pause stays skipped, since H1 fails the run for that; a late pause fails H1 only past 360 timers
/// after the leave, so a Required pair needs TickA more than 360 timers after the leave (HELD: about 1,200).
/// </summary>
public sealed record HeldHash(string Role, int MapId, int TickA, int TickB, bool Required = false);

/// <summary>What the hold check reads. Digests: each role's digest lines in file order. Events: each role's events.
/// OwnMaps: the map ids of each role's colony. SpeedSteps: the absolute timers of each role's own-map speed
/// steps (SpeedTimers). PlanEnd: the timer at which the plan ends.
/// ReadSha: the elements of `save-&lt;tick&gt;.sha` in a role's harness folder, or null when the file is missing.</summary>
public sealed record HoldFacts(
    IReadOnlyDictionary<string, IReadOnlyList<string>> Digests,
    IReadOnlyList<string> ServerLines,
    IReadOnlyDictionary<string, IReadOnlyList<HarnessEvent>> Events,
    IReadOnlyDictionary<string, IReadOnlyList<int>> OwnMaps,
    IReadOnlyDictionary<string, IReadOnlyList<int>> SpeedSteps,
    int PlanEnd,
    IReadOnlyList<HeldHash> Held,
    Func<string, int, IReadOnlyList<KeyValuePair<string, string>>?> ReadSha);

/// <summary>One map in one absence. Left: the timer of the role's last level 0 digest line before it left. Back: the
/// timer of the `playing` event of its return. PausedAt: the tick of the server's pause line (L425), null when there
/// was none; a leave pause can come before Left, from the role's `quit-save` step on. Leak (M8): PausedAt minus the later of Left and the first `playing` timer of an empty gap, clamped at 0
/// when the pause precedes that base tick.</summary>
public sealed record HoldFigure(string Role, int MapId, int Left, int Back, int? PausedAt, int? Leak);

/// <summary>Violations fail the check. Skipped: held hashes outside the absence or without the reloads that make them a
/// test. Missing: held hashes the rig asked for whose file was never written or holds no element of the map, or a
/// Required pair outside the absence or without the reloads, so H4 could not run (the runner can make them
/// inconclusive).</summary>
public sealed record HoldResult(IReadOnlyList<string> Violations, IReadOnlyList<HoldFigure> Figures,
    IReadOnlyList<string> Skipped, IReadOnlyList<string> Missing);

/// <summary>The hold check (solo sessions plan, Task 10): while a role is away, the server pauses its colony's maps
/// within 360 timer ticks (H1; a hold, start or leave pause, the last from the role's quit-save step on), they do not advance except across a join point reload (H2, H2r), they run again after
/// the role returns (H3), and a held map's save hash does not change across reloads (H4).
/// The digests are read as level 0 lines at every timer (or at a fixed stride); a leave is a break in a role's own
/// digest, where the next line is not above the last or lies more than twice the usual stride beyond it. A break is an
/// absence when the `playing` event that closes it follows a `connecting` (AbsencesOf).</summary>
public static class HoldCheck
{
    public const int ResumeWindow = 1200;

    private static readonly Regex Pause = new(
        @"Offline: sent a pause for map (\d+) of faction -?\d+ at tick (\d+) \(([^)]*)\)",
        RegexOptions.CultureInvariant);

    private const string JoinPointPrefix = "Join point started at tick ";

    // From: where the pause window starts. It is the timer of the role's last `quit-save` event of the session it left
    // (at or below Left and at or above that session's last `playing` timer), else Left. Item 4 part 3: the last
    // player's quit request holds their colony at once, so its leave pause comes before their last digest line.
    private sealed record Absence(string Role, int Left, int Back, int From);

    private sealed record Line(int Timer, IReadOnlyDictionary<int, int> Maps);

    public static HoldResult Of(HoldFacts f)
    {
        var violations = new List<string>();
        var figures = new List<HoldFigure>();
        var skipped = new List<string>();
        var missing = new List<string>();

        var lines = new Dictionary<string, List<Line>>();
        foreach (var (role, text) in f.Digests)
            lines[role] = ParseDigest(text);

        var absences = new List<Absence>();
        foreach (var role in f.Digests.Keys.OrderBy(r => r, StringComparer.Ordinal))
            absences.AddRange(AbsencesOf(role, lines[role], f.Events.TryGetValue(role, out var ev) ? ev : []));

        var reloads = ReloadTicks(f.ServerLines);
        var pauses = new List<(int Map, int Tick, string Reason)>();
        foreach (var text in f.ServerLines)
        {
            var m = Pause.Match(text);
            if (m.Success)
                pauses.Add((Int(m.Groups[1].Value), Int(m.Groups[2].Value), m.Groups[3].Value));
        }

        // Map ticks at each timer over both digests; the first role in name order wins a timer.
        var series = new Dictionary<int, SortedDictionary<int, int>>();
        foreach (var role in lines.Keys.OrderBy(r => r, StringComparer.Ordinal))
            foreach (var line in lines[role])
                foreach (var (map, ticks) in line.Maps)
                {
                    if (!series.TryGetValue(map, out var s))
                        series[map] = s = new SortedDictionary<int, int>();
                    s.TryAdd(line.Timer, ticks);
                }

        var paused = new Dictionary<(Absence, int), int?>();
        foreach (var abs in absences)
        {
            var maps = f.OwnMaps.TryGetValue(abs.Role, out var own) ? own : [];
            var empty = IsEmpty(abs, absences, f.Digests.Keys);
            var firstPlayer = absences.Where(a => a.Role != abs.Role && a.Left <= abs.Left && abs.Left < a.Back)
                .Select(a => a.Back).Append(abs.Back).Min();
            var baseTick = empty ? Math.Max(abs.Left, firstPlayer) : abs.Left;

            foreach (var map in maps)
            {
                int? p = null;
                // Only a hold, a start or a leave pause counts; a reassert is not a pause of the colony. It lies from
                // the leave (from the quit-save step for a leave pause that the quit request made) to the return, or
                // a little past it: a rejoin into an empty server stands at the return timer until the clock moves, so
                // its pause comes at the return tick or a few ticks after. H1 judges lateness. A pause before Left
                // gives leak 0.
                foreach (var pause in pauses)
                    if (pause.Map == map && pause.Tick >= abs.From
                        && pause.Tick <= Math.Max(abs.Back, abs.Left + FeelThresholds.HoldLeakTicks)
                        && (pause.Reason == "hold" || pause.Reason == "start" || pause.Reason == "leave"))
                    {
                        p = pause.Tick;
                        break;
                    }
                paused[(abs, map)] = p;

                // On an empty server the server sends the hold pause when the next player connects, a little before
                // that player's first `playing`; the figure is then 0, not a negative leak.
                int? leak = p == null ? null : Math.Max(0, p.Value - baseTick);
                figures.Add(new HoldFigure(abs.Role, map, abs.Left, abs.Back, p, leak));

                // H1.
                if (p == null)
                    violations.Add($"H1: map {map} had no pause between {abs.Left} and {abs.Back}");
                else if (leak > FeelThresholds.HoldLeakTicks)
                    violations.Add($"H1: map {map} paused at {p}, {leak} timer ticks after {baseTick}");

                var from = p ?? baseTick;
                if (!series.TryGetValue(map, out var ticks))
                    ticks = new SortedDictionary<int, int>();
                var inside = reloads.Where(s => s > from && s < abs.Back).ToList();

                // H2 and H2r.
                foreach (var s in inside)
                    if (ticks.TryGetValue(s - 1, out var before) && ticks.TryGetValue(s, out var after)
                        && before != after)
                        violations.Add(after == before + 1
                            ? $"H2r: map {map} rose from {before} to {after} across the join point at {s}"
                            : $"H2: map {map} advanced at timer {s} while its colony was away");

                // A running map changes at every line, so each stretch between reloads reports its first change and
                // counts the rest.
                var stretch = -1;
                int? reference = null;
                int? firstAt = null;
                var more = 0;
                void Flush()
                {
                    if (firstAt == null)
                        return;
                    violations.Add($"H2: map {map} advanced at timer {firstAt} while its colony was away" +
                                   (more > 0 ? $" (and {more} more lines)" : ""));
                    firstAt = null;
                    more = 0;
                }

                foreach (var (t, value) in ticks)
                {
                    if (t <= from || t >= abs.Back)
                        continue;
                    var index = inside.Count(s => s <= t);
                    if (index != stretch)
                    {
                        // A step across a reload tick was reported above, the first line of a stretch is its reference.
                        Flush();
                        stretch = index;
                        reference = value;
                        continue;
                    }
                    if (value != reference)
                    {
                        if (firstAt == null)
                            firstAt = t;
                        else
                            more++;
                        reference = value;
                    }
                }
                Flush();

                // H3.
                if (f.SpeedSteps.TryGetValue(abs.Role, out var steps))
                {
                    var step = steps.Where(t => t >= abs.Back).Select(t => (int?)t).FirstOrDefault();
                    if (step == null)
                        skipped.Add($"H3 skipped: map {map}, no own-map speed step of {abs.Role} within the plan " +
                                    $"after {abs.Back}");
                    else if (step + ResumeWindow > f.PlanEnd)
                        skipped.Add($"H3 skipped: map {map}, the plan of {abs.Role} ends before {ResumeWindow} " +
                                    $"timers after its speed step at {step}");
                    else
                    {
                        var window = ticks.Where(kv => kv.Key >= step && kv.Key <= step + ResumeWindow).ToList();
                        if (window.Count > 0 && window.All(kv => kv.Value == window[0].Value))
                            violations.Add($"H3: map {map} did not run in the {ResumeWindow} timers after the speed " +
                                           $"step at {step}");
                    }
                }
            }
        }

        // H4.
        foreach (var h in f.Held)
        {
            var abs = absences.FirstOrDefault(a => f.OwnMaps.TryGetValue(a.Role, out var m) && m.Contains(h.MapId)
                && PausedOf(paused, a, h.MapId) is { } p && p < h.TickA && h.TickB < a.Back);
            var label = $"held hash of {h.Role} for map {h.MapId} at {h.TickA} and {h.TickB}";
            // A required pair that cannot be judged for a reason H1 does not judge (outside the absence, the reloads
            // missing) is missing: the row's proof did not run. A missing or late pause stays skipped for every pair,
            // because H1 already fails the run for it, and a missing entry would turn that `fail hold` into
            // `inconclusive hold-missing` (Verdict.Decide looks at inconclusive reasons first).
            void Skip(string why, bool h1Judges = false)
            {
                if (h.Required && !h1Judges)
                    missing.Add($"H4 missing: {why}, and the row requires the pair");
                else
                    skipped.Add($"H4 skipped: {why}");
            }

            if (abs == null)
            {
                // An absence that holds both hashes but had no pause, or paused only after the first hash, is no
                // absence H4 can start from.
                var inside = absences.Where(a => f.OwnMaps.TryGetValue(a.Role, out var m) && m.Contains(h.MapId)
                    && a.Left < h.TickA && h.TickB < a.Back).ToList();
                var unpaused = inside.Any(a => PausedOf(paused, a, h.MapId) == null);
                var late = inside.Select(a => PausedOf(paused, a, h.MapId)).FirstOrDefault(p => p != null);
                if (unpaused)
                    Skip($"{label} lies inside the absence of the colony, which had no pause (L425)", h1Judges: true);
                else if (late != null)
                    Skip($"{label} lies inside the absence of the colony, before its pause at {late}", h1Judges: true);
                else
                    Skip($"{label} lies outside the absence of the colony");
                continue;
            }
            var pt = PausedOf(paused, abs, h.MapId)!.Value;
            if (!reloads.Any(s => s > pt && s < h.TickA) || !reloads.Any(s => s > h.TickA && s < h.TickB))
            {
                Skip($"{label} lacks a join point reload before and between them");
                continue;
            }
            var a = f.ReadSha(h.Role, h.TickA);
            var b = f.ReadSha(h.Role, h.TickB);
            if (a == null || b == null)
            {
                missing.Add($"H4 missing: {label} has no hash file for {(a == null ? h.TickA : h.TickB)}");
                continue;
            }
            var prefix = "maps/" + h.MapId.ToString(CultureInfo.InvariantCulture) + "/";
            var mapA = OfMap(a, prefix);
            var mapB = OfMap(b, prefix);
            // Two empty element sets compare equal and prove nothing (a hash file that keys the map otherwise). A map
            // present in one file only is a change, which Differs reports as a violation.
            if (mapA.Count == 0 && mapB.Count == 0)
            {
                missing.Add($"H4 missing: {label} has no {prefix} element in save-{h.TickA} or save-{h.TickB}");
                continue;
            }
            foreach (var path in SaveHashes.Differs(mapA, mapB, NoIgnores))
                violations.Add($"H4: {path} differs between save-{h.TickA} and save-{h.TickB} of {h.Role}");
        }

        return new HoldResult(violations, figures, skipped, missing);
    }

    /// <summary>The absolute timers of one role's own-map speed steps, for H3. It follows the driver's cursor
    /// (PlanRunner): a `playing` step fires at the previous step's finish and a `tick ==` step is a tick verb taken
    /// out of the sequence (SkipTickSteps), so neither moves it. `timer &gt;=` moves it to the later of itself and
    /// the number (StartShift has moved that by the seed's start), and `timer +=` adds to it, counting from the
    /// step before (timerBaseline). The cursor starts at the timer of the process's first `playing` event, so the
    /// figure is within a few ticks of the real one. A restart plan runs in the next process of the role, found by
    /// the `done` events that end each process. Only a speed step with a map argument counts, and only for a map
    /// in OwnMaps or `colony`; a plan that never played gives no timers.</summary>
    public static IReadOnlyList<int> SpeedTimers(IReadOnlyList<Plan> plans, IReadOnlyList<HarnessEvent> events,
        IReadOnlyList<int> ownMaps)
    {
        var segments = new List<List<HarnessEvent>> { new() };
        foreach (var e in events)
        {
            segments[^1].Add(e);
            if (e.Name == "done")
                segments.Add(new List<HarnessEvent>());
        }

        var timers = new List<int>();
        for (var k = 0; k < plans.Count && k < segments.Count; k++)
        {
            var start = segments[k].Where(e => e.Name == "playing").Select(e => e.GetInt("timer"))
                .FirstOrDefault(t => t != null);
            if (start is not { } playedAt)
                continue;
            var at = playedAt;
            foreach (var step in plans[k].Steps)
            {
                switch (step.Condition.Kind)
                {
                    case ConditionKind.TimerAtLeast:
                        at = Math.Max(at, step.Condition.Number);
                        break;
                    case ConditionKind.TimerAfter:
                        at += step.Condition.Number;
                        break;
                }

                if (step.Verb == "speed" && step.Args.Count >= 2 && step.Args[0] != "0"
                    && (step.Args[1] == "colony" || int.TryParse(step.Args[1], NumberStyles.None,
                        CultureInfo.InvariantCulture, out var map) && ownMaps.Contains(map)))
                    timers.Add(at);
            }
        }

        timers.Sort();
        return timers;
    }

    private static int? PausedOf(Dictionary<(Absence, int), int?> paused, Absence a, int map) =>
        paused.TryGetValue((a, map), out var p) ? p : null;

    private static readonly SaveIgnoreList NoIgnores = SaveIgnoreList.Parse("");

    private static List<KeyValuePair<string, string>> OfMap(IReadOnlyList<KeyValuePair<string, string>> all,
        string prefix) => all.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    /// <summary>True when every other role was away at the absence's Left, so the server clock stood still. With no
    /// other role the gap has no other player to count and is not empty.</summary>
    private static bool IsEmpty(Absence abs, List<Absence> all, IEnumerable<string> roles)
    {
        var others = roles.Where(r => r != abs.Role).ToList();
        return others.Count > 0
               && others.All(r => all.Any(a => a.Role == r && a.Left <= abs.Left && abs.Left < a.Back));
    }

    /// <summary>A `playing` event. Return: a `connecting` came since the previous `playing` event (or before the
    /// first). Rejoin: a `rejoin` step that ran came since the previous one.</summary>
    private readonly record struct PlayingEvent(int Timer, bool Return, bool Rejoin);

    /// <summary>The absences of one role, from the breaks of its digest and its `playing` events. Each role writes this
    /// grammar (PlanRunner.EdgeEvents, and the rig's rejoin, restart, lag and second-colony runs), with C for
    /// `connecting`, p(P) for `playing timer=P`, R for a `rejoin` step that ran, D for `done`, and a break as the class
    /// summary defines it:
    /// - Join: C, the replay lines from the join point it loads to P - 1, p(P). The run's first join opens the digest
    ///   and closes no break.
    /// - In-process rejoin: R (none when the desync window resyncs or the server asks for a rejoin), a break at L that
    ///   steps back to the server's last join point, the replay, p(P) above L, and no C. The client stays connected
    ///   and the server keeps its colony attended, so it is no absence.
    /// - Quit and return, also across a server restart in an empty gap: D (none after a kill), the new process's C, a
    ///   break at L (a step back to a join point at or below L, or a jump to one written after the leave), the
    ///   replay, p(P). An absence from L to P.
    /// - Server restart with the clients in: a `connect` step, C, a break at L that steps back to the server's saved
    ///   join point, the replay, p(P). An absence from L to P for every role, so the gap is empty.
    /// - Catch-up: one or more p(P) with no C and no break, after a stall or a join point that left the client more
    ///   than 90 ticks behind. No absence.
    /// A `playing` timer is the next tick to run, so the role's last line then is P - 1. A timer step that came due
    /// while the client was not playing runs in the frame of the `playing` event, and `quit` and `rejoin` stop the
    /// ticks at once, so the `playing` events of the session a role leaves at L lie at or below L + 1. The event that
    /// closes the break lies above L, because the server's clock never falls below a tick a client ran.</summary>
    private static IEnumerable<Absence> AbsencesOf(string role, List<Line> lines, IReadOnlyList<HarnessEvent> events)
    {
        var playing = new List<PlayingEvent>();
        var quitSaves = new List<int>();
        var connected = false;
        var rejoined = false;
        foreach (var e in events)
        {
            if (e.Name == "quit-save" && e.GetInt("timer") is { } qt)
                quitSaves.Add(qt);
            else if (e.Name == "connecting")
                connected = true;
            else if (e.Name == "step" && e.Get("verb") == "rejoin" && e.Get("ok") == "true")
                rejoined = true;
            else if (e.Name == "playing" && e.GetInt("timer") is { } pt)
            {
                playing.Add(new PlayingEvent(pt, connected, rejoined));
                connected = false;
                rejoined = false;
            }
        }
        var timers = lines.Select(l => l.Timer).ToList();
        var diffs = new List<int>();
        for (var i = 1; i < timers.Count; i++)
            if (timers[i] > timers[i - 1])
                diffs.Add(timers[i] - timers[i - 1]);
        if (diffs.Count == 0)
            yield break;
        diffs.Sort();
        var limit = 2 * diffs[diffs.Count / 2];

        // The breaks and the `playing` events are walked together, each in file order, and the first event opens the
        // digest. For a break at L, the events at or below L belong to the session left there, and so does an event
        // at L + 1 with no `connecting` and no `rejoin` step before it: a catch-up that ended in the frame of the
        // leave. The next event closes the break and is taken once, so a leave in the frame of a return or a rejoin
        // gets the event after it. Only a return makes the break an absence.
        var next = 1;
        for (var i = 1; i < timers.Count; i++)
        {
            if (timers[i] > timers[i - 1] && timers[i] - timers[i - 1] <= limit)
                continue;
            var left = timers[i - 1];
            while (next < playing.Count && playing[next].Timer <= left)
                next++;
            if (next < playing.Count && playing[next].Timer == left + 1 && !playing[next].Return
                && !playing[next].Rejoin)
                next++;
            if (next >= playing.Count)
                yield break;
            var closing = playing[next++];
            if (!closing.Return)
                continue;
            var sessionStart = playing.Where(p => p.Timer <= left).Select(p => p.Timer).DefaultIfEmpty(int.MinValue).Max();
            var from = quitSaves.Where(t => t <= left && t >= sessionStart).DefaultIfEmpty(left).Max();
            yield return new Absence(role, left, closing.Timer, from);
        }
    }

    /// <summary>The lines ParseDigest reads, cut to what it reads: `t=<timer>` and `m<id>=<ticks>`. Level 1 lines and
    /// lines that do not parse are dropped. A soak of a million timers holds about 500,000 lines a role, so the rig
    /// slims each line as it reads the file and Conclude holds a fifth of the text.</summary>
    public static IEnumerable<string> SlimDigest(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            if (!DigestLine.TryParse(raw, out var rec) || rec.Sampled)
                continue;
            var sb = new System.Text.StringBuilder("t=").Append(rec.Timer.ToString(CultureInfo.InvariantCulture));
            foreach (var f in rec.Fields)
            {
                if (f.Key.Length < 2 || f.Key[0] != 'm' || f.Key.Contains('.') ||
                    !int.TryParse(f.Key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    continue;
                var colon = f.Value.IndexOf(':');
                sb.Append(' ').Append(f.Key).Append('=').Append(colon < 0 ? f.Value : f.Value.Substring(0, colon));
            }

            yield return sb.ToString();
        }
    }

    private static List<Line> ParseDigest(IReadOnlyList<string> text)
    {
        var result = new List<Line>();
        foreach (var raw in text)
        {
            if (!DigestLine.TryParse(raw, out var rec) || rec.Sampled)
                continue;
            var maps = new Dictionary<int, int>();
            foreach (var f in rec.Fields)
            {
                if (f.Key.Length < 2 || f.Key[0] != 'm' || f.Key.Contains('.') ||
                    !int.TryParse(f.Key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    continue;
                var colon = f.Value.IndexOf(':');
                var number = colon < 0 ? f.Value : f.Value.Substring(0, colon);
                if (int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks))
                    maps[id] = ticks;
            }
            result.Add(new Line(rec.Timer, maps));
        }
        return result;
    }

    internal static List<int> ReloadTicks(IReadOnlyList<string> serverLines)
    {
        var ticks = new List<int>();
        foreach (var l in serverLines)
        {
            var at = l.IndexOf(JoinPointPrefix, StringComparison.Ordinal);
            if (at < 0)
                continue;
            var start = at + JoinPointPrefix.Length;
            var end = start;
            while (end < l.Length && char.IsDigit(l[end]))
                end++;
            if (end > start && int.TryParse(l.AsSpan(start, end - start), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var t))
                ticks.Add(t);
        }
        ticks.Sort();
        return ticks;
    }

    private static int Int(string s) => int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture);
}
