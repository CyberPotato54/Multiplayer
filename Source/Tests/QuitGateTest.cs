using Multiplayer.Common.Multifaction;

namespace Tests;

// Item 4 part 1: the decision for Application.wantsToQuit, which the window's close button and Alt+F4 raise.
[TestFixture]
public class QuitGateTest
{
    private static QuitSaveFlow Running()
    {
        var flow = new QuitSaveFlow();
        flow.Begin(shouldSave: true, now: 0);
        return flow;
    }

    private static QuitSaveFlow Ended()
    {
        var flow = Running();
        flow.QuitNow();
        return flow;
    }

    [Test]
    public void NotOnAStandaloneServer_AlwaysAllows()
    {
        Assert.That(QuitGate.Decide(standalone: false, null, leaving: false, now: 0), Is.EqualTo(QuitGateAction.Allow));
        Assert.That(
            QuitGate.Decide(standalone: false, Running(), leaving: false, now: 0),
            Is.EqualTo(QuitGateAction.Allow));
    }

    [Test]
    public void OnAStandaloneServerWithNoFlow_BeginsTheLeavePath()
    {
        Assert.That(QuitGate.Decide(standalone: true, null, leaving: false, now: 0), Is.EqualTo(QuitGateAction.Begin));
    }

    [Test]
    public void ASecondCloseWhileTheFlowRuns_IsQuitNow()
    {
        Assert.That(
            QuitGate.Decide(standalone: true, Running(), leaving: false, now: 5),
            Is.EqualTo(QuitGateAction.QuitNow));
    }

    // Holding Alt+F4 repeats the close request every few frames. Only a request made a second after the flow began
    // counts as the second close.
    [Test]
    public void ACloseInTheFirstSecondOfTheFlow_IsIgnored()
    {
        Assert.That(
            QuitGate.Decide(standalone: true, Running(), leaving: false, now: 0.5),
            Is.EqualTo(QuitGateAction.Ignore));
        Assert.That(
            QuitGate.Decide(standalone: true, Running(), leaving: false, now: 1.0),
            Is.EqualTo(QuitGateAction.QuitNow));
    }

    [Test]
    public void AFinishedFlow_Allows()
    {
        Assert.That(
            QuitGate.Decide(standalone: true, Ended(), leaving: false, now: 0),
            Is.EqualTo(QuitGateAction.Allow));
    }

    // QuitSave.Finish marks the leave before Root.Shutdown calls Application.Quit, and the flow is gone by then.
    [Test]
    public void TheQuitTheLeavePathMakesItself_Allows()
    {
        Assert.That(QuitGate.Decide(standalone: true, null, leaving: true, now: 0), Is.EqualTo(QuitGateAction.Allow));
        Assert.That(
            QuitGate.Decide(standalone: true, Running(), leaving: true, now: 0),
            Is.EqualTo(QuitGateAction.Allow));
    }

    // Item 4 part 2: the leave list is open (opened at listOpenedAt) and the game asks to quit again.
    [Test] public void ACloseWhileTheListShows_IsLeaveAnyway() =>
        Assert.That(QuitGate.Decide(true, null, false, now: 5, listOpenedAt: 2), Is.EqualTo(QuitGateAction.LeaveAnyway));

    // Review Focus 1: a held Alt+F4 repeats the request while the list opens.
    [Test]
    public void ACloseInTheFirstSecondOfTheList_IsIgnored()
    {
        Assert.That(QuitGate.Decide(true, null, false, now: 2.5, listOpenedAt: 2), Is.EqualTo(QuitGateAction.Ignore));
        Assert.That(QuitGate.Decide(true, null, false, now: 3.0, listOpenedAt: 2), Is.EqualTo(QuitGateAction.LeaveAnyway));
    }

    [Test]
    public void TheListState_DoesNotMatterOffAStandaloneServerOrWhileLeaving()
    {
        Assert.That(QuitGate.Decide(false, null, false, 5, listOpenedAt: 2), Is.EqualTo(QuitGateAction.Allow));
        Assert.That(QuitGate.Decide(true, null, true, 5, listOpenedAt: 2), Is.EqualTo(QuitGateAction.Allow));
    }

    [Test] public void WithNoList_TheGateIsPartOnes() =>
        Assert.That(QuitGate.Decide(true, null, false, 5, listOpenedAt: null), Is.EqualTo(QuitGateAction.Begin));
}
