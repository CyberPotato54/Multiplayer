using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class RestartDueTest
{
    private static readonly DateTime Zero = new(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc);

    private static DateTime At(double seconds) => Zero.AddSeconds(seconds);

    [Test]
    public void WaitsForItsOwnExit()
    {
        RestartDue.Of(null, At(0), At(0), false, false, 0, At(1000)).Should().BeFalse();
        RestartDue.Of(null, At(0), At(0), true, true, 0, At(1000)).Should().BeFalse();
        RestartDue.Of(null, null, null, false, false, 60, At(1000)).Should().BeFalse();
    }

    [Test]
    public void Delay_FromOwnExit()
    {
        RestartDue.Of(At(0), null, null, false, false, 60, At(59.75)).Should().BeFalse();
        RestartDue.Of(At(0), null, null, false, false, 60, At(60)).Should().BeTrue();
    }

    [Test]
    public void NoDelay_IsDueAtOnceAfterTheExit()
    {
        RestartDue.Of(At(10), null, null, false, false, 0, At(10)).Should().BeTrue();
    }

    [Test]
    public void AfterExitOf_NeedsALaterExit()
    {
        // The other exited before this role: that exit does not count.
        RestartDue.Of(At(30), At(0), null, true, false, 30, At(1000)).Should().BeFalse();
        RestartDue.Of(At(30), null, null, true, false, 30, At(1000)).Should().BeFalse();
        // The other exited after it: the delay runs from that exit (B exits at 0, A at 30, delay 30: due at 60).
        RestartDue.Of(At(0), At(30), null, true, false, 30, At(59.75)).Should().BeFalse();
        RestartDue.Of(At(0), At(30), null, true, false, 30, At(60)).Should().BeTrue();
    }

    [Test]
    public void AfterPlayingOf_NeedsALaterPlaying()
    {
        RestartDue.Of(At(30), null, At(10), false, true, 0, At(1000)).Should().BeFalse();
        RestartDue.Of(At(30), null, null, false, true, 0, At(1000)).Should().BeFalse();
        RestartDue.Of(At(30), null, At(40), false, true, 0, At(40)).Should().BeTrue();
        RestartDue.Of(At(30), null, At(40), false, true, 90, At(129.75)).Should().BeFalse();
        RestartDue.Of(At(30), null, At(40), false, true, 90, At(130)).Should().BeTrue();
    }

    [Test]
    public void BothTriggers_RunTheDelayFromTheLatestEvent()
    {
        RestartDue.Of(At(0), At(20), At(50), true, true, 10, At(59.75)).Should().BeFalse();
        RestartDue.Of(At(0), At(20), At(50), true, true, 10, At(60)).Should().BeTrue();
        RestartDue.Of(At(0), At(70), At(50), true, true, 10, At(79.75)).Should().BeFalse();
        RestartDue.Of(At(0), At(70), At(50), true, true, 10, At(80)).Should().BeTrue();
    }
}
