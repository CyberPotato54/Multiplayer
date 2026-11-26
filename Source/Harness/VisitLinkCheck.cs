using System.Globalization;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// <summary>A reading's expected figure: the earlier reading and the range its lowest edge's running count may have
/// risen by.</summary>
public sealed record LinkRunningFrom(string Name, int MinDelta, int MaxDelta);

/// <summary>An inclusive range of counts.</summary>
public sealed record LinkRange(int Min, int Max);

/// <summary>What a reading must show. Every given field must match. Role null applies to each role that wrote the
/// reading. Edges and Suspended are counts, Group a set of map ids that must be one group, Speeds a map-to-speed list,
/// Held a set of map ids, Declined and Dismissed counts, Started and Ended the census counters, Reason the end reason
/// (underscores for spaces, - for none), Mode the time control name and Route the map id the reading routes
/// to. The members after RunningFrom (plan visit link, Task 26b): Limit the census limit in force, Refused and
/// StatsSuspended the census counters, HomeCount the home maps of the first edge, Running the first edge's running
/// ticks, Draws and Messages the strip counters and DrawsFrom the rise of the strip's draws since an earlier
/// reading.</summary>
public sealed record LinkExpect(string Name, string? Role = null, int? Edges = null, IReadOnlyList<int>? Group = null,
    IReadOnlyList<(int Map, int Speed)>? Speeds = null, IReadOnlyList<int>? Held = null, int? Declined = null,
    int? Dismissed = null, int? Suspended = null, int? Started = null, int? Ended = null, string? Reason = null,
    string? Mode = null, int? Route = null, LinkRunningFrom? RunningFrom = null, int? Limit = null,
    int? Refused = null, int? StatsSuspended = null, int? HomeCount = null, LinkRange? Running = null,
    int? Draws = null, int? Messages = null, LinkRunningFrom? DrawsFrom = null);

/// <summary>LK-ticks: the named maps' mapTicks rise by equal amounts between the `maps` events nearest the two timers.
/// FromTimer and ToTimer are absolute timers, which StartShift does not move. MinRise, when given, is the least rise
/// each map must show, so two maps that both stand still do not pass.</summary>
public sealed record LinkTicksExpect(int FromTimer, int ToTimer, IReadOnlyList<int> Maps, int? MinRise = null);

/// <summary>LK-rate: the `maps` event nearest the timer shows the named maps at one rate (Rate, when given). Timer is
/// an absolute timer, which StartShift does not move.</summary>
public sealed record LinkRateExpect(int Timer, IReadOnlyList<int> Maps, double? Rate = null);

/// <summary>LK-double: after the Index-th `double` event (in file order) with same=1, the named reading shows the maps
/// at Speed.</summary>
public sealed record LinkDoubleFollow(int Index, string Reading, IReadOnlyList<int> Maps, int Speed);

/// <summary>LK-double: at least K of the `double` events have same=1 and each follow holds.</summary>
public sealed record LinkDoubleExpect(int K, IReadOnlyList<LinkDoubleFollow> Follows);

/// <summary>The expectations that read `maps` and `double` events rather than one reading.</summary>
public sealed record LinkSeriesExpects(IReadOnlyList<LinkTicksExpect>? Ticks = null,
    IReadOnlyList<LinkRateExpect>? Rates = null, LinkDoubleExpect? Double = null);

/// <summary>A check that failed: LK-names, LK-eq, LK-expect, LK-ticks, LK-rate, LK-double, LK-letter, LK-server or
/// LK-faults, the reading or series it concerns and what was found.</summary>
public sealed record LinkViolation(string Check, string Name, string Detail);

/// <summary>What the check reads. A and B: each role's events in file order. PlannedA and PlannedB: the link-read names
/// each role's plans hold (its plan and the plans of its restarts).</summary>
public sealed record LinkFacts(IReadOnlyList<HarnessEvent> A, IReadOnlyList<HarnessEvent> B,
    IReadOnlyList<string> PlannedA, IReadOnlyList<string> PlannedB, IReadOnlyList<LinkExpect> Expects,
    LinkSeriesExpects? Series = null, IReadOnlyList<string>? ServerLog = null,
    IReadOnlyList<string>? AbsentServerLines = null);

