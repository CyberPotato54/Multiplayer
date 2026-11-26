using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read DebugSync.cs and pin that the lister, float menu
// and targeter patches return early through DebugWindowPolicy.Wraps, with the world's debugMode and the executing
// command's type, and that each patch's Prefix reads the world's debugMode only as that argument (A196, rig row VL19).
[TestFixture]
public class DebugSyncWiringTest
{
    private const string File = "Debug/DebugSync.cs";

    [TestCase("DebugListerAddPatch")]
    [TestCase("DebugExecuteDropPodRaidAtLocation")]
    public void Prefix_ReturnsEarlyWhenThePolicyDoesNotWrap(string patch)
    {
        var method = ClientSource.Method(File, patch, "Prefix");
        var wraps = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "DebugWindowPolicy.Wraps").ToList();
        Assert.That(wraps, Has.Count.EqualTo(1));
        Assert.That(wraps[0].ArgumentList.Arguments.Select(a => a.ToString()),
            Is.EqualTo(new[] { "Multiplayer.GameComp.debugMode", "TickPatch.currentExecutingCmdType" }));

        // if (!DebugWindowPolicy.Wraps(...)) return true;
        var not = wraps[0].Parent as PrefixUnaryExpressionSyntax;
        Assert.That(not?.Kind(), Is.EqualTo(SyntaxKind.LogicalNotExpression));
        var check = not!.Parent as IfStatementSyntax;
        Assert.That(check?.Condition, Is.SameAs(not));
        Assert.That(check!.Statement.ToString(), Is.EqualTo("return true;"));

        var reads = method.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Count(m => m.ToString() == "Multiplayer.GameComp.debugMode");
        Assert.That(reads, Is.EqualTo(1), "the world's debugMode is read only as the policy's argument");
    }

    [Test]
    public void TargeterPrefix_StillNeedsARunningDebugToolsCommand()
    {
        var method = ClientSource.Method(File, "DebugExecuteDropPodRaidAtLocation", "Prefix");
        var gate = method.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(s => s.Condition.ToString() == "!Multiplayer.ExecutingCmdDebugTool").ToList();
        Assert.That(gate, Has.Count.EqualTo(1));
        Assert.That(gate[0].Statement.ToString(), Is.EqualTo("return true;"));
    }

    // Multiplayer.GameComp throws when no game is loaded (the connecting window opens from the main menu), so the
    // command guard must come before any read of it (A201, rig rows ending in "NullReferenceException at
    // DebugListerAddPatch.Prefix").
    [TestCase("DebugListerAddPatch", "!Multiplayer.ExecutingCmds")]
    [TestCase("DebugExecuteDropPodRaidAtLocation", "!Multiplayer.ExecutingCmdDebugTool")]
    public void Prefix_ChecksTheRunningCommandBeforeReadingGameComp(string patch, string guard)
    {
        var method = ClientSource.Method(File, patch, "Prefix");
        var statements = method.Body!.Statements.ToList();
        var guardIndex = statements.FindIndex(s => s is IfStatementSyntax i
            && i.Condition.ToString() == guard && i.Statement.ToString() == "return true;");
        Assert.That(guardIndex, Is.GreaterThanOrEqualTo(0), "the prefix returns early when " + guard);
        var firstRead = statements.FindIndex(s => s.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Any(m => m.ToString() == "Multiplayer.GameComp"));
        Assert.That(firstRead, Is.GreaterThan(guardIndex), "the guard comes before the first read of Multiplayer.GameComp");
    }
}
