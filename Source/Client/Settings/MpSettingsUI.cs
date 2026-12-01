using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Multifaction;
using UnityEngine;
using Verse;
using Random = System.Random;

namespace Multiplayer.Client;

public static class MpSettingsUI
{
    private static string slotsBuffer;
    private static string reconnectMinutesBuffer;
    private static string desyncRadiusBuffer;
    private static string jittedMethodsBuffer;

    private static Vector2 scrollPosition = Vector2.zero;
    private static SettingsPage currentPage = SettingsPage.General;

    internal static void DoSettingsWindowContents(MpSettings settings, Rect inRect)
    {
        var buttonPos = new Rect(inRect.xMax - 150, inRect.yMin + 10, 125, 32);

        Widgets.Dropdown(buttonPos, currentPage, x => x, GeneratePageMenu, $"MpSettingsPage{currentPage}".Translate());

        switch (currentPage)
        {
            default:
            case SettingsPage.General:
                DoGeneralSettings(settings, inRect, buttonPos);
                break;
            case SettingsPage.Color:
                DoColorContents(settings, inRect, buttonPos);
                break;
        }
    }

    private static IEnumerable<Widgets.DropdownMenuElement<SettingsPage>> GeneratePageMenu(SettingsPage p)
    {
        return from SettingsPage page in Enum.GetValues(typeof(SettingsPage))
            where page != p
            select new Widgets.DropdownMenuElement<SettingsPage>
            {
                option = new FloatMenuOption($"MpSettingsPage{page}".Translate(), () =>
                {
                    currentPage = page;
                    scrollPosition = Vector2.zero;
                })
                {
                    tooltip = page == SettingsPage.Color ? "MpSettingsPageColorDesc".Translate() : null
                },
                payload = page,
            };
    }

    private static string SaveOnQuitLabel(SaveOnQuit value) => value switch
    {
        SaveOnQuit.Always => "Always",
        SaveOnQuit.Never => "Never",
        _ => "When I am the last player"
    };

