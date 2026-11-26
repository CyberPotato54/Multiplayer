using System.Diagnostics;
using System.Globalization;

namespace Multiplayer.Harness;

/// The run lock: one harness.lock held with FileShare.None for the length of a run.
public sealed class RunLock : IDisposable
{
    private readonly FileStream stream;

    private RunLock(FileStream stream) => this.stream = stream;

    /// Null when another holder has the lock.
    public static RunLock? TryAcquire(string lockPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(lockPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try
        {
            return new RunLock(new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => stream.Dispose();
}

/// The two holds of a lock file, each tried once (design-parallel-rig.md section 4.1). An exclusive hold is
/// FileShare.None; a shared hold opens the file for reading with FileShare.Read, so shared holds coexist and an
/// exclusive hold excludes them. Windows enforces this through the share modes; .NET on Linux maps the exclusive open
/// to flock(LOCK_EX) and the shared one to flock(LOCK_SH).
internal static class LockFile
{
    public static FileStream? TryExclusive(string path) => Open(path, FileAccess.ReadWrite, FileShare.None);

    public static FileStream? TryShared(string path) => Open(path, FileAccess.Read, FileShare.Read);

    private static FileStream? Open(string path, FileAccess access, FileShare share)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, access, share);
        }
        catch (IOException)
        {
            return null;
        }
    }
}

/// A harness process: its id and its start time, as the slot records and the registry session write them.
public sealed record RunIdentity(int Pid, DateTime StartUtc)
{
    public static RunIdentity Current()
    {
        using var self = Process.GetCurrentProcess();
        return new RunIdentity(self.Id, ProcessImage.StartUtc(self) ?? DateTime.UtcNow);
    }

    /// "pid|startUtc(O)".
    public string Text => Pid.ToString(CultureInfo.InvariantCulture) + "|" +
                          StartUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    /// True while a process with this id runs and its start time lies within 1 s of this one's or cannot be read (the
    /// rule Cleaner.Clean uses), so an id the OS gave to a new process does not count.
    public bool IsAlive(IProcessTable processes)
    {
        var process = processes.ById(Pid);
        return process != null && (process.StartTimeUtc == null
                                   || (process.StartTimeUtc.Value - StartUtc).Duration() <= TimeSpan.FromSeconds(1));
    }

