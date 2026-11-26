using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class SoloProgressTest
{
    private static readonly DateTime T0 = new(2026, 11, 17, 3, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Paused = TimeSpan.FromSeconds(60);
    private static readonly string[] A = ["A"];
    private static readonly string[] Both = ["A", "B"];

    private static HarnessEvent Maps(double seconds, int timer, params MapReading[] maps) =>
        HarnessEvent.Create(T0.AddSeconds(seconds), MapsLine.EventName, MapsLine.Fields(timer, maps));

    private static MapReading M(int id, int ticks) => new(id, ticks, 3, 6);

    private static Plan PlanOf(params PlanStep[] steps) => new("a", "events.txt", steps);

    private static PlanStep Speed(params string[] args) =>
        new(new PlanCondition(ConditionKind.Playing), "speed", args);

    private static HarnessEvent[] Standing() =>
        [Maps(0, 600, M(0, 500), M(1, 100)), Maps(30, 1200, M(0, 500), M(1, 200)),
            Maps(61, 1800, M(0, 500), M(1, 300))];

    [Test]
    public void StandingOwnMap_IsReported()
    {
        var d = SoloProgress.Stood("A", A, Standing(), PlanOf(Speed("3")), [0], T0, Paused);

        d.Should().Be("A's map 0 stood still from timer 600 while A played alone");
    }

    [Test]
    public void ShortStand_IsNotReported()
    {
        var events = new[] { Maps(0, 600, M(0, 500)), Maps(59, 1800, M(0, 500)) };

        SoloProgress.Stood("A", A, events, PlanOf(Speed("3")), [0], T0, Paused).Should().BeNull();
    }

    [Test]
    public void AdvancingMap_IsNotReported()
    {
        var events = new[] { Maps(0, 600, M(0, 500)), Maps(61, 1800, M(0, 501)) };

        SoloProgress.Stood("A", A, events, PlanOf(Speed("3")), [0], T0, Paused).Should().BeNull();
    }

    [Test]
    public void ReadingsBeforeThePlayStart_AreIgnored()
    {
        SoloProgress.Stood("A", A, Standing(), PlanOf(Speed("3")), [0], T0.AddSeconds(31), Paused).Should().BeNull();
    }

    [Test]
    public void PlannedHold_IsNotReported()
    {
        var plan = PlanOf(Speed("3"), Speed("0", "0"));

        SoloProgress.Stood("A", A, Standing(), plan, [0], T0, Paused).Should().BeNull();
    }

    [Test]
    public void HoldForAnotherMap_DoesNotCover()
    {
        var plan = PlanOf(Speed("0", "1"));

        SoloProgress.Stood("A", A, Standing(), plan, [0], T0, Paused).Should().NotBeNull();
    }

    [Test]
    public void LastSpeedStep_Decides()
    {
        var plan = PlanOf(Speed("0", "0"), Speed("3", "0"));

        SoloProgress.Stood("A", A, Standing(), plan, [0], T0, Paused).Should().NotBeNull();
    }

    [Test]
    public void OtherRolesMap_IsIgnored()
    {
        SoloProgress.Stood("A", A, Standing(), PlanOf(Speed("3")), [1], T0, Paused).Should().BeNull();
    }

    [Test]
    public void BothPlaying_IsLeftToRule5()
    {
        SoloProgress.Stood("A", Both, Standing(), PlanOf(Speed("3")), [0], T0, Paused).Should().BeNull();
    }

    [Test]
    public void ClockStands_WhileOnePlays_IsHang()
    {
        var d = SoloProgress.ClockStood("A", A, T0, true, T0, 9000, T0.AddSeconds(61), Paused);

        d.Should().Be("the server clock stood at 9000 for 60 s while A played alone");
    }

    [Test]
    public void ClockStands_CountsFromThePlayStart()
    {
        SoloProgress.ClockStood("A", A, T0.AddSeconds(30), true, T0, 9000, T0.AddSeconds(61), Paused)
            .Should().BeNull();
    }

    [Test]
    public void ClockStands_InAnEmptyGap_IsNoHang()
    {
        SoloProgress.ClockStood("A", [], T0, true, T0, 9000, T0.AddHours(1), Paused).Should().BeNull();
    }

    [Test]
    public void ClockStands_WhileBothPlay_IsLeftToRule4()
    {
        SoloProgress.ClockStood("A", Both, T0, true, T0, 9000, T0.AddSeconds(61), Paused).Should().BeNull();
    }

    [Test]
    public void ExactlyThePausedSpan_IsReported()
    {
        var events = new[] { Maps(0, 600, M(0, 500)), Maps(60, 1800, M(0, 500)) };

        SoloProgress.Stood("A", A, events, PlanOf(Speed("3")), [0], T0, Paused).Should().NotBeNull();
    }

    [Test]
    public void HoldForColony_CoversOwnMaps()
    {
        SoloProgress.Stood("A", A, Standing(), PlanOf(Speed("0", "colony")), [0], T0, Paused).Should().BeNull();
    }

    [Test]
    public void AMapMissingFromAReading_EndsTheStand()
    {
        var events = new[] { Maps(0, 600, M(0, 500)), Maps(30, 1200, M(1, 100)), Maps(61, 1800, M(0, 500)),
            Maps(80, 2400, M(0, 500)) };

        SoloProgress.Stood("A", A, events, PlanOf(Speed("3")), [0], T0, Paused).Should().BeNull();
    }

    [Test]
    public void ClockStands_BeforeAnyClockWasRead_IsNoHang()
    {
        SoloProgress.ClockStood("A", A, T0, false, T0, 0, T0.AddHours(1), Paused).Should().BeNull();
    }

    [Test]
    public void ClockStands_ExactlyTheHangSpan_IsHang()
    {
        SoloProgress.ClockStood("A", A, T0, true, T0, 9000, T0.AddSeconds(60), Paused).Should().NotBeNull();
    }

    [Test]
    public void PlaySpans_AnOpenSpanSplitsWhenTheEpochChanges()
    {
        var spans = new PlaySpans();
        spans.Observe("A", true, 1, 100, 100);

        spans.Observe("A", true, 2, 9100, 9000);
        var all = spans.Close(12000);

        all.Should().BeEquivalentTo([new PlaySpan("A", 1, 100, 9000), new PlaySpan("A", 2, 9100, 12000)]);
    }

    [Test]
    public void PlaySpans_NeverEndBeforeTheyStart()
    {
        var spans = new PlaySpans();
        spans.Observe("A", true, 1, 500, 100);

        spans.Close(200).Should().Equal(new PlaySpan("A", 1, 500, 500));
    }

    [Test]
    public void PlaySpans_ObserveNeverEndsASpanBeforeItsStart()
    {
        var spans = new PlaySpans();
        spans.Observe("A", true, 1, 500, 100);
        spans.Observe("A", false, 1, 500, 200);

        spans.Spans.Should().Equal(new PlaySpan("A", 1, 500, 500));
    }

    [Test]
    public void PlaySpans_CloseAtTheClockAndSplitAtAnEpoch()
    {
        var spans = new PlaySpans();
        spans.Observe("A", true, 1, 0, 100);
        spans.Observe("B", true, 1, 61, 100);
        spans.Observe("B", false, 1, 61, 3000);
        spans.Observe("A", true, 1, 0, 9000);
        spans.Observe("A", false, 1, 0, 9000);
        spans.Observe("B", true, 2, 9100, 9100);

        var all = spans.Close(12000);

        all.Should().BeEquivalentTo([new PlaySpan("B", 1, 61, 3000), new PlaySpan("A", 1, 0, 9000),
            new PlaySpan("B", 2, 9100, 12000)]);
    }
}
