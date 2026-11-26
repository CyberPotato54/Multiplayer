using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Exchange;

/// <summary>The decisions of the stock view that need no game type.</summary>
public static class StockRules
{
    public const float RefreshSeconds = 1f;

    /// <summary>Null when maxHitPoints is 0 or less; else floor(hitPoints * 100 / maxHitPoints) clamped to 0..100.</summary>
    public static int? HitPointShare(int hitPoints, int maxHitPoints)
    {
        if (maxHitPoints <= 0) return null;
        var share = (long)hitPoints * 100 / maxHitPoints;
        if (hitPoints < 0) share = 0;
        return (int)(share < 0 ? 0 : share > 100 ? 100 : share);
    }

    /// <summary>
    /// The guard skipped this settlement's beacon read. The previous beacon summary is kept when 'previous' has the
    /// same SettlementId and was Listed or Updating, else StockSummary.Empty. The state is Updating. The beacon counts
    /// are the fresh ones: they need no region read.
    /// </summary>
    public static SettlementStock OnGuardHit(SettlementStock? previous, int settlementId, string name,
        IReadOnlyList<ReadoutRow> readout, int beaconCount, int unpoweredBeacons)
    {
        var keep = previous != null && previous.SettlementId == settlementId
                   && (previous.State == StockState.Listed || previous.State == StockState.Updating);
        return new SettlementStock(settlementId, name, StockState.Updating,
            keep ? previous!.Beacons : StockSummary.Empty, readout, beaconCount, unpoweredBeacons);
    }

    /// <summary>False outside the Layout event; true when there is no read yet; else once per RefreshSeconds.</summary>
    public static bool RefreshDue(bool layoutEvent, float now, float? lastRefresh)
    {
        if (!layoutEvent) return false;
        if (lastRefresh is not { } last) return true;
        return now - last >= RefreshSeconds;
    }

    /// <summary>The faction ids whose CanExchange answer is true, in the given order; none for a spectator.</summary>
    public static IReadOnlyList<int> SectionRows(bool localIsReal, IEnumerable<(int FactionId, bool CanExchange)> colonies)
    {
        if (!localIsReal) return new List<int>();
        return colonies.Where(c => c.CanExchange).Select(c => c.FactionId).ToList();
    }

    /// <summary>The line drawn in place of rows, or null when there are rows.</summary>
    public static string? SectionNotice(bool localIsReal, int rowCount)
    {
        if (!localIsReal) return StockTexts.JoinAColony;
        return rowCount == 0 ? StockTexts.NoOtherColony : null;
    }
}
