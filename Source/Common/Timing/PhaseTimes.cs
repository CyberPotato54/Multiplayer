using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>The named phases of one autosave or join point, in the order they were measured.</summary>
public sealed class PhaseTimes
{
    private readonly List<KeyValuePair<string, double>> phases = new();

    public IReadOnlyList<KeyValuePair<string, double>> Phases => phases;

    public double TotalMs
    {
        get
        {
            var sum = 0.0;
            foreach (var p in phases) sum += p.Value;
            return sum;
        }
    }

    public void Add(string phase, double ms) => phases.Add(new KeyValuePair<string, double>(phase, ms));

    /// <summary>Adds the time from startTimestamp to now as a phase and returns now, the start of the next phase.</summary>
    public long Lap(string phase, long startTimestamp)
    {
        var now = TimingClock.Timestamp();
        Add(phase, TimingClock.Ms(startTimestamp, now));
        return now;
    }
}
