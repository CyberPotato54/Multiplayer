using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The faction sidebar is an ImmediateWindow that the UIRoot_Play postfix requests while a session runs. The request
// made in the last frame of a session keeps the window on the stack for one more WindowStackOnGUI, so its draw runs
// after StopMultiplayer has set Multiplayer.game to null (A216 row 14: NullReferenceException at the asyncTime read
// and an unbalanced GUIClip). Tests cannot see the client, so these read its source with Roslyn.
[TestFixture]
public class FactionSidebarGuardTest
{
    private const string SidebarFile = "Factions/FactionSidebar.cs";

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax Contents() =>
        ClientSource.Method(SidebarFile, "FactionSidebar", "DoFactionSidebarContents");

    private static IfStatementSyntax SessionGuard(MethodDeclarationSyntax method) =>
        method.Body!.Statements.OfType<IfStatementSyntax>().FirstOrDefault(i =>
            Squash(i.Condition).Contains("Multiplayer.Client==null") &&
            Squash(i.Condition).Contains("Multiplayer.game==null"));

    // The getter Multiplayer.GameComp dereferences Multiplayer.game, so the guard tests the game itself.
    [Test]
    public void Contents_ReturnsWhenTheSessionOrTheGameIsGone_BeforeAnyDrawing()
    {
        var method = Contents();
        var guard = SessionGuard(method);
        Assert.That(guard, Is.Not.Null, "DoFactionSidebarContents has no guard on Multiplayer.Client and Multiplayer.game");

        Assert.That(method.Body!.Statements.First(), Is.SameAs(guard), "the guard is the first statement");
        Assert.That(Squash(guard!.Condition), Does.Contain("||"));
        Assert.That(Squash(guard.Condition), Does.Not.Contain("GameComp"));
        Assert.That(guard.Statement.ToString(), Does.Contain("return"));
        Assert.That(guard.Else, Is.Null);
    }

    [Test]
    public void Contents_EndsTheGroupInAFinally()
    {
        var method = Contents();
        var calls = method.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
        var begin = calls.Single(i => i.Expression.ToString() == "GUI.BeginGroup");
        var end = calls.Single(i => i.Expression.ToString() == "GUI.EndGroup");

        var finallyClause = end.Ancestors().OfType<FinallyClauseSyntax>().FirstOrDefault();
        Assert.That(finallyClause, Is.Not.Null, "GUI.EndGroup is not inside a finally");

        var tryStatement = (TryStatementSyntax)finallyClause!.Parent!;
        var drawnInTry = ClientSource.Calls(tryStatement.Block);
        Assert.That(drawnInTry, Does.Contain("DrawFactionCreator"));
        Assert.That(drawnInTry, Does.Contain("DrawFactionChooser"));
        Assert.That(begin.Ancestors().Contains(tryStatement), Is.False, "BeginGroup runs before the try");
        Assert.That(begin.SpanStart, Is.LessThan(tryStatement.SpanStart));
    }

    // Every read of session state in the sidebar's draw path comes after the guard: the asyncTime read of the
    // Create Faction tab and the footer's admin line are reached only through DoFactionSidebarContents.
    [Test]
    public void SessionReads_AreReachedOnlyThroughTheGuardedEntry()
    {
        var root = ClientSource.Root(SidebarFile);
        var callers = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() is "DrawFactionCreator" or "DrawFactionChooser")
            .Select(i => i.Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text)
            .ToList();
        Assert.That(callers, Is.EquivalentTo(new[] { "DoFactionSidebarContents", "DoFactionSidebarContents" }));

        var creator = ClientSource.Method(SidebarFile, "FactionSidebar", "DrawFactionCreator");
        Assert.That(creator.Modifiers.ToString(), Does.Contain("private"));
        Assert.That(Squash(creator), Does.Contain("Multiplayer.GameComp.asyncTime"));

        var method = Contents();
        var guard = SessionGuard(method);
        Assert.That(guard, Is.Not.Null, "DoFactionSidebarContents has no guard on Multiplayer.Client and Multiplayer.game");
        var footer = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "VisitLinkPanel.DoSidebarFooter");
        Assert.That(guard!.Span.End, Is.LessThan(footer.SpanStart));
    }
}
