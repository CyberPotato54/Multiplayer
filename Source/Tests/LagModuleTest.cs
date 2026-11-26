using Multiplayer.Common;
using Multiplayer.Server.Modules;

namespace Tests;

[TestFixture]
public class LagModuleTest
{
    [TearDown]
    public void TearDown()
    {
        MultiplayerServer.instance = null;
    }

    [Test]
    public void AfterLoad_OnStandalone_SetsTheLagPolicy_AndCountsSeconds()
    {
        using var dir = new TempDataDir();
        var server = TestServers.Standalone();
        LagModule.AfterLoad(new ServerHost(server, dir.Path, []));

        Assert.That(server.lagPolicy, Is.Not.Null);
        server.RaiseEverySecond();
        server.RaiseEverySecond();
        Assert.That(server.lagPolicy!.Seconds, Is.EqualTo(2));
    }

    [Test]
    public void AfterLoad_OnAHostedServer_SetsNothing()
    {
        using var dir = new TempDataDir();
        var server = TestServers.Hosted("host");
        LagModule.AfterLoad(new ServerHost(server, dir.Path, []));

        Assert.That(server.lagPolicy, Is.Null);
    }

    [Test]
    public void AfterLoad_WithSaved_LoadsClaims_DropsCutEntries_AndHolds()
    {
        var info = new List<string>();
        ServerLog.info = info.Add;
        ServerLog.error = _ => { };
        try
        {
            using var dir = new TempDataDir();
            var saved = Path.Combine(dir.Path, "Saved");
            Directory.CreateDirectory(saved);
            File.WriteAllBytes(Path.Combine(saved, "info.xml"),
                ReplayInfo.Write(new ReplayInfo { name = "t", asyncTime = true }));
            File.WriteAllText(Path.Combine(saved, MapOwnership.FileName), """
                version = 1

                [[map]]
                id = 3
                faction = 14
                state = "claimed"
                by = "ann"
                tick = 1000
                utc = "x"

                [[map]]
                id = 4
                faction = 14
                state = "claimed"
                by = "ann"
                tick = 2000
                utc = "x"
                """);

            var server = TestServers.Standalone(dir.Path);
            server.gameTimer = 1234;
            LagFixtures.SetLag(server, new LagSettings { HoldMaps = true });
            var memory = new FactionMemory(server, saved, FactionMemoryMode.Owned);
            memory.AddMember("ann", "ann", 14, "test");
            server.factionMemory = memory;
            info.Clear();

            LagModule.AfterLoad(new ServerHost(server, dir.Path, []));

            Assert.That(info, Does.Contain("Offline: removed the claim on map 4 (the command log was cut)."));
            Assert.That(info, Does.Contain("Offline: loaded 1 map claims from Saved/mapowners.toml."));
            Assert.That(server.offlinePolicy, Is.Not.Null);
            Assert.That(server.offlinePolicy!.Active, Is.True);
            Assert.That(info, Does.Contain("Offline: holding 1 colonies with 1 maps at start."));
        }
        finally
        {
            ServerLog.info = null;
            ServerLog.error = null;
        }
    }

    [Test]
    public void AfterLoad_WithoutPersistence_LeavesOfflinePolicyNull()
    {
        using var dir = new TempDataDir();
        var server = TestServers.Standalone();
        LagModule.AfterLoad(new ServerHost(server, dir.Path, []));

        Assert.That(server.lagPolicy, Is.Not.Null);
        Assert.That(server.offlinePolicy, Is.Null);
    }
}
