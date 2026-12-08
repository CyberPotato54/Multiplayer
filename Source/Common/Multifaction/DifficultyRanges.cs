#nullable enable
using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The range of every float the game's own difficulty picker edits in game, copied from the slider calls of
/// <c>StorytellerUI.DrawCustomLeft</c> and <c>DrawCustomRight</c> (RimWorld 1.6.4871). A custom difficulty that
/// arrives in a command is taken field by field and every value is checked here; a field the picker does not draw is
/// not in the table, so the command takes it from the def. Two sliders store a transformed value, and the table holds
/// the stored range: <c>fixedWealthTimeFactor</c> is stored as 12 over the slider value (slider 1 to 20),
/// <c>diseaseIntervalFactor</c> as the reciprocal of the slider value (slider 0 to 5, a slider at 0 stores 1000). The
/// game has two pickers: that one, and the new-game Anomaly settings dialog (<c>Dialog_AnomalySettings</c>: 0 to 1
/// for the three threat fractions, 0 to 5 for the study factor). A built-in difficulty stores the dialog's values, so
/// each range is the union of both pickers; the comment beside a range names the slider bounds and where they were
/// read. Every built-in <c>DifficultyDef</c> (Core Difficulties.xml) lies inside them too;
/// Tests/DifficultyRangesTest.cs checks all of this against a transcription.
/// </summary>
public static class DifficultyRanges
{
    /// <summary>Float rounding slack: a stored value such as 12 over 20 must not be refused for the last bit.</summary>
    public const float Slack = 1e-4f;

    public readonly record struct Range(string Field, float Min, float Max);

