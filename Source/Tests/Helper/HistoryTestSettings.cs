using Multiplayer.Common;

namespace Tests;

/// The only test code that knows how the server holds its standalone settings.
public static class HistoryTestSettings
{
    public static void Set(MultiplayerServer server, HistorySettings settings) =>
        server.standaloneSettings = new StandaloneSettings
        {
            Identity = server.standaloneSettings.Identity,
            History = settings,
            Ops = server.standaloneSettings.Ops,
            Lag = server.standaloneSettings.Lag
        };

    public static void Change(MultiplayerServer server, Func<HistorySettings, HistorySettings> change) =>
        Set(server, change(HistorySettings.Of(server)));
}
