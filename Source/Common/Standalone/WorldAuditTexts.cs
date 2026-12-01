using System.Globalization;

namespace Multiplayer.Common;

/// <summary>The words of the world audit: the report, the one advice line of each kind, the command replies and the event.</summary>
public static class WorldAuditTexts
{
    public const string Started = "World audit started. It is written to audit/last.txt in the data folder.";
    public const string AlreadyRunning = "A world audit is already running.";
    public const string NoWorld = "There is no world to audit.";
    public const string Usage = "Usage: world audit [top N]";
    public const string NoOwner = "(no owner)";
    public const string Estimate = "This is an estimate: the shares of the kinds and the sizes of the colonies. The exact sizes are the compressed sizes of the parts and the maps above.";
    public const string KindsHeader =
        "Largest kinds in the maps (an estimate of the share of the compressed size, from the uncompressed text):";

    public static string TooLarge(string why) => $"the world is too large to audit ({why}); the shares are left out";

    public static string Headline(int tick, double mib, int percent, long capMiB) =>
        $"World audit at tick {tick.ToString(CultureInfo.InvariantCulture)}. The world holds {Mib(mib)} MiB, " +
        $"{percent.ToString(CultureInfo.InvariantCulture)} % of the {capMiB.ToString(CultureInfo.InvariantCulture)} MiB that one packet can carry.";

    public static string Parts(double world, double session, double maps) =>
        $"Parts: world {Mib(world)} MiB, session {Mib(session)} MiB, maps {Mib(maps)} MiB.";

    public static string Mib(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    public static string More(int n) => $"  ... and {n.ToString(CultureInfo.InvariantCulture)} more";

    public static string Advice(string kind) => kind switch
    {
        StoredWorld.Filth => "Filth: cleaning (or a cleaning area) lets it vanish; colonies with large outdoor areas collect the most.",
        StoredWorld.Corpses => "Corpses: burying or destroying the piles shrinks the world.",
        StoredWorld.Plants => "Plants: a very large number of wild or sown plants is the usual cause; cut or stop sowing.",
        StoredWorld.Items => "Items on the ground and in stockpiles: stockpile limits and a dump zone keep them down.",
        StoredWorld.Pawns => "Pawns: many animals or prisoners cost the most.",
        _ => "Nothing a player can quickly clear.",
    };

    /// <summary>The text of the world.audit event: the largest kinds with their share.</summary>
    public static string Event(string kinds) =>
        $"World audit: the three largest kinds are {kinds}. See audit/last.txt.";
}
