using Multiplayer.Common;

namespace Multiplayer.Server.Modules;

/// <summary>The lag module. Empty in F0; its plan fills the four phases.</summary>
public static class LagModule
{
    public static void BeforeLoad(ServerHost host) { }
    public static void AfterLoad(ServerHost host)
    {
        if (!host.Server.IsStandaloneServer) return;

        host.Server.lagPolicy = new LagPolicy(host.Server);
        host.Server.EverySecond += host.Server.lagPolicy.EverySecond;

        var server = host.Server;
        if (server.persistence is not { } persistence) return;

        var owners = MapOwnership.Load(persistence.SavedDir, server.UtcNow,
            () => LagSettings.Of(server).MaxMapsPerFaction);
        owners.DropNewerThan(server.gameTimer);
        if (owners.FileExisted)
            ServerLog.Log(OfflineTexts.L411(owners.Count));

        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy.Gate,
            OfflinePolicy.ReadWorldIsAsync(persistence.SavedDir));
        server.offlinePolicy.Start();
        server.EverySecond += server.offlinePolicy.EverySecond;
    }
    public static void Started(ServerHost host) { }
    public static void Stopped(ServerHost host) { }
}
