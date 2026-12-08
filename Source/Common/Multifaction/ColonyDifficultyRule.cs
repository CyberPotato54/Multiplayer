#nullable enable
namespace Multiplayer.Common.Multifaction;

/// <summary>What a change needs to know, all of it synced state: the colony, the issuer, the saved mode, the saved record.</summary>
public readonly record struct ChangeFacts(bool ColonyIsReal, bool IssuerIsColony, ColonyDifficultyMode Mode,
    int? LastChangeTick, int NowTick);

/// <summary>The answer of <see cref="ColonyDifficultyRule.Check"/>. <see cref="Reason"/> is empty when the change is allowed.</summary>
public readonly record struct ChangeVerdict(bool Allowed, string Reason);

/// <summary>
/// The rule of a colony's own change of its dials, pure. The refusals run in a fixed order and an earlier one wins: not a real
/// colony, not the issuer's colony, locked, cooldown. The admin command checks none of this.
/// </summary>
public static class ColonyDifficultyRule
{
    /// <summary>One world day of ticks.</summary>
    public const int Cooldown = 60000;

    public const int TicksPerHour = 2500;

    /// <summary>Ticks in a minute of game time shown to the player (2,500 an hour over 60 minutes, rounded up).</summary>
    public const int TicksPerMinute = 42;

    public static ChangeVerdict Check(ChangeFacts facts)
    {
        if (!facts.ColonyIsReal) return new ChangeVerdict(false, ColonyDifficultyTexts.NotAColony);
        if (!facts.IssuerIsColony) return new ChangeVerdict(false, ColonyDifficultyTexts.NotYours);
        if (facts.Mode == ColonyDifficultyMode.Locked) return new ChangeVerdict(false, ColonyDifficultyTexts.Locked);
        if (facts.LastChangeTick is { } last)
        {
            var left = TicksLeft(last, facts.NowTick);
            if (left > 0) return new ChangeVerdict(false, ColonyDifficultyTexts.Cooldown(FormatTicks(left)));
        }

        return new ChangeVerdict(true, "");
    }

    /// <summary>The ticks until the cooldown that began at <paramref name="lastChangeTick"/> is over; zero or less when it is.</summary>
    public static int TicksLeft(int lastChangeTick, int nowTick)
    {
        // A record in the future (a restored table with a clock that went back) counts as no record.
        if (lastChangeTick > nowTick) return 0;

        // Long arithmetic: a tick count never wraps in a real game, but the rule must not overflow on a test value.
        var left = (long)lastChangeTick + Cooldown - nowTick;
        return left > int.MaxValue ? int.MaxValue : (int)left;
    }

    /// <summary>
    /// "1 day 3 hours", "3 hours", "20 minutes". A day is 60,000 ticks, an hour 2,500, a minute 42 rounded up. From a day on the
    /// text gives days and whole hours, from an hour on whole hours, below that minutes.
    /// </summary>
    public static string FormatTicks(int ticks)
    {
        if (ticks < 0) ticks = 0;
        var days = ticks / Cooldown;
        var hours = ticks % Cooldown / TicksPerHour;
        if (days > 0) return hours > 0 ? Unit(days, ColonyDifficultyTexts.DayWord) + " " + Unit(hours, ColonyDifficultyTexts.HourWord)
                : Unit(days, ColonyDifficultyTexts.DayWord);
        if (hours > 0) return Unit(hours, ColonyDifficultyTexts.HourWord);
        var minutes = (ticks + TicksPerMinute - 1) / TicksPerMinute;
        return minutes >= 60 ? Unit(1, ColonyDifficultyTexts.HourWord) : Unit(minutes, ColonyDifficultyTexts.MinuteWord);
    }

    private static string Unit(int n, string unit) => ColonyDifficultyTexts.Count(n, unit);
}