    public static void DoGeneralSettings(MpSettings settings, Rect inRect, Rect pageButtonPos)
    {
        var listing = new Listing_Standard();
        listing.Begin(inRect);
        listing.ColumnWidth = 270f;

        DoUsernameField(settings, listing);
        listing.TextFieldNumericLabeled("MpAutosaveSlots".Translate() + ":  ", ref settings.autosaveSlots, ref slotsBuffer, 1f,
            99f);

        listing.CheckboxLabeled("MpShowPlayerCursors".Translate(), ref settings.showCursors);
        DoHideOtherPlayersInColonistBarField(settings, listing);
        listing.CheckboxLabeled("MpPlayerCursorTransparency".Translate(), ref settings.transparentPlayerCursors);
        listing.CheckboxLabeled("MpAutoAcceptSteam".Translate(), ref settings.autoAcceptSteam,
            "MpAutoAcceptSteamDesc".Translate());
        listing.CheckboxLabeled("MpTransparentChat".Translate(), ref settings.transparentChat);
        listing.CheckboxLabeled("MpHelpOnlyUsableCommands".Translate(), ref settings.helpOnlyUsableCommands,
            "MpHelpOnlyUsableCommandsDesc".Translate());
        listing.CheckboxLabeled("MpAppendNameToAutosave".Translate(), ref settings.appendNameToAutosave);

        // The label is too long for half of the column, so it gets its own line and the button the full width.
        listing.Label("Save the world for the server when quitting");
        if (listing.ButtonText(SaveOnQuitLabel(settings.saveOnQuit)))
            settings.saveOnQuit = settings.saveOnQuit switch
            {
                SaveOnQuit.WhenLast => SaveOnQuit.Always,
                SaveOnQuit.Always => SaveOnQuit.Never,
                _ => SaveOnQuit.WhenLast
            };

        listing.CheckboxLabeled("MpShowModCompat".Translate(), ref settings.showModCompatibility,
            "MpShowModCompatDesc".Translate());
        listing.CheckboxLabeled("MpEnablePingsSetting".Translate(), ref settings.enablePings);
        listing.CheckboxLabeled("MpEnableCrossPlanetLayerPings".Translate(), ref settings.enableCrossPlanetLayerPings,
            "MpEnableCrossPlanetLayerPingsDesc".Translate());
        listing.CheckboxLabeled("MpShowMainMenuAnimation".Translate(), ref settings.showMainMenuAnim);
        listing.CheckboxLabeled("Reconnect by itself to a dedicated server", ref settings.autoReconnect,
            "After a lost connection to a dedicated server, connect again by itself for the minutes below. A Reconnect button stays after that.");
        listing.TextFieldNumericLabeled("Minutes to keep reconnecting:  ", ref settings.autoReconnectMinutes,
            ref reconnectMinutesBuffer, 1f, 120f);
        listing.CheckboxLabeled("Resync by itself on a dedicated server", ref settings.autoResync,
            "After a desync on a dedicated server, run Try resync by itself, at most three times in a game session.");
        listing.CheckboxLabeled("Join only servers that run this build", ref settings.sameBuildOnly,
            "Refuse to join a dedicated server that runs another build of Multiplayer. Turn it off to join an upstream server.");

        const string buttonOff = "Off";

        using (MpStyle.Set(TextAnchor.MiddleCenter))
            if (listing.ButtonTextLabeled("MpPingLocButtonSetting".Translate(),
                    settings.sendPingButton != null ? $"Mouse {settings.sendPingButton - (int)KeyCode.Mouse0 + 1}" : buttonOff))
                Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>(ButtonChooser(b => settings.sendPingButton = b))));

        using (MpStyle.Set(TextAnchor.MiddleCenter))
            if (listing.ButtonTextLabeled("MpJumpToPingButtonSetting".Translate(),
                    settings.jumpToPingButton != null ? $"Mouse {settings.jumpToPingButton - (int)KeyCode.Mouse0 + 1}" : buttonOff))
                Find.WindowStack.Add(
                    new FloatMenu(new List<FloatMenuOption>(ButtonChooser(b => settings.jumpToPingButton = b))));

        if (listing.ButtonText("Generate debug info"))
        {
            try
            {
                DebugInfoFile.Generate();
            }
            catch(Exception e)
            {
                Log.Error($"Failed to generate debug info {e}");
            }
        }

        DoSavedLogins(listing);
        DoFrozenCopies(listing);

        if (VersionChecker.IsContinuousRelease || VersionChecker.IsLocalBuild)
            listing.CheckboxLabeled("MpIncludeReplayInDesync".Translate(), ref settings.includeReplayInDesync);

        if (Prefs.DevMode)
        {
            listing.CheckboxLabeled("Show debug info", ref settings.showDevInfo);
            listing.TextFieldNumericLabeled("Desync radius:  ", ref settings.desyncTracesRadius, ref desyncRadiusBuffer, 1f,
                200f);
            listing.TextFieldNumericLabeled("Jitted methods:  ", ref settings.jittedMethodsInDesync, ref jittedMethodsBuffer);

            if (MpVersion.IsDebug && FileAssoc.IsSupported())
            {
                if (FileAssoc.IsRegistered())
                {
                    if (listing.ButtonText("Remove file associations")) FileAssoc.Remove();
                }
                else
                {
                    if (listing.ButtonText("Register file associations")) FileAssoc.Register();
                }
            }
#if DEBUG
            // tools/package-mod.sh refuses a Debug build by finding this literal in Multiplayer.dll. Keep it in this
            // DEBUG block only; when it changes, change the script's pattern with it.
            using (MpStyle.Set(TextAnchor.MiddleCenter))
                if (listing.ButtonTextLabeled("Desync tracing mode", settings.desyncTracingMode.ToString()))
                    settings.desyncTracingMode = settings.desyncTracingMode.Cycle();
#endif
        }

        listing.End();

        IEnumerable<FloatMenuOption> ButtonChooser(Action<KeyCode?> setter)
        {
            yield return new FloatMenuOption(buttonOff, () => { setter(null); });

            for (var btn = 0; btn < 5; btn++)
            {
                var b = btn;
                yield return new FloatMenuOption($"Mouse {b + 3}", () => { setter(KeyCode.Mouse2 + b); });
            }
        }
    }

    private static (string r, string g, string b)[] colorsBuffer = { };

    private static void DoColorContents(MpSettings settings, Rect inRect, Rect pageButtonPos)
    {
        var viewRect = new Rect(inRect)
        {
            height = (settings.playerColors.Count + 1) * 32f,
            width = inRect.width - 20f,
        };

        var rect = new Rect(pageButtonPos.xMin - 150, pageButtonPos.yMin, 125, 32);
        if (Widgets.ButtonText(rect, "MpResetColors".Translate()))
        {
            settings.playerColors = new List<ColorRGBClient>(MpSettings.DefaultPlayerColors);
            PlayerManager.PlayerColors = settings.playerColors.Select(c => (ColorRGB)c).ToArray();
        }

        if (settings.playerColors.Count != colorsBuffer.Length)
        {
            colorsBuffer = new (string r, string g, string b)[settings.playerColors.Count];
        }

        Widgets.BeginScrollView(inRect, ref scrollPosition, viewRect);

        var toRemove = -1;
        for (var i = 0; i < settings.playerColors.Count; i++)
        {
            var colors = settings.playerColors[i];
            if (DrawColorRow(settings, i * 32 + 120, ref colors, ref colorsBuffer[i], out var edited))
                toRemove = i;
            if (edited)
            {
                settings.playerColors[i] = colors;
                PlayerManager.PlayerColors = settings.playerColors.Select(c => (ColorRGB)c).ToArray();
            }
        }

        rect = new Rect(402, settings.playerColors.Count * 32 + 118, 32, 32);
        if (Widgets.ButtonText(rect, "+"))
        {
            var rand = new Random();
            settings.playerColors.Add(new ColorRGBClient((byte)rand.Next(256), (byte)rand.Next(256), (byte)rand.Next(256)));
            PlayerManager.PlayerColors = settings.playerColors.Select(c => (ColorRGB)c).ToArray();
        }

        Widgets.EndScrollView();

        if (toRemove >= 0)
        {
            settings.playerColors.RemoveAt(toRemove);
            PlayerManager.PlayerColors = settings.playerColors.Select(c => (ColorRGB)c).ToArray();
        }
    }

    private static bool DrawColorRow(MpSettings settings, int pos, ref ColorRGBClient color, ref (string r, string g, string b) buffer, out bool edited)
    {
        var (r, g, b) = ((int)color.r, (int)color.g, (int)color.b);
        var rect = new Rect(10, pos, 100, 28);
        Widgets.TextFieldNumericLabeled(rect, "R", ref r, ref buffer.r, 0, 255);
        rect = new Rect(120, pos, 100, 28);
        Widgets.TextFieldNumericLabeled(rect, "G", ref g, ref buffer.g, 0, 255);
        rect = new Rect(230, pos, 100, 28);
        Widgets.TextFieldNumericLabeled(rect, "B", ref b, ref buffer.b, 0, 255);

        rect = new Rect(350, pos - 2, 32, 32);
        Widgets.DrawBoxSolid(rect, color);

        if (color.r != r || color.g != g || color.b != b)
        {
            color = new ColorRGBClient((byte)r, (byte)g, (byte)b);
            edited = true;
        }
        else edited = false;

        if (settings.playerColors.Count > 1)
        {
            rect = new Rect(402, pos - 2, 32, 32);
            return Widgets.ButtonText(rect, "-");
        }

        return false;
    }

    const string UsernameField = "UsernameField";

    private static void DoUsernameField(MpSettings settings, Listing_Standard listing)
    {
        GUI.SetNextControlName(UsernameField);

        var prevField = settings.username;
        var fieldStr = listing.TextEntryLabeled("MpUsernameSetting".Translate() + ":  ", settings.username);

        if (prevField != fieldStr && fieldStr.Length <= 15 && MultiplayerServer.UsernamePattern.IsMatch(fieldStr))
        {
            settings.username = fieldStr;
            Multiplayer.username = fieldStr;
        }

        // Don't allow changing the username while playing
        if (Multiplayer.Client != null && GUI.GetNameOfFocusedControl() == UsernameField)
            UI.UnfocusCurrentControl();
    }

    private static void DoFrozenCopies(Listing_Standard listing)
    {
        listing.Label(FrozenCopiesTexts.SectionTitle);
        var row = listing.GetRect(30f);
        if (Widgets.ButtonText(row, FrozenCopiesTexts.ManageButton))
            Find.WindowStack.Add(new FrozenCopiesWindow());
        TooltipHandler.TipRegion(row, FrozenCopiesTexts.SectionTip);
    }

    private static void DoSavedLogins(Listing_Standard listing)
    {
        var store = SavedLogins.Policy.Store;

        // At most 64 entry lines. A password is never drawn.
        foreach (var entry in store.Entries.Take(64))
        {
            listing.Label($"{entry.User} on {entry.Server}");

            var row = listing.GetRect(24f);
            if (Widgets.ButtonText(row.LeftHalf(), ClientLoginPolicy.ChangePasswordButton))
                SavedLogins.Policy.RequestWindowFor(entry.Server, entry.User, LoginWindowMode.Change);
            if (Widgets.ButtonText(row.RightHalf(), ClientLoginPolicy.ForgetOneButton))
                store.ForgetPassword(entry.Server, entry.User);
        }

        if (listing.ButtonText(string.Format(ClientLoginPolicy.ForgetButton, store.PasswordCount)))
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(ClientLoginPolicy.ForgetConfirm,
                () => store.ForgetAllPasswords(), destructive: true));
    }

    private static void DoHideOtherPlayersInColonistBarField(MpSettings settings, Listing_Standard listing)
    {

        bool oldValue = settings.hideOtherPlayersInColonistBar;
        listing.CheckboxLabeled("MpHideOtherPlayersInColonistBar".Translate(), ref settings.hideOtherPlayersInColonistBar);
        if(oldValue != settings.hideOtherPlayersInColonistBar && Multiplayer.Client != null)
        {
            //Force update ColonistBar
            Find.ColonistBar.MarkColonistsDirty();
            Find.ColonistBar.CheckRecacheEntries();
        }

    }

    private enum SettingsPage
    {
        General,
        Color,
    }
}
