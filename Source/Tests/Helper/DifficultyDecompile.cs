namespace Tests;

/// <summary>
/// The fields of the game's <c>Difficulty</c>, transcribed from the decompiled class (RimWorld 1.6.4871, <c>RimWorld/Difficulty.cs</c>).
/// <see cref="Saved"/> is exactly the list of <c>Scribe_Values.Look</c> and <c>Scribe_Defs.Look</c> calls of
/// <c>Difficulty.ExposeData</c>, with the default each call passes (a value equal to it is not written and a missing node reads as
/// it) and the field's initial value. <see cref="NotSaved"/> is every other instance field. A client that loads a save builds
/// <c>new Difficulty(difficultyDef)</c>, runs <c>ExposeData</c> and so ends with the initial value of every field that is not saved.
/// Typed by hand from RimWorld/Difficulty.cs of RimWorld 1.6.4871 (no tool checks it against the decompile). When the game
/// updates, compare this list with the new decompile before anything else.
/// </summary>
internal static class DifficultyDecompile
{
    public readonly record struct Field(string Name, string Type, string LookDefault, string Initial);

    public static readonly Field[] Saved =
    [
        new("threatScale", "float", "0f", "1f"),
        new("allowBigThreats", "bool", "false", "true"),
        new("allowIntroThreats", "bool", "false", "true"),
        new("allowCaveHives", "bool", "false", "true"),
        new("peacefulTemples", "bool", "false", "false"),
        new("allowViolentQuests", "bool", "false", "true"),
        new("babiesAreHealthy", "bool", "false", "false"),
        new("noBabiesOrChildren", "bool", "false", "false"),
        new("predatorsHuntHumanlikes", "bool", "false", "true"),
        new("scariaRotChance", "float", "0f", "0f"),
        new("colonistMoodOffset", "float", "0f", "0f"),
        new("tradePriceFactorLoss", "float", "0f", "0f"),
        new("cropYieldFactor", "float", "0f", "1f"),
        new("mineYieldFactor", "float", "0f", "1f"),
        new("butcherYieldFactor", "float", "0f", "1f"),
        new("fishingYieldFactor", "float", "1f", "1f"),
        new("researchSpeedFactor", "float", "0f", "1f"),
        new("diseaseIntervalFactor", "float", "0f", "1f"),
        new("enemyReproductionRateFactor", "float", "0f", "1f"),
        new("playerPawnInfectionChanceFactor", "float", "0f", "1f"),
        new("manhunterChanceOnDamageFactor", "float", "0f", "1f"),
        new("deepDrillInfestationChanceFactor", "float", "0f", "1f"),
        new("wastepackInfestationChanceFactor", "float", "0f", "1f"),
        new("nomadicMineableResourcesFactor", "float", "1f", "1f"),
        new("foodPoisonChanceFactor", "float", "0f", "1f"),
        new("maintenanceCostFactor", "float", "0f", "1f"),
        new("enemyDeathOnDownedChanceFactor", "float", "0f", "1f"),
        new("adaptationGrowthRateFactorOverZero", "float", "0f", "1f"),
        new("adaptationEffectFactor", "float", "0f", "1f"),
        new("questRewardValueFactor", "float", "0f", "1f"),
        new("raidLootPointsFactor", "float", "1f", "1f"),
        new("allowTraps", "bool", "true", "true"),
        new("allowTurrets", "bool", "true", "true"),
        new("allowMortars", "bool", "true", "true"),
        new("classicMortars", "bool", "true", "false"),
        new("allowExtremeWeatherIncidents", "bool", "true", "true"),
        new("fixedWealthMode", "bool", "false", "false"),
        new("fixedWealthTimeFactor", "float", "1f", "1f"),
        new("friendlyFireChanceFactor", "float", "0.4f", "0.4f"),
        new("allowInstantKillChance", "float", "1f", "1f"),
        new("lowPopConversionBoost", "float", "3f", "3f"),
        new("minThreatPointsRangeCeiling", "float", "70f", "0f"),
        new("adultAgingRate", "float", "1f", "1f"),
        new("childAgingRate", "float", "4f", "4f"),
        new("unwaveringPrisoners", "bool", "false", "true"),
        new("childRaidersAllowed", "bool", "true", "false"),
        new("anomalyThreatsInactiveFraction", "float", "0.08f", "0.08f"),
        new("anomalyThreatsActiveFraction", "float", "0.3f", "0.3f"),
        new("overrideAnomalyThreatsFraction", "float?", "null", "null"),
        new("studyEfficiencyFactor", "float", "1f", "1f"),
    ];

    /// <summary>The saved def reference <c>anomalyPlaystyleDef</c> (a private field; the stand-in models it by hand).</summary>
    public const string SavedDef = "anomalyPlaystyleDef";

    /// <summary>
    /// Fields that <c>ExposeData</c> never writes: <c>childShamblersAllowed</c> (a dial of the picker, initial value true, not set
    /// by <c>CopyFrom</c> either) and the derived curve cache.
    /// </summary>
    public static readonly Field[] NotSaved =
    [
        new("childShamblersAllowed", "bool", "", "true"),
        new("minThreatPointsRangeCeilingCurveCached", "object", "", "null"),
    ];

