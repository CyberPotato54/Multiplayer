using Multiplayer.Common.Multifaction;

namespace Tests;

// Design-sync 2a step 1: the scenario a friend picks on the Create Faction tab lives only while a page call runs. The
// scope sets it and restores the value it found; nested calls (one page's Next opens the next page, whose PreOpen runs
// inside) keep it until the outermost call ends. The client wraps Current.Game.Scenario in this scope.
[TestFixture]
public class CreationScopeTest
{
    private string value = "world";
    private ScopedValue<string> scope = null!;

    [SetUp]
    public void SetUp()
    {
        value = "world";
        scope = new ScopedValue<string>(() => value, v => value = v);
    }

    [Test]
    public void AScopeSetsTheValueAndItsEndRestoresTheValueItFound()
    {
        using (scope.Enter("chosen"))
            Assert.That(value, Is.EqualTo("chosen"));

        Assert.That(value, Is.EqualTo("world"));
        Assert.That(scope.Depth, Is.Zero);
    }

    [Test]
    public void NestedScopesKeepTheValueUntilTheOutermostEnds()
    {
        var outer = scope.Enter("chosen");
        using (scope.Enter("chosen"))
        {
            Assert.That(value, Is.EqualTo("chosen"));
            Assert.That(scope.Depth, Is.EqualTo(2));
        }

        Assert.That(value, Is.EqualTo("chosen"), "the inner end restores nothing");
        outer.Dispose();
        Assert.That(value, Is.EqualTo("world"), "the outermost end restores what the outermost scope found");
    }

    [Test]
    public void TheOutermostEndRestoresTheFirstValueEvenWhenAnInnerScopeSawTheChosenOne()
    {
        using (scope.Enter("chosen"))
        using (scope.Enter("chosen"))
        using (scope.Enter("chosen"))
        {
        }

        Assert.That(value, Is.EqualTo("world"));
    }

    [Test]
    public void AnExceptionInsideTheScopeStillRestores()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            using (scope.Enter("chosen"))
                throw new InvalidOperationException();
        });

        Assert.That(value, Is.EqualTo("world"));
        Assert.That(scope.Depth, Is.Zero);
    }

    [Test]
    public void ALaterScopeSavesTheValueThenCurrent()
    {
        using (scope.Enter("chosen"))
        {
        }

        value = "reloaded world";
        using (scope.Enter("chosen"))
        {
        }

        Assert.That(value, Is.EqualTo("reloaded world"));
    }

    [Test]
    public void ASecondEndOfOneScopeDoesNothing()
    {
        var outer = scope.Enter("chosen");
        var inner = scope.Enter("chosen");
        inner.Dispose();
        inner.Dispose();

        Assert.That(value, Is.EqualTo("chosen"), "a repeated inner end must not end the outer scope");
        Assert.That(scope.Depth, Is.EqualTo(1));
        outer.Dispose();
        Assert.That(value, Is.EqualTo("world"));
    }

    [Test]
    public void TheScenarioNoteNamesTheWorldsScenario()
    {
        Assert.That(CreationTexts.ScenarioNote("Lost Tribe"),
            Is.EqualTo("Your scenario sets your start. The world's rules come from Lost Tribe."));
    }
}
