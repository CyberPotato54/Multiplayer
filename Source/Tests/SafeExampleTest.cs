using System.Linq;
using Multiplayer.Common;

namespace Tests;

// Final sweep M-3 and M-2 (A266 lane B): deploy/settings.example.toml holds the safe setup, accounts on, factions Owned
// and the mod pin on. The defaults in code stay as they were, so a settings.toml without these keys reads as before.
[TestFixture]
public class SafeExampleTest
{
    private static string Example()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);
        return File.ReadAllText(Path.Combine(dir!, "deploy", "settings.example.toml"));
    }

    [Test]
    public void TheExample_HoldsAccountsOwnedAndThePin()
    {
        var read = SettingsFile.Read(Example());

        Assert.That(read.Problem, Is.Null);
        Assert.That(read.Tables.Identity.Accounts, Is.True);
        Assert.That(read.Tables.Identity.Factions, Is.EqualTo(FactionMemoryMode.Owned));
        Assert.That(read.Tables.History.Mods.Pin, Is.EqualTo(PinMode.On));
        Assert.That(read.Tables.Identity.CheckAgainst(read.Flat), Is.Null);
    }

    [Test]
    public void AFileWithoutTheKeys_KeepsTheOldDefaults()
    {
        var read = SettingsFile.Read("gameName = \"T\"\n");

        Assert.That(read.Tables.Identity.Accounts, Is.False);
        Assert.That(read.Tables.Identity.Factions, Is.EqualTo(FactionMemoryMode.Off));
        Assert.That(read.Tables.History.Mods.Pin, Is.EqualTo(PinMode.Off));
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);
        return File.ReadAllText(Path.Combine(new[] { dir! }.Concat(parts).ToArray()));
    }

    [Test]
    public void Example_TurnsTheHoldsOn()
    {
        var lag = SettingsFile.Read(Example()).Tables.Lag;

        Assert.That(lag.HoldMaps, Is.True);
        Assert.That(lag.MapSpeed, Is.EqualTo(MapSpeedRule.Owners));
        Assert.That(lag.WaitSeconds, Is.EqualTo(20));
    }

    [Test]
    public void Example_StillAsksNothingElseOfAnExistingWorld()
    {
        var lag = SettingsFile.Read(Example()).Tables.Lag;

        Assert.That(lag.ReassertSeconds, Is.EqualTo(300));
        Assert.That(lag.MaxMapsPerFaction, Is.EqualTo(8));
        Assert.That(lag.PauseBehindTicks, Is.EqualTo(90));
        Assert.That(lag.CatchUpTicks, Is.EqualTo(30));
    }

    // Ruling: "default" is the example file, the presets and the first-run window. A key that is missing keeps the
    // value of 0.1.2, so an upgraded server plays as before. Do not change these three by accident.
    [TestCase("gameName = \"T\"\n")]
    [TestCase("gameName = \"T\"\n[lag]\npauseBehindTicks = 90\n[offline]\nreassertSeconds = 300\n")]
    public void AMissingKey_KeepsHoldsOff_EveryoneAndNoWait(string toml)
    {
        var lag = SettingsFile.Read(toml).Tables.Lag;

        Assert.That(lag.HoldMaps, Is.False);
        Assert.That(lag.MapSpeed, Is.EqualTo(MapSpeedRule.Everyone));
        Assert.That(lag.WaitSeconds, Is.EqualTo(0));
        Assert.That(LagSettings.Default.HoldMaps, Is.False);
        Assert.That(LagSettings.Default.MapSpeed, Is.EqualTo(MapSpeedRule.Everyone));
        Assert.That(LagSettings.Default.WaitSeconds, Is.EqualTo(0));
    }

    [Test]
    public void TheFirstRunFile_SaysTheSwitchToTheExampleTurnsTheHoldsOn_AndNamesNoPreset()
    {
        var text = RepoFile("deploy", "settings.first-run.toml");
        var read = SettingsFile.Read(text);

        Assert.That(text, Does.Contain("colony holds"));
        Assert.That(read.Flat.preset, Is.EqualTo(""));
        Assert.That(read.Tables.Identity.Accounts, Is.False);
    }

    [Test]
    public void TheDocs_NoLongerTellOwnersToWaitForTheChecks()
    {
        var unraid = RepoFile("docs", "hosting-unraid.md");

        Assert.That(unraid, Does.Not.Contain("Leave `waitSeconds` at 0 until the checks in the game"));
        Assert.That(unraid, Does.Not.Contain("once the checks in the game have passed"));
        Assert.That(unraid, Does.Not.Contain("After the checks in the game for"));
        Assert.That(unraid, Does.Contain("starts with `waitSeconds = 20`"));
        Assert.That(Example(), Does.Not.Contain("After the owner checks pass"));
    }

    [TestCase("docs", "hosting.md")]
    [TestCase("docs", "hosting-unraid.md")]
    [TestCase("docs", "joining.md")]
    [TestCase("deploy", "unraid", "my-rimworld-mp.xml")]
    [TestCase("Source", "Server", "docker-compose.yml")]
    public void EveryHostingText_SaysANewServerStartsWithTheHoldsOn(params string[] path)
    {
        Assert.That(RepoFile(path), Does.Contain("colony holds"));
    }
}
