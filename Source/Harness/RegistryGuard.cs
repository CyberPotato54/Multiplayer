using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Multiplayer.Harness;

public interface IUnityPrefsStore
{
    IReadOnlyDictionary<string, uint> ReadDwords();
    void WriteDword(string name, uint value);
    void DeleteValue(string name);
}

/// The DWORD values of one key under HKCU. A missing key reads as empty.
[SupportedOSPlatform("windows")]
public sealed class WindowsUnityPrefsStore(string subKey) : IUnityPrefsStore
{
    public IReadOnlyDictionary<string, uint> ReadDwords()
    {
        var values = new Dictionary<string, uint>();
        using var key = Registry.CurrentUser.OpenSubKey(subKey);
        if (key == null) return values;
        foreach (var name in key.GetValueNames())
        {
            if (key.GetValueKind(name) != RegistryValueKind.DWord) continue;
            if (key.GetValue(name) is int raw) values[name] = unchecked((uint)raw);
        }

        return values;
    }

    public void WriteDword(string name, uint value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKey);
        key.SetValue(name, unchecked((int)value), RegistryValueKind.DWord);
    }

    public void DeleteValue(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey, true);
        key?.DeleteValue(name, false);
    }
}

public sealed record RegistryOutcome(IReadOnlyList<string> Changed, bool Restored, string Note);

/// Snapshots the game's Unity DWORDs before a run and puts back what the run changed (G35, deviation 19). With a
/// session (concurrentRuns 2) Begin and End run under locks\registry.lock and the marker stays while another run of
/// the session lives (design-parallel-rig.md section 6); without one the class is today's.
public sealed class RegistryGuard(IUnityPrefsStore store, string pendingPath, RegistrySession? session = null)
{
    private string? snapshotPath;

    /// The older snapshot that Begin wrote back, when an earlier run died before End.
    public string? RestoredPending { get; private set; }

    /// The snapshot of a live run of the session that Begin wrote back and adopted (registryJoined in run.txt).
    public string? Joined { get; private set; }

    /// An older snapshot that the pending marker names is the baseline of a run that died before End. It is written
    /// back first, whatever else runs, and the new run keeps it as its own baseline, so no run's values stay behind.
    /// False only with a session whose registry.lock stayed held for RegistrySession.LockWait; nothing changed then.
    public bool Begin(string snapshotPath)
    {
        if (session == null)
        {
            BeginUnlocked(snapshotPath, false);
            return true;
        }

        using var held = session.WaitForLock();
        if (held == null) return false;
        var others = session.LiveOthers();
        BeginUnlocked(snapshotPath, others.Count > 0);
        session.Write(others.Append(session.Self));
        return true;
    }

