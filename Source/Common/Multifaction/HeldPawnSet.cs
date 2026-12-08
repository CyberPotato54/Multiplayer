using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The pawns of the held caravans and pods, for the length of one world tick. The client rebuilds it before the world
/// ticks and clears it afterwards (a finalizer, so a throwing tick cannot leave it behind). A pawn is skipped only while
/// the world ticks: a pawn that enters a map ticks there as always, even if it was in the set a moment before. The
/// answer is a lookup only; nothing enumerates the set, so its order never matters.
/// </summary>
public sealed class HeldPawnSet<T> where T : class
{
    private readonly HashSet<T> items = new();

    public int Count => items.Count;

    public void Rebuild(IEnumerable<T> pawns)
    {
        items.Clear();
        foreach (var p in pawns)
            items.Add(p);
    }

    public void Clear() => items.Clear();

    /// <summary>True only inside the world tick, and only for a pawn in the set.</summary>
    public bool Skips(bool tickingWorld, T pawn) => tickingWorld && items.Count > 0 && items.Contains(pawn);
}
