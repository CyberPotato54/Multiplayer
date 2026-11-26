using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class WorldSizeTest
{
    [Test]
    public void ParsesL503()
    {
        var line = ServerTimingText.JoinPoint(2128, "save request", "HarnessB", 1500, 1_234_567, 42,
            ServerTimingText.Written);

        var parsed = WorldSize.TryParse(line);

        parsed.Should().Be(new WorldSizeLine(2128, "save request", "HarnessB", 1500, 1_234_567, 42, "written"));
    }

    [Test]
    public void ParsesAFailedResult()
    {
        var line = ServerTimingText.JoinPoint(300, "autosave", "server", 10, 99, 7, ServerTimingText.Failed);

        var parsed = WorldSize.TryParse(line);

        parsed.Should().NotBeNull();
        parsed!.Result.Should().Be("failed");
        parsed.WorldBytes.Should().Be(99);
        parsed.Cause.Should().Be("autosave");
    }

    [Test]
    public void IgnoresOtherTimingLines()
    {
        WorldSize.TryParse(ServerTimingText.JoinPointAborted(100, "save request", "HarnessA", 5000)).Should().BeNull();
        WorldSize.TryParse(ServerTimingText.JoinPointRetry("last player left", 30, true)).Should().BeNull();
        WorldSize.TryParse(ServerTimingText.CommandLog("autosave", 12, 400)).Should().BeNull();
        WorldSize.TryParse(ServerTimingText.WorldForJoiner("HarnessB", 5, 100)).Should().BeNull();
        WorldSize.TryParse("Join point started at tick 100").Should().BeNull();
    }
}
