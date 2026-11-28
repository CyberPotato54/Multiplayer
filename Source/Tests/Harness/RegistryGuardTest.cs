using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

[TestFixture]
public class RegistryGuardTest
{
    private const string Width = "Screenmanager Resolution Width_h182942802";
    private const string Fullscreen = "Screenmanager Fullscreen mode_h3630240806";
    private string temp = null!;
    private FakeUnityPrefsStore store = null!;
    private string pending = null!;
    private string snapshot = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-harness-reg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        store = new FakeUnityPrefsStore();
        store.Values[Width] = 3440;
        store.Values[Fullscreen] = 1;
        pending = Path.Combine(temp, "registry-pending.reg");
        snapshot = Path.Combine(temp, "snapshot.reg");
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    [Test]
    public void End_WithNoChange_RemovesThePendingMarker()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        File.Exists(pending).Should().BeTrue();
        var outcome = guard.End(false);
        outcome.Changed.Should().BeEmpty();
        outcome.Note.Should().Be("unchanged");
        File.Exists(pending).Should().BeFalse();
        store.Writes.Should().Be(0);
    }

    [Test]
    public void End_RestoresChangedDwords()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        store.Values[Width] = 1424;
        var outcome = guard.End(false);
        outcome.Restored.Should().BeTrue();
        outcome.Note.Should().Be("restored 1 values");
        outcome.Changed.Should().Equal($"{Width} is 1424 (was 3440)");
        store.Values[Width].Should().Be(3440);
        File.Exists(pending).Should().BeFalse();
    }

    [Test]
    public void End_ListsAddedValues_AndRestoresMissingOnes()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        store.Values["extra"] = 5;
        store.Values.Remove(Fullscreen);
        var outcome = guard.End(false);
        outcome.Changed.Should().BeEquivalentTo($"{Fullscreen} is missing (was 1)", "extra added");
        store.Values[Fullscreen].Should().Be(1);
        store.Values.Should().NotContainKey("extra");
        outcome.Restored.Should().BeTrue();
        outcome.Note.Should().Be("restored 2 values");
        File.Exists(pending).Should().BeFalse();
    }

    [Test]
    public void End_DeletesAValueTheRunAddedWhenNothingElseChanged()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        store.Values["extra"] = 5;
        var outcome = guard.End(false);
        outcome.Changed.Should().Equal("extra added");
        store.Values.Should().NotContainKey("extra");
        outcome.Restored.Should().BeTrue();
        outcome.Note.Should().Be("restored 1 values");
        File.Exists(pending).Should().BeFalse();
    }

    [Test]
    public void End_KeepsTheMarkerWhenAnAddedValueCannotBeDeleted()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        store.Values["extra"] = 5;
        store.IgnoreWrites = true;
        var outcome = guard.End(false);
        outcome.Restored.Should().BeFalse();
        outcome.Note.Should().Be("restore failed: extra");
        File.Exists(pending).Should().BeTrue();
    }

    [Test]
    public void End_RestoresAtOnceWhenTheOwnersGameRan()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        store.Values[Width] = 1424;
        var outcome = guard.End(true);
        store.Values[Width].Should().Be(3440);
        File.Exists(pending).Should().BeFalse();
        outcome.Restored.Should().BeTrue();
        outcome.Note.Should().Be("restored 1 values; the owner's game ran during the run");
        outcome.Changed.Should().Equal($"{Width} is 1424 (was 3440)");
    }

    [Test]
    public void End_WithTheOwnersGameAndNoChange_SaysUnchanged()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        var outcome = guard.End(true);
        outcome.Note.Should().Be("unchanged");
        File.Exists(pending).Should().BeFalse();
    }

    [Test]
    public void End_RestoreFailure_KeepsTheMarker()
    {
        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        store.Values[Width] = 1424;
        store.IgnoreWrites = true;
        var outcome = guard.End(false);
        outcome.Restored.Should().BeFalse();
        outcome.Note.Should().Be($"restore failed: {Width}");
        File.Exists(pending).Should().BeTrue();
    }

    [Test]
    public void Begin_RestoresAPendingSnapshotFirst()
    {
        var old = Path.Combine(temp, "old.reg");
        RegistryGuard.WriteSnapshot(old, new Dictionary<string, uint> { [Width] = 3440, [Fullscreen] = 1 });
        File.WriteAllText(pending, old);
        store.Values[Width] = 1424;

        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);

        store.Values[Width].Should().Be(3440);
        guard.RestoredPending.Should().Be(old);
        RegistryGuard.ReadSnapshot(snapshot)[Width].Should().Be(3440);
        File.ReadAllText(pending).Trim().Should().Be(snapshot);
    }

    [Test]
    public void Begin_RestoresAPendingSnapshotBeforeCopyingTheBaseline_EvenWithAForeignGameAround()
    {
        var old = Path.Combine(temp, "old.reg");
        RegistryGuard.WriteSnapshot(old, new Dictionary<string, uint> { [Width] = 3440, [Fullscreen] = 1 });
        File.WriteAllText(pending, old);
        store.Values[Width] = 1424;

        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);
        guard.End(true);

        store.Values[Width].Should().Be(3440);
        guard.RestoredPending.Should().Be(old);
        RegistryGuard.ReadSnapshot(snapshot)[Width].Should().Be(3440);
        File.Exists(pending).Should().BeFalse();
    }

    [Test]
    public void Begin_AlsoDeletesAValueTheDeadRunAdded()
    {
        var old = Path.Combine(temp, "old.reg");
        RegistryGuard.WriteSnapshot(old, new Dictionary<string, uint> { [Width] = 3440, [Fullscreen] = 1 });
        File.WriteAllText(pending, old);
        store.Values["extra"] = 5;

        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);

        store.Values.Should().NotContainKey("extra");
        RegistryGuard.ReadSnapshot(snapshot).Should().NotContainKey("extra");
    }

    [Test]
    public void Begin_WhenTheOlderSnapshotCannotBeRestored_KeepsItAsTheBaselineAndTheMarker()
    {
        var old = Path.Combine(temp, "old.reg");
        RegistryGuard.WriteSnapshot(old, new Dictionary<string, uint> { [Width] = 3440, [Fullscreen] = 1 });
        File.WriteAllText(pending, old);
        store.Values[Width] = 1424;
        store.IgnoreWrites = true;

        var guard = new RegistryGuard(store, pending);
        guard.Begin(snapshot);

        guard.RestoredPending.Should().BeNull();
        RegistryGuard.ReadSnapshot(snapshot)[Width].Should().Be(3440);
        File.ReadAllText(pending).Trim().Should().Be(snapshot);
        store.IgnoreWrites = false;
        guard.End(false).Restored.Should().BeTrue();
        store.Values[Width].Should().Be(3440);
    }

    [Test]
    public void Snapshot_RoundTripsNamesWithSpaces()
    {
        var values = new Dictionary<string, uint> { [Width] = 3440, ["a=b c"] = 4000000000u };
        RegistryGuard.WriteSnapshot(snapshot, values);
        RegistryGuard.ReadSnapshot(snapshot).Should().BeEquivalentTo(values);
    }

    // The registry session of two runs at once (design-parallel-rig.md section 6). 3440 is the owner's width, 2564 the
    // one the harness instances write.

    private const uint Owners = 3440, Harness = 2564;
    private static readonly DateTime HarnessStart = new(2026, 11, 17, 14, 0, 0, DateTimeKind.Utc);
    private readonly FakeProcessTable table = new();
    private readonly FakeClock clock = new();

    private string Locks => Path.Combine(temp, "locks");
    private string SessionFile => Path.Combine(Locks, "registry.session");
    private string LockFile => Path.Combine(Locks, "registry.lock");
    private string Snap(string name) => Path.Combine(temp, name + ".reg");
    private string RunFolder(string slot) => Path.Combine(temp, "runs", slot);

    /// A run in the slot whose harness process (pid) runs, unless live is false.
    private RegistryGuard Run(string slot, int pid, bool live = true)
    {
        if (live) table.Processes.Add(new ProcessInfo(pid, "mp-harness", "/x/mp-harness", HarnessStart));
        var self = new SessionMember(slot, new RunIdentity(pid, HarnessStart), RunFolder(slot));
        return new RegistryGuard(store, pending,
            new RegistrySession(LockFile, SessionFile, self, table, clock, TimeSpan.FromMilliseconds(250)));
    }

    private void Dies(int pid) => table.Processes.RemoveAll(p => p.Id == pid);

    private IEnumerable<string> MemberSlots() =>
        File.Exists(SessionFile) ? File.ReadAllLines(SessionFile).Where(l => l.Length > 0).Select(l => l.Split('|')[0])
            : Array.Empty<string>();

    [Test]
    public void Session_FirstToEnd_RestoresAndKeepsTheMarkerWhileAnotherRunIsIn()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one")).Should().BeTrue();
        store.Values[Width] = Harness;
        two.Begin(Snap("two")).Should().BeTrue();
        store.Values[Width] = Harness;

        var outcome = one.End(false);

        store.Values[Width].Should().Be(Owners);
        outcome.Restored.Should().BeTrue();
        outcome.Note.Should().Be("restored 1 values; the session stays open for batch2");
        File.ReadAllText(pending).Trim().Should().Be(Snap("two"));
        MemberSlots().Should().Equal("batch2");
    }

    [Test]
    public void Session_LastToEnd_RestoresAndDeletesTheMarker()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        two.Begin(Snap("two"));
        store.Values[Width] = Harness;
        one.End(false);
        store.Values[Width] = Harness;

        var outcome = two.End(false);

        store.Values[Width].Should().Be(Owners);
        outcome.Note.Should().Be("restored 1 values");
        File.Exists(pending).Should().BeFalse();
        MemberSlots().Should().BeEmpty();
    }

    // A run whose instances never loaded a game ends with nothing changed. It still keeps the marker while another run
    // is in: that run's instances can write 2564 and its harness can die before its End, and then the next run must
    // write the owner's values back.
    [Test]
    public void Session_AnUnchangedEnd_KeepsTheMarkerWhileAnotherRunIsIn()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        two.Begin(Snap("two"));

        two.End(false).Note.Should().Be("unchanged; the session stays open for batch1");

        File.ReadAllText(pending).Trim().Should().Be(Snap("two"));
        MemberSlots().Should().Equal("batch1");

        store.Values[Width] = Harness;
        Dies(101);
        var three = Run("batch2", 103);
        three.Begin(Snap("three"));
        store.Values[Width].Should().Be(Owners);
        RegistryGuard.ReadSnapshot(Snap("three"))[Width].Should().Be(Owners);
        three.RestoredPending.Should().Be(Snap("two"));
    }

    // Section 6.1: on today's guard run 3 snapshots the harness's 2564 as its baseline. With the session, run 1's end
    // keeps the marker that names run 2's snapshot, so run 3 writes the owner's values back.
    [Test]
    public void Session_SecondRunDiesAfterTheFirstEnds_TheNextRunRestoresTheBaseline()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        store.Values[Width] = Harness;
        two.Begin(Snap("two"));
        store.Values[Width] = Harness;
        one.End(false);
        store.Values[Width] = Harness;
        Dies(102);

        var three = Run("batch1", 103);
        three.Begin(Snap("three")).Should().BeTrue();

        store.Values[Width].Should().Be(Owners);
        RegistryGuard.ReadSnapshot(Snap("three"))[Width].Should().Be(Owners);
        three.RestoredPending.Should().Be(Snap("two"));
        three.Joined.Should().BeNull();
        MemberSlots().Should().Equal("batch1");
        three.End(false).Note.Should().Be("unchanged");
        File.Exists(pending).Should().BeFalse();
    }

    [Test]
    public void Session_DeadMemberIsDropped()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        two.Begin(Snap("two"));
        store.Values[Width] = Harness;
        Dies(102);

        var outcome = one.End(false);

        outcome.Note.Should().Be("restored 1 values");
        store.Values[Width].Should().Be(Owners);
        File.Exists(pending).Should().BeFalse();
        MemberSlots().Should().BeEmpty();
    }

    // Section 6.3: the games of a killed harness still run and can still write, so the session stays open while a row
    // of the member's pid file matches a live process (same image, start time within 1 s).
    [Test]
    public void Session_AMemberWhoseGamesStillRun_KeepsTheSessionOpen()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        two.Begin(Snap("two"));
        var image = Path.Combine(temp, "game", "RimWorldWin64.exe");
        Directory.CreateDirectory(RunFolder("batch2"));
        File.WriteAllText(Path.Combine(RunFolder("batch2"), "pids"),
            $"a|555|{image}|{HarnessStart.AddSeconds(30):O}\n");
        table.Processes.Add(new ProcessInfo(555, "RimWorldWin64", image, HarnessStart.AddSeconds(30)));
        Dies(102);
        store.Values[Width] = Harness;

        var outcome = one.End(false);

        outcome.Note.Should().Be("restored 1 values; the session stays open for batch2");
        File.Exists(pending).Should().BeTrue();
        MemberSlots().Should().Equal("batch2");

        // Once the game ends, the member is dead: the next run writes the baseline back and drops it.
        Dies(555);
        store.Values[Width] = Harness;
        var three = Run("batch1", 103);
        three.Begin(Snap("three"));
        store.Values[Width].Should().Be(Owners);
        three.RestoredPending.Should().Be(Snap("two"));
        MemberSlots().Should().Equal("batch1");
    }

    // A pid row counts only for a live process with the same image and a start time within 1 s of the row's: 555 is a
    // later game of the same image under a reused id, 556 another program that started at the row's moment.
    [Test]
    public void Session_APidRowWhoseIdWasReused_DoesNotKeepTheSessionOpen()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        two.Begin(Snap("two"));
        var image = Path.Combine(temp, "game", "RimWorldWin64.exe");
        var started = HarnessStart.AddSeconds(30);
        Directory.CreateDirectory(RunFolder("batch2"));
        File.WriteAllText(Path.Combine(RunFolder("batch2"), "pids"),
            $"a|555|{image}|{started:O}\nb|556|{image}|{started:O}\n");
        table.Processes.Add(new ProcessInfo(555, "RimWorldWin64", image, started.AddMinutes(5)));
        table.Processes.Add(new ProcessInfo(556, "notepad", Path.Combine(temp, "notepad.exe"), started));
        Dies(102);

        var outcome = one.End(false);

        outcome.Note.Should().Be("unchanged");
        File.Exists(pending).Should().BeFalse();
        MemberSlots().Should().BeEmpty();
    }

    // A run that holds a slot and has not reached Begin is no member: its instances start only after its Begin, so the
    // key holds the owner's values and it snapshots them.
    [Test]
    public void Session_ARunThatNeverBegan_DoesNotKeepTheMarker()
    {
        var one = Run("batch1", 101);
        var late = Run("batch2", 102);
        one.Begin(Snap("one"));
        store.Values[Width] = Harness;

        one.End(false).Note.Should().Be("restored 1 values");

        File.Exists(pending).Should().BeFalse();
        late.Begin(Snap("late"));
        RegistryGuard.ReadSnapshot(Snap("late"))[Width].Should().Be(Owners);
        late.RestoredPending.Should().BeNull();
        late.Joined.Should().BeNull();
    }

    [Test]
    public void Session_BeginWaitsForTheRegistryLock_AndGivesUpAfter30Seconds()
    {
        var one = Run("batch1", 101);
        var start = clock.UtcNow;
        using (var held = RunLock.TryAcquire(LockFile))
        {
            held.Should().NotBeNull();
            store.Values[Width] = Harness;

            one.Begin(Snap("one")).Should().BeFalse();
        }

        (clock.UtcNow - start).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(30))
            .And.BeLessThan(TimeSpan.FromSeconds(31));
        File.Exists(pending).Should().BeFalse();
        File.Exists(Snap("one")).Should().BeFalse();
        MemberSlots().Should().BeEmpty();
        store.Values[Width].Should().Be(Harness, "Begin without the lock touches nothing");

        // A lock that comes free within the 30 s is taken.
        var two = Run("batch2", 102);
        var held2 = RunLock.TryAcquire(LockFile);
        var from = clock.UtcNow;
        clock.OnSleep = () =>
        {
            if (clock.UtcNow - from >= TimeSpan.FromSeconds(5)) held2?.Dispose();
        };
        two.Begin(Snap("two")).Should().BeTrue();
        (clock.UtcNow - from).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(5))
            .And.BeLessThan(TimeSpan.FromSeconds(6));
        MemberSlots().Should().Equal("batch2");
    }

    [Test]
    public void Session_EndWithoutTheRegistryLock_RestoresAndLeavesTheMarkerAndTheSession()
    {
        var one = Run("batch1", 101);
        one.Begin(Snap("one"));
        store.Values[Width] = Harness;
        var sessionBefore = File.ReadAllText(SessionFile);

        RegistryOutcome outcome;
        using (RunLock.TryAcquire(LockFile))
            outcome = one.End(false);

        store.Values[Width].Should().Be(Owners);
        outcome.Restored.Should().BeTrue();
        outcome.Note.Should().Be("restored 1 values; registry lock not taken");
        File.ReadAllText(pending).Trim().Should().Be(Snap("one"));
        File.ReadAllText(SessionFile).Should().Be(sessionBefore);
    }

    [Test]
    public void Session_JoiningARunWritesRegistryJoined()
    {
        var one = Run("batch1", 101);
        var two = Run("batch2", 102);
        one.Begin(Snap("one"));
        store.Values[Width] = Harness;

        two.Begin(Snap("two"));

        two.Joined.Should().Be(Snap("one"));
        two.RestoredPending.Should().BeNull();
        store.Values[Width].Should().Be(Owners, "Begin writes the marker's baseline back, also when its run lives");
        RegistryGuard.ReadSnapshot(Snap("two"))[Width].Should().Be(Owners);
        File.ReadAllText(pending).Trim().Should().Be(Snap("two"));
        MemberSlots().Should().Equal("batch1", "batch2");
    }

    [Test]
    public void SessionMember_RoundTripsItsLine()
    {
        var member = new SessionMember("batch2", new RunIdentity(4242, HarnessStart), @"X:\harness-root\runs\x");

        member.Line.Should().Be(@"batch2|4242|2026-11-17T14:00:00.0000000Z|X:\harness-root\runs\x");
        SessionMember.Parse(member.Line).Should().Be(member);
        SessionMember.Parse("batch2|x|y|z").Should().BeNull();
    }
}
