using System.Text.Json;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;

namespace Tests.Harness;

/// A run with --modset on the rig's fakes (A146): what it writes, what it refuses, and that a run without the option
/// writes what it wrote before.
[TestFixture]
public class ModSetRigTest
{
    private RigFixture f = null!;
    private string sources = null!;

    [SetUp]
    public void SetUp()
    {
        f = new RigFixture();
        f.Plays("a");
        f.Plays("b");
        sources = Path.Combine(Path.GetTempPath(), "mp-modset-rig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sources);
    }

    [TearDown]
    public void TearDown()
    {
        f.Dispose();
        try { Directory.Delete(sources, true); }
        catch (IOException) { }
    }

    private static string About(string id) =>
        $"<ModMetaData><name>{id}</name><packageId>{id}</packageId></ModMetaData>";

    private void MakeSet(string name = "listB")
    {
        var workshop = Path.Combine(sources, "workshop");
        foreach (var (folder, id) in new[] { ("1", "brrainz.harmony2"), ("2", "brucethegoose.rimhud") })
        {
            Directory.CreateDirectory(Path.Combine(workshop, folder, "About"));
            File.WriteAllText(Path.Combine(workshop, folder, "About", "About.xml"), About(id));
            File.WriteAllText(Path.Combine(workshop, folder, id + ".dll"), id);
        }

        var dir = f.Layout.ModSetDir(name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(f.Layout.ModSetDefinitionPath(name),
            "brrainz.harmony2 | workshop:1\nbrucethegoose.rimhud | workshop:2 | windowed-only\n");
        ModSetStore.Import(f.Layout, name, workshop);
    }

    private void PairRunEnds()
    {
        f.When(() => f.BothPlay, () =>
        {
            f.ServerClock = 18000;
            f.Block = Recordings.CleanBlock;
            f.Write("a", "mark name=end timer=18000");
            f.Write("b", "mark name=end timer=18000");
        });
        f.QuitsOnEnd("a");
        f.QuitsOnEnd("b");
    }

    private RunRequest Request(LaunchMode a = LaunchMode.Batch, LaunchMode b = LaunchMode.Batch,
        string? modSet = null) =>
        new("pair-run", "plain", 18000, 3, StandaloneDesyncCheck.Report, a, b, false) { ModSet = modSet };

    private string ModsConfig(string role) =>
        File.ReadAllText(Path.Combine(f.RunDir, role, "Config", "ModsConfig.xml"));

    private string RunTxt => File.ReadAllText(Path.Combine(f.RunDir, "run.txt"));

    private JsonElement Verdict()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")));
        return doc.RootElement.Clone();
    }

    private string[] ActiveMods(string role) => ModsConfig(role).Split("\r\n")
        .Where(l => l.StartsWith("    <li>", StringComparison.Ordinal)).Select(l => l.Substring(8, l.Length - 13))
        .ToArray();

    [Test]
    public void ModSetRun_LoadsTheSetAfterTheHarnessMods_AndDropsTheWindowedOnlyModFromBatchRoles()
    {
        MakeSet();
        PairRunEnds();

        f.Run(Request(modSet: "listB")).Should().Be(0);

        foreach (var role in new[] { "a", "b" })
        {
            ActiveMods(role).Take(9).Should().Equal(InstanceTemplate.ActiveMods);
            ActiveMods(role).Skip(9).Take(1).Should().Equal("brrainz.harmony2");
            ActiveMods(role).Should().NotContain("brucethegoose.rimhud");
        }

        var set = ModSetStore.Load(f.Layout, "listB");
        RunTxt.Should().Contain("modset=listB\n").And.Contain($"modsetHash={set.Hash}\n")
            .And.Contain("modsetMods=2\n").And.Contain("modsetDroppedA=brucethegoose.rimhud\n")
            .And.Contain("modsetDroppedB=brucethegoose.rimhud\n");
        var verdict = Verdict().GetProperty("modset");
        verdict.GetProperty("name").GetString().Should().Be("listB");
        verdict.GetProperty("hash").GetString().Should().Be(set.Hash);
        verdict.GetProperty("mods").EnumerateArray().Select(e => e.GetString()).Should().Equal("brrainz.harmony2",
            "brucethegoose.rimhud");
        verdict.GetProperty("dropped").GetProperty("a").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("brucethegoose.rimhud");
        Directory.Exists(Path.Combine(f.Root, "game", "1.6.4871", "Mods", "ms-listB-brucethegoose.rimhud"))
            .Should().BeTrue();
        f.Out.ToString().Should().Contain("modset listB");
    }

    [Test]
    public void ModSetRun_Mixed_DropsTheWindowedOnlyModFromBothRoles_SoTheJoinCheckSeesOneList()
    {
        MakeSet();
        f.Concurrent("ownerWindow = \"00:00-23:59\"\n");
        PairRunEnds();

        f.Run(Request(LaunchMode.Windowed, LaunchMode.Batch, "listB")).Should().Be(0);

        ActiveMods("a").Should().NotContain("brucethegoose.rimhud");
        ActiveMods("b").Should().Equal(ActiveMods("a"));
        RunTxt.Should().Contain("modsetDroppedA=brucethegoose.rimhud\n")
            .And.Contain("modsetDroppedB=brucethegoose.rimhud\n");
        Verdict().GetProperty("modset").GetProperty("dropped").GetProperty("a").GetArrayLength().Should().Be(1);
    }

    [Test]
    public void ModSetRun_Windowed_LoadsTheWindowedOnlyModOnBothRoles()
    {
        MakeSet();
        f.Concurrent("ownerWindow = \"00:00-23:59\"\n");
        PairRunEnds();

        f.Run(Request(LaunchMode.Windowed, LaunchMode.Windowed, "listB")).Should().Be(0);

        ActiveMods("a").Should().Contain("brucethegoose.rimhud");
        ActiveMods("b").Should().Equal(ActiveMods("a"));
        RunTxt.Should().NotContain("modsetDropped");
        Verdict().GetProperty("modset").GetProperty("dropped").GetProperty("a").GetArrayLength().Should().Be(0);
    }

    [Test]
    public void ModSetRun_InABatchSlot_RefusesToInstall_AndRunsOnceTheExclusiveRunInstalledIt()
    {
        MakeSet();
        f.Concurrent();

        f.Run(Request(modSet: "listB")).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: " + ModSetStore.ExclusiveRefusalPrefix).And.Contain("--exclusive");
        Directory.GetDirectories(Path.Combine(f.Root, "game", "1.6.4871", "Mods")).Select(Path.GetFileName)
            .Should().Equal("Multiplayer");

        PairRunEnds();
        var exclusive = Request(modSet: "listB") with { Exclusive = true };
        f.Run(exclusive).Should().Be(0);
        Directory.GetDirectories(Path.Combine(f.Root, "game", "1.6.4871", "Mods")).Select(Path.GetFileName)
            .Should().Contain("ms-listB-brrainz.harmony2");

        f.Out.GetStringBuilder().Clear();
        // The installed set matches, so a batch run gets past the install (the fixture's games play only once).
        f.Run(Request(modSet: "listB"));
        f.Out.ToString().Should().Contain("modset listB: 2 mods").And.Contain("run folder")
            .And.NotContain(ModSetStore.ExclusiveRefusalPrefix);
    }

    [Test]
    public void ModSetRun_RefusesAMissingSet_WithExitFour_AndNoRunFolder()
    {
        f.Run(Request(modSet: "listB")).Should().Be(4);

        f.Out.ToString().Should().Contain("refused: modset listB: no definition at");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();
        f.Server.Should().BeNull();
    }

    [Test]
    public void ModSetRun_RefusesAModThatNoLongerMatchesItsManifest()
    {
        MakeSet();
        File.AppendAllText(Path.Combine(f.Layout.ModSetModsDir("listB"), "brrainz.harmony2", "brrainz.harmony2.dll"),
            "x");

        f.Run(Request(modSet: "listB")).Should().Be(4);

        f.Out.ToString().Should().Contain("brrainz.harmony2 no longer matches its manifest");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();
        Directory.GetDirectories(Path.Combine(f.Root, "game", "1.6.4871", "Mods")).Select(Path.GetFileName)
            .Should().Equal("Multiplayer");
    }

    [Test]
    public void ModSetRun_RefusesWhileAHarnessGameRuns_BeforeAnyRunFolder()
    {
        MakeSet();
        f.Table.Processes.Add(new ProcessInfo(77, "RimWorldWin64",
            Path.Combine(f.Root, "game", "1.6.4871", "RimWorldWin64.exe"), DateTime.UtcNow));

        f.Run(Request(modSet: "listB")).Should().Be(4);

        f.Out.ToString().Should().Contain("refused:");
        Directory.Exists(Path.Combine(f.Root, "runs")).Should().BeFalse();
    }

    [Test]
    public void RunWithoutAModSet_WritesWhatItWroteBefore()
    {
        MakeSet();
        PairRunEnds();

        f.Run(Request()).Should().Be(0);

        RunTxt.Should().NotContain("modset");
        ModsConfig("a").Should().Be(InstanceTemplate.ModsConfigXml("1.6.4871 rev590"));
        ModsConfig("b").Should().Be(InstanceTemplate.ModsConfigXml("1.6.4871 rev590"));
        Verdict().TryGetProperty("modset", out _).Should().BeFalse();
        File.ReadAllText(Path.Combine(f.RunDir, "verdict.json")).Should().NotContain("modset");
        Directory.GetDirectories(Path.Combine(f.Root, "game", "1.6.4871", "Mods")).Select(Path.GetFileName)
            .Should().Equal("Multiplayer");
        f.Out.ToString().Should().NotContain("modset");
    }
}
