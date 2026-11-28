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
        params string[] extraReferencePaths) =>
        Compile(assemblyName, clientFiles, standIns, OptimizationLevel.Debug, extraReferencePaths);

    /// <summary>
    /// With <see cref="OptimizationLevel.Release"/> the stand-ins compile to the branch shapes of the game's release
    /// build, for a transpiler test that patches a stand-in method.
    /// </summary>
    public static Assembly Compile(string assemblyName, IEnumerable<string> clientFiles, string standIns,
        OptimizationLevel optimization, params string[] extraReferencePaths) =>
        CompileText(assemblyName, clientFiles.Select(f => File.ReadAllText(ClientSource.File(f))), standIns,
            optimization, extraReferencePaths);

    /// <summary>The same for source texts, such as one class cut out of a client file.</summary>
    public static Assembly CompileText(string assemblyName, IEnumerable<string> sources, string standIns,
        params string[] extraReferencePaths) =>
        CompileText(assemblyName, sources, standIns, OptimizationLevel.Debug, extraReferencePaths);

    /// <summary>The same for source texts, with the optimization level of <see cref="Compile(string, IEnumerable{string}, string, OptimizationLevel, string[])"/>.</summary>
    public static Assembly CompileText(string assemblyName, IEnumerable<string> sources, string standIns,
        OptimizationLevel optimization, params string[] extraReferencePaths)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = sources
            .Select(s => CSharpSyntaxTree.ParseText(s, parse))
            .Append(CSharpSyntaxTree.ParseText(standIns, parse))
            .ToList();

        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll", "netstandard.dll" }
            .Select(f => MetadataReference.CreateFromFile(Path.Combine(frameworkDir, f)))
            .Append(MetadataReference.CreateFromFile(typeof(HarmonyLib.Harmony).Assembly.Location))
            .Concat(extraReferencePaths.Select(p => MetadataReference.CreateFromFile(p)));

        var compilation = CSharpCompilation.Create(assemblyName, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: optimization));

        using var image = new MemoryStream();
        var emit = compilation.Emit(image);
        var errors = emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(emit.Success, Is.True, string.Join("\n", errors));

        return Assembly.Load(image.ToArray());
    }
}
