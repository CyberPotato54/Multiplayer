namespace Multiplayer.Harness;

/// <summary>The thresholds of the feel figures (solo sessions plan, section 4). They are proposals for the lead and
/// report-only: a miss writes a `feel:` finding and keeps the result. The rig is batch mode on one PC with no
/// rendering, so each figure is a floor for a player's PC.</summary>
public static class FeelThresholds
{
    /// <summary>M1, M2, M3: one stop of the in-player. A join pass on the rig took 0.67 s and 2.9 s for worlds of 0.2
    /// and 1.1 MB, and the owner's hosted autosaves paused about 3 s, so 5 s leaves room.</summary>
    public const double StopSeconds = 5;

    /// <summary>M1: all stops of the in-player around one join. A join starts no join point on a standalone server,
    /// so the stops come from the world send and from the wait for a replaying joiner.</summary>
    public const double JoinStopSumSeconds = 8;

    /// <summary>M1: the span after the joiner's `playing` event in which a stop still counts for its join, because a
    /// joiner more than 90 ticks behind holds the clock until the wait rule skips it.</summary>
    public const double JoinTailSeconds = 30;

    /// <summary>M3: stops at join points as a share of playing time in any hour. Freezes take 2 to 8 percent of an
    /// evening at 5 players, so 2 players should sit lower.</summary>
    public const double StopShare = 0.03;

    /// <summary>M3: an hour with less playing time than this is too short to give a share.</summary>
    public const double ShareMinPlayingSeconds = 600;

    /// <summary>M4: timer ticks a second over a 10-minute window without stops. Batch runs measured 57.2 to 57.3, and
    /// 0.9 of 60 is 54.</summary>
    public const double TimerRateMin = 54;

    /// <summary>M4: the length of the rate window. Autosaves come every 88 to 175 s at speed 3, so 10 minutes holds
    /// several, and the median over the windows without a stop gives the steady timer rate.</summary>
    public static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(10);

    /// <summary>M4: the windows needed in a rate window for a median. Readings come about every 10 s, so three windows
    /// are about 30 s of play, enough that one slow window does not set the median.</summary>
    public const int RateWindowMinReadings = 3;

    /// <summary>M5: a return after a quit save loads a small world, and rig joins took 2.4 to 3.7 s.</summary>
    public const double JoinAfterQuitSaveSeconds = 20;

    /// <summary>M5: a joiner that replays a stretch adds its catch-up, about 1,000 simulated ticks a second.</summary>
    public const double JoinAfterReplaySeconds = 60;

    /// <summary>M5: in the soak the last hour's median join may be this factor over the first hour's, plus the
    /// constant below, so a slow drift shows and noise does not.</summary>
    public const double JoinGrowthFactor = 1.5;

    /// <summary>M5: the constant of the growth rule. A first-hour median of 2 s would otherwise allow only 3 s, which
    /// one slow disk read exceeds.</summary>
    public const double JoinGrowthSeconds = 5;

    /// <summary>M6: the in-player's stop during the other's stall, `waitSeconds` (20) plus 2 s, the skip rule's own
    /// delay.</summary>
    public const double StallStopSeconds = 22;

    /// <summary>M6: the stalled client's catch-up after a 40 s stall. A plain replay simulates about 1,000 ticks a
    /// second and the client is about 1,200 behind, so 2 to 3 s plus the start.</summary>
    public const double CatchUpSeconds = 15;

    /// <summary>M7: a world of this size is flagged. The 32 MiB packet cap refused 36.8 and 51.6 MB worlds.</summary>
    public const long WorldBytesFlag = 16L * 1024 * 1024;

    /// <summary>M7: the packet cap, for the hours-to-cap figure.</summary>
    public const long WorldBytesCap = 32L * 1024 * 1024;

    /// <summary>M7: the timer ticks of an hour at the nominal 60 a second.</summary>
    public const int TicksPerHour = 216000;

    /// <summary>M8: the hold must reach the server within PassOverTicks (300) plus 60.</summary>
    public const int HoldLeakTicks = 360;

    /// <summary>M9: a process's late median over its early median. The reload leak's residual growth is open on
    /// purpose, so 1.25 flags a regression and not the known residue.</summary>
    public const double MemoryLeakRatio = 1.25;

    /// <summary>M9: the last hour's baseline median over the first hour's.</summary>
    public const double MemoryGrowthRatio = 1.25;

    /// <summary>M9: the server's memory. It held 77 to 118 MB in S0 runs; the container budget is an assumption.
    /// </summary>
    public const long ServerBytes = 512L * 1024 * 1024;
}
