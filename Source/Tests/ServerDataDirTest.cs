using System;
using System.IO;
using Multiplayer.Common;

namespace Tests;

public class ServerDataDirTest
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void Unset_FallsBackToInstallDirectory(string? configured) =>
        Assert.That(ServerDataDir.Resolve(configured), Is.EqualTo(AppContext.BaseDirectory));

    [Test]
    public void Configured_IsMadeAbsolute()
    {
        var resolved = ServerDataDir.Resolve("data");

        Assert.That(Path.IsPathRooted(resolved), Is.True);
        Assert.That(resolved, Is.EqualTo(Path.GetFullPath("data")));
    }
}
