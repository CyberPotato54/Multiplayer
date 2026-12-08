#nullable enable
using Multiplayer.Common.Multifaction;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The colony difficulty window: the game's own storyteller and difficulty picker, drawn on a working copy of the target's
/// storyteller, never on the live one. Nothing changes for anyone until Apply sends the one synced command. The window only
/// draws: its draft is its own, the live objects are read and never written, and the picker is drawn with sync switched off so
/// that its own calls (the synced <c>Difficulty.CopyFrom</c> of "Set to standard playstyle") run on the draft instead of being
/// sent. The world-wide dials are taken back onto the draft after every draw, so the picker cannot change them here.
/// </summary>
public class ColonyDifficultyWindow : Window
{
    private readonly Faction? target;
    private readonly bool admin;
    private readonly Listing_Standard infoListing = new Listing_Standard();

    private StorytellerDef draftDef = null!;
    private DifficultyDef draftDifficultyDef = null!;
    private Difficulty draftValues = null!;

    // The window that is drawing the picker right now, null at any other time. The patch of the "Reset..." menu reads
    // it.
    private static ColonyDifficultyWindow? drawing;

    /// <summary>True while a colony window draws the picker and <paramref name="values"/> is its draft.</summary>
    public static bool IsDrawingDraft(Difficulty values) =>
        drawing != null && ReferenceEquals(drawing.draftValues, values);

    /// <summary>The window drawing now (see <see cref="IsDrawingDraft"/>); the reset menu acts through it.</summary>
    public static ColonyDifficultyWindow? Drawing => drawing;

    /// <summary>The picker's "Reset..." option: the draft takes the def's values, with sync off.</summary>
    public void ResetDraftTo(DifficultyDef def) => DraftSync.Run(() => { draftValues.CopyFrom(def); return 0; });

    // The live objects the draft was made from; when one of them is replaced (a colony-mate applied, an admin changed the colony)
    // the draft is stale.
    private DraftBasis basis;

    /// <summary>The target is the viewer's own colony; an admin's window may name any colony or the world default (the spectator).</summary>
    public static void Open(Faction? target, bool admin = false)
    {
        if (!ColonyDifficulty.MultifactionOn()) return;

        var existing = Find.WindowStack.WindowOfType<ColonyDifficultyWindow>();
        if (existing != null)
        {
            if (existing.target == target && existing.admin == admin) return;
            existing.Close();
        }

        Find.WindowStack.Add(new ColonyDifficultyWindow(target, admin));
    }

    private ColonyDifficultyWindow(Faction? target, bool admin)
    {
        this.target = target;
        this.admin = admin;
        doCloseX = true;
        forcePause = false;
        absorbInputAroundWindow = false;
        closeOnClickedOutside = false;
        draggable = true;
        ResetDraft();
    }

    public override Vector2 InitialSize => new Vector2(Mathf.Min(1000f, UI.screenWidth), Mathf.Min(720f, UI.screenHeight - 35f));

    public override void PreOpen()
    {
        base.PreOpen();
        StorytellerUI.ResetStorytellerSelectionInterface();
    }

    // The target's storyteller as synced state holds it. Read only.
    private Storyteller? LiveStoryteller()
    {
        var world = Multiplayer.WorldComp;
        return target != null && world.factionData.TryGetValue(target.loadID, out var data) ? data.storyteller : null;
    }

    private void ResetDraft()
    {
        var current = LiveStoryteller();
        if (current == null) return;

        draftDef = current.def;
        draftDifficultyDef = current.difficultyDef;
        // The build calls the synced Difficulty.CopyFrom (new Difficulty(def)): with sync on it would be skipped and sent.
        draftValues = DraftSync.Run(() => DifficultyCopy.Of(current.difficulty, current.difficultyDef));
        basis = new DraftBasis(current.def, current.difficultyDef, current.difficulty);
    }

    private bool Differs(Storyteller current) =>
        draftDef != current.def || draftDifficultyDef != current.difficultyDef ||
        !DifficultyNormalizer.Equal(draftValues, current.difficulty);

    public override void DoWindowContents(Rect inRect)
    {
        var current = LiveStoryteller();
        var verdict = ColonyDifficulty.ViewerVerdict(target, admin);
        var isWorldDefault = target != null && target == Multiplayer.WorldComp.spectatorFaction;

        var y = inRect.y;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(inRect.x, y, inRect.width, 36f), ColonyDifficultyTexts.Title);
        y += 40f;
        Text.Font = GameFont.Small;

