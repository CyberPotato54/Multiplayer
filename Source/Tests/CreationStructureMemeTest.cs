using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// RI-1 (A234, design 4.11): GenerateIdeo added the chosen structure, or a random one, without removing the preset's
// own, so Void Followers (Structure_Archist) got two structure memes. FactionCreator.PresetMemes now follows vanilla's
// Page_ChooseIdeoPreset.DoPreset. The test compiles the client's method text against stubs of the game types (the
// DeterminismPicksTest pattern) and runs it.
[TestFixture]
public class CreationStructureMemeTest
{
    private const string Stubs = """
        using System.Linq;
        public enum MemeCategory { Normal, Structure }
        public class MemeDef { public string name; public MemeCategory category; public override string ToString() => name; }
        public class FactionDef { }
        public static class DefDatabase<T> { public static List<T> AllDefsListForReading = new List<T>(); }
        public static class IdeoUtility
        {
            public static HashSet<string> allowed = new HashSet<string>();
            public static bool IsMemeAllowedFor(MemeDef m, FactionDef d) => allowed.Contains(m.name);
        }
        public static class GenCollection
        {
            public static int draws;
            public static bool TryRandomElement<T>(this IEnumerable<T> s, out T r)
            {
                draws++;
                var l = s.ToList();
                r = l.Count > 0 ? l[0] : default;
                return l.Count > 0;
            }
        }
        public static class Make
        {
            public static MemeDef Meme(string name, bool structure) =>
                new MemeDef { name = name, category = structure ? MemeCategory.Structure : MemeCategory.Normal };
        }
        """;

    private sealed class Compiled(Assembly assembly)
    {
        public Type Stub(string name) => assembly.GetType(name)!;

        public object? Call(string type, string method, params object?[] args) =>
            Stub(type).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, args);

        public FieldInfo Field(string type, string name) =>
            Stub(type).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
    }

    // The method-compile helper of DeterminismPicksTest.Compile.
    private static Compiled Compile(string stubs, params MethodDeclarationSyntax[] methods)
    {
        var members = string.Join("\n", methods.Select(m => m.WithAttributeLists(default).ToFullString()));
        var source = "using System;\nusing System.Collections.Generic;\n" + stubs +
                     $"\npublic static class Impl {{\n{members}\n}}\n";

        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("StructureMemeStub" + Guid.NewGuid().ToString("N"),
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

    private Compiled code = null!;
    private object archist = null!, animist = null!, ritualist = null!, pain = null!, def = null!;

    [SetUp]
    public void SetUp()
    {
        code = Compile(Stubs, ClientSource.Method("Factions/FactionCreator.cs", "FactionCreator", "PresetMemes"));
        archist = Meme("Structure_Archist", true);
        animist = Meme("Structure_Animist", true);
        ritualist = Meme("Ritualist", false);
        pain = Meme("PainIsVirtue", false);
        def = Activator.CreateInstance(code.Stub("FactionDef"))!;
    }

    private object Meme(string name, bool structure) => code.Call("Make", "Meme", name, structure)!;

    private IList List(params object[] memes)
    {
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(code.Stub("MemeDef")))!;
        foreach (var m in memes) list.Add(m);
        return list;
    }

    private IList Database => (IList)code.Stub("DefDatabase`1").MakeGenericType(code.Stub("MemeDef"))
        .GetField("AllDefsListForReading")!.GetValue(null)!;

    private HashSet<string> Allowed => (HashSet<string>)code.Field("IdeoUtility", "allowed").GetValue(null)!;

    private int Draws => (int)code.Field("GenCollection", "draws").GetValue(null)!;

    private List<string> PresetMemes(IList preset, object? chosen) =>
        ((IEnumerable)code.Call("Impl", "PresetMemes", preset, chosen, def)!).Cast<object>().Select(m => m.ToString()!)
        .ToList();

    private static List<string> Names(IList list) => list.Cast<object>().Select(m => m.ToString()!).ToList();

    [Test]
    public void AChosenStructure_ReplacesThePresetsOwn()
    {
        var result = PresetMemes(List(archist, ritualist, pain), animist);

        Assert.That(result, Is.EqualTo(new[] { "Ritualist", "PainIsVirtue", "Structure_Animist" }));
        Assert.That(Draws, Is.Zero);
    }

    [Test]
    public void RandomWithAPresetStructure_KeepsItAndDrawsNothing()
    {
        foreach (var m in new[] { archist, animist, ritualist }) Database.Add(m);
        Allowed.Add("Structure_Animist");

        var result = PresetMemes(List(archist, ritualist, pain), null);

        Assert.That(result, Is.EqualTo(new[] { "Structure_Archist", "Ritualist", "PainIsVirtue" }));
        Assert.That(Draws, Is.Zero);
    }

    [Test]
    public void RandomWithoutAPresetStructure_DrawsOneAllowedStructure()
    {
        foreach (var m in new[] { archist, animist, ritualist }) Database.Add(m);
        Allowed.Add("Structure_Animist");

        var result = PresetMemes(List(ritualist), null);

        Assert.That(result, Is.EqualTo(new[] { "Ritualist", "Structure_Animist" }));
        Assert.That(Draws, Is.EqualTo(1));
    }

    [Test]
    public void ThePresetsListIsNotChanged()
    {
        var preset = List(archist, ritualist, pain);

        PresetMemes(preset, animist);

        Assert.That(Names(preset), Is.EqualTo(new[] { "Structure_Archist", "Ritualist", "PainIsVirtue" }));
    }
}
