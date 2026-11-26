using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Tests;

/// <summary>
/// Compiles client source files, which this project cannot reference, together with stand-ins for the game and client
/// types they read, and loads the result. The client files are paths under Source/Client read through
/// <see cref="ClientSource.File"/>, so a missing file fails the caller with its path.
/// </summary>
internal static class ClientCompile
{
    public static Assembly Compile(string assemblyName, IEnumerable<string> clientFiles, string standIns,
        params string[] extraReferencePaths)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = clientFiles
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(ClientSource.File(f)), parse))
            .Append(CSharpSyntaxTree.ParseText(standIns, parse))
            .ToList();

        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll", "netstandard.dll" }
            .Select(f => MetadataReference.CreateFromFile(Path.Combine(frameworkDir, f)))
            .Append(MetadataReference.CreateFromFile(typeof(HarmonyLib.Harmony).Assembly.Location))
            .Concat(extraReferencePaths.Select(p => MetadataReference.CreateFromFile(p)));

        var compilation = CSharpCompilation.Create(assemblyName, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var image = new MemoryStream();
        var emit = compilation.Emit(image);
        var errors = emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(emit.Success, Is.True, string.Join("\n", errors));

        return Assembly.Load(image.ToArray());
    }
}
