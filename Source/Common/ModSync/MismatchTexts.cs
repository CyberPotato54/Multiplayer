namespace Multiplayer.Common;

/// <summary>The words of the plain-language card on top of the mod mismatch window.</summary>
public static class MismatchTexts
{
    public const string Title = "To join this server you need to:";
    public const string StepUpdate = "Update the mod to the server's build.";
    public const string StepSync = "Sync your mods with the server's list.";
    public const string StepFix = "Fix your files and restart.";
    public const string StepRestart = "Restart the game.";
    public const string NothingNeeded = "Nothing is needed. You can join.";
    public const string DetailsTick = "Details for the owner";

    /// <summary>The tooltip of Sync with server when it is on. The card and the bottom row of the window show this one text.</summary>
    public const string SyncOnTip =
        "Copies your Steam copies of the listed mods into your Mods folder, applies the server's " +
        "order and settings, then restarts the game and joins again.";

    public static string StepSubscribe(int n) => $"Subscribe to {n} of the server's mods.";

    public static string StepGet(int n) => $"Get {n} of the server's mods.";

    /// <summary>The tooltip of a step button that is off: the reason the real button gives, unchanged.</summary>
    public static string ButtonReason(string reason) => reason;
}
