using System;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;
using Multiplayer.Common.Util;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Multiplayer.Client;

public partial class BootstrapConfiguratorWindow
{
    private void DrawSettings(Rect entry, Rect inRect)
    {
        if (!string.IsNullOrEmpty(statusText))
        {
            var statusHeight = Text.CalcHeight(statusText, entry.width);
            Widgets.Label(entry.Height(statusHeight), statusText);
            entry = entry.Down(statusHeight + 4);
        }

        if (isUploadingToml)
        {
            var barRect = entry.Height(20f);
            Widgets.FillableBar(barRect, uploadProgress);
            entry = entry.Down(24f);
        }

        DrawPresetRow(entry.Height(30f));
        entry = entry.Down(36f);

        using (MpStyle.Set(TextAnchor.MiddleLeft))
        {
            DoTabButton(entry.Width(140f).Height(40f), Tab.Connecting);
            DoTabButton(entry.Down(50f).Width(140f).Height(40f), Tab.Gameplay);
        }

        var contentRect = entry.MinX(entry.xMin + 150f);
        var buffers = new ServerSettingsUI.BufferSet
        {
            MaxPlayersBuffer = settingsUiBuffers.MaxPlayersBuffer,
            AutosaveBuffer = settingsUiBuffers.AutosaveBuffer
        };

        if (tab == Tab.Connecting)
            ServerSettingsUI.DrawNetworkingSettings(contentRect, settings, buffers);
        else if (tab == Tab.Gameplay)
            ServerSettingsUI.DrawGameplaySettingsOnly(contentRect, settings, buffers);

        settingsUiBuffers.MaxPlayersBuffer = buffers.MaxPlayersBuffer;
        settingsUiBuffers.AutosaveBuffer = buffers.AutosaveBuffer;

        DrawSettingsButtons(new Rect(0f, inRect.height - 40f, inRect.width, 35f));
    }

    // The play style: the preset's flat values go into the settings that are uploaded; the server expands the preset's
    // table keys when it reads settings.toml. Custom changes no value.
    private void DrawPresetRow(Rect row)
    {
        var enabled = !isUploadingToml && !settingsUploaded;
        var x = row.x;
        Widgets.Label(new Rect(x, row.y, 90f, row.height), "Play style:");
        x += 94f;
        DrawPresetButton(new Rect(x, row.y, 100f, row.height), "Custom", "", enabled, "Keep the values on the tabs as they are.");
        x += 104f;
        foreach (var preset in SettingsPresets.All)
        {
            DrawPresetButton(new Rect(x, row.y, 150f, row.height), preset.Title, preset.Name, enabled, preset.Summary);
            x += 154f;
        }
    }

    private void DrawPresetButton(Rect rect, string label, string name, bool enabled, string tip)
    {
        var chosen = (settings.preset ?? "") == name;
        var previous = GUI.color;
        if (chosen) GUI.color = new Color(0.7f, 1f, 0.7f);
        if (!enabled) GUI.color = new Color(1f, 1f, 1f, 0.5f);
        var clicked = Widgets.ButtonText(rect, label);
        GUI.color = previous;
        TooltipHandler.TipRegion(rect, tip);
        if (clicked && enabled && !chosen) SettingsPresets.ApplyFlat(settings, name);
    }

    private void DoTabButton(Rect rect, Tab tabToDraw)
    {
        Widgets.DrawOptionBackground(rect, tabToDraw == tab);
        if (Widgets.ButtonInvisible(rect, true))
        {
            tab = tabToDraw;
            SoundDefOf.Click.PlayOneShotOnCamera();
        }

        float x = rect.x + 10f;
        Texture2D icon = null;
        string label = "ERROR";

        if (tabToDraw == Tab.Connecting)
        {
            icon = MultiplayerStatic.OptionsGeneral;
            label = "MpHostTabConnecting".Translate();
        }
        else if (tabToDraw == Tab.Gameplay)
        {
            icon = MultiplayerStatic.OptionsGameplay;
            label = "MpHostTabGameplay".Translate();
        }

        if (icon != null)
        {
            var iconRect = new Rect(x, rect.y + (rect.height - 20f) / 2f, 20f, 20f);
            GUI.DrawTexture(iconRect, icon);
            x += 30f;
        }

        Widgets.Label(new Rect(x, rect.y, rect.width - x, rect.height), label);
    }

