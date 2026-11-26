namespace Multiplayer.Common;

/// <summary>Player-facing texts of the Workshop release, in literal English.</summary>
public static class WorkshopTexts
{
    // A const, so the loader can show it before MultiplayerCommon loads. The ids come from ForkIds.
    public const string BothActive =
        "Two copies of Multiplayer are active: this one (" + ForkIds.PackageId + ") and " +
        ForkIds.UpstreamPackageId + ". Multiplayer stays off. Open Mods, turn " + ForkIds.UpstreamPackageId +
        " off and restart the game.";

    public const string Behind = "The server runs a newer build of the mod. Steam has not updated yours yet.";

    public const string UpdateNowButton = "Update now";

    public const string Closing = "Steam is updating the mod. Start RimWorld again in a minute and it joins the server.";

    public const string Differs = "Your build of the mod differs from the server's.";

    public const string ServerBehind = "The server has not been updated to your build yet. Try again in a few minutes.";

    public static string StillOld(string serverBuild, string localBuild) =>
        $"Steam has not finished updating the mod. This game has {localBuild} and the server runs {serverBuild}. Press Update now to close the game again and let Steam finish.";

    public static string OldCopy(string folder) =>
        $"An old copy of the Multiplayer mod is in {folder}. The Steam Workshop copy replaces it. Remove the old folder?";
}
