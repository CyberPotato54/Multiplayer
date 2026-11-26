namespace Multiplayer.Common.Exchange;

/// <summary>Every text of the stock view, as literal English.</summary>
public static class StockTexts
{
    public const string OnBeacons = "On trade beacons";
    public const string Updating = "updating";
    public const string NoBeacon = "No trade beacon.";
    public const string Footer = "Items on all trade beacons of this colony are listed, with or without power.";
    public const string Stockpiles = "Stockpiles";
    public const string NoReadout = "Nothing counted in stockpiles.";
    public const string ReadFailed = "Could not read this map.";
    public const string NoSettlementMap = "This colony has no settlement with a map.";
    public const string Section = "Exchange";
    public const string StockButton = "Stock";
    public const string NoOtherColony = "No other colony to show.";
    public const string JoinAColony = "Join a colony to see the stock of other colonies.";

    public static string Title(string colony) => "Stock of " + colony;

    /// <summary>The line under the goods when some beacons have no power; null when every beacon has power.</summary>
    public static string? UnpoweredLine(int beacons, int unpowered)
    {
        if (unpowered <= 0 || beacons <= 0) return null;
        if (beacons == 1) return "The trade beacon has no power.";
        return unpowered + " of " + beacons + (unpowered == 1 ? " trade beacons has" : " trade beacons have") +
               " no power.";
    }

    public static string Kept(int stacks) => "kept (forbidden): " + stacks;

    public static string HitPoints(int min, int max) =>
        min == max ? "hit points " + min + " %" : "hit points " + min + " to " + max + " %";

    public static string GroupLabel(string label, string? quality, bool minified)
    {
        var text = label;
        if (quality != null) text += " (" + quality + ")";
        if (minified) text += " (minified)";
        return text;
    }

    public static string StockTip(string colony) =>
        "Show what " + colony + " has on its trade beacons and in its stockpiles.";

    public static string ReadFailedLog(string settlement) => "Stock view: could not read " + settlement + ": ";
}
