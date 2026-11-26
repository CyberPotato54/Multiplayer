using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ServerStartExceptionTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    [Test]
    public void InconsistentSavedException_IsAServerStartException()
    {
        ServerStartException e = new InconsistentSavedException("m");

        Assert.That(e.Message, Is.EqualTo("m"));
    }

    [Test]
    public void LoadInto_WithTheIncompleteMarker_ThrowsAServerStartException()
    {
        using var dir = new TempDataDir();
        Directory.CreateDirectory(Path.Combine(dir.Path, "Saved"));
        File.WriteAllBytes(Path.Combine(dir.Path, "Saved", "joinpoint.incomplete"), BitConverter.GetBytes(300));
        var server = TestServers.Standalone(dir.Path);

        var e = Assert.Catch<ServerStartException>(() => server.persistence!.LoadInto(server))!;

        Assert.That(e.Message, Does.StartWith("Saved/joinpoint.incomplete exists: a join point was not completely written"));
    }
}
