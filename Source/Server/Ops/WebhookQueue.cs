using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>One cleaned and bounded event, ready for a webhook body.</summary>
public sealed record WebhookMessage(string Kind, DateTime Utc, int Tick, string? Player, string Text,
    IReadOnlyList<KeyValuePair<string, string>> Data, string ServerName, IReadOnlyList<string>? MentionIds = null)
{
    public const int MaxText = 500, MaxPairs = 16, MaxKey = 40, MaxValue = 200, MaxServerName = 100;

    public bool IsPresence => Kind is "player.joined" or "player.left";

    /// <summary>
    /// Copies, cleans and cuts the event. The attachment is ignored. mentionIds are the Discord user ids to ping, resolved by
    /// the caller; only the Discord format reads them.
    /// </summary>
    public static WebhookMessage From(ServerEvent e, string serverName, IReadOnlyList<string>? mentionIds = null)
    {
        var data = new List<KeyValuePair<string, string>>();
        foreach (var pair in e.Data)
        {
            if (data.Count == MaxPairs) break;
            data.Add(new KeyValuePair<string, string>(EventText.Clean(pair.Key, MaxKey),
                EventText.Clean(pair.Value, MaxValue)));
        }

        return new WebhookMessage(EventText.Clean(e.Kind, MaxKey), e.Utc, e.Tick,
            e.Player == null ? null : EventText.Clean(e.Player, MaxValue), EventText.Clean(e.Text, MaxText),
            data, EventText.Clean(serverName, MaxServerName), mentionIds);
    }
}

/// <summary>
/// The sender's queue. Presence messages (joined, left) are dropped first when it is full. Server.stopping messages
/// are held back from TryTake so that the stop path sends them.
/// </summary>
public sealed class WebhookQueue
{
    public const int Capacity = 64, MaxPresence = 16;
    private const string StoppingKind = "server.stopping";

    private readonly object gate = new();
    private readonly LinkedList<WebhookMessage> items = new();
    private int presence;
    private long dropped;
    private bool closed;

    public int Count
    {
        get { lock (gate) return items.Count; }
    }

    public long Dropped
    {
        get { lock (gate) return dropped; }
    }

    public void Add(WebhookMessage m)
    {
        lock (gate)
        {
            if (m.IsPresence && presence >= MaxPresence)
            {
                RemoveOldestPresence();
                dropped++;
            }
            else if (items.Count >= Capacity)
            {
                if (presence > 0)
                {
                    RemoveOldestPresence();
                    dropped++;
                }
                else if (m.IsPresence)
                {
                    dropped++;
                    return;
                }
                else
                {
                    Remove(items.First!);
                    dropped++;
                }
            }

            items.AddLast(m);
            if (m.IsPresence) presence++;
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Oldest first, skipping every server.stopping message.</summary>
    public bool TryTake(out WebhookMessage m)
    {
        lock (gate)
        {
            var node = FirstSendable();
            if (node == null)
            {
                m = null!;
                return false;
            }

            m = node.Value;
            Remove(node);
            return true;
        }
    }

    /// <summary>True as soon as TryTake would return a message; false after the timeout or when stop fires.</summary>
    public bool WaitForMessage(TimeSpan timeout, CancellationToken stop)
    {
        using var registration = stop.Register(() =>
        {
            lock (gate) Monitor.PulseAll(gate);
        });
        var deadline = DateTime.UtcNow + timeout;
        lock (gate)
        {
            while (true)
            {
                if (FirstSendable() != null) return true;
                if (stop.IsCancellationRequested) return false;
                var left = deadline - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return false;
                Monitor.Wait(gate, left);
            }
        }
    }

    /// <summary>The newest server.stopping first, then every other message oldest first. Empties the queue.</summary>
    public List<WebhookMessage> TakeAllForStop()
    {
        lock (gate)
        {
            var result = new List<WebhookMessage>(items.Count);
            var newest = items.Last;
            while (newest != null && newest.Value.Kind != StoppingKind) newest = newest.Previous;
            if (newest != null) result.Add(newest.Value);
            for (var n = items.First; n != null; n = n.Next)
                if (n != newest) result.Add(n.Value);
            items.Clear();
            presence = 0;
            closed = true;
            return result;
        }
    }

    /// <summary>After this, PutBack counts the message as dropped. Stop calls it before it takes the queue.</summary>
    public void Close()
    {
        lock (gate) closed = true;
    }

    /// <summary>
    /// Puts the one message the sender held back at the head. Not a drop, unless the queue was closed for stop or the
    /// message no longer fits: events arrived meanwhile, and the queue keeps its Capacity and MaxPresence. It follows
    /// Add's order (M3 of the track B round 2 review): the held message is the oldest, so in a full queue an ordinary
    /// one replaces the oldest queued presence message, and is dropped itself only when none is queued; a presence one
    /// is the oldest presence message, so it is the one dropped.
    /// </summary>
    public void PutBack(WebhookMessage m)
    {
        lock (gate)
        {
            if (closed || (m.IsPresence && (presence >= MaxPresence || items.Count >= Capacity)))
            {
                dropped++;
                return;
            }

            if (items.Count >= Capacity)
            {
                if (presence == 0)
                {
                    dropped++;
                    return;
                }

                RemoveOldestPresence();
                dropped++;
            }

            items.AddFirst(m);
            if (m.IsPresence) presence++;
            Monitor.PulseAll(gate);
        }
    }

    public int DropAll()
    {
        lock (gate)
        {
            var n = items.Count;
            items.Clear();
            presence = 0;
            dropped += n;
            return n;
        }
    }

    private LinkedListNode<WebhookMessage>? FirstSendable()
    {
        for (var n = items.First; n != null; n = n.Next)
            if (n.Value.Kind != StoppingKind) return n;
        return null;
    }

    private void RemoveOldestPresence()
    {
        for (var n = items.First; n != null; n = n.Next)
        {
            if (!n.Value.IsPresence) continue;
            Remove(n);
            return;
        }
    }

    private void Remove(LinkedListNode<WebhookMessage> node)
    {
        if (node.Value.IsPresence) presence--;
        items.Remove(node);
    }
}
