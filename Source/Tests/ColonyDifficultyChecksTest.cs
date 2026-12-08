using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The checks at the top of Apply and AdminApply: a missing part, a storyteller that the picker does not list, and a def that is
/// not the object the def database holds under its name. Every client reaches the same verdict from the same arguments, so the
/// check reads only its arguments and the def database. The real <c>ColonyDifficultyChecks</c> is compiled against stand-ins of
/// the defs and <c>DefDatabase</c>.
/// </summary>
[TestFixture]
public class ColonyDifficultyChecksTest
{
    private const string Stubs = """
        using System.Collections.Generic;
        namespace RimWorld
        {
            public class Faction { }
            public class StorytellerDef { public string defName; public bool listVisible = true; public List<object> comps = new List<object>(); }
            public class DifficultyDef { public string defName; }
            public class Difficulty { }
        }
        namespace Verse
        {
            public static class DefDatabase<T> where T : class
            {
                public static Dictionary<string, T> all = new Dictionary<string, T>();
                public static T GetNamedSilentFail(string defName)
                {
                    T result;
                    return defName != null && all.TryGetValue(defName, out result) ? result : null;
                }
            }
        }
        """;

    private static Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.Compile("ColonyDifficultyChecksUnderTest", ["Factions/ColonyDifficultyChecks.cs"], Stubs,
            typeof(DifficultyRanges).Assembly.Location, mscorlib);
    }

    private static Type T(string ns, string name) => asm.GetType(ns + "." + name)!;

    private static object Make(string name, string? defName, bool listVisible = true)
    {
        var o = Activator.CreateInstance(T("RimWorld", name))!;
        o.GetType().GetField("defName")!.SetValue(o, defName);
        o.GetType().GetField("listVisible")?.SetValue(o, listVisible);
        return o;
    }

    private static System.Collections.IDictionary Database(string def) =>
        (System.Collections.IDictionary)T("Verse", "DefDatabase`1").MakeGenericType(T("RimWorld", def)).GetField("all")!.GetValue(null)!;

    private object colony = null!, teller = null!, dif = null!, values = null!;

    [SetUp]
    public void Reset()
    {
        Database("StorytellerDef").Clear();
        Database("DifficultyDef").Clear();
        colony = Activator.CreateInstance(T("RimWorld", "Faction"))!;
        teller = Make("StorytellerDef", "Cassandra");
        dif = Make("DifficultyDef", "Rough");
        values = Activator.CreateInstance(T("RimWorld", "Difficulty"))!;
        Database("StorytellerDef").Add("Cassandra", teller);
        Database("DifficultyDef").Add("Rough", dif);
    }

    private string? Problem(object? c, object? t, object? d, object? v, object? current = null, bool multifaction = true) =>
        (string?)asm.GetType("Multiplayer.Client.Factions.ColonyDifficultyChecks")!.GetMethod("Problem")!
            .Invoke(null, [multifaction, c, t, d, v, current]);

    [Test]
    public void AGameWithoutColoniesRefusesEveryCommandWhateverItsArguments()
    {
        Problem(colony, teller, dif, values, multifaction: false).Should().Be(ColonyDifficultyTexts.NotMultifaction);
        Problem(null, null, null, null, multifaction: false).Should().Be(ColonyDifficultyTexts.NotMultifaction);
        Problem(colony, teller, dif, values, multifaction: true).Should().BeNull();
    }

    [Test]
    public void AGoodCommandHasNoProblem() => Problem(colony, teller, dif, values).Should().BeNull();

    [Test]
    public void AMissingPartIsRefused()
    {
        Problem(null, teller, dif, values).Should().Be(ColonyDifficultyTexts.IncompleteCommand);
        Problem(colony, null, dif, values).Should().Be(ColonyDifficultyTexts.IncompleteCommand);
        Problem(colony, teller, null, values).Should().Be(ColonyDifficultyTexts.IncompleteCommand);
        Problem(colony, teller, dif, null).Should().Be(ColonyDifficultyTexts.IncompleteCommand);
    }

    [Test]
    public void AStorytellerThatIsNotListedIsRefusedEvenWhenTheDatabaseHoldsIt()
    {
        var hidden = Make("StorytellerDef", "Hidden", listVisible: false);
        Database("StorytellerDef").Add("Hidden", hidden);
        Problem(colony, hidden, dif, values).Should().Be(ColonyDifficultyTexts.StorytellerNotListed);
    }

    [Test]
    public void AChangeToAHiddenStorytellerIsRefusedFromAListedOneAndFromAnotherHiddenOne()
    {
        var hidden = Make("StorytellerDef", "Hidden", listVisible: false);
        var otherHidden = Make("StorytellerDef", "OtherHidden", listVisible: false);
        Database("StorytellerDef").Add("Hidden", hidden);
        Database("StorytellerDef").Add("OtherHidden", otherHidden);
        Problem(colony, hidden, dif, values, teller).Should().Be(ColonyDifficultyTexts.StorytellerNotListed);
        Problem(colony, hidden, dif, values, otherHidden).Should().Be(ColonyDifficultyTexts.StorytellerNotListed);
    }

    [Test]
    public void AColonyKeepsItsOwnHiddenStorytellerAndMayChangeItsDialsUnderIt()
    {
        var hidden = Make("StorytellerDef", "Hidden", listVisible: false);
        Database("StorytellerDef").Add("Hidden", hidden);
        Problem(colony, hidden, dif, values, hidden).Should().BeNull();
    }

    [Test]
    public void TheCurrentHiddenStorytellerIsNoExceptionToTheOtherChecks()
    {
        var hidden = Make("StorytellerDef", "Hidden", listVisible: false);
        hidden.GetType().GetField("comps")!.SetValue(hidden, null);
        Database("StorytellerDef").Add("Hidden", hidden);
        Problem(colony, hidden, dif, values, hidden).Should().Be(ColonyDifficultyTexts.UnknownDef);

        var twin = Make("StorytellerDef", "Hidden", listVisible: false);
        Problem(colony, twin, dif, values, twin).Should().Be(ColonyDifficultyTexts.UnknownDef);
    }

    [Test]
    public void AStorytellerWithoutCompsIsRefusedBecauseNotifyDefChangedWouldThrowAfterTheAssignment()
    {
        var broken = Make("StorytellerDef", "Broken");
        broken.GetType().GetField("comps")!.SetValue(broken, null);
        Database("StorytellerDef").Add("Broken", broken);
        Problem(colony, broken, dif, values).Should().Be(ColonyDifficultyTexts.UnknownDef);
    }

    [Test]
    public void ADefThatIsNotTheDatabasesObjectIsRefused()
    {
        // The same name, another object (a def that a sender made up or a stale copy).
        var twin = Make("StorytellerDef", "Cassandra");
        Problem(colony, twin, dif, values).Should().Be(ColonyDifficultyTexts.UnknownDef);
        Problem(colony, Make("StorytellerDef", "Nobody"), dif, values).Should().Be(ColonyDifficultyTexts.UnknownDef);
        Problem(colony, teller, Make("DifficultyDef", "Rough"), values).Should().Be(ColonyDifficultyTexts.UnknownDef);
        Problem(colony, teller, Make("DifficultyDef", null), values).Should().Be(ColonyDifficultyTexts.UnknownDef);
    }

    [Test]
    public void TheVerdictDoesNotDependOnAnythingButTheArguments()
    {
        var text = File.ReadAllText(ClientSource.File("Factions/ColonyDifficultyChecks.cs"));
        text.Should().NotContain("Rand.").And.NotContain("DateTime").And.NotContain("Faction.OfPlayer")
            .And.NotContain("Find.").And.NotContain("Multiplayer.session").And.NotContain("Multiplayer.WorldComp");
    }

    [TestCase("Apply", "colony")]
    [TestCase("AdminApply", "target")]
    public void TheCheckIsTheFirstThingTheMethodDoesAndRefusesWithOneWarning(string method, string colonyName)
    {
        var body = ClientSource.Method("Factions/ColonyDifficulty.cs", "ColonyDifficulty", method).Body!;
        var first = body.Statements[0];
        var text = string.Concat(first.ToString().Where(c => !char.IsWhiteSpace(c)));
        text.Should().Contain($"ColonyDifficultyChecks.Problem(MultifactionOn(),{colonyName},def,difficultyDef,values,CurrentDef({colonyName}))");
        text.Should().Contain("Refuse(").And.Contain("return;");
        first.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(i => i.Expression.ToString() == "Refuse").Should().Be(1);

        // Before the normaliser and before any assignment or world read.
        var checkEnd = first.Span.End;
        var normalize = body.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => i.Expression.ToString() == "Normalize");
        normalize.SpanStart.Should().BeGreaterThan(checkEnd);
        body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(a => a.SpanStart < checkEnd).Should().BeEmpty();
        body.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => i.SpanStart < checkEnd)
            .Select(i => i.Expression.ToString()).Should().BeEquivalentTo(["ColonyDifficultyChecks.Problem", "MultifactionOn", "CurrentDef", "Refuse"]);
    }

    [Test]
    public void TheRegistrationsKeepTheirCancel()
    {
        var text = File.ReadAllText(ClientSource.File("Syncing/Game/SyncMethods.cs"));
        text.Split("CancelIf(ColonyDifficulty.RefusesIncompleteCommand)").Length.Should().Be(3);
    }
}
