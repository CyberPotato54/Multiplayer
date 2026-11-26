using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Multiplayer.Harness;

namespace Tests.Harness;

/// Named mod sets (A146): the definition file, the import with its manifests, the verification a run makes, the
/// ModsConfig written for a set, the windowed-only rule and the install into the game copy.
[TestFixture]
public class ModSetTest
{
    private const string Version = "1.6.4871";
    private string temp = null!;
    private string workshop = null!;
    private string local = null!;
    private RunLayout layout = null!;

    [SetUp]
    public void SetUp()
    {
        temp = Path.Combine(Path.GetTempPath(), "mp-modset-" + Guid.NewGuid().ToString("N"));
        workshop = Path.Combine(temp, "workshop");
        local = Path.Combine(temp, "local");
        layout = new RunLayout(Path.Combine(temp, "root"));
        Directory.CreateDirectory(workshop);
        Directory.CreateDirectory(local);
        Directory.CreateDirectory(layout.Root);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(temp, true); }
        catch (IOException) { }
    }

    // The definition file.

    [Test]
    public void Parse_ReadsIdsSourcesAndTheWindowedFlag_InOrder()
    {
        var definition = ModSetDefinition.Parse(
            "rwmt.multiplayercompatibility | C:\\mods\\compat\n" +
            "hugslib.hugslib|workshop:818773962\n" +
            "brucethegoose.rimhud | workshop:1508850027 | windowed-only\n");

        definition.Mods.Select(m => m.Id).Should().Equal("rwmt.multiplayercompatibility", "hugslib.hugslib",
            "brucethegoose.rimhud");
        definition.Mods.Select(m => m.Source).Should().Equal("C:\\mods\\compat", "workshop:818773962",
            "workshop:1508850027");
        definition.Mods.Select(m => m.WindowedOnly).Should().Equal(false, false, true);
    }

    [Test]
    public void Parse_SkipsCommentsAndBlankLines_AndAcceptsWindowsLineEndings()
    {
        var definition = ModSetDefinition.Parse("# list B\r\n\r\n  # indented comment\r\nsome.mod | workshop:1\r\n");

        definition.Mods.Should().ContainSingle().Which.Id.Should().Be("some.mod");
    }

    [TestCase("", "has no mods")]
    [TestCase("# nothing\n", "has no mods")]
    [TestCase("a.mod | workshop:1\nA.MOD | workshop:2\n", "line 2: a.mod is listed twice")]
    [TestCase("lordrevan.multiplayer | workshop:1\n", "line 1: lordrevan.multiplayer is loaded by the harness already")]
    [TestCase("Zetrith.Prepatcher | workshop:1\n", "line 1: Zetrith.Prepatcher is loaded by the harness already")]
    [TestCase("ludeon.rimworld.odyssey | workshop:1\n", "loaded by the harness already")]
    [TestCase("a.mod\n", "line 1: needs an id and a source")]
    [TestCase("a.mod |  \n", "line 1: needs an id and a source")]
    [TestCase("a/b | workshop:1\n", "line 1: a/b is not a package id")]
    [TestCase("a<b | workshop:1\n", "is not a package id")]
    [TestCase("a&b | workshop:1\n", "is not a package id")]
    [TestCase("a*.mod | workshop:1\n", "is not a package id")]
    [TestCase("a?mod | workshop:1\n", "is not a package id")]
    [TestCase("a mod | workshop:1\n", "is not a package id")]
    [TestCase("a.mod | workshop:1 | window-only\n", "line 1: unknown flag 'window-only'")]
    [TestCase("a.mod | workshop:1 | windowed-only | x\n", "line 1: too many fields")]
    [TestCase("a.mod | workshop:abc\n", "line 1: workshop:abc needs a numeric Workshop id")]
    public void Parse_Refuses(string text, string expected)
    {
        var act = () => ModSetDefinition.Parse(text);

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains(expected));
    }

    // The manifest.

    [Test]
    public void Manifest_CountsFiles_AndChangesWithContentNamesAndExtraFiles()
    {
        var dir = Mod(local, "m", "x.mod", ("About/About.xml", About("x.mod")), ("Defs/a.xml", "<a/>"),
            ("Assemblies/x.dll", "bin"));

        var first = ModFolderManifest.Compute("x.mod", dir);
        var again = ModFolderManifest.Compute("x.mod", dir);

        first.FileCount.Should().Be(3);
        first.Sha256.Should().MatchRegex("^[0-9a-f]{64}$").And.Be(again.Sha256);
        first.Lines.Should().Contain(l => l.StartsWith("Defs/a.xml\t4\t"));

        File.WriteAllText(Path.Combine(dir, "Defs", "a.xml"), "<b/>");
        var edited = ModFolderManifest.Compute("x.mod", dir);
        edited.Sha256.Should().NotBe(first.Sha256);
        edited.FileCount.Should().Be(3);

        File.Move(Path.Combine(dir, "Defs", "a.xml"), Path.Combine(dir, "Defs", "c.xml"));
        var renamed = ModFolderManifest.Compute("x.mod", dir);
        renamed.Sha256.Should().NotBe(edited.Sha256);

        File.WriteAllText(Path.Combine(dir, "extra.txt"), "");
        var extra = ModFolderManifest.Compute("x.mod", dir);
        extra.FileCount.Should().Be(4);
        extra.Sha256.Should().NotBe(renamed.Sha256);
    }

    // The import.

    private void WriteDefinition(string name, string text)
    {
        var dir = layout.ModSetDir(name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(layout.ModSetDefinitionPath(name), text);
    }

    private string Workshop(string id, string packageId, params (string Path, string Text)[] files) =>
        Mod(workshop, id, packageId, files.Prepend(("About/About.xml", About(packageId))).ToArray());

    private static string Mod(string parent, string folder, string packageId, params (string Path, string Text)[] files)
    {
        var dir = Path.Combine(parent, folder);
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        return dir;
    }

    private static string About(string packageId) =>
        $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ModMetaData>\n  <name>{packageId}</name>\n" +
        $"  <packageId>{packageId}</packageId>\n</ModMetaData>\n";

    private void ListB()
    {
        Workshop("111", "Brrainz.Harmony2", ("Assemblies/h.dll", "h"));
        Workshop("222", "Brucethegoose.RimHUD", ("Defs/hud.xml", "<hud/>"), ("Languages/en.xml", "<l/>"));
        Mod(local, "compat", "rwmt.multiplayercompatibility",
            ("About/About.xml", About("rwmt.multiplayercompatibility")), ("Assemblies/compat.dll", "compat"));
        WriteDefinition("listB",
            $"rwmt.multiplayercompatibility | {Path.Combine(local, "compat")}\n" +
            "brrainz.harmony2 | workshop:111\n" +
            "brucethegoose.rimhud | workshop:222 | windowed-only\n");
    }

    private static string TreeHash(string dir) =>
        string.Join("\n", Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(dir, p)
                         + (File.Exists(p) ? ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))) : "")));

    [Test]
    public void Import_CopiesWorkshopAndFolderSources_AndRecordsFileCountsAndHashes()
    {
        ListB();

        var report = ModSetStore.Import(layout, "listB", workshop);

        var mods = layout.ModSetModsDir("listB");
        File.ReadAllText(Path.Combine(mods, "brucethegoose.rimhud", "Defs", "hud.xml")).Should().Be("<hud/>");
        File.ReadAllText(Path.Combine(mods, "rwmt.multiplayercompatibility", "Assemblies", "compat.dll"))
            .Should().Be("compat");
        var lines = File.ReadAllLines(layout.ModSetManifestPath("listB"));
        lines.Should().HaveCount(3);
        lines[0].Should().StartWith("rwmt.multiplayercompatibility|2|");
        lines[1].Should().StartWith("brrainz.harmony2|2|");
        lines[2].Should().StartWith("brucethegoose.rimhud|3|");
        lines[2].Split('|')[2].Should()
            .Be(ModFolderManifest.Compute("x", Path.Combine(mods, "brucethegoose.rimhud")).Sha256);
        File.ReadAllText(Path.Combine(layout.ModSetDir("listB"), "manifests", "brucethegoose.rimhud.txt"))
            .Should().Contain("Defs/hud.xml\t6\t");
        report.Should().Contain(l => l.Contains("brucethegoose.rimhud") && l.Contains("3 files"));
        report.Last().Should().Contain(ModSetStore.Load(layout, "listB").Hash);
    }

    [Test]
    public void Import_ReadsTheSourcesOnly()
    {
        ListB();
        var before = (TreeHash(workshop), TreeHash(local));

        ModSetStore.Import(layout, "listB", workshop);

        (TreeHash(workshop), TreeHash(local)).Should().Be(before);
        Directory.GetFileSystemEntries(layout.Root).Select(Path.GetFileName).Should().Equal("modsets");
    }

    [Test]
    public void Import_RefusesAMissingSource_AndWritesNothing()
    {
        ListB();
        Directory.Delete(Path.Combine(workshop, "222"), true);

        var act = () => ModSetStore.Import(layout, "listB", workshop);

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("brucethegoose.rimhud")
            && e.Message.Contains("workshop:222") && e.Message.Contains("is missing"));
        Directory.Exists(layout.ModSetModsDir("listB")).Should().BeFalse();
        File.Exists(layout.ModSetManifestPath("listB")).Should().BeFalse();
    }

    [Test]
    public void Import_RefusesASourceWithAnotherPackageId()
    {
        ListB();
        File.WriteAllText(Path.Combine(workshop, "111", "About", "About.xml"), About("someone.else"));

        var act = () => ModSetStore.Import(layout, "listB", workshop);

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("brrainz.harmony2")
            && e.Message.Contains("someone.else"));
        Directory.Exists(layout.ModSetModsDir("listB")).Should().BeFalse();
    }

    [Test]
    public void Import_AcceptsAPackageIdInAnotherCase()
    {
        ListB();
        File.WriteAllText(Path.Combine(workshop, "111", "About", "About.xml"), About("BRRAINZ.HARMONY2"));

        var act = () => ModSetStore.Import(layout, "listB", workshop);

        act.Should().NotThrow();
    }

    [Test]
    public void Import_RefusesASourceWithoutAbout()
    {
        ListB();
        File.Delete(Path.Combine(workshop, "111", "About", "About.xml"));

        var act = () => ModSetStore.Import(layout, "listB", workshop);

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("has no About/About.xml"));
    }

    [Test]
    public void Import_RefusesAMissingDefinition()
    {
        var act = () => ModSetStore.Import(layout, "nothing", workshop);

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("no definition at"));
    }

    [Test]
    public void Import_ASecondTimeReplacesTheCopies()
    {
        ListB();
        ModSetStore.Import(layout, "listB", workshop);
        File.WriteAllText(Path.Combine(workshop, "222", "Defs", "hud.xml"), "<hud2/>");
        File.WriteAllText(Path.Combine(layout.ModSetModsDir("listB"), "brucethegoose.rimhud", "stale.txt"), "x");

        ModSetStore.Import(layout, "listB", workshop);

        var copy = Path.Combine(layout.ModSetModsDir("listB"), "brucethegoose.rimhud");
        File.ReadAllText(Path.Combine(copy, "Defs", "hud.xml")).Should().Be("<hud2/>");
        File.Exists(Path.Combine(copy, "stale.txt")).Should().BeFalse();
        ModSetStore.Load(layout, "listB").Should().NotBeNull();
    }

    [TestCase("..")]
    [TestCase("a/b")]
    [TestCase("")]
    public void Import_RefusesANameThatIsNotPlain(string name)
    {
        var act = () => ModSetStore.Import(layout, name, workshop);

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("plain name"));
    }

    // What a run verifies.

    [Test]
    public void Load_ReturnsTheSetInOrder_WithAStableHash()
    {
        ListB();
        ModSetStore.Import(layout, "listB", workshop);

        var set = ModSetStore.Load(layout, "listB");
        var again = ModSetStore.Load(layout, "listB");

        set.Name.Should().Be("listB");
        set.Mods.Select(m => m.Id).Should().Equal("rwmt.multiplayercompatibility", "brrainz.harmony2",
            "brucethegoose.rimhud");
        set.Hash.Should().MatchRegex("^[0-9a-f]{64}$").And.Be(again.Hash);
        var manifestText = string.Join("\n", File.ReadAllLines(layout.ModSetManifestPath("listB"))) + "\n";
        set.Hash.Should()
            .Be(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifestText))).ToLowerInvariant());
    }

    [Test]
    public void Load_RefusesAMissingDefinition_AManifestAndAModFolder()
    {
        var none = () => ModSetStore.Load(layout, "listB");
        none.Should().Throw<ModSetException>().Where(e => e.Message.Contains("no definition at"));

        ListB();
        var noManifest = () => ModSetStore.Load(layout, "listB");
        noManifest.Should().Throw<ModSetException>().Where(e => e.Message.Contains("no manifest at")
            && e.Message.Contains("modset import listB"));

        ModSetStore.Import(layout, "listB", workshop);
        Directory.Delete(Path.Combine(layout.ModSetModsDir("listB"), "brrainz.harmony2"), true);
        var missing = () => ModSetStore.Load(layout, "listB");
        missing.Should().Throw<ModSetException>().Where(e => e.Message.Contains("brrainz.harmony2 is missing"));
    }

    [Test]
    public void Load_RefusesAModWhoseFilesChanged_AnAddedFileAndAChangedDefinition()
    {
        ListB();
        ModSetStore.Import(layout, "listB", workshop);
        var rimhud = Path.Combine(layout.ModSetModsDir("listB"), "brucethegoose.rimhud");

        File.WriteAllText(Path.Combine(rimhud, "Defs", "hud.xml"), "<hud!/>");
        var changed = () => ModSetStore.Load(layout, "listB");
        changed.Should().Throw<ModSetException>().Where(e => e.Message.Contains("brucethegoose.rimhud")
            && e.Message.Contains("no longer matches its manifest") && e.Message.Contains("Defs/hud.xml"));

        File.WriteAllText(Path.Combine(rimhud, "Defs", "hud.xml"), "<hud/>");
        ModSetStore.Load(layout, "listB").Should().NotBeNull();

        File.WriteAllText(Path.Combine(rimhud, "added.txt"), "x");
        var added = () => ModSetStore.Load(layout, "listB");
        added.Should().Throw<ModSetException>().Where(e => e.Message.Contains("3 files recorded, 4 found")
            && e.Message.Contains("added.txt"));
        File.Delete(Path.Combine(rimhud, "added.txt"));

        File.AppendAllText(layout.ModSetDefinitionPath("listB"), "another.mod | workshop:9\n");
        var edited = () => ModSetStore.Load(layout, "listB");
        edited.Should().Throw<ModSetException>().Where(e => e.Message.Contains("another.mod")
            && e.Message.Contains("not in the manifest"));
    }

    [Test]
    public void Load_RefusesAReorderedDefinition_WithTheLoadOrderText()
    {
        ListB();
        ModSetStore.Import(layout, "listB", workshop);
        var lines = File.ReadAllLines(layout.ModSetDefinitionPath("listB"));
        File.WriteAllLines(layout.ModSetDefinitionPath("listB"), new[] { lines[1], lines[0], lines[2] });

        var act = () => ModSetStore.Load(layout, "listB");

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("the load order differs from the manifest")
            && !e.Message.Contains("no longer matches"));
    }

    [Test]
    public void Load_RefusesADefinitionThatLostAMod()
    {
        ListB();
        ModSetStore.Import(layout, "listB", workshop);
        WriteDefinition("listB", "brrainz.harmony2 | workshop:111\n");

        var act = () => ModSetStore.Load(layout, "listB");

        act.Should().Throw<ModSetException>().Where(e => e.Message.Contains("manifest lists 3 mods")
            && e.Message.Contains("the definition lists 1"));
    }

    // The ModsConfig of a set and the windowed-only rule.

    private ModSet LoadedSet()
    {
        ListB();
        ModSetStore.Import(layout, "listB", workshop);
        return ModSetStore.Load(layout, "listB");
    }

    [Test]
    public void ActiveIds_TheWindowedOnlyModLoadsOnlyWhenBothRolesAreWindowed()
    {
        var set = LoadedSet();
        var all = new[] { "rwmt.multiplayercompatibility", "brrainz.harmony2", "brucethegoose.rimhud" };
        var plain = new[] { "rwmt.multiplayercompatibility", "brrainz.harmony2" };

        set.ActiveIds(LaunchMode.Windowed, LaunchMode.Windowed).Should().Equal(all);
        set.DroppedIds(LaunchMode.Windowed, LaunchMode.Windowed).Should().BeEmpty();
        // Two joiners with different mod lists stall Multiplayer's join check, so a mixed run drops it from both.
        foreach (var (a, b) in new[] { (LaunchMode.Batch, LaunchMode.Batch), (LaunchMode.Windowed, LaunchMode.Batch),
                     (LaunchMode.Batch, LaunchMode.Windowed) })
        {
            set.ActiveIds(a, b).Should().Equal(plain);
            set.DroppedIds(a, b).Should().Equal("brucethegoose.rimhud");
        }
    }

    [Test]
    public void ActiveIds_AreLowerCase_AsTheGameWritesThem()
    {
        Workshop("333", "Some.Mixed.Case", ("a.dll", "a"));
        WriteDefinition("cased", "Some.Mixed.Case | workshop:333\n");
        ModSetStore.Import(layout, "cased", workshop);

        var set = ModSetStore.Load(layout, "cased");

        set.ActiveIds(LaunchMode.Batch, LaunchMode.Batch).Should().Equal("some.mixed.case");
        InstanceTemplate.ModsConfigXml("1.6.4871 rev590", set, LaunchMode.Batch, LaunchMode.Batch)
            .Should().Contain("    <li>some.mixed.case</li>").And.NotContain("Some.Mixed.Case");
    }

    [Test]
    public void ModsConfig_WithASet_AddsTheSetAfterTheHarnessMods_AndLeavesTheRestAlone()
    {
        var set = LoadedSet();

        var batch = InstanceTemplate.ModsConfigXml("1.6.4871 rev590", set, LaunchMode.Batch, LaunchMode.Batch)
            .Split("\r\n");
        var plain = InstanceTemplate.ModsConfigXml("1.6.4871 rev590").Split("\r\n");

        var start = Array.IndexOf(batch, "    <li>lordrevan.multiplayer</li>");
        start.Should().BeGreaterThan(0);
        batch.Skip(start + 1).Take(3).Should().Equal("    <li>rwmt.multiplayercompatibility</li>",
            "    <li>brrainz.harmony2</li>", "  </activeMods>");
        batch.Should().NotContain("    <li>brucethegoose.rimhud</li>");
        InstanceTemplate.ModsConfigXml("1.6.4871 rev590", set, LaunchMode.Windowed, LaunchMode.Batch).Split("\r\n")
            .Should().NotContain("    <li>brucethegoose.rimhud</li>");
        InstanceTemplate.ModsConfigXml("1.6.4871 rev590", set, LaunchMode.Windowed, LaunchMode.Windowed).Split("\r\n")
            .Should().Contain("    <li>brucethegoose.rimhud</li>");
        // Everything but the set's lines is the harness's own file.
        batch.Where(l => !l.Contains("compatibility") && !l.Contains("harmony2")).Should().Equal(plain);
    }

    [Test]
    public void ModsConfig_WithoutASet_IsTheFileOfToday()
    {
        InstanceTemplate.ModsConfigXml("1.6.4871 rev590", null, LaunchMode.Batch, LaunchMode.Batch)
            .Should().Be(InstanceTemplate.ModsConfigXml("1.6.4871 rev590"));
        var dir = Path.Combine(temp, "inst");

        InstanceTemplate.Write(dir, "1.6.4871 rev590", LaunchMode.Batch, "unused");

        File.ReadAllText(Path.Combine(dir, "Config", "ModsConfig.xml"))
            .Should().Be(InstanceTemplate.ModsConfigXml("1.6.4871 rev590"));
    }

    [Test]
    public void Write_WithASet_WritesTheSameModListForBothRoles()
    {
        var set = LoadedSet();
        var a = Path.Combine(temp, "a");
        var b = Path.Combine(temp, "b");
        var prefs = Path.Combine(temp, "prefs.xml");
        File.WriteAllText(prefs, "<Prefs/>");

        InstanceTemplate.Write(a, "1.6.4871 rev590", LaunchMode.Windowed, prefs, set, LaunchMode.Windowed,
            LaunchMode.Batch);
        InstanceTemplate.Write(b, "1.6.4871 rev590", LaunchMode.Batch, prefs, set, LaunchMode.Windowed,
            LaunchMode.Batch);

        var textA = File.ReadAllText(Path.Combine(a, "Config", "ModsConfig.xml"));
        textA.Should().Contain("brrainz.harmony2").And.NotContain("brucethegoose.rimhud");
        File.ReadAllText(Path.Combine(b, "Config", "ModsConfig.xml")).Should().Be(textA);
        var c = Path.Combine(temp, "c");
        InstanceTemplate.Write(c, "1.6.4871 rev590", LaunchMode.Windowed, prefs, set, LaunchMode.Windowed,
            LaunchMode.Windowed);
        File.ReadAllText(Path.Combine(c, "Config", "ModsConfig.xml")).Should().Contain("brucethegoose.rimhud");
    }

    [Test]
    public void RunLines_NameTheSetItsHashAndTheModsDroppedFromBothRoles()
    {
        var set = LoadedSet();

        set.RunLines(LaunchMode.Batch, LaunchMode.Batch).Should().Equal(
            "modset=listB", $"modsetHash={set.Hash}", "modsetMods=3",
            "modsetDroppedA=brucethegoose.rimhud", "modsetDroppedB=brucethegoose.rimhud");
        set.RunLines(LaunchMode.Windowed, LaunchMode.Batch).Should().Equal(
            "modset=listB", $"modsetHash={set.Hash}", "modsetMods=3",
            "modsetDroppedA=brucethegoose.rimhud", "modsetDroppedB=brucethegoose.rimhud");
        set.RunLines(LaunchMode.Windowed, LaunchMode.Windowed).Should().Equal(
            "modset=listB", $"modsetHash={set.Hash}", "modsetMods=3");
    }

    // The install into the game copy.

    private string ModsOf(string folder = Version) => Path.Combine(layout.GameDir(folder), "Mods");

    private void GameCopy()
    {
        Directory.CreateDirectory(Path.Combine(ModsOf(), "Multiplayer"));
        File.WriteAllText(Path.Combine(ModsOf(), "Multiplayer", "harness-build.txt"), "sha=abc\n");
        Directory.CreateDirectory(Path.Combine(ModsOf(), "Prepatcher"));
        File.WriteAllText(Path.Combine(ModsOf(), "Prepatcher", "harness-source.txt"), "9fd1738\n");
    }

    [Test]
    public void Install_CopiesEachModIntoTheGameCopy_WithAMarker_AndTouchesNothingElse()
    {
        var set = LoadedSet();
        GameCopy();

        ModSetStore.Install(layout, set, Version, new FakeProcessTable()).Should().BeNull();

        var mods = ModsOf();
        Directory.GetDirectories(mods).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).Should().Equal(
            "Multiplayer", "Prepatcher", "ms-listB-brrainz.harmony2", "ms-listB-brucethegoose.rimhud",
            "ms-listB-rwmt.multiplayercompatibility");
        File.ReadAllText(Path.Combine(mods, "ms-listB-brucethegoose.rimhud", "Defs", "hud.xml")).Should().Be("<hud/>");
        File.ReadAllText(Path.Combine(mods, "ms-listB-brucethegoose.rimhud", "harness-modset.txt"))
            .Should().Contain("set=listB").And.Contain("id=brucethegoose.rimhud").And.Contain("files=3");
        File.ReadAllText(Path.Combine(mods, "Multiplayer", "harness-build.txt")).Should().Be("sha=abc\n");
        File.ReadAllText(Path.Combine(mods, "Prepatcher", "harness-source.txt")).Should().Be("9fd1738\n");
    }

    [Test]
    public void Install_ASecondTimeWritesNothing()
    {
        var set = LoadedSet();
        GameCopy();
        ModSetStore.Install(layout, set, Version, new FakeProcessTable());
        var marker = Path.Combine(ModsOf(), "ms-listB-brrainz.harmony2", "harness-modset.txt");
        var written = File.GetLastWriteTimeUtc(marker);
        File.SetLastWriteTimeUtc(marker, written.AddMinutes(-5));
        var before = File.GetLastWriteTimeUtc(marker);

        // A running game does not refuse an install that has nothing to write.
        var running = new FakeProcessTable();
        running.Processes.Add(new ProcessInfo(55, "RimWorldWin64",
            Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe"), DateTime.UtcNow));
        ModSetStore.Install(layout, set, Version, running).Should().BeNull();

        File.GetLastWriteTimeUtc(marker).Should().Be(before);
    }

    [Test]
    public void Install_CopiesAgainAFolderChangedSinceTheInstall_ByItsHashNotItsMarker()
    {
        var set = LoadedSet();
        GameCopy();
        ModSetStore.Install(layout, set, Version, new FakeProcessTable());
        var folder = Path.Combine(ModsOf(), "ms-listB-brucethegoose.rimhud");
        File.WriteAllText(Path.Combine(folder, "Defs", "hud.xml"), "<tampered/>");
        File.WriteAllText(Path.Combine(folder, "added.txt"), "x");
        var untouched = Path.Combine(ModsOf(), "ms-listB-brrainz.harmony2", "sentinel.txt");
        File.WriteAllText(untouched, "x");

        ModSetStore.Install(layout, set, Version, new FakeProcessTable()).Should().BeNull();

        File.ReadAllText(Path.Combine(folder, "Defs", "hud.xml")).Should().Be("<hud/>");
        File.Exists(Path.Combine(folder, "added.txt")).Should().BeFalse();
        // The sentinel sits in a folder the install left alone only if that folder matched; it does not match now.
        File.Exists(untouched).Should().BeFalse();
    }

    [Test]
    public void Install_InABatchSlot_WritesNothing_AndRefusesWhenAModNeedsCopying()
    {
        var set = LoadedSet();
        GameCopy();

        var refused = ModSetStore.Install(layout, set, Version, new FakeProcessTable(), exclusive: false);

        refused.Should().StartWith(ModSetStore.ExclusiveRefusalPrefix).And.Contain("--exclusive");
        ModSetStore.IsRefusal(refused!).Should().BeTrue();
        Directory.GetDirectories(ModsOf()).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).Should()
            .Equal("Multiplayer", "Prepatcher");

        ModSetStore.Install(layout, set, Version, new FakeProcessTable()).Should().BeNull();
        var other = Path.Combine(ModsOf(), "ms-oldSet-x");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(ModsOf(), "ms-listB-brrainz.harmony2", "added.txt"), "x");

        ModSetStore.Install(layout, set, Version, new FakeProcessTable(), exclusive: false)
            .Should().StartWith(ModSetStore.ExclusiveRefusalPrefix).And.Contain("brrainz.harmony2");
        File.Exists(Path.Combine(ModsOf(), "ms-listB-brrainz.harmony2", "added.txt")).Should().BeTrue();

        File.Delete(Path.Combine(ModsOf(), "ms-listB-brrainz.harmony2", "added.txt"));
        // Everything matches: a batch run goes on, and it leaves another set's folder alone.
        ModSetStore.Install(layout, set, Version, new FakeProcessTable(), exclusive: false).Should().BeNull();
        Directory.Exists(other).Should().BeTrue();
    }

    [Test]
    public void Install_VerifiesTheImportedCopiesAgain_UnderTheLock()
    {
        var set = LoadedSet();
        GameCopy();
        File.AppendAllText(Path.Combine(layout.ModSetModsDir("listB"), "brrainz.harmony2", "Assemblies", "h.dll"), "x");

        var text = ModSetStore.Install(layout, set, Version, new FakeProcessTable());

        text.Should().StartWith(ModSetStore.ChangedRefusalPrefix).And.Contain("no longer matches its manifest");
        ModSetStore.IsRefusal(text!).Should().BeTrue();
        Directory.GetDirectories(ModsOf()).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).Should()
            .Equal("Multiplayer", "Prepatcher");
    }

    [Test]
    public void Install_ReplacesAChangedMod_AndRemovesTheFoldersOfAnotherSet()
    {
        var set = LoadedSet();
        GameCopy();
        ModSetStore.Install(layout, set, Version, new FakeProcessTable());
        var other = Path.Combine(ModsOf(), "ms-oldSet-brrainz.harmony2");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(workshop, "222", "Defs", "hud.xml"), "<hud2/>");
        ModSetStore.Import(layout, "listB", workshop);
        set = ModSetStore.Load(layout, "listB");

        ModSetStore.Install(layout, set, Version, new FakeProcessTable()).Should().BeNull();

        Directory.Exists(other).Should().BeFalse();
        File.ReadAllText(Path.Combine(ModsOf(), "ms-listB-brucethegoose.rimhud", "Defs", "hud.xml"))
            .Should().Be("<hud2/>");
        Directory.Exists(Path.Combine(ModsOf(), "Multiplayer")).Should().BeTrue();
    }

    [Test]
    public void Install_RefusesWhileAHarnessGameRuns_AndWritesNothing()
    {
        var set = LoadedSet();
        GameCopy();
        var running = new FakeProcessTable();
        running.Processes.Add(new ProcessInfo(55, "RimWorldWin64",
            Path.Combine(layout.GameDir(Version), "RimWorldWin64.exe"), DateTime.UtcNow));

        var text = ModSetStore.Install(layout, set, Version, running);

        text.Should().Be("a harness game runs (pid 55)");
        Directory.GetDirectories(ModsOf()).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).Should()
            .Equal("Multiplayer", "Prepatcher");
    }

    [Test]
    public void Install_NamesAMissingGameCopy()
    {
        var set = LoadedSet();

        var text = ModSetStore.Install(layout, set, Version, new FakeProcessTable());

        text.Should().Contain("no game copy at");
    }
}
