using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Multiplayer.Client.Comp;
using Multiplayer.Client.Saving;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Profile;

namespace Multiplayer.Client;

public partial class BootstrapConfiguratorWindow
{
    private const string BootstrapSaveName = "MpBootstrapSave";
    private const float PostMapEnterSaveDelaySeconds = 1.5f;
    private const float PostMapEnterWindowDelaySeconds = 0.1f;

    private bool hideWindowDuringMapGen;
    private bool autoAdvanceArmed;
    private bool bootstrapSaveQueued;
    private bool awaitingControllablePawns;
    private bool saveReady;
    private bool isUploadingSave;
    private bool saveUploadAutoStarted;
    private bool closeBootstrapModeOnDisconnect;
    private string savedReplayPath;
    private string saveUploadStatus;
    private float saveUploadProgress;
    private float postMapEnterSaveDelayRemaining;
    private float postMapEnterWindowDelayRemaining;

    // Starting the world from a single-player save (F5): the picker, the state of the load and the colonist wait.
    private const float NoColonistSeconds = 30f;
    private bool savePickerOpen;
    private bool usingExistingSave;
    private float noColonistWaitSeconds;
    private SaveFileReader saveReader;
    private Vector2 savePickerScroll;

    private float GetGenerateMapStepHeight()
    {
        var contentHeight = Text.CalcHeight(statusText ?? string.Empty, 500f) + 14f;

        if (ShouldShowGenerateMapControls())
            contentHeight += WorldRulesHeight(484f) + 10f + 110f + (savePickerOpen ? SavePickerHeight(484f) + 10f : 0f);

        if (!string.IsNullOrEmpty(saveUploadStatus))
            contentHeight += Text.CalcHeight(saveUploadStatus, 500f) + 8f;

        if (autoAdvanceArmed || isUploadingSave)
            contentHeight += 24f;

        contentHeight += 55f;
        return contentHeight;
    }

    private void DrawGenerateMap(Rect entry, Rect inRect)
    {
        var statusHeight = Text.CalcHeight(statusText ?? string.Empty, entry.width);
        Widgets.Label(entry.Height(statusHeight), statusText ?? string.Empty);
        entry = entry.Down(statusHeight + 10f);

        if (ShouldShowGenerateMapControls())
        {
            var rulesHeight = WorldRulesHeight(entry.width - 16f);
            DrawWorldRules(entry.Height(rulesHeight));
            entry = entry.Down(rulesHeight + 10f);

            DrawFactionOwnershipNotice(entry.Height(100f));
            entry = entry.Down(110f);

            if (savePickerOpen)
            {
                var pickerHeight = SavePickerHeight(entry.width);
                DrawSavePicker(entry.Height(pickerHeight));
                entry = entry.Down(pickerHeight + 10f);
            }
        }

        if (!string.IsNullOrEmpty(saveUploadStatus))
        {
            var saveStatusHeight = Text.CalcHeight(saveUploadStatus, entry.width);
            Widgets.Label(entry.Height(saveStatusHeight), saveUploadStatus);
            entry = entry.Down(saveStatusHeight + 4f);
        }

        if (autoAdvanceArmed || isUploadingSave)
        {
            var barRect = entry.Height(18f);
            Widgets.FillableBar(barRect, isUploadingSave ? saveUploadProgress : 0.1f);
            entry = entry.Down(24f);
        }

        if (ShouldAutoUploadSave())
        {
            saveUploadAutoStarted = true;
            StartUploadSaveZip();
        }

        if (ShouldShowGenerateMapButton())
        {
            var half = inRect.width / 2f;
            if (Widgets.ButtonText(new Rect(half - 245f, inRect.height - 45f, 240f, 40f), BootstrapTexts.CreateButton))
            {
                saveUploadAutoStarted = false;
                StartVanillaNewColonyFlow();
            }

            if (Widgets.ButtonText(new Rect(half + 5f, inRect.height - 45f, 240f, 40f), BootstrapTexts.UseExistingSave))
            {
                savePickerOpen = !savePickerOpen;
                if (savePickerOpen && saveReader == null)
                {
                    saveReader = new SaveFileReader();
                    saveReader.StartReading();
                }
            }
        }
    }

    private const float SavePickerListHeight = 120f;

    private float SavePickerHeight(float textWidth)
    {
        Text.Font = GameFont.Tiny;
        var height = Text.CalcHeight(BootstrapTexts.ExistingSaveNote, textWidth - 16f) + SavePickerListHeight + 24f;
        Text.Font = GameFont.Small;
        return height;
    }

