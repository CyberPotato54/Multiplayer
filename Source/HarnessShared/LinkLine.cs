using System.Globalization;
using System.Linq;
using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>The census counters of the "stats" field: runs, started, ended, suspended, resumed, fix-ups, faults and
/// refused senders (VisitLinkCensus.Stats).</summary>
public sealed record LinkStats(int Runs, int Started, int Ended, int Suspended, int Resumed, int FixUps, int Faults,
    int Refused);

/// <summary>The strip counters of the "strip" field: draws, messages and faults (VisitLinkPanel.Stats).</summary>
public sealed record LinkStrip(int Draws, int Messages, int Faults);

/// <summary>One edge of the "e" field: host map, visitor faction, home maps, running ticks, empty ticks, the Timer
/// value it started at, whether it is suspended and who ended it (the order of VisitLinkRules.Describe).</summary>
public sealed record LinkEdge(int HostMapId, int VisitorFactionId, IReadOnlyList<int> Homes, int Running, int Empty,
    int StartedAt, bool Suspended, int EndedBy)
{
    public bool Equals(LinkEdge? other) =>
        other != null && HostMapId == other.HostMapId && VisitorFactionId == other.VisitorFactionId &&
        Homes.SequenceEqual(other.Homes) && Running == other.Running && Empty == other.Empty &&
        StartedAt == other.StartedAt && Suspended == other.Suspended && EndedBy == other.EndedBy;

    public override int GetHashCode() => Mix(HostMapId, VisitorFactionId, Running);

    private static int Mix(int a, int b, int c) => unchecked((a * 31 + b) * 31 + c);

    public static bool TryParse(string text, out LinkEdge edge)
    {
        edge = null!;
        var p = text.Split('/');
        if (p.Length != 8)
            return false;
        var homes = new List<int>();
        if (p[2] != "-")
            foreach (var h in p[2].Split('.'))
            {
                if (!LinkLine.TryInt(h, out var home))
                    return false;
                homes.Add(home);
            }

        if (!LinkLine.TryInt(p[0], out var host) || !LinkLine.TryInt(p[1], out var visitor) ||
            !LinkLine.TryInt(p[3], out var running) || !LinkLine.TryInt(p[4], out var empty) ||
            !LinkLine.TryInt(p[5], out var started) || !LinkLine.TryInt(p[6], out var suspended) ||
            !LinkLine.TryInt(p[7], out var by))
            return false;
        edge = new LinkEdge(host, visitor, homes, running, empty, started, suspended != 0, by);
        return true;
    }
}

/// <summary>The five parts of VisitLinkRules.Describe, each as the list of its entries (empty for "-").</summary>
public sealed record LinkParts(IReadOnlyList<string> E, IReadOnlyList<string> H, IReadOnlyList<string> D,
    IReadOnlyList<string> C, IReadOnlyList<string> Q);

/// <summary>One "link" reading: the visit link's record and speeds as one client sees them at a Timer value. Equality
/// compares the event's fields, so a parsed reading equals the one that was formatted.</summary>
public sealed record LinkReading(string Name, int Timer, bool Flag, IReadOnlyList<string> E, IReadOnlyList<string> H,
    IReadOnlyList<string> D, IReadOnlyList<string> C, IReadOnlyList<string> Q,
    IReadOnlyList<(int Map, int Speed)> Speeds, IReadOnlyList<(int Map, int Ticks)> Ticks,
    IReadOnlyList<IReadOnlyList<int>> Groups, int? Route, int Limit, int Digest, int Input, LinkStats Stats,
    string? Reason, LinkStrip Strip, int Local, bool Admin, string Tc)
{
    public bool Equals(LinkReading? other) =>
        other != null && LinkLine.Fields(this).SequenceEqual(LinkLine.Fields(other));

    public override int GetHashCode()
    {
        var h = 17;
        foreach (var f in LinkLine.Fields(this))
            h = unchecked(h * 31 + f.Value.GetHashCode());
        return h;
    }

    /// <summary>The edges of "e", in the record's order. An entry that does not parse is left out.</summary>
    public IReadOnlyList<LinkEdge> Edges
    {
        get
        {
            var list = new List<LinkEdge>();
            foreach (var text in E)
                if (LinkEdge.TryParse(text, out var edge))
                    list.Add(edge);
            return list;
        }
    }

    /// <summary>The map ids of "h" (the maps the server holds).</summary>
    public IReadOnlyList<int> HeldMaps => H.Select(t => LinkLine.TryInt(t, out var id) ? id : -1).ToList();
}

