using Multiplayer.Common;

namespace Tests;

/// Subscribes to server.events and keeps every event in order.
public sealed class EventRecorder
{
    public EventRecorder(MultiplayerServer server)
    {
        server.events.Raised += Events.Add;
    }

    public List<ServerEvent> Events { get; } = [];

    public IEnumerable<string> Kinds => Events.Select(e => e.Kind);
}
