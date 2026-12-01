using System.Globalization;

namespace Multiplayer.Common;

/// <summary>The texts of the lag rules (R1 to R8, the usage line and NotLoaded). Tests and code share this copy.</summary>
public static class LagTexts
{
    public const string Usage = "Usage: lag | lag skip <player> | lag wait <player>";
    public const string NotLoaded = "The lag rules are not loaded on this server.";

    public static string R1(int seconds) =>
        $"The server no longer waits for you: you are {seconds} s behind. Your game catches up by itself. " +
        "Click the red square next to the chat button to catch up at once.";

    public static string R2(string name) => $"{name} is far behind. The game goes on and {name} catches up.";

    public static string R3(string name) => $"{name} has caught up.";

    public static string R4(LagSettings s) =>
        $"Lag: pause at {s.PauseBehindTicks} ticks, wait {s.WaitSeconds} s, slowdown up to {s.MaxSlowdownPercent}%, " +
        $"frame time up to {s.MaxFrameTimePercent}%.";

    public static string R5(string name, int ticks, float frameTime, string state) =>
        $"{name}: {ticks} ticks behind, {frameTime.ToString("0.0", CultureInfo.InvariantCulture)} ms frames, {state}";

    public const string StateWaited = "waited for";
    public const string StateLoading = "loading";
    public static string StateSkipped(long seconds) => $"skipped for {seconds} s";
    public static string StateSkippedBy(string admin) => $"skipped by {admin}";

    public static string R6(string name) => $"No longer waiting for {name}.";
    public static string R7(string name) => $"Waiting for {name} again.";
    public static string R8(string name) => $"{name} is not playing.";

    public static string L403(string name, int heldSeconds, int ticks, string by) =>
        $"Lag: no longer waiting for {name}: held the clock for {heldSeconds} s, {ticks} ticks behind ({by}).";

    public static string L404(string name, int ticks, string by) =>
        $"Lag: waiting for {name} again: {ticks} ticks behind ({by}).";

    public static string L426(string name, int ticks, int percent) =>
        $"{name} is {ticks} ticks behind. The game runs at {percent}% speed until they catch up.";

    public static string L427(string name, float frameTime, int percent) =>
        $"{name}'s game needs {frameTime.ToString("0.0", CultureInfo.InvariantCulture)} ms a frame. " +
        $"The game runs at {percent}% speed until it gets faster.";

    public static string L428(long seconds) => $"Lag: the slowdown ended after {seconds} s.";

    public const string ClockStill = "The game clock stands still.";

    public static string ClockSpeed(int percent) => $"The game clock runs at {percent}% speed.";

    public static string L406(string name, int seconds) =>
        $"Join point aborted: the issuer {name} is far behind and did not upload within {seconds} s. It is disconnected.";

    public static string R38(int mapId) =>
        $"The server takes no more new maps until the next join point, so your commands for map {mapId} are dropped. " +
        "An admin can make a join point now with /joinpoint.";

    public static string NewMapRefused(int mapId) => R38(mapId);

    // #1004: a dev-mode command was refused. The first line is for a server with dev mode off, the second for one where
    // only an admin may use it.
    public const string DevModeDisabled = "Dev mode is off on this server, so that dev action was ignored.";
    public const string DevModeHostOnly = "Only an admin can use dev mode on this server, so that dev action was ignored.";

    public static string L410(string type, string name, string reason) =>
        $"Command policy: dropped {type} from {name}: {reason}.";

    public const string ReasonServerOnly = "only the server sends this command";
    public const string ReasonWrongLength = "the payload has the wrong length";
    public const string ReasonAdminReset = "only an admin resets time votes";
    public static string ReasonUnknownType(int n) => $"the command type {n} is unknown";
    public static string ReasonSpeedRange(int value) => $"the speed value {value} is out of range";
    public static string ReasonVoteRange(int value) => $"the vote value {value} is out of range";

    public static string ReasonHeldMap(int mapId, int factionId) =>
        $"map {mapId} is assigned to faction {factionId}, which is held";

    public static string HeldMapRefused(ColonyLabel colony) =>
        $"This map belongs to {colony.Colony}, which is held while {colony.Who} {colony.Is} away. The server " +
        $"refuses orders on it until {colony.Who} {colony.Plays} again or an admin releases it.";

    public static readonly string ReasonOverBudget =
        $"over the command budget ({PlayerTraffic.CommandBurst} commands or " +
        $"{PlayerTraffic.CommandByteBurst / (1024 * 1024)} MiB at once, then {PlayerTraffic.CommandsPerSecond} " +
        $"commands and {PlayerTraffic.CommandBytesPerSecond / 1024} KiB a second)";

    /// <summary>The player's own note when the server drops orders over the command budget.</summary>
    public const string OverBudgetNotice =
        "The server dropped some of your orders because you sent too many at once. Wait a moment and try again.";

    public static string L424(string name, int mapId) =>
        $"Command policy: {name} sent the first command for map {mapId}, which the last join point does not hold.";
}
