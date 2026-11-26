using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class VisitLinkCheckTest
{
    private static readonly DateTime T0 = new(2026, 11, 18, 3, 0, 0, DateTimeKind.Utc);

    private const string Edge = "16/2/1/600/0/540/0/0";

    /// A reading event. Every argument has the value of a plain linked reading, so a test names what differs.
    private static HarnessEvent Link(string name, int timer, string e = Edge, string h = "-", string d = "-",
        string c = "-", string q = "-", (int, int)[]? speeds = null, (int, int)[]? ticks = null, int[][]? groups = null,
        int? route = 16, int limit = 72000, int digest = 99, int input = 7, int started = 1, int ended = 0,
        int faults = 0, int stripFaults = 0, int suspended = 0, int refused = 0, string? reason = null, string tc = "EveryoneControls", bool flag = true)
    {
        var describe = e == "-" && h == "-" && d == "-" && c == "-" && q == "-"
            ? "-"
            : $"e={e};h={h};d={d};c={c};q={q}";
        var r = LinkLine.Reading(name, timer, flag, describe, speeds ?? new[] { (1, 1), (16, 1) },
            ticks ?? new[] { (1, 100), (16, 100) }, groups ?? new[] { new[] { 1, 16 } }, route, limit, digest, input,
            new LinkStats(5, started, ended, suspended, 0, 0, faults, refused), reason, new LinkStrip(3, 1, stripFaults), 2, false,
            tc);
        return HarnessEvent.Create(T0, LinkLine.EventName, LinkLine.Fields(r));
    }

    private static HarnessEvent Maps(int timer, params (int Map, int Ticks, int Speed, double Rate)[] maps) =>
        HarnessEvent.Create(T0, MapsLine.EventName,
            MapsLine.Fields(timer, maps.Select(m => new MapReading(m.Map, m.Ticks, m.Speed, m.Rate)).ToList()));

    /// A letter pause the way the watcher writes it: the letter arrived 3 ticks before the pause, or none did.
    private static HarnessEvent LetterPause(int timer, string letter = "ThreatBig@2") =>
        HarnessEvent.Create(T0, "letterpause", ("map", "1"), ("mapTicks", "5"), ("timer", timer.ToString()),
            ("letter", letter));

    private static HarnessEvent Double(int a, string? b, string same = "1") =>
        HarnessEvent.Create(T0, "double", ("kind", "speed"), ("timerA", a.ToString()), ("timerB", b ?? "-"),
            ("same", same));

    private static LinkFacts Facts(IEnumerable<HarnessEvent> a, IEnumerable<HarnessEvent> b,
        IReadOnlyList<LinkExpect>? expects = null, string[]? plannedA = null, string[]? plannedB = null,
        LinkSeriesExpects? series = null)
    {
        var la = a.ToList();
        var lb = b.ToList();
        string[] Names(List<HarnessEvent> l) =>
            l.Where(e => e.Name == LinkLine.EventName).Select(e => e.Get("name")!).Distinct().ToArray();
        return new LinkFacts(la, lb, plannedA ?? Names(la), plannedB ?? Names(lb), expects ?? [], series);
    }

    private static IReadOnlyList<LinkViolation> Run(LinkFacts f) => VisitLinkCheck.Violations(f);

    private static HarnessEvent Ready(int timer = 3600) => Link("ready", timer, e: "-");

    [Test]
    public void Eq_EqualReadings_NoViolation()
    {
        var f = Facts([Ready(), Link("linked", 4260)], [Ready(), Link("linked", 4260)]);
        Run(f).Should().BeEmpty();
    }

    [Test]
    public void Eq_DifferentTimer_IsAViolation()
    {
        var v = Run(Facts([Ready()], [Ready(3601)]));
        var one = v.Should().ContainSingle().Subject;
        one.Check.Should().Be("LK-eq");
        one.Name.Should().Be("ready");
        one.Detail.Should().Contain("timer");
    }

    [Test]
    public void Eq_DifferentEdges_NamesTheField()
    {
        var v = Run(Facts([Ready(), Link("linked", 4260)],
            [Ready(), Link("linked", 4260, e: "16/2/1/660/0/540/0/0")]));
        var one = v.Should().ContainSingle().Subject;
        one.Check.Should().Be("LK-eq");
        one.Name.Should().Be("linked");
        one.Detail.Should().Contain("e:").And.Contain("600").And.Contain("660");
    }

    [Test]
    public void Eq_ComparesEveryListedField()
    {
        var baseline = Link("ready", 3600);
        var cases = new Dictionary<string, HarnessEvent>
        {
            ["flag"] = Link("ready", 3600, flag: false),
            ["h"] = Link("ready", 3600, h: "4"),
            ["d"] = Link("ready", 3600, d: "16/2/9"),
            ["c"] = Link("ready", 3600, c: "16/2"),
            ["q"] = Link("ready", 3600, q: "1/60/2"),
            ["speeds"] = Link("ready", 3600, speeds: new[] { (1, 2), (16, 1) }),
            ["ticks"] = Link("ready", 3600, ticks: new[] { (1, 100), (16, 101) }),
            ["groups"] = Link("ready", 3600, groups: new int[0][]),
            ["limit"] = Link("ready", 3600, limit: 600),
            ["digest"] = Link("ready", 3600, digest: 100),
            ["input"] = Link("ready", 3600, input: 8),
            ["tc"] = Link("ready", 3600, tc: "LowestWins")
        };
        foreach (var (field, other) in cases)
            Run(Facts([baseline], [other])).Should()
                .ContainSingle(x => x.Check == "LK-eq" && x.Detail.StartsWith(field + ":"), field);
    }

    [Test]
    public void Eq_IgnoresLocalAdminRouteStatsStripReason()
    {
        var a = Link("ready", 3600, started: 0, ended: 0, reason: null, route: 16);
        var b = Link("ready", 3600, route: 1, started: 3, ended: 3, stripFaults: 0, reason: "visitors left");
        LinkLine.TryParse(b, out var rb).Should().BeTrue();
        var fields = LinkLine.Fields(rb).Select(f => f.Key switch
        {
            "local" => (f.Key, "1"),
            "admin" => (f.Key, "1"),
            "strip" => (f.Key, "9/9/0"),
            _ => f
        }).ToArray();
        var changed = HarnessEvent.Create(T0, LinkLine.EventName, fields);
        Run(Facts([a], [changed])).Should().BeEmpty();
    }

    [Test]
    public void Expect_EdgeCountSpeedsGroupHeld()
    {
        var reading = Link("linked", 4260, h: "4|5", d: "16/2/9", c: "17/2|18/2", speeds: new[] { (1, 2), (16, 2) },
            started: 1, ended: 2, reason: "visitors left", route: 16);
        LinkViolation[] Check(LinkExpect x) => Run(Facts([reading], [reading], [x])).ToArray();

        Check(new LinkExpect("linked", Edges: 1)).Should().BeEmpty();
        Check(new LinkExpect("linked", Edges: 2)).Should()
            .Contain(v => v.Check == "LK-expect" && v.Detail.Contains("edges"));
        Check(new LinkExpect("linked", Group: [1, 16])).Should().BeEmpty();
        Check(new LinkExpect("linked", Group: [16, 1])).Should().BeEmpty();
        Check(new LinkExpect("linked", Group: [1, 17])).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Speeds: [(1, 2), (16, 2)])).Should().BeEmpty();
        Check(new LinkExpect("linked", Speeds: [(1, 3)])).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Speeds: [(99, 1)])).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Held: [5, 4])).Should().BeEmpty();
        Check(new LinkExpect("linked", Held: [])).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Declined: 2)).Should().BeEmpty();
        Check(new LinkExpect("linked", Declined: 0)).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Dismissed: 1)).Should().BeEmpty();
        Check(new LinkExpect("linked", Dismissed: 0)).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Suspended: 0)).Should().BeEmpty();
        Check(new LinkExpect("linked", Suspended: 1)).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Started: 1)).Should().BeEmpty();
        Check(new LinkExpect("linked", Started: 2)).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Ended: 2)).Should().BeEmpty();
        Check(new LinkExpect("linked", Ended: 1)).Should().NotBeEmpty();
        Check(new LinkExpect("linked", Reason: "visitors_left")).Should().BeEmpty();
        Check(new LinkExpect("linked", Reason: "time_limit")).Should().NotBeEmpty();
    }

    [Test]
    public void Expect_Suspended_CountsTheSuspendedEdges()
    {
        var reading = Link("held", 4260, e: Edge + "|17/2/3/600/0/540/1/0", h: "16");
        Run(Facts([reading], [reading], [new LinkExpect("held", Suspended: 1, Edges: 2)])).Should().BeEmpty();
        Run(Facts([reading], [reading], [new LinkExpect("held", Suspended: 2)])).Should().NotBeEmpty();
    }

    [Test]
    public void Expect_NoEdge_IsEmpty()
    {
        Run(Facts([Ready()], [Ready()], [new LinkExpect("ready", Edges: 0, Held: [], Declined: 0, Dismissed: 0)]))
            .Should().BeEmpty();
    }

    [Test]
    public void Expect_Role_AppliesToThatRoleOnly()
    {
        var a = Link("linked", 4260, speeds: new[] { (1, 2), (16, 2) });
        var b = Link("linked", 4260, speeds: new[] { (1, 2), (16, 2) });
        Run(Facts([a], [b], [new LinkExpect("linked", Role: "a", Speeds: [(1, 2)])])).Should().BeEmpty();
        var bad = Link("linked", 4260, speeds: new[] { (1, 1), (16, 1) });
        var v = Run(Facts([a], [bad], [new LinkExpect("linked", Speeds: [(1, 2)])]));
        v.Should().Contain(x => x.Check == "LK-expect" && x.Detail.StartsWith("b:"));
        v.Should().NotContain(x => x.Check == "LK-expect" && x.Detail.StartsWith("a:"));
    }

    [Test]
    public void Expect_Mode_MustMatchTc()
    {
        var a = Link("ready", 3600, tc: "EveryoneControls");
        Run(Facts([a], [a], [new LinkExpect("ready", Mode: "LowestWins")]))
            .Should().Contain(x => x.Check == "LK-expect" && x.Detail.Contains("LowestWins"));
        var lw = Link("ready", 3600, tc: "LowestWins");
        Run(Facts([lw], [lw], [new LinkExpect("ready", Mode: "LowestWins")])).Should().BeEmpty();
    }

    [Test]
    public void Expect_Route_MatchesTheReadingsRoute()
    {
        var onA = Link("c1", 4260, route: 7);
        var onB = Link("c1", 4260, route: 7);
        var expects = new[] { new LinkExpect("c1", Role: "a", Route: 7), new LinkExpect("c1", Role: "b", Route: 7) };
        Run(Facts([onA], [onB], expects)).Where(v => v.Check != "LK-eq").Should().BeEmpty();

        var nine = Link("c1", 4260, route: 9);
        Run(Facts([onA], [nine], expects)).Should().Contain(v => v.Check == "LK-expect" && v.Detail.StartsWith("b:"));
        var none = Link("c1", 4260, route: null);
        Run(Facts([onA], [none], expects)).Should().Contain(v => v.Check == "LK-expect" && v.Detail.StartsWith("b:"));
    }

    [Test]
    public void Expect_RunningFrom_RangeAndMissingReading()
    {
        HarnessEvent R(string name, int running) =>
            Link(name, name == "pre" ? 4000 : 4600, e: $"16/2/1/{running}/0/540/0/0");
        var expect = new LinkExpect("post", RunningFrom: new LinkRunningFrom("pre", 0, 600));
        foreach (var delta in new[] { 0, 300, 600 })
            Run(Facts([R("pre", 1000), R("post", 1000 + delta)], [R("pre", 1000), R("post", 1000 + delta)], [expect]))
                .Where(v => v.Check == "LK-expect").Should().BeEmpty(delta.ToString());
        foreach (var delta in new[] { 601, -1 })
            Run(Facts([R("pre", 1000), R("post", 1000 + delta)], [R("pre", 1000), R("post", 1000 + delta)], [expect]))
                .Where(v => v.Check == "LK-expect").Should().NotBeEmpty(delta.ToString());

        var unknown = new LinkExpect("post", RunningFrom: new LinkRunningFrom("nowhere", 0, 600));
        Run(Facts([R("pre", 1000), R("post", 1000)], [R("pre", 1000), R("post", 1000)], [unknown]))
            .Should().Contain(v => v.Check == "LK-expect" && v.Detail.Contains("nowhere"));
    }

    [Test]
    public void Expect_LimitRefusedStatsSuspendedHomesRunningStrip()
    {
        // Edge: host 16, visitor 2, homes {1, 5}, running 600. Link() reads limit 72000, strip 3/1/0, refused 0,
        // suspended 0.
        var reading = Link("linked", 4260, e: "16/2/1.5/600/0/540/0/0", limit: 600);
        LinkViolation[] Check(LinkExpect x) => Run(Facts([reading], [reading], [x])).ToArray();

        Check(new LinkExpect("linked", Limit: 600)).Should().BeEmpty();
        Check(new LinkExpect("linked", Limit: 72000)).Should().Contain(v => v.Detail.Contains("limit"));
        var counted = Link("linked", 4260, e: "16/2/1.5/600/0/540/0/0", suspended: 2, refused: 1);
        LinkViolation[] Count(LinkExpect x) => Run(Facts([counted], [counted], [x])).ToArray();
        Count(new LinkExpect("linked", Refused: 1)).Should().BeEmpty();
        Count(new LinkExpect("linked", Refused: 2)).Should().Contain(v => v.Detail.Contains("refused"));
        Count(new LinkExpect("linked", StatsSuspended: 2)).Should().BeEmpty();
        Count(new LinkExpect("linked", StatsSuspended: 1)).Should().Contain(v => v.Detail.Contains("suspended"));
        Check(new LinkExpect("linked", Running: new LinkRange(700, 800))).Should()
            .Contain(v => v.Detail.Contains("running"));
        Check(new LinkExpect("linked", Refused: 0)).Should().BeEmpty();
        Check(new LinkExpect("linked", Refused: 1)).Should().Contain(v => v.Detail.Contains("refused"));
        Check(new LinkExpect("linked", StatsSuspended: 0)).Should().BeEmpty();
        Check(new LinkExpect("linked", StatsSuspended: 1)).Should().Contain(v => v.Detail.Contains("suspended"));
        Check(new LinkExpect("linked", HomeCount: 2)).Should().BeEmpty();
        Check(new LinkExpect("linked", HomeCount: 1)).Should().Contain(v => v.Detail.Contains("homes"));
        Check(new LinkExpect("linked", Running: new LinkRange(600, 600))).Should().BeEmpty();
        Check(new LinkExpect("linked", Running: new LinkRange(0, 60))).Should().Contain(v => v.Detail.Contains("running"));
        Check(new LinkExpect("linked", Draws: 3, Messages: 1)).Should().BeEmpty();
        Check(new LinkExpect("linked", Draws: 0)).Should().Contain(v => v.Detail.Contains("draws"));
        Check(new LinkExpect("linked", Messages: 2)).Should().Contain(v => v.Detail.Contains("messages"));

        var none = Ready();
        Run(Facts([none], [none], [new LinkExpect("ready", HomeCount: 1)])).Should()
            .Contain(v => v.Detail.Contains("no edge"));
        Run(Facts([none], [none], [new LinkExpect("ready", Running: new LinkRange(0, 60))])).Should()
            .Contain(v => v.Detail.Contains("no edge"));
    }

    [Test]
    public void Expect_DrawsFrom_RangeAndMissingReading()
    {
        HarnessEvent R(string name, int timer, int draws)
        {
            var e = Link(name, timer);
            LinkLine.TryParse(e, out var reading).Should().BeTrue();
            var withDraws = reading with { Strip = new LinkStrip(draws, 1, 0) };
            return HarnessEvent.Create(T0, LinkLine.EventName, LinkLine.Fields(withDraws));
        }

        var grows = new LinkExpect("post", DrawsFrom: new LinkRunningFrom("pre", 1, 1_000_000));
        var flat = new LinkExpect("post", DrawsFrom: new LinkRunningFrom("pre", 0, 0));
        Run(Facts([R("pre", 4000, 10), R("post", 4600, 90)], [R("pre", 4000, 10), R("post", 4600, 90)], [grows]))
            .Where(v => v.Check == "LK-expect").Should().BeEmpty();
        Run(Facts([R("pre", 4000, 10), R("post", 4600, 10)], [R("pre", 4000, 10), R("post", 4600, 10)], [grows]))
            .Where(v => v.Check == "LK-expect").Should().NotBeEmpty();
        Run(Facts([R("pre", 4000, 10), R("post", 4600, 10)], [R("pre", 4000, 10), R("post", 4600, 10)], [flat]))
            .Where(v => v.Check == "LK-expect").Should().BeEmpty();
        Run(Facts([R("pre", 4000, 10), R("post", 4600, 11)], [R("pre", 4000, 10), R("post", 4600, 11)], [flat]))
            .Where(v => v.Check == "LK-expect").Should().NotBeEmpty();
        var unknown = new LinkExpect("post", DrawsFrom: new LinkRunningFrom("nowhere", 0, 0));
        Run(Facts([R("post", 4600, 10)], [R("post", 4600, 10)], [unknown])).Should()
            .Contain(v => v.Check == "LK-expect" && v.Detail.Contains("nowhere"));
    }

    [Test]
    public void Expect_UnwrittenReading_IsReportedWhenNoRoleWroteIt()
    {
        Run(Facts([Ready()], [Ready()], [new LinkExpect("ghost", Edges: 1)]))
            .Should().Contain(v => v.Check == "LK-expect" && v.Name == "ghost");
    }

    [Test]
    public void Ticks_EqualRise_WithinTolerance()
    {
        var series = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])]);
        IEnumerable<HarnessEvent> Side(int rise) =>
        [
            Maps(2400, (1, 1000, 1, 1), (16, 5000, 1, 1)),
            Maps(3000, (1, 1000 + 600, 1, 1), (16, 5000 + rise, 1, 1))
        ];
        Run(Facts(Side(600), Side(600), series: series)).Should().BeEmpty();
        Run(Facts(Side(606), Side(606), series: series)).Should().BeEmpty();
    }

    [Test]
    public void Ticks_DifferentRise_IsAViolation()
    {
        var series = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])]);
        IEnumerable<HarnessEvent> Side() =>
        [
            Maps(2400, (1, 1000, 1, 1), (16, 5000, 1, 1)),
            Maps(3000, (1, 1600, 1, 1), (16, 5300, 1, 1))
        ];
        Run(Facts(Side(), Side(), series: series)).Should().Contain(v => v.Check == "LK-ticks");
    }

    [Test]
    public void Ticks_DifferenceDrift_IsAViolation()
    {
        var series = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])]);
        IEnumerable<HarnessEvent> Side() =>
        [
            Maps(2400, (1, 1000, 1, 1), (16, 4000, 1, 1)),
            Maps(3000, (1, 1600, 1, 1), (16, 4607, 1, 1))
        ];
        var v = Run(Facts(Side(), Side(), series: series));
        v.Should().Contain(x => x.Check == "LK-ticks" && x.Detail.Contains("drift"));
    }

    [Test]
    public void Ticks_NoMapsEvent_IsAViolation()
    {
        var series = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])]);
        Run(Facts([], [], series: series, plannedA: [], plannedB: [])).Should().Contain(v => v.Check == "LK-ticks");
    }

    [Test]
    public void Rate_BothMapsAtOneRate()
    {
        var series = new LinkSeriesExpects(Rates: [new LinkRateExpect(1800, [1, 16], 1)]);
        IEnumerable<HarnessEvent> Side(double rate) =>
            [Maps(1800, (1, 10, 2, 1), (16, 10, 2, rate))];
        Run(Facts(Side(1), Side(1), series: series)).Should().BeEmpty();
        Run(Facts(Side(3), Side(3), series: series)).Should().Contain(v => v.Check == "LK-rate");

        // Without a rate named, the maps only have to agree.
        var agree = new LinkSeriesExpects(Rates: [new LinkRateExpect(1800, [1, 16])]);
        Run(Facts(Side(1), Side(1), series: agree)).Should().BeEmpty();
        Run(Facts([Maps(1800, (1, 10, 2, 1), (16, 10, 2, 3))], [Maps(1800, (1, 10, 2, 1), (16, 10, 2, 3))],
            series: agree)).Should().Contain(v => v.Check == "LK-rate");
    }

    [Test]
    public void Double_NeedsAtLeastKSameStamps()
    {
        HarnessEvent[] Doubles() => [Double(5400, "5400", "0"), Double(5500, "5500", "0"), Double(5600, "5600")];
        Run(Facts(Doubles(), [], series: new LinkSeriesExpects(Double: new LinkDoubleExpect(2, []))))
            .Should().Contain(v => v.Check == "LK-double");
        Run(Facts(Doubles(), [], series: new LinkSeriesExpects(Double: new LinkDoubleExpect(1, []))))
            .Should().BeEmpty();
    }

    [Test]
    public void Double_SameOne_IsFollowedByTheLowerSpeedInTheReading()
    {
        var series = new LinkSeriesExpects(Double: new LinkDoubleExpect(1,
            [new LinkDoubleFollow(0, "d1", [1, 16], 0)]));
        var doubles = new[] { Double(5400, "5400") };
        var good = Link("d1", 5500, speeds: new[] { (1, 0), (16, 0) });
        var bad = Link("d1", 5500, speeds: new[] { (1, 0), (16, 1) });
        Run(Facts(doubles.Append(good), [good], series: series)).Should().BeEmpty();
        Run(Facts(doubles.Append(bad), [bad], series: series))
            .Should().Contain(v => v.Check == "LK-double" && v.Name == "d1");
    }

    [Test]
    public void Faults_AnyFaultIsAViolation()
    {
        Run(Facts([Link("ready", 3600, e: "-", faults: 1)], [Ready()]))
            .Should().Contain(v => v.Check == "LK-faults");
        Run(Facts([Ready()], [Link("ready", 3600, e: "-", stripFaults: 2)]))
            .Should().Contain(v => v.Check == "LK-faults");
    }

    [Test]
    public void Names_PlannedOnBothRoles_MissingOnOne_IsAViolation()
    {
        var f = Facts([Ready(), Link("linked", 4260)], [Ready()],
            plannedA: ["ready", "linked"], plannedB: ["ready", "linked"]);
        var v = Run(f);
        v.Should().ContainSingle(x => x.Check == "LK-names").Which.Detail.Should().Contain("role b");
    }

    [Test]
    public void Names_PlannedForOneRole_NeedsOnlyThatRole()
    {
        var a = new[] { Ready(), Link("held", 4260) };
        var b = new[] { Ready() };
        Run(Facts(a, b, plannedA: ["ready", "held"], plannedB: ["ready"])).Should().BeEmpty();
        Run(Facts([a[0]], b, plannedA: ["ready", "held"], plannedB: ["ready"]))
            .Should().ContainSingle(x => x.Check == "LK-names").Which.Detail.Should().Contain("role a");
    }

    [Test]
    public void Names_StepOfARestartedPlan_ThatNeverRan_IsAViolation()
    {
        var f = Facts([Ready()], [Ready()], plannedA: ["ready"], plannedB: ["ready", "after-restart"]);
        Run(f).Should().ContainSingle(x => x.Check == "LK-names" && x.Name == "after-restart");
    }

    [Test]
    public void Names_Ready_IsPlannedOnBothRoles()
    {
        var f = Facts([Link("linked", 4260)], [Ready(), Link("linked", 4260)],
            plannedA: ["linked"], plannedB: ["ready", "linked"]);
        Run(f).Should().Contain(x => x.Check == "LK-names" && x.Name == "ready" && x.Detail.Contains("role a"));
    }

    [Test]
    public void MixedWindow_IsNotJudgedByExpectTicksOrRate()
    {
        var series = new LinkSeriesExpects(
            Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])],
            Rates: [new LinkRateExpect(3000, [1, 16], 1)]);
        var maps = new[]
        {
            Maps(2400, (1, 1000, 1, 1), (16, 5000, 1, 1)),
            Maps(3000, (1, 1600, 1, 3), (16, 5300, 1, 3))
        };
        var linked = Link("linked", 4260, speeds: new[] { (1, 1), (16, 1) });
        var expects = new[] { new LinkExpect("linked", Speeds: [(1, 3)]) };

        // Without the letter pauses, all three fail.
        var clean = Run(Facts(maps.Concat([Ready(), linked]), maps.Concat([Ready(), linked]), expects, series: series));
        clean.Select(v => v.Check).Should().Contain(["LK-expect", "LK-ticks", "LK-rate"]);

        // A letterpause at timer 2700 lies between the maps events, and one at 3900 between the readings 3600 and 4260.
        var mixedMaps = new[]
        {
            Maps(2400, (1, 1000, 1, 1), (16, 5000, 1, 1)),
            LetterPause(2700),
            Maps(3000, (1, 1600, 1, 3), (16, 5300, 1, 3))
        };
        var mixed = VisitLinkCheck.Check(Facts(mixedMaps.Concat([Ready(), LetterPause(3900), linked]),
            mixedMaps.Concat([Ready(), linked]), expects, series: series));
        mixed.Violations.Should().BeEmpty();
        mixed.Mixed.Should().Contain("linked");
    }

    [Test]
    public void MixedWindow_StillJudgesLkEq()
    {
        var a = Link("linked", 4260);
        var b = Link("linked", 4260, e: "16/2/1/660/0/540/0/0");
        var v = VisitLinkCheck.Check(Facts([Ready(), LetterPause(3900), a], [Ready(), b]));
        v.Violations.Should().ContainSingle(x => x.Check == "LK-eq");
        v.Mixed.Should().Contain("linked");
    }

    private static (HarnessEvent[] A, HarnessEvent[] B) Window(HarnessEvent? letterA, HarnessEvent? letterB)
    {
        var linked = Link("linked", 4260, speeds: new[] { (1, 1), (16, 1) });
        HarnessEvent[] Side(HarnessEvent? letter) =>
            letter == null ? [Ready(), linked] : [Ready(), letter, linked];
        return (Side(letterA), Side(letterB));
    }

    [Test]
    public void MixedWindow_ALetterInOneRolesEventsMixesBothRoles()
    {
        var expects = new[] { new LinkExpect("linked", Speeds: [(1, 3)]) };
        var (a, b) = Window(null, LetterPause(3900));
        var result = VisitLinkCheck.Check(Facts(a, b, expects));
        result.Violations.Should().BeEmpty();
        result.Mixed.Should().Contain("linked");
        var (a2, b2) = Window(LetterPause(3900), null);
        VisitLinkCheck.Check(Facts(a2, b2, expects)).Violations.Should().BeEmpty();
    }

    [Test]
    public void MixedWindow_ABoundIsAfterThePreviousReadingAndAtTheReadingsOwnTimer()
    {
        var expects = new[] { new LinkExpect("linked", Speeds: [(1, 3)]) };
        // At the reading's own timer: mixed.
        var (a, b) = Window(LetterPause(4260), LetterPause(4260));
        VisitLinkCheck.Check(Facts(a, b, expects)).Mixed.Should().Contain("linked");
        // At the previous reading's timer, or before it: the reading is judged.
        foreach (var timer in new[] { 3600, 3000 })
        {
            var (a2, b2) = Window(LetterPause(timer), LetterPause(timer));
            var result = VisitLinkCheck.Check(Facts(a2, b2, expects));
            result.Mixed.Should().NotContain("linked", $"timer {timer}");
            result.Violations.Should().Contain(v => v.Check == "LK-expect", $"timer {timer}");
        }
    }

    [Test]
    public void Expect_Group_MustBeExactlyOneGroup()
    {
        var reading = Link("linked", 4260, groups: new[] { new[] { 1, 16, 17 } });
        Run(Facts([reading], [reading], [new LinkExpect("linked", Group: [1, 16])])).Should().NotBeEmpty();
        Run(Facts([reading], [reading], [new LinkExpect("linked", Group: [1, 16, 17])])).Should().BeEmpty();
    }

    [Test]
    public void Ticks_AMapsEventBeyondTheWindow_IsNotTheNearestOne()
    {
        var series = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])]);
        var far = VisitLinkCheck.NearestWindow + 100;
        IEnumerable<HarnessEvent> Side() =>
        [
            Maps(2400, (1, 1000, 1, 1), (16, 5000, 1, 1)),
            Maps(3000 + far, (1, 1600, 1, 1), (16, 5600, 1, 1))
        ];
        Run(Facts(Side(), Side(), series: series)).Should()
            .Contain(v => v.Check == "LK-ticks" && v.Detail.Contains("no two maps events"));
    }

    [Test]
    public void Rate_AMapsEventBeyondTheWindow_IsAViolation()
    {
        var series = new LinkSeriesExpects(Rates: [new LinkRateExpect(1800, [1, 16], 1)]);
        IEnumerable<HarnessEvent> Side() =>
            [Maps(1800 + VisitLinkCheck.NearestWindow + 1, (1, 10, 1, 1), (16, 10, 1, 1))];
        Run(Facts(Side(), Side(), series: series)).Should()
            .Contain(v => v.Check == "LK-rate" && v.Detail.Contains("no maps event within"));
    }

    [Test]
    public void Ticks_MinRise_FailsMapsThatStandStill()
    {
        IEnumerable<HarnessEvent> Still() =>
        [
            Maps(2400, (1, 1000, 1, 0), (16, 5000, 1, 0)),
            Maps(3000, (1, 1000, 1, 0), (16, 5000, 1, 0))
        ];
        var plain = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16])]);
        Run(Facts(Still(), Still(), series: plain)).Should().BeEmpty();
        var rising = new LinkSeriesExpects(Ticks: [new LinkTicksExpect(2400, 3000, [1, 16], 500)]);
        Run(Facts(Still(), Still(), series: rising)).Should()
            .Contain(v => v.Check == "LK-ticks" && v.Detail.Contains("rose by 0"));
        IEnumerable<HarnessEvent> Moving() =>
        [
            Maps(2400, (1, 1000, 1, 1), (16, 5000, 1, 1)),
            Maps(3000, (1, 1600, 1, 1), (16, 5600, 1, 1))
        ];
        Run(Facts(Moving(), Moving(), series: rising)).Should().BeEmpty();
    }

    [Test]
    public void Double_AFollowOnASameZeroDouble_IsNotJudged()
    {
        var series = new LinkSeriesExpects(
            Double: new LinkDoubleExpect(0, [new LinkDoubleFollow(0, "d1", [1, 16], 0)]));
        var bad = Link("d1", 5500, speeds: new[] { (1, 0), (16, 1) });
        Run(Facts([Double(5400, "5400", "0"), bad], [bad], series: series)).Should().BeEmpty();
    }

    [Test]
    public void PlannedNames_ReadsThePlansOfBothRolesAndTheRestarts()
    {
        Plan P(string role, params string[] names) => new(role, "e.log",
            names.Select(n => new PlanStep(new PlanCondition(ConditionKind.TickEquals, 10), "link-read", [n]))
                .ToList());
        var plan = new ScenarioPlan("x", 1000, P("a", "ready", "linked"), P("b", "ready"),
            null!, new RigAction[]
            {
                new RestartInstanceAfterQuit("b", P("b", "after-restart")),
                new ConsoleAt(5, "joinpoint")
            });
        var (a, b) = VisitLinkCheck.PlannedNames(plan);
        a.Should().Equal("ready", "linked");
        b.Should().Equal("ready", "after-restart");
    }

    // ---- A165: a letter pause no letter explains is a violation ----

    private static readonly SeedInfo TwoColonies = new("two-colony", true, true, 16, [0, 1],
        [new SeedColony(16, 0), new SeedColony(18, 1)]);

    private static ScenarioPlan Row(string name) =>
        Scenarios.Build(new ScenarioOptions(name, TwoColonies, "/runs/r", Ticks: Scenarios.DefaultTicks(name),
            ModeA: name == "vl12" ? LaunchMode.Windowed : LaunchMode.Batch));

    /// The row's readings in order, each at its own timer 3600 + 600 * i, the same on both roles, and a letter pause
    /// of A's (or B's) just before the last reading.
    private static LinkFacts RowFacts(string name, HarnessEvent? pauseA, HarnessEvent? pauseB)
    {
        var plan = Row(name);
        var names = plan.LinkExpects!.Select(x => x.Name).Distinct().ToList();
        HarnessEvent[] Side(HarnessEvent? pause)
        {
            var list = new List<HarnessEvent>();
            for (var i = 0; i < names.Count; i++)
            {
                if (pause != null && i == names.Count - 1)
                    list.Add(pause);
                list.Add(Link(names[i], 3600 + 600 * i, e: "-"));
            }

            return list.ToArray();
        }

        return Facts(Side(pauseA), Side(pauseB), plan.LinkExpects);
    }

    private static int LastTimer(string name) =>
        3600 + 600 * (Row(name).LinkExpects!.Select(x => x.Name).Distinct().Count() - 1);

    [TestCase("vl1")]
    [TestCase("vl1s")]
    [TestCase("vl3")]
    [TestCase("vl4")]
    [TestCase("vl10")]
    [TestCase("vl11")]
    [TestCase("vl12")]
    [TestCase("vl13")]
    [TestCase("vl15")]
    [TestCase("vl17")]
    [TestCase("vl18")]
    [TestCase("vl19")]
    public void UnexplainedLetterPause_FailsTheVisitRow(string row)
    {
        var timer = LastTimer(row) - 10;
        foreach (var onA in new[] { true, false })
        {
            var pause = LetterPause(timer, "-");
            var result = VisitLinkCheck.Check(RowFacts(row, onA ? pause : null, onA ? null : pause));
            result.Violations.Should().Contain(v => v.Check == "LK-letter", $"{row} onA={onA}");
        }
    }

    [Test]
    public void UnexplainedLetterPause_NamesTheTimerAndTheLetter()
    {
        var v = Run(Facts([Ready(), LetterPause(3900, "-"), Link("linked", 4260)], [Ready(), Link("linked", 4260)]));
        var one = v.Should().ContainSingle(x => x.Check == "LK-letter").Subject;
        one.Name.Should().Be("letterpause");
        one.Detail.Should().Contain("3900").And.Contain("letter -");
    }

    [Test]
    public void AbsentServerLine_APresentLineFails_AnAbsentOneAndOtherRowsPass()
    {
        const string absent = "Time control: dropped ";
        LinkFacts With(IReadOnlyList<string>? log, IReadOnlyList<string>? lines) => Facts(
            [Ready(), Link("linked", 4260)], [Ready(), Link("linked", 4260)]) with
        {
            ServerLog = log, AbsentServerLines = lines
        };
        var hit = Run(With(["Time control: dropped MapTimeSpeed for map 6 from anna: held."], [absent]));
        hit.Should().ContainSingle(x => x.Check == "LK-server").Which.Detail.Should().Contain("map 6");
        Run(With(["Offline: sent a pause for map 6"], [absent])).Should().BeEmpty();
        Run(With([], [absent])).Should().BeEmpty();
        Run(With(["Time control: dropped MapTimeSpeed for map 6 from anna: held."], null)).Should().BeEmpty();
        Run(With(null, [absent])).Should().BeEmpty();
    }

    [Test]
    public void UnexplainedLetterPause_InAnyWindowFails_EvenBetweenReadings()
    {
        // After the last reading, before the first and between maps events: no reading's window is needed.
        var v = Run(Facts([Ready(), Link("linked", 4260), LetterPause(9000, "-")],
            [Ready(), Link("linked", 4260)]));
        v.Should().Contain(x => x.Check == "LK-letter");
    }

    [TestCase("vl1")]
    [TestCase("vl1s")]
    [TestCase("vl3")]
    [TestCase("vl4")]
    [TestCase("vl10")]
    [TestCase("vl13")]
    [TestCase("vl17")]
    [TestCase("vl18")]
    public void RealLetterPause_StaysMixed(string row)
    {
        var timer = LastTimer(row) - 10;
        var lastName = Row(row).LinkExpects!.Last().Name;
        var result = VisitLinkCheck.Check(RowFacts(row, LetterPause(timer, "ThreatBig@2"), null));
        result.Violations.Should().NotContain(v => v.Check == "LK-letter");
        result.Mixed.Should().Contain(lastName);
    }

    private static HarnessEvent LetterPauseOn(int timer, int mapTicks, string letter, int? letterMapTicks) =>
        letterMapTicks is { } lt
            ? HarnessEvent.Create(T0, "letterpause", ("map", "2"), ("mapTicks", mapTicks.ToString()),
                ("timer", timer.ToString()), ("letter", letter), ("letterMap", "1"), ("letterMapTicks", lt.ToString()))
            : HarnessEvent.Create(T0, "letterpause", ("map", "2"), ("mapTicks", mapTicks.ToString()),
                ("timer", timer.ToString()), ("letter", letter));

    [Test]
    public void PropagatedLetterPause_ExplainedInTheLetterMapsOwnTicks_IsNotAViolation()
    {
        // A's map got ThreatBig at 20000 and stopped; the link paused B's map, whose own ticks are 24000. B's event
        // names the letter in A's tick base. Without letterMapTicks the same event reads as unexplained.
        var a = LetterPauseOn(3900, 20000, "ThreatBig@20000", null);
        var b = LetterPauseOn(3900, 24000, "ThreatBig@20000", 20000);
        Run(Facts([Ready(), a, Link("linked", 4260)], [Ready(), b, Link("linked", 4260)]))
            .Should().NotContain(x => x.Check == "LK-letter");
        var unnamed = LetterPauseOn(3900, 24000, "ThreatBig@20000", null);
        Run(Facts([Ready(), Link("linked", 4260)], [Ready(), unnamed, Link("linked", 4260)]))
            .Should().Contain(x => x.Check == "LK-letter");
    }

    [Test]
    public void PropagatedLetterPause_WithOneWatcher_IsNotAViolation()
    {
        // vl1s: only A has a watcher; the letter arrived on the other map.
        var a = LetterPauseOn(3900, 24000, "ThreatBig@9000", 9000);
        Run(Facts([Ready(), a, Link("linked", 4260)], [Ready(), Link("linked", 4260)]))
            .Should().NotContain(x => x.Check == "LK-letter");
    }

    [Test]
    public void LetterPause_ALetterThatIsOldIsNotAnExplanation()
    {
        // The letter arrived at map tick 5 - 600 - 1 or earlier: far before the pause.
        var old = HarnessEvent.Create(T0, "letterpause", ("map", "1"), ("mapTicks", "5000"), ("timer", "3900"),
            ("letter", "ThreatBig@100"));
        Run(Facts([Ready(), old, Link("linked", 4260)], [Ready(), Link("linked", 4260)]))
            .Should().Contain(x => x.Check == "LK-letter");
        var near = HarnessEvent.Create(T0, "letterpause", ("map", "1"), ("mapTicks", "5000"), ("timer", "3900"),
            ("letter", "ThreatBig@4998"));
        Run(Facts([Ready(), near, Link("linked", 4260)], [Ready(), Link("linked", 4260)]))
            .Should().NotContain(x => x.Check == "LK-letter");
        var edge = HarnessEvent.Create(T0, "letterpause", ("map", "1"), ("mapTicks", "5000"), ("timer", "3900"),
            ("letter", $"ThreatBig@{5000 - VisitLinkCheck.LetterWindow}"));
        Run(Facts([Ready(), edge, Link("linked", 4260)], [Ready(), Link("linked", 4260)]))
            .Should().NotContain(x => x.Check == "LK-letter");
        var beyond = HarnessEvent.Create(T0, "letterpause", ("map", "1"), ("mapTicks", "5000"), ("timer", "3900"),
            ("letter", $"ThreatBig@{4999 - VisitLinkCheck.LetterWindow}"));
        Run(Facts([Ready(), beyond, Link("linked", 4260)], [Ready(), Link("linked", 4260)]))
            .Should().Contain(x => x.Check == "LK-letter");
    }

    [Test]
    public void LetterPause_ALetterAfterThePauseOrAMalformedFieldIsNotAnExplanation()
    {
        foreach (var letter in new[] { "ThreatBig@5001", "ThreatBig", "@50", "@4990", "ThreatBig@x", "" })
        {
            var e = HarnessEvent.Create(T0, "letterpause", ("map", "1"), ("mapTicks", "5000"), ("timer", "3900"),
                ("letter", letter));
            Run(Facts([Ready(), e, Link("linked", 4260)], [Ready(), Link("linked", 4260)]))
                .Should().Contain(x => x.Check == "LK-letter", $"letter '{letter}'");
        }
    }
}
