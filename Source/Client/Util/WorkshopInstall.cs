using System.Globalization;
using Steamworks;

namespace Multiplayer.Client.Util;

/// <summary>Whether the running fork came from the Steam Workshop, and its Workshop item id.</summary>
public static class WorkshopInstall
{
    public static bool IsWorkshop => Multiplayer.modContentPack?.ModMetaData?.OnSteamWorkshop == true;

    // The game reads the id from About/PublishedFileId.txt only. A Workshop folder is named after the item id, so
    // the folder name is the fallback when that file is missing.
    public static PublishedFileId_t ItemId
    {
        get
        {
            var meta = Multiplayer.modContentPack?.ModMetaData;
            if (meta == null) return PublishedFileId_t.Invalid;

            var id = meta.GetPublishedFileId();
            if (id != PublishedFileId_t.Invalid) return id;

            return meta.OnSteamWorkshop &&
                   ulong.TryParse(meta.FolderName, NumberStyles.None, CultureInfo.InvariantCulture, out var folderId)
                ? new PublishedFileId_t(folderId)
                : PublishedFileId_t.Invalid;
        }
    }
}
