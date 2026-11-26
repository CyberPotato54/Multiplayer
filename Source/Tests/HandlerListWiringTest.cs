using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

[TestFixture]
public class HandlerListWiringTest
{
    [Test]
    public void AddHandlerListCategory_RunsAfterPostInitHandlers()
    {
        var root = ClientSource.Root("MultiplayerStatic.cs");

        var lambdas = root.DescendantNodes().OfType<LambdaExpressionSyntax>()
            .Where(l => ClientSource.Calls(l).Contains("Sync.PostInitHandlers")).ToList();
        Assert.That(lambdas, Has.Count.EqualTo(1));

        var calls = ClientSource.Calls(lambdas[0]);
        Assert.That(calls, Does.Contain("MultiplayerData.AddHandlerListCategory"));
        Assert.That(calls.IndexOf("MultiplayerData.AddHandlerListCategory"),
            Is.GreaterThan(calls.IndexOf("Sync.PostInitHandlers")));

        var all = ClientSource.Calls(root).Count(c => c.EndsWith("AddHandlerListCategory"));
        Assert.That(all, Is.EqualTo(1));
    }
}