/// <summary>Violations fail the run. Mixed: the readings (and series) whose window held a letter pause, which
/// LK-expect, LK-ticks, LK-rate and LK-double do not judge.</summary>
public sealed record LinkResult(IReadOnlyList<LinkViolation> Violations, IReadOnlyList<string> Mixed);

/// <summary>The checks of the visit link (plan visit link, Task 25a): LK-names, LK-eq, LK-expect, LK-ticks, LK-rate,
/// LK-double and LK-faults. LK-log is the verdict's own server-log rule, which already fails a `differs from reference`
/// line.</summary>
public static class VisitLinkCheck
{
    public const int TickTolerance = 6;

    /// <summary>The span between a `maps` event and the timer a series names, at most one beat.</summary>
    public const int NearestWindow = 600;

    /// <summary>The most map ticks a letter may have arrived before the pause it explains. A pausing letter stops its
    /// map in the tick it arrives and the link copies the pause to the group in that tick, so a real explanation has an
    /// age of 0 or 1 in the ticks of the map the letter arrived on; 5 leaves room for a tick the group's other maps
    /// still ran (ruling A165).</summary>
    public const int LetterWindow = 5;

    private const double RateTolerance = 0.01;

    private static readonly string[] EqKeys =
        ["timer", "flag", "e", "h", "d", "c", "q", "speeds", "ticks", "groups", "limit", "digest", "input", "tc"];

    /// <summary>The link-read names of each role's plan and of its restarts' plans, in plan order.</summary>
    public static (IReadOnlyList<string> A, IReadOnlyList<string> B) PlannedNames(ScenarioPlan plan)
    {
        List<string> Of(Plan first, string role)
        {
            var names = new List<string>();
            void Add(Plan p)
            {
                foreach (var step in p.Steps)
                    if (step.Verb == "link-read" && step.Args.Count == 1 && !names.Contains(step.Args[0]))
                        names.Add(step.Args[0]);
            }

            Add(first);
            foreach (var restart in plan.Actions.OfType<RestartInstanceAfterQuit>().Where(r => r.Role == role))
                Add(restart.Plan);
            return names;
        }

        return (Of(plan.PlanA, "a"), Of(plan.PlanB, "b"));
    }

    public static IReadOnlyList<LinkViolation> Violations(LinkFacts f) => Check(f).Violations;

    private sealed record Reading(string Name, LinkReading Value, bool Mixed);

    private sealed record Maps(int Timer, IReadOnlyList<MapReading> Readings);

