using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The count guard of a transpiler that swaps one call for another. The swap is made only when the method holds exactly
/// the expected number of such calls; for any other number the instructions come back as they were, and the count is
/// reported so the caller can log one error. A game update then fails loudly and the patched method keeps running as
/// the game wrote it.
/// </summary>
public static class CallReplacement
{
    public static List<T> Replace<T>(IEnumerable<T> source, Func<T, bool> isTarget, Func<T, T> replacement,
        int expected, out int found)
    {
        var original = new List<T>(source);
        found = 0;
        foreach (var item in original)
            if (isTarget(item))
                found++;

        if (found != expected)
            return original;

        var result = new List<T>(original.Count);
        foreach (var item in original)
            result.Add(isTarget(item) ? replacement(item) : item);
        return result;
    }
}
