using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client
{
    /// The client half of item 3. It reads every installed copy of each listed mod, and plans, makes and uses the local
    /// "frozen" copies: the mod's Steam folder copied into the game's Mods folder under the same folder name. The
    /// local copy takes the plain package id, so Steam's later updates change only the Workshop folder.
    public static class ModSyncClient
    {
        private static RemoteData cachedRemote;
        private static List<ModSyncEntry> cachedEntries;

        private static ModCopy ReadCopy(ModMetaData meta)
        {
            var files = new Dictionary<string, int>();
            foreach (var kv in JoinData.GetModFilesOf(meta))
                foreach (var file in kv.Value.Values)
                    files[file.relPath] = file.hash;

            var steam = meta.Source == ContentSource.SteamWorkshop;
            return new ModCopy(steam ? CopyKind.Steam : CopyKind.Local, meta.FolderName, files,
                !steam && ModFolderSwap.IsMadeBySync(meta.RootDir.FullName));
        }

        /// The copies change only when a sync copies a folder, so the join window's tooltip and the Sync window share
        /// one read of them (it hashes Core and the five expansions).
        public static void ForgetEntries()
        {
            cachedEntries = null;
            InstalledChanges++;
        }

        /// How often the installed copies may have changed. A window that caches what it read of them compares it.
        public static int InstalledChanges { get; private set; }

        /// One entry per mod of the server's list, with every installed copy of its package id.
        public static List<ModSyncEntry> BuildEntries(RemoteData remote)
        {
            if (cachedEntries != null && ReferenceEquals(cachedRemote, remote)) return cachedEntries;

            var installed = ModLister.AllInstalledMods.ToList();

            var serverFilesById = new Dictionary<string, Dictionary<string, int>>();
            foreach (var kv in remote.remoteFiles)
            {
                var files = serverFilesById.GetOrAddNew(kv.Key);
                foreach (var file in kv.Value.Values)
                    files[file.relPath] = file.hash;
            }

            // A server's list may name one mod many times. ModSyncPlan.Entries reads each package id once and each
            // installed copy is hashed once (final sweep L-6).
            var read = new Dictionary<ModMetaData, ModCopy>();
            var entries = ModSyncPlan.Entries(
                remote.remoteMods.Select(m => (m.packageId, m.steamId != 0)),
                id => serverFilesById.TryGetValue(id, out var files) ? files : new Dictionary<string, int>(),
                id => installed
                    .Where(m => m.PackageIdNonUnique.EqualsIgnoreCase(id) && m.RootDir.Exists)
                    .Select(m => read.TryGetValue(m, out var copy) ? copy : read[m] = ReadCopy(m))
                    .ToList());

            cachedRemote = remote;
            cachedEntries = entries;
            return entries;
        }

        private static string ModsFolder => GenFilePaths.ModsFolderPath;

        /// A folder beside the Mods folder, on the same volume. The game does not scan it, so a half-made copy there
        /// is never loaded as a mod.
        private static string StagingRoot =>
            Path.Combine(Directory.GetParent(ModsFolder.TrimEnd('/', '\\'))!.FullName, "MpModSync");

        public static void ClearLeftovers() => ModFolderSwap.ClearLeftovers(ModsFolder, StagingRoot);

        /// Finds the Steam folder of one copy on the main thread and returns the folder swap, which a worker thread
        /// runs, so a large mod does not freeze the window while it copies.
        public static Func<SwapResult> PrepareCopy(ModCopyAction action)
        {
            var source = ModLister.AllInstalledMods.FirstOrDefault(m =>
                m.Source == ContentSource.SteamWorkshop && m.FolderName == action.SourceFolder &&
                m.PackageIdNonUnique.EqualsIgnoreCase(action.PackageId));
            if (source == null)
                throw new IOException($"Steam folder {action.SourceFolder} of {action.PackageId} is not installed.");

            var from = source.RootDir.FullName;
            var target = Path.Combine(ModsFolder, action.TargetFolder);
            var staging = StagingRoot;
            var replaces = action.ReplacesLocal;
            return () => ModFolderSwap.Replace(from, target, staging, replaces);
        }

        private static string ConfigPath(string modId, string fileName, ModSyncPlan plan)
        {
            if (modId == SyncConfigs.HugsLibId && fileName == SyncConfigs.HugsLibSettingsFile)
                return Path.Combine(GenFilePaths.SaveDataFolderPath, "HugsLib", "ModSettings.xml");

            var folder = plan.Copies.FirstOrDefault(c => c.PackageId == modId)?.TargetFolder
                         ?? JoinData.GetInstalledMod(modId)?.FolderName;
            return folder == null
                ? null
                : Path.Combine(GenFilePaths.ConfigFolderPath, GenText.SanitizeFilename($"Mod_{folder}_{fileName}.xml"));
        }

        /// Writes the server's configs into this player's own config folder, after saving a copy of each file it
        /// replaces. A file that already has the server's contents is left alone. A settings file of a listed mod that
        /// the server has no entry for is set aside the same way, so the mod uses its defaults as on the server and
        /// the next join compares equal.
        public static void WriteServerConfigs(RemoteData remote, ModSyncPlan plan)
        {
            if (!remote.hasConfigs) return;

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var configs = remote.remoteModConfigs.Select(c => new ServerConfig(c.ModId, c.FileName, c.Contents));
            var toWrite = ModSyncRules.ConfigsToWrite(configs, SyncConfigs.ignoredConfigsModIds);

            var listed = remote.remoteMods.Select(m => m.packageId).ToList();
            var local = SyncConfigs.GetSyncableConfigContents(listed)
                .Where(c => c.FileName != "ERROR")
                .Select(c => (c.ModId, c.FileName));
            foreach (var (modId, fileName) in ModSyncRules.ConfigsToSetAside(listed, toWrite,
                         SyncConfigs.ignoredConfigsModIds, local))
            {
                var path = ConfigPath(modId, fileName, plan);
                if (path != null && File.Exists(path))
                    File.Move(path, $"{path}.mpbak-{stamp}");
            }

            var paths = toWrite.ToDictionary(c => c, c => ConfigPath(c.ModId, c.FileName, plan));
            var changed = ModSyncRules.ChangedConfigs(toWrite.Where(c => paths[c] != null),
                c => File.Exists(paths[c]) ? File.ReadAllText(paths[c]) : null);
            foreach (var config in changed)
            {
                var path = paths[config];
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path))
                    File.Copy(path, $"{path}.mpbak-{stamp}", true);
                File.WriteAllText(path, config.Contents);
            }
        }

        public static void Restart(RemoteData data, IConnector connector, bool applyModList, bool applyConfigs,
            ICollection<string> localCopies)
        {
            if (applyModList)
            {
                ModsConfig.data.activeMods = data.remoteMods.Select(m =>
                    ModSyncRules.ActiveId(
                        m.packageId,
                        ModsConfig.ActiveModsInLoadOrder
                            .FirstOrDefault(a => a.PackageIdNonUnique == m.packageId)?.PackageId,
                        localCopies != null && localCopies.Contains(m.packageId))
                ).ToList();

                ModsConfig.Save();
            }

            if (applyConfigs)
            {
                SyncConfigs.SaveConfigs(data.remoteModConfigs);
                SyncConfigs.MarkApplicableForChildProcess();
            }

            AutoJoinHandler.SetForChildProcess(connector);
            GenCommandLine.Restart();
        }
    }

    /// The offer after a clean join: freeze the Steam copies once.
    public static class ModSyncOffer
    {
        private static bool shown;

        /// The merged clean-join box counts as the freeze offer too, so it does not come back on a reconnect.
        public static void MarkShown() => shown = true;

        /// Once per game start, and never while the server waits in bootstrap for the world upload.
        public static bool ShouldOffer(RemoteData remote, bool inBootstrap) =>
            ModSyncPlan.ShouldOfferFreeze(remote.serverHoldsList,
                JoinData.activeModsSnapshot.Select(m => (m.PackageIdNonUnique, m.OnSteamWorkshop)),
                inBootstrap, shown);

        public static void Show(RemoteData remote, IConnector connector, Action joinAsIs)
        {
            shown = true;
            Find.WindowStack.Add(new Dialog_MessageBox(
                "Freeze your mod versions?\n\nThe server's mod list is set. Steam updates mods on its own, and an " +
                "update the server does not use yet would lock you out until the owner moves the group. Freezing " +
                "copies your Steam copies into your Mods folder so they stay as they are. Steam copies of other mod " +
                "lists in this game are replaced by the frozen copies. The game restarts and joins again.",
                "Freeze and restart",
                () => Find.WindowStack.Add(new ModSyncWindow(remote, connector, joinAsIs)),
                "Not now",
                joinAsIs,
                "Sync with server"));
        }
    }

    /// Sync with server: shows what the sync will do, copies the folders, then runs Fix and Restart's path.
    public class ModSyncWindow : Window
    {
        private readonly RemoteData remote;
        private readonly IConnector connector;
        private readonly Action onBack;
        private readonly bool autoStart;
        private ModSyncPlan plan;
        private List<string> lines;
        private bool versionDiffers;
        private int copied = -1;
        private Task<SwapResult> job;
        private string error;
        private Vector2 scroll;

        public override Vector2 InitialSize => new(560f, 480f);

        /// With autoStart the window starts the sync as it opens when the plan can start. A plan that cannot start
        /// leaves the window as the Sync with server button opens it, and the player decides.
        public ModSyncWindow(RemoteData remote, IConnector connector, Action onBack = null, bool autoStart = false)
        {
            this.remote = remote;
            this.connector = connector;
            this.onBack = onBack;
            this.autoStart = autoStart;

            closeOnAccept = false;
            closeOnCancel = false;
            absorbInputAroundWindow = true;
        }

        public override void PostOpen()
        {
            base.PostOpen();

            try
            {
                plan = ModSyncPlan.Build(ModSyncClient.BuildEntries(remote));
                versionDiffers = remote.remoteRwVersion != VersionControl.CurrentVersionString;
                lines = plan.Describe(id =>
                    remote.remoteMods.FirstOrDefault(m => m.packageId == id).name ?? id).ToList();
                if (versionDiffers)
                    lines.Insert(0, ModSyncPlan.VersionDiffersText(remote.remoteRwVersion,
                        VersionControl.CurrentVersionString));
            }
            catch (Exception e)
            {
                Log.Error($"Multiplayer: reading the installed mod copies failed: {e}");
                plan = null;
                error = "Reading your mod copies failed: " + e.Message + ". Press Back and try again.";
                return;
            }

            if (autoStart && ModSyncPlan.CanStart(plan, versionDiffers, remote.remoteMods.Count)) StartSync();
        }

        private bool Copying => copied >= 0;

        private void Fail(string text, Exception e)
        {
            Log.Error($"Multiplayer: {text}: {e}");
            error = $"{text}: {e.Message}.";
        }

        public override void WindowUpdate()
        {
            base.WindowUpdate();
            if (plan == null || !Copying || error != null) return;

            if (job != null)
            {
                if (!job.IsCompleted) return;

                var done = job;
                job = null;
                if (done.IsFaulted)
                {
                    Fail($"Copying {plan.Copies[copied].PackageId} failed", done.Exception.GetBaseException());
                    error += " The old copy of that mod is as it was.";
                    return;
                }

                if (done.Result == SwapResult.SwappedOldNotRemoved)
                    Log.Warning($"Multiplayer: {plan.Copies[copied].PackageId} is copied; its old copy stays in the " +
                                "MpModSync folder next to Mods and is removed at the next sync.");
                copied++;
                return;
            }

            if (copied >= plan.Copies.Count)
            {
                try
                {
                    ModSyncClient.WriteServerConfigs(remote, plan);
                }
                catch (Exception e)
                {
                    Fail("Writing the server's mod settings failed", e);
                    return;
                }

                var local = plan.AlreadyLocal.Concat(plan.Copies.Select(c => c.PackageId)).ToHashSet();
                ModSyncClient.Restart(remote, connector, true, false, local);
                return;
            }

            try
            {
                var run = ModSyncClient.PrepareCopy(plan.Copies[copied]);
                job = Task.Run(() => run());
            }
            catch (Exception e)
            {
                Fail($"Copying {plan.Copies[copied].PackageId} failed", e);
            }
        }

        public override void DoWindowContents(Rect inRect)
        {
            using (MpStyle.Set(GameFont.Medium))
                Widgets.Label(inRect.TopPartPixels(32f), "Sync with server");

            const float w = 150f, h = 35f;
            var y = inRect.yMax - h;
            var body = new Rect(inRect.x, inRect.y + 40f, inRect.width, inRect.height - 40f - 50f);

            if (plan == null)
            {
                Widgets.Label(body, error ?? "Reading your mod copies failed.");
                DrawBack(new Rect(inRect.center.x - w / 2, y, w, h));
                return;
            }

            var canSync = ModSyncPlan.CanStart(plan, versionDiffers, remote.remoteMods.Count) && !Copying;
            var summary = Copying
                ? $"Copying {Math.Min(copied + 1, plan.Copies.Count)} of {plan.Copies.Count}..."
                : versionDiffers
                    ? "Sync is off until the RimWorld version matches the server's."
                    : plan.NothingToCopy && plan.CanSync
                        ? "Your mod copies already match. Sync applies the server's order and settings and restarts."
                        : plan.CanSync
                            ? $"Sync copies {plan.Copies.Count} mod(s) from your Steam copies into your Mods folder, " +
                              "applies the server's order and settings, restarts the game and joins again."
                            : "Sync changes nothing yet. Fix the mods below first.";
            if (error != null) summary = error;

            var text = summary + "\n\n" + string.Join("\n", lines);
            var viewHeight = Text.CalcHeight(text, body.width - 20f) + 10f;
            Widgets.BeginScrollView(body, ref scroll, new Rect(0, 0, body.width - 16f, viewHeight));
            Widgets.Label(new Rect(0, 0, body.width - 16f, viewHeight), text);
            Widgets.EndScrollView();

            var sync = new Rect(inRect.center.x - w - 5f, y, w, h);
            if (MpUI.ButtonTextWithTip(sync, "Sync and restart", canSync ? "The game restarts and joins again." :
                    "Something below needs the owner, Steam or an update first.", !canSync))
                StartSync();

            DrawBack(new Rect(inRect.center.x + 5f, y, w, h));
        }

        /// Starts the copies. WindowUpdate then copies one folder at a time, writes the settings and restarts.
        private void StartSync()
        {
            try
            {
                ModSyncClient.ClearLeftovers();
            }
            catch (Exception e)
            {
                Log.Warning($"Multiplayer: clearing the leftovers of an earlier sync failed: {e.Message}");
            }

            ModSyncClient.ForgetEntries();
            copied = 0;
            error = null;
        }

        private void DrawBack(Rect rect)
        {
            if (Widgets.ButtonText(rect, "Back") && (!Copying || error != null))
            {
                Close();
                onBack?.Invoke();
            }
        }
    }
}
