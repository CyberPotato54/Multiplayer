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
        owners.DropNewerThan(server.gameTimer, persistence.SetAsideFromTick,
            id => StandalonePersistence.MapMadeBySetAside(server, id), persistence.SetAsideToTick,
            id => persistence.ColonyKnownNewSinceJoinPoint(server, id));
        persistence.NoteTableCut("mapowners", owners.CutIntact);
        // Both tables are cut and written by now (the identity module runs before this one).
        persistence.FinishSetAside();
        if (owners.FileExisted)
            ServerLog.Log(OfflineTexts.L411(owners.Count));

        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy.Gate,
            OfflinePolicy.ReadWorldIsAsync(persistence.SavedDir));
        // The sitters come before the policy starts: its first look at presence reads them.
        server.sitters = SitterService.Load(server, persistence.SavedDir, () => server.UtcNow());
        server.EverySecond += server.sitters.OnSecond;
        server.offlinePolicy.Start();
        server.EverySecond += server.offlinePolicy.EverySecond;
    }
    public static void Started(ServerHost host) { }
    public static void Stopped(ServerHost host) => host.Server.sitters?.Flush();
}
