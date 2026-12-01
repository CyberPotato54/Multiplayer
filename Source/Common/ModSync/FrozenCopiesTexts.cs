namespace Multiplayer.Common;

/// <summary>The player texts of the Frozen mod copies settings row and window (Q4).</summary>
public static class FrozenCopiesTexts
{
    public const string SectionTitle = "Frozen mod copies";
    public const string ManageButton = "Manage frozen copies";
    public const string SectionTip =
        "Sync with server makes frozen copies of Steam mods in your Mods folder. This lists them and moves the ones you no longer need.";

    public const string WindowTitle = "Frozen mod copies";
    public const string Intro =
        "These folders in your Mods folder were made by Sync with server from your Steam copies. A removed folder is moved to " +
        "MpModSync/removed-<date> beside your Mods folder, not deleted. A copy that is in your active mod list is never moved.";

    public const string None = "There are no frozen copies in your Mods folder.";

    public const string StateInUse = "in use";
    public const string StateSteamActive = "not in use, the Steam copy is active";
    public const string StateNotInUse = "not in use";

    public const string RemoveUnusedButton = "Remove unused";
    public const string RemoveUnusedTip =
        "Moves the frozen copies of mods that are not in your active mod list at all.";

    public const string RemoveAllButton = "Remove all (back to the Steam versions)";
    public const string RemoveAllTip =
        "Moves every frozen copy that is not itself in use, including a stale copy of a mod that is active through its Steam copy.";

    public const string CloseButton = "Close";
    public const string NothingToRemove = "Nothing to remove.";
    public const string ReadFailed = "Reading your Mods folder failed. See the log.";

    public static string MoveFailed(string exceptionType) =>
        $"Nothing could be moved because of an error ({exceptionType}). Your Mods folder was not changed by this click. See the log.";

    public static string ConfirmRemoveAll(int count) =>
        $"Move {count} frozen {(count == 1 ? "copy" : "copies")} out of your Mods folder? The mods fall back to their Steam versions " +
        "the next time you use them. You can move a folder back by hand.";

    public static string Moved(int moved, int failed, string destination) =>
        failed == 0
            ? $"Moved {moved} {(moved == 1 ? "folder" : "folders")} to {destination}."
            : $"Moved {moved} {(moved == 1 ? "folder" : "folders")} to {destination}. {failed} could not be moved and stay in your Mods folder. Close the programs that use them and try again.";
}
