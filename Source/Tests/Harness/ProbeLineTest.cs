using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class ProbeLineTest
{
    private static readonly DateTime Now = new(2026, 11, 18, 3, 0, 0, DateTimeKind.Utc);

    internal static ProbeReading Sample() => new("p1", 16, 5200, 1204, 252000000L, 4100, 4500, -1,
        new[] { ("Psyfocus", 6000), ("Skip", -1) }, 3000, 5100, 4800, -99999, -60000, 4000,
        new[] { ("Gun_AssaultRifle", 5150) });

    [Test]
    public void RoundTrip()
    {
        var r = Sample();
        var fields = ProbeLine.Fields(r);
        foreach (var f in fields)
            f.Value.Should().NotBeEmpty().And.NotContainAny(" ", "\t", "\n");

        var ev = HarnessEvent.Create(Now, ProbeLine.EventName, fields);
        EventLine.TryParse(EventLine.Format(ev), out var fromText).Should().BeTrue();
        ProbeLine.TryParse(fromText, out var back).Should().BeTrue();
        back.Should().Be(r);

        // Every member, against the literals of Sample, so a formatter that writes the wrong member shows.
        back.Name.Should().Be("p1");
        back.MapId.Should().Be(16);
        back.MapTicks.Should().Be(5200);
        back.PawnId.Should().Be(1204);
        back.Age.Should().Be(252000000L);
        back.Sleep.Should().Be(4100);
        back.Lovin.Should().Be(4500);
        back.Escape.Should().Be(-1);
        back.Abilities.Should().Equal(("Psyfocus", 6000), ("Skip", -1));
        back.Xp.Should().Be(3000);
        back.Job.Should().Be(5100);
        back.Ingest.Should().Be(4800);
        back.Combat.Should().Be(-99999);
        back.Rec.Should().Be(-60000);
        back.Wearout.Should().Be(4000);
        back.Shots.Should().Equal(("Gun_AssaultRifle", 5150));

        ProbeLine.Fields(r).Select(f => f.Value).Should().Equal("p1", "16", "1204", "5200", "252000000", "4100", "4500",
            "-1", "Psyfocus:6000,Skip:-1", "3000", "5100", "4800", "-99999", "-60000", "4000", "Gun_AssaultRifle:5150");
    }

    [Test]
    public void Equals_ComparesEveryMember()
    {
        var r = Sample();
        r.Equals(Sample()).Should().BeTrue();
        r.GetHashCode().Should().Be(Sample().GetHashCode());
        (r with { MapTicks = 1 }).Equals(r).Should().BeFalse();
        (r with { Age = 1 }).Equals(r).Should().BeFalse();
        (r with { Wearout = 1 }).Equals(r).Should().BeFalse();
        (r with { Abilities = new[] { ("Psyfocus", 6001), ("Skip", -1) } }).Equals(r).Should().BeFalse();
        (r with { Shots = new[] { ("Gun_AssaultRifle", 5151) } }).Equals(r).Should().BeFalse();
    }

    [Test]
    public void EmptyLists_AreADash_AndRoundTrip()
    {
        var r = Sample() with { Abilities = Array.Empty<(string, int)>(), Shots = Array.Empty<(string, int)>() };
        var f = ProbeLine.Fields(r).ToDictionary(x => x.Key, x => x.Value);
        f["abilities"].Should().Be("-");
        f["shots"].Should().Be("-");
        ProbeLine.TryParse(HarnessEvent.Create(Now, ProbeLine.EventName, ProbeLine.Fields(r)), out var back)
            .Should().BeTrue();
        back.Should().Be(r);
    }

    [Test]
    public void FieldOrder_IsTheEventsOrder()
    {
        ProbeLine.Fields(Sample()).Select(f => f.Key).Should().Equal("name", "map", "pawn", "mapTicks", "age", "sleep",
            "lovin", "escape", "abilities", "xp", "job", "ingest", "combat", "rec", "wear", "shots");
    }

    [Test]
    public void TryParse_RefusesAnotherEventAndAMissingField()
    {
        ProbeLine.TryParse(HarnessEvent.Create(Now, "link", ("name", "x")), out _).Should().BeFalse();
        var fields = ProbeLine.Fields(Sample()).Where(f => f.Key != "wear").ToArray();
        ProbeLine.TryParse(HarnessEvent.Create(Now, ProbeLine.EventName, fields), out _).Should().BeFalse();
    }
}
