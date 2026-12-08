namespace Multiplayer.Common;

/// <summary>The texts of the offline colony rules. Tests and code share this copy.</summary>
public static class OfflineTexts
{
    public const string ReasonNoAsync = "Saved/info.xml says the world was created without async time";
    public const string ReasonNoInfo = "Saved/info.xml is missing or unreadable";
    public const string ReasonNoFactionMemory = "no faction memory is loaded";

    public static string R30(ColonyLabel colony) =>
        $"{colony.Lead} is held while {colony.Who} {colony.Is} away.";

    public const string R31 =
        "Your colony has no claimed map, so it keeps running when you leave. Look at your colony map and type /offline claim.";

    public const string R32 =
        "Welcome back. Your colony was held while you were away. It is paused. Unpause it when you are ready.";

    /// <summary>
    /// A member of a colony that an admin released comes back: who released it and how long ago. The console and the control
    /// channel read as "The server console".
    /// </summary>
    public static string R32b(string releasedBy, long secondsAgo) =>
        $"Welcome back. {(releasedBy is "console" or "control" ? "The server console" : releasedBy)} released your colony " +
        $"{Ago(secondsAgo)} ago, so it ran while you were away.";

    /// <summary>"less than a minute", "40 minutes", "1 hour", "25 hours", "2 days": whole units, rounded down.</summary>
    public static string Ago(long seconds) =>
        seconds < 60 ? "less than a minute" :
        seconds < 3600 ? Units(seconds / 60, "minute") :
        seconds < 172800 ? Units(seconds / 3600, "hour") : Units(seconds / 86400, "day");

