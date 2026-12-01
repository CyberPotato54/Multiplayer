#nullable enable
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Social;
using Multiplayer.Common.Presence;
using Multiplayer.Common.Social;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The Who is on window: one row for each player colony with who is on it, where they look, the colony's speed, date and
/// clock compared with the viewer's colony. It only draws. The facts come from PresenceReader and are cached for one real
/// second, so the window and the chat list tooltip read the game once a second between them.
/// </summary>
public class PresenceWindow : Window
{
    private const float RowHeight = 30f;
    private const float RefreshSeconds = 1f;

    private static readonly float[] ColumnWidths = { 240f, 140f, 80f, 150f, 90f };

    private static PresenceFacts? cachedFacts;
    private static List<PresenceRow> cachedRows = new();
    private static float cachedAt = -100f;
    private static object? cachedSession;
    private static readonly Dictionary<string, string> truncated = new();

    private Vector2 scroll;

    // The summary page is asked for when the window opens and every 30 real seconds while it is open (the cache limits
    // asks to one in 5 seconds).
    private const float PageSeconds = 30f;
    private float nextPageAt;

    public override Vector2 InitialSize => new(760f, 420f);

    public PresenceWindow()
    {
        doCloseX = true;
        draggable = true;
        absorbInputAroundWindow = false;
        closeOnClickedOutside = false;
        preventCameraMotion = false;
        onlyOneOfTypeAllowed = true;
    }

    /// <summary>The rows, read at most once a second. Empty when the game cannot be read.</summary>
    public static IReadOnlyList<PresenceRow> Rows()
    {
        Refresh();
        return cachedRows;
    }

    public static PresenceRow? RowOf(int factionId)
    {
        Refresh();
        return cachedRows.FirstOrDefault(r => r.FactionId == factionId);
    }

    private static void Refresh()
    {
        // Nothing carries over from one session to the next: the rows, the cache and the last seen times start empty.
        if (!ReferenceEquals(cachedSession, Multiplayer.session))
        {
            cachedSession = Multiplayer.session;
            PresenceReader.ResetSession();
            cachedFacts = null;
            cachedRows = new List<PresenceRow>();
            truncated.Clear();
            cachedAt = -100f;
        }

        var now = Time.realtimeSinceStartup;
        if (now - cachedAt < RefreshSeconds && now >= cachedAt) return;

        var facts = PresenceReader.Read();
        cachedAt = now;
        if (facts == null)
        {
            if (Multiplayer.session == null)
            {
                cachedFacts = null;
                cachedRows = new List<PresenceRow>();
            }

            return;
        }

        cachedFacts = facts;
        cachedRows = PresenceRows.Build(facts);
        truncated.Clear();
    }

    public override void DoWindowContents(Rect inRect)
    {
        Refresh();
        var rows = cachedRows;

        if (Time.realtimeSinceStartup >= nextPageAt)
        {
            nextPageAt = Time.realtimeSinceStartup + PageSeconds;
            PageCache.Request(PageKind.Summary);
        }

        Text.Font = GameFont.Small;
        Text.Anchor = TextAnchor.UpperLeft;

        var y = inRect.y;
        if (Widgets.ButtonText(new Rect(inRect.xMax - 190f, inRect.y, 190f, 24f), AwayTexts.ShowAgainButton))
            AwayCollector.OpenAgain();
        if (cachedFacts != null)
        {
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), PresenceRows.WorldClockLine(cachedFacts));
            y += 28f;
        }

        var heads = new[]
        {
            PresenceTexts.HeadColony, PresenceTexts.HeadLooking, PresenceTexts.HeadSpeed, PresenceTexts.HeadDate,
            PresenceTexts.HeadClock
        };
        var x = inRect.x;
        GUI.color = Color.gray;
        for (var i = 0; i < heads.Length; i++)
        {
            Widgets.Label(new Rect(x, y, ColumnWidths[i], 24f), heads[i]);
            x += ColumnWidths[i];
        }

        GUI.color = Color.white;
        y += 26f;

        var footerHeight = Text.CalcHeight(PresenceTexts.Footer, inRect.width) + 4f;
        var list = new Rect(inRect.x, y, inRect.width, inRect.yMax - y - footerHeight);

        if (rows.Count == 0)
        {
            Widgets.Label(list, PresenceTexts.NoColonies);
        }
        else
        {
            var view = new Rect(0f, 0f, list.width - 16f, rows.Count * RowHeight);
            Widgets.BeginScrollView(list, ref scroll, view);
            for (var i = 0; i < rows.Count; i++)
                DrawRow(new Rect(0f, i * RowHeight, view.width, RowHeight), rows[i], i);
            Widgets.EndScrollView();
        }

        GUI.color = Color.gray;
        Widgets.Label(new Rect(inRect.x, inRect.yMax - footerHeight, inRect.width, footerHeight), PresenceTexts.Footer);
        GUI.color = Color.white;
    }

    private static void DrawRow(Rect row, PresenceRow r, int index)
    {
        if (index % 2 == 1) Widgets.DrawLightHighlight(row);
        if (r.IsOwn) Widgets.DrawHighlight(row);

        var x = row.x;
        var colony = new Rect(x, row.y, ColumnWidths[0], row.height);
        var swatch = new Rect(colony.x + 2f, colony.y + 6f, 18f, 18f);
        Widgets.DrawBoxSolid(swatch.ContractedBy(2f), ColorOf(r.Color));
        Widgets.DrawBox(swatch);

        var text = new Rect(colony.x + 24f, colony.y, colony.width - 24f, colony.height);
        Cell(text, r.Line, r.Line);
        x += ColumnWidths[0];

        Cell(new Rect(x, row.y, ColumnWidths[1], row.height), r.LookingText, r.LookingText);
        x += ColumnWidths[1];

        var speed = new Rect(x, row.y, ColumnWidths[2], row.height);
        Cell(speed, r.Speed, null);
        if (r.Held) HeldLockUi.Mark(speed, Find.Maps.Find(m => m.uniqueID == r.HomeMapUniqueId));
        x += ColumnWidths[2];

        Cell(new Rect(x, row.y, ColumnWidths[3], row.height), r.Date, r.Date);
        x += ColumnWidths[3];

        Cell(new Rect(x, row.y, ColumnWidths[4], row.height), r.Clock, null);
    }

    // One cell: the text on one line, cut by the rect, with the full text as a tooltip when there is one.
    private static void Cell(Rect rect, string text, string? tip)
    {
        Widgets.Label(new Rect(rect.x + 2f, rect.y + 5f, rect.width - 4f, rect.height - 5f), text.Truncate(rect.width - 4f, truncated));
        if (tip != null && !string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(rect, tip);
    }

    private static Color ColorOf(int rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);
}
