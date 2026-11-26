using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class SyncStatsParserTest
{
    [Test]
    public void Parse_ReadsTheMonitorPlayersAndSegments()
    {
        var poll = SyncStatsParser.Parse(1, 18000, Recordings.CleanBlock.Split('\n'));

        poll.Epoch.Should().Be(1);
        poll.ServerTick.Should().Be(18000);
        poll.Monitor.Should().Be(new MonitorLine("Report", "HarnessA", 17970, 1));
        poll.Players.Should().HaveCount(2);
        poll.Players[0].Should().Be(new PlayerLine("HarnessA", true, 0, 0, 0, -1, false, -1));
        poll.Players[1].Should().Be(new PlayerLine("HarnessB", false, 598, 596, 2, 17970, false, -1));
        poll.Segments.Should().ContainSingle().Which.Should()
            .Be(new SegmentLine("HarnessB", "HarnessA", 60, 17970, 598, 596, 2, "open"));
    }

    [Test]
    public void IsSyncStatsLine_RecognisesThePrefix()
    {
        SyncStatsParser.IsSyncStatsLine("syncstats end players=2 segments=1").Should().BeTrue();
        SyncStatsParser.IsSyncStatsLine("Ticks: game=1").Should().BeFalse();
    }

    [Test]
    public void Parse_RejectsABlockWithoutTheEndLine()
    {
        var lines = Recordings.CleanBlock.Split('\n').Where(l => !l.StartsWith("syncstats end")).ToArray();

        var act = () => SyncStatsParser.Parse(1, 18000, lines);

        act.Should().Throw<FormatException>();
    }

    [Test]
    public void Parse_RejectsWrongCounts()
    {
        var lines = Recordings.CleanBlock.Replace("end players=2", "end players=3").Split('\n');

        var act = () => SyncStatsParser.Parse(1, 18000, lines);

        act.Should().Throw<FormatException>();
    }
}
