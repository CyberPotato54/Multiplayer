namespace Multiplayer.Common;

/// <summary>The player texts of the Get the server's mods button and its windows.</summary>
public static class GetModsTexts
{
    public const string Button = "Get the server's mods";
    public const string Title = "Get the server's mods";
    public const string StartButton = "Get the mods";
    public const string KeepWaitingButton = "Keep waiting";
    public const string CloseButton = "Close";

    public const string NoSteam = "Steam is not running.";
    public const string NothingMissing = "Every mod with a Workshop id is installed.";

    public static string ConsentSync(int n) =>
        $"This downloads {n} mods from the Steam Workshop. When every download is done, it copies the server's mods into your Mods folder, which also replaces the Steam copies in your other mod lists in this game. It then sets the server's mod order and mod settings, keeps a backup of each settings file it replaces, restarts the game and joins again.";

    public static string ConsentDownload(int n) =>
        $"This downloads {n} mods from the Steam Workshop. Your active mods stay as they are. The owner plans to use these mods on the server.";

    public const string AskOwnerRow = "No Workshop id. Ask the owner.";
    public const string Stalled = "Steam has shown no progress for 5 minutes.";

    public static string Failed(string names) =>
        $"Steam could not download {names}. Your active mods are as they were.";

    public const string SteamStopped = "Steam stopped. Your active mods are as they were.";
    public const string ReadyPlanned = "The mods are downloaded. Your active mods are as they were.";

    public const string RefusalLine =
        "The server has a planned mod list. Get the server's mods downloads the mods you lack.";

    public static string CleanJoinOffer(int n) =>
        $"The owner plans new mods for this server. {n} of them are not installed here. Steam can download them now in the background. Your active mods stay as they are.";

    public const string CleanJoinDownload = "Download";
    public const string CleanJoinNotNow = "Not now";

    public static string CleanJoinStarted(int n) => $"Steam downloads {n} mods of the server's planned list.";

    public const string MergedTitle = "Mods for this server";

    public static string MergedOffer(int n) =>
        $"The owner plans new mods for this server. {n} of them are not installed here. Steam can download them now in the background.\n\n" +
        "Your Steam copies of the other mods can also be frozen. Steam updates mods on its own, and an update the server does not use " +
        "yet would lock you out until the owner moves the group. Freezing copies your Steam copies into your Mods folder so they stay as " +
        "they are. Steam copies of other mod lists in this game are replaced by the frozen copies. The game restarts and joins again.\n\n" +
        "Download and freeze does both. Freeze only skips the download. Not now joins as it is.";

    public const string MergedDownloadAndFreeze = "Download and freeze";
    public const string MergedFreezeOnly = "Freeze only";
    public const string MergedNotNow = "Not now";

    public const string RowWaiting = "waiting";
    public const string RowSubscribed = "subscribed";
    public static string RowDownloading(int? percent) => percent == null ? "downloading" : $"downloading {percent}%";
    public const string RowInstalled = "installed";
    public static string RowFailed(string why) => $"failed: {why}";

    public const string RefreshFailed =
        "The mods are downloaded. Reading the game's mod list failed, so Sync with server did not start. Your active mods are as they were. Press Sync with server in the join window to try again.";

    // The reasons a friend most often sees after "failed: ". Other Steam results keep their name.
    public const string ResultGone = "the mod is no longer on the Workshop";
    public const string ResultPrivate = "the mod is private or hidden from this Steam account";
    public const string ResultOffline = "Steam could not reach its servers";
    public const string ResultDiskFull = "the disk is full";
    public const string ResultBusy = "Steam is busy. Try again in a few minutes";

    /// <summary>A plain reason for a Steam result, given by its EResult name.</summary>
    public static string SteamResult(string? resultName) => resultName switch
    {
        "k_EResultFileNotFound" or "k_EResultItemDeleted" => ResultGone,
        "k_EResultAccessDenied" or "k_EResultInsufficientPrivilege" => ResultPrivate,
        "k_EResultNoConnection" or "k_EResultTimeout" or "k_EResultServiceUnavailable" or "k_EResultNotLoggedOn" =>
            ResultOffline,
        "k_EResultDiskFull" => ResultDiskFull,
        "k_EResultBusy" or "k_EResultLimitExceeded" or "k_EResultRateLimitExceeded" => ResultBusy,
        _ => resultName ?? ""
    };
}