    // The single-player saves, newest first: name, date, game version and a red mark when the save's mods differ from the
    // active ones. Pressing a row's button loads the save and takes it through the same waiting steps as a new colony.
    private void DrawSavePicker(Rect rect)
    {
        Widgets.DrawBoxSolid(rect, new Color(0.12f, 0.18f, 0.26f, 0.6f));
        var inner = rect.ContractedBy(8f);

        Text.Font = GameFont.Tiny;
        var noteHeight = Text.CalcHeight(BootstrapTexts.ExistingSaveNote, inner.width);
        Widgets.Label(inner.Height(noteHeight), BootstrapTexts.ExistingSaveNote);
        Text.Font = GameFont.Small;

        var list = new Rect(inner.x, inner.y + noteHeight + 6f, inner.width, SavePickerListHeight);
        var saves = saveReader?.SpSaves ?? new System.Collections.Generic.List<FileInfo>();
        var viewRect = new Rect(0f, 0f, list.width - 16f, saves.Count * 30f);
        var active = LoadedModManager.RunningModsListForReading.Select(m => m.PackageId).ToList();

        Widgets.BeginScrollView(list, ref savePickerScroll, viewRect);
        var y = 0f;
        foreach (var file in saves)
        {
            var row = new Rect(0f, y, viewRect.width, 28f);
            y += 30f;
            var data = saveReader.GetData(file);
            Widgets.Label(new Rect(row.x, row.y + 4f, 190f, 24f), Path.GetFileNameWithoutExtension(file.Name).Truncate(185f));
            Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(row.x + 190f, row.y + 2f, 110f, 14f), file.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
            if (data != null)
            {
                GUI.color = data.VersionColor;
                Widgets.Label(new Rect(row.x + 190f, row.y + 14f, 110f, 14f), (data.rwVersion ?? "???").Truncate(105f));
                GUI.color = Color.white;
                if (SaveChoice.ModsDiffer(data.modIds, active))
                {
                    var mark = new Rect(row.x + 300f, row.y + 4f, 16f, 24f);
                    GUI.color = Color.red;
                    Widgets.Label(mark, "!");
                    GUI.color = Color.white;
                    TooltipHandler.TipRegion(mark, BootstrapTexts.ModsDifferNote);
                }
            }
            Text.Font = GameFont.Small;

            if (data != null && Widgets.ButtonText(new Rect(row.xMax - 110f, row.y, 110f, 26f), BootstrapTexts.UseThisSave))
            {
                StartExistingSaveFlow(data);
                break;
            }
        }
        Widgets.EndScrollView();
    }

    // What the box above the create button says: the rules the world will get, or why no world can be created.
    private string WorldRulesText() =>
        serverRules is { } rules ? BootstrapTexts.RulesBlock(rules) : BootstrapTexts.NoRules;

    private float WorldRulesHeight(float textWidth) => Text.CalcHeight(WorldRulesText(), textWidth) + 16f;

    private void DrawWorldRules(Rect rulesRect)
    {
        Widgets.DrawBoxSolid(rulesRect, new Color(0.12f, 0.18f, 0.26f, 0.6f));
        Widgets.Label(rulesRect.ContractedBy(8f), WorldRulesText());
    }

    // The server did not take the uploaded save and stays as it was. The window goes back to its create button with
    // the server's reason above it, and the refused save is not uploaded again. canCreateAgain: the server still waits
    // for a world, so the button shows.
    private void OnSaveRefused(string reason, bool canCreateAgain)
    {
        closeBootstrapModeOnDisconnect = false;
        isUploadingSave = false;
        saveUploadAutoStarted = false;
        saveUploadProgress = 0f;
        saveReady = false;
        savedReplayPath = null;
        saveGenerationStarted = false;
        bootstrapSaveQueued = false;
        usingExistingSave = false;
        pendingUploadState = null;
        saveUploadStatus = BootstrapTexts.Refused(reason, canCreateAgain);
    }

    private void DrawFactionOwnershipNotice(Rect noticeRect)
    {
        GUI.color = new Color(1f, 0.85f, 0.5f);
        Widgets.DrawBoxSolid(noticeRect, new Color(0.3f, 0.25f, 0.1f, 0.5f));
        GUI.color = Color.white;

        var noticeTextRect = noticeRect.ContractedBy(8f);
        Text.Font = GameFont.Tiny;
        GUI.color = new Color(1f, 0.9f, 0.6f);
        Widgets.Label(noticeTextRect,
            "IMPORTANT: The user who generates this map will own the main faction (colony).\n" +
            "Make sure this user's username is listed as the host when the final server starts.");
        GUI.color = Color.white;
        Text.Font = GameFont.Small;
    }

