using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>Reads the client's and the loader's source files, which this project cannot reference, for the wiring tests.</summary>
internal static class ClientSource
{
    public static string File(string relativePath) => Find("Client", relativePath);

    public static string CommonFile(string relativePath) => Find("Common", relativePath);

    public static string LoaderFile(string relativePath) => Find("MultiplayerLoader", relativePath);

    private static string Find(string project, string relativePath)
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Source", project, relativePath);
            if (System.IO.File.Exists(path)) return path;
        }

        Assert.Fail($"Source/{project}/{relativePath} not found above {TestContext.CurrentContext.TestDirectory}");
        return null!;
    }

    public static SyntaxNode Root(string relativePath) =>
        CSharpSyntaxTree.ParseText(System.IO.File.ReadAllText(File(relativePath))).GetRoot();

    public static MethodDeclarationSyntax Method(string relativePath, string type, string method)
    {
        var declarations = Root(relativePath).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == method &&
                        m.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == type)
            .ToList();
        Assert.That(declarations, Has.Count.EqualTo(1), $"{type}.{method} in {relativePath}");
        return declarations[0];
    }

    public static List<MethodDeclarationSyntax> Methods(string relativePath, string type) =>
        Root(relativePath).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == type)
            .ToList();

    public static List<string> Calls(SyntaxNode node) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(i => i.Expression.ToString()).ToList();
}
