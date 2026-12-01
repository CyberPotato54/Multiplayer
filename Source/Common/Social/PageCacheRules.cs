using System;
using System.Collections.Generic;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.Social;

/// <summary>The last page the server sent for one kind, with the real time it was received.</summary>
public sealed class CachedPage
{
    public CachedPage(PageKind kind, PageRow[] rows, double receivedAt)
    {
        Kind = kind;
        Rows = rows;
        ReceivedAt = receivedAt;
    }

    public PageKind Kind { get; }
    public PageRow[] Rows { get; }

    /// <summary>Real seconds (the clock of <see cref="PageCacheRules"/>) at which the page arrived.</summary>
    public double ReceivedAt { get; }

    /// <summary>Real seconds since the page arrived. A caller that shows "N seconds ago" adds this to the age the page states.</summary>
    public double Age(double now) => Math.Max(0, now - ReceivedAt);
}

/// <summary>
/// The rules of the client's page cache, with no game types so that a test drives them with its own clock: a request goes
/// out at most once every <see cref="MinRequestSeconds"/> real seconds per kind, the last page of each kind is kept with
/// the time it arrived, and a new session starts empty (<see cref="Clear"/>).
/// </summary>
public sealed class PageCacheRules
{
    public const double MinRequestSeconds = 5;

    private readonly Func<double> now;
    private readonly Dictionary<PageKind, double> lastRequest = new Dictionary<PageKind, double>();
    private readonly Dictionary<PageKind, CachedPage> pages = new Dictionary<PageKind, CachedPage>();

    /// <summary>now: the real time in seconds, for example Time.realtimeSinceStartup.</summary>
    public PageCacheRules(Func<double> now)
    {
        this.now = now;
    }

    /// <summary>True when a request of this kind may go out now, and then counts as sent.</summary>
    public bool TryBeginRequest(PageKind kind)
    {
        var time = now();
        if (lastRequest.TryGetValue(kind, out var last) && time >= last && time - last < MinRequestSeconds)
            return false;

        lastRequest[kind] = time;
        return true;
    }

    /// <summary>Keeps the page as the last of its kind. A kind this build does not know is ignored.</summary>
    public void Store(byte kind, PageRow[]? rows)
    {
        if (!Enum.IsDefined(typeof(PageKind), kind)) return;

        var copy = rows == null ? new PageRow[0] : (PageRow[])rows.Clone();
        pages[(PageKind)kind] = new CachedPage((PageKind)kind, copy, now());
    }

    /// <summary>The last page of the kind, or null when none has arrived since the session began.</summary>
    public CachedPage? Get(PageKind kind) => pages.TryGetValue(kind, out var page) ? page : null;

    /// <summary>Drops every page and every request time, as on a disconnect.</summary>
    public void Clear()
    {
        lastRequest.Clear();
        pages.Clear();
    }
}
