using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The row fault-heal (R-HEAL1): the fault-count plan with digests on and the healer on in the server settings.
[TestFixture]
public class ScenariosHealTest
{
    private const string RunDir = "/runs/r";

    private static readonly SeedInfo Plain = new("plain", false, false, 0, new[] { 0 });

    private static ScenarioPlan Build(string name, SeedInfo seed, StandaloneDesyncCheck mode = StandaloneDesyncCheck.Log,
        int ticks = 18000) => Scenarios.Build(new ScenarioOptions(name, seed, RunDir, Ticks: ticks, Mode: mode));

    private static string[] Lines(Plan plan) =>
        plan.Steps.Select(s => $"when {s.Condition} do {s.Verb}{(s.Args.Count > 0 ? " " + string.Join(" ", s.Args) : "")}")
            .ToArray();

    [Test]
    public void FaultHeal_PlanHasBsFaultAt3000_DigestsOn_AndSettingsWithHealTrue()
    {
        var p = Build("fault-heal", Plain);

        Lines(p.PlanB).Should().Contain("when timer += 3000 do fault-count");
        Lines(p.PlanA).Should().NotContain(l => l.Contains("fault-"));
        p.PlanA.DigestPath.Should().NotBeNull();
        p.PlanB.DigestPath.Should().NotBeNull();
        p.Settings.DesyncHeal.Should().BeTrue();
        p.Settings.HealsPerHour.Should().Be(3);
        p.Settings.Mode.Should().Be(StandaloneDesyncCheck.Log);
        p.Heal.Should().Be(HealKind.Once);
        ServerSettingsWriter.Toml(p.Settings).Should().EndWith("[desync]\nheal = true\nhealsPerHour = 3\n");
    }


    [Test]
    public void FaultCount_StillHasNoDigests_AndNoHealSwitch()
    {
        var p = Build("fault-count", Plain);

        p.PlanA.DigestPath.Should().BeNull();
        p.PlanB.DigestPath.Should().BeNull();
        p.Settings.DesyncHeal.Should().BeNull();
        p.Heal.Should().Be(HealKind.None);
    }

    [Test]
    public void FaultHeal_HasTheSameStepsAsFaultCount_ApartFromDigests()
    {
        var heal = Build("fault-heal", Plain);
        var count = Build("fault-count", Plain);

        Lines(heal.PlanA).Should().Equal(Lines(count.PlanA));
        // The fault itself is relative to B's join in the heal row (rig round 1, B1) and absolute in fault-count, and B
        // carries the world resume watcher on the plain seed.
        Lines(heal.PlanB).Where(l => l != "when playing do resume-paused world 3")
            .Select(l => l.Replace("timer += 3000 do fault-count", "timer >= 3000 do fault-count"))
            .Should().Equal(Lines(count.PlanB));
    }

    [Test]
    public void FaultHeal_OnATwoColonySeed_ResumesPausedMaps()
    {
        var two = new SeedInfo("two", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(17, 1)]);
        var p = Build("fault-heal", two);

