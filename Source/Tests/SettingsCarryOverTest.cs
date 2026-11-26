using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class SettingsCarryOverTest
{
    private const string OldName = "Mod_Multiplayer_Multiplayer.xml";
    private const string NewName = "Mod_3601234567_Multiplayer.xml";

    [Test]
    public void Apply_CopiesTheOldFile_ForAWorkshopFolder()
    {
        using var dir = new TempDataDir();
        File.WriteAllText(dir.File(OldName), "old");

        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567"), Is.EqualTo(dir.File(OldName)));
        Assert.That(File.ReadAllText(dir.File(NewName)), Is.EqualTo("old"));
        Assert.That(File.Exists(dir.File(OldName)), Is.True);
    }

    [Test]
    public void Apply_NeverOverwritesTheNewFile()
    {
        using var dir = new TempDataDir();
        File.WriteAllText(dir.File(OldName), "old");
        File.WriteAllText(dir.File(NewName), "new");

        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567"), Is.Null);
        Assert.That(File.ReadAllText(dir.File(NewName)), Is.EqualTo("new"));
    }

    [Test]
    public void Apply_DoesNothing_ForALocalInstallInTheOldFolder()
    {
        using var dir = new TempDataDir();
        File.WriteAllText(dir.File(OldName), "old");

        Assert.That(SettingsCarryOver.Apply(dir.Path, "Multiplayer"), Is.Null);
        Assert.That(SettingsCarryOver.Apply(dir.Path, "multiplayer"), Is.Null);
    }

    [Test]
    public void Apply_DoesNothing_WithoutAnOldFile()
    {
        using var dir = new TempDataDir();

        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567"), Is.Null);
        Assert.That(File.Exists(dir.File(NewName)), Is.False);
    }

    [Test]
    public void Apply_RunsOnce()
    {
        using var dir = new TempDataDir();
        File.WriteAllText(dir.File(OldName), "old");

        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567"), Is.Not.Null);
        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567"), Is.Null);
    }

    [Test]
    public void Apply_ReturnsNull_WhenTheCopyThrows()
    {
        using var dir = new TempDataDir();
        File.WriteAllText(dir.File(OldName), "old");
        // A folder at the target path makes the file check pass as missing while the copy fails.
        Directory.CreateDirectory(dir.File(NewName));

        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567"), Is.Null);
    }

    // T5-a: a copy that fails says so once, naming the old file and the exception type.
    [Test]
    public void Apply_WarnsOnce_WhenTheCopyThrows()
    {
        using var dir = new TempDataDir();
        File.WriteAllText(dir.File(OldName), "old");
        Directory.CreateDirectory(dir.File(NewName));
        var warnings = new List<string>();

        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567", warnings.Add), Is.Null);

        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.StartWith(
            "Multiplayer: could not copy the settings of the old Multiplayer folder from " + dir.File(OldName) + ": "));
    }

    [Test]
    public void Apply_DoesNotWarn_WhenItCopies_OrHasNothingToCopy()
    {
        using var dir = new TempDataDir();
        var warnings = new List<string>();
        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567", warnings.Add), Is.Null);
        File.WriteAllText(dir.File(OldName), "old");
        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567", warnings.Add), Is.Not.Null);
        // M-1 of the whole-branch review: every later start finds the new file and copies nothing, without a warning.
        // The copy's own overwrite: false would refuse too, but it would warn at every start.
        Assert.That(SettingsCarryOver.SourceFor(dir.Path, "3601234567"), Is.Null);
        Assert.That(SettingsCarryOver.Apply(dir.Path, "3601234567", warnings.Add), Is.Null);
        Assert.That(warnings, Is.Empty);
    }

    [Test]
    public void FileName_FollowsRimWorldsPattern() =>
        Assert.That(SettingsCarryOver.FileName("3601234567"), Is.EqualTo(NewName));
}
