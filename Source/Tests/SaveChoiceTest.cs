using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SaveChoiceTest
{
    [Test]
    public void ModsDiffer_IsFalse_ForTheSameSet_InAnotherOrder_AndWithSteamSuffixes()
    {
        Assert.That(SaveChoice.ModsDiffer(["a.mod", "B.Mod_steam"], ["b.mod", "a.mod_local"]), Is.False);
        Assert.That(SaveChoice.ModsDiffer([], []), Is.False);
    }

    [Test]
    public void ModsDiffer_IsTrue_ForOneExtraOrOneMissing()
    {
        Assert.That(SaveChoice.ModsDiffer(["a.mod", "b.mod"], ["a.mod"]), Is.True);
        Assert.That(SaveChoice.ModsDiffer(["a.mod"], ["a.mod", "b.mod"]), Is.True);
        Assert.That(SaveChoice.ModsDiffer(["a.mod"], ["c.mod"]), Is.True);
    }

    [Test]
    public void TheWords_AreTheDesignWords()
    {
        Assert.That(BootstrapTexts.UseExistingSave, Is.EqualTo("Use an existing save"));
        Assert.That(BootstrapTexts.UseThisSave, Is.EqualTo("Use this save"));
        Assert.That(BootstrapTexts.LoadingSave, Is.EqualTo("Loading the save..."));
        Assert.That(BootstrapTexts.NoColonist,
            Is.EqualTo("This save has no colonist the window can wait for. Closing the window ends this start: reconnect to the server and choose another save."));
        Assert.That(BootstrapTexts.ExistingSaveNote, Is.EqualTo(
            "The server's world will be this save, with the rules above. A save made without multiplayer has one colony " +
            "(faction). It becomes the host colony: the user who uploads it must be the host or an admin when the final server " +
            "starts. Other players start their own colonies when they join, and you cannot give them colonies of the save."));
        Assert.That(BootstrapTexts.ModsDifferNote, Is.EqualTo(
            "This save was made with other mods than the ones active now. The server will pin the mods that are active now. " +
            "Restart the game with the save's mods first if you want the same list."));
    }
}