    public static LinkResult Check(LinkFacts f)
    {
        var violations = new List<LinkViolation>();
        var mixedNames = new List<string>();
        var roles = new[] { ("a", f.A, f.PlannedA), ("b", f.B, f.PlannedB) };

        // Every letter pause of either role: a watcher's press reaches both clients (common head rule 1).
        // LK-letter (A165): a letter pause only exempts a window when a letter arrived shortly before it, in the ticks
        // of the map it arrived on (letterMapTicks, else the paused map's mapTicks). One with no such letter is the
        // watcher pressing a group back to play that the link wrongly paused, a violation.
        var letterTimers = new List<int>();
        foreach (var (role, events, _) in roles)
            foreach (var e in events)
                if (e.Name == "letterpause")
                {
                    var t = e.GetInt("timer");
                    if (t is { } timer)
                        letterTimers.Add(timer);
                    if (!LetterExplains(e))
                        violations.Add(new LinkViolation("LK-letter", "letterpause",
                            $"{role}: letter pause at timer {t?.ToString(CultureInfo.InvariantCulture) ?? "?"} " +
                            $"names no letter within {LetterWindow} ticks before it (letter " +
                            $"{e.Get("letter") ?? "?"}, map ticks " +
                            $"{e.Get("letterMapTicks") ?? e.Get("mapTicks") ?? "?"})"));
                }
        bool LetterIn(int exclusiveFrom, int inclusiveTo) =>
            letterTimers.Any(t => t > exclusiveFrom && t <= inclusiveTo);

        var readings = new Dictionary<string, List<Reading>>();
        foreach (var (role, events, _) in roles)
        {
            var list = new List<Reading>();
            var previous = int.MinValue;
            foreach (var e in events)
            {
                if (e.Name != LinkLine.EventName)
                    continue;
                if (!LinkLine.TryParse(e, out var reading))
                {
                    violations.Add(new LinkViolation("LK-names", e.Get("name") ?? "?",
                        $"role {role} wrote a link event that does not parse"));
                    continue;
                }

                var mixed = LetterIn(previous, reading.Timer);
                list.Add(new Reading(reading.Name, reading, mixed));
                previous = reading.Timer;
                if (mixed && !mixedNames.Contains(reading.Name))
                    mixedNames.Add(reading.Name);
            }

            readings[role] = list;
        }

        Reading? Find(string role, string name) => readings[role].FirstOrDefault(r => r.Name == name);

        // LK-server: a server line the row must not produce.
        foreach (var absent in f.AbsentServerLines ?? [])
            foreach (var line in (f.ServerLog ?? []).Where(l => l.Contains(absent, StringComparison.Ordinal)))
                violations.Add(new LinkViolation("LK-server", absent.Trim(), $"the server log holds: {line}"));

        // LK-names.
        foreach (var (role, _, planned) in roles)
            foreach (var name in planned)
                if (Find(role, name) == null)
                    violations.Add(new LinkViolation("LK-names", name,
                        $"role {role} planned link-read {name} and wrote no link event"));
        var readyA = f.PlannedA.Contains("ready");
        var readyB = f.PlannedB.Contains("ready");
        if (readyA != readyB)
            violations.Add(new LinkViolation("LK-names", "ready",
                $"link-read ready is not planned for role {(readyA ? "b" : "a")}"));

        // LK-eq.
        foreach (var first in readings["a"])
        {
            if (Find("b", first.Name) is not { } second)
                continue;
            var fa = LinkLine.Fields(first.Value).ToDictionary(x => x.Key, x => x.Value);
            var fb = LinkLine.Fields(second.Value).ToDictionary(x => x.Key, x => x.Value);
            foreach (var key in EqKeys)
                if (fa[key] != fb[key])
                    violations.Add(new LinkViolation("LK-eq", first.Name, $"{key}: a={fa[key]} b={fb[key]}"));
        }

        // LK-expect.
        foreach (var x in f.Expects)
            foreach (var role in new[] { "a", "b" })
            {
                if (x.Role != null && x.Role != role)
                    continue;
                var planned = role == "a" ? f.PlannedA : f.PlannedB;
                var found = Find(role, x.Name);
                if (found == null)
                {
                    var otherWrote = Find(role == "a" ? "b" : "a", x.Name) != null;
                    // A planned reading that was not written is LK-names' finding. An expectation for both roles that
                    // only one wrote is LK-names' too; one nobody wrote and nobody planned is reported here, once.
                    if (x.Role != null && !planned.Contains(x.Name))
                        violations.Add(new LinkViolation("LK-expect", x.Name,
                            $"{role}: reading {x.Name} was never planned or written"));
                    else if (x.Role == null && role == "a" && !otherWrote && !planned.Contains(x.Name))
                        violations.Add(new LinkViolation("LK-expect", x.Name,
                            $"reading {x.Name} was written by neither role"));
                    continue;
                }

                if (found.Mixed)
                    continue;
                foreach (var detail in Judge(role, found.Value, x, readings[role]))
                    violations.Add(new LinkViolation("LK-expect", x.Name, detail));
            }

        // LK-ticks, LK-rate.
        var maps = new Dictionary<string, List<Maps>>();
        foreach (var (role, events, _) in roles)
        {
            var list = new List<Maps>();
            foreach (var e in events)
                if (MapsLine.TryParse(e, out var timer, out var readingsOfMaps))
                    list.Add(new Maps(timer, readingsOfMaps));
            maps[role] = list;
        }

        if (f.Series?.Ticks is { } ticksExpects)
            foreach (var x in ticksExpects)
                CheckTicks(x, maps, violations, mixedNames, LetterIn);
        if (f.Series?.Rates is { } rateExpects)
            foreach (var x in rateExpects)
                CheckRate(x, maps, violations, mixedNames, LetterIn);

        // LK-double.
        if (f.Series?.Double is { } doubleExpect)
            CheckDouble(doubleExpect, f, readings, violations, mixedNames);

        // LK-faults.
        foreach (var (role, list) in readings)
            foreach (var r in list)
            {
                if (r.Value.Stats.Faults > 0)
                    violations.Add(new LinkViolation("LK-faults", r.Name,
                        $"{role}: {r.Value.Stats.Faults} census fault(s)"));
                if (r.Value.Strip.Faults > 0)
                    violations.Add(new LinkViolation("LK-faults", r.Name,
                        $"{role}: {r.Value.Strip.Faults} strip fault(s)"));
            }

        return new LinkResult(violations, mixedNames);
    }

