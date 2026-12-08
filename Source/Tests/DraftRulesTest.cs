using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>The window's hidden current def (M-1) and its stale draft (M-6).</summary>
[TestFixture]
public class DraftRulesTest
{
    private sealed class FakeDef
    {
        public bool ListVisible;
    }

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void AHiddenDefIsListedForTheLengthOfTheDrawAndHiddenAgainAfterIt()
    {
        var def = new FakeDef();
        var seen = false;
        RaisedFlag.Run(() => def.ListVisible, v => def.ListVisible = v, () => seen = def.ListVisible);
        seen.Should().BeTrue();
        def.ListVisible.Should().BeFalse();
    }

    [Test]
    public void AVisibleDefStaysVisibleAndAThrowStillRestores()
    {
        var def = new FakeDef { ListVisible = true };
        RaisedFlag.Run(() => def.ListVisible, v => def.ListVisible = v, () => 0);
        def.ListVisible.Should().BeTrue();

        var hidden = new FakeDef();
        var act = () => RaisedFlag.Run(() => hidden.ListVisible, v => hidden.ListVisible = v, () => (int)(object)"x");
        act.Should().Throw<InvalidCastException>();
        hidden.ListVisible.Should().BeFalse();
    }

    [Test]
    public void TheWindowListsTheCurrentDefOnlyAndOnlyWhenItIsHidden()
    {
        var body = Squash(ClientSource.Method("Factions/ColonyDifficultyWindow.cs", "ColonyDifficultyWindow", "DoWindowContents").ToString());
        body.Should().Contain("RaisedFlag.Run(()=>shown.listVisible,v=>shown.listVisible=v");
        // The def that is shown is the colony's saved one, not the draft's.
        body.Should().Contain("varshown=current.def;");
    }

    [Test]
    public void ADraftIsStaleWhenAnyOfTheThreeObjectsChanged()
    {
        object a = new(), b = new(), c = new(), other = new();
        var basis = new DraftBasis(a, b, c);
        basis.IsStale(a, b, c).Should().BeFalse();
        basis.IsStale(other, b, c).Should().BeTrue();
        basis.IsStale(a, other, c).Should().BeTrue();
        basis.IsStale(a, b, other).Should().BeTrue();
    }

    [Test]
    public void TheWindowKeepsTheBasisShowsTheLineAndHoldsApplyUntilReset()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Factions/ColonyDifficultyWindow.cs")));
        text.Should().Contain("basis=newDraftBasis(current.def,current.difficultyDef,current.difficulty);");
        var body = Squash(ClientSource.Method("Factions/ColonyDifficultyWindow.cs", "ColonyDifficultyWindow", "DoWindowContents").ToString());
        body.Should().Contain("basis.IsStale(current.def,current.difficultyDef,current.difficulty)");
        body.Should().Contain("ColonyDifficultyTexts.ChangedElsewhere");
        body.Should().Contain("varcanApply=verdict.Allowed&&differs&&!stale;");
        ColonyDifficultyTexts.ChangedElsewhere.Should().NotBeNullOrWhiteSpace().And.NotContain("—");
    }
}