/// <summary>The driver's "link name=&lt;n&gt; timer=&lt;t&gt; ..." event: a pure formatter and parser (plan visit link,
/// Task 25a). Values hold no whitespace, a space in a reason is an underscore and an empty list is a dash.</summary>
public static class LinkLine
{
    public const string EventName = "link";

    private const string Dash = "-";

    public static bool TryInt(string s, out int value) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The five parts of a Describe text: "-" for an empty record, else "e=..;h=..;d=..;c=..;q=..".</summary>
    public static LinkParts SplitDescribe(string describe)
    {
        var parts = new Dictionary<string, IReadOnlyList<string>>();
        if (describe != Dash)
            foreach (var section in describe.Split(';'))
            {
                var eq = section.IndexOf('=');
                if (eq <= 0)
                    continue;
                var value = section.Substring(eq + 1);
                parts[section.Substring(0, eq)] = value == Dash || value.Length == 0
                    ? Array.Empty<string>()
                    : value.Split('|');
            }

        IReadOnlyList<string> Get(string key) => parts.TryGetValue(key, out var v) ? v : Array.Empty<string>();
        return new LinkParts(Get("e"), Get("h"), Get("d"), Get("c"), Get("q"));
    }

    /// <summary>A reading from the values the driver reads. The describe text is VisitLinkRules.Describe's.</summary>
    public static LinkReading Reading(string name, int timer, bool flag, string describe,
        IEnumerable<(int Map, int Speed)> speeds, IEnumerable<(int Map, int Ticks)> ticks, IEnumerable<int[]> groups,
        int? route, int limit, int digest, int input, LinkStats stats, string? reason, LinkStrip strip, int local,
        bool admin, string tc)
    {
        var parts = SplitDescribe(describe);
        return new LinkReading(name, timer, flag, parts.E, parts.H, parts.D, parts.C, parts.Q, speeds.ToList(),
            ticks.ToList(), groups.Select(g => (IReadOnlyList<int>)g.ToList()).ToList(), route, limit, digest, input,
            stats, reason, strip, local, admin, tc);
    }

    private static string List(IReadOnlyList<string> items) => items.Count == 0 ? Dash : string.Join("|", items);

    private static string Pairs(IEnumerable<(int, int)> pairs)
    {
        var text = string.Join(",", pairs.Select(p => N(p.Item1) + ":" + N(p.Item2)));
        return text.Length == 0 ? Dash : text;
    }

    /// <summary>The event's fields in the order of the plan; tc is the last.</summary>
    public static (string Key, string Value)[] Fields(LinkReading r)
    {
        var groups = string.Join("|", r.Groups.Select(g => string.Join(".", g.Select(N))));
        var s = r.Stats;
        var strip = r.Strip;
        var reason = r.Reason == null ? Dash : r.Reason.Replace(' ', '_');
        return new[]
        {
            ("name", r.Name),
            ("timer", N(r.Timer)),
            ("flag", r.Flag ? "1" : "0"),
            ("e", List(r.E)),
            ("h", List(r.H)),
            ("d", List(r.D)),
            ("c", List(r.C)),
            ("q", List(r.Q)),
            ("speeds", Pairs(r.Speeds.Select(p => (p.Map, p.Speed)))),
            ("ticks", Pairs(r.Ticks.Select(p => (p.Map, p.Ticks)))),
            ("groups", groups.Length == 0 ? Dash : groups),
            ("route", r.Route.HasValue ? N(r.Route.Value) : Dash),
            ("limit", N(r.Limit)),
            ("digest", N(r.Digest)),
            ("input", N(r.Input)),
            ("stats", string.Join("/", new[]
            {
                s.Runs, s.Started, s.Ended, s.Suspended, s.Resumed, s.FixUps, s.Faults, s.Refused
            }.Select(N))),
            ("reason", reason),
            ("strip", N(strip.Draws) + "/" + N(strip.Messages) + "/" + N(strip.Faults)),
            ("local", N(r.Local)),
            ("admin", r.Admin ? "1" : "0"),
            ("tc", r.Tc)
        };
    }

