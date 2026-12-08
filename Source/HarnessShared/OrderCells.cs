namespace Multiplayer.Harness.Shared;

/// <summary>The cell of the claim rows' Goto order, as offsets from the pawn. The driver asks the game whether a cell is
/// standable and reachable by the pawn and takes the first offset of this fixed scan that is, so the same map state gives
/// the same cell, with no randomness. A cell the pawn cannot reach would end the Goto in the tick it starts, and the row's
/// watcher would never see the job.</summary>
public static class OrderCells
{
    /// <summary>The walk the order asks for, in cells. Five cells take the pawn well over a frame of ticks at normal speed.</summary>
    public const int Distance = 5;

    /// <summary>The offsets at the distance in scan order: east, west, north, south, then the four diagonals.</summary>
    public static IReadOnlyList<(int Dx, int Dz)> Offsets(int distance)
    {
        if (distance < 1)
            throw new ArgumentOutOfRangeException(nameof(distance), "the distance is at least 1");
        return new[]
        {
            (distance, 0), (-distance, 0), (0, distance), (0, -distance),
            (distance, distance), (-distance, distance), (distance, -distance), (-distance, -distance),
        };
    }

    /// <summary>The first offset the test accepts, or null when none is. The test is asked in scan order and no further
    /// than the first accepted offset.</summary>
    public static (int Dx, int Dz)? Pick(int distance, Func<(int Dx, int Dz), bool> accepts)
    {
        foreach (var offset in Offsets(distance))
            if (accepts(offset))
                return offset;
        return null;
    }
}