        Lines(p.PlanA).Should().Contain("when playing do resume-paused 0 3").And.Contain("when playing do resume-paused 1 3");
    }

    [Test]
    public void FaultHealTwice_HasBothFaults_AndHealsPerHour1()
    {
        var p = Build("fault-heal-twice", Plain);

        Lines(p.PlanB).Where(l => l.Contains("fault-count")).Should()
            .Equal("when timer += 3000 do fault-count", "when playing do fault-count-later 8000");
        p.Settings.DesyncHeal.Should().BeTrue();
        p.Settings.HealsPerHour.Should().Be(1);
        p.Heal.Should().Be(HealKind.Twice);
        p.PlanA.DigestPath.Should().NotBeNull();
        p.PlanB.DigestPath.Should().NotBeNull();
        ServerSettingsWriter.Toml(p.Settings).Should().EndWith("[desync]\nheal = true\nhealsPerHour = 1\n");
        Scenarios.AllNames.Should().Contain("fault-heal-twice");
    }

    [Test]
    public void FaultHealTwice_FaultsCountFromBsJoin_SoTheSeedStartDoesNotShiftThem()
    {
        var p = Build("fault-heal-twice", Plain with { StartTimer = 100 });

        Lines(p.PlanB).Where(l => l.Contains("fault-count")).Should()
            .Equal("when timer += 3000 do fault-count", "when playing do fault-count-later 8000");
    }

    [Test]
    public void FaultHeal_IsAKnownScenario_AndTakesTheDefaultTicks()
    {
        Scenarios.AllNames.Should().Contain("fault-heal");
        Scenarios.DefaultTicks("fault-heal").Should().Be(18000);
    }

    private static readonly SeedInfo Two = new("two", true, true, 16, [0, 1], [new SeedColony(16, 0), new SeedColony(17, 1)]);

    // Rig round 2, rig A: B joined at timer about 1,090, the reload landed after B's speed steps and left B paused. The
    // resume watchers press play again whenever the reload resets the speed.
    [TestCase("fault-heal")]
    [TestCase("fault-heal-twice")]
    public void TheHealRows_OnATwoColonySeed_GiveBTheResumeWatchersBeforeItsFault(string scenario)
    {
        var p = Build(scenario, Two);
        var b = Lines(p.PlanB);

        var fault = b.ToList().FindIndex(l => l.Contains("fault-count"));
        foreach (var map in new[] { 0, 1 })
        {
            var at = b.ToList().IndexOf($"when playing do resume-paused {map} 3");
            at.Should().BeGreaterThanOrEqualTo(0);
            at.Should().BeLessThan(fault);
        }

        Lines(p.PlanA).Should().Contain("when playing do resume-paused 0 3").And.Contain("when playing do resume-paused 1 3");
        Scenarios.BKeepsSpeed(scenario, Two).Should().BeTrue();
    }

    // The documented run has no --seed, so it runs on the plain seed (one map, no async time): B carries the world watcher.
    [TestCase("fault-heal")]
    [TestCase("fault-heal-twice")]
    public void TheHealRows_OnThePlainSeed_GiveBTheWorldWatcherBeforeItsFault(string scenario)
    {
        var b = Lines(Build(scenario, Plain).PlanB).ToList();
        var fault = b.FindIndex(l => l.Contains("fault-count"));
        var at = b.IndexOf("when playing do resume-paused world 3");
        at.Should().BeGreaterThanOrEqualTo(0);
        at.Should().BeLessThan(fault);
        b.Count(l => l.Contains("resume-paused")).Should().Be(1);
        Scenarios.BKeepsSpeed(scenario, Plain).Should().BeTrue();
    }

    [Test]
    public void NoOtherScenario_GivesBAResumeWatcher_AndASoloSeedGivesNone()
    {
        foreach (var name in Scenarios.AllNames)
        {
            if (name is "fault-heal" or "fault-heal-twice") continue;
            if (Scenarios.BKeepsSpeed(name, Two)) Assert.Fail($"{name} keeps B's speed");
        }

        foreach (var name in Scenarios.AllNames)
        {
            if (name is "fault-heal" or "fault-heal-twice") continue;
            if (Scenarios.BKeepsSpeed(name, Plain)) Assert.Fail($"{name} keeps B's speed on the plain seed");
        }

        Lines(Build("fault-count", Two).PlanB).Should().NotContain(l => l.Contains("resume-paused"));
        Lines(Build("joinpoint", Two).PlanB).Should().NotContain(l => l.Contains("resume-paused"));
    }

    // Rig round 2, B4: B joined at tick 5030, the join point was at 8630 and the reload on the slower rig stood the
    // reference opinion at 8641 for over 60 s, so the Paused rule ended the run. The heal rows carry a longer limit.
    [TestCase("fault-heal")]
    [TestCase("fault-heal-twice")]
    public void TheHealRows_CarryAPausedLimitThatFitsASlowReload(string scenario)
    {
        var timings = Build(scenario, Plain).Timings;

        timings.Should().NotBeNull();
        timings!.Paused.Should().Be(TimeSpan.FromSeconds(240));
        Scenarios.HealPausedSeconds.Should().Be(240);
        timings.Hang.Should().Be(RigTimings.Default.Hang);
        timings.Should().Be(RigTimings.Default with { Paused = TimeSpan.FromSeconds(Scenarios.HealPausedSeconds) });
    }

    // second-colony sets its own timings (Scenarios.cs, the case of that name); no other scenario of Scenarios.Names does.
    [Test]
    public void EveryOtherScenarioOfTheBaseList_KeepsTheDefaultTimings()
    {
        foreach (var name in Scenarios.Names.Except(["second-colony", "fault-heal", "fault-heal-twice"]))
            Build(name, Two, ticks: Scenarios.DefaultTicks(name)).Timings.Should().BeNull(name);
    }
}
