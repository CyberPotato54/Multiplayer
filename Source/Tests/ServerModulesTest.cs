using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class ServerModulesTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    [TestCase(ServerPhase.BeforeLoad)]
    [TestCase(ServerPhase.AfterLoad)]
    [TestCase(ServerPhase.Started)]
    [TestCase(ServerPhase.Stopped)]
    public void Order_IsIdentityHistoryOpsLagNotesPagesSocial_InEveryPhase(ServerPhase phase)
    {
        using var dir = new TempDataDir();
        var host = new ServerHost(TestServers.Standalone(), dir.Path, []);
        var calls = new List<string>();

        ServerModules.Run(phase, host, calls.Add);

        Assert.That(calls, Is.EqualTo(new[]
        {
            $"identity.{phase}", $"history.{phase}", $"ops.{phase}", $"lag.{phase}", $"notes.{phase}",
            $"pages.{phase}", $"social.{phase}"
        }));
    }

    [Test]
    public void TheNotesModule_IsRunByTheModuleRunner_AfterTheLagModule()
    {
        using var dir = new TempDataDir();
        var server = TestServers.Standalone();
        var host = new ServerHost(server, dir.Path, []);

        ServerModules.Run(ServerPhase.AfterLoad, host);

        Assert.That(server.chatCmdManager.TryGetCommandInfo("note", out _), Is.True);
        Assert.That(server.chatCmdManager.TryGetCommandInfo("notes", out _), Is.True);
        Assert.That(server.chatCmdManager.TryGetCommandInfo("mail", out _), Is.True);
    }

    [Test]
    public void EmptyModules_DoNothing()
    {
        using var dir = new TempDataDir();
        var host = new ServerHost(TestServers.Standalone(), dir.Path, []);

        foreach (var phase in Enum.GetValues<ServerPhase>())
            Assert.DoesNotThrow(() => ServerModules.Run(phase, host));

        Assert.That(Directory.GetFileSystemEntries(dir.Path).Select(Path.GetFileName), Is.EqualTo(new[] { "server-secret.bin" }));
    }

    private static IEnumerable<string[]> ClientArgs()
    {
        yield return [];
    }

    [TestCaseSource(nameof(ClientArgs))]
    public void TryRunClient_IsFalse(string[] args)
    {
        Assert.That(OpsModule.TryRunClient(args), Is.False);
    }

    [Test]
    public void ServerHost_HoldsItsValues()
    {
        var server = TestServers.Standalone();
        var args = new[] { "a" };

        var host = new ServerHost(server, "dir", args);

        Assert.That(host.Server, Is.SameAs(server));
        Assert.That(host.DataDir, Is.EqualTo("dir"));
        Assert.That(host.Args, Is.SameAs(args));
    }
}