    public static readonly IReadOnlyList<Range> All = new[]
    {
        // Threats
        new Range("threatScale", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("wastepackInfestationChanceFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        // Economy
        new Range("cropYieldFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("mineYieldFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("butcherYieldFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("fishingYieldFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("researchSpeedFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("questRewardValueFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("raidLootPointsFactor", 0f, 5f), // slider 0..5, DrawCustomLeft
        new Range("tradePriceFactorLoss", 0f, 0.5f), // slider 0..0.5, DrawCustomLeft
        new Range("maintenanceCostFactor", 0.01f, 1f), // slider 0.01..1, DrawCustomLeft
        new Range("scariaRotChance", 0f, 1f), // slider 0..1, DrawCustomLeft
        new Range("enemyDeathOnDownedChanceFactor", 0f, 1f), // slider 0..1, DrawCustomLeft
        new Range("nomadicMineableResourcesFactor", 0f, 2f), // slider 0..2, DrawCustomLeft
        // Ideology
        new Range("lowPopConversionBoost", 1f, 5f), // slider 1..5, DrawCustomLeft
        // Anomaly
        new Range("overrideAnomalyThreatsFraction", 0f, 1f), // DrawCustomLeft slider 0..1, Dialog_AnomalySettings 0..1
        new Range("anomalyThreatsInactiveFraction", 0f, 1f), // DrawCustomLeft slider 0..1, Dialog_AnomalySettings 0..1
        new Range("anomalyThreatsActiveFraction", 0f, 1f), // DrawCustomLeft slider 0.1..1, Dialog_AnomalySettings 0..1
        new Range("studyEfficiencyFactor", 0f, 5f), // DrawCustomLeft slider 0..5, Dialog_AnomalySettings 0..5
        // Children (Biotech)
        new Range("childAgingRate", 1f, 6f), // slider 1..6, DrawCustomLeft
        new Range("adultAgingRate", 1f, 6f), // slider 1..6, DrawCustomLeft
        // General
        new Range("colonistMoodOffset", -20f, 20f), // slider -20..20, DrawCustomRight
        new Range("foodPoisonChanceFactor", 0f, 5f), // slider 0..5, DrawCustomRight
        new Range("manhunterChanceOnDamageFactor", 0f, 5f), // slider 0..5, DrawCustomRight
        new Range("playerPawnInfectionChanceFactor", 0f, 5f), // slider 0..5, DrawCustomRight
        new Range("diseaseIntervalFactor", 0.2f, 1000f), // 1 / slider 0..5 (slider 0 stores 1000), DrawCustomRight
        new Range("enemyReproductionRateFactor", 0f, 5f), // slider 0..5, DrawCustomRight
        new Range("deepDrillInfestationChanceFactor", 0f, 5f), // slider 0..5, DrawCustomRight
        new Range("friendlyFireChanceFactor", 0f, 1f), // slider 0..1, DrawCustomRight
        new Range("allowInstantKillChance", 0f, 1f), // slider 0..1, DrawCustomRight
        // Adaptation
        new Range("adaptationGrowthRateFactorOverZero", 0f, 1f), // slider 0..1, DrawCustomRight
        new Range("adaptationEffectFactor", 0f, 1f), // slider 0..1, DrawCustomRight
        new Range("fixedWealthTimeFactor", 0.6f, 12f), // stored 12 / slider 1..20, DrawCustomRight
    };

    /// <summary>
    /// The yes or no dials the picker draws in game (checkboxes of <c>DrawCustomLeft</c> and <c>DrawCustomRight</c>). A custom
    /// difficulty takes them from the command like the sliders; they have no range. Only fields that <c>Difficulty.ExposeData</c>
    /// saves may be listed here and in <see cref="All"/>: <c>childShamblersAllowed</c> is drawn by the picker but not saved, so it is
    /// in <see cref="Unsaved"/> instead.
    /// </summary>
    // The lists of this class that name saved and unsaved fields (Flags, All, OtherSaved, Unsaved) were typed by hand from the
    // decompiled RimWorld/Difficulty.cs (ExposeData and the field declarations) of RimWorld 1.6.4871. A game update needs them
    // compared with the new decompile again; docs/maintainer-ops.md says so. Tests/Helper/DifficultyDecompile.cs holds the same
    // transcription for the tests.
    public static readonly IReadOnlyList<string> Flags = new[]
    {
        "allowBigThreats", "allowViolentQuests", "allowIntroThreats", "predatorsHuntHumanlikes", "allowExtremeWeatherIncidents",
        "noBabiesOrChildren", "babiesAreHealthy", "childRaidersAllowed", "peacefulTemples",
        "allowCaveHives", "unwaveringPrisoners", "allowTraps", "allowTurrets", "allowMortars", "classicMortars", "fixedWealthMode",
    };

    /// <summary>The fields of <c>Difficulty</c> that the game saves and that the picker does not offer as a dial.</summary>
    public static readonly IReadOnlyList<string> OtherSaved = new[] { "minThreatPointsRangeCeiling", "anomalyPlaystyleDef" };

    /// <summary>
    /// Fields the picker draws (or the game reads) that <c>Difficulty.ExposeData</c> never saves: a client that loads a save reads
    /// the field's initial value, so a command never carries one and every object is given that value (RimWorld 1.6.4871).
    /// </summary>
    public static readonly IReadOnlyList<string> Unsaved = new[] { "childShamblersAllowed" };

    /// <summary>Fields derived from saved ones (the cached threat curve), rebuilt on every object.</summary>
    public static readonly IReadOnlyList<string> Derived = new[] { "minThreatPointsRangeCeilingCurveCached" };

    public enum FieldClass { Dial, SavedNotDial, NotSaved, Unknown }

    /// <summary>The class of a <c>Difficulty</c> field: a saved dial, saved and not a dial, not saved, or one this table does not know.</summary>
    public static FieldClass Classify(string field)
    {
        if (TryGet(field, out _) || Contains(Flags, field)) return FieldClass.Dial;
        if (Contains(OtherSaved, field)) return FieldClass.SavedNotDial;
        if (Contains(Unsaved, field) || Contains(Derived, field)) return FieldClass.NotSaved;
        return FieldClass.Unknown;
    }

    public static bool IsDerived(string field) => Contains(Derived, field);

    private static bool Contains(IReadOnlyList<string> list, string field)
    {
        foreach (var item in list)
            if (item == field) return true;

        return false;
    }

    public static bool TryGet(string field, out Range range)
    {
        foreach (var r in All)
        {
            if (r.Field != field) continue;
            range = r;
            return true;
        }

        range = default;
        return false;
    }

    /// <summary>
    /// Null when <paramref name="value"/> is allowed for <paramref name="field"/>, else the refusal text naming the field. A value
    /// that is not finite is out of range for every field, also for one that is not in the table.
    /// </summary>
    public static float Clamp(string field, float value) =>
        TryGet(field, out var range) ? Math.Min(range.Max, Math.Max(range.Min, value)) : value;

    public static string? Check(string field, float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return ColonyDifficultyTexts.OutOfRangeFor(field);
        if (!TryGet(field, out var range)) return null;
        return value < range.Min - Slack || value > range.Max + Slack ? ColonyDifficultyTexts.OutOfRangeFor(field) : null;
    }
}
