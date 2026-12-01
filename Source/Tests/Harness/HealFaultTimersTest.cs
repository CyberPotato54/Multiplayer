using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The timers of a heal row's faults as B applied them: a fault relative to B's join has no fixed timer, so the oracle reads
/// the timer B wrote with the fault.
[TestFixture]
public class HealFaultTimersTest
{
    private static HarnessEvent Fault(string? timer) => new(DateTime.UtcNow, "fault",
        timer == null
            ? [new("verb", "fault-count")]
            : [new("verb", "fault-count"), new("timer", timer)]);

    [Test]
    public void TheTimersB_Wrote_AreTheFaultTimers()
    {
        HealCheck.FaultTimersOf([Fault("5030"), Fault("16010")], [3000, 11000]).Should().Be((5030, 16010));
    }

    [Test]
    public void WithoutAnEvent_ThePlansAbsoluteNumbersStand()
    {
        HealCheck.FaultTimersOf([], [3000, 11000]).Should().Be((3000, 11000));
        HealCheck.FaultTimersOf([], [3000]).Should().Be((3000, Scenarios.SecondFaultTimer));
        HealCheck.FaultTimersOf([], []).Should().Be((3000, Scenarios.SecondFaultTimer));
    }

    [Test]
    public void WhenOnlyTheFirstFired_TheSecondKeepsItsDistance()
    {
        HealCheck.FaultTimersOf([Fault("5030")], [3000, 11000]).Should().Be((5030, 5030 + 8000));
    }

    [Test]
    public void AnEventWithoutATimer_IsIgnored()
    {
        HealCheck.FaultTimersOf([Fault(null), Fault("3015")], [3000, 11000]).Should().Be((3015, 3015 + 8000));
    }
}
