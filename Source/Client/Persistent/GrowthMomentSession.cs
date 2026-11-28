using System.Collections.Generic;
using System.Linq;
using Multiplayer.API;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Persistent;

public class GrowthMomentSession(Map map) : ExposableSession(null), ITickingSession
{
    // The child may have moved to another map, so look on every map. Sessions the child left (removed by their map's
    // next tick) are skipped, so a new session can be created where the child is now.
    public static GrowthMomentSession GetSessionFor(Pawn pawn)
    {
        if (pawn == null) return null;

        foreach (var m in Find.Maps)
            if (m.MpComp()?.sessionManager.GetFirstOfType<GrowthMomentSession>(sess => sess.Pawn == pawn && sess.IsActive) is { } session)
                return session;

        return null;
    }

    // There isn't a trait selected.
    public const int NullTraitIdx = -1; // intentionally the same as the "not found" return value for IndexOf

    // There's a chance to have a trait choice of "No Trait". It's represented by this
    public const int NoTraitTraitIdx = -2;

    // Stored explicitly: the session is ticked by and pauses this map, even if the child leaves it
    private Map map = map;
    private ChoiceLetter_GrowthMoment letter;
    public Pawn Pawn => letter?.pawn;
    public int traitIdx = NullTraitIdx;
    public List<int> passionIndexes = [];
    public bool uiDirty; // if true, received or sent an update

    public static GrowthMomentSession Create(ChoiceLetter_GrowthMoment letter) => new(letter.pawn.MapHeld)
    {
        letter = letter
    };

    // LetterWithTimeout.LastTickBeforeTimeout adjusted to use the map's time instead of Find.TickManager.TicksGame
    private bool AtTimeout => letter.TimeoutActive && letter.disappearAtTick <= map.AsyncTime().mapTicks + 1;

    public override bool IsCurrentlyPausing(Map map) => this.map == map && IsActive && AtTimeout;

    // Also checked right after loading, when pawns aren't spawned yet, so it mustn't depend on the child's map
    public override bool IsSessionValid => map != null && Pawn != null && !letter.ArchiveView;

    // The child leaving the map (or dying) ends the session, the letter's timeout handles the rest.
    // MapHeld: the child can be on the map without being spawned (growth vat, carried, in a shuttle).
    // A child that left the player factions (banished, sold) ends the session too. Only the child's players get the
    // window, so a session that nobody can answer must not pause the map.
    private bool IsActive => IsSessionValid && !Pawn.Dead && Pawn.MapHeld == map && Pawn.Faction is { IsPlayer: true };

    public override FloatMenuOption GetBlockingWindowOptions(ColonistBar.Entry entry)
    {
        // Another faction's player with a pawn on the child's map mustn't choose the child's traits
        if (Map != entry.map || !IsActive || !IsLocalPlayersChild) return null;
        return new FloatMenuOption("MpGrowthMomentSession".Translate(Pawn.Name.ToStringShort), OpenWindow);
    }

    public override Map Map => map;

    // Windows are only for the players of the child's faction
    private bool IsLocalPlayersChild => Pawn?.Faction == Multiplayer.RealPlayerFaction;

