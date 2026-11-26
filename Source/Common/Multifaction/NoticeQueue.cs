using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The rules of the visit link's notice queue (addendum 3.7), without a game type. An offer while simulating a
/// catch-up or during a load is dropped. The queue holds at most Max notices and drops the oldest for a new one.
/// </summary>
public sealed class NoticeQueue<T>
{
    public const int Max = 32;

    private readonly Queue<T> items = new();

    /// <summary>False, and the item is dropped, while simulating or loading; otherwise true.</summary>
    public bool Offer(T item, bool simulating, bool loading)
    {
        if (simulating || loading) return false;
        if (items.Count >= Max) items.Dequeue();
        items.Enqueue(item);
        return true;
    }

    /// <summary>Every queued item, oldest first; the queue is empty afterwards.</summary>
    public IReadOnlyList<T> Drain()
    {
        var all = items.ToArray();
        items.Clear();
        return all;
    }

    public void Clear() => items.Clear();
}
