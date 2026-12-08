namespace Multiplayer.Common.Multifaction;

/// <summary>
/// When the daily repair of a colony's ritual obligations runs (v0.1.3, IDEO-4). A colony from a game older than the
/// fix has no Scarification or Blinding obligations until a member event. The repair calls vanilla's Notify_GameStarted
/// for the colony's ideos at one fixed tick of each game day of the colony's own map clock, so every PC runs it at the
/// same map tick on the same state, and a PC that joins later by a join point repeats the same schedule. Nothing is kept
/// between calls: a second call on an unchanged colony adds nothing.
/// </summary>
public static class RitualRepairRule
{
    public const int DayTicks = 60000;

    public const int RepairOffset = 30000;

    public static bool IsRepairTick(int mapTicks) => mapTicks > 0 && mapTicks % DayTicks == RepairOffset;
}