    /// Today's Begin. With a live run of the session the marker names that run's snapshot, which is the session's
    /// baseline: it is written back and adopted as Joined, not as a dead run's RestoredPending.
    private void BeginUnlocked(string snapshotPath, bool othersLive)
    {
        this.snapshotPath = snapshotPath;
        RestoredPending = null;
        Joined = null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(snapshotPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var older = ReadPendingPath();
        if (older != null && File.Exists(older) && !SamePath(older, snapshotPath))
        {
            var baseline = ReadSnapshot(older);
            WriteSnapshot(snapshotPath, baseline);
            Differences(baseline, store.ReadDwords(), out var toRestore, out var toDelete);
            PutBack(baseline, toRestore, toDelete);
            Differences(baseline, store.ReadDwords(), out var stillWrong, out var stillAdded);
            if (othersLive) Joined = older;
            else if (stillWrong.Count == 0 && stillAdded.Count == 0) RestoredPending = older;
        }
        else WriteSnapshot(snapshotPath, store.ReadDwords());

        File.WriteAllText(pendingPath, snapshotPath + "\n");
    }

    /// Puts back what the run changed and deletes what it added, whether or not a foreign game ran. A run that sees
    /// the owner's game stops its instances and ends at once (A63), so the values are the ones the instances left.
    /// foreignGameSeen is true when a RimWorld outside the root ran at Begin, at a poll or now; it only adds to the note.
    /// With a session every run restores at its end, and the marker goes only with the last live run of the session:
    /// every member's baseline is the same values, so a restore by any of them puts the owner's values back.
    public RegistryOutcome End(bool foreignGameSeen)
    {
        if (snapshotPath == null) throw new InvalidOperationException("End without Begin");
        if (session == null) return Restore(foreignGameSeen, false);

        using var held = session.WaitForLock();
        if (held == null)
        {
            var alone = Restore(foreignGameSeen, true);
            return alone with { Note = alone.Note + "; registry lock not taken" };
        }

        var others = session.LiveOthers();
        var outcome = Restore(foreignGameSeen, others.Count > 0);
        session.Write(others);
        return others.Count == 0
            ? outcome
            : outcome with
            {
                Note = outcome.Note + $"; the session stays open for {string.Join(", ", others.Select(m => m.Slot))}"
            };
    }

    private RegistryOutcome Restore(bool foreignGameSeen, bool keepMarker)
    {
        var snapshot = ReadSnapshot(snapshotPath!);
        var changed = Differences(snapshot, store.ReadDwords(), out var toRestore, out var toDelete);
        if (changed.Count == 0)
        {
            if (!keepMarker) DeletePending();
            return new RegistryOutcome(changed, false, "unchanged");
        }

        PutBack(snapshot, toRestore, toDelete);
        Differences(snapshot, store.ReadDwords(), out var stillWrong, out var stillAdded);
        if (stillWrong.Count == 0 && stillAdded.Count == 0)
        {
            if (!keepMarker) DeletePending();
            var note = $"restored {toRestore.Count + toDelete.Count} values";
            if (foreignGameSeen) note += "; the owner's game ran during the run";
            return new RegistryOutcome(changed, true, note);
        }

        return new RegistryOutcome(changed, false,
            $"restore failed: {string.Join(", ", stillWrong.Concat(stillAdded))}");
    }

    private void PutBack(IReadOnlyDictionary<string, uint> snapshot, List<string> toRestore, List<string> toDelete)
    {
        foreach (var name in toRestore) store.WriteDword(name, snapshot[name]);
        foreach (var name in toDelete) store.DeleteValue(name);
    }

    /// "name=value" lines, split at the last '='.
    public static IReadOnlyDictionary<string, uint> ReadSnapshot(string path)
    {
        var values = new Dictionary<string, uint>();
        if (!File.Exists(path)) return values;
        foreach (var line in File.ReadAllLines(path))
        {
            var split = line.LastIndexOf('=');
            if (split <= 0) continue;
            if (uint.TryParse(line.AsSpan(split + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                values[line.Substring(0, split)] = value;
        }

        return values;
    }

    public static void WriteSnapshot(string path, IReadOnlyDictionary<string, uint> values)
    {
        var lines = values.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Key + "=" + p.Value.ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
    }

    /// Differing and missing values in toRestore (names to write back), added ones in toDelete; all in the lines.
    private static List<string> Differences(IReadOnlyDictionary<string, uint> snapshot,
        IReadOnlyDictionary<string, uint> live, out List<string> toRestore, out List<string> toDelete)
    {
        var lines = new List<string>();
        toRestore = new List<string>();
        toDelete = new List<string>();
        foreach (var pair in snapshot.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!live.TryGetValue(pair.Key, out var now))
            {
                lines.Add($"{pair.Key} is missing (was {pair.Value})");
                toRestore.Add(pair.Key);
            }
            else if (now != pair.Value)
            {
                lines.Add($"{pair.Key} is {now} (was {pair.Value})");
                toRestore.Add(pair.Key);
            }
        }

        foreach (var name in live.Keys.Where(n => !snapshot.ContainsKey(n)).OrderBy(n => n, StringComparer.Ordinal))
        {
            lines.Add($"{name} added");
            toDelete.Add(name);
        }

        return lines;
    }

    private string? ReadPendingPath()
    {
        try
        {
            if (!File.Exists(pendingPath)) return null;
            var text = File.ReadAllText(pendingPath).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (IOException) { return null; }
    }

    private void DeletePending()
    {
        try { File.Delete(pendingPath); }
        catch (IOException) { }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}

/// One line of locks\registry.session: slot|pid|startUtc|runFolder, the run's harness process and its run folder.
public sealed record SessionMember(string Slot, RunIdentity Holder, string RunFolder)
{
    public string Line => Slot + "|" + Holder.Text + "|" + RunFolder;

    public static SessionMember? Parse(string line)
    {
        var parts = line.Split('|', 4);
        if (parts.Length < 4 || parts[0].Length == 0 || parts[3].Length == 0) return null;
        var holder = RunIdentity.Parse(parts[1], parts[2]);
        return holder == null ? null : new SessionMember(parts[0], holder, parts[3]);
    }
}

/// The registry session of two runs at once (design-parallel-rig.md section 6.2): the runs between their registry
/// Begin and End, and the lock that serialises every Begin and End.
public sealed class RegistrySession(string lockPath, string sessionPath, SessionMember self, IProcessTable processes,
    IClock clock, TimeSpan step)
{
    /// How long a run waits for registry.lock, in steps on the rig clock.
    public static readonly TimeSpan LockWait = TimeSpan.FromSeconds(30);

    public SessionMember Self => self;

    public static RegistrySession For(RunLayout layout, SessionMember self, IProcessTable processes, IClock clock,
        TimeSpan step) =>
        new(layout.RegistryLockPath, layout.RegistrySessionPath, self, processes, clock, step);

    /// registry.lock, tried once a step until LockWait has passed on the clock; null when it stayed held.
    internal RunLock? WaitForLock()
    {
        var deadline = clock.UtcNow + LockWait;
        while (true)
        {
            var held = RunLock.TryAcquire(lockPath);
            if (held != null || clock.UtcNow >= deadline) return held;
            clock.Sleep(step);
        }
    }

    /// Under the lock: the members other than this run that live, in the file's order. A dead member is dropped.
    internal IReadOnlyList<SessionMember> LiveOthers() =>
        Members().Where(m => m != self && IsLive(m)).ToList();

    /// Under the lock: replaces the session file; no member removes it.
    internal void Write(IEnumerable<SessionMember> members)
    {
        var lines = members.Select(m => m.Line).ToList();
        if (lines.Count == 0)
        {
            try { File.Delete(sessionPath); }
            catch (IOException) { }
            return;
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(sessionPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(sessionPath, string.Join("\n", lines) + "\n");
    }

    /// The members the session file lists; lines that do not parse are left out.
    public IReadOnlyList<SessionMember> Members() => Read(sessionPath);

    public static IReadOnlyList<SessionMember> Read(string sessionPath)
    {
        try
        {
            var text = SharedText.Read(sessionPath);
            if (text == null) return Array.Empty<SessionMember>();
            return text.Split('\n').Select(l => SessionMember.Parse(l.TrimEnd('\r'))).OfType<SessionMember>().ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<SessionMember>();
        }
    }

    /// Section 6.3: a member lives while its harness process runs, or while a row of its run folder's pid file matches
    /// a live process (same image, start time within 1 s: the Cleaner.Clean rule). The second part keeps the session
    /// open while the games of a killed harness still run and can still write the key.
    public static bool IsLive(SessionMember member, IProcessTable processes)
    {
        if (member.Holder.IsAlive(processes)) return true;
        foreach (var row in PidFile.Read(Path.Combine(member.RunFolder, "pids")))
        {
            var process = processes.ById(row.Pid);
            if (process?.ImagePath != null && process.StartTimeUtc != null
                && string.Equals(process.ImagePath, row.ImagePath, StringComparison.OrdinalIgnoreCase)
                && (process.StartTimeUtc.Value - row.StartTimeUtc).Duration() <= TimeSpan.FromSeconds(1))
                return true;
        }

        return false;
    }

    private bool IsLive(SessionMember member) => IsLive(member, processes);
}
