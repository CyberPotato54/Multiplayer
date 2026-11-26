using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class LinkLineTest
{
    private static readonly DateTime Now = new(2026, 11, 18, 3, 0, 0, DateTimeKind.Utc);

    internal static LinkReading Sample(string name = "linked", string e = "16/2/1/600/0/540/0/0", string reason = "-",
        string tc = "EveryoneControls") =>
        LinkLine.Reading(name, 4260, true, "e=" + e + ";h=-;d=-;c=-;q=-", new[] { (1, 2), (16, 2) },
            new[] { (1, 5200), (16, 7000) }, new[] { new[] { 1, 16 } }, 16, 72000, 123456, -77,
            new LinkStats(5, 1, 0, 0, 0, 0, 0, 0), reason == "-" ? null : reason.Replace('_', ' '),
            new LinkStrip(3, 1, 0), 2, false, tc);

    [Test]
    public void RoundTrip_FullReading()
    {
        var r = Sample(reason: "visitors_left");
        var fields = LinkLine.Fields(r);
        foreach (var f in fields)
            f.Value.Should().NotBeEmpty().And.NotContainAny(" ", "\t", "\n");

        var ev = HarnessEvent.Create(Now, LinkLine.EventName, fields);
        EventLine.TryParse(EventLine.Format(ev), out var fromText).Should().BeTrue();
        LinkLine.TryParse(fromText, out var back).Should().BeTrue();
        back.Should().Be(r);
        back.Edges.Should().ContainSingle();
        back.Groups.Should().ContainSingle().Which.Should().Equal(1, 16);
        back.Speeds.Should().Equal((1, 2), (16, 2));
    }

    [Test]
    public void FieldOrder_IsTheEventsOrder_AndTcIsLast()
    {
        LinkLine.Fields(Sample()).Select(f => f.Key).Should().Equal("name", "timer", "flag", "e", "h", "d", "c", "q",
            "speeds", "ticks", "groups", "route", "limit", "digest", "input", "stats", "reason", "strip", "local",
            "admin", "tc");
    }

    [Test]
    public void EmptyLists_AreADash()
    {
        var r = LinkLine.Reading("ready", 3600, false, "-", Array.Empty<(int, int)>(), Array.Empty<(int, int)>(),
            Array.Empty<int[]>(), null, 72000, 5, 0, new LinkStats(0, 0, 0, 0, 0, 0, 0, 0), null,
            new LinkStrip(0, 0, 0), 1, true, "EveryoneControls");
        var f = LinkLine.Fields(r).ToDictionary(x => x.Key, x => x.Value);
        foreach (var key in new[] { "e", "h", "d", "c", "q", "speeds", "ticks", "groups", "route", "reason" })
            f[key].Should().Be("-");

        LinkLine.TryParse(HarnessEvent.Create(Now, LinkLine.EventName, LinkLine.Fields(r)), out var back)
            .Should().BeTrue();
        back.Should().Be(r);
        back.Edges.Should().BeEmpty();
        back.Route.Should().BeNull();
        back.Reason.Should().BeNull();
    }

    [Test]
    public void Reason_SpacesBecomeUnderscores()
    {
        var r = Sample(reason: "visitors left");
        LinkLine.Fields(r).Single(f => f.Key == "reason").Value.Should().Be("visitors_left");
        LinkLine.TryParse(HarnessEvent.Create(Now, LinkLine.EventName, LinkLine.Fields(r)), out var back)
            .Should().BeTrue();
        back.Reason.Should().Be("visitors left");
    }

    [Test]
    public void Tc_RoundTrips()
    {
        var r = Sample(tc: "LowestWins");
        var fields = LinkLine.Fields(r);
        fields[^1].Should().Be(("tc", "LowestWins"));
        LinkLine.TryParse(HarnessEvent.Create(Now, LinkLine.EventName, fields), out var back).Should().BeTrue();
        back.Tc.Should().Be("LowestWins");
    }

    [Test]
    public void TryParse_RefusesAnotherEventOrAMissingField()
    {
        LinkLine.TryParse(HarnessEvent.Create(Now, "maps", ("timer", "1")), out _).Should().BeFalse();
        var fields = LinkLine.Fields(Sample()).Where(f => f.Key != "tc").ToArray();
        LinkLine.TryParse(HarnessEvent.Create(Now, LinkLine.EventName, fields), out _).Should().BeFalse();
    }

    [Test]
    public void Describe_SplitsIntoTheFiveParts()
    {
        var parts = LinkLine.SplitDescribe("e=16/2/1.3/600/0/540/0/0|17/2/1/60/0/0/1/0;h=4|5;d=-;c=16/2;q=1/60/2");
        parts.E.Should().Equal("16/2/1.3/600/0/540/0/0", "17/2/1/60/0/0/1/0");
        parts.H.Should().Equal("4", "5");
        parts.D.Should().BeEmpty();
        parts.C.Should().Equal("16/2");
        parts.Q.Should().Equal("1/60/2");
        var none = LinkLine.SplitDescribe("-");
        none.E.Should().BeEmpty();
        none.H.Should().BeEmpty();
        none.Q.Should().BeEmpty();
    }

    [Test]
    public void Edge_ParsesTheEightFields()
    {
        LinkEdge.TryParse("16/2/1.3/600/30/540/1/2", out var edge).Should().BeTrue();
        edge.Should().Be(new LinkEdge(16, 2, new[] { 1, 3 }, 600, 30, 540, true, 2));
        edge.Homes.Should().Equal(1, 3);
        LinkEdge.TryParse("16/2/-/0/0/0/0/0", out var none).Should().BeTrue();
        none.Homes.Should().BeEmpty();
        LinkEdge.TryParse("16/2", out _).Should().BeFalse();
    }

    [Test]
    public void Double_WritesBothStamps_AndSameWhenEqual()
    {
        var f = DoubleLine.Fields("speed", 5400, 5400).ToDictionary(x => x.Key, x => x.Value);
        f["kind"].Should().Be("speed");
        f["timerA"].Should().Be("5400");
        f["timerB"].Should().Be("5400");
        f["same"].Should().Be("1");
        DoubleLine.Fields("vote", 5400, 5401).Single(x => x.Key == "same").Value.Should().Be("0");
    }
}
