using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. This test reads DebugSync.cs and pins that the prefix on vanilla's
// private DebugActionsIncidents.GetTarget answers from the command (MapContext, the rebuilt selection) through
// DebugIncidentTargetPolicy while a debug command runs, and reads no part of the PC's view (the v0.1.3 mono3 desync:
// a joiner with no map targeted the world where the sender targeted map 0).
[TestFixture]
public class DebugIncidentTargetWiringTest
{
    private const string File = "Debug/DebugSync.cs";
    private const string Patch = "DebugIncidentTargetPatch";

    private static MethodDeclarationSyntax Prefix() => ClientSource.Method(File, Patch, "Prefix");

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void Prefix_LeavesVanillaAloneOutsideADebugCommand()
    {
        var gate = Prefix().DescendantNodes().OfType<IfStatementSyntax>()
            .Where(s => Squash(s.Condition.ToString()) == "Multiplayer.Client==null||!Multiplayer.ExecutingCmdDebugTool")
            .ToList();
        Assert.That(gate, Has.Count.EqualTo(1));
        Assert.That(gate[0].Statement.ToString(), Is.EqualTo("return true;"));
    }

    [Test]
    public void Prefix_AsksThePolicyWithTheCommandsMapAndSelection()
    {
        var decide = Prefix().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "DebugIncidentTargetPolicy.Decide");
        var args = Squash(string.Join(",", decide.ArgumentList.Arguments.Select(a => a.ToString())));
        Assert.That(args, Is.EqualTo("Multiplayer.MapContext!=null,selected!=null"));
    }

    [Test]
    public void Prefix_ReadsNoViewState()
    {
        var text = Squash(Prefix().ToString());
        foreach (var view in new[] { "Find.CurrentMap", "WorldSelected", "CurrentWorldRenderMode", "Find.Selector", "UI.MouseCell" })
            Assert.That(text, Does.Not.Contain(view), view + " is the PC's view");
    }

    [Test]
    public void Prefix_SkipsTheVanillaBody()
    {
        var returns = Prefix().DescendantNodes().OfType<ReturnStatementSyntax>().Select(r => r.ToString()).ToList();
        Assert.That(returns, Does.Contain("return false;"));
    }

    [Test]
    public void TargetMethod_FailsLoudWhenVanillaChangedTheName()
    {
        var method = ClientSource.Method(File, Patch, "TargetMethod");
        Assert.That(method.DescendantNodes().Any(n => n is ThrowExpressionSyntax or ThrowStatementSyntax), Is.True);
    }
}
