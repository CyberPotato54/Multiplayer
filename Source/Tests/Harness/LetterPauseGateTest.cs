using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The decision of the resume-paused watcher: when a map that a letter paused gets the plan's speed again.
[TestFixture]
public class LetterPauseGateTest
{
    // Reads of DesiredTimeSpeed, one per frame: true is Paused. Returns the frames on which the gate said send.
    private static List<int> Sends(LetterPauseGate gate, params bool[] reads)
    {
        var frames = new List<int>();
        for (var i = 0; i < reads.Length; i++)
        {
            var (next, send) = gate.Observe(reads[i]);
            gate = next;
            if (send) frames.Add(i);
        }

        return frames;
    }

    [Test]
    public void PausedWhileArmed_SendsOnce()
    {
        // Running for two frames arms the gate, the letter pauses the map on frame 2.
        Sends(LetterPauseGate.Start, false, false, true).Should().Equal(2);
    }

    [Test]
    public void StillPausedOnTheNextTick_SendsNothing()
    {
        // The speed command is in flight for several frames, and the map still reads Paused.
        Sends(LetterPauseGate.Start, false, true, true, true, true).Should().Equal(1);
    }

    [Test]
    public void ReadingNonzeroAgain_Rearms()
    {
        // The first pause is answered, the map runs again and a second letter pauses it.
        Sends(LetterPauseGate.Start, false, true, true, false, false, true, true).Should().Equal(1, 5);
    }

    [Test]
    public void ABeginningThatReadsPaused_SendsNothingUntilTheMapHasRun()
    {
        // The plan's own speed commands are still in flight when the watcher starts.
        Sends(LetterPauseGate.Start, true, true, true).Should().BeEmpty();
        Sends(LetterPauseGate.Start, true, true, false, true).Should().Equal(3);
    }

    [Test]
    public void AfterAPlanSpeedOfZero_NothingIsSent()
    {
        var armed = LetterPauseGate.Start.Observe(false).Next;
        armed.Armed.Should().BeTrue();

        var held = armed.PlanSpeed(0);

        // The command lands a few frames later: the map reads running, then Paused for good.
        Sends(held, false, false, true, true, true).Should().BeEmpty();
    }

    [Test]
    public void AfterAPlanSpeedOfZero_AFollowingPlanSpeedNeedsTheMapToRunFirst()
    {
        var gate = LetterPauseGate.Start.Observe(false).Next.PlanSpeed(0);

        // The plan lets the map go again: the map still reads Paused until the command lands.
        var released = gate.PlanSpeed(3);
        Sends(released, true, true, false, true).Should().Equal(3);
    }

    [Test]
    public void ASpeedOfZeroSentWhileTheMapRuns_IsNotReadAsALetter()
    {
        // The step is sent while the map is armed and still running; the pause that follows is the plan's.
        var gate = LetterPauseGate.Start.Observe(false).Next;

        Sends(gate.PlanSpeed(0), false, false, true, true).Should().BeEmpty();
    }

    [Test]
    public void ASessionPause_LeavesTheSpeedUnchangedAndSendsNothing()
    {
        // A session pause stops the clock with the speed unchanged: the speed never reads Paused.
        Sends(LetterPauseGate.Start, false, false, false, false, false).Should().BeEmpty();
    }

    [Test]
    public void ObserveAndPlanSpeed_DoNotChangeTheGateTheyAreCalledOn()
    {
        var gate = LetterPauseGate.Start;

        gate.Observe(false);
        gate.PlanSpeed(0);

        gate.Should().Be(LetterPauseGate.Start);
    }
}