    // v0.1.1: the window is only offered to the child's players, but a modified client can send the synced commands
    // directly. A command runs under its issuer's faction on every client: AsyncTimeComp and AsyncWorldTimeComp push
    // cmd.GetFaction(), which the server takes from the sending player, so Faction.OfPlayer is the issuer's faction
    // here. Every client refuses the same commands. Without multifaction there is one player faction and every
    // command passes. Each synced entry point that changes the choices or ends the moment calls this first.
    public static bool IssuerMayChoose(Pawn child)
    {
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true }) return true;

        var issuer = Faction.OfPlayer;
        if (child?.Faction == issuer) return true;

        Log.Warning($"Growth moment: refused a command for {child?.Name?.ToStringShort ?? "no child"} from faction " +
                    $"{issuer?.loadID.ToString() ?? "none"}, the child's faction is {child?.Faction?.loadID.ToString() ?? "none"}.");
        return false;
    }

    // The cancel of the letter's synced MakeChoices (SyncDelegates.InitChoiceLetters)
    public static bool RefusesLetterCommand(object target) =>
        !IssuerMayChoose((target as ChoiceLetter_GrowthMoment)?.pawn);

    // The indexes come from another client's command (SEC1 N5). Every client drops what does not index the letter's
    // choices, which TryAddSession drew on every client: an unknown trait becomes no choice, and an unknown or repeated
    // passion is left out. The indexes only drive the window, so this changes no simulation state.
    [SyncMethod]
    public void UpdateChoices(int traitIdx, List<int> passionIndexes)
    {
        if (!IssuerMayChoose(Pawn)) return;

        var traitCount = letter?.traitChoices?.Count ?? 0;
        var passionCount = letter?.passionChoices?.Count ?? 0;
        this.traitIdx = traitIdx == NoTraitTraitIdx || (traitIdx >= 0 && traitIdx < traitCount) ? traitIdx : NullTraitIdx;
        this.passionIndexes = (passionIndexes ?? Enumerable.Empty<int>()).Where(i => i >= 0 && i < passionCount).Distinct().ToList();
        this.uiDirty = true;
    }

    public void OpenWindow()
    {
        if (!IsActive) return;
        letter.TrySetChoices();
        var window = new GrowthMomentWindow(letter.text, letter);
        Find.WindowStack.Add(window);
    }

    public void Tick()
    {
        if (!IsActive) map.MpComp().sessionManager.RemoveSession(this);
        else if (AtTimeout && IsLocalPlayersChild)
            // Runs in the map tick on the child's players' clients only
            using (LocalOnlyScope.Enter())
                OpenWindow();
    }

    // UI only: reopen the window if it was closed while the map waits for the choice
    public void ReopenIfWaiting()
    {
        if (IsActive && AtTimeout && IsLocalPlayersChild)
            OpenWindow();
    }

    public override void ExposeData()
    {
        base.ExposeData();

        Scribe_References.Look(ref letter, "pawn");
        Scribe_Values.Look(ref traitIdx, "traitIdx");
        Scribe_Collections.Look(ref passionIndexes, "passionIndexes", LookMode.Value);
    }

    // No issuer check: the letter stack calls this in the simulation (ReceiveLetterPatch), where Faction.OfPlayer is
    // the ticking context. It adds the session every client already adds for the letter and draws the seeded choices.
    // It changes no choice and ends no moment.
    [SyncMethod]
    public static GrowthMomentSession TryAddSession(ChoiceLetter_GrowthMoment letter)
    {
        if (letter.ArchiveView) return null;
        var pawn = letter.pawn;
        // Only children on a map can have a session (it pauses and is ticked by that map)
        if (pawn?.MapHeld == null || pawn.Dead) return null;
        var sessionManager = pawn.MapHeld.MpComp().sessionManager;
        var sess = sessionManager.GetFirstOfType<GrowthMomentSession>(sess => sess.Pawn == pawn);
        if (sess == null)
        {
            sess = Create(letter);
            if (!sessionManager.AddSession(sess))
            {
                // Shouldn't happen if the session doesn't exist already, show an error just in case
                Log.Error(
                    $"Failed trying to created a session of type {nameof(GrowthMomentSession)} - prior session did not exist and creating session failed.");
                return null;
            }

            // Generate the options now on every client. Otherwise they'd only be generated by clients
            // opening the window, at different times and so possibly from a different pawn state.
            letter.TrySetChoices();
        }

        return sess;
    }
}

public class GrowthMomentWindow : Dialog_GrowthMomentChoices
{
#nullable enable
    public GrowthMomentSession? Session => GrowthMomentSession.GetSessionFor(letter.pawn);

    public GrowthMomentWindow(TaggedString text, ChoiceLetter_GrowthMoment letter) : base(text, letter) =>
        UpdateChoicesFromSession();

    // 6: max number of available passions in vanilla rimworld
    private static List<SkillDef> tmpChosenPassions = new(capacity: 6);

