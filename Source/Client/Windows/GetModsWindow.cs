using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Steamworks;
using UnityEngine;
using Verse;
using Verse.Steam;

namespace Multiplayer.Client
{
    /// The Get the server's mods window. Before the click it says what the click does. The click asks Steam for each
    /// missing mod with a Workshop id, and the window then shows each mod's state until Steam is done. With the
    /// verified list it then runs Sync with server on its own; with the planned list it says the mods are ready and
    /// leaves the active mods as they are. Every player text comes from GetModsTexts.
    public class GetModsWindow : Window
    {
        private readonly RemoteData remote;
        private readonly IConnector connector;
        private readonly GetModsFlow flow;
        private readonly int withId;
        private Callback<DownloadItemResult_t> downloadResult;
        private Vector2 scroll;

        public override Vector2 InitialSize => new(560f, 480f);

        /// remote and connector are read only with syncAfter, so a window that only downloads takes them as null.
        public GetModsWindow(IReadOnlyList<GetModsItem> missing, bool syncAfter, RemoteData remote, IConnector connector)
        {
            if (missing == null) throw new ArgumentNullException(nameof(missing));
            if (syncAfter && remote == null) throw new ArgumentNullException(nameof(remote));
            if (syncAfter && connector == null) throw new ArgumentNullException(nameof(connector));

            this.remote = remote;
            this.connector = connector;

            // The server sends the names, so their markup is removed before the window or a stop text shows them.
            var items = missing.Select(i => i with { Name = (i.Name ?? i.PackageId ?? "").StripTags() }).ToList();
            flow = new GetModsFlow(items, syncAfter, new SteamWorkshopPort());
            withId = GetModsOffer.WithWorkshopId(items);

            closeOnAccept = false;
            closeOnCancel = false;
            absorbInputAroundWindow = true;
        }

        /// Subscribes to and downloads each item with a Workshop id, with no window. Steam then downloads them in the
        /// background.
        public static void RequestDownloads(IEnumerable<GetModsItem> items)
        {
            var flow = new GetModsFlow(items.ToList(), false, new SteamWorkshopPort());
            flow.Start(Time.realtimeSinceStartup);
            if (flow.Phase == GetModsPhase.Failed)
                Log.Warning($"Multiplayer: Steam was not asked for the server's mods. {flow.StopText}");
        }

        private void StartDownloads()
        {
            if (SteamManager.Initialized && downloadResult == null)
            {
                try
                {
                    downloadResult = Callback<DownloadItemResult_t>.Create(OnDownloadResult);
                }
                catch (Exception e)
                {
                    // The flow still reads each item's state, so a download that fails then shows as a stall.
                    Log.Warning($"Multiplayer: could not listen for Steam download results: {e}");
                }
            }

            flow.Start(Time.realtimeSinceStartup);
        }

        // Steam reports every download of this Steam account here. Results of other games are left out, and the flow
        // leaves out the items it does not hold.
        private void OnDownloadResult(DownloadItemResult_t result)
        {
            if (result.m_unAppID != SteamUtils.GetAppID()) return;
            var ok = result.m_eResult == EResult.k_EResultOK;
            if (!ok)
                Log.Warning($"Multiplayer: Steam reports {result.m_eResult} for Workshop item {result.m_nPublishedFileId}.");
            flow.OnSteamResult(result.m_nPublishedFileId.m_PublishedFileId, ok,
                GetModsTexts.SteamResult(result.m_eResult.ToString()));
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            flow.Update(Time.realtimeSinceStartup);
            if (flow.Phase == GetModsPhase.Done && flow.SyncAfter) OpenSync();
        }

        // The new Steam folders reach the game's mod list only after a rebuild, and the join window and the sync cache
        // their reads of the installed copies, so all of them are read again before the sync plans its copies. A
        // refresh that throws stops the flow with a text and leaves the window open; nothing syncs.
        private void OpenSync()
        {
            try
            {
                WorkshopItems.RebuildItemsList();
                ModLister.RebuildModList();
                JoinData.ClearInstalledCache();
                ModSyncClient.ForgetEntries();
                Close(false);
                Find.WindowStack.Add(new ModSyncWindow(remote, connector, null, autoStart: true));
            }
            catch (Exception e)
            {
                Log.Error($"Multiplayer: reading the mod list after the downloads failed: {e}");
                flow.RefreshFailed();
            }
        }

        public override void PostClose()
        {
            base.PostClose();
            downloadResult?.Dispose();
            downloadResult = null;
        }

