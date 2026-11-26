using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The size of a new colony's map (design-sync 2c). The CreateFaction command carries it. The Create Faction tab offers
/// <see cref="Offered"/> and preselects the world's own size when it is one of them. Inside the command a size outside
/// <see cref="Min"/> to <see cref="Max"/> becomes <see cref="Default"/>, so every PC decides alike from the same
/// command. No size above the earlier fixed 250 is offered.
/// </summary>
public static class MapSizeRules
{
    public const int Default = 250;
    public const int Min = 150;
    public const int Max = 300;

    public static readonly IReadOnlyList<int> Offered = new[] { 200, 225, 250 };

    /// <summary>The size the tab shows first: the world's size when the tab offers it, else <see cref="Default"/>.
    /// </summary>
    public static int Preselect(int worldSize) => Offered.Contains(worldSize) ? worldSize : Default;

    /// <summary>The size the command generates: the sent size from <see cref="Min"/> to <see cref="Max"/>, else
    /// <see cref="Default"/>.</summary>
    public static int InCommand(int size) => size is >= Min and <= Max ? size : Default;
}
