using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Tests cannot see the client, so these read its source (ClientSource parses with Roslyn, so comments and string
// literals never match an identifier scan).
[TestFixture]
public class MapRoutingWiringTest
{
    private const string File = "Factions/MapRouting.cs";

    [Test]
    public void MapRouting_HasTheTwoMethodsAndReadsNoLocalFaction()
    {
        var root = ClientSource.Root(File);
        var declared = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
        Assert.That(declared, Does.Contain("IsColonyMap"));
        Assert.That(declared, Does.Contain("IsHomeOf"));

        var forbidden = new[] { "OfPlayer", "IsPlayerHome", "RealPlayerFaction", "CurrentMap", "TicksGame", "Prefs" };
        var found = root.DescendantTokens().Where(t => t.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.IdentifierToken))
            .Select(t => t.Text).Where(forbidden.Contains).ToList();
        Assert.That(found, Is.Empty);
    }

    [Test]
    public void IsColonyMap_PassesTheEngineLazily()
    {
        var method = ClientSource.Method(File, "MapRouting", "IsColonyMap");
        var call = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "GravshipUtility.PlayerHasGravEngine");
        Assert.That(call.Ancestors().Any(a => a is LambdaExpressionSyntax), Is.True);
    }
}
