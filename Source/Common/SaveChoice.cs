using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public static class SaveChoice
{
    private static string Id(string raw)
    {
        var id = raw.Trim().ToLowerInvariant();
        foreach (var suffix in new[] { "_steam", "_local" })
            if (id.EndsWith(suffix)) id = id.Substring(0, id.Length - suffix.Length);
        return id;
    }

    /// <summary>True when the save's mods and the active mods are not the same set of package ids.</summary>
    public static bool ModsDiffer(IReadOnlyList<string> saveModIds, IReadOnlyList<string> activeModIds) =>
        !saveModIds.Select(Id).ToHashSet().SetEquals(activeModIds.Select(Id));
}
