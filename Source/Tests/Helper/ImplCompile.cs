using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Compiles client methods, which this project cannot reference, into <c>public static class Impl</c> next to small
/// stand-ins of the game and client types they read, and loads the result into a collectible context. The same code as
/// the private helper of <see cref="DeterminismPicksTest"/>, shared for the tests that need it.
/// </summary>
internal static class ImplCompile
{
    // A compiled stub assembly. Impl holds the client methods under test, the stub classes sit next to it.
    internal sealed class Compiled(Assembly assembly)
    {
        public Type Impl => assembly.GetType("Impl")!;
        public Type Stub(string name) => assembly.GetType(name)!;

        public object? Call(string method, params object?[] args) =>
            Impl.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args);

        public T Field<T>(string type, string name) =>
            (T)Stub(type).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        public void Set(string type, string name, object? value) =>
            Stub(type).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, value);
    }

    public static Compiled Compile(string stubs, params MethodDeclarationSyntax[] methods)
    {
        var members = string.Join("\n", methods.Select(m => m.WithAttributeLists(default).ToFullString()));
        var source = "using System;\nusing System.Collections.Generic;\n" + stubs +
                     $"\npublic static class Impl {{\n{members}\n}}\n";

        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("ImplStub" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True,
            string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + source);
        stream.Position = 0;
        return new Compiled(new AssemblyLoadContext(null, true).LoadFromStream(stream));
    }
}
