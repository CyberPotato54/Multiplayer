using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;
using MultiplayerLoader;

namespace Tests;

// The loader's self-check against the running game. LineGate.cs is compiled into this project from the loader (it uses
// the base class library and Common's consts only); LineGuard.cs and the Mod constructor are read as source.
[TestFixture]
public class LineGateTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string OtherLine => GameLine.Name == "1.6" ? "1.7" : "1.6";

    [Test]
    public void ThisBuildsLine_PassesWithAnyBuildNumber()
    {
        Assert.That(LineGate.Allows(GameLine.Name), Is.True);
        Assert.That(LineGate.Allows(GameLine.Name + ".4871"), Is.True);
        Assert.That(LineGate.Allows(GameLine.Name + ".4871 rev1190"), Is.True);
    }

    [Test]
    public void AnotherLine_IsGated()
    {
        Assert.That(LineGate.Allows(OtherLine + ".5028 rev893"), Is.False);
        Assert.That(LineGate.Allows(OtherLine + ".5028"), Is.False);
        Assert.That(LineGate.Allows("1.5.4409 rev120"), Is.False);
        Assert.That(LineGate.Allows("1.10.1"), Is.False);
        Assert.That(LineGate.Allows("2.6.1"), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    [TestCase("abc")]
    [TestCase("1")]
    [TestCase("1.")]
    [TestCase("1.x")]
    [TestCase(" 1.6")]
    [TestCase("1.6x")]
    [TestCase("v1.6.4871")]
    [TestCase("99999999999.1")]
    [TestCase("1.99999999999")]
    public void OddStrings_AreGated_AndNeverThrow(string? text) => Assert.That(LineGate.Allows(text), Is.False);

    [Test]
    public void NeverThrows_OnALongDigitRun() =>
        Assert.That(LineGate.Allows(new string('9', 300) + ".1"), Is.False);

    [TestCase("1.6.4871 rev1190")]
    [TestCase("1.6")]
    [TestCase("1.7.5014 rev77")]
    [TestCase("1.7.5028")]
    [TestCase("01.06.1")]
    [TestCase("1.6 beta")]
    [TestCase("1.5.4409")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("abc")]
    [TestCase("1.")]
    [TestCase("1.6x")]
    [TestCase(" 1.6")]
    [TestCase("99999999999.1")]
    public void TheLoadersReading_MatchesTheRestOfTheMods(string? text) =>
        Assert.That(LineGate.LineOf(text), Is.EqualTo(GameLineTexts.LineOfGameVersion(text)));

    [Test]
    public void TheText_NamesThisBuildAndTheRunningLine_InCalmWords()
    {
        var text = LineGate.StaysOffText(OtherLine + ".5028 rev893");
        Assert.That(text, Is.EqualTo(
            "Multiplayer (LordRevan) " + MpVersion.SimpleVersion + " is made for RimWorld " + GameLine.Name +
            ", so it stays off on RimWorld " + OtherLine + "."));
        Assert.That(text.ToLowerInvariant(), Does.Not.Contain("broken").And.Not.Contain("error")
            .And.Not.Contain("fail").And.Not.Contain("!"));
        Assert.That(text, Does.Not.Contain("{"));
    }

    [Test]
    public void TheText_ForAnOddVersion_StaysShort_AndFillsThePlace()
    {
        Assert.That(LineGate.StaysOffText(null), Does.EndWith("RimWorld of another version.").And.Not.Contain("{"));
        Assert.That(LineGate.StaysOffText(new string('x', 200)).Length, Is.LessThan(GameLineTexts.StaysOff.Length + 40));
    }

    [Test]
    public void TheTextAndItsPlace_AreConsts_SoTheLoaderNeedsNoCommonDll()
    {
        foreach (var name in new[] { nameof(GameLineTexts.StaysOff), nameof(GameLineTexts.RunningPlaceholder) })
            Assert.That(typeof(GameLineTexts).GetField(name)!.IsLiteral, Is.True, name);
        Assert.That(GameLineTexts.StaysOff, Does.Contain(GameLineTexts.RunningPlaceholder));
    }

    [Test]
    public void TheGatesCode_UsesOnlyTheBaseLibrary_VerseAndTheConstsOfCommon()
    {
        foreach (var file in new[] { "LineGate.cs", "LineGuard.cs" })
        {
            var text = File.ReadAllText(ClientSource.LoaderFile(file));
            Assert.That(Regex.Matches(text, @"^\s*using\s+([\w.]+);", RegexOptions.Multiline).Select(m => m.Groups[1].Value),
                Is.SubsetOf(new[] { "System", "Multiplayer.Common", "RimWorld", "Verse" }), file);
            var members = Regex.Matches(text, @"\b(MpVersion|ForkIds|GameLine|GameLines|GameLineTexts|WorkshopTexts|MpUtil|Native)\.(\w+)")
                .Select(m => m.Value).ToHashSet();
            Assert.That(members, Is.SubsetOf(new[]
            {
                "GameLine.Name", "GameLineTexts.StaysOff", "GameLineTexts.RunningPlaceholder"
            }), file);
            Assert.That(text, Does.Not.Contain("HarmonyLib").And.Not.Contain("MonoMod").And.Not.Contain("Mono.")
                .And.Not.Contain("UnityEngine").And.Not.Contain("DllImport").And.Not.Contain("AccessTools")
                .And.Not.Contain("Assembly.Load").And.Not.Contain("MethodHandle"), file);
        }
    }

    [Test]
    public void TheLoader_AsksTheGateFirst_AndReturnsBeforeAnyLoad()
    {
        var ctor = CSharpSyntaxTree.ParseText(File.ReadAllText(ClientSource.LoaderFile("MultiplayerLoader.cs"))).GetRoot()
            .DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single(c => c.Identifier.Text == "Multiplayer");
        var s = ctor.Body!.Statements.Select(x => Squash(x.ToString())).ToList();
        Assert.That(s[0], Is.EqualTo("instance=this;"));
        Assert.That(s[1], Is.EqualTo("if(!LineGuard.RunsHere()){LineGuard.ShowStaysOff();return;}"));
        // Everything that loads or patches comes after it.
        var rest = string.Concat(s.Skip(2));
        Assert.That(rest, Does.Contain("LoadAssembliesCustom();").And.Contain("InitMultiplayer"));
        Assert.That(s[1], Does.Not.Contain("LoadAssembliesCustom").And.Not.Contain("InitMultiplayer"));
        Assert.That(ctor.Initializer!.ArgumentList.Arguments.Select(a => a.ToString()), Is.EqualTo(new[] { "content" }));
    }

    [Test]
    public void TheCtorsGate_ShowsAMessage_OnceItsLongEventsAreDone()
    {
        var text = Squash(File.ReadAllText(ClientSource.LoaderFile("LineGuard.cs")));
        Assert.That(text, Does.Contain("publicstaticboolRunsHere()=>LineGate.Allows(VersionControl.CurrentVersionString);"));
        Assert.That(text, Does.Contain("Log.Message(\"Multiplayer:\"+text);"));
        Assert.That(text, Does.Contain(
            "LongEventHandler.ExecuteWhenFinished(()=>Find.WindowStack.Add(newDialog_MessageBox(text)));"));
        Assert.That(text, Does.Contain("if(shown)return;shown=true;"));
    }

    // Prepatcher (and the 1.7 compat layer behind its name) runs every [FreePatch] method before any mod class exists.
    [Test]
    public void EveryFreePatch_StopsFirst_OnAGameOfAnotherLine()
    {
        var methods = CSharpSyntaxTree.ParseText(File.ReadAllText(ClientSource.LoaderFile("Prepatches.cs"))).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.AttributeLists.SelectMany(a => a.Attributes).Any(a => a.Name.ToString() == "FreePatch")).ToList();
        Assert.That(methods.Select(m => m.Identifier.Text), Is.EquivalentTo(new[] { "DontSetResolution", "ApplySyncPrepatches" }));
        foreach (var method in methods)
            Assert.That(Squash(method.Body!.Statements[0].ToString()), Is.EqualTo("if(!LineGuard.RunsHere())return;"),
                method.Identifier.Text);
    }

    // The game runs StaticConstructorOnStartup types and Harmony patch attributes of every assembly it loads from
    // Assemblies/, and the loader is the mod's only assembly there that the gate can hold back.
    [Test]
    public void TheLoaderAssembly_HasNoStartupTypesAndNoHarmonyPatches_OfItsOwn()
    {
        var dir = Path.GetDirectoryName(ClientSource.LoaderFile("MultiplayerLoader.cs"))!;
        foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
        {
            var text = File.ReadAllText(file);
            Assert.That(text, Does.Not.Contain("StaticConstructorOnStartup").And.Not.Contain("[HarmonyPatch")
                .And.Not.Contain("PatchAll").And.Not.Contain("[EarlyPatch"), file);
        }
    }
}
