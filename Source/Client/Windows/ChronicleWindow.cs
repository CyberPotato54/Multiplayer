#nullable enable
using Multiplayer.Client.Social;
using Multiplayer.Client.Util;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The weekly chronicle of the server: the last one and the week so far, as the page of the server gives them. It asks
/// when it opens and every 30 seconds while it is open (PageCache keeps its own five second rule). It draws one wrapped
/// label per row and changes nothing in the game.
/// </summary>
public class ChronicleWindow : Window
{
    public const float RefreshSeconds = 30f;

    private float lastAsk = float.NegativeInfinity;
    private Vector2 scroll;

    public ChronicleWindow()
    {
        doCloseX = true;
        draggable = true;
        preventCameraMotion = false;
        onlyOneOfTypeAllowed = true;
    }

    public override Vector2 InitialSize { get; } = new(560f, 420f);

    public override void PostOpen() => Ask();

    private void Ask()
    {
        lastAsk = Time.realtimeSinceStartup;
        PageCache.Request(PageKind.Chronicle);
    }

    public override void DoWindowContents(Rect inRect)
    {
        if (Time.realtimeSinceStartup - lastAsk >= RefreshSeconds) Ask();

        var title = new Rect(inRect.x, inRect.y, inRect.width, 32f);
        using (MpStyle.Set(GameFont.Medium))
            Widgets.Label(title, ChronicleTexts.WindowTitle);

        var body = new Rect(inRect.x, inRect.y + 36f, inRect.width, inRect.height - 36f);
        var rows = PageCache.Get(PageKind.Chronicle)?.Rows;
        var wrap = Text.WordWrap;
        Text.WordWrap = true;
        try
        {
            if (rows == null || rows.Length == 0)
            {
                Widgets.Label(body, "...");
                return;
            }

            if (rows[0].f1 == "empty")
            {
                var day = SocialSettings.TryParseDay((rows[0].f2 ?? "").ToLowerInvariant(), out var parsed)
                    ? parsed
                    : System.DayOfWeek.Sunday;
                int.TryParse(rows[0].f3, out var hour);
                Widgets.Label(body, ChronicleTexts.Empty(day, hour));
                return;
            }

            var height = 0f;
            foreach (var row in rows) height += Text.CalcHeight(PlayerText.Show(row.f0), body.width - 20f) + 4f;
            var view = new Rect(0f, 0f, body.width - 16f, height);
            Widgets.BeginScrollView(body, ref scroll, view);
            var y = 0f;
            foreach (var row in rows)
            {
                var text = PlayerText.Show(row.f0);
                var h = Text.CalcHeight(text, view.width);
                Widgets.Label(new Rect(0f, y, view.width, h), text);
                y += h + 4f;
            }

            Widgets.EndScrollView();
        }
        finally
        {
            Text.WordWrap = wrap;
        }
    }
}
