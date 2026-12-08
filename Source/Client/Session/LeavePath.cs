#nullable enable
using System;
using System.Collections.Generic;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Multifaction;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The one leave entry (item 4 part 2). The menu's two quits, the waiting box (through the menu's quit) and the close
/// gate call Begin. On a standalone server it shows the list of what keeps moving while the player is away, when that
/// list has an item; otherwise, and on any failure, the leave goes on as part 1 made it: the quit save, or the quit.
/// </summary>
public static class LeavePath
{
    private static double openedAt;
    private static QuitTarget keptTarget;
    private static IReadOnlyList<LeaveItem> shownItems = [];

    /// <summary>
    /// The realtimeSinceStartup at which the open list opened, or null when no list window is open. A list lost in a
    /// scene change reads closed.
    /// </summary>
    public static double? ListOpenedAt => Find.WindowStack?.IsOpen<LeaveListWindow>() == true ? openedAt : null;

    /// <summary>The open list's items; empty when no list is open.</summary>
    public static IReadOnlyList<LeaveItem> ShownItems => ListOpenedAt != null ? shownItems : [];

    /// <summary>
    /// True when it took the leave over: the list opened, or the quit save started. False when the caller quits now.
    /// </summary>
    public static bool Begin(QuitTarget target, LeaveEntry entry)
    {
        try
        {
            var session = Multiplayer.session;
            var standalone = session?.ConnectedToStandaloneServer == true && !Multiplayer.arbiterInstance;
            if (session != null && QuitSave.Flow == null &&
                LeaveCheck.Shows(entry, LeaveCheck.ShownOn, standalone, session.desynced))
            {
                if (ListOpenedAt != null)
                {
                    // The waiting box and the catch-up box draw above a list that opened before them, so the list
                    // takes no input. Their Quit comes here as a menu entry and leaves as Leave anyway does.
                    if (entry == LeaveEntry.Menu)
                        LeaveAnyway();
                    return true;
                }

                var items = ReadItems();
                if (items.Count > 0)
                {
                    shownItems = items;
                    keptTarget = target;
                    openedAt = Time.realtimeSinceStartup;
                    Find.WindowStack.Add(new LeaveListWindow(items));
                    Log.Message($"Leave list: shown with {items.Count} items.");
                    return true;
                }
            }

            return Go(target);
        }
        catch (Exception e)
        {
            Log.Error($"Leave list failed: {e}");
            return Go(target);
        }
    }

    /// <summary>
    /// The items for the player's own colony; empty with no game, no real player faction, for a spectator, or on any
    /// failure.
    /// </summary>
    public static IReadOnlyList<LeaveItem> ReadItems()
    {
        try
        {
            if (Multiplayer.session == null || Multiplayer.Client == null || Multiplayer.game == null ||
                Current.ProgramState != ProgramState.Playing)
                return [];

            var faction = Multiplayer.RealPlayerFaction;
            if (faction == null || faction == Multiplayer.WorldComp.spectatorFaction)
                return [];

            return LeaveCheck.Items(LeaveFactsReader.Read(faction), HeldCaravans.PawnHoldActive);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Leave list failed: {e}", 0x4D460214);
            return [];
        }
    }

    /// <summary>The list's "Leave anyway": closes the list and goes on with the leave it was opened for.</summary>
    public static void LeaveAnyway()
    {
        var t = keptTarget;
        CloseList();
        if (!Go(t))
            Quit(t);
    }

    /// <summary>The list's "Stay" (and Esc): closes the list. The game goes on.</summary>
    public static void Stay() => CloseList();

    private static void CloseList()
    {
        shownItems = [];
        Find.WindowStack?.WindowOfType<LeaveListWindow>()?.Close(false);
    }

    private static bool Go(QuitTarget t) => QuitSave.TryBegin(t);

    private static void Quit(QuitTarget t)
    {
        if (t == QuitTarget.OS)
            QuitSave.QuitToOs();
        else
            GenScene.GoToMainMenu();
    }
}

/// <summary>"Before you leave": the list of what keeps moving, with Leave anyway and Stay. Esc is Stay.</summary>
public class LeaveListWindow : Window
{
    private const float Width = 560f, ItemGap = 6f, ButtonHeight = 35f;

    private readonly IReadOnlyList<LeaveItem> items;
    private Vector2 scroll;

    public override Vector2 InitialSize
    {
        get
        {
            // About 75 characters fit a line of the item column; the window grows with the items up to 640 pixels.
            var lines = 0;
            foreach (var item in items)
                lines += item.Text.Length / 75 + 1;
            return new Vector2(Width, Mathf.Min(640f, 150f + lines * 22f + items.Count * ItemGap));
        }
    }

    public LeaveListWindow(IReadOnlyList<LeaveItem> items)
    {
        this.items = items;
        layer = WindowLayer.Super;
        absorbInputAroundWindow = true;
        doCloseX = false;
        closeOnClickedOutside = false;
        closeOnAccept = false;
        closeOnCancel = true;
        forcePause = false;
    }

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 34f), "Before you leave");
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0f, 40f, inRect.width, 24f), "These keep going while you are away:");

        var listRect = new Rect(0f, 70f, inRect.width, inRect.height - 70f - ButtonHeight - 10f);
        var textWidth = listRect.width - 20f;
        var height = 0f;
        foreach (var item in items)
            height += Text.CalcHeight(item.Text, textWidth) + ItemGap;

        var view = new Rect(0f, 0f, textWidth, height);
        Widgets.BeginScrollView(listRect, ref scroll, view);
        var y = 0f;
        foreach (var item in items)
        {
            var h = Text.CalcHeight(item.Text, textWidth);
            Widgets.Label(new Rect(0f, y, textWidth, h), item.Text);
            y += h + ItemGap;
        }
        Widgets.EndScrollView();

        var buttonY = inRect.height - ButtonHeight;
        if (Widgets.ButtonText(new Rect(inRect.width / 2f - 150f, buttonY, 140f, ButtonHeight), "Leave anyway"))
            LeavePath.LeaveAnyway();
        if (Widgets.ButtonText(new Rect(inRect.width / 2f + 10f, buttonY, 140f, ButtonHeight), "Stay"))
            LeavePath.Stay();
    }
}
