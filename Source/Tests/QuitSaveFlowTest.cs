using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class QuitSaveFlowTest
{
    private static QuitSaveFlow Requested(double now = 0)
    {
        var flow = new QuitSaveFlow();
        flow.Begin(shouldSave: true, now);
        return flow;
    }

    // Saving since 1.
    private static QuitSaveFlow Saving()
    {
        var flow = Requested(0);
        flow.OnJoinPointCommand(issuedBySelf: true, now: 1);
        return flow;
    }

    // Uploading since 2.
    private static QuitSaveFlow Uploading()
    {
        var flow = Saving();
        flow.OnUploadHandedOff(bytes: 100_000, now: 2);
        return flow;
    }

    private static QuitSaveFlow At(QuitSaveStep step) => step switch
    {
        QuitSaveStep.Requested => Requested(0),
        QuitSaveStep.Saving => Saving(),
        QuitSaveStep.Uploading => Uploading(),
        _ => throw new ArgumentOutOfRangeException(nameof(step)),
    };

    [Test]
    public void StepsInOrder_EndInDone_OnlyWhenTheServerSaysStored()
    {
        var flow = Requested(0);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Requested));
        Assert.That(flow.BeganAt, Is.EqualTo(0.0));

        flow.OnAnswer(QuitSaveAnswer.Started, now: 0.2);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Requested));

        flow.OnJoinPointCommand(issuedBySelf: true, now: 2);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Saving));
        Assert.That(flow.StepStartedAt, Is.EqualTo(2.0));

        flow.OnUploadHandedOff(bytes: 1_000_000, now: 30);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Uploading));
        Assert.That(flow.StepStartedAt, Is.EqualTo(30.0));

        flow.Update(31);
        flow.Update(60);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Uploading));

        flow.OnAnswer(QuitSaveAnswer.Stored, now: 61);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Done));
        Assert.That(flow.Finished, Is.True);
        Assert.That(flow.BeganAt, Is.EqualTo(0.0));
        Assert.That(flow.StoredAt, Is.EqualTo(61.0));
    }

    // The old rule ended the flow one second after the local send queue first read 0. That left the quit before the
    // server held the world, so the queue no longer ends the flow.
    [Test]
    public void AnEmptySendQueue_NoLongerEndsTheFlow()
    {
        var flow = Uploading();
        for (var t = 2.0; t < 100; t += 0.5)
            flow.Update(t);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Uploading));
    }

    [Test]
    public void StoredBeforeTheJoinPointCommand_EndsInDone_FromAnyRunningStep()
    {
        foreach (var at in new[] { QuitSaveStep.Requested, QuitSaveStep.Saving, QuitSaveStep.Uploading })
        {
            var flow = At(at);
            flow.OnAnswer(QuitSaveAnswer.Stored, now: 5);
            Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Done), at.ToString());
        }
    }

    [Test]
    public void Joined_WaitsInSaving_ThenStoredEndsInDone()
    {
        var flow = Requested(0);
        flow.OnAnswer(QuitSaveAnswer.Joined, now: 0.3);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Saving));
        Assert.That(flow.StepStartedAt, Is.EqualTo(0.3));

        flow.Update(100);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Saving));

        flow.OnAnswer(QuitSaveAnswer.Stored, now: 101);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Done));
    }

    [Test]
    public void Started_KeepsTheTenSecondLimitForTheJoinPointCommand()
    {
        var flow = Requested(0);
        flow.OnAnswer(QuitSaveAnswer.Started, now: 0.2);
        flow.Update(9.9);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Requested));
        flow.Update(10);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.TimedOut));
    }

    [TestCase(QuitSaveAnswer.NotNeeded, QuitSaveStep.NotNeeded)]
    [TestCase(QuitSaveAnswer.Refused, QuitSaveStep.Refused)]
    [TestCase(QuitSaveAnswer.Failed, QuitSaveStep.Failed)]
    public void EndingAnswers_EndTheFlowAtOnce_FromEachRunningStep(QuitSaveAnswer answer, QuitSaveStep expected)
    {
        foreach (var at in new[] { QuitSaveStep.Requested, QuitSaveStep.Saving, QuitSaveStep.Uploading })
        {
            var flow = At(at);
            flow.OnAnswer(answer, now: 5);
            Assert.That(flow.Step, Is.EqualTo(expected), at.ToString());
            Assert.That(flow.Finished, Is.True);
            Assert.That(flow.StoredAt, Is.Null);
        }
    }

    [Test]
    public void AnswersAfterTheEnd_AreIgnored()
    {
        var flow = Requested(0);
        flow.QuitNow();
        flow.OnAnswer(QuitSaveAnswer.Stored, now: 1);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Cancelled));

        var done = Uploading();
        done.OnAnswer(QuitSaveAnswer.Stored, now: 3);
        done.OnAnswer(QuitSaveAnswer.Failed, now: 4);
        Assert.That(done.Step, Is.EqualTo(QuitSaveStep.Done));
        Assert.That(done.StoredAt, Is.EqualTo(3.0));
    }

    // "Stored. Leaving." shows for a second; every other end leaves at once.
    [Test]
    public void ReadyToLeave_WaitsASecondAfterStored_AndNotAtAllAfterOtherEnds()
    {
        var running = Uploading();
        Assert.That(running.ReadyToLeave(500), Is.False);

        var stored = Uploading();
        stored.OnAnswer(QuitSaveAnswer.Stored, now: 10);
        Assert.That(stored.ReadyToLeave(10.9), Is.False);
        Assert.That(stored.ReadyToLeave(11), Is.True);

        var cancelled = Uploading();
        cancelled.QuitNow();
        Assert.That(cancelled.ReadyToLeave(2), Is.True);

        var refused = Requested(0);
        refused.OnAnswer(QuitSaveAnswer.Refused, now: 1);
        Assert.That(refused.ReadyToLeave(1), Is.True);
    }

    [Test]
    public void UploadNotifyBeforeTheJoinPointCommand_IsIgnored()
    {
        var flow = Requested(0);
        flow.OnUploadHandedOff(bytes: 100, now: 1);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Requested));
    }

    [Test]
    public void NoJoinPointWithinTenSeconds_EndsAsTimedOut()
    {
        var flow = Requested(0);
        flow.Update(9.9);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Requested));
        flow.Update(10);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.TimedOut));
    }

    [Test]
    public void SavingLongerThan120Seconds_EndsAsTimedOut()
    {
        var flow = Saving();
        flow.Update(120.9);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Saving));
        flow.Update(121);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.TimedOut));
    }

    // The fallback when no Stored comes: the flow quits after the Uploading limit, and the command log still holds
    // every order.
    [Test]
    public void UploadingLongerThan120SecondsWithoutStored_EndsAsTimedOut()
    {
        var flow = Uploading();
        flow.Update(121.9);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Uploading));
        flow.Update(122);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.TimedOut));
    }

    [Test]
    public void AnswerLines_NameTheAnswerAndTheServersReason()
    {
        Assert.That(QuitSaveFlow.AnswerLine(QuitSaveAnswer.NotNeeded, "The server keeps every order."),
            Is.EqualTo("Quit save: the server answered NotNeeded (The server keeps every order.)."));
        Assert.That(QuitSaveFlow.AnswerLine(QuitSaveAnswer.Started, ""),
            Is.EqualTo("Quit save: the server answered Started."));
    }

    // The server answers a Quit with one packet and never with a chat refusal. A refusal line of an autosave's Save
    // request can still arrive while the flow is Requested, and it must not end the quit's flow.
    [Test]
    public void FlowHasNoChatInput_ASaveRefusalCannotEndIt()
    {
        Assert.That(typeof(QuitSaveFlow).GetMethod("OnChatLine"), Is.Null);
        Assert.That(Requested(0).Step, Is.EqualTo(QuitSaveStep.Requested));
    }

    [TestCase(QuitSaveStep.Saving)]
    [TestCase(QuitSaveStep.Uploading)]
    public void Joined_OutsideRequested_ChangesNothing(QuitSaveStep at)
    {
        var flow = At(at);
        var started = flow.StepStartedAt;
        flow.OnAnswer(QuitSaveAnswer.Joined, now: 50);
        Assert.That(flow.Step, Is.EqualTo(at));
        Assert.That(flow.StepStartedAt, Is.EqualTo(started));
    }

    [Test]
    public void JoinPointOfAnotherIssuer_EndsAsOtherIssuer()
    {
        var flow = Requested(0);
        flow.OnJoinPointCommand(issuedBySelf: false, now: 1);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.OtherIssuer));
        Assert.That(flow.Finished, Is.True);
    }

    [TestCase(QuitSaveStep.Requested)]
    [TestCase(QuitSaveStep.Saving)]
    [TestCase(QuitSaveStep.Uploading)]
    public void QuitNow_AtEachStep_EndsAsCancelled(QuitSaveStep at)
    {
        var flow = At(at);
        flow.QuitNow();
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Cancelled));
    }

    [TestCase(QuitSaveStep.Requested)]
    [TestCase(QuitSaveStep.Saving)]
    [TestCase(QuitSaveStep.Uploading)]
    public void Disconnect_AtEachStep_EndsAsDisconnected(QuitSaveStep at)
    {
        var flow = At(at);
        flow.OnDisconnected();
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Disconnected));
    }

    [Test]
    public void FinishedFlow_IgnoresLaterEvents()
    {
        var flow = Requested(0);
        flow.QuitNow();
        flow.OnJoinPointCommand(issuedBySelf: true, now: 1);
        flow.OnDisconnected();
        flow.Update(50);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Cancelled));
    }

    [Test]
    public void BeginWithoutSave_EndsAsSkipped()
    {
        var flow = new QuitSaveFlow();
        flow.Begin(shouldSave: false, now: 0);
        Assert.That(flow.Step, Is.EqualTo(QuitSaveStep.Skipped));
        Assert.That(flow.Finished, Is.True);
    }

    // setting, standalone, playing, simulating, frozen, desynced, other playing players
    [TestCase(SaveOnQuit.WhenLast, true, true, false, false, false, 0, ExpectedResult = true)]
    [TestCase(SaveOnQuit.WhenLast, true, true, false, false, false, 1, ExpectedResult = false)]
    [TestCase(SaveOnQuit.WhenLast, true, true, true, false, false, 0, ExpectedResult = false)]
    [TestCase(SaveOnQuit.WhenLast, true, true, false, true, false, 0, ExpectedResult = false)]
    [TestCase(SaveOnQuit.WhenLast, true, true, false, false, true, 0, ExpectedResult = false)]
    [TestCase(SaveOnQuit.WhenLast, true, false, false, false, false, 0, ExpectedResult = false)]
    [TestCase(SaveOnQuit.Never, true, true, false, false, false, 0, ExpectedResult = false)]
    [TestCase(SaveOnQuit.Always, true, true, false, false, false, 2, ExpectedResult = true)]
    [TestCase(SaveOnQuit.Always, true, true, true, false, false, 2, ExpectedResult = false)]
    [TestCase(SaveOnQuit.Always, true, true, false, true, false, 2, ExpectedResult = false)]
    [TestCase(SaveOnQuit.WhenLast, false, true, false, false, false, 0, ExpectedResult = false)]
    [TestCase(SaveOnQuit.Always, false, true, false, false, false, 0, ExpectedResult = false)]
    public bool ShouldSave(SaveOnQuit setting, bool standalone, bool playing, bool simulating, bool frozen,
        bool desynced, int otherPlaying) =>
        QuitSaveFlow.ShouldSave(setting, standalone, playing, simulating, frozen, desynced, otherPlaying);

    [Test]
    public void OtherPlayingPlayers_CountsOthersWhoPlay_WithoutTheArbiter()
    {
        (int Id, PlayerStatus Status, PlayerType Type)[] players =
        [
            (1, PlayerStatus.Playing, PlayerType.Normal),
            (2, PlayerStatus.Playing, PlayerType.Normal),
            (3, PlayerStatus.Playing, PlayerType.Steam),
            (4, PlayerStatus.Simulating, PlayerType.Normal),
            (5, PlayerStatus.Desynced, PlayerType.Normal),
            (6, PlayerStatus.Playing, PlayerType.Arbiter),
        ];

        Assert.That(QuitSaveFlow.OtherPlayingPlayers(players, selfId: 1), Is.EqualTo(2));
        Assert.That(QuitSaveFlow.OtherPlayingPlayers(players, selfId: 2), Is.EqualTo(2));
        Assert.That(QuitSaveFlow.OtherPlayingPlayers(players[..1], selfId: 1), Is.EqualTo(0));
    }

    [Test]
    public void LogLines_AreExact_WithAPointUnderEveryCulture()
    {
        Assert.That(QuitSaveFlow.RequestedLine, Is.EqualTo("Quit save: asked the server for a join point."));
        Assert.That(QuitSaveFlow.EndLine(QuitSaveStep.Done, 12.34),
            Is.EqualTo("Quit save: ended as Done after 12.3 seconds."));

        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.That(QuitSaveFlow.EndLine(QuitSaveStep.Skipped, 0),
                Is.EqualTo("Quit save: ended as Skipped after 0.0 seconds."));
        }
        catch (CultureNotFoundException)
        {
            Assert.Ignore("This runtime has no de-DE culture.");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
