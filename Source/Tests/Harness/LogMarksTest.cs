using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class LogMarksTest
{
    [TestCase("Quit save: ended as Done after 3.2 seconds.")]
    [TestCase("HarnessB 12345 Multiplayer: catching up by itself, 1215 ticks behind")]
    [TestCase("HarnessB 12345 Multiplayer: left the catch-up to make the join point issued to this client")]
    [TestCase("HarnessA 16319 MpTiming autosave at timer 16319: save 812 ms; total 900 ms; ...")]
    [TestCase("HarnessA 17519 MpTiming join point at timer 17519 (other): ...")]
    [TestCase("Unsafe action MONO-AWAKEN was cancelled: the server does not allow it.")]
    public void MatchesTheRealLines(string line)
    {
        LogMarks.Matches(line).Should().BeTrue();
    }

    [TestCase("HarnessB 12345 Multiplayer: caught up")]
    [TestCase("a b c Quit save: x")]
    [TestCase("HarnessB x Multiplayer: catching up by itself, 1215 ticks behind")]
    [TestCase("HarnessA 17519 MpTiming join point upload for timer 17519: bytes 1 compressed to 1 in 2 ms on a pool thread.")]
    [TestCase("Quit save failed: x")]
    [TestCase("")]
    [TestCase(null)]
    public void OtherLines_DoNotMatch(string? line)
    {
        LogMarks.Matches(line).Should().BeFalse();
    }

    [Test]
    public void TimerOf()
    {
        LogMarks.TimerOf("HarnessA 16319 MpTiming autosave at timer 16319: save 812 ms; total 900 ms; ...")
            .Should().Be(16319);
        LogMarks.TimerOf("HarnessA 17520 MpTiming join point at timer 17519 (other): ...").Should().Be(17519);
        LogMarks.TimerOf("Quit save: ended as Done after 3.2 seconds.").Should().BeNull();
    }
}
