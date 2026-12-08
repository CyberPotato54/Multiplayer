using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// WORLD-CTX Task C3: IncidentWorker.CanFireNow and QuestScriptDef.CanRun keep one answer per worker and per def, keyed on
/// TicksGame (and the points). The colonies' storyteller turns of one world tick share that tick, so the second colony took
/// the first colony's answer. The reset that a load already does is now a method of its own, and each colony's turn on an
/// interval tick calls it first in a multifaction game. This test reads the client source and pins the wiring; the rig's
/// two-colony rows prove the behaviour.
/// </summary>
[TestFixture]
public class CanRunResetWiringTest
{
    private const string Caches = "Saving/TickCaches.cs";
    private const string Repeater = "Factions/FactionRepeater.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> Assignments(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(a => Squash(a.ToString())).ToList();

    [Test]
    public void ResetCanRun_IsPublicStaticAndWritesTheFiveMembers()
    {
        var method = ClientSource.Method(Caches, "TickCaches", "ResetCanRun");
        Assert.That(method.Modifiers.Select(m => m.Text), Is.SupersetOf(new[] { "public", "static" }));
        Assert.That(method.ParameterList.Parameters, Is.Empty);

        var assignments = Assignments(method);
        Assert.That(assignments, Is.EquivalentTo(new[]
        {
            "worker.lastCheckCanRunTick=0",
            "worker.lastCanRunResult=false",
            "def.lastCheckCanRunTick=0",
            "def.lastCheckCanRunPoints=0",
            "def.lastCanRunResult=false"
        }));
        var names = method.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text).ToList();
        Assert.That(names, Has.None.EqualTo("Worker"), "it never creates a worker");
        Assert.That(names, Does.Contain("workerInt"));
    }

    [Test]
    public void Reset_CallsResetCanRunAndNoLongerHoldsTheLoops()
    {
        var reset = ClientSource.Method(Caches, "TickCaches", "Reset");
        var calls = ClientSource.Calls(reset).Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "ResetCanRun"), Is.EqualTo(1));
        Assert.That(reset.DescendantNodes().OfType<ForEachStatementSyntax>()
            .Select(f => Squash(f.Expression.ToString())),
            Has.None.Contain("DefDatabase<IncidentDef>").And.None.Contain("DefDatabase<QuestScriptDef>"));
        Assert.That(Assignments(reset), Has.None.Contain("lastCanRunResult"));
    }

    [Test]
    public void ForTurn_IsGuardedByMultifactionAndTheIntervalTick()
    {
        var method = ClientSource.Method(Caches, "QuestVerdictTurn", "ForTurn");
        var text = Squash(method.ToString());
        Assert.That(text, Does.Contain("Multiplayer.Client==null"));
        Assert.That(text, Does.Contain("Multiplayer.game?.gameComp isnot{multifaction:true}".Replace(" ", "")));
        Assert.That(text, Does.Contain("Find.TickManager.TicksGame%1000!=0"));
        Assert.That(ClientSource.Calls(method).Select(Squash), Is.EqualTo(new[] { "TickCaches.ResetCanRun" }));
    }

    [Test]
    public void TheStorytellerTurnResetsBeforeAndAfterItRuns()
    {
        var prefix = ClientSource.Method(Repeater, "StorytellerTickPatch", "Prefix");
        var lambdas = prefix.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().Cast<LambdaExpressionSyntax>()
            .Concat(prefix.DescendantNodes().OfType<SimpleLambdaExpressionSyntax>()).ToList();
        Assert.That(lambdas, Has.Count.EqualTo(1));
        var body = lambdas[0].Body as BlockSyntax;
        Assert.That(body, Is.Not.Null, "the lambda is a block");
        Assert.That(body!.Statements, Has.Count.EqualTo(2));
        Assert.That(Squash(body.Statements[0].ToString()), Is.EqualTo("QuestVerdictTurn.ForTurn();"));
        var guarded = body.Statements[1] as TryStatementSyntax;
        Assert.That(guarded, Is.Not.Null, "the turn runs in a try with a finally");
        Assert.That(guarded!.Catches, Is.Empty);
        Assert.That(guarded.Block.Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[] { "d.storyteller.StorytellerTick();" }));
        Assert.That(guarded.Finally, Is.Not.Null);
        Assert.That(guarded.Finally!.Block.Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[] { "QuestVerdictTurn.ForTurn();" }));
    }
}
