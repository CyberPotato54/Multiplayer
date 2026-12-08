#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The rules of the old world repair of the DLC clocks (v0.1.3). A world saved by an older build holds stamps on the wrong clock
/// and shared cooldowns. One repair at load brings it over, once, driven by a version number saved in the world: each step has
/// the version it was added in, and a world runs the steps above its saved version. Pure, so the same input gives the same
/// result on every client.
/// </summary>
public static class ClockRepairRule
{
    /// <summary>
    /// A stamp that lies further ahead of <paramref name="now"/> than its rule allows becomes now plus that limit. An unset stamp
    /// (zero or less) and a stamp within the limit stay. A limit below zero counts as zero. The sum is made in long, so it never
    /// wraps.
    /// </summary>
    public static int Clamp(int stamp, int now, int maxAhead)
    {
        if (stamp <= 0) return stamp;

        var limit = (long)now + Math.Max(0, maxAhead);
        if (stamp <= limit) return stamp;
        return limit > int.MaxValue ? int.MaxValue : (int)limit;
    }

    /// <summary>The version of a world that has run every step: the highest version in the list, zero for an empty list.</summary>
    public static int Latest(IReadOnlyCollection<int> versions) => versions.Count == 0 ? 0 : versions.Max();

    /// <summary>
    /// Runs the steps whose version is above <paramref name="savedMarker"/>, in list order. The marker is raised to the latest
    /// version before the first step runs, so a second load of the saved world finds nothing to do, and it is never lowered: a
    /// world saved by a build with newer rules is left as it is. Returns the number of steps run.
    /// </summary>
    public static int Run(int savedMarker, IReadOnlyList<int> versions, Action<int> setMarker, Action<int> runStep)
    {
        var latest = Latest(versions);
        if (savedMarker >= latest) return 0;

        setMarker(latest);
        var ran = 0;
        for (var i = 0; i < versions.Count; i++)
        {
            if (versions[i] <= savedMarker) continue;

            runStep(i);
            ran++;
        }

        return ran;
    }
}
