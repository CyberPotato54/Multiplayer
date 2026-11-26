using System;
using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>
/// The server's event stream. Raise runs on the server thread, and every subscriber runs inline on it, so a
/// subscriber does no file, socket or HTTP work itself: it queues the work and returns.
/// </summary>
public sealed class ServerEvents
{
    private readonly MultiplayerServer server;

    internal ServerEvents(MultiplayerServer server)
    {
        this.server = server;
    }

    public event Action<ServerEvent>? Raised;

    /// <summary>
    /// Raises an event to every subscriber, each by itself. A subscriber that throws is logged with the exception's
    /// type and stack trace, never its message (a message can hold a URL or a password), and the next one still runs.
    /// </summary>
    public void Raise(string kind, string text, string? player = null,
        IReadOnlyDictionary<string, string>? data = null, object? attachment = null)
    {
        var handlers = Raised;
        if (handlers == null)
            return;

        var e = new ServerEvent
        {
            Kind = kind,
            Utc = server.UtcNow(),
            Tick = server.gameTimer,
            Player = player,
            Text = text,
            Data = data ?? new Dictionary<string, string>(),
            Attachment = attachment
        };

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<ServerEvent>)handler)(e);
            }
            catch (Exception ex)
            {
                ServerLog.Error("A server event subscriber failed: " + Describe(ex));
            }
        }
    }

    internal static string Describe(Exception e) => e.GetType().FullName + Environment.NewLine + e.StackTrace;
}
