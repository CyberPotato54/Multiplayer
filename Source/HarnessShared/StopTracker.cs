namespace Multiplayer.Harness.Shared;

/// <summary>One stop of the client's timer: the timer it stood at, when the stand began, how long it lasted and whether
/// a long event ran in any frame of it.</summary>
public sealed record StopRecord(int Timer, double StartSeconds, double Seconds, bool LongEvent);

/// <summary>Finds the stretches in which the timer of a playing client does not advance. A stop is the time between two
/// timer advances when it is at least MinSeconds; a gap between two frames counts as a stand. The driver calls Observe
/// once per frame while the client plays.</summary>
public sealed class StopTracker
{
    public const double MinSeconds = 0.5;

    private readonly double minSeconds;
    private bool started;
    private int standTimer;
    private double standStart;
    private bool standLongEvent;

    public StopTracker(double minSeconds = MinSeconds)
    {
        this.minSeconds = minSeconds;
    }

    /// <summary>A frame at realSeconds with the client's timer. When the timer differs from the stand's timer, the
    /// stand ends and a record comes back if it lasted long enough.</summary>
    public StopRecord? Observe(double realSeconds, int timer, bool longEvent)
    {
        if (!started)
        {
            Begin(realSeconds, timer, longEvent);
            return null;
        }
        standLongEvent |= longEvent;
        if (timer == standTimer)
            return null;
        var record = Make(realSeconds);
        Begin(realSeconds, timer, false);
        return record;
    }

    /// <summary>Ends the open stand at realSeconds and returns its record when it is long enough. A second call without
    /// an Observe between gives null.</summary>
    public StopRecord? Close(double realSeconds)
    {
        if (!started)
            return null;
        var record = Make(realSeconds);
        started = false;
        return record;
    }

    /// <summary>The next Observe starts fresh, so a reload or a rejoin does not count as one long stand.</summary>
    public void Reset()
    {
        started = false;
    }

    private void Begin(double realSeconds, int timer, bool longEvent)
    {
        started = true;
        standTimer = timer;
        standStart = realSeconds;
        standLongEvent = longEvent;
    }

    private StopRecord? Make(double realSeconds)
    {
        var seconds = realSeconds - standStart;
        return seconds >= minSeconds ? new StopRecord(standTimer, standStart, seconds, standLongEvent) : null;
    }
}
