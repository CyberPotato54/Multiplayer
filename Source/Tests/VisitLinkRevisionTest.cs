using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class VisitLinkRevisionTest
{
    private const int HostMap = 10, HomeA = 1, FacA = 100;
    private static readonly VisitKey Key = new(HostMap, FacA);

    private static VisitLinkState Linked()
    {
        var s = new VisitLinkState();
        s.Edges[Key] = new VisitEdge { HomeMapIds = [HomeA] };
        return s;
    }

    [Test]
    public void Census_BumpsTheRevisionOnce()
    {
        var s = new VisitLinkState();
        VisitLinkRules.Census(s, new CensusInput(60, true, [1, 10], [FacA],
            new Dictionary<VisitKey, int> { [Key] = 1 }, new Dictionary<int, int[]> { [FacA] = [HomeA] },
            new List<VisitKey>(), new Dictionary<int, byte>()));
        Assert.That(s.Revision, Is.EqualTo(1));
    }

    [Test]
    public void NoteServerPause_Bumps()
    {
        var s = Linked();
        VisitLinkRules.NoteServerPause(s, HostMap);
        Assert.That(s.Revision, Is.EqualTo(1));
    }

    [Test]
    public void NoteResume_BumpsOnlyWhenHeld()
    {
        var s = Linked();
        VisitLinkRules.NoteResume(s, HostMap);
        Assert.That(s.Revision, Is.EqualTo(0));
        s.HeldMaps.Add(HostMap);
        VisitLinkRules.NoteResume(s, HostMap);
        Assert.That(s.Revision, Is.EqualTo(1));
    }

    [Test]
    public void ApplyMapSpeed_BumpsOnAMarkChange_NotOnAPlainWrite()
    {
        var s = Linked();
        VisitLinkRules.ApplyMapSpeed(s, HostMap, 100, 2, false);
        Assert.That(s.Revision, Is.EqualTo(0));
        VisitLinkRules.ApplyMapSpeed(s, HostMap, 101, 0, true);
        Assert.That(s.Revision, Is.EqualTo(1));
        VisitLinkRules.ApplyMapSpeed(s, HostMap, 102, 2, false);
        Assert.That(s.Revision, Is.EqualTo(2));
    }

    // Ruling A132: the Voted mark changes no group, so a vote that lifts no mark adds no revision.
    [Test]
    public void ApplyVote_MarksVoted_AddsNoRevision()
    {
        var s = Linked();
        VisitLinkRules.ApplyVote(s, HostMap, 100, 2, false, [new(HostMap, 2)]);
        Assert.That(s.Requests[HostMap].Voted, Is.True);
        Assert.That(s.Revision, Is.EqualTo(0));
    }

    [Test]
    public void RecordRequest_AddsNoRevision()
    {
        var s = Linked();
        VisitLinkRules.RecordRequest(s, HostMap, 100, 2, true);
        Assert.That(s.Revision, Is.EqualTo(0));
    }
}
