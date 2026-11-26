using System;
using System.Collections.Generic;
using System.IO;
using Multiplayer.Common;
using Steamworks;
using Verse;
using Verse.Steam;

namespace Multiplayer.Client.Util;

/// <summary>
/// The "Update now" button of a Workshop install. The game holds the mod's assemblies locked while it runs, so the
/// button asks Steam for the item, writes the one-shot pending join file and closes the game.
/// </summary>
public static class UpdateNow
{
    // Cleaned server builds that Steam cannot deliver, found at this session's start. The join windows offer no
    // Update now for them.
    public static readonly HashSet<string> SteamLacks = new();

    // connect may be null. The game then closes without a pending join.
    public static Action ActionFor(string connect, string serverBuild) => () => Start(connect, serverBuild);

    // connect may be null. The server build comes from the server, so it is cleaned here for every caller.
    public static void Start(string connect, string serverBuild)
    {
        serverBuild = BuildCheck.Clean(serverBuild);
        try
        {
            var item = WorkshopInstall.ItemId;
            if (SteamManager.Initialized && item != PublishedFileId_t.Invalid)
            {
                var asked = SteamUGC.DownloadItem(item, true);
                Log.Message($"Multiplayer: asked Steam to download Workshop item {item}: {asked}");
            }
            else
            {
                Log.Warning("Multiplayer: Steam is not running or the Workshop item id is unknown. " +
                            "Steam was not asked to update the mod.");
            }
        }
        catch (Exception e)
        {
            Log.Warning($"Multiplayer: could not ask Steam to update the mod: {e}");
        }

        if (!string.IsNullOrEmpty(connect))
        {
            try
            {
                WorkshopUpdate.WritePending(MpUtil.RwDataFile(WorkshopUpdate.PendingFileName),
                    new PendingJoin(connect, serverBuild, MpVersion.Version, DateTime.UtcNow));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Warning($"Multiplayer: could not write the pending join file: {e.Message}");
            }
        }

        Find.WindowStack.Add(new Dialog_MessageBox(WorkshopTexts.Closing, "OK".Translate(), Root.Shutdown));
    }

    // True only when Steam reports the mod's item installed with no update needed, pending or running. Steam not
    // running, an unknown item id or any exception counts as unknown and gives false.
    public static bool SteamIdle()
    {
        try
        {
            var item = WorkshopInstall.ItemId;
            return SteamManager.Initialized && item != PublishedFileId_t.Invalid &&
                   WorkshopUpdate.ItemIdle(SteamUGC.GetItemState(item));
        }
        catch (Exception e)
        {
            Log.Warning($"Multiplayer: could not read the Workshop item state from Steam: {e}");
            return false;
        }
    }
}
