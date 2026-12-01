using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{
    /// Q4: lists the folders Sync with server made in the Mods folder and moves them out. The rules and every file
    /// operation are in FrozenCopies (Common); this window reads the game's mod list and draws. Nothing is deleted.
    public class FrozenCopiesWindow : Window
    {
        private const float RowHeight = 28f;

        private List<FrozenCopy> copies = new();
        private string status = "";
        private Vector2 scroll;

        public override Vector2 InitialSize => new(640f, 520f);

        public FrozenCopiesWindow()
        {
            doCloseX = true;
            closeOnAccept = false;
            absorbInputAroundWindow = true;
        }

        private static string ModsFolder => GenFilePaths.ModsFolderPath;
        private static string Staging => FrozenCopies.StagingRootOf(ModsFolder);

        public override void PostOpen()
        {
            base.PostOpen();
            Reload();
        }

        private void Reload()
        {
            try
            {
                var installed = ModLister.AllInstalledMods.ToList();
                var inModsFolder = installed.Where(m => m.Source == ContentSource.ModsFolder).ToList();
                copies = FrozenCopies.MarkedFolders(ModsFolder).Select(folder =>
                {
                    var meta = inModsFolder.FirstOrDefault(m => m.FolderName == folder);
                    var id = meta?.PackageIdNonUnique ?? "";
                    var modActive = id != "" && installed.Any(o => o != meta && o.Active &&
                                                                    o.PackageIdNonUnique.EqualsIgnoreCase(id));
                    return new FrozenCopy(folder, meta?.Name ?? folder, id, meta?.Active ?? false, modActive);
                }).ToList();
            }
            catch (Exception e)
            {
                Log.Error($"Multiplayer: reading the frozen mod copies failed: {e}");
                copies = new List<FrozenCopy>();
                status = FrozenCopiesTexts.ReadFailed;
            }
        }

        private void Remove(FrozenRemoval scope)
        {
            // The list is read again at the click, so a mod made active since the list was drawn is still safe.
            Reload();
            var picked = FrozenCopies.Select(copies, scope);
            if (picked.Count == 0)
            {
                status = FrozenCopiesTexts.NothingToRemove;
                return;
            }

            if (scope == FrozenRemoval.All)
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    FrozenCopiesTexts.ConfirmRemoveAll(picked.Count), () => DoRemove(scope)));
            else
                DoRemove(scope);
        }

        private void DoRemove(FrozenRemoval scope)
        {
            // Read again after the confirmation: the choice and the active list are those of this moment.
            Reload();
            var picked = FrozenCopies.Select(copies, scope);
            var active = ModsConfig.ActiveModsInLoadOrder.Select(m => m.RootDir.FullName).ToList();
            FrozenRemovalResult result;
            try
            {
                result = FrozenCopies.MoveToRemoved(ModsFolder, Staging, picked.Select(c => c.Folder), active, DateTime.Now);
            }
            catch (Exception e)
            {
                Log.Error($"Multiplayer: moving the frozen mod copies failed: {e}");
                Reload();
                status = FrozenCopiesTexts.MoveFailed(e.GetType().Name);
                return;
            }

            status = FrozenCopiesTexts.Moved(result.Moved.Count, result.Failed.Count, result.Destination);
            try
            {
                ModLister.RebuildModList();
            }
            catch (Exception e)
            {
                Log.Warning($"Multiplayer: reading the mod list after removing frozen copies failed: {e.Message}");
            }

            Reload();
        }

        public override void DoWindowContents(Rect inRect)
        {
            var y = inRect.y;
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width - 30f, 32f), FrozenCopiesTexts.WindowTitle);
            y += 34f;

            Text.Font = GameFont.Small;
            var introHeight = Text.CalcHeight(FrozenCopiesTexts.Intro, inRect.width);
            Widgets.Label(new Rect(inRect.x, y, inRect.width, introHeight), FrozenCopiesTexts.Intro);
            y += introHeight + 6f;

            const float buttonsHeight = 34f;
            const float statusHeight = 44f;
            var listRect = new Rect(inRect.x, y, inRect.width, inRect.yMax - y - buttonsHeight - statusHeight - 8f);
            Widgets.DrawMenuSection(listRect);
            var inner = listRect.ContractedBy(4f);

            if (copies.Count == 0)
            {
                Widgets.Label(inner, FrozenCopiesTexts.None);
            }
            else
            {
                var view = new Rect(0f, 0f, inner.width - 16f, copies.Count * RowHeight);
                Widgets.BeginScrollView(inner, ref scroll, view);
                for (var i = 0; i < copies.Count; i++)
                {
                    var copy = copies[i];
                    var row = new Rect(0f, i * RowHeight, view.width, RowHeight);
                    if (i % 2 == 1) Widgets.DrawLightHighlight(row);
                    var third = view.width / 3f;
                    Widgets.Label(new Rect(row.x, row.y, third - 4f, RowHeight), copy.Name.Truncate(third - 4f));
                    Widgets.Label(new Rect(row.x + third, row.y, third - 4f, RowHeight), copy.Folder.Truncate(third - 4f));
                    Widgets.Label(new Rect(row.x + 2 * third, row.y, third, RowHeight), FrozenCopies.StateOf(copy));
                }

                Widgets.EndScrollView();
            }

            var statusRect = new Rect(inRect.x, listRect.yMax + 4f, inRect.width, statusHeight);
            Widgets.Label(statusRect, status);

            var buttons = new Rect(inRect.x, inRect.yMax - buttonsHeight, inRect.width, buttonsHeight);
            var w = (buttons.width - 20f) / 3f;
            if (MpUI.ButtonTextWithTip(new Rect(buttons.x, buttons.y, w, buttonsHeight),
                    FrozenCopiesTexts.RemoveUnusedButton, FrozenCopiesTexts.RemoveUnusedTip, copies.Count == 0))
                Remove(FrozenRemoval.Unused);
            if (MpUI.ButtonTextWithTip(new Rect(buttons.x + w + 10f, buttons.y, w, buttonsHeight),
                    FrozenCopiesTexts.RemoveAllButton, FrozenCopiesTexts.RemoveAllTip, copies.Count == 0))
                Remove(FrozenRemoval.All);
            if (Widgets.ButtonText(new Rect(buttons.x + 2 * (w + 10f), buttons.y, w, buttonsHeight),
                    FrozenCopiesTexts.CloseButton))
                Close();
        }
    }
}
