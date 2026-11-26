namespace Tests;

/// <summary>A thread safe log sink for fixtures whose code under test runs on other threads.</summary>
public sealed class LogCapture
{
    private readonly object sync = new();
    private readonly List<string> lines = [];

    public void Add(string line)
    {
        lock (sync)
        {
            lines.Add(line);
            Monitor.PulseAll(sync);
        }
    }

    public List<string> Snapshot()
    {
        lock (sync) return [..lines];
    }

    /// <summary>True as soon as at least count lines contain text; false after timeout.</summary>
    public bool WaitFor(string text, TimeSpan timeout, int count = 1)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (sync)
        {
            while (true)
            {
                if (lines.Count(l => l.Contains(text)) >= count) return true;
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return false;
                Monitor.Wait(sync, left);
            }
        }
    }
}
