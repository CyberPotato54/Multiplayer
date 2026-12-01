#nullable enable
using Multiplayer.Common.Presence;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The thin amber bar under the top row for a planned server stop. It reads the shutdown lines the server already sends
/// in chat (NoticeBanner holds the rules), counts down from the last announcement on the real clock, and opens the chat on
/// its Server tab when clicked. It only draws; it sends nothing.
/// </summary>
public static class ServerBanner
{
    private const float Width = 340f;
    private const float Height = 24f;
    private const float Margin = 8f;

    private static readonly NoticeBanner state = new();
    private static readonly Color Amber = new(0.95f, 0.7f, 0.15f);

    /// <summary>Called for each server chat line, next to the other readers of those lines.</summary>
    public static void Note(string? line) => state.Update(line, Time.realtimeSinceStartup);

    /// <summary>Forgets the notice: the session ended or the connection dropped.</summary>
    public static void Clear() => state.Clear();

    /// <summary>A top row drawer: returns the height it used, 0 when there is nothing to show.</summary>
    public static float Draw(float y)
    {
        if (!state.Active) return 0f;
        if (Multiplayer.session == null)
        {
            state.Clear();
            return 0f;
        }

        var text = state.Text(Time.realtimeSinceStartup);
        if (text == null) return 0f;

        var rect = new Rect(UI.screenWidth - Width - Margin, y, Width, Height);
        Widgets.DrawBoxSolid(rect, new Color(Amber.r * 0.25f, Amber.g * 0.25f, Amber.b * 0.25f, 0.9f));
        GUI.color = Amber;
        Widgets.DrawBox(rect);
        GUI.color = Color.white;

        var old = Text.Anchor;
        Text.Anchor = TextAnchor.MiddleCenter;
        Widgets.Label(rect, text.Truncate(Width - 8f));
        Text.Anchor = old;

        TooltipHandler.TipRegion(rect, text);
        Widgets.DrawHighlightIfMouseover(rect);
        if (Widgets.ButtonInvisible(rect, false))
            ChatWindow.OpenOnServerTab();

        return Height + 4f;
    }
}
