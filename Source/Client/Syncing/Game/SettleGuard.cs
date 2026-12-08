using System.Linq;
using System.Reflection;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The tile cancels of the synced commands that put a colony or a camp on a world tile. The buttons are disabled on a tile that
/// is not free, but that check runs only on the clicking PC at click time. Two caravans on one empty tile that both settle
/// before either command runs, or a confirm dialog open while another colony settles the tile, send a command for a tile that
/// has a settlement and a map by the time it executes. Vanilla's Settle body then adds a settlement without a map, reuses the other
/// colony's map and enters a null map in its second long event: every player is sent to the main menu, and the command stays in
/// the server's log, so a rejoin replays it. Set up camp would hand the other colony's settlement to the caravan's faction. Every
/// cancel reads the synced world state only (the caravan's tile, the world objects, the maps), so every client gives the same
/// answer, writes one log line, and tells only the player who pressed the button.
/// </summary>
public static class SettleGuard
{
    /// <summary>
    /// True (the command is dropped) when the caravan's tile is not valid for a new settlement, or has a map. The map
    /// test also covers a Camp, which TileFinder.IsValidTileForNewSettlement accepts even when the camp's map exists. A valid empty
    /// tile is never refused. A command without a caravan is left to CancelIfAnyArgNull.
    /// </summary>
    public static bool RefusesOccupiedTile(object target, object[] args)
    {
        if (args == null || args.Length == 0 || !(args[0] is Caravan caravan))
            return false;

        var tile = caravan.Tile;
        var valid = TileFinder.IsValidTileForNewSettlement(tile);
        var hasMap = Current.Game.FindMap(tile) != null;
        if (valid && !hasMap)
            return false;

        Log.Warning(SettleTexts.RefusedLog(tile.tileId, hasMap));
        TellTheIssuer(SettleTexts.RefusedMessage);
        return true;
    }

    /// <summary>
    /// The cancel of Set up camp (the lambda of SettleInEmptyTileUtility.SetupCamp; the closure holds the caravan). It judges as the
    /// camp button does: refused when a map cannot be made at the tile or a map parent is there. Without it a camp set up after
    /// another colony settled the tile gets that colony's map back from GetOrGenerateMap and SetFaction hands its settlement over.
    /// </summary>
    public static bool RefusesOccupiedCampTile(object target, object[] args)
    {
        var caravan = CaravanOfClosure(target);
        if (caravan == null)
            return false;

        var tile = caravan.Tile;
        if (SettleInEmptyTileUtility.CanCreateMapAt(tile) && !Find.WorldObjects.AnyMapParentAt(tile))
            return false;

        Log.Warning(SettleTexts.CampRefusedLog(tile.tileId));
        TellTheIssuer(SettleTexts.CampRefusedMessage);
        return true;
    }

    /// <summary>The caravan in the closure of the camp lambda, or null.</summary>
    public static Caravan CaravanOfClosure(object target) =>
        target?.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(Caravan)).Select(f => f.GetValue(target) as Caravan).FirstOrDefault();

    /// <summary>
    /// True when a colony cannot be created on the tile any more (another colony took it between the creator's check and the
    /// command). The creator's window checks IsValidTileForNewSettlement only when its button is pressed. A tile that has a map is
    /// refused too: IsValidTileForNewSettlement accepts a tile with a Camp on it, and while the camp's map is up the new colony would
    /// start on that map and its settlement would have no map of its own.
    /// </summary>
    public static bool RefusesColonyTile(PlanetTile tile)
    {
        if (TileFinder.IsValidTileForNewSettlement(tile) && Current.Game.FindMap(tile) == null)
            return false;

        Log.Warning(SettleTexts.ColonyTileRefusedLog(tile.tileId));
        return true;
    }

    /// <summary>The message is for the player whose command it was, on that client only, and never while a catch-up simulates.</summary>
    public static void TellTheIssuer(string message)
    {
        if (TickPatch.currentExecutingCmdIssuedBySelf && !TickPatch.Simulating)
            Messages.Message(message, MessageTypeDefOf.RejectInput, historical: false);
    }
}