    // `def@tick` with 0 <= ticks - tick <= LetterWindow, ticks being the letter map's (letterMapTicks, else mapTicks).
    private static bool LetterExplains(HarnessEvent e)
    {
        if ((e.GetInt("letterMapTicks") ?? e.GetInt("mapTicks")) is not { } ticks || e.Get("letter") is not { } letter)
            return false;
        var at = letter.LastIndexOf('@');
        if (at <= 0 || !int.TryParse(letter.AsSpan(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var arrival))
            return false;
        var age = ticks - arrival;
        return age >= 0 && age <= LetterWindow;
    }

    private static string Show(int? value, string none) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : none;

    private static IEnumerable<string> Judge(string role, LinkReading r, LinkExpect x, List<Reading> earlier)
    {
        var p = role + ": ";
        var edges = r.Edges;
        if (x.Edges is { } edgeCount && r.E.Count != edgeCount)
            yield return p + $"expected {edgeCount} edges, read {r.E.Count}";
        if (x.Group is { } group)
        {
            var want = group.OrderBy(i => i).ToList();
            if (!r.Groups.Any(g => g.OrderBy(i => i).SequenceEqual(want)))
                yield return p + $"expected one group of {string.Join(",", want)}, read " +
                             (r.Groups.Count == 0
                                 ? "no group"
                                 : string.Join("|", r.Groups.Select(g => string.Join(".", g))));
        }

        if (x.Speeds is { } speeds)
            foreach (var (map, speed) in speeds)
            {
                var read = r.Speeds.Where(s => s.Map == map).Select(s => (int?)s.Speed).FirstOrDefault();
                if (read != speed)
                    yield return p + $"expected map {map} at speed {speed}, read {Show(read, "none")}";
            }

        if (x.Held is { } held)
        {
            var want = held.OrderBy(i => i).ToList();
            var have = r.HeldMaps.OrderBy(i => i).ToList();
            if (!want.SequenceEqual(have))
                yield return p + $"expected held maps [{string.Join(",", want)}], read [{string.Join(",", have)}]";
        }

        if (x.Declined is { } declined && r.C.Count != declined)
            yield return p + $"expected {declined} declined, read {r.C.Count}";
        if (x.Dismissed is { } dismissed && r.D.Count != dismissed)
            yield return p + $"expected {dismissed} dismissed, read {r.D.Count}";
        if (x.Suspended is { } suspended)
        {
            var count = edges.Count(e => e.Suspended);
            if (count != suspended)
                yield return p + $"expected {suspended} suspended edges, read {count}";
        }

        if (x.Started is { } started && r.Stats.Started != started)
            yield return p + $"expected stats started {started}, read {r.Stats.Started}";
        if (x.Ended is { } ended && r.Stats.Ended != ended)
            yield return p + $"expected stats ended {ended}, read {r.Stats.Ended}";
        if (x.Reason is { } reason)
        {
            var want = reason.Replace('_', ' ');
            var have = r.Reason ?? "-";
            if (want != have)
                yield return p + $"expected reason {reason}, read {have.Replace(' ', '_')}";
        }

        if (x.Mode is { } mode && r.Tc != mode)
            yield return p + $"expected tc {mode}, read {r.Tc}";
        if (x.Route is { } route && r.Route != route)
            yield return p + $"expected route {route}, read {Show(r.Route, "-")}";
        if (x.Limit is { } limit && r.Limit != limit)
            yield return p + $"expected limit {limit}, read {r.Limit}";
        if (x.Refused is { } refused && r.Stats.Refused != refused)
            yield return p + $"expected stats refused {refused}, read {r.Stats.Refused}";
        if (x.StatsSuspended is { } statsSuspended && r.Stats.Suspended != statsSuspended)
            yield return p + $"expected stats suspended {statsSuspended}, read {r.Stats.Suspended}";
        if (x.HomeCount is { } homeCount)
        {
            if (edges.Count == 0)
                yield return p + $"expected {homeCount} homes on the first edge, read no edge";
            else if (edges[0].Homes.Count != homeCount)
                yield return p + $"expected {homeCount} homes on the first edge, read {edges[0].Homes.Count}";
        }

        if (x.Running is { } range)
        {
            if (edges.Count == 0)
                yield return p + $"expected running ticks {range.Min} to {range.Max}, read no edge";
            else if (edges[0].Running < range.Min || edges[0].Running > range.Max)
                yield return p + $"running ticks {edges[0].Running}, expected {range.Min} to {range.Max}";
        }

        if (x.Draws is { } draws && r.Strip.Draws != draws)
            yield return p + $"expected strip draws {draws}, read {r.Strip.Draws}";
        if (x.Messages is { } messages && r.Strip.Messages != messages)
            yield return p + $"expected strip messages {messages}, read {r.Strip.Messages}";
        if (x.DrawsFrom is { } drawsFrom)
        {
            var before = earlier.FirstOrDefault(e => e.Name == drawsFrom.Name);
            if (before == null)
                yield return p + $"DrawsFrom names the reading {drawsFrom.Name}, which this role did not write";
            else
            {
                var delta = r.Strip.Draws - before.Value.Strip.Draws;
                if (delta < drawsFrom.MinDelta || delta > drawsFrom.MaxDelta)
                    yield return p + $"strip draws rose by {delta} since {drawsFrom.Name}, " +
                                 $"expected {drawsFrom.MinDelta} to {drawsFrom.MaxDelta}";
            }
        }

        if (x.RunningFrom is { } from)
        {
            var before = earlier.FirstOrDefault(e => e.Name == from.Name);
            if (before == null)
                yield return p + $"RunningFrom names the reading {from.Name}, which this role did not write";
            else if (edges.Count == 0 || before.Value.Edges.Count == 0)
                yield return p + $"RunningFrom {from.Name} needs an edge in both readings";
            else
            {
                var delta = edges[0].Running - before.Value.Edges[0].Running;
                if (delta < from.MinDelta || delta > from.MaxDelta)
                    yield return p + $"running count rose by {delta} since {from.Name}, " +
                                 $"expected {from.MinDelta} to {from.MaxDelta}";
            }
        }
    }

    // The `maps` event nearest the timer (the earlier one on a tie) within NearestWindow, and the one before it.
    private static (Maps? Event, int Previous) Nearest(List<Maps> list, int timer)
    {
        Maps? best = null;
        var bestIndex = -1;
        for (var i = 0; i < list.Count; i++)
            if (best == null || Math.Abs(list[i].Timer - timer) < Math.Abs(best.Timer - timer))
            {
                best = list[i];
                bestIndex = i;
            }

        if (best == null || Math.Abs(best.Timer - timer) > NearestWindow)
            return (null, int.MinValue);
        return (best, bestIndex > 0 ? list[bestIndex - 1].Timer : int.MinValue);
    }

    private static void CheckTicks(LinkTicksExpect x, Dictionary<string, List<Maps>> maps,
        List<LinkViolation> violations, List<string> mixedNames, Func<int, int, bool> letterIn)
    {
        var name = $"ticks {x.FromTimer}-{x.ToTimer}";
        if (maps.Values.All(l => l.Count == 0))
        {
            violations.Add(new LinkViolation("LK-ticks", name, "no maps event on either role"));
            return;
        }

        foreach (var (role, list) in maps)
        {
            if (list.Count == 0)
                continue;
            var (from, _) = Nearest(list, x.FromTimer);
            var (to, _) = Nearest(list, x.ToTimer);
            if (from == null || to == null || from.Timer >= to.Timer)
            {
                violations.Add(new LinkViolation("LK-ticks", name,
                    $"{role}: no two maps events near timers {x.FromTimer} and {x.ToTimer}"));
                continue;
            }

            if (letterIn(from.Timer, to.Timer))
            {
                if (!mixedNames.Contains(name))
                    mixedNames.Add(name);
                continue;
            }

            var rises = new List<(int Map, int Rise, int Before, int After)>();
            foreach (var map in x.Maps)
            {
                var a = from.Readings.FirstOrDefault(m => m.MapId == map);
                var b = to.Readings.FirstOrDefault(m => m.MapId == map);
                if (a == null || b == null)
                {
                    violations.Add(new LinkViolation("LK-ticks", name,
                        $"{role}: map {map} is missing in a maps event"));
                    continue;
                }

                rises.Add((map, b.Ticks - a.Ticks, a.Ticks, b.Ticks));
            }

            if (x.MinRise is { } minRise)
                foreach (var rise in rises.Where(r => r.Rise < minRise))
                    violations.Add(new LinkViolation("LK-ticks", name,
                        $"{role}: map {rise.Map} rose by {rise.Rise}, expected at least {minRise}"));
            if (rises.Count < 2)
                continue;
            var first = rises[0];
            foreach (var other in rises.Skip(1))
            {
                var drift = Math.Abs((other.After - first.After) - (other.Before - first.Before));
                if (drift > TickTolerance)
                    violations.Add(new LinkViolation("LK-ticks", name,
                        $"{role}: map {first.Map} rose by {first.Rise} and map {other.Map} by {other.Rise}; " +
                        $"their difference drifted by {drift} (tolerance {TickTolerance})"));
            }
        }
    }

    private static void CheckRate(LinkRateExpect x, Dictionary<string, List<Maps>> maps,
        List<LinkViolation> violations, List<string> mixedNames, Func<int, int, bool> letterIn)
    {
        var name = $"rate {x.Timer}";
        if (maps.Values.All(l => l.Count == 0))
        {
            violations.Add(new LinkViolation("LK-rate", name, "no maps event on either role"));
            return;
        }

        foreach (var (role, list) in maps)
        {
            if (list.Count == 0)
                continue;
            var (near, previous) = Nearest(list, x.Timer);
            if (near == null)
            {
                violations.Add(new LinkViolation("LK-rate", name,
                    $"{role}: no maps event within {NearestWindow} of {x.Timer}"));
                continue;
            }

            if (letterIn(previous, near.Timer))
            {
                if (!mixedNames.Contains(name))
                    mixedNames.Add(name);
                continue;
            }

            var rates = new List<(int Map, double Rate)>();
            foreach (var map in x.Maps)
            {
                var m = near.Readings.FirstOrDefault(r => r.MapId == map);
                if (m == null)
                    violations.Add(new LinkViolation("LK-rate", name,
                        $"{role}: map {map} is missing in the maps event at {near.Timer}"));
                else
                    rates.Add((map, m.Rate));
            }

            if (rates.Count == 0)
                continue;
            var want = x.Rate ?? rates[0].Rate;
            foreach (var (map, rate) in rates)
                if (Math.Abs(rate - want) > RateTolerance)
                    violations.Add(new LinkViolation("LK-rate", name,
                        $"{role}: map {map} at rate {rate.ToString("0.##", CultureInfo.InvariantCulture)} " +
                        $"at timer {near.Timer}, " +
                        $"expected {want.ToString("0.##", CultureInfo.InvariantCulture)}"));
        }
    }

    private static void CheckDouble(LinkDoubleExpect x, LinkFacts f, Dictionary<string, List<Reading>> readings,
        List<LinkViolation> violations, List<string> mixedNames)
    {
        var doubles = f.A.Concat(f.B).Where(e => e.Name == DoubleLine.EventName).ToList();
        var same = doubles.Count(e => e.Get("same") == "1");
        if (same < x.K)
            violations.Add(new LinkViolation("LK-double", "double",
                $"{same} of {doubles.Count} double events have same=1, expected at least {x.K}"));

        foreach (var follow in x.Follows)
        {
            if (follow.Index >= doubles.Count)
            {
                violations.Add(new LinkViolation("LK-double", follow.Reading,
                    $"there is no double event {follow.Index}"));
                continue;
            }

            if (doubles[follow.Index].Get("same") != "1")
                continue;
            var any = false;
            foreach (var role in new[] { "a", "b" })
            {
                var reading = readings[role].FirstOrDefault(r => r.Name == follow.Reading);
                if (reading == null)
                    continue;
                any = true;
                if (reading.Mixed)
                {
                    if (!mixedNames.Contains(reading.Name))
                        mixedNames.Add(reading.Name);
                    continue;
                }

                foreach (var map in follow.Maps)
                {
                    var speed = reading.Value.Speeds.Where(s => s.Map == map).Select(s => (int?)s.Speed)
                        .FirstOrDefault();
                    if (speed != follow.Speed)
                        violations.Add(new LinkViolation("LK-double", follow.Reading,
                            $"{role}: map {map} at speed {Show(speed, "none")} " +
                            $"after double {follow.Index}, expected {follow.Speed}"));
                }
            }

            if (!any)
                violations.Add(new LinkViolation("LK-double", follow.Reading, "no role wrote the reading"));
        }
    }
}
