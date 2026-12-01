namespace Multiplayer.Common;

/// <summary>
/// BIO-5: when a newborn's naming time is over. A newborn's name stays the placeholder until a player names it or this
/// says the time is over. The deadline is a tick on the clock of the context that generated or birthed the baby, which
/// is the colony map's own clock for a birth, so the caller compares it with the same clock (inside that map's tick).
/// </summary>
public static class BabyNamingRule
{
    /// <summary>
    /// True when the deadline has passed. A deadline below 0 means no naming is pending. The game's naming button is on
    /// until the deadline tick itself (ChoiceLetter_BabyBirth.Choices: disabled when the deadline is below TicksGame), so
    /// the default name is due from the first tick after it.
    /// </summary>
    public static bool IsDue(int deadline, int ticksGame) => deadline >= 0 && deadline < ticksGame;
}
