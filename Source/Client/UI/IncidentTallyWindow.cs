#nullable enable
using Multiplayer.Client.Factions;
using UnityEngine;
using Verse;

namespace Multiplayer.Client;

public class IncidentTallyWindow : Window
{
    private Vector2 scroll;
    private float contentHeight = 100f;

    public override Vector2 InitialSize => new(900f, 520f);

    public IncidentTallyWindow()
    {
        doCloseX = true;
        closeOnClickedOutside = false;
        absorbInputAroundWindow = false;
        draggable = true;
        resizeable = true;
    }

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width - 120f, 32f), "Incident tally");
        Text.Font = GameFont.Small;

        if (Widgets.ButtonText(new Rect(inRect.width - 100f, 0f, 90f, 28f), "Clear"))
            IncidentDiagnostics.Tally.Clear();

        var outRect = new Rect(0f, 40f, inRect.width, inRect.height - 40f);
        var text = IncidentDiagnostics.Tally.Format();
        var viewRect = new Rect(0f, 0f, outRect.width - 16f, contentHeight);
        Widgets.BeginScrollView(outRect, ref scroll, viewRect);
        contentHeight = Text.CalcHeight(text, viewRect.width);
        Widgets.Label(new Rect(0f, 0f, viewRect.width, contentHeight), text);
        Widgets.EndScrollView();
    }
}
