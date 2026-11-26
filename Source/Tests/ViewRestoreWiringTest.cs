using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// ViewRestorePolicyTest covers the decision; this test reads the client's source and checks that TrySetCurrentMap asks
// the policy with the right inputs before it touches the CurrentMap property, and that each branch does what the
// policy says. It does not run the client code; the rig's row 14 (pair-run on the two-colony seed) does.
[TestFixture]
public class ViewRestoreWiringTest
{
    private const string Source = "AsyncTime/AsyncTimeComp.cs";

    private static MethodDeclarationSyntax TrySetCurrentMap() =>
        ClientSource.Method(Source, "AsyncTimeComp", "TrySetCurrentMap");

    private static InvocationExpressionSyntax Decide(MethodDeclarationSyntax method) =>
        method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "ViewRestorePolicy.Decide");

    private static SwitchSectionSyntax SectionNode(MethodDeclarationSyntax method, string label) =>
        method.DescendantNodes().OfType<SwitchSectionSyntax>()
            .Single(s => s.Labels.Any(l => l.ToString() == $"case ViewRestore.{label}:"));

    private static bool AssignsCurrentMapProperty(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Any(a => a.Left is MemberAccessExpressionSyntax m && m.Name.Identifier.Text == "CurrentMap");

    private static bool AssignsWantedMode(SyntaxNode node) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a => a.Left switch
        {
            MemberAccessExpressionSyntax m => m.Name.Identifier.Text == "wantedMode",
            IdentifierNameSyntax i => i.Identifier.Text == "wantedMode",
            _ => false
        });

    private static bool Assigns(SyntaxNode node, string leftSquashed, string rightSquashed) =>
        node.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Any(a => Squash(a.Left.ToString()) == leftSquashed && Squash(a.Right.ToString()) == rightSquashed);

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TrySetCurrentMap_DecidesBeforeAnyCurrentMapCall()
    {
        var method = TrySetCurrentMap();
        var decide = Decide(method);
        var firstProperty = method.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(m => m.Name.Identifier.Text == "CurrentMap").Select(m => m.SpanStart)
            .DefaultIfEmpty(int.MaxValue).Min();
        Assert.That(decide.SpanStart, Is.LessThan(firstProperty), "the decision comes before any CurrentMap use");
    }

    [Test]
    public void TrySetCurrentMap_AsksThePolicyWithTheMapAndWhetherItStillExists()
    {
        var arguments = Decide(TrySetCurrentMap()).ArgumentList.Arguments.Select(a => a.ToString());
        var args = Squash(string.Join(",", arguments));
        Assert.That(args, Is.EqualTo("map!=null,map!=null&&Find.Maps.Contains(map)"));
    }

    [Test]
    public void TrySetCurrentMap_NoMapCase_SetsMinusOneAndPlanetModeWithoutTheProperty()
    {
        var node = SectionNode(TrySetCurrentMap(), "NoMap");
        Assert.That(Assigns(node, "Current.Game.currentMapIndex", "-1"));
        Assert.That(Assigns(node, "Find.World.renderer.wantedMode", "WorldRenderMode.Planet"),
            "the render mode stays at planet so that later commands do not read a switch to it");
        Assert.That(AssignsCurrentMapProperty(node), Is.False, "no property call for a null view");
    }

    [Test]
    public void TrySetCurrentMap_KeepMapCase_SetsTheIndexOfTheMapWithoutTheProperty()
    {
        var node = SectionNode(TrySetCurrentMap(), "KeepMap");
        Assert.That(Assigns(node, "Current.Game.currentMapIndex", "(sbyte)map.Index"));
        Assert.That(AssignsCurrentMapProperty(node), Is.False);
        Assert.That(AssignsWantedMode(node), Is.False, "a viewer of a map is not pushed into the planet view");
    }

    [Test]
    public void TrySetCurrentMap_MapRemovedCase_UsesThePropertyAndPlanetMode()
    {
        var node = SectionNode(TrySetCurrentMap(), "MapRemoved");
        Assert.That(AssignsCurrentMapProperty(node));
        Assert.That(AssignsWantedMode(node));
    }
}
