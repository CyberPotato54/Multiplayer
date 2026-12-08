using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. This test reads DebugSync.cs and pins that MpDebugAction.Action, the
// wrapper of every debug tree click, asks DebugCommandScopePolicy which map the command carries: the listed actions that
// read Find.CurrentMap go as a map command with the sender's current map even from the world view (a global command
// would run them on each PC's own view), and the rest keep the old view rule inside the policy.
[TestFixture]
public class DebugCommandScopeWiringTest
{
    private const string File = "Debug/DebugSync.cs";

    private static MethodDeclarationSyntax Action() => ClientSource.Method(File, "MpDebugAction", "Action");

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static InvocationExpressionSyntax SendCmd() => Action().DescendantNodes().OfType<InvocationExpressionSyntax>()
        .Single(i => i.Expression.ToString() == "DebugSync.SendCmd");

    [Test]
    public void TheMapArgument_IsTheSendersCurrentMapWhenThePolicySaysMap_ElseGlobal()
    {
        var map = Squash(SendCmd().ArgumentList.Arguments[3].ToString());
        Assert.That(map, Is.EqualTo(
            "DebugCommandScopePolicy.Decide(node.NodePath(),Find.CurrentMap!=null,WorldRendererUtility.WorldSelected)" +
            "==DebugCommandScope.Map?Find.CurrentMap:null"));
    }

    [Test]
    public void ARefusedAction_IsNotSent_AndShowsTheOpenAMapText()
    {
        var refuse = Action().DescendantNodes().OfType<IfStatementSyntax>()
            .Where(s => Squash(s.Condition.ToString()) ==
                        "DebugCommandScopePolicy.Decide(node.NodePath(),Find.CurrentMap!=null,WorldRendererUtility.WorldSelected)" +
                        "==DebugCommandScope.Refuse")
            .ToList();
        Assert.That(refuse, Has.Count.EqualTo(1));
        var text = Squash(refuse[0].Statement.ToString());
        Assert.That(text, Does.Contain("Messages.Message(DebugCommandScopeTexts.OpenAMapFirst"));
        Assert.That(text, Does.Not.Contain("SendCmd"));
        // The send is the else branch of the refusal, so a refused action never reaches it.
        Assert.That(refuse[0].Else, Is.Not.Null);
        Assert.That(Squash(refuse[0].Else!.ToString()), Does.Contain("DebugSync.SendCmd"));
    }

    [Test]
    public void TheMapArgument_NoLongerFollowsTheWorldViewAlone()
    {
        Assert.That(Squash(Action().ToString()), Does.Not.Contain("WorldRendererUtility.WorldSelected?null:Find.CurrentMap"));
    }

    [Test]
    public void TheSendersOwnClickAndTheCommandRunStillSplitOnExecutingCmds()
    {
        var gate = Action().DescendantNodes().OfType<IfStatementSyntax>().First();
        Assert.That(Squash(gate.Condition.ToString()),
            Is.EqualTo("Multiplayer.Client==null||Multiplayer.ExecutingCmds||!DebugSync.ShouldHandle()"));
        Assert.That(gate.Statement.ToString(), Is.EqualTo("original();"));
    }

    // The path the command carries is the node's own: a command that runs as a map command rebuilds the node graph whole
    // (RecreateGraphAndGetNode) and applies none of the node's visibility or allowed-state filters.
    [Test]
    public void TheNodeIsFoundByItsPath_WithoutAnyViewFilter()
    {
        var text = Squash(ClientSource.Method(File, "DebugSync", "RecreateGraphAndGetNode").ToString());
        foreach (var filter in new[] { "VisibleNow", "ActiveNow", "IsAllowedInCurrentGameState", "visibilityGetter", "WorldSelected" })
            Assert.That(text, Does.Not.Contain(filter), filter + " is a UI filter");
    }
}
