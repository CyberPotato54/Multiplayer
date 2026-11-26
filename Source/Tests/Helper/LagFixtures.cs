using Multiplayer.Common;

namespace Tests;

/// Builds the lag components as LagModule.AfterLoad does, so RaiseEverySecond reaches them as in production.
public static class LagFixtures
{
    public static LagPolicy Attach(MultiplayerServer server)
    {
        server.lagPolicy = new LagPolicy(server);
        server.EverySecond += server.lagPolicy.EverySecond;
        return server.lagPolicy;
    }

    /// Builds the offline policy as LagModule.AfterLoad does. Attach must have run first.
    public static OfflinePolicy AttachOffline(MultiplayerServer server, MapOwnership owners, bool? worldIsAsync)
    {
        server.offlinePolicy = new OfflinePolicy(server, owners, server.lagPolicy!.Gate, worldIsAsync);
        server.offlinePolicy.Start();
        server.EverySecond += server.offlinePolicy.EverySecond;
        return server.offlinePolicy;
    }

    public static void SetLag(MultiplayerServer server, LagSettings lag) =>
        server.standaloneSettings = new StandaloneSettings
        {
            Identity = server.standaloneSettings.Identity,
            History = server.standaloneSettings.History,
            Ops = server.standaloneSettings.Ops,
            Lag = lag
        };
}
