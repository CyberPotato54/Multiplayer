using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class StartShiftTest
{
    [Test]
    public void HeldHashesAndCheckpoints_Shift()
    {
        var seed = new SeedInfo("two-colony", true, true, 0, new[] { 0, 1 }) { StartTimer = 9119 };
        var o = new ScenarioOptions("offline-hold", seed, "/runs/r");
        var empty = new Plan("a", "/runs/r/events.log", []);
        var plan = new ScenarioPlan("offline-hold", 10000, empty, empty with { Role = "b" },
            new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report, 0f,
                AutosaveUnit.Days, null, false, null), [])
        {
            HeldHashes = [new HeldHash("a", 1, 7200, 9600)],
            CheckpointTicks = [3000]
        };

        var shifted = StartShift.Apply(o, plan);

        shifted.HeldHashes.Should().Equal(new HeldHash("a", 1, 16319, 18719));
        shifted.CheckpointTicks.Should().Equal(12119);
    }

    [Test]
    public void ASeedMakingRun_KeepsThem()
    {
        var seed = new SeedInfo("plain", true, true, 0, new[] { 0 }) { StartTimer = 9119 };
        var o = new ScenarioOptions("second-colony", seed, "/runs/r");
        var empty = new Plan("a", "/runs/r/events.log", []);
        var plan = new ScenarioPlan("second-colony", 9000, empty, empty with { Role = "b" },
            new ServerSettingsSpec(30512, true, true, StandaloneDesyncCheck.Report, 0f,
                AutosaveUnit.Days, null, false, null), [])
        {
            CheckpointTicks = [3000]
        };

        StartShift.Apply(o, plan).CheckpointTicks.Should().Equal(3000);
    }
}
