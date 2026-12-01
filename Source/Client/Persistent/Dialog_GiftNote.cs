#nullable enable
using Multiplayer.Common.Exchange;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// S9: the small window "Add a note to the gift?". It has a text box with a live counter (GiftNoteRule.Clean, the same
/// function every client runs on the command), and three buttons. Send calls TryLaunch again with the arrival action
/// wrapped in the note action, with <see cref="proceeding"/> set so the launch prefix lets it through; the launch command
/// then stamps the real sender. Cancel keeps the pods on the pad. The window sends nothing else.
/// </summary>
public class Dialog_GiftNote : Window
{
    /// <summary>True while a button of the window calls TryLaunch, so the interface prefix opens no second window.</summary>
    public static bool proceeding;

    private readonly CompLaunchable launchable;
    private readonly PlanetTile tile;
    private readonly TransportersArrivalAction_LandInSpecificCell land;
    private readonly string recipientName;
    private string text = "";

    public override Vector2 InitialSize => new(440f, 230f);

    public Dialog_GiftNote(CompLaunchable launchable, PlanetTile tile, TransportersArrivalAction_LandInSpecificCell land,
        Faction recipient)
    {
        this.launchable = launchable;
        this.tile = tile;
        this.land = land;
        recipientName = GiftNoteRule.ColonyName(recipient.Name);
        doCloseX = false;
        closeOnClickedOutside = false;
        absorbInputAroundWindow = true;
    }

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 34f), GiftTexts.WindowTitle);
        Text.Font = GameFont.Small;

        var box = new Rect(inRect.x, inRect.y + 44f, inRect.width, 70f);
        text = Widgets.TextArea(box, text);
        if (text.Length > GiftNoteRule.MaxLength * 4)
            text = text.Substring(0, GiftNoteRule.MaxLength * 4);

        var cleaned = GiftNoteRule.Clean(text);
        if (text.Length == 0)
        {
            GUI.color = Color.grey;
            Widgets.Label(box.ContractedBy(4f), string.Format(GiftTexts.Hint, recipientName));
            GUI.color = Color.white;
        }

        Text.Anchor = TextAnchor.MiddleRight;
        Widgets.Label(new Rect(inRect.x, inRect.y + 116f, inRect.width, 22f), cleaned.Length + "/" + GiftNoteRule.MaxLength);
        Text.Anchor = TextAnchor.UpperLeft;

        var y = inRect.yMax - 36f;
        var width = (inRect.width - 20f) / 3f;
        if (Widgets.ButtonText(new Rect(inRect.x, y, width, 36f), GiftTexts.SendWithNote, active: cleaned.Length > 0))
            Send(cleaned);
        if (Widgets.ButtonText(new Rect(inRect.x + width + 10f, y, width, 36f), GiftTexts.SendWithoutNote))
            Send("");
        if (Widgets.ButtonText(new Rect(inRect.x + 2 * (width + 10f), y, width, 36f), GiftTexts.Cancel))
            Close();
    }

    // The sender of the wrapped action is the local colony for show only: the launch command stamps the real one.
    private void Send(string note)
    {
        Close();
        proceeding = true;
        try
        {
            var wrapped = new TransportersArrivalAction_LandWithNote(land.mapParent, land.cell, land.rotation,
                land.landInShuttle, Multiplayer.RealPlayerFaction.loadID, note);
            launchable.TryLaunch(tile, wrapped);
        }
        finally
        {
            proceeding = false;
        }
    }
}
