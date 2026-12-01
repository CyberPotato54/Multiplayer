namespace Multiplayer.Common;

/// <summary>What the bootstrap window says about the server's world rules and about a save the server did not take.</summary>
public static class BootstrapTexts
{
    public const string CreateButton = "Create game and upload save";

    public const string RulesHeader = "The server's settings give the new world these rules:";

    public const string RulesFooter =
        "The world keeps them for good. To change them, edit settings.toml on the server and restart it before you create the game.";

    public const string NoRules =
        "This server did not send its world rules, so it runs an older build. No world can be created from this window. " +
        "Update the server, or use the game build that matches it.";

    /// <summary>The block above the create button: the header, one line for each rule, the footer.</summary>
    public static string RulesBlock(BootstrapWorldRules rules) =>
        $"{RulesHeader}\n{string.Join("\n", rules.Lines())}\n{RulesFooter}";

    /// <summary>
    /// The window's line after the server refused a save, with the server's reason in it. canCreateAgain: the window
    /// shows its create button again.
    /// </summary>
    public static string Refused(string reason, bool canCreateAgain) =>
        $"The server did not take the world. {reason} Nothing was stored on the server." +
        (canCreateAgain ? $" Press \"{CreateButton}\" to create the world again." : "");

    public const string UseExistingSave = "Use an existing save";

    public const string UseThisSave = "Use this save";

    public const string ExistingSaveNote =
        "The server's world will be this save, with the rules above. A save made without multiplayer has one colony " +
        "(faction). It becomes the host colony: the user who uploads it must be the host or an admin when the final server " +
        "starts. Other players start their own colonies when they join, and you cannot give them colonies of the save.";

    public const string ModsDifferNote =
        "This save was made with other mods than the ones active now. The server will pin the mods that are active now. " +
        "Restart the game with the save's mods first if you want the same list.";

    public const string NoColonist =
        "This save has no colonist the window can wait for. Closing the window ends this start: reconnect to the server and choose another save.";

    public const string LoadingSave = "Loading the save...";
}
