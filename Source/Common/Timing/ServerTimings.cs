namespace Multiplayer.Common;

/// <summary>
/// The server's timing state. <see cref="MultiplayerServer.timings"/> holds one only on a standalone server, set by
/// the ops module; a hosted game logs no timing line.
/// </summary>
public sealed class ServerTimings
{
    /// <summary>The sync opinion line (L507) comes once per this many TickNet seconds.</summary>
    public const int SummarySeconds = 60;

    public ServerTimings(long clockStopMinMs = ClockStopLog.DefaultMinLoggedMs)
    {
        Opinions = new TimingWindow(TimingClock.NowMs());
        ClockStops = new ClockStopLog(clockStopMinMs);
        SlowPasses = new SlowPassLog();
    }

    public ClockStopLog ClockStops { get; }
    public SlowPassLog SlowPasses { get; }
    public TimingWindow Opinions { get; }
}
