using Multiplayer.Common;

namespace Tests;

// Item 3: the active list and the configs of the Sync with server restart.
[TestFixture]
public class ModSyncRulesTest
{
    // Final sweep H-1: a server's config names must not lead the client's write out of its temp folder.
    [TestCase("brrainz.harmony", true)]
    [TestCase("ModSettings", true)]
    [TestCase("Mod_x_y", true)]
    [TestCase("a/../../Config", false)]
    [TestCase("/../Config/ModsConfig", false)]
    [TestCase("..\\..\\x", false)]
    [TestCase("..", false)]
    [TestCase("C:x", false)]
    [TestCase("a\0b", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsSafeConfigName_AcceptsOnlyPlainNames(string? part, bool safe)
    {
        Assert.That(ModSyncRules.IsSafeConfigName(part), Is.EqualTo(safe));
    }

    [Test]
    public void SaveConfigs_WritesOnlyThroughTheCheckedName()
    {
        // The writer is client code (Verse); pin that it checks both names and writes through GetConfigPath.
        var src = System.IO.File.ReadAllText(ClientSource.File("Util/SyncConfigs.cs"));
        var save = src.Substring(src.IndexOf("public static void SaveConfigs", StringComparison.Ordinal));
        save = save.Substring(0, save.IndexOf("public static string[] ignoredConfigsModIds", StringComparison.Ordinal));
        Assert.That(save, Does.Contain("ModSyncRules.IsSafeConfigName(config.ModId)"));
        Assert.That(save, Does.Contain("ModSyncRules.IsSafeConfigName(config.FileName)"));
        Assert.That(save, Does.Contain("GetConfigPath(config.ModId, config.FileName)"));
        Assert.That(save, Does.Not.Contain("$\"Mod_{config.ModId}_{config.FileName}.xml\""));
    }

    [Test]
    public void AModWithALocalCopy_UsesThePlainPackageId_EvenWhenTheSteamCopyWasActive()
    {
        Assert.That(ModSyncRules.ActiveId("brrainz.harmony", "brrainz.harmony_steam", true), Is.EqualTo("brrainz.harmony"));
        Assert.That(ModSyncRules.ActiveId("brrainz.harmony", null, true), Is.EqualTo("brrainz.harmony"));
        Assert.That(ModSyncRules.ActiveId("brrainz.harmony", "brrainz.harmony", true), Is.EqualTo("brrainz.harmony"));
    }

    [Test]
    public void WithoutALocalCopy_AnActiveCopyStays()
    {
        Assert.That(ModSyncRules.ActiveId("brrainz.harmony", "brrainz.harmony_steam", false), Is.EqualTo("brrainz.harmony_steam"));
        Assert.That(ModSyncRules.ActiveId("brrainz.harmony", "brrainz.harmony", false), Is.EqualTo("brrainz.harmony"));
    }

    [Test]
    public void WithoutALocalCopyOrAnActiveOne_ANewModUsesTheSteamCopy()
    {
        Assert.That(ModSyncRules.ActiveId("fluffy.colonymanager", null, false), Is.EqualTo("fluffy.colonymanager_steam"));
    }

    [Test]
    public void Ludeon_KeepsItsPlainId()
    {
        Assert.That(ModSyncRules.ActiveId("ludeon.rimworld.royalty", null, false), Is.EqualTo("ludeon.rimworld.royalty"));
        Assert.That(ModSyncRules.ActiveId("Ludeon.RimWorld", null, false), Is.EqualTo("Ludeon.RimWorld"));
    }

    [Test]
    public void ConfigsToWrite_DropsTheIgnoredMods_TheErrorEntriesAndKeepsTheRest()
    {
        var configs = new[]
        {
            new ServerConfig("fluffy.colonymanager", "ColonyManagerMod", "<a/>"),
            new ServerConfig("brrainz.cameraplus", "CameraPlusMod", "<b/>"),
            new ServerConfig("Jaxe.RimHUD", "RimHUDMod", "<c/>"),
            new ServerConfig("bad.mod", "ERROR", ""),
            new ServerConfig("unlimitedhugs.hugslib", "ModSettings", "<d/>"),
        };
        var kept = ModSyncRules.ConfigsToWrite(configs, ["brrainz.cameraplus", "jaxe.rimhud"]);
        Assert.That(kept.Select(c => c.ModId), Is.EqualTo(new[] { "fluffy.colonymanager", "unlimitedhugs.hugslib" }));
    }

    private static readonly string[] None = [];

    [Test]
    public void ConfigsToSetAside_AListedModWithAFileAndNoServerEntry_IsSetAside()
    {
        var server = new[] { new ServerConfig("fluffy.colonymanager", "ColonyManagerMod", "<a/>") };
        var local = new[]
        {
            ("Mlie.Numbers", "NumbersMod"), ("fluffy.colonymanager", "ColonyManagerMod"), ("not.listed", "Other"),
            ("brrainz.cameraplus", "CameraPlusMod"),
        };
        var set = ModSyncRules.ConfigsToSetAside(["mlie.numbers", "fluffy.colonymanager", "brrainz.cameraplus"], server,
            ["brrainz.cameraplus"], local);
        Assert.That(set, Is.EqualTo(new[] { ("Mlie.Numbers", "NumbersMod") }));
    }

    [Test]
    public void ConfigsToSetAside_AServerEntryOfAnotherFileOfTheSameMod_DoesNotKeepThisFile()
    {
        var server = new[] { new ServerConfig("a.mod", "One", "<a/>") };
        var set = ModSyncRules.ConfigsToSetAside(["a.mod"], server, None, [("a.mod", "One"), ("a.mod", "Two")]);
        Assert.That(set, Is.EqualTo(new[] { ("a.mod", "Two") }));
    }

    [Test]
    public void ChangedConfigs_KeepsOnlyTheFilesThatAreMissingOrDiffer()
    {
        var configs = new[]
        {
            new ServerConfig("a", "One", "<same/>"), new ServerConfig("b", "Two", "<new/>"),
            new ServerConfig("c", "Three", "<x/>"),
        };
        var existing = new Dictionary<string, string> { ["One"] = "<same/>", ["Two"] = "<old/>" };
        var changed = ModSyncRules.ChangedConfigs(configs, c => existing.GetValueOrDefault(c.FileName));
        Assert.That(changed.Select(c => c.FileName), Is.EqualTo(new[] { "Two", "Three" }));
    }
}