    /// <summary>Reads a "link" event back. False for another event, a missing field or a value that does not
    /// parse.</summary>
    public static bool TryParse(HarnessEvent e, out LinkReading reading)
    {
        reading = null!;
        if (e.Name != EventName)
            return false;
        var name = e.Get("name");
        var timer = Int(e, "timer");
        var flag = Int(e, "flag");
        var limit = Int(e, "limit");
        var digest = Int(e, "digest");
        var input = Int(e, "input");
        var local = Int(e, "local");
        var admin = Int(e, "admin");
        var tc = e.Get("tc");
        if (name == null || timer == null || flag == null || limit == null || digest == null || input == null ||
            local == null || admin == null || tc == null)
            return false;

        var lists = new List<string>[5];
        var keys = new[] { "e", "h", "d", "c", "q" };
        for (var i = 0; i < keys.Length; i++)
        {
            var text = e.Get(keys[i]);
            if (text == null)
                return false;
            lists[i] = text == Dash ? new List<string>() : text.Split('|').ToList();
        }

        if (!TryPairs(e.Get("speeds"), out var speeds) || !TryPairs(e.Get("ticks"), out var ticks))
            return false;

        var groups = new List<IReadOnlyList<int>>();
        var groupText = e.Get("groups");
        if (groupText == null)
            return false;
        if (groupText != Dash)
            foreach (var g in groupText.Split('|'))
            {
                var ids = new List<int>();
                foreach (var id in g.Split('.'))
                {
                    if (!TryInt(id, out var v))
                        return false;
                    ids.Add(v);
                }

                groups.Add(ids);
            }

        int? route = null;
        var routeText = e.Get("route");
        if (routeText == null)
            return false;
        if (routeText != Dash)
        {
            if (!TryInt(routeText, out var r))
                return false;
            route = r;
        }

        if (!TrySlashes(e.Get("stats"), 8, out var st) || !TrySlashes(e.Get("strip"), 3, out var sp))
            return false;
        var reasonText = e.Get("reason");
        if (reasonText == null)
            return false;

        reading = new LinkReading(name, timer.Value, flag.Value != 0, lists[0], lists[1], lists[2], lists[3], lists[4],
            speeds, ticks, groups, route, limit.Value, digest.Value, input.Value,
            new LinkStats(st[0], st[1], st[2], st[3], st[4], st[5], st[6], st[7]),
            reasonText == Dash ? null : reasonText.Replace('_', ' '), new LinkStrip(sp[0], sp[1], sp[2]), local.Value,
            admin.Value != 0, tc);
        return true;
    }

    private static int? Int(HarnessEvent e, string key) => e.GetInt(key);

    private static bool TryPairs(string? text, out List<(int, int)> pairs)
    {
        pairs = new List<(int, int)>();
        if (text == null)
            return false;
        if (text == Dash)
            return true;
        foreach (var part in text.Split(','))
        {
            var colon = part.IndexOf(':');
            if (colon <= 0 || !TryInt(part.Substring(0, colon), out var a) ||
                !TryInt(part.Substring(colon + 1), out var b))
                return false;
            pairs.Add((a, b));
        }

        return true;
    }

    private static bool TrySlashes(string? text, int count, out int[] values)
    {
        values = new int[count];
        if (text == null)
            return false;
        var parts = text.Split('/');
        if (parts.Length != count)
            return false;
        for (var i = 0; i < count; i++)
            if (!TryInt(parts[i], out values[i]))
                return false;
        return true;
    }
}

/// <summary>The "double" event of the double verb: the Timer stamps of the two commands it sent. The verb waits for
/// both stamps for at most TimeoutTicks timer ticks, because a command the server refuses never shows, so it stalls no
/// plan.</summary>
public static class DoubleLine
{
    public const string EventName = "double";
    public const int TimeoutTicks = 300;

    public static (string Key, string Value)[] Fields(string kind, int? timerA, int? timerB) => new[]
    {
        ("kind", kind),
        ("timerA", timerA.HasValue ? timerA.Value.ToString(CultureInfo.InvariantCulture) : "-"),
        ("timerB", timerB.HasValue ? timerB.Value.ToString(CultureInfo.InvariantCulture) : "-"),
        ("same", timerA.HasValue && timerB.HasValue && timerA.Value == timerB.Value ? "1" : "0")
    };

    /// <summary>The event's fields once both stamps are known or the wait has run out, else null (keep waiting).
    /// waitedTicks counts timer ticks since the commands were sent.</summary>
    public static (string Key, string Value)[]? Resolve(string kind, int? timerA, int? timerB, int waitedTicks) =>
        (timerA.HasValue && timerB.HasValue) || waitedTicks >= TimeoutTicks ? Fields(kind, timerA, timerB) : null;
}
