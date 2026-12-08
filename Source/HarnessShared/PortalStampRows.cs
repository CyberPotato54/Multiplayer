using System.Globalization;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The pure rules of the row `portal-stamp` (v0.1.3, the stamp rebase of a direct map to map move: a portal, a skip, a gravship). With async
/// time every map has its own clock, so a pawn's tick stamp (here `canSleepTick`) means "this many ticks from now" only on the clock it was
/// written under. The row stamps a pawn of the source map a known distance ahead of that map's clock, moves it to a pocket map whose clock
/// has run away from the source's (a despawn and a spawn, as `JobDriver_EnterPortal` does, never through the world) and reads the stamp's
/// distance from the pawn's map clock before and after. The move is a synced debug action, so both numbers are taken inside the command, at
/// one tick, on every PC: no ticks pass between them and the two roles must read the same text.
/// </summary>
public static class PortalStampRows
{
    /// <summary>How far ahead of the source map's clock the stamp is set (ticks).</summary>
    public const int StampAhead = 100000;

    /// <summary>The smallest gap between the pocket map's clock and the source's at which the row can tell a rebase from none: a build
    /// without the fix is off by exactly the gap, so a gap this small would hide the fault among the noise of the clocks.</summary>
    public const int MinGap = 2000;

    /// <summary>What `portal-move` reads when the stamp kept its distance from the pawn's clock across the move.</summary>
    public const string Kept = "kept";

    /// <summary>The reading of `portal-move`: `none` before the move was made on this PC; `kept` when the stamp's distance from the pawn's map
    /// clock is the same after the move as before; else `off-by=<after - before>,gap=<new clock - old clock>`. A build that does not
    /// rebase a direct move reads `off-by=-<gap>,gap=<gap>`: the stamp stays on the old clock, so against the new clock it is short by
    /// the gap. The gap is in the text so the check line of a failing run names it.</summary>
    public static string MoveText(bool moved, long before, long after, long gap)
    {
        if (!moved)
            return "none";
        var shift = after - before;
        return shift == 0 ? Kept : "off-by=" + Num(shift) + ",gap=" + Num(gap);
    }

    /// <summary>The reading of `portal-raw`: `none` before the move; else `before=<n>,after=<n>,gap=<n>`. Both roles record it with
    /// the expected text `*`, so the verdict compares what each PC saw in the command.</summary>
    public static string RawText(bool moved, long before, long after, long gap) =>
        moved ? "before=" + Num(before) + ",after=" + Num(after) + ",gap=" + Num(gap) : "none";

    /// <summary>The reading of `portal-gap`: the pocket map's clock minus the source map's, a whole number; `none` without a pocket map and
    /// `gone` for a source map that does not exist.</summary>
    public static string GapText(bool pocketFound, bool sourceFound, long pocketTicks, long sourceTicks) =>
        !pocketFound ? "none" : !sourceFound ? "gone" : Num(pocketTicks - sourceTicks);

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);
}