    // The create button needs the server's world rules: without them the world would take this game's own settings.
    private bool ShouldShowGenerateMapButton() => ShouldShowGenerateMapControls() && serverRules != null;

    private bool ShouldShowGenerateMapControls() =>
        saveUploadRequestedByServer && !saveGenerationStarted && !autoAdvanceArmed && !AwaitingBootstrapMapInit && !saveReady && !isUploadingSave;

    private bool ShouldAutoUploadSave() =>
        saveReady && !isUploadingSave && !saveUploadAutoStarted && connection.State == ConnectionStateEnum.ClientBootstrap;

    private void StartVanillaNewColonyFlow()
    {
        if (serverRules == null)
            return;

        if (Multiplayer.session != null)
        {
            Multiplayer.session.Stop();
            Multiplayer.session = null;
        }

        Current.Game ??= new Game();
        Current.Game.InitData ??= new GameInitData { startedFromEntry = true };

        if (Current.Game.components.All(component => component is not BootstrapCoordinator))
            Current.Game.components.Add(new BootstrapCoordinator(Current.Game));

        retainInstanceOnClose = true;
        hideWindowDuringMapGen = true;
        saveGenerationStarted = true;
        saveUploadRequestedByServer = false;
        saveReady = false;
        savedReplayPath = null;
        autoAdvanceArmed = true;
        AwaitingBootstrapMapInit = true;
        usingExistingSave = false;
        postMapEnterWindowDelayRemaining = 0f;
        saveUploadStatus = "Generating map...";
        Find.WindowStack.TryRemove(this);

        var scenarioPage = new Page_SelectScenario();
        Find.WindowStack.Add(PageUtility.StitchedPages([scenarioPage]));
    }

