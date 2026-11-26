namespace Multiplayer.Harness.Shared;

/// <summary>The maps a `resume-paused all` watcher still has to start a gate for (ledger ruling A91). A pausing letter
/// can come at any map age, and a run can make a map (econ-seed-b's colony B), so the watcher looks at the open maps
/// every frame and adds one per-map gate for each map it has none for. A map that closed keeps its entry; its gate
/// reads no speed and does nothing.</summary>
public static class ResumeTargets
{
    /// <summary>The open map ids that no gate watches yet, each once, in the order the maps are given.</summary>
    public static IReadOnlyList<int> NewMaps(IEnumerable<int> openMaps, IEnumerable<int> watched)
    {
        var seen = new HashSet<int>(watched);
        var fresh = new List<int>();
        foreach (var id in openMaps)
            if (seen.Add(id))
                fresh.Add(id);
        return fresh;
    }
}