    /// <summary>
    /// The slider bounds of the game's pickers, as the dial stores them (RimWorld 1.6.4871). <c>Picker</c> is the
    /// in-game storyteller and difficulty picker (<c>StorytellerUI.DrawCustomLeft</c> and <c>DrawCustomRight</c>);
    /// <c>Dialog</c> is the new-game Anomaly settings dialog (<c>Dialog_AnomalySettings.DoWindowContents</c>), which
    /// only has four of the dials. A built-in difficulty stores the dialog's four values, so a dial must accept the
    /// union of both. Typed by hand from the slider calls of those methods. Two sliders store a transformed value:
    /// <c>fixedWealthTimeFactor</c> is 12 over the slider (slider 1 to 20, so 0.6 to 12) and
    /// <c>diseaseIntervalFactor</c> is the reciprocal of the slider (slider 0 to 5 in steps of 0.01, a slider below
    /// 0.01 stores 10 times the cutoff 100, so 0.2 to 1000).
    /// </summary>
    public readonly record struct Bounds(string Field, float PickerMin, float PickerMax, float? DialogMin = null, float? DialogMax = null);

    public static readonly Bounds[] Pickers =
    [
        new("threatScale", 0f, 5f), new("wastepackInfestationChanceFactor", 0f, 5f),
        new("cropYieldFactor", 0f, 5f), new("mineYieldFactor", 0f, 5f), new("butcherYieldFactor", 0f, 5f),
        new("fishingYieldFactor", 0f, 5f), new("researchSpeedFactor", 0f, 5f), new("questRewardValueFactor", 0f, 5f),
        new("raidLootPointsFactor", 0f, 5f), new("tradePriceFactorLoss", 0f, 0.5f), new("maintenanceCostFactor", 0.01f, 1f),
        new("scariaRotChance", 0f, 1f), new("enemyDeathOnDownedChanceFactor", 0f, 1f),
        new("nomadicMineableResourcesFactor", 0f, 2f), new("lowPopConversionBoost", 1f, 5f),
        new("overrideAnomalyThreatsFraction", 0f, 1f, 0f, 1f),
        new("anomalyThreatsInactiveFraction", 0f, 1f, 0f, 1f),
        new("anomalyThreatsActiveFraction", 0.1f, 1f, 0f, 1f),
        new("studyEfficiencyFactor", 0f, 5f, 0f, 5f),
        new("childAgingRate", 1f, 6f), new("adultAgingRate", 1f, 6f),
        new("colonistMoodOffset", -20f, 20f), new("foodPoisonChanceFactor", 0f, 5f),
        new("manhunterChanceOnDamageFactor", 0f, 5f), new("playerPawnInfectionChanceFactor", 0f, 5f),
        new("diseaseIntervalFactor", 0.2f, 1000f), new("enemyReproductionRateFactor", 0f, 5f),
        new("deepDrillInfestationChanceFactor", 0f, 5f), new("friendlyFireChanceFactor", 0f, 1f),
        new("allowInstantKillChance", 0f, 1f), new("adaptationGrowthRateFactorOverZero", 0f, 1f),
        new("adaptationEffectFactor", 0f, 1f), new("fixedWealthTimeFactor", 0.6f, 12f),
    ];

