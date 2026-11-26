using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common;

public enum ModListDiff { None, NoMatchAsSets, WrongOrder }

/// <summary>
/// The join check's compare of two mod lists. The client feeds it the server's list and its own active list.
/// </summary>
public static class ModListCompare
{
    /// <summary>
    /// Compares the lists as sets, then as sequences of package ids. A source-blind compare leaves the content source
    /// (Workshop, Mods folder) out, so a frozen copy, a Workshop copy and a zip copy of one mod meet the same entry.
    /// </summary>
    public static ModListDiff Compare(IReadOnlyList<(string Id, int Source)> remote,
        IReadOnlyList<(string Id, int Source)> local, bool sourceBlind)
    {
        var remoteKeys = remote.Select(m => (m.Id, Source: sourceBlind ? 0 : m.Source)).ToHashSet();
        var localKeys = local.Select(m => (m.Id, Source: sourceBlind ? 0 : m.Source)).ToHashSet();
        if (!remoteKeys.SetEquals(localKeys))
            return ModListDiff.NoMatchAsSets;

        if (!remote.Select(m => m.Id).SequenceEqual(local.Select(m => m.Id)))
            return ModListDiff.WrongOrder;

        return ModListDiff.None;
    }
}
