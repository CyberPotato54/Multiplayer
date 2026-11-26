using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkDescribeTest
{
    private static VisitEdge Edge(int running = 0) => new() { HomeMapIds = [1, 2], RunningTicks = running };

    private static VisitLinkState Sample()
    {
        var s = new VisitLinkState();
        s.Edges[new VisitKey(10, 100)] = Edge();
        s.Edges[new VisitKey(11, 200)] = Edge();
        s.Dismissed[new VisitKey(12, 100)] = 60;
        s.Declined.Add(new VisitKey(13, 100));
        s.Declined.Add(new VisitKey(13, 200));
        s.HeldMaps.Add(4);
        s.HeldMaps.Add(5);
        s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 2 };
        s.Requests[2] = new SpeedRequest { Timer = 100, Lowest = 3 };
        return s;
    }

    [Test]
    public void Describe_EqualStates_GiveEqualText()
    {
        var a = Sample();
        var b = new VisitLinkState();
        b.Requests[2] = new SpeedRequest { Timer = 100, Lowest = 3 };
        b.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 2 };
        b.HeldMaps.Add(5);
        b.HeldMaps.Add(4);
        b.Declined.Add(new VisitKey(13, 200));
        b.Declined.Add(new VisitKey(13, 100));
        b.Dismissed[new VisitKey(12, 100)] = 60;
        b.Edges[new VisitKey(11, 200)] = Edge();
        b.Edges[new VisitKey(10, 100)] = Edge();
        Assert.That(VisitLinkRules.Describe(b), Is.EqualTo(VisitLinkRules.Describe(a)));
    }

    [Test]
    public void Describe_ChangesWithEveryField()
    {
        var k = new VisitKey(10, 100);
        var mutations = new List<Action<VisitLinkState>>
        {
            s => s.Edges[k].HomeMapIds = [1, 3],
            s => s.Edges[k].RunningTicks = 5,
            s => s.Edges[k].EmptyTicks = 5,
            s => s.Edges[k].StartedAtTimer = 5,
            s => s.Edges[k].Suspended = true,
            s => s.Edges[k].EndedBy = 1,
            s => s.Dismissed[new VisitKey(12, 100)] = 120,
            s => s.Declined.Remove(new VisitKey(13, 100)),
            s => s.HeldMaps.Add(6),
            s => s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 1 },
            s => s.Requests[1] = new SpeedRequest { Timer = 101, Lowest = 2 },
            s => s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 2, ServerPause = true },
            s => s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = true },
            s => s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = true, VoteUnion = 1 },
            s => s.Requests[1] = new SpeedRequest { Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true },
        };
        var baseText = VisitLinkRules.Describe(Sample());
        var seen = new HashSet<string> { baseText };
        foreach (var m in mutations)
        {
            var s = Sample();
            m(s);
            Assert.That(seen.Add(VisitLinkRules.Describe(s)), Is.True);
        }
    }

    [Test]
    public void Describe_HasNoWhitespace() =>
        Assert.That(VisitLinkRules.Describe(Sample()), Does.Not.Match(@"\s"));

    // Ruling A132: an entry that holds only a vote's mark has no Lowest ('-'); the Voted flag is the field 'v' followed
    // by the union the vote wrote.
    [Test]
    public void Describe_AVoteMark_WritesVAndTheUnion_AndNoRequestAsADash()
    {
        var s = new VisitLinkState();
        s.Requests[3] = new SpeedRequest
        {
            Timer = 100, Lowest = VisitLinkRules.NoRequest, Voted = true, VoteUnion = 1,
        };
        s.Requests[4] = new SpeedRequest { Timer = 100, Lowest = 2, Voted = true };
        s.Requests[5] = new SpeedRequest { Timer = 100, Lowest = 0, ServerPause = true };
        Assert.That(VisitLinkRules.Describe(s), Is.EqualTo("e=-;h=-;d=-;c=-;q=3/100/-/v1|4/100/2/v0|5/100/0/p"));
    }

    [Test]
    public void Describe_EmptyState_IsADash() =>
        Assert.That(VisitLinkRules.Describe(new VisitLinkState()), Is.EqualTo("-"));
}
