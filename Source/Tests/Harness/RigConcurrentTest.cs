using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// Two batch runs at once (design-parallel-rig.md sections 5 to 9, tests 6.x and 7.3). The test holds batch slot 1 the
/// way another run would, so the rig under test takes slot 2.
public partial class RigTest
{
    private static readonly DateTime OtherStart = new(2026, 11, 15, 9, 0, 0, DateTimeKind.Utc);

    private static RunRequest PairRun(LaunchMode a = LaunchMode.Batch, LaunchMode b = LaunchMode.Batch,
        string scenario = "pair-run") =>
        new(scenario, "plain", 18000, 3, StandaloneDesyncCheck.Report, a, b, false);

    private string RunTxt => File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));

    private bool NoRunFolder =>
        !Directory.Exists(f.Layout.RunsDir) || Directory.GetDirectories(f.Layout.RunsDir).Length == 0;

    /// The run folder of the other run, outside runs\ so f.RunDir stays the rig's own.
    private string OtherRunDir()
    {
        var dir = Path.Combine(f.Root, "elsewhere", "20261115-092900-s1-pair-run");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Test]
    public void DefaultConfig_KeepsTodaysNamesPortsLockAndFiles()
    {
        PairRunEnds();
        bool? exclusiveTaken = null;
        f.When(() => f.BothPlay, () =>
        {
            using var probe = RunLock.TryAcquire(f.Layout.LockPath);
            exclusiveTaken = probe != null;
        });

        f.Run().Should().Be(0);

        Path.GetFileName(f.RunDir).Should().Be("20261115-093000-pair-run");
        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"))
            .Should().Contain("directAddress = \"127.0.0.1:30512\"");
        File.ReadAllLines(Path.Combine(f.RunDir, "run.txt")).Should().Contain("port=30512")
            .And.NotContain(l => l.StartsWith("slot=") || l.StartsWith("concurrentRuns=")
                                 || l.StartsWith("registryJoined="));
        Directory.Exists(f.Layout.LocksDir).Should().BeFalse();
        exclusiveTaken.Should().BeFalse("the run holds today's harness.lock");
        f.Out.ToString().Should().NotContain("slot ");
    }

    [Test]
    public void Concurrent_BatchRun_TakesTheFreeSlot()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        PairRunEnds();
        bool? inputWritable = null;
        string? record = null;
        f.When(() => f.BothPlay, () =>
        {
            using var writer = SeedLock.TryWrite(f.Layout, "plain");
            inputWritable = writer != null;
            record = File.ReadAllText(f.Layout.SlotRecordPath(2));
        });

        f.Run().Should().Be(0);

        Path.GetFileName(f.RunDir).Should().Be("20261115-093000-s2-pair-run");
        File.ReadAllText(Path.Combine(f.RunDir, "server", "settings.toml"))
            .Should().Contain("directAddress = \"127.0.0.1:30522\"");
        File.ReadAllLines(Path.Combine(f.RunDir, "run.txt"))
            .Should().Contain(new[] { "slot=batch2", "concurrentRuns=2", "port=30522", "registry=unchanged" });
        f.Out.ToString().Should().Contain("slot batch2 ports 30522-30531");
        inputWritable.Should().BeFalse("the run holds the reader lock of its seed");
        record.Should().EndWith($"|{f.RunDir}\n").And.StartWith($"{Environment.ProcessId}|");
        File.Exists(f.Layout.RegistryPendingPath).Should().BeFalse();
        File.Exists(f.Layout.RegistrySessionPath).Should().BeFalse();

        // Released after the verdict: slot 2 and the seed are free again.
        using var again = RunSlots.TryTake(f.Layout, SlotKind.Batch, 2, out _);
        again!.Slot.Should().Be(2);
        using var seedWriter = SeedLock.TryWrite(f.Layout, "plain");
        seedWriter.Should().NotBeNull();
    }

    [Test]
    public void Concurrent_WindowedMixedLagAndExclusive_AreRefusedWhileABatchSlotIsHeld()
    {
        f.Concurrent("ownerWindow = \"00:00-23:59\"\n");
        using var other = f.HoldBatchSlot();

        foreach (var request in new[]
                 {
                     PairRun(LaunchMode.Windowed, LaunchMode.Windowed), PairRun(LaunchMode.Windowed),
                     PairRun(scenario: "lag-stall"), PairRun(scenario: "lag-joinpoint"),
                     PairRun() with { Exclusive = true },
                 })
        {
            f.Out.GetStringBuilder().Clear();

            f.Run(request).Should().Be(4, request.ToString());

            f.Out.ToString().Should().Contain($"another run holds harness.lock ({f.Layout.LockPath})");
            NoRunFolder.Should().BeTrue();
        }

        File.Exists(f.Layout.SlotRecordPath(2)).Should().BeFalse();
    }

    [Test]
    public void Concurrent_TheOtherSlotsEndingGame_DoesNotEndTheRun()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        var otherRun = OtherRunDir();
        other.NameRun(new RunIdentity(4242, OtherStart), otherRun);
        var image = Path.Combine(f.Root, "game", "1.6.4871", "RimWorldWin64.exe");
        var killedAt = OtherStart.AddMinutes(2);
        File.WriteAllText(Path.Combine(otherRun, "pids"), $"b|77|{image}|{killedAt:O}\n");
        PairRunEnds();
        // The other run has just killed its game: it stays listed with no readable image for the whole run.
        f.When(() => f.Starts("a") > 0,
            () => f.Table.Processes.Add(new ProcessInfo(77, "RimWorldWin64", null, killedAt)));
        // The instances write the width, so the registry note shows whether the check at End took that game for the
        // owner's: it only adds to the note of a restore.
        f.When(() => f.BothPlay, () => f.Prefs.Values[Width] = 2564);

        f.Run().Should().Be(0);

        Verdict().GetProperty("result").GetString().Should().Be("pass");
        RunTxt.Should().Contain("registry=restored 1 values\n").And.NotContain("owner's game");
        f.Prefs.Values[Width].Should().Be(3440);
        f.Game("a")!.Killed.Should().BeFalse();
    }

    // The next run of slot 1 overwrites its record while the last run's killed game is still listed: the rig keeps
    // every pid file a slot record named during the run, so that game stays exempt.
    [Test]
    public void Concurrent_TheOtherSlotsLastRun_StaysExemptAfterTheNextRunTakesTheSlot()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        var lastRun = OtherRunDir();
        other.NameRun(new RunIdentity(4242, OtherStart), lastRun);
        var image = Path.Combine(f.Root, "game", "1.6.4871", "RimWorldWin64.exe");
        var killedAt = OtherStart.AddMinutes(2);
        File.WriteAllText(Path.Combine(lastRun, "pids"), $"b|77|{image}|{killedAt:O}\n");
        var nextRun = Path.Combine(f.Root, "elsewhere", "20261115-093001-s1-joinpoint");
        Directory.CreateDirectory(nextRun);
        // The last run's game plays under the root when the rig starts; once a starts, that run has killed it (no
        // readable image) and the next run of slot 1 has named its own folder.
        f.Table.Processes.Add(new ProcessInfo(77, "RimWorldWin64", image, killedAt));
        f.When(() => f.Starts("a") > 0, () =>
        {
            f.Table.Processes[0] = new ProcessInfo(77, "RimWorldWin64", null, killedAt);
            other.NameRun(new RunIdentity(4343, OtherStart), nextRun);
        });
        // Both play for 30 s, so the once-a-second look runs about 30 times with the game unreadable.
        var ends = f.Clock.UtcNow + TimeSpan.FromSeconds(30);
        f.When(() => f.BothPlay && f.Clock.UtcNow >= ends, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            BothMarkEnd(18000);
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        f.Run().Should().Be(0, f.Out.ToString());

        Verdict().GetProperty("result").GetString().Should().Be("pass");
        RunTxt.Should().NotContain("owner's game");
    }

    // The run's own slot record names the slot's previous run until the run names its own folder, so a game of that
    // run that is still ending does not refuse the start.
    [Test]
    public void Concurrent_TheSlotsPreviousRunsEndingGame_DoesNotRefuseTheStart()
    {
        f.Concurrent();
        var previous = OtherRunDir();
        var image = Path.Combine(f.Root, "game", "1.6.4871", "RimWorldWin64.exe");
        var killedAt = OtherStart.AddMinutes(2);
        File.WriteAllText(Path.Combine(previous, "pids"), $"a|78|{image}|{killedAt:O}\n");
        using (var slot = f.HoldBatchSlot())
            slot.NameRun(new RunIdentity(4242, OtherStart), previous);
        f.Table.Processes.Add(new ProcessInfo(78, "RimWorldWin64", null, killedAt));
        PairRunEnds();

        f.Run().Should().Be(0, f.Out.ToString());

        Path.GetFileName(f.RunDir).Should().Be("20261115-093000-s1-pair-run");
    }

    [Test]
    public void Concurrent_TheOwnersGame_StopsTheRunAtOnce_AndRestores()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        DateTime appeared = default;
        f.When(() => f.BothPlay, () =>
        {
            appeared = f.Clock.UtcNow;
            f.Table.Processes.Add(new ProcessInfo(99, "RimWorldWin64", OwnersGameImage, f.Clock.UtcNow));
            f.Prefs.Values[Width] = 1424;
        });

        f.Run().Should().Be(2);

        (f.Clock.UtcNow - appeared).Should().BeLessThan(TimeSpan.FromSeconds(5));
        f.Game("a")!.Killed.Should().BeTrue();
        f.Game("b")!.Killed.Should().BeTrue();
        f.Prefs.Values[Width].Should().Be(3440);
        RunTxt.Should().Contain("registry=restored 1 values; the owner's game ran during the run");
        File.Exists(f.Layout.RegistryPendingPath).Should().BeFalse();
        Verdict().GetProperty("reason").GetString().Should().Be("owners-game");
        Verdict().GetProperty("detail").GetString().Should().Be($"the owner's game runs: {OwnersGameImage}");

        // A new run is refused while their game runs, in either kind of slot.
        f.Out.GetStringBuilder().Clear();
        var runs = Directory.GetDirectories(f.Layout.RunsDir).Length;
        new Rig(f.Context).Run(PairRun()).Should().Be(4);
        f.Out.ToString().Should().Contain($"refused: the owner's game runs: {OwnersGameImage}");
        Directory.GetDirectories(f.Layout.RunsDir).Length.Should().Be(runs);
    }

    [Test]
    public void Concurrent_Busy_StopsTheRun()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        f.When(() => f.BothPlay, () => File.WriteAllText(f.Layout.BusyPath, ""));

        f.Run().Should().Be(2);

        Verdict().GetProperty("reason").GetString().Should().Contain("stopped");
        Verdict().GetProperty("result").GetString().Should().Be("inconclusive");
        f.Out.GetStringBuilder().Clear();
        new Rig(f.Context).Run(PairRun()).Should().Be(4);
        f.Out.ToString().Should().Contain($"refused: BUSY exists at {f.Layout.BusyPath}");
    }

    [Test]
    public void Concurrent_RunEndingFirst_NotesTheOpenSession()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        // The run in slot 1 began before: its snapshot holds the owner's values, the marker names it, it is a member.
        var otherRun = OtherRunDir();
        var otherSnapshot = Path.Combine(otherRun, "registry-before.txt");
        RegistryGuard.WriteSnapshot(otherSnapshot, f.Prefs.ReadDwords());
        File.WriteAllText(f.Layout.RegistryPendingPath, otherSnapshot + "\n");
        f.Table.Processes.Add(new ProcessInfo(4242, "mp-harness", "/x/mp-harness", OtherStart));
        var member = new SessionMember("batch1", new RunIdentity(4242, OtherStart), otherRun);
        Directory.CreateDirectory(f.Layout.LocksDir);
        File.WriteAllText(f.Layout.RegistrySessionPath, member.Line + "\n");
        PairRunEnds();
        f.When(() => f.BothPlay, () => f.Prefs.Values[Width] = 2564);

        f.Run().Should().Be(0);

        f.Prefs.Values[Width].Should().Be(3440);
        RunTxt.Should().Contain("registry=restored 1 values; the session stays open for batch1\n")
            .And.Contain($"registryJoined={otherSnapshot}\n").And.NotContain("restoredPending=");
        File.ReadAllText(f.Layout.RegistryPendingPath).Trim()
            .Should().Be(Path.Combine(f.RunDir, "registry-before.txt"));
        File.ReadAllText(f.Layout.RegistrySessionPath).Should().Be(member.Line + "\n");
    }

    // Section 6.5: with concurrentRuns 2 a run in the exclusive slot is a member of the registry session too. It adopts
    // the live member's snapshot (registryJoined) and leaves the marker for that member.
    [Test]
    public void Concurrent_ExclusiveRun_IsAMemberOfTheRegistrySession()
    {
        f.Concurrent();
        var otherRun = OtherRunDir();
        var otherSnapshot = Path.Combine(otherRun, "registry-before.txt");
        RegistryGuard.WriteSnapshot(otherSnapshot, f.Prefs.ReadDwords());
        File.WriteAllText(f.Layout.RegistryPendingPath, otherSnapshot + "\n");
        f.Table.Processes.Add(new ProcessInfo(4242, "mp-harness", "/x/mp-harness", OtherStart));
        var member = new SessionMember("batch1", new RunIdentity(4242, OtherStart), otherRun);
        Directory.CreateDirectory(f.Layout.LocksDir);
        File.WriteAllText(f.Layout.RegistrySessionPath, member.Line + "\n");
        PairRunEnds();
        f.When(() => f.BothPlay, () => f.Prefs.Values[Width] = 2564);

        f.Run(PairRun() with { Exclusive = true }).Should().Be(0);

        f.Prefs.Values[Width].Should().Be(3440);
        RunTxt.Should().Contain("slot=exclusive\n")
            .And.Contain("registry=restored 1 values; the session stays open for batch1\n")
            .And.Contain($"registryJoined={otherSnapshot}\n").And.NotContain("restoredPending=");
        File.ReadAllText(f.Layout.RegistryPendingPath).Trim()
            .Should().Be(Path.Combine(f.RunDir, "registry-before.txt"));
        File.ReadAllText(f.Layout.RegistrySessionPath).Should().Be(member.Line + "\n");
    }

    [Test]
    public void Concurrent_RegistryLockHeldFor30Seconds_EndsTheRunBeforeAnyInstanceStarts()
    {
        f.Concurrent();
        using var other = f.HoldBatchSlot();
        using var registry = RunLock.TryAcquire(f.Layout.RegistryLockPath);

        f.Run().Should().Be(3);

        f.Starts("a").Should().Be(0);
        f.ServerStarts.Should().Be(0);
        Verdict().GetProperty("reason").GetString().Should().Be("start");
        Verdict().GetProperty("detail").GetString().Should().Be("registry.lock was held for 30 s");
        RunTxt.Should().NotContain("registry=");
        File.Exists(f.Layout.RegistryPendingPath).Should().BeFalse();
    }

    [Test]
    public void Build_RefusesAnotherInstalledBuild()
    {
        f.Run(PairRun() with { Build = "def5678" }).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: the installed build is abc1234, the run asked for def5678");
        NoRunFolder.Should().BeTrue();
        f.ServerStarts.Should().Be(0);
    }

    [Test]
    public void Build_SameShaRuns()
    {
        PairRunEnds();

        f.Run(PairRun() with { Build = "ABC1234" }).Should().Be(0);

        Verdict().GetProperty("result").GetString().Should().Be("pass");
    }

    [Test]
    public void Concurrent_SecondColony_IsRefusedWhileAnotherRunReadsItsOutputSeed()
    {
        f.Concurrent();
        f.WriteSeed("mf", true, 11, 0);
        using var reader = SeedLock.TryRead(f.Layout, "two-colony");

        f.Run(new RunRequest("second-colony", "mf", 9000, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch,
            LaunchMode.Batch, false)).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: seed two-colony is in use by another run");
        NoRunFolder.Should().BeTrue();
        using var slot = RunSlots.TryTake(f.Layout, SlotKind.Batch, 2, out _);
        slot!.Slot.Should().Be(1, "the refused run let its slot go");
        using var input = SeedLock.TryWrite(f.Layout, "mf");
        input.Should().NotBeNull("the refused run let its input seed go");
    }

    [Test]
    public void Concurrent_SecondColony_HoldsTheWriterLockOfItsOutputUntilItEnds()
    {
        f.Concurrent();
        f.WriteSeed("mf", true, 11, 0);
        bool? readable = null;
        f.When(() => f.Starts("a") > 0, () =>
        {
            using var reader = SeedLock.TryRead(f.Layout, "two-colony");
            readable = reader != null;
        });

        f.Run(new RunRequest("second-colony", "mf", 9000, 3, StandaloneDesyncCheck.Report, LaunchMode.Batch,
            LaunchMode.Batch, false));

        readable.Should().BeFalse();
        using var after = SeedLock.TryWrite(f.Layout, "two-colony");
        after.Should().NotBeNull();
    }

    [Test]
    public void Concurrent_ARunIsRefusedWhileAnotherRunWritesItsSeed()
    {
        f.Concurrent();
        using (SeedLock.TryWrite(f.Layout, "plain"))
        {
            f.Run().Should().Be(4);

            f.Out.ToString().Should().Contain("refused: seed plain is in use by another run");
            NoRunFolder.Should().BeTrue();
            using (var slot = RunSlots.TryTake(f.Layout, SlotKind.Batch, 2, out _))
                slot!.Slot.Should().Be(1, "the refused run let its slot go");
            using var exclusive = RunSlots.TryTake(f.Layout, SlotKind.Exclusive, 2, out _);
            exclusive.Should().NotBeNull("the refused run let its hold of harness.lock go");
        }

        // Another run that only reads the seed does not stop it.
        using var reader = SeedLock.TryRead(f.Layout, "plain");
        PairRunEnds();
        f.Run().Should().Be(0);
    }
}