        // A viewer without a colony (the spectator, or no data): the reason and no picker.
        if (current == null || verdict.Reason == ColonyDifficultyTexts.NotAColony)
        {
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 60f), ColonyDifficultyTexts.NotAColony);
            return;
        }

        var intro = isWorldDefault
            ? ColonyDifficultyTexts.WorldDefaultNoteFor(ColonyDifficulty.Summary(current))
            : ColonyDifficultyTexts.Intro;
        y = DrawParagraph(inRect, y, intro, Color.white);
        if (!isWorldDefault)
        {
            y = DrawParagraph(inRect, y, ColonyDifficultyTexts.PinnedNote, Color.gray);
            y = DrawParagraph(inRect, y, ColonyDifficultyTexts.WorldWideLine(draftValues.classicMortars), Color.gray);
        }

        var stale = basis.IsStale(current.def, current.difficultyDef, current.difficulty);
        var buttonsY = inRect.yMax - 36f;
        var reasonHeight = 40f;
        var picker = new Rect(inRect.x, y + 4f, inRect.width, buttonsY - reasonHeight - y - 8f);

        // The picker edits the draft. Its synced calls must run here, not be sent: sync is off while it draws.
        var dontSyncBefore = Multiplayer.dontSync;
        Multiplayer.dontSync = true;
        try
        {
            drawing = this;

            // The picker lists and details only the defs that are listed. The colony's own current def is offered
            // even when it is hidden (the command accepts it), by listing it for the length of this draw only;
            // nothing else reads the flag.  This writes the game's shared def data from the interface, and it is safe
            // only because of one invariant: no simulation code runs between the write and the restore. The write and
            // the restore are one call of RaisedFlag.Run, which restores in a finally (also when the draw throws,
            // such as the game's ExitGUIException). The draw and every command or tick run on the one main thread,
            // one after the other, and a float menu or window the picker opens is only queued, not run inline. The
            // only reader of the flag in the fork's simulation code is the command check
            // ColonyDifficultyChecks.Problem, and commands never run during a draw. A new reader of listVisible would
            // break that reasoning: ColonyDifficultyUiTest fails for it, so read this comment first. (A transpiler on
            // the picker would write nothing, but it is a new way to break on a game update or beside a mod that
            // patches the picker.)
            var shown = current.def;
            if (shown != null && !shown.listVisible)
                RaisedFlag.Run(() => shown.listVisible, v => shown.listVisible = v, () =>
                {
                    StorytellerUI.DrawStorytellerSelectionInterface(picker, ref draftDef, ref draftDifficultyDef, ref draftValues, infoListing);
                    return 0;
                });
            else
                StorytellerUI.DrawStorytellerSelectionInterface(picker, ref draftDef, ref draftDifficultyDef, ref draftValues, infoListing);
        }
        finally
        {
            drawing = null;
            Multiplayer.dontSync = dontSyncBefore;
        }

        // The world-wide dials follow the world: whatever the picker did to them, the draft takes the current value back.
        // (The world default itself is edited by an admin, so its dials are free.)
        if (!isWorldDefault)
            ColonyDifficulty.PinWorldWideDials(draftValues, current.difficulty);

        var differs = Differs(current);
        var canApply = verdict.Allowed && differs && !stale;
        var reason = !verdict.Allowed ? verdict.Reason : stale ? ColonyDifficultyTexts.ChangedElsewhere
            : !differs ? ColonyDifficultyTexts.NothingChanged : "";

        if (reason.Length > 0)
        {
            var old = GUI.color;
            GUI.color = verdict.Allowed ? Color.gray : new Color(1f, 0.6f, 0.5f);
            Widgets.Label(new Rect(inRect.x, buttonsY - reasonHeight, inRect.width, reasonHeight), reason);
            GUI.color = old;
        }

        var applyRect = new Rect(inRect.x, buttonsY, 240f, 32f);
        var applyLabel = ColonyDifficultyTexts.ApplyLabel(target!.Name);
        if (Widgets.ButtonText(applyRect, applyLabel, active: canApply) && canApply)
        {
            if (admin)
                ColonyDifficulty.AdminApply(target, draftDef, draftDifficultyDef, draftValues);
            else
                ColonyDifficulty.Apply(target, draftDef, draftDifficultyDef, draftValues);
            Close();
            return;
        }

        if (reason.Length > 0)
            TooltipHandler.TipRegion(applyRect, reason);

        if (Widgets.ButtonText(new Rect(applyRect.xMax + 12f, buttonsY, 180f, 32f), ColonyDifficultyTexts.ResetButton))
            ResetDraft();
    }

    // A wrapped paragraph; returns the y below it.
    private static float DrawParagraph(Rect inRect, float y, string text, Color color)
    {
        var height = Text.CalcHeight(text, inRect.width);
        var old = GUI.color;
        GUI.color = color;
        Widgets.Label(new Rect(inRect.x, y, inRect.width, height), text);
        GUI.color = old;
        return y + height + 4f;
    }
}
