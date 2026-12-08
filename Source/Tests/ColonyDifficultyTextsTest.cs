using System.Reflection;
using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class ColonyDifficultyTextsTest
{
    private static IEnumerable<(string name, string text)> Constants() =>
        typeof(ColonyDifficultyTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (f.Name, (string)f.GetRawConstantValue()!));

    [Test]
    public void TheDesignTextsAreExact()
    {
        ColonyDifficultyTexts.Title.Should().Be("Colony difficulty");
        ColonyDifficultyTexts.DayWord.Should().Be("day");
        ColonyDifficultyTexts.LineFormat.Should().Be("Storyteller: {0}. Difficulty: {1}.");
        ColonyDifficultyTexts.CustomFormat.Should().Be("Custom, threat {0}");
        ColonyDifficultyTexts.OpenButton.Should().Be("Colony difficulty");
        ColonyDifficultyTexts.AdminOpenButton.Should().Be("Admin: change");
        ColonyDifficultyTexts.ApplyFormat.Should().Be("Apply to {0}");
        ColonyDifficultyTexts.ResetButton.Should().Be("Reset my changes");
        ColonyDifficultyTexts.WorldDefaultButton.Should().Be("Edit the world default");
        ColonyDifficultyTexts.LockCheckbox.Should().Be("Lock colony difficulty");
        ColonyDifficultyTexts.NotYours.Should().Be("That colony is not yours.");
        ColonyDifficultyTexts.NothingChanged.Should().Be("Nothing changed.");
        ColonyDifficultyTexts.ChangedByFormat.Should().Be("{0} changed the difficulty of {1}: {2}.");
        ColonyDifficultyTexts.UnknownPlayer.Should().Be("A player");
        ColonyDifficultyTexts.RefusedLogFormat.Should()
            .Be("Colony difficulty: refused a command from faction {0}: {1}");
        ColonyDifficultyTexts.AppliedLogFormat.Should().Be("Colony difficulty: {0} now has {1}, {2}.");
    }

    [Test]
    public void NoTextHasAnEmDashOrAnEnDash()
    {
        foreach (var (name, text) in Constants())
            text.Should().NotContain("—", name).And.NotContain("–", name);
    }

    [Test]
    public void EveryFormatTakesItsPlaceholders()
    {
        foreach (var (name, text) in Constants().Where(c => c.name.EndsWith("Format") || c.name is "LineTip" or "OutOfRange" or "WorldDefaultNote"))
            string.Format(text, "a", "b", "c").Should().NotContain("{", name);
    }

    [Test]
    public void LineReadsLikeTheDesign()
    {
        ColonyDifficultyTexts.Line("Cassandra Classic", "Rough").Should().Be("Storyteller: Cassandra Classic. Difficulty: Rough.");
        ColonyDifficultyTexts.Summary("Cassandra Classic", "Rough").Should().Be("Storyteller: Cassandra Classic. Difficulty: Rough");
    }

    [Test]
    public void CustomShowsTheThreatAsAPercent()
    {
        ColonyDifficultyTexts.Custom(150).Should().Be("Custom, threat 150%");
        ColonyDifficultyTexts.Percent(1.5f).Should().Be(150);
        ColonyDifficultyTexts.Percent(0.0051f).Should().Be(1);
        ColonyDifficultyTexts.DifficultyLabel(true, "Custom", 3.5f).Should().Be("Custom, threat 350%");
        ColonyDifficultyTexts.DifficultyLabel(false, "Rough", 3.5f).Should().Be("Rough");
    }

    [Test]
    public void ChangedNamesThePlayerWhenThereIsOne()
    {
        ColonyDifficultyTexts.Changed("Ann", "North", "Storyteller: Randy. Difficulty: Rough")
            .Should().Be("Ann changed the difficulty of North: Storyteller: Randy. Difficulty: Rough.");
        // A player who is not known (left the game) is named by the fixed word.
        ColonyDifficultyTexts.Changed(null, "North", "Storyteller: Randy. Difficulty: Rough")
            .Should().Be("A player changed the difficulty of North: Storyteller: Randy. Difficulty: Rough.");
        ColonyDifficultyTexts.Changed("  ", "North", "x").Should().Be("A player changed the difficulty of North: x.");
    }

    [Test]
    public void NamesAreCleanedAndThePlayerIsCutTo24()
    {
        ColonyDifficultyTexts.Changed("A\nB<b>", "North", "s").Should().NotContain("\n").And.NotContain("<b>");
        var long24 = new string('x', 40);
        ColonyDifficultyTexts.Changed(long24, "North", "s").Should().StartWith(new string('x', 24) + " changed");
        ColonyDifficultyTexts.LineTipFor("N\tM").Should().NotContain("\t");
    }

    [Test]
    public void TheRefusalHelpersFillTheirPlaceholders()
    {
        ColonyDifficultyTexts.Cooldown("1 day 3 hours").Should()
            .Be("You changed the dials recently. You can change them again in 1 day 3 hours.");
        ColonyDifficultyTexts.OutOfRangeFor("threatScale").Should().Be("A value is out of range: threatScale.");
        ColonyDifficultyTexts.RefusedLog(7, "That colony is not yours.").Should()
            .Be("Colony difficulty: refused a command from faction 7: That colony is not yours.");
        ColonyDifficultyTexts.RefusedMessage(ColonyDifficultyTexts.OutOfRangeFor("threatScale")).Should()
            .Be("Colony difficulty was not changed. A value is out of range: threatScale.");
        ColonyDifficultyTexts.AppliedLog("North", "Randy", "Rough").Should().Be("Colony difficulty: North now has Randy, Rough.");
        ColonyDifficultyTexts.ApplyLabel("North").Should().Be("Apply to North");
        ColonyDifficultyTexts.LineTipFor("North").Should()
            .Be("Raids and quests on the map of North follow these dials. Other colonies keep their own.");
        ColonyDifficultyTexts.WorldDefaultNoteFor("Storyteller: A. Difficulty: B").Should().StartWith("New colonies start from the world default: Storyteller: A. Difficulty: B.");
    }
}