        public override void DoWindowContents(Rect inRect)
        {
            using (MpStyle.Set(GameFont.Medium))
                Widgets.Label(inRect.TopPartPixels(32f), GetModsTexts.Title);

            const float w = 150f, h = 35f;
            var y = inRect.yMax - h;
            var body = new Rect(inRect.x, inRect.y + 40f, inRect.width, inRect.height - 40f - 50f);

            var text = Headline() + "\n\n" + string.Join("\n", flow.Rows.Select(RowLine));
            var viewHeight = Text.CalcHeight(text, body.width - 20f) + 10f;
            Widgets.BeginScrollView(body, ref scroll, new Rect(0, 0, body.width - 16f, viewHeight));
            Widgets.Label(new Rect(0, 0, body.width - 16f, viewHeight), text);
            Widgets.EndScrollView();

            var left = new Rect(inRect.center.x - w - 5f, y, w, h);
            var right = new Rect(inRect.center.x + 5f, y, w, h);

            if (flow.Phase == GetModsPhase.Ready)
            {
                var reason = GetModsOffer.DisabledReason(SteamManager.Initialized, withId);
                if (MpUI.ButtonTextWithTip(left, GetModsTexts.StartButton, reason, reason != null))
                    StartDownloads();
                DrawClose(right);
            }
            else if (flow.Phase == GetModsPhase.Stalled)
            {
                if (Widgets.ButtonText(left, GetModsTexts.KeepWaitingButton))
                    flow.KeepWaiting(Time.realtimeSinceStartup);
                DrawClose(right);
            }
            else
            {
                DrawClose(new Rect(inRect.center.x - w / 2, y, w, h));
            }
        }

        private void DrawClose(Rect rect)
        {
            if (Widgets.ButtonText(rect, GetModsTexts.CloseButton))
                Close();
        }

        private string Headline()
        {
            if (flow.Phase == GetModsPhase.Done && !flow.SyncAfter) return GetModsTexts.ReadyPlanned;
            if (flow.StopText != null) return flow.StopText;
            return flow.SyncAfter ? GetModsTexts.ConsentSync(withId) : GetModsTexts.ConsentDownload(withId);
        }

        // Before the click a row with a Workshop id shows the mod's name only.
        private string RowLine(GetModsRow row) =>
            flow.Phase == GetModsPhase.Ready && row.State != GetModsRowState.AskOwner
                ? row.Item.Name
                : $"{row.Item.Name}: {RowLabel(row)}";

        private static string RowLabel(GetModsRow row) => row.State switch
        {
            GetModsRowState.Waiting => GetModsTexts.RowWaiting,
            GetModsRowState.Subscribed => GetModsTexts.RowSubscribed,
            GetModsRowState.Downloading => GetModsTexts.RowDownloading(row.Percent),
            GetModsRowState.Installed => GetModsTexts.RowInstalled,
            GetModsRowState.Failed => GetModsTexts.RowFailed(row.Failure ?? ""),
            GetModsRowState.AskOwner => GetModsTexts.AskOwnerRow,
            _ => ""
        };
    }

    /// The Steam half of the get-mods flow: the Steamworks calls behind IWorkshopPort.
    internal sealed class SteamWorkshopPort : IWorkshopPort
    {
        public bool SteamRunning => SteamManager.Initialized;

        public void Subscribe(ulong workshopId)
        {
            try
            {
                SteamUGC.SubscribeItem(new PublishedFileId_t(workshopId));
            }
            catch (Exception e)
            {
                Log.Warning($"Multiplayer: could not subscribe to Workshop item {workshopId}: {e}");
            }
        }

        public void Download(ulong workshopId)
        {
            try
            {
                if (!SteamUGC.DownloadItem(new PublishedFileId_t(workshopId), true))
                    Log.Warning($"Multiplayer: Steam did not start the download of Workshop item {workshopId}.");
            }
            catch (Exception e)
            {
                Log.Warning($"Multiplayer: could not ask Steam to download Workshop item {workshopId}: {e}");
            }
        }

        // The window reads each item every frame, so a read that throws warns once per item.
        private readonly HashSet<ulong> warned = new();

        // A read that throws gives 0, which the flow counts as busy.
        public uint ItemState(ulong workshopId)
        {
            try
            {
                return SteamUGC.GetItemState(new PublishedFileId_t(workshopId));
            }
            catch (Exception e)
            {
                if (warned.Add(workshopId)) Log.Warning($"Multiplayer: could not read the state of Workshop item {workshopId} from Steam: {e}");
                return 0;
            }
        }

        public int? Percent(ulong workshopId)
        {
            try
            {
                if (!SteamUGC.GetItemDownloadInfo(new PublishedFileId_t(workshopId), out var done, out var total) ||
                    total == 0)
                    return null;
                return (int)Math.Min(100, done * 100.0 / total);
            }
            catch (Exception e)
            {
                if (warned.Add(workshopId)) Log.Warning($"Multiplayer: could not read the download progress of Workshop item {workshopId} from Steam: {e}");
                return null;
            }
        }
    }
}
