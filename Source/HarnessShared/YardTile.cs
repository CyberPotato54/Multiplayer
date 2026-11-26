using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>Which world tiles select-tile may choose for a colony that builds yards (A141). A tile of Mountainous
/// hilliness, or one that carries the Mountain mutator, makes a map of rock with no open 7 by 7 square near the
/// center: econ-seed-b on tile 373 (BorealForest, Mountainous, the Mountain and MixedBiome mutators) ended
/// "no empty 7 by 7 square on map 1". select-tile skips such a tile, so a seed takes the next valid one in its band.
/// The names are the game's: the Hilliness enum value and the TileMutatorDef defName.</summary>
public static class YardTile
{
    /// <summary>The hilliness values that leave too little open ground.</summary>
    public static readonly IReadOnlyList<string> RockyHilliness = ["Mountainous", "Impassable"];

    /// <summary>The mutator that turns a tile into a mountain map.</summary>
    public const string MountainMutator = "Mountain";

    /// <summary>True when a map of the tile can hold the yards of a run.</summary>
    public static bool Suits(string hilliness, IEnumerable<string> mutators) =>
        !RockyHilliness.Contains(hilliness, StringComparer.Ordinal) &&
        !mutators.Contains(MountainMutator, StringComparer.Ordinal);
}