    /// Reads "pid|startUtc"; null when the text is not one.
    public static RunIdentity? Parse(string pid, string start)
    {
        if (!int.TryParse(pid, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return null;
        if (!DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
            return null;
        return new RunIdentity(id, at.ToUniversalTime());
    }
}

public enum SlotKind { Exclusive, Batch }

/// locks\slot-<k>.txt: the harness process that holds batch slot k and the run folder it named.
public sealed record SlotRecord(int Slot, RunIdentity Holder, string RunFolder);

/// The slots of the harness (design-parallel-rig.md section 4). Slot 0 is the exclusive slot: harness.lock held with
/// FileShare.None, today's RunLock. Batch slot k (1 or 2) is a shared hold of harness.lock plus locks\slot-<k>.lock
/// held with FileShare.None. A harness build from before the slots takes harness.lock the old way, so it counts as
/// exclusive.
public static class RunSlots
{
    public const int FirstPort = 30512;
    public const int LastPort = 30531;
    private const int PortsPerBatchSlot = 10;

    public static string Name(int slot) =>
        slot == 0 ? "exclusive" : "batch" + slot.ToString(CultureInfo.InvariantCulture);

    /// The UDP ports a run of the slot scans: the exclusive slot keeps today's 30512 to 30531, batch slot k takes ten
    /// of them, so no two runs can pick one port.
    public static (int First, int Last) Ports(int slot) => slot == 0
        ? (FirstPort, LastPort)
        : (FirstPort + (slot - 1) * PortsPerBatchSlot, FirstPort + slot * PortsPerBatchSlot - 1);

    /// Section 4.2: with concurrentRuns 2, a run of a rig scenario whose instances are both batch takes a batch slot,
    /// unless the scenario is in Scenarios.ExclusiveNames or the run asked for --exclusive. Everything else (windowed,
    /// --mixed, replay-twice, hosted, replay, seed, clean, prepare-build) and every run with concurrentRuns 1 is
    /// exclusive.
    public static SlotKind KindFor(HarnessConfig config, string scenario, LaunchMode modeA, LaunchMode modeB,
        bool exclusive) =>
        config.ConcurrentRuns >= 2 && Scenarios.AllNames.Contains(scenario) && modeA == LaunchMode.Batch
        && modeB == LaunchMode.Batch && !Scenarios.ExclusiveNames.Contains(scenario) && !exclusive
            ? SlotKind.Batch
            : SlotKind.Exclusive;

    /// Takes a slot of the kind, trying every lock once, so no order of attempts can deadlock. Null with the refusal
    /// line when none is free.
    public static SlotHold? TryTake(RunLayout layout, SlotKind kind, int concurrentRuns, out string? refusal)
    {
        refusal = null;
        if (kind == SlotKind.Exclusive)
        {
            var exclusive = RunLock.TryAcquire(layout.LockPath);
            if (exclusive != null) return new SlotHold(0, layout, exclusive);
            refusal = $"another run holds harness.lock ({layout.LockPath})";
            return null;
        }

        var shared = LockFile.TryShared(layout.LockPath);
        if (shared == null)
        {
            refusal = $"refused: an exclusive run holds harness.lock ({layout.LockPath})";
            return null;
        }

        for (var slot = 1; slot <= concurrentRuns; slot++)
        {
            var own = LockFile.TryExclusive(layout.SlotLockPath(slot));
            if (own != null) return new SlotHold(slot, layout, shared, own);
        }

        shared.Dispose();
        var runs = concurrentRuns.ToString(CultureInfo.InvariantCulture);
        refusal = $"refused: every batch slot is held (concurrentRuns={runs})";
        return null;
    }

    /// The record of batch slot k; null when there is none or it cannot be read. The record of a finished run stays
    /// until the next holder of the slot overwrites it, so a reader checks its holder (RunIdentity.IsAlive).
    public static SlotRecord? ReadRecord(RunLayout layout, int slot)
    {
        string? text;
        try
        {
            text = SharedText.Read(layout.SlotRecordPath(slot))?.Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (text == null) return null;
        var parts = text.Split('|', 3);
        if (parts.Length < 3 || parts[2].Length == 0) return null;
        var holder = RunIdentity.Parse(parts[0], parts[1]);
        return holder == null ? null : new SlotRecord(slot, holder, parts[2]);
    }

    /// The check of `mp-harness selftest` (selftest slots ok): in a temporary root, two batch slots are taken, a third
    /// batch, the exclusive slot and today's RunLock are refused; then the exclusive slot excludes a batch. Null when
    /// every step held, else the failing line.
    public static string? SelfCheck(string root)
    {
        var layout = new RunLayout(root);
        Directory.CreateDirectory(root);
        using (var first = TryTake(layout, SlotKind.Batch, 2, out _))
        using (var second = TryTake(layout, SlotKind.Batch, 2, out _))
        {
            if (first?.Slot != 1 || second?.Slot != 2) return "selftest slots failed: two batch slots were not taken";
            using (var third = TryTake(layout, SlotKind.Batch, 2, out _))
                if (third != null) return "selftest slots failed: a third batch slot was taken";
            using (var exclusive = TryTake(layout, SlotKind.Exclusive, 2, out _))
                if (exclusive != null) return "selftest slots failed: the exclusive slot was taken beside a batch slot";
            using (var today = RunLock.TryAcquire(layout.LockPath))
                if (today != null) return "selftest slots failed: harness.lock was taken beside a batch slot";
        }

        using (var exclusive = TryTake(layout, SlotKind.Exclusive, 2, out _))
        {
            if (exclusive == null)
                return "selftest slots failed: the exclusive slot was not taken once the batch slots were free";
            using var batch = TryTake(layout, SlotKind.Batch, 2, out _);
            if (batch != null) return "selftest slots failed: a batch slot was taken beside the exclusive slot";
        }

        // A run reads the other run's pid file while that run appends to it (PidFile.Add): both go through.
        var pids = Path.Combine(root, "pids");
        try
        {
            using (new FileStream(pids, FileMode.Append, FileAccess.Write, FileShare.Read))
                PidFile.Read(pids);
            using (new FileStream(pids, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                File.AppendAllText(pids, "");
        }
        catch (IOException e)
        {
            return $"selftest slots failed: a pid file was not read and appended to at once ({e.Message})";
        }

        return null;
    }
}

/// A held slot. Released in reverse order of taking.
public sealed class SlotHold : IDisposable
{
    private readonly RunLayout layout;
    private readonly IDisposable[] held;

    internal SlotHold(int slot, RunLayout layout, params IDisposable[] held)
    {
        Slot = slot;
        this.layout = layout;
        this.held = held;
    }

    /// 0 for the exclusive slot, else the batch slot.
    public int Slot { get; }

    public string Name => RunSlots.Name(Slot);

    /// The tag of a batch run's folder (runs\<utc>-s<k>-<scenario>); null for the exclusive slot.
    public string? Tag => Slot == 0 ? null : "s" + Slot.ToString(CultureInfo.InvariantCulture);

    public (int First, int Last) Ports => RunSlots.Ports(Slot);

    /// Writes locks\slot-<k>.txt, one line pid|startUtc|runFolder, right after the run folder exists. The exclusive
    /// slot keeps no record. Status and the guard read it; nothing locks it.
    public void NameRun(RunIdentity self, string runDir)
    {
        if (Slot == 0) return;
        Directory.CreateDirectory(layout.LocksDir);
        File.WriteAllText(layout.SlotRecordPath(Slot), self.Text + "|" + runDir + "\n");
    }

    public void Dispose()
    {
        for (var i = held.Length - 1; i >= 0; i--) held[i].Dispose();
    }
}

/// locks\seed-<name>.lock (section 9): a reader opens it for reading with FileShare.Read, a writer with FileShare.None.
/// So two runs never write the same seed, and no run replaces a seed that a live run reads.
public sealed class SeedLock : IDisposable
{
    private readonly FileStream stream;

    private SeedLock(string seed, bool writer, FileStream stream)
    {
        Seed = seed;
        Writer = writer;
        this.stream = stream;
    }

    public string Seed { get; }
    public bool Writer { get; }

    public static SeedLock? TryRead(RunLayout layout, string seed) =>
        LockFile.TryShared(layout.SeedLockPath(seed)) is { } s ? new SeedLock(seed, false, s) : null;

    public static SeedLock? TryWrite(RunLayout layout, string seed) =>
        LockFile.TryExclusive(layout.SeedLockPath(seed)) is { } s ? new SeedLock(seed, true, s) : null;

    public static string Refusal(string seed) => $"refused: seed {seed} is in use by another run";

    public void Dispose() => stream.Dispose();
}

/// The seed locks of one run. A name it reads and writes is held by the writer lock only: Write turns the run's own
/// reader into the writer. Names compare ignoring case, as Windows file names do.
public sealed class SeedLocks(RunLayout layout) : IDisposable
{
    private readonly List<SeedLock> held = new();

    /// Null when held, else the refusal line.
    public string? Read(string seed)
    {
        if (Find(seed) != null) return null;
        var taken = SeedLock.TryRead(layout, seed);
        if (taken == null) return SeedLock.Refusal(seed);
        held.Add(taken);
        return null;
    }

    /// Null when held, else the refusal line.
    public string? Write(string seed)
    {
        var own = Find(seed);
        if (own is { Writer: true }) return null;
        if (own != null)
        {
            held.Remove(own);
            own.Dispose();
        }

        var taken = SeedLock.TryWrite(layout, seed);
        if (taken == null) return SeedLock.Refusal(seed);
        held.Add(taken);
        return null;
    }

    private SeedLock? Find(string seed) =>
        held.FirstOrDefault(l => string.Equals(l.Seed, seed, StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        for (var i = held.Count - 1; i >= 0; i--) held[i].Dispose();
        held.Clear();
    }
}

/// What a rig run holds with concurrentRuns 2 (section 5): its slot and the locks of the seeds it reads and writes,
/// from the top of Rig.Run until after its verdict, so a seed the run writes is written under its writer lock.
public sealed class RunHold : IDisposable
{
    private readonly SeedLocks seeds;

    private RunHold(SlotHold slot, SeedLocks seeds)
    {
        Slot = slot;
        this.seeds = seeds;
    }

    public SlotHold Slot { get; }

    /// The slot of the kind and the reader lock of the input seed; null with the refusal line when either is taken.
    public static RunHold? Take(RunLayout layout, SlotKind kind, int concurrentRuns, string inputSeed,
        out string? refusal)
    {
        var slot = RunSlots.TryTake(layout, kind, concurrentRuns, out refusal);
        if (slot == null) return null;
        var hold = new RunHold(slot, new SeedLocks(layout));
        refusal = hold.seeds.Read(inputSeed);
        if (refusal == null) return hold;
        hold.Dispose();
        return null;
    }

    /// The writer lock of the seed the run writes; null when held, else the refusal line.
    public string? LockWrittenSeed(string seed) => seeds.Write(seed);

    public void Dispose()
    {
        seeds.Dispose();
        Slot.Dispose();
    }
}
