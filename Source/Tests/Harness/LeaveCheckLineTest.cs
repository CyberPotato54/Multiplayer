using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

// Item 4 part 2: the driver's leavecheck event, the leave list the client would show.
[TestFixture]
public class LeaveCheckLineTest
{
    [Test]
    public void TwoItems_GiveCountKindsAndText()
    {
        var fields = LeaveCheckLine.Fields("quit-save",
            [["caravan", "C1 stands on the world map with enough food."], ["session", "Caravan splitting is open (World)."]]);
        fields.Should().Equal(("via", "quit-save"), ("count", "2"), ("kinds", "caravan,session"),
            ("text", "C1 stands on the world map with enough food. | Caravan splitting is open (World)."));
        EventLine.Format(HarnessEvent.Create(DateTime.UnixEpoch, LeaveCheckLine.EventName, fields))
            .Should().EndWith("leavecheck via=quit-save count=2 kinds=caravan,session text=C1 stands on the world map with enough food. | Caravan splitting is open (World).");
    }

    [Test]
    public void NoItem_IsCountZeroKindsNone_AndNoText() =>
        LeaveCheckLine.Fields("quit-save", []).Should().Equal(("via", "quit-save"), ("count", "0"), ("kinds", "none"));

    [Test]
    public void KindsAreDistinct_InItemOrder() =>
        LeaveCheckLine.Fields("verb", [["caravan", "a"], ["away", "b"], ["caravan", "c"]])[2]
            .Should().Be(("kinds", "caravan,away"));
}
