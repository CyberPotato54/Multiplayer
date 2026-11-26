using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// TraceImpl walks native stack frames and needs the Mono runtime, so the tests cannot run it. They read the syntax
/// of the two guards instead: the bound on the output array in TraceImpl and the try/catch around it in the client's
/// Rand postfix, which runs inside Rand.Value and Rand.Int.
/// </summary>
public class DeferredStackTracingGuardTest
{
    [Test]
    public void TraceImpl_StopsBeforeWritingPastTheArray()
    {
        var body = TraceImpl();
        var statements = body.DescendantNodes().OfType<StatementSyntax>().ToList();

        var write = statements.OfType<ExpressionStatementSyntax>()
            .Single(s => s.Expression.ToString().Replace(" ", "") == "traceIn[index]=ret");
        var bound = write.Parent!.ChildNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString().Replace(" ", "") == "index>=traceIn.Length");

        Assert.That(bound.Statement.ToString(), Does.Contain("break"));
        Assert.That(bound.SpanStart, Is.LessThan(write.SpanStart));
    }

    [Test]
    public void TraceImpl_HashesOnlyTheFirstFramesWrittenBeforeTheBound()
    {
        // The bound sits before the hash line, and the hash line is limited to HashInfluence (6) frames, which is
        // below the 32 frame array, so the bound cannot change a hash.
        var body = TraceImpl().ToString().Replace(" ", "");
        Assert.That(body.IndexOf("index>=traceIn.Length", StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("index<HashInfluence", StringComparison.Ordinal)).And.GreaterThan(0));
    }

    [Test]
    public void Postfix_CatchesWhatTheTraceThrows()
    {
        var postfix = ClientSource.Method("Desyncs/DeferredStackTracing.cs", "DeferredStackTracing", "Postfix");
        var tryStatement = postfix.DescendantNodes().OfType<TryStatementSyntax>().Single();

        Assert.That(tryStatement.Block.ToString(), Does.Contain("DeferredStackTracingImpl.TraceImpl"));
        Assert.That(tryStatement.Catches, Has.Count.EqualTo(1));
        Assert.That(tryStatement.Catches[0].Declaration!.Type.ToString(), Is.EqualTo("Exception"));
        Assert.That(tryStatement.Catches[0].Block.ToString(), Does.Not.Contain("throw"));
    }

    private static MethodDeclarationSyntax TraceImpl()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Source", "Common", "DeferredStackTracingImpl.cs");
            if (!System.IO.File.Exists(path)) continue;

            var root = CSharpSyntaxTree.ParseText(System.IO.File.ReadAllText(path)).GetRoot();
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "TraceImpl");
        }

        Assert.Fail("Source/Common/DeferredStackTracingImpl.cs not found");
        return null!;
    }
}