    private static string Units(long n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";

    public static string L411(int count) => $"Offline: loaded {count} map claims from Saved/mapowners.toml.";

    public static string L417(int factionId, string name, string mapIds) =>
        $"Offline: faction {factionId} has no player in the game ({name} left): holding maps {mapIds}.";

    public static string L417NoName(int factionId, string mapIds) =>
        $"Offline: faction {factionId} has no player in the game: holding maps {mapIds}.";

    public static string L417Start(int colonies, int maps) =>
        $"Offline: holding {colonies} colonies with {maps} maps at start.";

    public static string L418(int factionId, string name, string mapIds) =>
        $"Offline: faction {factionId} is attended again ({name}): the hold on maps {mapIds} ended.";

    public static string L419(int factionId, string by) =>
        $"Offline: the hold on faction {factionId} was lifted by {by}.";

    public static string L420(string reason) => $"Offline: holdMaps and mapSpeed are inactive: {reason}.";

    /// <summary>Start hint for an async, owned world whose settings.toml leaves holdMaps out. It changes no behaviour.</summary>
    public const string HoldMapsMissing =
        "Offline: holdMaps is off because the key is not in settings.toml. Colonies whose players are away keep running " +
        "and cost every player's PC. Add holdMaps = true under [offline] to pause them; see \"Colonies that stay paused " +
        "while the players are away\" in docs/hosting-unraid.md.";

    /// <summary>A leave mark that met its guard: the leaver asked to quit and never disconnected.</summary>
    public static string LeaveEnded(int factionId, string name, long seconds) =>
        $"Offline: the leave of {name} ended after {seconds} seconds without a disconnect: faction {factionId} is attended again.";

    /// <summary>Another member of a leaving colony plays, so the leave hold ends.</summary>
    public static string LeaveTakenOver(int factionId, string name) =>
        $"Offline: {name} plays faction {factionId}, so its leave hold ended.";

    public const string Usage =
        "Usage: offline | offline claim [mapId] [auto] | offline unclaim <mapId> | offline assign <mapId> <player|factionId> | offline release <player|factionId>";

    public const string R10 = "Only a player in the game can claim a map. Use: offline assign <mapId> <player>.";
    public const string R11 = "Only a member of a colony can claim a map for it.";
    public const string NpcFaction = "Your faction is not a colony of this world, so it cannot claim a map.";
    public const string R12 = "Look at a colony map and type /offline claim.";

    public static string R13(int mapId) =>
        $"Map {mapId} is claimed by another colony. It is now disputed: it is not held and everyone can change its speed until an admin runs: offline assign {mapId} <player>.";

    public static string R14(int count) => $"Your colony already has {count} claimed maps, which is the limit.";
    public static string R15(string name, int mapId) => $"{name} claimed map {mapId} for their colony.";
    public static string R16(int mapId, ColonyLabel colony) => $"Map {mapId} now belongs to {colony.Colony}.";
    public static string R17(int mapId) => $"Removed the claim on map {mapId}.";
    public static string R18(int mapId) => $"Map {mapId} has no claim.";

    private const string ClaimHint = " If this map belongs to your colony, look at it and type /offline claim.";

    /// <summary>
    /// A held colony's map refuses a speed. An admin reads how to run it anyway: the release command, by faction id
    /// because that always resolves.
    /// </summary>
    public static string R20(ColonyLabel colony, int factionId, bool admin) =>
        $"{colony.Lead} is held while {colony.Who} {colony.Is} away. It runs again when {colony.Who} {colony.Plays}." +
        (admin ? $" To run it anyway, type /offline release {factionId}." : "") + ClaimHint;

    /// <summary>
    /// Another colony's map refuses a speed. An admin may pause it and never run it, so their text says so and leaves out
    /// the claim hint, which is for the players of a colony. Under LowestWins their pause key sends a vote, which is
    /// refused, so that text names /pause and promises no key.
    /// </summary>
    public static string R21(ColonyLabel colony, bool admin, bool lowestWins = false) => admin
        ? $"This map belongs to {colony.Colony}. Only its players run it. " + (lowestWins
            ? "An admin can pause every colony with /pause."
            : "An admin can pause it with a key.")
        : $"This map belongs to {colony.Colony}. Only its players change its speed." + ClaimHint;

    public const string R22 = "Only admins can change the speed while an admin is online.";

    public const string R23 =
        "Async time is on. Set the speed on each map. Only an admin can pause every colony with /pause.";

    public static string R24(ColonyLabel colony) =>
        $"The hold on {colony.Colony} is lifted. It stays lifted until {colony.Who} {colony.Plays} and " +
        $"{colony.Leaves} again, or the server restarts.";

    public static string R25(string name) => $"{name} is a member of no colony.";
    public static string R26(string id) => $"Unknown faction id {id}.";
    public static string R27(ColonyLabel colony) => $"{colony.Lead} has no claimed map.";
    public static string R33(ColonyLabel colony) => $"{colony.Lead} is not held.";

    public static string R34(string name, int mapId) =>
        $"{name} disputes the claim on map {mapId}. The map is not held and its speed is open to everyone until an admin runs: offline assign {mapId} <player>.";

    public static string R35(int mapId) => $"Map {mapId} was assigned by an admin. Ask an admin to change it.";
    public static string R36(string reason) => $"The colony rules are inactive: {reason}.";
    public const string NoWorldLoaded = "the server has no world loaded";
    public static string R37(int mapId) => $"Map {mapId} is disputed. An admin decides with: offline assign {mapId} <player>.";

    public static string L414(int mapId, int factionId, string by) =>
        $"Offline: map {mapId} now belongs to faction {factionId} ({by}).";

    public static string L415(int mapId, string name, string reason) =>
        $"Offline: claim of map {mapId} by {name} refused: {reason}.";

    public const string ReasonAssigned = "assigned by an admin";
    public static string ReasonColonyHolds(int count) => $"the colony holds {count} maps";
    public static string ReasonTableFull(int count) => $"the table holds {count} maps";

    public static string L422(int mapId, int ticks, int tick) =>
        $"Offline: the pause for map {mapId} waited {ticks} ticks for a tick without other commands and was sent as the last command of tick {tick}.";

    public static string L425(int mapId, int factionId, int tick, string reason) =>
        $"Offline: sent a pause for map {mapId} of faction {factionId} at tick {tick} ({reason}).";

    public static string L423(int mapId, int factionId, string by, string name, int other) =>
        $"Offline: map {mapId} is disputed: faction {factionId} claimed it ({by}), and {name} claims it for faction {other}.";

    public const string ReasonHeld = "held";
    public const string ReasonNotOwner = "not an owner";
    public const string ReasonAdminsOnly = "admins only";

    public static string L421(string type, int mapId, string name, string reason) =>
        $"Time control: dropped {type} for map {mapId} from {name}: {reason}.";
}
