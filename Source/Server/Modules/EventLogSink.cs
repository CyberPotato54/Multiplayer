using Multiplayer.Common;

namespace Multiplayer.Server.Modules;

public static class EventLogSink
{
    /// <summary>Logs every event as one line, "Event kind: text". Data and attachment stay out of the line.</summary>
    public static void Attach(ServerEvents events) =>
        events.Raised += e => ServerLog.Log($"Event {e.Kind}: {e.Text}");
}
