using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Common;

/// <summary>
/// Which of a player's own maps the client has reported to the server as claimed. Pure: the caller passes the clock
/// and the facts, and sends the command text for each returned id.
/// </summary>
public sealed class MapClaimTracker
{
    public const float IntervalSeconds = 5f;

    private readonly HashSet<int> reported = new();
    private float? lastRun;
    private int lastFactionId = int.MinValue;

    public static string Command(int mapId) =>
        "/offline claim " + mapId.ToString(CultureInfo.InvariantCulture) + " auto";

    private static readonly IReadOnlyList<int> None = new int[0];

    /// <summary>
    /// True unless Due would return at once for the standalone or throttle reason. A spectator is not covered: only Due
    /// knows it, so the caller skips a spectator before it builds the owned ids.
    /// </summary>
    public bool IsDue(float now, bool connectedToStandalone) =>
        connectedToStandalone && (!lastRun.HasValue || now - lastRun.Value >= IntervalSeconds);

    /// <summary>
    /// The ids to report now, sorted; marks them reported. Empty off a standalone server, for a spectator, or within
    /// IntervalSeconds of the last call that ran. A change of factionId forgets the reported ids. Negative ids are
    /// skipped.
    /// </summary>
    public IReadOnlyList<int> Due(float now, bool connectedToStandalone, int factionId, bool spectator,
        IEnumerable<int> ownedMapIds)
    {
        if (!connectedToStandalone || spectator) return None;
        if (lastRun.HasValue && now - lastRun.Value < IntervalSeconds) return None;

        lastRun = now;
        if (factionId != lastFactionId)
        {
            reported.Clear();
            lastFactionId = factionId;
        }

        var due = ownedMapIds.Where(id => id >= 0 && !reported.Contains(id)).Distinct().OrderBy(id => id).ToList();
        foreach (var id in due) reported.Add(id);
        return due;
    }
}
