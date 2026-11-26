using FluentAssertions;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

[TestFixture]
public class PlanVariablesTest
{
    private static readonly Dictionary<string, string> Binds = new()
    {
        ["caravan"] = "812",
        ["cargo1"] = "901",
        ["cargo2"] = "902",
        ["aFaction"] = "11",
        ["bMap"] = "3",
        ["cargo-1"] = "7",
    };

    [Test]
    public void Substitute_ReplacesAWholeArgument()
    {
        PlanText.Substitute("$caravan", Binds).Should().Be("812");
    }

    [Test]
    public void Substitute_ReplacesNamesInsideColonAndCommaLists()
    {
        PlanText.Substitute("$cargo1:5,$cargo2:5", Binds).Should().Be("901:5,902:5");
    }

    [Test]
    public void Substitute_KeepsATokenWithoutADollarSign()
    {
        PlanText.Substitute("caravan", Binds).Should().Be("caravan");
        PlanText.Substitute("12,34", Binds).Should().Be("12,34");
        PlanText.Substitute("", Binds).Should().Be("");
    }

    [Test]
    public void Substitute_ThrowsForAnUnboundNameAndNamesIt()
    {
        var act = () => PlanText.Substitute("$missing", Binds);
        act.Should().Throw<KeyNotFoundException>().Where(e => e.Message.Contains("missing"));
    }

    [Test]
    public void Substitute_ThrowsForTheUnboundNameInTheMiddleOfAList()
    {
        var act = () => PlanText.Substitute("$cargo1:5,$nope:5", Binds);
        act.Should().Throw<KeyNotFoundException>().Where(e => e.Message.Contains("nope"));
    }

    [Test]
    public void Substitute_LeavesACapitalNameAsItIs()
    {
        PlanText.Substitute("$Bad", Binds).Should().Be("$Bad");
    }

    [Test]
    public void Substitute_ReadsANameWithCapitalsAfterItsFirstLetter()
    {
        PlanText.Substitute("$aFaction", Binds).Should().Be("11");
        PlanText.Substitute("$bMap", Binds).Should().Be("3");
    }

    [Test]
    public void Substitute_AllowsAHyphenInAName()
    {
        PlanText.Substitute("$cargo-1", Binds).Should().Be("7");
    }

    [Test]
    public void Substitute_KeepsAnEmptyNameDollarAsItIs()
    {
        PlanText.Substitute("$", Binds).Should().Be("$");
        PlanText.Substitute("$:5", Binds).Should().Be("$:5");
    }

    [TestCase("caravan")]
    [TestCase("cargo-1")]
    [TestCase("a1")]
    [TestCase("aFaction")]
    [TestCase("pod1Allowed")]
    public void IsBindName_AcceptsANameThatStartsLowerCase(string name)
    {
        PlanText.IsBindName(name).Should().BeTrue();
    }

    [TestCase("A")]
    [TestCase("")]
    [TestCase("a_b")]
    [TestCase("a b")]
    [TestCase("a$")]
    [TestCase("Bad")]
    public void IsBindName_RefusesTheRest(string name)
    {
        PlanText.IsBindName(name).Should().BeFalse();
    }
}