    private void DrawSettingsButtons(Rect inRect)
    {
        Rect nextRect;
        if (Prefs.DevMode)
        {
            var previewRect = new Rect(inRect.x, inRect.y, 150f, inRect.height);
            if (Widgets.ButtonText(previewRect, "Preview TOML"))
                Find.WindowStack.Add(new DebugTextWindow(GenerateToml()));

            nextRect = new Rect(inRect.xMax - 150f, inRect.y, 150f, inRect.height);
        }
        else
        {
            nextRect = new Rect((inRect.width - 150f) / 2f, inRect.y, 150f, inRect.height);
        }

        var nextEnabled = !isUploadingToml && !settingsUploaded;
        var previousColor = GUI.color;
        if (!nextEnabled)
            GUI.color = new Color(1f, 1f, 1f, 0.5f);

        if (Widgets.ButtonText(nextRect, settingsUploaded ? "Uploaded" : "Next") && nextEnabled)
        {
            StartUploadSettingsToml();
        }

        GUI.color = previousColor;
    }

    // The upload carries the server password's verifier and never the password. Making the verifier takes one
    // derivation (about 0.7 s on RimWorld's Mono), so it runs on a worker and the copy is sent from the main thread.
    private void StartUploadSettingsToml()
    {
        isUploadingToml = true;
        uploadProgress = 0f;
        var previousStatus = statusText;
        statusText = "Uploading server settings...";

        // The worker reads its own copy, so the fields the window draws can change meanwhile.
        var snapshot = settings.Copy();
        System.Threading.Tasks.Task.Run(() =>
        {
            ServerSettings upload = null;
            string refusal = null;
            Exception failure = null;
            try
            {
                upload = ServerPasswordSetting.UploadCopy(snapshot, Pbkdf2Hasher.Instance, out refusal);
            }
            catch (Exception e)
            {
                failure = e;
            }

            OnMainThread.Enqueue(() => FinishUploadSettingsToml(upload, refusal, failure, previousStatus));
        });
    }

    private void FinishUploadSettingsToml(ServerSettings upload, string refusal, Exception failure, string previousStatus)
    {
        // The window left this connection while the worker ran: nothing is sent.
        if (Multiplayer.Client != connection)
        {
            isUploadingToml = false;
            return;
        }

        if (failure != null)
        {
            // The exception's type only: its message is not shown, since the derivation had the password.
            isUploadingToml = false;
            statusText = $"Failed to prepare the server settings: {failure.GetType().Name}";
            return;
        }

        if (upload == null)
        {
            isUploadingToml = false;
            statusText = previousStatus;
            Messages.Message(refusal, MessageTypeDefOf.RejectInput, false);
            return;
        }

        try
        {
            connection.Send(new ClientBootstrapSettingsPacket(upload));
        }
        catch (Exception e)
        {
            Log.Error($"Bootstrap settings upload failed: {e}");
            isUploadingToml = false;
            statusText = $"Failed to upload settings: {e.GetType().Name}: {e.Message}";
            return;
        }

        // The typed password is no longer needed once its verifier is sent, so the window lets it go.
        settings.password = "";

        isUploadingToml = false;
        uploadProgress = 1f;
        settingsUploaded = true;
        statusText = "Server settings uploaded. Waiting for the server to request save.zip generation.";
        step = Step.GenerateMap;
        saveUploadRequestedByServer = false;
        bootstrapState = bootstrapState with { SettingsMissing = false, SaveMissing = false };
    }

    // The preview shows neither the password nor a verifier: the upload makes its verifier only on Next.
    private string GenerateToml()
    {
        var preview = settings.Copy();
        preview.password = "";
        preview.passwordVerifier = "";
        return "# Generated by Multiplayer bootstrap configurator\n\n" + TomlSettings.Serialize(preview);
    }
}
