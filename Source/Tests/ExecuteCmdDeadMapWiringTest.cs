using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project; this test reads its source. A synced command that removed its own map
// (Regenerate Current Map, Generate Map With Caves) took UpdateManagers on the disposed map after it. The map is gone the
// same way on every PC, so the guard is too.
[TestFixture]
public class ExecuteCmdDeadMapWiringTest
{
    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void ExecuteCmd_UpdatesTheManagersOnlyWhileTheMapExists()
    {
        var method = ClientSource.Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "ExecuteCmd");
        var calls = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "UpdateManagers").ToList();
        Assert.That(calls, Has.Count.EqualTo(1));
        var guard = calls[0].Ancestors().OfType<IfStatementSyntax>().FirstOrDefault();
        Assert.That(guard, Is.Not.Null);
        Assert.That(Squash(guard!.Condition.ToString()), Is.EqualTo("!MapGone"));
        Assert.That(Squash(guard.Statement.ToString()), Is.EqualTo("{UpdateManagers();}").Or.EqualTo("UpdateManagers();"));
    }
}
