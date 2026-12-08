namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The speed a new map starts at (ANO-12). A pocket map (the labyrinth, the metal hell, an undercave) is made inside a tick
/// or a command, and nobody is placed to set its speed, so a map that came up paused stood still until a player viewed it.
/// A pocket map starts at the speed of the map it came from, and a source that is paused gives a paused pocket map. Every
/// other new map keeps the paused start: a new colony or a founded settlement waits for its owner. The speeds are
/// the game's TimeSpeed values as bytes, so this file needs no game type.
/// </summary>
public static class PocketMapSpeedRule
{
    public static byte StartSpeed(bool isPocket, byte? sourceSpeed, byte paused) =>
        isPocket && sourceSpeed.HasValue ? sourceSpeed.Value : paused;
}

/// <summary>
/// The clock a new map starts on (fix round, M10). A map generated inside a tick or a command starts at the latest clock of
/// the other maps, which for a pocket map is usually ahead of its source. A pawn that walks from a map into
/// its pocket map (JobDriver_EnterPortal: DeSpawn, then Spawn) does not pass through the world, and the pocket map should
/// read the same clock as the source at that moment. A pocket map therefore starts on its source's clock; any other map, and a pocket map whose
/// source is unknown, start as before. The shared start holds only at creation: afterwards the two clocks drift apart with
/// every difference in rate (each map has its own speed, pause and nothing-happening rate). A pawn that crosses later is
/// rebased at its spawn by TimestampFixer (StampRebaseRule), and a stamp that matters is rebased where it is made
/// (PitGateCollapseClock).
/// </summary>
public static class PocketMapClockRule
{
    public static int StartTicks(bool isPocket, int? sourceTicks, int othersMax) =>
        isPocket && sourceTicks.HasValue ? sourceTicks.Value : othersMax;

    /// <summary>
    /// The game start tick that goes with <see cref="StartTicks"/> (v0.1.3 final fixes, M2). A map's hour and season are its
    /// game start tick plus its map ticks, so a pocket map that takes its source's map ticks takes its source's start tick as
    /// well and reads the source's date. The context's start tick (the world's, or the ticking map's) is only the fallback
    /// for any other map and for a pocket map whose source is unknown.
    /// </summary>
    public static int StartGameTick(bool isPocket, int? sourceGameStart, int contextGameStart) =>
        isPocket && sourceGameStart.HasValue ? sourceGameStart.Value : contextGameStart;
}
