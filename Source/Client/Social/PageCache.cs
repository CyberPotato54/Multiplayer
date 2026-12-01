using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Social;
using UnityEngine;

namespace Multiplayer.Client.Social;

/// <summary>
/// Thin client glue over <see cref="PageCacheRules"/>: asks a standalone server for a page, keeps the last answer per kind
/// and hands it to a window. A window calls <see cref="Request"/> when it opens and then reads <see cref="Get"/> every
/// frame; the rules keep it to one request per kind every 5 seconds. A new session starts with an empty cache.
/// </summary>
public static class PageCache
{
    // Weak, as in MapClaimReporter, so an ended session is not kept alive through single player.
    private static System.WeakReference<MultiplayerSession> rulesSession;
    private static PageCacheRules rules = new(() => Time.realtimeSinceStartup);

    private static PageCacheRules Rules(MultiplayerSession session)
    {
        // A new session makes a new cache, so nothing from the last server shows on the next.
        MultiplayerSession held = null;
        rulesSession?.TryGetTarget(out held);
        if (!ReferenceEquals(held, session))
        {
            rulesSession = new System.WeakReference<MultiplayerSession>(session);
            rules = new PageCacheRules(() => Time.realtimeSinceStartup);
        }

        return rules;
    }

    /// <summary>Asks the server for the page. Nothing is sent on a hosted game, offline, or within 5 seconds of the last ask.</summary>
    public static void Request(PageKind kind) => TryRequest(kind);

    /// <summary>Like <see cref="Request"/>, and says whether the request went out (false when it was refused or limited).</summary>
    public static bool TryRequest(PageKind kind)
    {
        var session = Multiplayer.session;
        if (session == null || Multiplayer.Client is not { State: ConnectionStateEnum.ClientPlaying }) return false;
        if (!session.ConnectedToStandaloneServer) return false;
        if (!Rules(session).TryBeginRequest(kind)) return false;

        Multiplayer.Client.Send(new ClientPageRequestPacket((byte)kind));
        return true;
    }

    /// <summary>The last page of the kind and the real time it arrived, or null when none has arrived in this session.</summary>
    public static CachedPage Get(PageKind kind)
    {
        var session = Multiplayer.session;
        return session == null ? null : Rules(session).Get(kind);
    }

    /// <summary>Called by the playing state when the server sends a page.</summary>
    public static void OnPage(ServerPagePacket packet)
    {
        var session = Multiplayer.session;
        if (session == null) return;

        Rules(session).Store(packet.kind, packet.rows);
    }
}
