using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The yard of the yard-build verb: the first square of side 2 * half + 1, in the order the caller gives the
/// candidate centers, whose cells are all free and whose border cells all accept the wall (a wall refuses marsh and
/// shallow water, ledger ruling A91). A cell is an int, z * width + x, so the search needs no game type. The caller
/// orders the centers outward from the map's center, so a seed whose first square already passed keeps it.</summary>
public static class YardSquare
{
    /// <summary>The half side of the yard: a 7 by 7 square.</summary>
    public const int Half = 3;

    /// <summary>The first center whose square is acceptable, or null when none is. `free` is asked for every cell of
    /// the square (interior and border), `wallOk` for the border cells only. A cell outside the grid's columns (x
    /// below 0 or at width or more) is never free; the predicates answer for rows outside the map.</summary>
    public static int? Find(IEnumerable<int> centers, int width, Func<int, bool> free, Func<int, bool> wallOk,
        int half = Half)
    {
        foreach (var center in centers)
            if (Fits(center, width, free, wallOk, half))
                return center;
        return null;
    }

    /// <summary>The centers past a radius, nearest first: every cell of a width by height grid that keeps `half` cells
    /// from every edge and lies at a distance of the whole radius below `radius` or more from (cx, cz), by squared
    /// distance, ties by row and then column. The yard-build verb searches the game's radial list first, which it
    /// cuts at `Mathf.Min(50, ...)` (the pattern of GenRadial itself holds 20,000 cells and runs to about radius 80),
    /// and this ring after it. The ring starts at the whole radius below a fractional one (map 75: 33.5 gives 33), so
    /// the two lists overlap by under a cell and no cell falls between them; a cell in both is harmless to the search.
    /// A map with room past the radial list (the 250 by 250 map of the two-colony seed) gives its next yard further
    /// out; a map without (its 120 by 120 map has about two squares past radius 50) does not, and the plan's optional
    /// yards (P7) then record yard-none. Nothing of the first list changes, so a seed whose first square already
    /// passed keeps it.</summary>
    public static IEnumerable<int> Ring(int cx, int cz, int width, int height, double radius, int half = Half)
    {
        var cells = new List<(int Cell, int D2)>();
        var inner = (long)Math.Floor(radius);
        var inner2 = inner * inner;
        for (var z = half; z < height - half; z++)
            for (var x = half; x < width - half; x++)
            {
                var d2 = (long)(x - cx) * (x - cx) + (long)(z - cz) * (z - cz);
                if (d2 >= inner2)
                    cells.Add((z * width + x, (int)Math.Min(d2, int.MaxValue)));
            }

        // The order is by distance, then row, then column: the cell index is z * width + x, so it carries both.
        return cells.OrderBy(c => c.D2).ThenBy(c => c.Cell).Select(c => c.Cell);
    }

    private static bool Fits(int center, int width, Func<int, bool> free, Func<int, bool> wallOk, int half)
    {
        var cx = center % width;
        var cz = center / width;
        if (center < 0 || cx - half < 0 || cx + half >= width || cz - half < 0)
            return false;
        // The same scan as the earlier driver code: the free test over the whole square, then the walls.
        for (var dz = -half; dz <= half; dz++)
            for (var dx = -half; dx <= half; dx++)
                if (!free((cz + dz) * width + cx + dx))
                    return false;
        foreach (var cell in Border(center, width, half))
            if (!wallOk(cell))
                return false;
        return true;
    }

    /// <summary>The border cells of the square around a center, row by row from the lowest z and x.</summary>
    public static IReadOnlyList<int> Border(int center, int width, int half = Half)
    {
        var cx = center % width;
        var cz = center / width;
        var cells = new List<int>();
        for (var dz = -half; dz <= half; dz++)
            for (var dx = -half; dx <= half; dx++)
                if (Math.Abs(dx) == half || Math.Abs(dz) == half)
                    cells.Add((cz + dz) * width + cx + dx);
        return cells;
    }

    /// <summary>The step's failure text when no square fits.</summary>
    public static string NoSquareMessage(int mapId) =>
        "no empty 7 by 7 square on map " + mapId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
