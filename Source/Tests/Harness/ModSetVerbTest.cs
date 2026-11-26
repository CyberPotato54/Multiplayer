using System.Text.Json;
using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// The modset verb, the --modset option of run and the hosted scenario with a set (A146).
[TestFixture]
public class ModSetVerbTest
{
    private string temp = null!;
    private string root = null!;
    private string workshop = null!;
    private RunLayout layout = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-modset-verb-" + Guid.NewGuid().ToString("N"));
        root = Path.Combine(temp, "root");
        workshop = Path.Combine(temp, "workshop");
        Directory.CreateDirectory(root);
        layout = new RunLayout(root);
        WriteSet();
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    private void WriteSet()
    {
        Directory.CreateDirectory(Path.Combine(workshop, "7", "About"));
        File.WriteAllText(Path.Combine(workshop, "7", "About", "About.xml"),
            "<ModMetaData><packageId>some.mod</packageId></ModMetaData>");
        File.WriteAllText(Path.Combine(workshop, "7", "some.dll"), "dll");
        Directory.CreateDirectory(layout.ModSetDir("listB"));
        File.WriteAllText(layout.ModSetDefinitionPath("listB"), "some.mod | workshop:7\n");
    }

    private (int Code, string Text) Verb(params string[] args)
    {
        var output = new StringWriter();
        var code = HarnessMain.Run(args.Append("--root").Append(root).ToArray(), output);
        return (code, output.ToString());
    }

    [Test]
    public void Import_PrintsTheManifestAndCheckPasses()
    {
        var (code, text) = Verb("modset", "import", "listB", "--workshop", workshop);

        code.Should().Be(0);
        text.Should().Contain("some.mod: 2 files, sha256 ").And.Contain("modset listB: 1 mods, hash ");
        var set = ModSetStore.Load(layout, "listB");
        var (checkCode, checkText) = Verb("modset", "check", "listB");
        checkCode.Should().Be(0);
        checkText.Should().Contain("1 mods match their manifests").And.Contain(set.Hash);
    }

    [Test]
    public void Check_RefusesAfterAFileChanged()
    {
        Verb("modset", "import", "listB", "--workshop", workshop).Code.Should().Be(0);
        File.WriteAllText(Path.Combine(layout.ModSetModsDir("listB"), "some.mod", "some.dll"), "changed");

        var (code, text) = Verb("modset", "check", "listB");

        code.Should().Be(4);
        text.Should().Contain("refused: modset listB: some.mod no longer matches its manifest")
            .And.Contain("first difference some.dll");
    }

    [Test]
    public void Import_RefusesAMissingSource_WithExitFour()
    {
        Directory.Delete(Path.Combine(workshop, "7"), true);

        var (code, text) = Verb("modset", "import", "listB", "--workshop", workshop);

        code.Should().Be(4);
        text.Should().Contain("refused: some.mod: source workshop:7 is missing");
        Directory.Exists(layout.ModSetModsDir("listB")).Should().BeFalse();
    }

    [Test]
    public void Import_RefusesWhileARunHoldsTheHarnessLock()
    {
        using var held = RunLock.TryAcquire(layout.LockPath);
        held.Should().NotBeNull();

        var (code, text) = Verb("modset", "import", "listB", "--workshop", workshop);

        code.Should().Be(4);
        text.Should().Contain("is held by a running harness");
        Directory.Exists(layout.ModSetModsDir("listB")).Should().BeFalse();
    }

    [Test]
    public void Import_UsesTheWorkshopDefaultWhenNoFolderIsGiven()
    {
        ModSetStore.DefaultWorkshop.Should().Be(@"T:\SteamLibrary\steamapps\workshop\content\294100");
    }

    [TestCase(new[] { "modset" }, "modset needs import or check and one name")]
    [TestCase(new[] { "modset", "import" }, "modset needs import or check and one name")]
    [TestCase(new[] { "modset", "frob", "x" }, "modset needs import or check and one name")]
    [TestCase(new[] { "modset", "import", "x", "y" }, "modset needs import or check and one name")]
    [TestCase(new[] { "modset", "check", "x", "--workshop", "w" }, "--workshop belongs to import")]
    [TestCase(new[] { "modset", "check", "x", "--bogus" }, "unknown flag: --bogus")]
    public void Usage_Errors_AreExitThree(string[] args, string expected)
    {
        var (code, text) = Verb(args);

        code.Should().Be(3);
        text.Should().Contain("usage: mp-harness modset import <name>").And.Contain(expected);
    }

    [Test]
    public void Help_ListsTheVerb()
    {
        Verb("help").Text.Should().Contain("modset");
    }

    // The run verb.

