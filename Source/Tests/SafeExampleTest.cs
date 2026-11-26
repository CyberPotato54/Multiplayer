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
}
