using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class DifficultyRangesTest
{
    [Test]
    public void ThreatScaleAllows0To5()
    {
        DifficultyRanges.Check("threatScale", 0f).Should().BeNull();
        DifficultyRanges.Check("threatScale", 1.5f).Should().BeNull();
        DifficultyRanges.Check("threatScale", 5f).Should().BeNull();
    }

    [TestCase(5.01f)]
    [TestCase(-0.01f)]
    [TestCase(100f)]
    public void ThreatScaleRefusesOutsideTheRange(float value)
    {
        DifficultyRanges.Check("threatScale", value).Should().Be(ColonyDifficultyTexts.OutOfRangeFor("threatScale"));
    }

    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    [TestCase(float.NegativeInfinity)]
    public void NotFiniteIsOutOfRange(float value)
    {
        DifficultyRanges.Check("threatScale", value).Should().NotBeNull();
        DifficultyRanges.Check("cropYieldFactor", value).Should().NotBeNull();
        DifficultyRanges.Check("aFieldTheTableDoesNotHave", value).Should().NotBeNull();
    }

    [Test]
    public void AFieldNotInTheTableHasNoRange()
    {
        DifficultyRanges.TryGet("minThreatPointsRangeCeiling", out _).Should().BeFalse();
        DifficultyRanges.Check("minThreatPointsRangeCeiling", 9999f).Should().BeNull();
    }

    [Test]
    public void TheBoundsAreTheOnesTheVanillaPickerDraws()
    {
        // Copied by hand from StorytellerUI.DrawCustomLeft and DrawCustomRight (RimWorld 1.6.4871), widened to the
        // union with Dialog_AnomalySettings for the Anomaly dials (see EveryRangeIsTheUnionOfBothPickers).
        var expected = new Dictionary<string, (float, float)>
        {
            ["threatScale"] = (0f, 5f), ["wastepackInfestationChanceFactor"] = (0f, 5f),
            ["cropYieldFactor"] = (0f, 5f), ["mineYieldFactor"] = (0f, 5f), ["butcherYieldFactor"] = (0f, 5f),
            ["fishingYieldFactor"] = (0f, 5f), ["researchSpeedFactor"] = (0f, 5f), ["questRewardValueFactor"] = (0f, 5f),
            ["raidLootPointsFactor"] = (0f, 5f), ["tradePriceFactorLoss"] = (0f, 0.5f), ["maintenanceCostFactor"] = (0.01f, 1f),
            ["scariaRotChance"] = (0f, 1f), ["enemyDeathOnDownedChanceFactor"] = (0f, 1f),
            ["nomadicMineableResourcesFactor"] = (0f, 2f), ["lowPopConversionBoost"] = (1f, 5f),
            ["overrideAnomalyThreatsFraction"] = (0f, 1f), ["anomalyThreatsInactiveFraction"] = (0f, 1f),
            ["anomalyThreatsActiveFraction"] = (0f, 1f), ["studyEfficiencyFactor"] = (0f, 5f),
            ["childAgingRate"] = (1f, 6f), ["adultAgingRate"] = (1f, 6f), ["colonistMoodOffset"] = (-20f, 20f),
            ["foodPoisonChanceFactor"] = (0f, 5f), ["manhunterChanceOnDamageFactor"] = (0f, 5f),
            ["playerPawnInfectionChanceFactor"] = (0f, 5f), ["diseaseIntervalFactor"] = (0.2f, 1000f),
            ["enemyReproductionRateFactor"] = (0f, 5f), ["deepDrillInfestationChanceFactor"] = (0f, 5f),
            ["friendlyFireChanceFactor"] = (0f, 1f), ["allowInstantKillChance"] = (0f, 1f),
            ["adaptationGrowthRateFactorOverZero"] = (0f, 1f), ["adaptationEffectFactor"] = (0f, 1f),
            ["fixedWealthTimeFactor"] = (0.6f, 12f),
        };

        DifficultyRanges.All.Select(r => r.Field).Should().BeEquivalentTo(expected.Keys);
        foreach (var range in DifficultyRanges.All)
        {
            range.Min.Should().Be(expected[range.Field].Item1, range.Field);
            range.Max.Should().Be(expected[range.Field].Item2, range.Field);
        }
    }

    [Test]
    public void EveryFieldAcceptsItsOwnBoundsAndRefusesJustBeyond()
    {
        foreach (var range in DifficultyRanges.All)
        {
            DifficultyRanges.Check(range.Field, range.Min).Should().BeNull(range.Field);
            DifficultyRanges.Check(range.Field, range.Max).Should().BeNull(range.Field);
            DifficultyRanges.Check(range.Field, range.Max + 0.01f).Should().NotBeNull(range.Field);
            DifficultyRanges.Check(range.Field, range.Min - 0.01f).Should().NotBeNull(range.Field);
        }
    }

    [Test]
    public void ARoundedStoredValueIsNotRefusedForTheLastBit()
    {
        // The slider stores 12 over a whole number, so 12 / 20 must pass.
        DifficultyRanges.Check("fixedWealthTimeFactor", 12f / 20f).Should().BeNull();
        DifficultyRanges.Check("fixedWealthTimeFactor", 12f / 1f).Should().BeNull();
    }

    [Test]
    public void NamesAreUnique()
    {
        DifficultyRanges.All.Select(r => r.Field).Should().OnlyHaveUniqueItems();
    }

    [Test]
    public void TheFlagsAreTheYesOrNoDialsOfThePickerAndDoNotOverlapTheSliders()
    {
        DifficultyRanges.Flags.Should().OnlyHaveUniqueItems();
        DifficultyRanges.Flags.Should().HaveCount(16);
        DifficultyRanges.Flags.Should().Contain(["classicMortars", "allowBigThreats", "noBabiesOrChildren", "fixedWealthMode"]);
        DifficultyRanges.Flags.Should().NotIntersectWith(DifficultyRanges.All.Select(r => r.Field));
    }

    [Test]
    public void EveryRangeIsTheUnionOfTheGamesTwoPickers()
    {
        // RimWorld 1.6.4871. A range narrower than a picker refuses an honest player; one wider lets a value in that no
        // picker can produce. The transformed sliders are listed by the value they store.
        DifficultyDecompile.Pickers.Select(b => b.Field).Should().BeEquivalentTo(DifficultyRanges.All.Select(r => r.Field));
        foreach (var bounds in DifficultyDecompile.Pickers)
        {
            DifficultyRanges.TryGet(bounds.Field, out var range).Should().BeTrue(bounds.Field);
            var min = Math.Min(bounds.PickerMin, bounds.DialogMin ?? bounds.PickerMin);
            var max = Math.Max(bounds.PickerMax, bounds.DialogMax ?? bounds.PickerMax);
            range.Min.Should().Be(min, bounds.Field);
            range.Max.Should().Be(max, bounds.Field);
        }
    }

    [Test]
    public void TheAnomalyDialogsLowestValuesAreNotRefused()
    {
        // Dialog_AnomalySettings lets a new world's active threats go to 0 (the in-game picker stops at 0.1).
        DifficultyRanges.Check("anomalyThreatsActiveFraction", 0f).Should().BeNull();
        DifficultyRanges.Check("anomalyThreatsActiveFraction", 0.05f).Should().BeNull();
        DifficultyRanges.Check("anomalyThreatsInactiveFraction", 0f).Should().BeNull();
        DifficultyRanges.Check("overrideAnomalyThreatsFraction", 0f).Should().BeNull();
    }

    [Test]
    public void EveryValueABuiltInDifficultyCanHoldIsInsideItsRange()
    {
        // The class's initial value of every dial, then each value the game's own difficulty defs set (RimWorld
        // 1.6.4871).
        foreach (var f in DifficultyDecompile.Saved.Where(f => f.Type == "float" && DifficultyRanges.TryGet(f.Name, out _)))
        {
            var value = float.Parse(f.Initial.TrimEnd('f'), System.Globalization.CultureInfo.InvariantCulture);
            DifficultyRanges.Check(f.Name, value).Should().BeNull($"the initial value of {f.Name}");
        }

        DifficultyDecompile.BuiltInDefs.Keys.Should().BeEquivalentTo("Peaceful", "Easy", "Medium", "Rough", "Hard", "Extreme");
        foreach (var (def, values) in DifficultyDecompile.BuiltInDefs)
        foreach (var (field, value) in values)
        {
            DifficultyRanges.TryGet(field, out _).Should().BeTrue($"{def} sets {field}, which has no range");
            DifficultyRanges.Check(field, value).Should().BeNull($"{def}.{field} = {value}");
        }
    }
}