    [Test]
    public void Run_ModSet_IsKnown_AndRefusesReplayTwiceAndANameThatIsNotPlain()
    {
        var known = Verb("run", "pair-run", "--modset", "listB");
        known.Text.Should().NotContain("unknown flag").And.NotContain("usage:");

        var twice = Verb("run", "replay-twice", "--modset", "listB");
        twice.Code.Should().Be(3);
        twice.Text.Should().Contain("--modset applies to rig and hosted scenarios");

        var bad = Verb("run", "pair-run", "--modset", "../x");
        bad.Code.Should().Be(3);
        bad.Text.Should().Contain("--modset needs a plain name, got '../x'");
    }

    [TestCase("seed", "x")]
    [TestCase("replay", "x")]
    [TestCase("facts", "x")]
    [TestCase("export-seed", "x")]
    public void OtherVerbs_RefuseModset(string verb, string arg)
    {
        var (code, text) = Verb(verb, arg, "--modset", "listB");

        code.Should().Be(3);
        text.Should().Contain($"--modset belongs to run, not {verb}");
    }

    [TestCase("--save-seed", "s")]
    public void Run_RefusesModsetWithASeedItWrites(string option, string value)
    {
        var (code, text) = Verb("run", "hosted", "--modset", "listB", option, value);

        code.Should().Be(3);
        text.Should().Contain("a seed written under --modset");
    }

    [Test]
    public void Run_RefusesModsetWithSecondColony()
    {
        var (code, text) = Verb("run", "second-colony", "--modset", "listB");

        code.Should().Be(3);
        text.Should().Contain("a seed written under --modset");
    }

    // The hosted scenario.

    [Test]
    public void Hosted_WithASet_WritesTheSetsModsConfig_RunTxtAndVerdict()
    {
        using var f = new RigFixture();
        f.Plays("a", 44);
        f.Plays("b", 44);
        f.OnStart("a", () => f.Write("a", "hosting port=30512"));
        var hostedLayout = f.Layout;
        Directory.CreateDirectory(hostedLayout.ModSetDir("listB"));
        File.WriteAllText(hostedLayout.ModSetDefinitionPath("listB"),
            "some.mod | workshop:7\nhud.mod | workshop:8 | windowed-only\n");
        Directory.CreateDirectory(Path.Combine(workshop, "8", "About"));
        File.WriteAllText(Path.Combine(workshop, "8", "About", "About.xml"),
            "<ModMetaData><packageId>hud.mod</packageId></ModMetaData>");
        File.WriteAllText(Path.Combine(workshop, "8", "hud.dll"), "hud");
        ModSetStore.Import(hostedLayout, "listB", workshop);
        f.When(() => f.BothPlay, () =>
        {
            f.Write("a", "beat timer=18000 behind=0 valid=17900");
            f.Write("b", "beat timer=18000 behind=0 valid=17900");
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        var code = HostedRun.Run(f.Context, new HostedRequest("plain", ModSet: "listB"));

        code.Should().Be(0);
        var set = ModSetStore.Load(hostedLayout, "listB");
        File.ReadAllText(Path.Combine(f.RunDir, "a", "Config", "ModsConfig.xml")).Should().Contain("some.mod")
            .And.NotContain("hud.mod");
        var runTxt = File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));
        runTxt.Should().Contain("modset=listB\n").And.Contain($"modsetHash={set.Hash}\n")
            .And.Contain("modsetDroppedA=hud.mod\n").And.Contain("modsetDroppedB=hud.mod\n");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        doc.RootElement.GetProperty("modset").GetProperty("hash").GetString().Should().Be(set.Hash);
    }

    [Test]
    public void Hosted_RefusesAMissingSet_BeforeAnyRunFolder()
    {
        using var f = new RigFixture();

        HostedRun.Run(f.Context, new HostedRequest("plain", ModSet: "listB")).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: modset listB: no definition at");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();
    }

    [Test]
    public void Hosted_WithoutASet_WritesNoSetLines()
    {
        using var f = new RigFixture();
        f.Plays("a", 44);
        f.Plays("b", 44);
        f.OnStart("a", () => f.Write("a", "hosting port=30512"));
        f.When(() => f.BothPlay, () =>
        {
            f.Write("a", "beat timer=18000 behind=0 valid=17900");
            f.Write("b", "beat timer=18000 behind=0 valid=17900");
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");

        HostedRun.Run(f.Context, new HostedRequest("plain")).Should().Be(0);

        File.ReadAllText(Path.Combine(f.RunDir, "run.txt")).Should().NotContain("modset");
        File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")).Should().NotContain("modset");
        File.ReadAllText(Path.Combine(f.RunDir, "a", "Config", "ModsConfig.xml"))
            .Should().Be(InstanceTemplate.ModsConfigXml("1.6.4871 rev590"));
    }
}
