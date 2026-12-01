namespace Multiplayer.Common;

/// <summary>Every text of the drift healer: the player's chat lines, the gate's refusal and the operator's log lines.</summary>
public static class DriftHealTexts
{
    /// <summary>Sent to the player just before the reload.</summary>
    public static string Reload(int tick) =>
        $"Your game drifted from the server's at tick {tick}. The server reloads it now from the world it has stored. " +
        "Keep the game open.";

    /// <summary>Sent once when the account has used up its reloads of the hour.</summary>
    public static string Limit(int tick, int count) =>
        $"Your game drifted from the server's at tick {tick}. The server has reloaded it {count} " +
        $"time{(count == 1 ? "" : "s")} in the last hour, so it leaves it as it is now. " +
        "Leave to the main menu and join again to reload it yourself.";

    /// <summary>Sent once when the server could not reload the player in time.</summary>
    public const string GaveUp =
        "Your game differs from the server's and the server could not reload it. " +
        "Leave to the main menu and join again to reload it yourself.";

    /// <summary>The reason in the gate's L410 log line.</summary>
    public const string ReasonHeld = "the player's game differs from the reference and waits for a reload";

    /// <summary>Sent to the player when a held order is dropped, at most once in 10 seconds.</summary>
    public const string HoldNotice =
        "Your order was not sent: the server is checking your game against the others. Try again in a few seconds.";

    public static string Checking(string name, string reference, int tick, int seconds) =>
        $"Desync heal: {name} drifted from {reference} at tick {tick}. Checking in {seconds} seconds.";

    public static string Asked(string name, int joinPointTick) =>
        $"Desync heal: asked {name} to reload from the join point at tick {joinPointTick}.";

    public static string Left(string name, string why) => $"Desync heal: {name} is left as it is: {why}.";

    public static string Suspect(int diverged, int others, string reference) =>
        $"Desync heal: {diverged} of {others} other players differ from reference {reference}, so the reference is the " +
        "likely one that drifted. Nobody is reloaded.";

    /// <summary>The reason of the Left line for a decision that the heal-storm breaker held back.</summary>
    public static string Skipped(int minutes) => $"healing is stopped for the next {minutes} minutes";

    public static string AbortedOwn(string name) =>
        $"Join point aborted: the issuer {name} differs from the reference and its world is not stored.";
}
