namespace Multiplayer.Common;

/// <summary>Which clock a spawned pawn's tick stamps were written under.</summary>
public enum StampLeg
{
    /// <summary>Nothing to rebase.</summary>
    None,
    /// <summary>The pawn was taken out of the world pawns: its stamps are on the world clock.</summary>
    FromWorld,
    /// <summary>The pawn was despawned from another live map: its stamps are on that map's clock.</summary>
    FromMap,
}

/// <summary>
/// When TimestampFixer rebases a pawn at its spawn. Each map counts its own ticks, so a pawn that leaves a map and
/// spawns on another one (portal, skip, gravship) carries stamps of the old clock. The world leg wins: a pawn that was
/// in the world last had its stamps moved to the world clock when it got there (a lastMap left over from before is
/// stale), and shifting it by both legs would move it twice. A pawn whose old map is gone, or that spawns back on the
/// map it left, is not shifted; the caller clears the flags in every case but a respawn after load.
/// </summary>
public static class StampRebaseRule
{
    public static StampLeg Decide(bool respawningAfterLoad, bool takenOutOfWorld, int lastMap, int newMapId,
        bool oldMapExists)
    {
        if (respawningAfterLoad) return StampLeg.None;
        if (takenOutOfWorld) return StampLeg.FromWorld;
        if (lastMap != -1 && lastMap != newMapId && oldMapExists) return StampLeg.FromMap;
        return StampLeg.None;
    }

    /// <summary>The shift that moves a stamp from the old clock to the new one.</summary>
    public static int Offset(int oldClockTicks, int newClockTicks) => newClockTicks - oldClockTicks;
}
