using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class KillSafeTest
{
    private const string LastPlayerLeft = "Saved the command log (last player left) at tick 9000.";

    [Test]
    public void LastPlayerLeft_AtTheClock_IsSafe()
    {
        KillSafe.Check(new[] { LastPlayerLeft }, 9000).Should().BeTrue();
    }

    [Test]
    public void TimingLineAfter_IsStillSafe()
    {
        var timing = "Timing: command log (last player left) written in 12 ms, command count 4.";
        KillSafe.Check(new[] { LastPlayerLeft, timing }, 9000).Should().BeTrue();
    }

    [Test]
    public void LaterTick_IsNotSafe()
    {
        KillSafe.Check(new[] { LastPlayerLeft }, 9010).Should().BeFalse();
        KillSafe.Check(Array.Empty<string>(), 9000).Should().BeFalse();
        KillSafe.Check(new[] { "Timing: something" }, 9000).Should().BeFalse();
    }

    [Test]
    public void OnlyTheLastSavedLineCounts()
    {
        // A later periodic save means the last player did not leave last.
        KillSafe.Check(new[] { LastPlayerLeft, "Saved the command log (periodic) at tick 9000." }, 9000)
            .Should().BeFalse();
        KillSafe.Check(new[] { "Saved the command log (periodic) at tick 8000.", LastPlayerLeft }, 9000)
            .Should().BeTrue();
    }

    [Test]
    public void LastSaved_NamesTheTriggerAndTheTick()
    {
        KillSafe.LastSaved(new[] { LastPlayerLeft, "Timing: x" }).Should().Be(("last player left", 9000));
        KillSafe.LastSaved(Array.Empty<string>()).Should().BeNull();
    }
}
