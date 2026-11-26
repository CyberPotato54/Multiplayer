using System;
using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>
/// The per-map ticks that the client's JittedMethods records with each method the mono JIT compiles on the main thread.
/// They only label the jitted methods list of a desync report; nothing synced reads them.
/// </summary>
public static class MapTicksSnapshot
{
    /// <summary>The ticks of a slot that holds no comp yet.</summary>
    public const int Missing = -1;

    /// <summary>
    /// The ticks of every comp in the list, in list order. A joiner loads the game on a worker thread while its main
    /// thread is already in ClientPlaying (Loader.ReloadGame), and the worker thread adds each map's comp to this list
    /// (SavingPatches.SaveMapComps). List&lt;T&gt;.Add stores the new count before the new item, so a read on the main
    /// thread can meet an empty slot. That slot reads as <see cref="Missing"/>, which keeps every other comp at its
    /// position. Any exception from reading the changing list leaves the ticks out (null), because the caller runs
    /// inside the JIT and must not throw.
    /// </summary>
    public static int[]? Take<T>(IReadOnlyList<T>? comps, Func<T, int> ticks) where T : class?
    {
        if (comps == null) return null;

        try
        {
            var count = comps.Count;
            var result = new int[count];
            for (var i = 0; i < count; i++)
            {
                var comp = comps[i];
                result[i] = comp != null ? ticks(comp) : Missing;
            }

            return result;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
