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
        // The fault itself is relative to B's join in the heal row (rig round 1, B1) and absolute in fault-count.
        Lines(heal.PlanB).Select(l => l.Replace("timer += 3000 do fault-count", "timer >= 3000 do fault-count"))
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
}
