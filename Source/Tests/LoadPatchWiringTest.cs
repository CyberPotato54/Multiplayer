using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// LoadTickPolicyTest covers the rule; this test reads the client's source and checks that the action LoadPatch queues
// after a load asks the rule before it ticks, that a skipped map still gets its caches through InitAfterLoad, and that
// InitAfterLoad runs no simulation. It does not run the client code; the rig's held-reload scenario does.
[TestFixture]
public class LoadPatchWiringTest
{
    private const string PatchSource = "Saving/LoadPatch.cs";
    private const string CompSource = "AsyncTime/AsyncTimeComp.cs";

    private static MethodDeclarationSyntax AfterLoad() => ClientSource.Method(PatchSource, "LoadPatch", "TickAfterLoad");
    private static MethodDeclarationSyntax Init() => ClientSource.Method(CompSource, "AsyncTimeComp", "InitAfterLoad");

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<IfStatementSyntax> RuleIfs(MethodDeclarationSyntax? method = null) =>
        (method ?? AfterLoad()).DescendantNodes().OfType<IfStatementSyntax>()
        .Where(i => Squash(i.Condition.ToString()).Contains("LoadTickPolicy.TicksAfterLoad(")).ToList();

    private static List<InvocationExpressionSyntax> TickCalls(SyntaxNode node) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Tick" }).ToList();

    [Test]
    public void TheQueuedActionRunsTickAfterLoad()
    {
        var prefix = ClientSource.Method(PatchSource, "LoadPatch", "Prefix");
        Assert.That(ClientSource.Calls(prefix), Does.Contain("LongEventHandler.ExecuteWhenFinished"));
        Assert.That(prefix.DescendantNodes().OfType<LambdaExpressionSyntax>()
            .SelectMany(l => ClientSource.Calls(l)).Select(Squash), Does.Contain("TickAfterLoad"));
        Assert.That(TickCalls(prefix), Is.Empty, "Prefix ticks nothing itself");
    }

    [Test]
    public void TheRuleIsAskedWithTheRateDoTickTests()
    {
        var ifs = RuleIfs();
        Assert.That(ifs, Has.Count.EqualTo(1));
        Assert.That(Squash(ifs[0].Condition.ToString()),
            Is.EqualTo("LoadTickPolicy.TicksAfterLoad(tickable.ActualRateMultiplier(tickable.DesiredTimeSpeed))"));
    }

    [Test]
    public void TickIsCalledOnlyWhenTheRuleAllows()
    {
        var method = AfterLoad(); // one parse, so that the nodes below belong to the same tree
        var ticks = TickCalls(method);
        Assert.That(ticks, Has.Count.EqualTo(1));
        var rule = RuleIfs(method).Single();
        Assert.That(ticks[0].Ancestors().Contains(rule.Statement), Is.True, "the tick sits in the rule's then-branch");
    }

    [Test]
    public void ASkippedMapGetsInitAfterLoad()
    {
        var rule = RuleIfs().Single();
        Assert.That(rule.Else, Is.Not.Null);
        var calls = rule.Else!.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(i => Squash(i.Expression.ToString())).ToList();
        Assert.That(calls.Where(c => c.EndsWith(".InitAfterLoad")).ToList(), Has.Count.EqualTo(1));
        Assert.That(TickCalls(rule.Else), Is.Empty);
    }

    [Test]
    public void InitAfterLoad_RunsTheFourCacheStepsInOrder()
    {
        var calls = ClientSource.Calls(Init()).Select(Squash).ToList();
        Assert.That(calls, Is.EqualTo(new[] { "PreContext", "UpdateManagers", "CacheNothingHappening", "PostContext" }));
    }

    [Test]
    public void InitAfterLoad_SimulatesNothing()
    {
        var text = Init().ToString();
        foreach (var forbidden in new[] { "mapTicks", "tickList", "StorytellerTick", "MapPreTick", "MapPostTick", "eventCount" })
            Assert.That(text, Does.Not.Contain(forbidden), forbidden);
        Assert.That(TickCalls(Init()), Is.Empty);
        Assert.That(ClientSource.Calls(Init()).Select(Squash), Has.None.EqualTo("Tick"));
    }

    [Test]
    public void InitAfterLoad_RestoresTheContextEvenIfAStepThrows()
    {
        var tryStatement = Init().DescendantNodes().OfType<TryStatementSyntax>().Single();
        Assert.That(ClientSource.Calls(tryStatement.Finally!).Select(Squash), Does.Contain("PostContext"));
    }
}
