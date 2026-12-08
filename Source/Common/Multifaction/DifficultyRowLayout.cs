#nullable enable
using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>One control of the difficulty controls: where it sits (from the top left of the controls) and how big.</summary>
public readonly record struct ControlBox(int Row, float X, float Y, float Width, float Height);

/// <summary>
/// Where the buttons and the checkbox under a colony's name go in the Factions window, pure. The controls flow left to right and
/// wrap to the next row when the next one does not fit the column; a control wider than the column is narrowed to it. Nothing
/// overlaps and nothing leaves the column, for any width of at least <see cref="MinWidth"/>. The drawing code lays out exactly
/// these boxes.
/// </summary>
public static class DifficultyRowLayout
{
    public const float ControlHeight = 24f;

    /// <summary>The gap between two controls of a row.</summary>
    public const float Gap = 4f;

    /// <summary>The gap between two rows: the spacing of the cell's vertical group.</summary>
    public const float RowGap = 1f;

    public const float MinWidth = 120f;

    // Preferred widths.
    public const float OpenWidth = 150f;
    public const float AdminWidth = 130f;
    public const float WorldButtonWidth = 180f;
    public const float LockWidth = 220f;

    /// <summary>A colony's own row: the viewer's colony gets the open button, an admin gets the admin button.</summary>
    public static IReadOnlyList<ControlBox> ForColony(float width, bool own, bool admin)
    {
        var wanted = new List<float>();
        if (own) wanted.Add(OpenWidth);
        if (admin) wanted.Add(AdminWidth);
        return Flow(width, wanted, startNewRowAfter: -1);
    }

    /// <summary>The world default's controls: the edit button on the first row, the lock checkbox on a second row.</summary>
    public static IReadOnlyList<ControlBox> ForWorldDefault(float width) =>
        Flow(width, new List<float> { WorldButtonWidth, LockWidth }, startNewRowAfter: 0);

    /// <summary>The height of the rows of <paramref name="boxes"/>, with the gap between rows.</summary>
    public static float HeightOf(IReadOnlyList<ControlBox> boxes)
    {
        var rows = RowCount(boxes);
        return rows == 0 ? 0f : rows * ControlHeight + (rows - 1) * RowGap;
    }

    public static int RowCount(IReadOnlyList<ControlBox> boxes) => boxes.Count == 0 ? 0 : boxes[boxes.Count - 1].Row + 1;

    private static IReadOnlyList<ControlBox> Flow(float width, List<float> wanted, int startNewRowAfter)
    {
        width = Math.Max(width, MinWidth);
        var boxes = new List<ControlBox>();
        var row = 0;
        var x = 0f;
        for (var i = 0; i < wanted.Count; i++)
        {
            var w = Math.Min(wanted[i], width);
            var forced = i > 0 && i - 1 == startNewRowAfter;
            if (x > 0f && (forced || x + Gap + w > width))
            {
                row++;
                x = 0f;
            }

            if (x > 0f) x += Gap;
            boxes.Add(new ControlBox(row, x, row * (ControlHeight + RowGap), w, ControlHeight));
            x += w;
        }

        return boxes;
    }
}
