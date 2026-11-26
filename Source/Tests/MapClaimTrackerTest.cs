using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class MapClaimTrackerTest
{
    [Test]
    public void Tracker_ReportsEachMapOnce()
    {
        var t = new MapClaimTracker();
        Assert.That(t.Due(0f, true, 1, false, new[] { 3, 0 }), Is.EqualTo(new[] { 0, 3 }));
        Assert.That(t.Due(5f, true, 1, false, new[] { 0, 3, 5 }), Is.EqualTo(new[] { 5 }));
    }

    [Test]
    public void Tracker_ThrottlesToFiveSeconds()
    {
        var t = new MapClaimTracker();
        Assert.That(t.Due(0f, true, 1, false, new[] { 0 }), Is.EqualTo(new[] { 0 }));
        Assert.That(t.Due(4.9f, true, 1, false, new[] { 0, 7 }), Is.Empty);
        Assert.That(t.Due(5f, true, 1, false, new[] { 0, 7 }), Is.EqualTo(new[] { 7 }));
    }

    [Test]
    public void Tracker_FactionChange_ForgetsTheList()
    {
        var t = new MapClaimTracker();
        t.Due(0f, true, 1, false, new[] { 0, 3 });
        Assert.That(t.Due(5f, true, 2, false, new[] { 0, 3 }), Is.EqualTo(new[] { 0, 3 }));
    }

    [Test]
    public void Tracker_SpectatorAndHosted_ReportNothing()
    {
        var t = new MapClaimTracker();
        Assert.That(t.Due(0f, true, 1, true, new[] { 0 }), Is.Empty);
        Assert.That(t.Due(10f, false, 1, false, new[] { 0 }), Is.Empty);
        Assert.That(t.Due(20f, true, 1, false, new[] { 0 }), Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public void Tracker_SkipsNegativeIds()
    {
        var t = new MapClaimTracker();
        Assert.That(t.Due(0f, true, 1, false, new[] { -1, 2 }), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void IsDue_AgreesWithDue_AndTheEmptyResultIsShared()
    {
        var t = new MapClaimTracker();
        Assert.That(t.IsDue(0f, false), Is.False);
        Assert.That(t.IsDue(0f, true), Is.True);
        var first = t.Due(0f, true, 1, false, new[] { 0 });
        Assert.That(first, Is.EqualTo(new[] { 0 }));
        Assert.That(t.IsDue(4.9f, true), Is.False);
        Assert.That(t.IsDue(5f, true), Is.True);
        Assert.That(t.Due(4.9f, true, 1, false, new[] { 0 }), Is.SameAs(t.Due(4.9f, true, 1, false, new[] { 1 })));
        Assert.That(t.Due(1f, false, 1, false, new[] { 0 }), Is.SameAs(t.Due(2f, false, 1, false, new[] { 0 })));
    }

    [Test]
    public void Command_Text()
    {
        Assert.That(MapClaimTracker.Command(12), Is.EqualTo("/offline claim 12 auto"));
    }
}
