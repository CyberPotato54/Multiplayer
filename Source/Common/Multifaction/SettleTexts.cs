#nullable enable
using System.Globalization;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The texts of the tile guards of the commands that put a colony or a camp on a world tile (Settle, Set up camp, Create colony):
/// the one log line a refused command writes on every client, and the short message the player who pressed the button reads (on
/// that client only). Every line is worded so that no sitter or owner refusal count of the rig reads it.
/// </summary>
public static class SettleTexts
{
    public const string TileHasMapFormat = "Settle refused: tile {0} already has a map (another colony settled there).";
    public const string TileNotValidFormat = "Settle refused: tile {0} is not a valid tile for a new settlement.";
    public const string CampRefusedFormat = "Set up camp refused: tile {0} can no longer take a new map (a settlement or a map is there).";
    public const string ColonyTileRefusedFormat = "Create colony refused: tile {0} is not a valid tile for a new settlement any more.";

    /// <summary>What the player who pressed Settle reads when the command was refused.</summary>
    public const string RefusedMessage = "This tile can no longer be settled.";

    /// <summary>What the player who pressed Set up camp reads when the command was refused.</summary>
    public const string CampRefusedMessage = "A camp can no longer be set up on this tile.";

    /// <summary>What the player who created a colony reads when the tile was taken meanwhile.</summary>
    public const string ColonyTileRefusedMessage = "This tile can no longer be used for a new colony. Pick another tile.";

    /// <summary>The reason the Create colony button gives for a tile that has a map (a camp's map that is still up).</summary>
    public const string ColonyTileHasMapReason = "A map is already open on this tile.";

    public static string RefusedLog(int tile, bool hasMap) =>
        string.Format(CultureInfo.InvariantCulture, hasMap ? TileHasMapFormat : TileNotValidFormat, tile);

    public static string CampRefusedLog(int tile) => string.Format(CultureInfo.InvariantCulture, CampRefusedFormat, tile);

    public static string ColonyTileRefusedLog(int tile) => string.Format(CultureInfo.InvariantCulture, ColonyTileRefusedFormat, tile);
}
