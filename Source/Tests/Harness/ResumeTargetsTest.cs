using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The maps a `resume-paused all` watcher adds a gate for, as maps appear during a run (ledger ruling A91).
[TestFixture]
public class ResumeTargetsTest
{
    [Test]
    public void EveryOpenMapWithoutAGate_IsNew()
    {
        ResumeTargets.NewMaps([0, 1], []).Should().Equal(0, 1);
    }

    [Test]
    public void AMapThatAppearsLater_IsTheOnlyNewOne()
    {
        // Colony B's map 2 opens in the run; maps 0 and 1 have their gates.
        ResumeTargets.NewMaps([0, 1, 2], [0, 1]).Should().Equal(2);
    }

    [Test]
    public void NothingIsNewWhenEveryMapHasAGate_AndAClosedMapsGateStays()
    {
        ResumeTargets.NewMaps([0, 1], [0, 1]).Should().BeEmpty();
        ResumeTargets.NewMaps([0], [0, 1]).Should().BeEmpty();
    }

    [Test]
    public void ARepeatedId_IsReturnedOnce()
    {
        ResumeTargets.NewMaps([3, 3, 4], [4]).Should().Equal(3);
    }
}
