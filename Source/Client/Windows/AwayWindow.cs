#nullable enable
using System.Collections.Generic;
using Multiplayer.Common.Presence;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// While you were away: the server's lines from the join, your colony, and one card for each other colony. It opens by
/// itself at a join only when there is news, and a tick box stops that. It only draws what AwayCollector gathered.
/// </summary>
public class AwayWindow : Window
{
    private readonly AwayData data;

    // The server's lines and the lines a second source added to that block, joined once.
    private readonly List<string> serverBlock;
    private Vector2 scroll;

    // The height of each line at the width it was measured for; text is measured once, not on every frame.
    private readonly Dictionary<string, float> lineHeights = new();
    private float measuredWidth = -1f;

    public override Vector2 InitialSize => new(520f, 520f);

    public AwayWindow(AwayData data)
    {
        this.data = data;
        serverBlock = new List<string>(data.ServerLines);
        serverBlock.AddRange(data.ExtraServerLines);
        doCloseX = true;
        draggable = true;
        absorbInputAroundWindow = false;
        closeOnClickedOutside = false;
        preventCameraMotion = false;
        onlyOneOfTypeAllowed = true;
    }

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 34f), AwayTexts.Title);
        Text.Font = GameFont.Small;

        var y = inRect.y + 36f;
        if (data.LastHere != null)
        {
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 24f), data.LastHere);
            y += 26f;
        }

        const float footer = 64f;
        var list = new Rect(inRect.x, y, inRect.width, inRect.yMax - y - footer);
        var width = list.width - 18f;
        var height = Measure(width);
        var view = new Rect(0f, 0f, width, height);
        Widgets.BeginScrollView(list, ref scroll, view);
        var at = 0f;
        if (serverBlock.Count > 0) at = Block(AwayTexts.BlockServer, serverBlock, at, width);
        if (data.Own.Count > 0) at = Block(AwayTexts.BlockOwn, data.Own, at, width);
        if (data.Cards.Count > 0)
        {
            at = Heading(AwayTexts.BlockOthers, at, width);
            foreach (var card in data.Cards)
                at = Card(card, at, width);
        }

        Widgets.EndScrollView();

        var never = !Multiplayer.settings.showAwayWindow;
        var tick = new Rect(inRect.x, inRect.yMax - footer + 6f, inRect.width, 24f);
        Widgets.CheckboxLabeled(tick, AwayTexts.NeverTick, ref never);
        if (never == Multiplayer.settings.showAwayWindow)
        {
            Multiplayer.settings.showAwayWindow = !never;
            Multiplayer.settings.Write();
        }

        var buttons = new Rect(inRect.x, inRect.yMax - 30f, inRect.width, 28f);
        // The History tab; a game without that button simply has none here.
        var history = DefDatabase<MainButtonDef>.GetNamedSilentFail("History");
        if (history != null && Widgets.ButtonText(new Rect(buttons.x, buttons.y, 140f, buttons.height), AwayTexts.HistoryButton))
            history.Worker.InterfaceTryActivate();
        if (Widgets.ButtonText(new Rect(buttons.xMax - 140f, buttons.y, 140f, buttons.height), AwayTexts.CloseButton))
            Close();
    }

    private static float Heading(string text, float y, float width)
    {
        Text.Font = GameFont.Small;
        GUI.color = new Color(0.8f, 0.8f, 0.5f);
        Widgets.Label(new Rect(0f, y, width, 24f), text);
        GUI.color = Color.white;
        return y + 26f;
    }

    private float Block(string title, List<string> blockLines, float y, float width)
    {
        y = Heading(title, y, width);
        foreach (var line in blockLines)
            y = Line(line, y, width);
        return y + 8f;
    }

    private float Card(AwayCard card, float y, float width)
    {
        Widgets.Label(new Rect(0f, y, width, 24f), card.Title);
        y += 24f;
        foreach (var line in card.Lines)
            y = Line(line, y, width);
        return y + 6f;
    }

    private float LineHeight(string text, float width)
    {
        if (!Mathf.Approximately(width, measuredWidth))
        {
            lineHeights.Clear();
            measuredWidth = width;
        }

        if (!lineHeights.TryGetValue(text, out var h))
            lineHeights[text] = h = Text.CalcHeight(text, width - 16f);
        return h;
    }

    private float Line(string text, float y, float width)
    {
        var h = LineHeight(text, width);
        Widgets.Label(new Rect(16f, y, width - 16f, h), text);
        return y + h;
    }

    private float Measure(float width)
    {
        var y = 0f;
        if (serverBlock.Count > 0) y = MeasureBlock(serverBlock, y, width);
        if (data.Own.Count > 0) y = MeasureBlock(data.Own, y, width);
        if (data.Cards.Count > 0)
        {
            y += 26f;
            foreach (var card in data.Cards)
            {
                y += 24f;
                foreach (var line in card.Lines) y += LineHeight(line, width);
                y += 6f;
            }
        }

        return y;
    }

    private float MeasureBlock(List<string> blockLines, float y, float width)
    {
        y += 26f;
        foreach (var line in blockLines) y += LineHeight(line, width);
        return y + 8f;
    }
}
