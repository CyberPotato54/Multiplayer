using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class StopTrackerTest
{
    [Test]
    public void MovingTimer_GivesNoStop()
    {
        var tracker = new StopTracker();
        for (var i = 0; i < 200; i++)
            tracker.Observe(i * 0.02, 100 + i, false).Should().BeNull();
    }

    [Test]
    public void OneSecondStand_GivesOneStop()
    {
        var tracker = new StopTracker();
        var records = new List<StopRecord>();
        for (var i = 0; i <= 50; i++)
            Add(records, tracker.Observe(i * 0.02, 100, false));
        Add(records, tracker.Observe(1.02, 101, false));
        records.Should().ContainSingle();
        records[0].Timer.Should().Be(100);
        records[0].StartSeconds.Should().Be(0.0);
        records[0].Seconds.Should().BeApproximately(1.02, 1e-9);
    }

    [Test]
    public void ShortStand_IsDropped()
    {
        var tracker = new StopTracker();
        tracker.Observe(0.0, 100, false).Should().BeNull();
        tracker.Observe(0.2, 100, false).Should().BeNull();
        tracker.Observe(0.4, 101, false).Should().BeNull();
        tracker.Close(0.45).Should().BeNull();
    }

    // Pin for the mutation that makes the minimum exclusive: a stand of exactly 0.5 s is a stop.
    [Test]
    public void StandOfExactlyHalfASecond_IsAStop()
    {
        var tracker = new StopTracker();
        tracker.Observe(0.0, 100, false);
        tracker.Observe(0.5, 101, false).Should().NotBeNull();
    }

    [Test]
    public void FrameGap_IsAStop()
    {
        var tracker = new StopTracker();
        tracker.Observe(0.0, 5, false).Should().BeNull();
        var record = tracker.Observe(2.5, 6, false);
        record.Should().NotBeNull();
        record!.Seconds.Should().BeApproximately(2.5, 1e-9);
        record.Timer.Should().Be(5);
    }

    [Test]
    public void LongEventFlag_AnyFrame()
    {
        var tracker = new StopTracker();
        tracker.Observe(0.0, 7, false);
        tracker.Observe(0.5, 7, true);
        tracker.Observe(1.0, 7, false);
        var record = tracker.Observe(1.5, 8, false);
        record.Should().NotBeNull();
        record!.LongEvent.Should().BeTrue();
    }

    [Test]
    public void Close_EndsAnOpenStand()
    {
        var tracker = new StopTracker();
        tracker.Observe(0.0, 9, false);
        tracker.Observe(1.5, 9, false);
        var record = tracker.Close(3.0);
        record.Should().NotBeNull();
        record!.Seconds.Should().BeApproximately(3.0, 1e-9);
        record.Timer.Should().Be(9);
        tracker.Close(3.5).Should().BeNull();
    }

    [Test]
    public void Reset_StartsFresh()
    {
        var tracker = new StopTracker();
        tracker.Observe(0.0, 5, false);
        tracker.Reset();
        tracker.Observe(9.0, 900, false).Should().BeNull();
    }

    private static void Add(List<StopRecord> list, StopRecord? record)
    {
        if (record != null)
            list.Add(record);
    }
}
