using System.Globalization;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The pure rules of the pocket map row (v0.1.3, ANO-12 and its clock: a pocket map, made inside a tick or a command with nobody to set its
/// speed, starts at its source map's speed, on its source map's clock and with its source map's game start tick, so its hour and season equal
/// the source's). The read keys `pocket-speed` and `pocket-clock` read the newest pocket map and the map it came from.
/// </summary>
public static class PocketRows
{
    /// <summary>The reading of `pocket-speed`: `none` without a pocket map; else `<pocket>/<source>`, the TimeSpeed names of the pocket
    /// map's desired speed and of its source map's (`Superfast/Superfast`, `Paused/Paused`, `Paused/Superfast` for a pocket map that
    /// started paused under a running source, `-` for a source that is gone).</summary>
    public static string SpeedText(string? pocket, string? source) =>
        pocket == null ? "none" : pocket + "/" + (source ?? "-");

    /// <summary>The TimeSpeed number the plan's speed steps use, as the game names it.</summary>
    public static string SpeedWord(int speed) => speed switch { 0 => "Paused", 1 => "Normal", 2 => "Fast", 3 => "Superfast", 4 => "Ultrafast", _ => "Unknown" };

    /// <summary>The reading of `pocket-clock`: `ticks=<delta>,date=<delta>`, the pocket map's clock minus its source's and its absolute
    /// tick (game start tick plus map clock: what its hour and season read) minus its source's; `same` for a delta of zero. No pocket
    /// map reads `none`.</summary>
    public static string ClockText(bool found, int pocketTicks, int sourceTicks, long pocketStart, long sourceStart)
    {
        if (!found)
            return "none";
        string Delta(long d) => d == 0 ? "same" : d.ToString(CultureInfo.InvariantCulture);
        return "ticks=" + Delta((long)pocketTicks - sourceTicks) + ",date=" +
               Delta(pocketStart + pocketTicks - (sourceStart + sourceTicks));
    }

    /// <summary>What a pocket map that follows its source reads.</summary>
    public const string Same = "ticks=same,date=same";
}
