using System.Globalization;
using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The slots of two runs at once (design-parallel-rig.md section 4). On Linux .NET maps FileShare.None to
/// flock(LOCK_EX) and a read-only open with FileShare.Read to flock(LOCK_SH), so these tests also pin that mapping:
/// were no lock taken for the shared open, the exclusive holds would not be refused.
[TestFixture]
public class RunSlotsTest
{
    private string temp = null!;
    private RunLayout layout = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-slots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        layout = new RunLayout(temp);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private SlotHold? Batch(out string? refusal) => RunSlots.TryTake(layout, SlotKind.Batch, 2, out refusal);

    [Test]
    public void Batch_TwoRunsTakeSlotsOneAndTwo_AndAThirdIsRefused()
    {
        using var first = Batch(out var firstRefusal);
        using var second = Batch(out _);

        firstRefusal.Should().BeNull();
        first!.Slot.Should().Be(1);
        first.Name.Should().Be("batch1");
        first.Tag.Should().Be("s1");
        second!.Slot.Should().Be(2);
        second.Name.Should().Be("batch2");
        second.Tag.Should().Be("s2");

        Batch(out var refusal).Should().BeNull();
        refusal.Should().Be("refused: every batch slot is held (concurrentRuns=2)");
    }

    // Today's RunLock is the exclusive slot, so a harness build from before this change excludes batch runs.
    [Test]
    public void Batch_IsRefusedWhileTheExclusiveSlotIsHeld()
    {
        using (var today = RunLock.TryAcquire(layout.LockPath))
        {
            today.Should().NotBeNull();

            Batch(out var refusal).Should().BeNull();
            refusal.Should().Be($"refused: an exclusive run holds harness.lock ({layout.LockPath})");
        }

        // The refused attempt kept no slot lock: once the exclusive hold ends, the next batch run takes slot 1.
        using var next = Batch(out _);
        next!.Slot.Should().Be(1);
    }

    [Test]
    public void Exclusive_AndTodaysRunLock_AreRefusedWhileABatchSlotIsHeld()
    {
        using var batch = Batch(out _);
        batch.Should().NotBeNull();

        RunLock.TryAcquire(layout.LockPath).Should().BeNull();
        RunSlots.TryTake(layout, SlotKind.Exclusive, 2, out var refusal).Should().BeNull();
        refusal.Should().Be($"another run holds harness.lock ({layout.LockPath})");
    }

    [Test]
    public void Batch_AReleasedSlotIsTakenAgain()
    {
        var first = Batch(out _)!;
        var second = Batch(out _)!;
        first.Dispose();

        using (var again = Batch(out _))
            again!.Slot.Should().Be(1);
        second.Dispose();

        // Both shared holds of harness.lock are gone with their slots.
        using var exclusive = RunSlots.TryTake(layout, SlotKind.Exclusive, 2, out var refusal);
        exclusive.Should().NotBeNull(refusal);
        exclusive!.Slot.Should().Be(0);
        exclusive.Name.Should().Be("exclusive");
        exclusive.Tag.Should().BeNull();
    }

    [Test]
    public void PortsPerSlot()
    {
        RunSlots.Ports(0).Should().Be((30512, 30531));
        RunSlots.Ports(1).Should().Be((30512, 30521));
        RunSlots.Ports(2).Should().Be((30522, 30531));
        using var batch = Batch(out _);
        batch!.Ports.Should().Be((30512, 30521));
    }

