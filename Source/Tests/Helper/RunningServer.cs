using Multiplayer.Common;

namespace Tests;

/// <summary>Runs a server's loop on its own thread for a test and stops it on dispose.</summary>
public sealed class RunningServer : IDisposable
{
    private readonly MultiplayerServer server;
    private readonly Thread thread;

    public RunningServer(MultiplayerServer server)
    {
        this.server = server;
        server.running = true;
        thread = server.StartServer();
    }

    public void Dispose()
    {
        server.running = false;
        thread.Join(TimeSpan.FromSeconds(5));
    }
}
