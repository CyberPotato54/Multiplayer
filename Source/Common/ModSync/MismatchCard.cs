using System.Collections.Generic;

namespace Multiplayer.Common;

/// <summary>Which button a card step carries. None for a step the player does by hand.</summary>
public enum MismatchButton : byte
{
    None, Update, Get, Subscribe, Sync, Fix
}

/// <summary>
/// What the mod mismatch window already knows. MissingWithId counts the mods the Get the server's mods button would
/// download in GetMode (the count the window's own button uses). SubscribeCount counts the missing mods the Subscribe
/// button of an unverified list can subscribe to.
/// </summary>
public readonly record struct MismatchFacts(bool BuildDiffers, bool UpdateNowOffered, int MissingWithId,
    GetModsMode GetMode, bool SteamRunning, bool ListDiffers, bool ServerHoldsList, bool FilesDiffer, bool ConfigsDiffer,
    int SubscribeCount = 0);

/// <summary>One line of the card. A step with a button is drawn off, with DisabledReason as its tip, when Enabled is false.</summary>
public readonly record struct MismatchStep(string Text, MismatchButton Button, bool Enabled, string? DisabledReason);

/// <summary>
/// The steps of the plain-language card, in order: update the mod, get mods, sync, fix files, restart. A step with a
/// button is on exactly when the matching button of the window is on, and its reason is that button's own reason.
/// </summary>
public static class MismatchCard
{
    // The enable rules of the buttons. The bottom row of the window, the mod list tab and the card all call these, so
    // the card cannot offer a button the real one refuses. Update now and Fix and restart have no condition: they are
    // on whenever they are shown.

    /// <summary>Why Sync with server is off, or null when it is on: only a server that holds the list can be synced to.</summary>
    public static string? SyncDisabledReason(bool serverHoldsList) => serverHoldsList ? null : ModSyncGate.SyncOffText;

    /// <summary>Why Get the server's mods is off, or null when it is on.</summary>
    public static string? GetDisabledReason(bool steamRunning, int missingWithId) =>
        GetModsOffer.DisabledReason(steamRunning, missingWithId);

    /// <summary>Whether the Subscribe button is on: Steam runs and at least one listed mod is not installed.</summary>
    public static bool SubscribeEnabled(bool steamRunning, int notInstalled) => steamRunning && notInstalled > 0;

    public static List<MismatchStep> Steps(MismatchFacts f)
    {
        var steps = new List<MismatchStep>();

        if (f.UpdateNowOffered)
            steps.Add(new MismatchStep(MismatchTexts.StepUpdate, MismatchButton.Update, true, null));
        else if (f.BuildDiffers)
            steps.Add(new MismatchStep(MismatchTexts.StepUpdate, MismatchButton.None, true, null));

        if ((f.GetMode == GetModsMode.DownloadThenSync || f.GetMode == GetModsMode.DownloadOnly) && f.MissingWithId > 0)
        {
            var reason = GetDisabledReason(f.SteamRunning, f.MissingWithId);
            steps.Add(new MismatchStep(MismatchTexts.StepGet(f.MissingWithId), MismatchButton.Get, reason == null, reason));
        }
        else if (f.GetMode == GetModsMode.TodaysSubscribe && f.SubscribeCount > 0)
        {
            var on = SubscribeEnabled(f.SteamRunning, f.SubscribeCount);
            steps.Add(new MismatchStep(MismatchTexts.StepSubscribe(f.SubscribeCount), MismatchButton.Subscribe, on,
                on ? null : GetModsTexts.NoSteam));
        }

        if (f.ListDiffers)
        {
            var reason = SyncDisabledReason(f.ServerHoldsList);
            steps.Add(new MismatchStep(MismatchTexts.StepSync, MismatchButton.Sync, reason == null, reason));
        }

        if (f.FilesDiffer || f.ConfigsDiffer)
            steps.Add(new MismatchStep(MismatchTexts.StepFix, MismatchButton.Fix, true, null));

        if (steps.Count > 0)
            steps.Add(new MismatchStep(MismatchTexts.StepRestart, MismatchButton.None, true, null));

        return steps;
    }

    /// <summary>True when nothing applies: the builds, the mod list, the files and the configs all match.</summary>
    public static bool NothingNeeded(MismatchFacts f) => Steps(f).Count == 0;
}