    /// <summary>
    /// The float values the built-in <c>DifficultyDef</c>s of the game's own XML set (RimWorld 1.6.4871, Core
    /// Defs/Misc/DifficultyDefs/Difficulties.xml; no DLC defines one). A field a def does not name takes the class's
    /// initial value (<see cref="Saved"/>). The Custom def sets no value. Transcribed from that file.
    /// </summary>
    public static readonly Dictionary<string, (string Field, float Value)[]> BuiltInDefs = new()
    {
        ["Peaceful"] =
        [
            ("threatScale", 0.1f), ("colonistMoodOffset", 10.0f), ("cropYieldFactor", 1.2f),
            ("mineYieldFactor", 1.2f), ("researchSpeedFactor", 1.2f), ("diseaseIntervalFactor", 3.0f),
            ("enemyReproductionRateFactor", 0.1f), ("playerPawnInfectionChanceFactor", 0.3f),
            ("manhunterChanceOnDamageFactor", 0.25f), ("deepDrillInfestationChanceFactor", 0.0f),
            ("wastepackInfestationChanceFactor", 0.0f), ("nomadicMineableResourcesFactor", 1.0f),
            ("foodPoisonChanceFactor", 0.3f), ("maintenanceCostFactor", 1.0f),
            ("enemyDeathOnDownedChanceFactor", 0.5f), ("adaptationGrowthRateFactorOverZero", 0.0f),
            ("scariaRotChance", 0.0f), ("studyEfficiencyFactor", 2.0f),
        ],
        ["Easy"] =
        [
            ("threatScale", 0.3f), ("colonistMoodOffset", 10.0f), ("cropYieldFactor", 1.2f),
            ("mineYieldFactor", 1.2f), ("researchSpeedFactor", 1.2f), ("diseaseIntervalFactor", 2.5f),
            ("enemyReproductionRateFactor", 0.15f), ("playerPawnInfectionChanceFactor", 0.5f),
            ("deepDrillInfestationChanceFactor", 0.25f), ("wastepackInfestationChanceFactor", 0.25f),
            ("nomadicMineableResourcesFactor", 0.75f), ("foodPoisonChanceFactor", 0.5f),
            ("maintenanceCostFactor", 1.0f), ("enemyDeathOnDownedChanceFactor", 0.9f),
            ("adaptationGrowthRateFactorOverZero", 0.25f), ("scariaRotChance", 0.0f),
            ("studyEfficiencyFactor", 1.2f),
        ],
        ["Medium"] =
        [
            ("threatScale", 0.6f), ("colonistMoodOffset", 5.0f), ("cropYieldFactor", 1.0f),
            ("mineYieldFactor", 1.0f), ("researchSpeedFactor", 1.0f), ("diseaseIntervalFactor", 1.5f),
            ("enemyReproductionRateFactor", 0.5f), ("playerPawnInfectionChanceFactor", 0.75f),
            ("deepDrillInfestationChanceFactor", 0.75f), ("wastepackInfestationChanceFactor", 0.5f),
            ("nomadicMineableResourcesFactor", 0.5f), ("foodPoisonChanceFactor", 0.75f),
            ("maintenanceCostFactor", 1.0f), ("enemyDeathOnDownedChanceFactor", 1.0f),
            ("adaptationGrowthRateFactorOverZero", 0.75f), ("scariaRotChance", 0.333f),
        ],
        ["Rough"] =
        [
            ("threatScale", 1.0f), ("adaptationEffectFactor", 0.9f), ("colonistMoodOffset", 0.0f),
            ("cropYieldFactor", 1.0f), ("mineYieldFactor", 1.0f), ("researchSpeedFactor", 1.0f),
            ("diseaseIntervalFactor", 1.0f), ("enemyReproductionRateFactor", 1.0f),
            ("deepDrillInfestationChanceFactor", 1.0f), ("wastepackInfestationChanceFactor", 1.0f),
            ("nomadicMineableResourcesFactor", 0.5f), ("foodPoisonChanceFactor", 1.0f),
            ("maintenanceCostFactor", 1.0f), ("enemyDeathOnDownedChanceFactor", 1.0f),
            ("adaptationGrowthRateFactorOverZero", 1.0f), ("scariaRotChance", 0.6f),
        ],
        ["Hard"] =
        [
            ("threatScale", 1.55f), ("adaptationEffectFactor", 0.7f), ("colonistMoodOffset", -5.0f),
            ("tradePriceFactorLoss", 0.1f), ("cropYieldFactor", 0.95f), ("mineYieldFactor", 0.95f),
            ("butcherYieldFactor", 0.9f), ("fishingYieldFactor", 0.9f), ("researchSpeedFactor", 0.95f),
            ("diseaseIntervalFactor", 0.95f), ("enemyReproductionRateFactor", 1.0f),
            ("deepDrillInfestationChanceFactor", 1.1f), ("wastepackInfestationChanceFactor", 1.5f),
            ("nomadicMineableResourcesFactor", 0.5f), ("foodPoisonChanceFactor", 1.1f),
            ("maintenanceCostFactor", 1.0f), ("enemyDeathOnDownedChanceFactor", 1.0f),
            ("adaptationGrowthRateFactorOverZero", 1.0f), ("scariaRotChance", 0.742f),
            ("studyEfficiencyFactor", 0.9f),
        ],
        ["Extreme"] =
        [
            ("threatScale", 2.2f), ("adaptationEffectFactor", 0.4f), ("colonistMoodOffset", -10.0f),
            ("tradePriceFactorLoss", 0.2f), ("cropYieldFactor", 0.8f), ("mineYieldFactor", 0.8f),
            ("butcherYieldFactor", 0.8f), ("fishingYieldFactor", 0.8f), ("researchSpeedFactor", 0.9f),
            ("diseaseIntervalFactor", 0.9f), ("enemyReproductionRateFactor", 1.0f),
            ("playerPawnInfectionChanceFactor", 1.1f), ("deepDrillInfestationChanceFactor", 1.3f),
            ("wastepackInfestationChanceFactor", 2.0f), ("nomadicMineableResourcesFactor", 0.5f),
            ("foodPoisonChanceFactor", 1.2f), ("maintenanceCostFactor", 1.0f),
            ("enemyDeathOnDownedChanceFactor", 1.0f), ("adaptationGrowthRateFactorOverZero", 1.0f),
            ("scariaRotChance", 0.818f), ("studyEfficiencyFactor", 0.8f),
        ],
    };

    public static IEnumerable<string> SavedNames => Saved.Select(f => f.Name).Append(SavedDef);
}