    // The world of the server will be a single-player save. The game loads it as the Host window does for a hosted
    // save, and the same steps follow as for a new colony: map initialized, a colonist spawned, the hosted session, the
    // save and the upload. The server and the upload check do not change.
    private void StartExistingSaveFlow(SaveFile saveFile)
    {
        if (serverRules == null)
            return;

        if (Multiplayer.session != null)
        {
            Multiplayer.session.Stop();
            Multiplayer.session = null;
        }

        var saveName = saveFile.displayName;
        retainInstanceOnClose = true;
        hideWindowDuringMapGen = true;
        saveGenerationStarted = true;
        saveUploadRequestedByServer = false;
        saveReady = false;
        savedReplayPath = null;
        autoAdvanceArmed = true;
        AwaitingBootstrapMapInit = true;
        usingExistingSave = true;
        savePickerOpen = false;
        noColonistWaitSeconds = 0f;
        postMapEnterWindowDelayRemaining = 0f;
        saveUploadStatus = BootstrapTexts.LoadingSave;
        Find.WindowStack.TryRemove(this);

        ReloadDisposal.QueueDisposeCurrentGame(nameof(StartExistingSaveFlow));
        LongEventHandler.QueueLongEvent(() =>
        {
            MemoryUtility.ClearAllMapsAndWorld();
            Current.Game = new Game
            {
                InitData = new GameInitData
                {
                    gameToLoad = saveName
                }
            };

            // The coordinator is added after the load, so the loader does not replace the game's component list.
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                var game = Current.Game;
                if (game != null && game.components.All(component => component is not BootstrapCoordinator))
                    game.components.Add(new BootstrapCoordinator(game));
            });
        }, "Play", "LoadingLongEvent", true, null);
    }

    private void TryArmAwaitingBootstrapMapInit()
    {
        if (AwaitingBootstrapMapInit)
            return;

        if (Multiplayer.Client != null || bootstrapSaveQueued || saveReady || isUploadingSave || saveUploadAutoStarted || awaitingControllablePawns || postMapEnterSaveDelayRemaining > 0f)
            return;

        if (Current.ProgramState != ProgramState.Playing || Find.Maps == null || Find.Maps.Count == 0)
            return;

        AwaitingBootstrapMapInit = true;
        autoAdvanceArmed = false;
        saveUploadStatus = "Entered map. Waiting for initialization to complete...";
    }

    internal void TryArmAwaitingBootstrapMapInit_FromRootPlay() => TryArmAwaitingBootstrapMapInit();

    internal void TryArmAwaitingBootstrapMapInit_FromRootPlayUpdate()
    {
        TryArmAwaitingBootstrapMapInit();
        TickPostMapEnterSaveDelayAndMaybeSave();
    }

    internal void BootstrapCoordinatorTick() => TickPostMapEnterSaveDelayAndMaybeSave();

    public void OnBootstrapMapInitialized()
    {
        if (!AwaitingBootstrapMapInit)
            return;

        hideWindowDuringMapGen = false;
        retainInstanceOnClose = false;
        AwaitingBootstrapMapInit = false;
        postMapEnterSaveDelayRemaining = PostMapEnterSaveDelaySeconds;
        postMapEnterWindowDelayRemaining = PostMapEnterWindowDelaySeconds;
        awaitingControllablePawns = true;
        bootstrapSaveQueued = false;
        saveUploadStatus = "Map initialized. Waiting for controllable colonists to spawn...";
    }

    private void TryShowBootstrapWindow()
    {
        if (Find.WindowStack == null)
            return;

        if (Find.WindowStack.WindowOfType<BootstrapConfiguratorWindow>() != null)
            return;

        if (Find.WindowStack.Windows.Any(window => window is Dialog_MessageBox or Dialog_NodeTree))
            return;

        Find.WindowStack.Add(this);
    }

    private void TickPostMapEnterSaveDelayAndMaybeSave()
    {
        if (hideWindowDuringMapGen || bootstrapSaveQueued || saveReady || isUploadingSave)
            return;

        if (postMapEnterWindowDelayRemaining > 0f || postMapEnterSaveDelayRemaining > 0f || awaitingControllablePawns)
        {
            postMapEnterWindowDelayRemaining -= Time.deltaTime;
            if (postMapEnterWindowDelayRemaining <= 0f)
                TryShowBootstrapWindow();
        }

        if (postMapEnterSaveDelayRemaining <= 0f && !awaitingControllablePawns)
            return;

        postMapEnterSaveDelayRemaining -= Time.deltaTime;
        if (postMapEnterSaveDelayRemaining > 0f)
            return;

        if (!WaitForControllableColonists())
        {
            TryShowBootstrapWindow();
            return;
        }

        postMapEnterSaveDelayRemaining = 0f;
        bootstrapSaveQueued = true;
        saveUploadStatus = "Map initialized. Starting hosted MP session...";

        LongEventHandler.QueueLongEvent(StartHostedBootstrapSaveCreation, "Starting host", false, null);
    }

    private bool WaitForControllableColonists()
    {
        if (!awaitingControllablePawns)
            return true;

        if (Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null)
        {
            var anyColonist = Find.CurrentMap.mapPawns?.FreeColonistsSpawned != null &&
                              Find.CurrentMap.mapPawns.FreeColonistsSpawned.Count > 0;

            if (anyColonist)
            {
                awaitingControllablePawns = false;
                Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            }
        }

        if (!awaitingControllablePawns)
            return true;

        if (usingExistingSave)
            noColonistWaitSeconds += Time.deltaTime;

        saveUploadStatus = usingExistingSave && noColonistWaitSeconds >= NoColonistSeconds
            ? BootstrapTexts.NoColonist
            : "Waiting for controllable colonists to spawn...";
        return false;
    }

    private void StartHostedBootstrapSaveCreation()
    {
        try
        {
            if (serverRules is not { } rules)
            {
                OnMainThread.Enqueue(() =>
                {
                    saveUploadStatus = BootstrapTexts.NoRules;
                    bootstrapSaveQueued = false;
                });
                return;
            }

            var hostSettings = new ServerSettings
            {
                gameName = settings.gameName,
                maxPlayers = 2,
                direct = false,
                lan = false,
                steam = false,
                arbiter = false,
                debugMode = settings.debugMode,
                desyncTraces = settings.desyncTraces,
                syncConfigs = settings.syncConfigs,
                autoJoinPoint = settings.autoJoinPoint,
                devModeScope = settings.devModeScope,
                pauseOnLetter = settings.pauseOnLetter,
                pauseOnJoin = settings.pauseOnJoin,
                pauseOnDesync = settings.pauseOnDesync
            };

            // Async time, multifaction and time control come from the server's settings. This game's remembered Host
            // window choices do not reach the world.
            rules.ApplyTo(hostSettings);

            if (!HostWindow.HostProgrammatically(hostSettings))
            {
                OnMainThread.Enqueue(() =>
                {
                    saveUploadStatus = "Failed to host MP session.";
                    bootstrapSaveQueued = false;
                });
                return;
            }

            OnMainThread.Enqueue(() =>
            {
                saveUploadStatus = "Hosted. Saving replay...";
                LongEventHandler.QueueLongEvent(CreateBootstrapReplaySave, "Saving", false, null);
            });
        }
        catch (Exception exception)
        {
            OnMainThread.Enqueue(() =>
            {
                saveUploadStatus = $"Host failed: {exception.GetType().Name}: {exception.Message}";
                Log.Error($"Bootstrap host exception: {exception}");
                bootstrapSaveQueued = false;
            });
        }
    }

    private void CreateBootstrapReplaySave()
    {
        try
        {
            if (!Autosaving.SaveGameToFile_Overwrite(BootstrapSaveName, currentReplay: false))
            {
                OnMainThread.Enqueue(() =>
                {
                    saveUploadStatus = "Save failed, see log for details.";
                    bootstrapSaveQueued = false;
                });
                return;
            }

            var path = Path.Combine(Multiplayer.ReplaysDir, $"{BootstrapSaveName}.zip");
            OnMainThread.Enqueue(() => FinalizeBootstrapSave(path));
        }
        catch (Exception exception)
        {
            OnMainThread.Enqueue(() =>
            {
                saveUploadStatus = $"Save failed: {exception.GetType().Name}: {exception.Message}";
                Log.Error($"Bootstrap save failed: {exception}");
                bootstrapSaveQueued = false;
            });
        }
    }

    private void FinalizeBootstrapSave(string path)
    {
        savedReplayPath = path;
        saveReady = File.Exists(savedReplayPath);

        if (!saveReady)
        {
            saveUploadStatus = $"Save finished but file not found: {path}";
            Log.Error($"Bootstrap save finished but file was missing: {path}");
            bootstrapSaveQueued = false;
            return;
        }

        pendingUploadState = new PendingUploadState
        {
            Settings = MpUtil.ShallowCopy(settings, new ServerSettings()),
            SavePath = savedReplayPath,
            StatusText = statusText ?? string.Empty
        };

        saveUploadStatus = "Save created. Returning to entry...";
        LongEventHandler.ExecuteWhenFinished(ReturnToEntryAndReconnect);
    }

    private void ReturnToEntryAndReconnect()
    {
        try
        {
            Log.Message("Bootstrap: returning to entry for save upload reconnect");
            Rejoiner.ReturnToEntry(ReconnectAfterReturningToEntry);
        }
        catch (Exception exception)
        {
            saveUploadStatus = $"Return to entry failed: {exception.GetType().Name}: {exception.Message}";
            bootstrapSaveQueued = false;
            Log.Error($"Bootstrap return to entry failed: {exception}");
        }
    }

    private void ReconnectAfterReturningToEntry()
    {
        if (Current.ProgramState != ProgramState.Entry || Current.Game != null)
        {
            saveUploadStatus = "Waiting to finish returning to entry...";
            LongEventHandler.ExecuteWhenFinished(ReconnectAfterReturningToEntry);
            return;
        }

        Multiplayer.StopMultiplayer();

        saveUploadStatus = "Reconnecting to upload save...";

        if (reconnectConnector == null)
        {
            saveUploadStatus = "No connector available to reconnect to the bootstrap server.";
            return;
        }

        ClientUtil.TryConnectWithWindow(reconnectConnector, false);
    }

    private void StartUploadSaveZip()
    {
        if (string.IsNullOrWhiteSpace(savedReplayPath) || !File.Exists(savedReplayPath))
        {
            saveUploadStatus = "Can't upload: autosave file not found.";
            return;
        }

        isUploadingSave = true;
        saveUploadProgress = 0f;
        saveUploadStatus = "Uploading save.zip...";

        byte[] saveData;
        byte[] hash;
        try
        {
            saveData = File.ReadAllBytes(savedReplayPath);
            using var hasher = SHA256.Create();
            hash = hasher.ComputeHash(saveData);
        }
        catch (Exception exception)
        {
            isUploadingSave = false;
            saveUploadStatus = $"Failed to read autosave: {exception.GetType().Name}: {exception.Message}";
            return;
        }

        new Thread(() =>
        {
            try
            {
                closeBootstrapModeOnDisconnect = true;
                connection.SendFragmented(new ClientBootstrapSaveDataPacket(saveData, hash).Serialize());

                OnMainThread.Enqueue(() =>
                {
                    // A refusal that already arrived stays on the window.
                    if (!isUploadingSave)
                        return;

                    saveUploadProgress = 1f;
                    saveUploadStatus = "Upload finished. Waiting for server to confirm and shut down...";
                });
            }
            catch (Exception exception)
            {
                OnMainThread.Enqueue(() =>
                {
                    closeBootstrapModeOnDisconnect = false;
                    isUploadingSave = false;
                    saveUploadStatus = $"Failed to upload save.zip: {exception.GetType().Name}: {exception.Message}";
                });
            }
        }) { IsBackground = true, Name = "MP Bootstrap save upload" }.Start();
    }
}
