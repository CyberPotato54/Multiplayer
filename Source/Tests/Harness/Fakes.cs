using Multiplayer.Harness;

namespace Tests;

/// One recorded start: what the runner was asked for and the names it removes from the inherited environment (D8).
public sealed record StartRecord(string Exe, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string> Env,
    IReadOnlyList<string> Remove, string? WorkingDir);

public sealed class FakeChild : IChildProcess
{
    private static int nextId = 41000;

    private readonly object gate = new();

    public FakeChild(string imagePath = "/fake/child", DateTime? startTimeUtc = null)
    {
        Id = Interlocked.Increment(ref nextId);
        ImagePath = imagePath;
        StartTimeUtc = startTimeUtc ?? new DateTime(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc);
    }

    public int Id { get; }
    public string ImagePath { get; }
    public DateTime StartTimeUtc { get; }
    public bool HasExited { get; private set; }
    public int? ExitCode { get; private set; }
    public bool Killed { get; private set; }
    public List<string> Stdin { get; } = new();
    public string? AppliedPriority { get; private set; }
    public long AppliedAffinity { get; private set; }

    /// Lines to emit synchronously from WriteLine for the given stdin line.
    public Func<string, IEnumerable<string>>? OnStdin { get; set; }

    /// Called when Kill runs, before the exit.
    public Action? OnKill { get; set; }

    public event Action<string, bool>? OutputLine;

    public void WriteLine(string line)
    {
        lock (gate) Stdin.Add(line);
        if (OnStdin == null) return;
        foreach (var text in OnStdin(line).ToList()) Emit(text, false);
    }

    public void Emit(string text, bool isError) => OutputLine?.Invoke(text, isError);

    public void Exit(int code)
    {
        HasExited = true;
        ExitCode = code;
    }

    public void Apply(string priority, long affinity)
    {
        AppliedPriority = priority;
        AppliedAffinity = affinity;
    }

    /// Returns HasExited at once without waiting.
    public bool WaitForExit(TimeSpan timeout) => HasExited;

    public void Kill()
    {
        OnKill?.Invoke();
        Killed = true;
        Exit(-1);
    }

    public void Dispose() { }
}

public sealed class FakeProcessRunner(Func<string, IReadOnlyList<string>, FakeChild> decide) : IProcessRunner
{
    public List<StartRecord> Starts { get; } = new();

    /// Optional: the rig tests use it to journal starts.
    public Action<StartRecord>? OnStart { get; set; }

    public IChildProcess Start(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> env,
        string? workingDir)
    {
        var record = new StartRecord(exe, args.ToList(), new Dictionary<string, string>(env.ToDictionary(p => p.Key, p => p.Value)),
            ProcessRunner.RemoveList(exe), workingDir);
        Starts.Add(record);
        OnStart?.Invoke(record);
        return decide(exe, args);
    }
}

public sealed class FakeProcessTable : IProcessTable
{
    public List<ProcessInfo> Processes { get; } = new();
    public List<int> Killed { get; } = new();

    /// The ids whose Kill call fails although the process is listed.
    public HashSet<int> KillRefused { get; } = new();

    /// One entry per read, such as "named:RimWorldWin64" and "id:42", so a test can assert which reads a path makes.
    public List<string> Reads { get; } = new();

    /// Runs inside every Named and ById call, before the list is read (tests move events between two rig reads).
    public Action? OnRead { get; set; }

    public IReadOnlyList<ProcessInfo> Named(string name)
    {
        Reads.Add("named:" + name);
        OnRead?.Invoke();
        return Processes.Where(p => ProcessNames.Same(name, p.Name)).ToList();
    }

    public ProcessInfo? ById(int id)
    {
        Reads.Add("id:" + id);
        OnRead?.Invoke();
        return Processes.FirstOrDefault(p => p.Id == id);
    }

    public bool Kill(int id)
    {
        if (KillRefused.Contains(id)) return false;
        var found = Processes.RemoveAll(p => p.Id == id) > 0;
        if (found) Killed.Add(id);
        return found;
    }
}

public sealed class FakeClock : IClock
{
    public const int MaxSleeps = 100000;

    public DateTime UtcNow { get; private set; } = new(2026, 11, 15, 9, 30, 0, DateTimeKind.Utc);
    public TimeSpan LocalOffset { get; set; } = TimeSpan.FromHours(1);
    public DateTime LocalNow => DateTime.SpecifyKind(UtcNow + LocalOffset, DateTimeKind.Local);
    public int Sleeps { get; private set; }

    /// Called after the clock advanced; a rig test drives its fakes from here.
    public Action? OnSleep { get; set; }

    public void Sleep(TimeSpan duration)
    {
        if (Sleeps >= MaxSleeps) throw new TimeoutException("the rig did not finish");
        Sleeps++;
        UtcNow += duration;
        OnSleep?.Invoke();
    }
}

public sealed class FakeUnityPrefsStore : IUnityPrefsStore
{
    public Dictionary<string, uint> Values { get; } = new();

    /// Counts WriteDword calls, including ignored ones.
    public int Writes { get; private set; }

    /// When true, WriteDword changes nothing.
    public bool IgnoreWrites { get; set; }

    public IReadOnlyDictionary<string, uint> ReadDwords() => new Dictionary<string, uint>(Values);

    public void WriteDword(string name, uint value)
    {
        Writes++;
        if (!IgnoreWrites) Values[name] = value;
    }

    public void DeleteValue(string name)
    {
        Writes++;
        if (!IgnoreWrites) Values.Remove(name);
    }
}
