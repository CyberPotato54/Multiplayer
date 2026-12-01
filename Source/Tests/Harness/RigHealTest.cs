using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The heal rows on the rig's fakes: the run goes on past the first differs line, a build without the desync table is
/// refused, and the off switch is judged on a Log fault row.
public partial class RigTest
{
    private const string FaultDiffers =
        "Standalone desync check: HarnessB differs from reference HarnessA in the window starting at tick 3000: " +
        "Wrong random state for the world.";

    private void WriteStatus(string heal) =>
        File.WriteAllText(Path.Combine(f.RunDir, "server", "status.json"), "{\"desync\":{\"heal\":" + heal + "}}");

    private int RunLog(string scenario, DesyncTableChoice table) =>
        f.Run(new RunRequest(scenario, "plain", 18000, 3, StandaloneDesyncCheck.Log, LaunchMode.Batch, LaunchMode.Batch,
            false) { DesyncTable = table });

    [Test]
    public void FaultHeal_RunsPastTheFirstDiffersLine_ToTheEnd()
    {
        PairRunEnds();
        f.When(() => f.BothPlay, () => f.Server!.Emit(FaultDiffers, false));

        var code = RunLog("fault-heal", DesyncTableChoice.On);

        f.LastRig!.LastFacts!.End.Should().Be(RigEnd.ReachedEnd);
        f.LastRig.LastFacts.Heal!.Kind.Should().Be(HealKind.Once);
        f.LastRig.LastFacts.Heal.Healed.Should().BeFalse("the fake server never healed");
        code.Should().Be(ExitCodes.Fail, "a heal row that does not heal fails, whatever the monitor says");
        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"))
            .Should().EndWith("[desync]\nheal = true\nhealsPerHour = 3\n");
    }


    [Test]
    public void FaultHealTwice_RunsPastBothDiffersLines_ToTheEnd()
    {
        PairRunEnds();
        f.When(() => f.BothPlay, () =>
        {
            f.Server!.Emit(FaultDiffers, false);
            f.Server.Emit(FaultDiffers.Replace("tick 3000", "tick 11000"), false);
        });

        RunLog("fault-heal-twice", DesyncTableChoice.On).Should().Be(ExitCodes.Fail);

        f.LastRig!.LastFacts!.End.Should().Be(RigEnd.ReachedEnd);
        f.LastRig.LastFacts.Heal!.Kind.Should().Be(HealKind.Twice);
        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"))
            .Should().EndWith("[desync]\nheal = true\nhealsPerHour = 1\n");
    }
    [Test]
    public void FaultCount_StillEndsAtTheFirstDiffersLine()
    {
        f.When(() => f.BothPlay, () =>
        {
            WriteStatus("false");
            f.Server!.Emit(FaultDiffers, false);
        });

        RunLog("fault-count", DesyncTableChoice.On).Should().Be(1);

        f.LastRig!.LastFacts!.End.Should().Be(RigEnd.Finding);
    }

    [Test]
    public void FaultHeal_OnAServerWithoutTheDesyncTable_IsRefusedAsAStartFailure()
    {
        PairRunEnds();

        RunLog("fault-heal", DesyncTableChoice.Off).Should().Be(3);

        Verdict().GetProperty("reason").GetString().Should().Be("start");
        Verdict().GetProperty("detail").GetString().Should().Be(ServerBuildProbe.NeedsTableText);
        f.Starts("a").Should().Be(0);
    }

    [Test]
    public void FaultHeal_OnAServerWithTheMarker_WritesHealTrue_WithoutAnOverride()
    {
        File.WriteAllBytes(Path.Combine(f.Root, "builds", "abc1234", "server", "Multiplayer.Server.dll"),
            System.Text.Encoding.Unicode.GetBytes("healsPerHour"));
        PairRunEnds();

        RunLog("fault-heal", DesyncTableChoice.Auto);

        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml")).Should().Contain("heal = true\n");
        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().Contain("desyncTable=known\n");
    }

    [Test]
    public void FaultCountOnLog_WithTheTable_IsJudgedByTheOffCheck_AHealLineIsAViolation()
    {
        f.When(() => f.BothPlay, () =>
        {
            WriteStatus("false");
            f.Server!.Emit(FaultDiffers, false);
            f.Server.Emit("Desync heal: HarnessB drifted from HarnessA at tick 3000. Checking in 10 seconds.", false);
        });

        RunLog("fault-count", DesyncTableChoice.On).Should().Be(ExitCodes.Fail);

        var heal = f.LastRig!.LastFacts!.Heal!;
        heal.Kind.Should().Be(HealKind.Off);
        heal.Violations.Should().ContainSingle(x => x.Contains("logged a heal line"));
        Verdict().GetProperty("reason").GetString().Should().Be("heal-off");
    }

    [Test]
    public void FaultCountOnLog_WithTheTable_AndNoHealLine_ReadsAsMonitorOnly()
    {
        f.When(() => f.BothPlay, () =>
        {
            WriteStatus("false");
            f.Server!.Emit(FaultDiffers, false);
        });

        RunLog("fault-count", DesyncTableChoice.On).Should().Be(ExitCodes.Desync);

        f.LastRig!.LastFacts!.Heal!.Violations.Should().BeEmpty();
        Verdict().GetProperty("reason").GetString().Should().Be("monitor");
    }

    [Test]
    public void FaultCountOnLog_WithoutTheTable_HasNoOffCheck()
    {
        f.When(() => f.BothPlay, () => f.Server!.Emit(FaultDiffers, false));

        RunLog("fault-count", DesyncTableChoice.Off).Should().Be(1);

        f.LastRig!.LastFacts!.Heal.Should().BeNull();
    }
}
