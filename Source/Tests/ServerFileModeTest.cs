using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class ServerFileModeTest
{
    [Test]
    public void RestrictToOwner_Sets600_OnUnix()
    {
        Assume.That(!OperatingSystem.IsWindows());
        using var dir = new TempDataDir();
        var path = dir.File("secret");
        File.WriteAllText(path, "x");
        File.SetUnixFileMode(path, (UnixFileMode)Convert.ToInt32("644", 8));

        ServerFileMode.RestrictToOwner(path);

        Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void RestrictToOwner_OnWindows_DoesNothing()
    {
        Assume.That(OperatingSystem.IsWindows());
        using var dir = new TempDataDir();
        var path = dir.File("secret");
        File.WriteAllText(path, "x");

        Assert.DoesNotThrow(() => ServerFileMode.RestrictToOwner(path));
    }
}
