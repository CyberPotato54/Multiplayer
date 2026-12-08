namespace Tests;

// The client cannot be referenced from this project: these tests read its source and pin how the one-shot retry of the view
// restore is wired. The pure rule is ViewRetryTest; the rig row presence-late runs the code.
[TestFixture]
public class ViewRetryWiringTest
{
    private const string Client = "UI/ViewRecallClient.cs";
    private const string Playing = "Networking/State/ClientPlayingState.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static int Index(string text, string part) => text.IndexOf(part, StringComparison.Ordinal);

    private static string Body(string method) => Squash(ClientSource.Method(Client, "ViewRecallClient", method).ToString());

    [Test]
    public void TheOwnFactionChange_RunsOneSmallCall_AfterTheSuccessfulChange()
    {
        var body = Squash(ClientSource.Method(Playing, "ClientPlayingState", "HandleSetFaction").ToString());
        var change = Index(body, "game.ChangeRealPlayerFaction(faction);");
        var note = Index(body, "ViewRecallClient.NoteOwnFactionChanged();");
        Assert.That(change, Is.GreaterThan(-1));
        Assert.That(note, Is.GreaterThan(change));
        Assert.That(body.Split("ViewRecallClient.").Length - 1, Is.EqualTo(1), "one call only");
    }

    [Test]
    public void WhileTheRetryIsArmed_TheSamplerAndTheLeaveSaveFlushNothing()
    {
        var sample = Body("Sample");
        Assert.That(Index(sample, "retryGate.SuppressesWrites("), Is.GreaterThan(-1));
        Assert.That(Index(sample, "retryGate.SuppressesWrites("), Is.LessThan(Index(sample, "Flush(")));
        Assert.That(Index(sample, "retryGate.SuppressesWrites("), Is.LessThan(Index(sample, "ReadView()")));

        var capture = Body("Capture");
        Assert.That(Index(capture, "retryGate.SuppressesWrites("), Is.GreaterThan(Index(capture, "AwayRecorder.SaveSnapshots()")));
        Assert.That(Index(capture, "retryGate.SuppressesWrites("), Is.LessThan(Index(capture, "Flush(")));
        Assert.That(Index(capture, "retryGate.SuppressesWrites("), Is.LessThan(Index(capture, "ReadView()")));
    }

    [Test]
    public void TheRetryRuns_OnceOnly_ThroughTheGate_AndNeverThroughPending()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text.Split("Restore(retry:true)").Length - 1, Is.EqualTo(1));
        var tick = Body("RetryTick");
        Assert.That(Index(tick, "retryGate.TryRun("), Is.GreaterThan(-1));
        Assert.That(Index(tick, "retryGate.TryRun("), Is.LessThan(Index(tick, "Restore(retry:true)")));
        Assert.That(tick, Does.Not.Contain("Pending=true"));
        Assert.That(Body("NoteOwnFactionChanged"), Does.Not.Contain("Pending"));
        Assert.That(Body("Tick"), Does.Contain("RetryTick();"));
    }

    [Test]
    public void OnlyANotMineResult_ArmsTheRetry_AndANewJoinCancelsIt()
    {
        var restore = Body("Restore");
        Assert.That(restore, Does.Contain("!retry&&decision.Reason==ViewSkip.NotMine"));
        Assert.That(restore, Does.Contain("retryGate.Restored(ViewSkip.NotMine,"));
        Assert.That(Index(restore, "retryGate.Restored("), Is.GreaterThan(Index(restore, "ViewRecall.Decide(")));
        var text = Squash(File.ReadAllText(ClientSource.File(Client)));
        Assert.That(text, Does.Contain("retryGate.Cancel();"));
    }
}
