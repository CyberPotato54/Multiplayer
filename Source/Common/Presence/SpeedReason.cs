using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Presence;

/// <summary>One player as the speed rule sees them. Id is the tie breaker, the lowest wins.</summary>
public sealed record SpeedPlayer(int Id, string Name, int TicksBehind, float FrameTime, bool IsViewer);

/// <summary>
/// The facts the client holds about what limits the speed of the viewed colony. LinkedCapName is null when no linked
/// colony caps it. ServerTimePerTick is in milliseconds; 0 means the server has not said.
/// </summary>
public sealed record SpeedFacts(bool SessionPause, bool Held, bool ForcedNormal, string? LinkedCapName,
    float ServerTimePerTick, int ViewerBehind, IReadOnlyList<SpeedPlayer> Players)
{
    public static readonly SpeedFacts None = new(false, false, false, null, 0f, 0, Array.Empty<SpeedPlayer>());
}

/// <summary>Picks the first reason that applies, in a fixed order. It says nothing when no reason applies.</summary>
public static class SpeedReason
{
    /// <summary>One standard tick in milliseconds (the game's 60 ticks a second).</summary>
    public const float StandardTimePerTick = 1000f / 60f;

    /// <summary>The server's time per tick must be this much over the standard before it counts as a slowdown.</summary>
    public const float SlowdownMargin = 1.05f;

    public const int BehindLimit = 15;

    public static string? Of(SpeedFacts facts)
    {
        if (facts.SessionPause) return SpeedTexts.SessionPause;
        if (facts.Held) return SpeedTexts.Held;
        if (facts.ForcedNormal) return SpeedTexts.ForcedNormal;
        if (facts.LinkedCapName != null) return SpeedTexts.LinkedCap(facts.LinkedCapName);

        if (facts.ServerTimePerTick > StandardTimePerTick * SlowdownMargin)
        {
            var slowest = Slowest(facts.Players);
            if (slowest != null)
                return SpeedTexts.ServerSlowed(Percent(facts.ServerTimePerTick), slowest.IsViewer ? null : slowest.Name,
                    slowest.TicksBehind);
        }

        if (facts.ViewerBehind > BehindLimit) return SpeedTexts.ViewerBehind(facts.ViewerBehind);
        return null;
    }

    /// <summary>The percent of normal speed the server runs at: 100 times the standard over its time, from 1 to 99.</summary>
    public static int Percent(float serverTimePerTick)
    {
        var p = (int)Math.Round(100.0 * StandardTimePerTick / serverTimePerTick, MidpointRounding.AwayFromZero);
        return p < 1 ? 1 : p > 99 ? 99 : p;
    }

    /// <summary>The player with the most ticks behind; a tie goes to the larger frame time, then to the lower id.</summary>
    public static SpeedPlayer? Slowest(IReadOnlyList<SpeedPlayer> players)
    {
        SpeedPlayer? best = null;
        foreach (var p in players)
        {
            if (best == null || p.TicksBehind > best.TicksBehind ||
                p.TicksBehind == best.TicksBehind && (p.FrameTime > best.FrameTime ||
                                                      p.FrameTime == best.FrameTime && p.Id < best.Id))
                best = p;
        }

        return best;
    }
}