    public override void DoWindowContents(Rect inRect)
    {
        var session = Session;
        if (session == null || letter.pawn.DestroyedOrNull())
        {
            Close();
            return;
        }

        if (session.uiDirty) UpdateChoicesFromSession();

        var prevChosenTrait = chosenTrait;
        chosenPassions.CopyToList(tmpChosenPassions);
        base.DoWindowContents(inRect);
        if (chosenTrait != prevChosenTrait || !tmpChosenPassions.SequenceEqual(chosenPassions))
        {
            var traitIdx = chosenTrait == ChoiceLetter_GrowthMoment.NoTrait
                ? GrowthMomentSession.NoTraitTraitIdx
                : letter.traitChoices.IndexOf(chosenTrait);
            var passionIndexes = chosenPassions.Select(passion => letter.passionChoices.IndexOf(passion)).ToList();
            session.UpdateChoices(traitIdx, passionIndexes);
        }
    }

    private void UpdateChoicesFromSession()
    {
        var session = Session;
        if (session == null) return;
        // A saved session may hold an index this letter's choices do not have: it reads as no choice.
        var traits = letter.traitChoices;
        var passions = letter.passionChoices;
        chosenTrait = session.traitIdx switch
        {
            GrowthMomentSession.NoTraitTraitIdx => ChoiceLetter_GrowthMoment.NoTrait,
            var i when traits != null && i >= 0 && i < traits.Count => traits[i],
            _ => null
        };

        chosenPassions.Clear();
        if (session.passionIndexes != null && passions != null)
            foreach (var passionIdx in session.passionIndexes)
                if (passionIdx >= 0 && passionIdx < passions.Count)
                    chosenPassions.Add(passions[passionIdx]);

        session.uiDirty = false;
    }

    public override void PostClose()
    {
        base.PostClose();
        // Don't tick the session from here, UI code mustn't change the simulation
        Session?.ReopenIfWaiting();
    }

    [MpPrefix(typeof(LetterStack), nameof(LetterStack.ReceiveLetter),
        [typeof(Letter), typeof(string), typeof(int), typeof(bool)])]
    static void ReceiveLetterPatch(Letter let, int delayTicks)
    {
        if (Multiplayer.Client == null || delayTicks != 0) return;
        if (let is ChoiceLetter_GrowthMoment letterGrowth) GrowthMomentSession.TryAddSession(letterGrowth);
    }

    [MpPrefix(typeof(WindowStack), nameof(WindowStack.Add), [typeof(Window)])]
    static bool WindowStackAddPatch(ref Window window)
    {
        if (Multiplayer.Client == null || window is not Dialog_GrowthMomentChoices dialog ||
            dialog.letter.ArchiveView || window is GrowthMomentWindow)
            return true;

        if (GrowthMomentSession.GetSessionFor(dialog.letter.pawn) is { } session)
            session.OpenWindow();
        else
            OpenSessionWindow(dialog.letter);

        return false;
    }

    [MpPostfix(typeof(ChoiceLetter_GrowthMoment), nameof(ChoiceLetter_GrowthMoment.MakeChoices))]
    static void MakeChoicesPatch(ChoiceLetter_GrowthMoment __instance)
    {
        if (Multiplayer.Client == null) return;
        // The code would work fine without this patch, however, the dialog button under the colonist bar would be
        // removed only after a tick passed. Thanks to this patch, it is instant.
        if (!__instance.choiceMade) return;
        GrowthMomentSession.GetSessionFor(__instance.pawn)?.Tick();
    }

    [SyncMethod]
    static void OpenSessionWindow(ChoiceLetter_GrowthMoment letter)
    {
        if (!GrowthMomentSession.IssuerMayChoose(letter?.pawn)) return;

        var sess = GrowthMomentSession.TryAddSession(letter);
        if (Multiplayer.ExecutingCmds && TickPatch.currentExecutingCmdIssuedBySelf)
            using (LocalOnlyScope.Enter())
                sess?.OpenWindow();
    }
}
