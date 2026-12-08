using System.Globalization;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The pure rule of the orbital scanner row (v0.1.3, ODY-9: the scanner's signal is stamped on the scanner's own map clock).
/// CompOrbitalScanner keeps the tick of the signal in the private field locateSignalTick, and its CompTick compares it with the
/// map's clock; the inspect string reads the same difference. The read key `scanner-signal` answers what is left on the map clock.
/// </summary>
public static class ScannerRows
{
    /// <summary>The length of the wait the game draws for a signal: 480,000 to 600,000 ticks (CompOrbitalScanner.TrackSignalDurationRangeTicks,
    /// 8 to 10 days).</summary>
    public const int SignalMinTicks = 480000, SignalMaxTicks = 600000;

    /// <summary>`none` for a thing that is not a scanner (or is gone); `unpowered` for a scanner without power (its CompTick then
    /// pushes the stamp back one tick each tick, and no signal arrives); `idle` while no signal is on its way (a stamp of 0 or
    /// less); else the ticks left on the scanner's own map clock, `locateSignalTick - mapTicks`, which is what the signal arrives
    /// after and what the inspect string shows. A stamp that was made on a clock that is not the map's reads here as the
    /// remaining time shifted by the gap between the two clocks.</summary>
    public static string SignalText(bool found, bool powered, int stamp, int mapTicks) =>
        !found ? "none" : !powered ? "unpowered" : stamp <= 0 ? "idle" : (stamp - mapTicks).ToString(CultureInfo.InvariantCulture);
}
