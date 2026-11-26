using System.Collections.Generic;
using Multiplayer.Common.Multifaction;
using Verse;

namespace Multiplayer.Client.AsyncTime;

public enum VisitNoticeKind { Started, Ended }

/// <summary>
/// A link that started or ended, for the messages of the strip (Task 23). Reason is empty for a start. HostFactionId is
/// -1 when the host map is gone, and Speed (the host map's speed after the census) is -1 when it is unknown.
/// </summary>
public readonly record struct VisitNotice(VisitNoticeKind Kind, int HostMapId, int HostFactionId, int VisitorFactionId,
    string Reason, int Speed);

/// <summary>
/// The notices the census queues for the strip's messages (addendum 3.7). Nothing in the simulation reads the queue.
/// An offer while simulating a catch-up or during a load is dropped. Reset empties the queue at the end of a session
/// and on every load.
/// </summary>
public static class VisitLinkNotices
{
    private static readonly NoticeQueue<VisitNotice> Pending = new();

    public static bool Offer(VisitNotice notice) =>
        Pending.Offer(notice, TickPatch.Simulating, Multiplayer.reloading || LongEventHandler.currentEvent != null);

    public static IReadOnlyList<VisitNotice> Drain() => Pending.Drain();

    public static void Reset() => Pending.Clear();
}
