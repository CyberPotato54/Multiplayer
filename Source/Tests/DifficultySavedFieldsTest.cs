using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// A custom difficulty keeps only the fields that <c>Difficulty.ExposeData</c> saves: a client that loads the save reads the
/// initial value of any other field, so a command may not carry one. The saved list is transcribed from the decompile
/// (<see cref="DifficultyDecompile"/>, RimWorld 1.6.4871); the dial lists of <see cref="DifficultyRanges"/> are checked against it.
/// </summary>
[TestFixture]
public class DifficultySavedFieldsTest
{
    private static readonly string[] SavedNames = DifficultyDecompile.SavedNames.ToArray();

    [Test]
    public void TheTranscriptionHasTheFiftyOneSavedFieldsAndTheTwoUnsavedOnes()
    {
        SavedNames.Should().OnlyHaveUniqueItems().And.HaveCount(51);
        DifficultyDecompile.NotSaved.Select(f => f.Name).Should().Equal("childShamblersAllowed", "minThreatPointsRangeCeilingCurveCached");
        SavedNames.Should().NotIntersectWith(DifficultyDecompile.NotSaved.Select(f => f.Name));
    }

    [Test]
    public void EveryRangeAndEveryFlagNamesASavedField()
    {
        DifficultyRanges.All.Select(r => r.Field).Should().BeSubsetOf(SavedNames);
        DifficultyRanges.Flags.Should().BeSubsetOf(SavedNames);
    }

    [Test]
    public void NoRangeOrFlagNamesAFieldTheGameDoesNotSave()
    {
        var notSaved = DifficultyDecompile.NotSaved.Select(f => f.Name).ToArray();
        DifficultyRanges.All.Select(r => r.Field).Should().NotIntersectWith(notSaved);
        DifficultyRanges.Flags.Should().NotContain("childShamblersAllowed").And.NotIntersectWith(notSaved);
    }

    [Test]
    public void EveryFieldHasExactlyOneClass()
    {
        var dials = DifficultyRanges.All.Select(r => r.Field).Concat(DifficultyRanges.Flags).ToList();
        dials.Should().OnlyHaveUniqueItems();

        // saved dial, saved and not a dial, not saved: the three classes cover the 53 fields once.
        var savedNotDial = DifficultyRanges.OtherSaved;
        var unsaved = DifficultyRanges.Unsaved.Concat(DifficultyRanges.Derived).ToList();
        dials.Should().HaveCount(49);
        savedNotDial.Should().Equal("minThreatPointsRangeCeiling", "anomalyPlaystyleDef");
        unsaved.Should().Equal("childShamblersAllowed", "minThreatPointsRangeCeilingCurveCached");

        dials.Concat(savedNotDial).Should().BeEquivalentTo(SavedNames);
        unsaved.Should().BeEquivalentTo(DifficultyDecompile.NotSaved.Select(f => f.Name));
        dials.Concat(savedNotDial).Concat(unsaved).Should().OnlyHaveUniqueItems().And.HaveCount(53);
    }

    [TestCase("threatScale", "Dial")]
    [TestCase("classicMortars", "Dial")]
    [TestCase("minThreatPointsRangeCeiling", "SavedNotDial")]
    [TestCase("anomalyPlaystyleDef", "SavedNotDial")]
    [TestCase("childShamblersAllowed", "NotSaved")]
    [TestCase("minThreatPointsRangeCeilingCurveCached", "NotSaved")]
    [TestCase("somethingTheGameAddsLater", "Unknown")]
    public void ClassifyNamesTheClassOfAField(string field, string expected) =>
        DifficultyRanges.Classify(field).ToString().Should().Be(expected);
}
