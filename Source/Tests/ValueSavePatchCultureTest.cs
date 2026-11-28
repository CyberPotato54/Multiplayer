using System.Globalization;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>ValueSavePatch writes floats and doubles into saves. Under a region setting with a decimal comma it wrote
/// "1,5" where other players write "1.5". The class is compiled from the client source with stand-ins for the game.</summary>
[TestFixture]
public class ValueSavePatchCultureTest
{
    private const string StandIns = """
        using System.Collections.Generic;
        namespace Verse {
          public enum LoadSaveMode { Inactive, Saving, LoadingVars }
          public class ScribeSaver { public List<(string, string)> Written = new(); public void WriteElement(string l, string v) => Written.Add((l, v)); }
          public static class Scribe { public static LoadSaveMode mode; public static ScribeSaver saver = new(); }
        }
        """;

    private Type patch = null!;
    private Type scribe = null!;
    private Type mode = null!;

    [OneTimeSetUp]
    public void CompileThePatch()
    {
        var classText = ClientSource.Root("Patches/Patches.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "ValueSavePatch").ToFullString();
        var asm = ClientCompile.CompileText("ValueSavePatchUnderTest",
            ["using System.Globalization; using Verse; namespace Multiplayer.Client { " + classText + " }"], StandIns);
        patch = asm.GetType("Multiplayer.Client.ValueSavePatch")!;
        scribe = asm.GetType("Verse.Scribe")!;
        mode = asm.GetType("Verse.LoadSaveMode")!;
    }

    [SetUp]
    public void FreshScribe()
    {
        SetMode("Saving");
        scribe.GetField("saver")!.SetValue(null, Activator.CreateInstance(scribe.GetField("saver")!.FieldType));
    }

    private void SetMode(string name) => scribe.GetField("mode")!.SetValue(null, Enum.Parse(mode, name));

    private List<(string, string)> Written() =>
        (List<(string, string)>)scribe.GetField("saver")!.GetValue(null)!.GetType().GetField("Written")!
            .GetValue(scribe.GetField("saver")!.GetValue(null))!;

    private bool Call(string method, string label, object value)
    {
        var args = new[] { label, value };
        return (bool)patch.GetMethod(method)!.Invoke(null, args)!;
    }

    private static void UnderDeDe(Action body)
    {
        var saved = CultureInfo.CurrentCulture;
        var de = new CultureInfo("de-DE");
        if (1.5f.ToString(de) != "1,5")
            Assert.Fail("The premise fails: 1.5f.ToString(de-DE) gives " + 1.5f.ToString(de) +
                        ". The test needs 1,5 there, so this host has no de-DE data.");
        try
        {
            CultureInfo.CurrentCulture = de;
            body();
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Test]
    public void FloatsAndDoubles_AreWrittenWithAPoint_UnderDeDe() => UnderDeDe(() =>
    {
        Assert.That(Call("FloatSave_Prefix", "f", 1.5f), Is.False);
        Assert.That(Call("FloatSave_Prefix", "f", -1234.5f), Is.False);
        Assert.That(Call("DoubleSave_Prefix", "d", 0.1), Is.False);

        Assert.That(Written(), Is.EqualTo(new List<(string, string)>
            { ("f", "1.5"), ("f", "-1234.5"), ("d", "0.10000000000000001") }));
    });

    [Test]
    public void TheValues_AreTheSameAsUnderTheInvariantCulture() => UnderDeDe(() =>
    {
        foreach (var f in new[] { 0.1f, 1e-7f, float.MaxValue })
            Call("FloatSave_Prefix", "f", f);
        Call("DoubleSave_Prefix", "d", 1 / 3d);

        Assert.That(Written(), Is.EqualTo(new List<(string, string)>
        {
            ("f", 0.1f.ToString("G9", CultureInfo.InvariantCulture)),
            ("f", 1e-7f.ToString("G9", CultureInfo.InvariantCulture)),
            ("f", float.MaxValue.ToString("G9", CultureInfo.InvariantCulture)),
            ("d", (1 / 3d).ToString("G17", CultureInfo.InvariantCulture)),
        }));
    });

    [Test]
    public void OutsideSaving_ThePrefixesRunTheOriginal()
    {
        SetMode("LoadingVars");

        Assert.That(Call("FloatSave_Prefix", "f", 1.5f), Is.True);
        Assert.That(Call("DoubleSave_Prefix", "d", 1.5), Is.True);
        Assert.That(Written(), Is.Empty);
    }
}
