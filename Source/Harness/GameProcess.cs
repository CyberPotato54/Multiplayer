using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness;

/// One game instance as a child process. Its events come from the plan folder's events.log, its signals go to the
/// plan folder's signals.txt; its stdout and stderr are discarded.
public sealed class GameProcess : IDisposable
{
    private readonly LogTail events;
    private readonly string signalsPath;

    private GameProcess(InstanceSpec spec, IChildProcess child, string harnessDir, LogTail events)
    {
        Spec = spec;
        Child = child;
        signalsPath = Path.Combine(harnessDir, "signals.txt");
        this.events = events;
    }

    public InstanceSpec Spec { get; }
    public IChildProcess Child { get; }
    public int BadLines { get; private set; }

    /// resumeEvents: a restarted role whose plan names the same events.log; the tail starts at the file's end, taken
    /// before the new process runs, so the old process's lines are never read again.
    public static GameProcess Start(IProcessRunner runner, LaunchProfile profile, InstanceSpec spec, PidFile pids,
        string priority, long affinity, bool resumeEvents = false)
    {
        var harnessDir = Path.GetDirectoryName(spec.PlanPath) ?? ".";
        var tail = new LogTail(Path.Combine(harnessDir, "events.log"), resumeEvents);
        var child = runner.Start(profile.Executable, profile.Arguments(spec), new Dictionary<string, string>(),
            Path.GetDirectoryName(profile.Executable));
        pids.Add(spec.Role, child);
        child.Apply(priority, affinity);
        return new GameProcess(spec, child, harnessDir, tail);
    }

    /// The new lines of events.log; a line that does not parse is counted in BadLines.
    public IReadOnlyList<HarnessEvent> ReadEvents()
    {
        var result = new List<HarnessEvent>();
        foreach (var line in events.ReadNew())
        {
            if (line.Length == 0) continue;
            if (EventLine.TryParse(line, out var e)) result.Add(e);
            else BadLines++;
        }

        return result;
    }

    public void Signal(string name)
    {
        var dir = Path.GetDirectoryName(signalsPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.AppendAllText(signalsPath, name + "\n");
    }

    public void Dispose() => Child.Dispose();
}
