using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class CatchUpTrackerTest
{
    private static List<CatchUpRecord> Run(CatchUpTracker tracker, params (double t, int behind)[] frames)
    {
        var records = new List<CatchUpRecord>();
        var timer = 1000;
        foreach (var (t, behind) in frames)
        {
            var record = tracker.Observe(t, timer++, behind);
            if (record != null)
                records.Add(record);
        }
        return records;
    }

    [Test]
    public void Over90ThenUnder30_GivesOneRecord()
    {
        var records = Run(new CatchUpTracker(), (0.0, 10), (1.0, 120), (2.0, 1215), (4.0, 400), (7.0, 25));
        records.Should().ContainSingle();
        records[0].MaxBehind.Should().Be(1215);
        records[0].StartSeconds.Should().Be(1.0);
        records[0].Seconds.Should().BeApproximately(6.0, 1e-9);
        records[0].Timer.Should().Be(1004);
    }

    [Test]
    public void FirstReadingOver90_Starts()
    {
        var records = Run(new CatchUpTracker(), (5.0, 1215), (6.0, 600), (8.0, 20));
        records.Should().ContainSingle();
        records[0].StartSeconds.Should().Be(5.0);
        records[0].Seconds.Should().BeApproximately(3.0, 1e-9);
        records[0].MaxBehind.Should().Be(1215);
    }

    [Test]
    public void NeverOver90_GivesNone()
    {
        Run(new CatchUpTracker(), (0.0, 10), (1.0, 80), (2.0, 90), (3.0, 20)).Should().BeEmpty();
    }

    // Pin for the mutation that leaves the tracker open after its record: every later frame under 30 would write one.
    [Test]
    public void TwoCatchUps_GiveTwoRecords()
    {
        var records = Run(new CatchUpTracker(), (0.0, 120), (1.0, 20), (2.0, 10), (3.0, 15), (4.0, 150), (5.0, 20));
        records.Should().HaveCount(2);
        records[0].StartSeconds.Should().Be(0.0);
        records[1].StartSeconds.Should().Be(4.0);
        records[1].MaxBehind.Should().Be(150);
    }

    // Pin for the mutation that ends the catch-up at 30 or less: the plan's rule is a reading under 30.
    [Test]
    public void ReadingOfExactly30_DoesNotEnd()
    {
        Run(new CatchUpTracker(), (0.0, 120), (1.0, 30)).Should().BeEmpty();
    }

    // Pin for the mutation that starts a catch-up at 90 or more: the plan's rule is a reading over 90.
    [Test]
    public void ReadingOfExactly90_DoesNotStart()
    {
        Run(new CatchUpTracker(), (0.0, 90), (1.0, 10)).Should().BeEmpty();
    }
}