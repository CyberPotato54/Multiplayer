using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

[TestFixture]
public class ImplCompileTest
{
    [Test]
    public void CompilesAMethodAgainstStubs()
    {
        var method = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("static int Twice(int x) => Stub.k * x;")!;

        var code = ImplCompile.Compile("public static class Stub { public static int k = 2; }", method);

        Assert.That(code.Call("Twice", 3), Is.EqualTo(6));
        Assert.That(code.Field<int>("Stub", "k"), Is.EqualTo(2));
    }
}
