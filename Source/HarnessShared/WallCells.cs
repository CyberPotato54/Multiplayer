namespace Multiplayer.Harness.Shared;

/// <summary>The five cells the economy seed hands out as aWall1 to aWall5, for stock-read's walls (ledger ruling A96
/// a). A cell is free and the wall can be built on it: the seed builder asks the yard's own test (a
/// Designator_Build for the steel wall with the map current), because the terrain of a map refuses a steel wall on
/// marsh, shallow water and the like. The cells come in the order the caller gives them, so a seed whose first cells
/// already passed keeps them.</summary>
public static class WallCells
{
    /// <summary>The cells a seed binds: aWall1 to aWall5, one per build step of stock-read.</summary>
    public const int Count = 5;

    /// <summary>The first <paramref name="count"/> candidates that are free and accept the wall, in order. The wall
    /// test is asked of free cells only, and the candidates are read no further than the last one needed. The list
    /// is shorter when the candidates run out.</summary>
    public static IReadOnlyList<T> Pick<T>(IEnumerable<T> candidates, Func<T, bool> free, Func<T, bool> wallOk,
        int count)
    {
        var picked = new List<T>();
        foreach (var cell in candidates)
        {
            if (picked.Count == count)
                break;
            if (free(cell) && wallOk(cell))
                picked.Add(cell);
        }

        return picked;
    }
}