    // Section 4.2: every row of the table.
    [TestCase(1, "pair-run", "Batch", "Batch", false, SlotKind.Exclusive)]
    [TestCase(1, "stock-read", "Batch", "Batch", false, SlotKind.Exclusive)]
    [TestCase(2, "pair-run", "Batch", "Batch", false, SlotKind.Batch)]
    [TestCase(2, "joinpoint", "Batch", "Batch", false, SlotKind.Batch)]
    [TestCase(2, "second-colony", "Batch", "Batch", false, SlotKind.Batch)]
    [TestCase(2, "econ-seed-b", "Batch", "Batch", false, SlotKind.Batch)]
    [TestCase(2, "pods-usable", "Batch", "Batch", false, SlotKind.Batch)]
    [TestCase(2, "pair-run", "Windowed", "Windowed", false, SlotKind.Exclusive)]
    [TestCase(2, "pair-run", "Windowed", "Batch", false, SlotKind.Exclusive)]
    [TestCase(2, "pair-run", "Batch", "Windowed", false, SlotKind.Exclusive)]
    [TestCase(2, "lag-stall", "Batch", "Batch", false, SlotKind.Exclusive)]
    [TestCase(2, "lag-joinpoint", "Batch", "Batch", false, SlotKind.Exclusive)]
    [TestCase(2, "pair-run", "Batch", "Batch", true, SlotKind.Exclusive)]
    [TestCase(2, "replay-twice", "Batch", "Batch", false, SlotKind.Exclusive)]
    [TestCase(2, "hosted", "Batch", "Batch", false, SlotKind.Exclusive)]
    public void KindFor_Table(int concurrentRuns, string scenario, string modeA, string modeB, bool exclusive,
        SlotKind expected)
    {
        var config = HarnessConfig.Parse($"concurrentRuns = {concurrentRuns}\n");

        RunSlots.KindFor(config, scenario, Enum.Parse<LaunchMode>(modeA), Enum.Parse<LaunchMode>(modeB), exclusive)
            .Should().Be(expected);
    }

    [Test]
    public void KindFor_LeavesEveryOtherVerbExclusive()
    {
        Scenarios.ExclusiveNames.Should().Equal("lag-stall", "lag-joinpoint");
        var two = HarnessConfig.Parse("concurrentRuns = 2\n");
        foreach (var verb in new[] { "replay", "seed", "clean", "prepare-build" })
            RunSlots.KindFor(two, verb, LaunchMode.Batch, LaunchMode.Batch, false).Should().Be(SlotKind.Exclusive);
    }

    [Test]
    public void NameRun_WritesTheSlotRecord()
    {
        var start = new DateTime(2026, 11, 15, 9, 30, 5, DateTimeKind.Utc);
        var runDir = Path.Combine(layout.RunsDir, "20261115-093005-s2-pair-run");
        using var first = Batch(out _);
        using var second = Batch(out _);

        second!.NameRun(new RunIdentity(4242, start), runDir);

        File.ReadAllText(layout.SlotRecordPath(2))
            .Should().Be($"4242|2026-11-15T09:30:05.0000000Z|{runDir}\n");
        RunSlots.ReadRecord(layout, 2).Should().Be(new SlotRecord(2, new RunIdentity(4242, start), runDir));
        RunSlots.ReadRecord(layout, 1).Should().BeNull();
        File.Exists(layout.SlotRecordPath(1)).Should().BeFalse();
    }

    [Test]
    public void NameRun_OfTheExclusiveSlot_WritesNoRecord()
    {
        using var exclusive = RunSlots.TryTake(layout, SlotKind.Exclusive, 2, out _);

        exclusive!.NameRun(new RunIdentity(1, DateTime.UtcNow), Path.Combine(layout.RunsDir, "x"));

        Directory.Exists(layout.LocksDir).Should().BeFalse();
    }

    [Test]
    public void RunIdentity_IsAlive_ById_WithinASecondOrAnUnreadableStart()
    {
        var start = new DateTime(2026, 11, 15, 9, 30, 5, DateTimeKind.Utc);
        var table = new FakeProcessTable();
        var who = new RunIdentity(77, start);

        who.IsAlive(table).Should().BeFalse();
        table.Processes.Add(new ProcessInfo(77, "mp-harness", "/x/mp-harness", start.AddMilliseconds(900)));
        who.IsAlive(table).Should().BeTrue();
        table.Processes[0] = new ProcessInfo(77, "mp-harness", "/x/mp-harness", start.AddSeconds(5));
        who.IsAlive(table).Should().BeFalse();
        table.Processes[0] = new ProcessInfo(77, "mp-harness", null, null);
        who.IsAlive(table).Should().BeTrue();
    }

    [Test]
    public void RunIdentity_Current_IsThisProcess()
    {
        var me = RunIdentity.Current();

        me.Pid.Should().Be(Environment.ProcessId);
        me.IsAlive(new SystemProcessTable()).Should().BeTrue();
        me.StartUtc.Kind.Should().Be(DateTimeKind.Utc);
        DateTime.Parse(me.StartUtc.ToString("O", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind).Should().Be(me.StartUtc);
    }

    // The check that mp-harness selftest runs on the rig PC (selftest slots ok).
    [Test]
    public void SelfCheck_PassesOnThisFileSystem()
    {
        RunSlots.SelfCheck(Path.Combine(temp, "selftest")).Should().BeNull();
    }
}
