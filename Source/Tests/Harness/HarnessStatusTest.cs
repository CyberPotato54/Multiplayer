using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The status verb with one and two concurrent runs (design-parallel-rig.md section 10). On Linux status stops before
/// the registry, so these tests read the lines before it.
[TestFixture]
public class HarnessStatusTest
{
    private string temp = null!;
    private string steam = null!;
    private RunLayout layout = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-status-" + Guid.NewGuid().ToString("N"));
        steam = Path.Combine(temp, "steam");
        Directory.CreateDirectory(steam);
        File.WriteAllText(Path.Combine(steam, "Version.txt"), "1.6.4871 rev590\n");
        layout = new RunLayout(Path.Combine(temp, "root"));
        Directory.CreateDirectory(layout.Root);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private void Config(string extra = "") => File.WriteAllText(layout.ConfigPath, $"steamGame = '{steam}'\n{extra}");

    private (int Code, string Text) Status(params string[] extra)
    {
        var output = new StringWriter();
        var code = HarnessStatus.Status(
            HarnessArgs.Parse(new[] { "status", "--root", layout.Root }.Concat(extra).ToArray()), output);
        return (code, output.ToString());
    }

    private string RunDir(string name) => Path.Combine(layout.RunsDir, name);

    /// A session member for this test process, which lives.
    private void SessionOf(string slot, string runDir)
    {
        Directory.CreateDirectory(layout.LocksDir);
        File.AppendAllText(layout.RegistrySessionPath,
            new SessionMember(slot, RunIdentity.Current(), runDir).Line + "\n");
    }

    [Test]
    public void Status_WithOne_PrintsTodaysLines()
    {
        Config();

        var (code, text) = Status();

        code.Should().Be(0);
        text.Should().Contain("limits: maxInstances=2 priority=BelowNormal affinity=0 maxMinutes=15 ownerWindow=none " +
                              "busyProcesses=artemis\n")
            .And.NotContain("concurrentRuns").And.NotContain("slots:").And.NotContain("registry session:");
        Directory.Exists(layout.LocksDir).Should().BeFalse();
    }

    [Test]
    public void Status_WithTwoConcurrentRuns_PrintsSlotsAndSession()
    {
        Config("concurrentRuns = 2\n");

        var (_, free) = Status();

        free.Should().Contain("busyProcesses=artemis concurrentRuns=2\n")
            .And.Contain("slots: exclusive free; batch1 free; batch2 free\n")
            .And.Contain("registry session: none\n");

        var first = RunDir("20261117-140000-s1-pair-run");
        using (var batch = RunSlots.TryTake(layout, SlotKind.Batch, 2, out _))
        {
            batch!.NameRun(RunIdentity.Current(), first);
            SessionOf("batch1", first);
            // The record of a harness process that has ended frees its slot.
            File.WriteAllText(layout.SlotRecordPath(2), $"999999|2026-11-17T14:00:00.0000000Z|{RunDir("old")}\n");

            var (_, held) = Status();

            held.Should().Contain($"slots: exclusive free; batch1 held by {first}; batch2 free\n")
                .And.Contain($"registry session: batch1 {first}\n");
        }

        File.Delete(layout.RegistrySessionPath);
        File.Delete(layout.SlotRecordPath(1));
        using (RunLock.TryAcquire(layout.LockPath))
            Status().Text.Should().Contain("slots: exclusive held; batch1 free; batch2 free\n");
    }

    // The live key may hold harness values while a session member lives, so no baseline is written from it then.
    [Test]
    public void Status_Baseline_IsRefusedWhileASessionMemberLives()
    {
        Config("concurrentRuns = 2\n");
        SessionOf("batch2", RunDir("20261117-140000-s2-pair-run"));

        var (code, text) = Status("--baseline");

        code.Should().Be(4);
        text.Should().Contain("refused: a run is in the registry session");
        File.Exists(layout.RegistryBaselinePath).Should().BeFalse();

        // A member whose harness process has ended is no member.
        File.WriteAllText(layout.RegistrySessionPath, $"batch2|999999|2026-11-17T14:00:00.0000000Z|{RunDir("x")}\n");
        var (after, afterText) = Status("--baseline");
        afterText.Should().NotContain("refused: a run is in the registry session")
            .And.Contain("registry session: none");
        after.Should().Be(0);
    }
}
