using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class MapsLineTest
{
    private static readonly DateTime Now = new(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc);

    [Test]
    public void RoundTrip()
    {
        var maps = new List<MapReading> { new(0, 12042, 2, 3), new(1, 9119, 3, 6.25) };
        var e = HarnessEvent.Create(Now, MapsLine.EventName, MapsLine.Fields(1200, maps));

        // The line survives the events.log text as well as the in-memory event.
        EventLine.TryParse(EventLine.Format(e), out var fromText).Should().BeTrue();

        MapsLine.TryParse(fromText, out var timer, out var back).Should().BeTrue();
        timer.Should().Be(1200);
        back.Should().Equal(maps);
        e.Get("m1").Should().Be("9119:3:6.25");
    }

    [Test]
    public void RateIsWrittenWithTwoDecimalsAtMost()
    {
        var e = HarnessEvent.Create(Now, MapsLine.EventName,
            MapsLine.Fields(5, new[] { new MapReading(2, 7, 1, 1.0 / 3) }));
        e.Get("m2").Should().Be("7:1:0.33");
    }

    [Test]
    public void BadValue_DoesNotParse()
    {
        var e = HarnessEvent.Create(Now, MapsLine.EventName, ("timer", "10"), ("m0", "12:x:6"));
        MapsLine.TryParse(e, out _, out _).Should().BeFalse();
    }
}
