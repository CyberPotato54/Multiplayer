#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// A letter's choice runs once on every PC (W5 safety, lead ruling 2a). Two players can answer the same letter in one
/// latency window; the commands arrive in the same order on every PC. Each synced letter-choice registration
/// (<c>SyncDelegates.LetterChoice</c>) cancels its command when the letter is already answered and, when the command
/// runs, marks the letter answered before the choice body. Both read and write only the world comp's saved
/// <see cref="AnsweredLetters"/>, which only these commands write, so the second answer is a no-op on every PC. Neither
/// reads the letter stack, the viewed map or the local faction.
/// <para>
/// The answer rule: a synced option answers its letter when its action closes the letter, which vanilla does by removing
/// it from the letter stack in that action. Accept and reject (joiner, visitors, creep joiner), choose pawn, the ransom's
/// accept, the generic reject, the baby's colonist and slave status and the growth moment's choices answer. Only a
/// letter of a held type (<see cref="HeldOpen"/>) is marked: the generic reject on a standard or mod letter marks
/// nothing. The creep joiner's accept and reject act, and so answer, only while the pawn is spawned. The creep joiner's
/// capture leaves the letter open.
/// </para>
/// <para>
/// Only in a multifaction game. Without a client, at the main menu and in a game without multifaction nothing is read or
/// written, so the double answer within one colony stays as on dev there.
/// </para>
/// </summary>
public static class LetterAnswers
{
    // The field of a compiler-generated closure that holds the instance its lambda was created on (SyncDelegate.DelegateThis).
    private const string DelegateThis = "<>4__this";

    // The game comp and world comp are read through game?: Multiplayer.GameComp and WorldComp throw while game is null.
    internal static bool Applies => Multiplayer.Client != null && Multiplayer.game?.gameComp is { multifaction: true };

    private static AnsweredLetters? SetOrNull() => Multiplayer.game?.worldComp?.answeredLetters;

    /// <summary>
    /// The letter of a choice command's target: the target itself for a lambda on the letter class, or the closure's
    /// captured letter for a lambda that also captures a local (choose pawn). Null for anything else.
    /// </summary>
    public static Letter? LetterOf(object? target)
    {
        if (target is Letter letter) return letter;
        if (target == null) return null;

        var field = target.GetType().GetField(DelegateThis, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field?.GetValue(target) as Letter;
    }

    /// <summary>The cancel of a letter-choice command: true when its letter is already answered.</summary>
    public static bool IsAnswered(object? target)
    {
        if (!Applies) return false;

        var letter = LetterOf(target);
        return letter != null && SetOrNull()?.Contains(letter.ID) == true;
    }

    /// <summary>
    /// The pre-invoke of a letter-choice command that was not cancelled: marks its letter answered when the option
    /// answers it (<paramref name="answers"/>, every option by default). It runs on every PC, before the choice body.
    /// Only a letter of a held type is marked. Any other letter (a standard letter or a mod's letter through the generic
    /// reject) keeps the per-PC cull, so it may be gone on one PC and still resolve on another; marking it would write a
    /// different saved set on each PC.
    /// </summary>
    public static void MarkAnswered(object? target, Func<Letter, bool>? answers)
    {
        if (!Applies) return;

        var letter = LetterOf(target);
        if (letter == null || !IsHeldType(letter) || !(answers ?? AlwaysAnswers)(letter)) return;

        SetOrNull()?.Add(letter.ID);
    }

    private static bool AlwaysAnswers(Letter letter) => true;

    /// <summary>
    /// The creep joiner's capture: vanilla keeps the letter in the stack, so it stays open. A capture by one player and
    /// an accept by another therefore both run, in command order and alike on every PC.
    /// </summary>
    public static bool LeavesOpen(Letter letter) => false;

    /// <summary>
    /// The creep joiner's accept and reject: their action acts and closes the letter only while the pawn is spawned,
    /// which is synced state read before the body.
    /// </summary>
    public static bool WhilePawnSpawned(Letter letter) => letter is ChoiceLetter_AcceptCreepJoiner { pawn.Spawned: true };

    // The letter types InitChoiceLetters registers a choice on, and their subtypes. ChoiceLetter itself (the generic
    // reject) is left out: StandardLetter is a ChoiceLetter, and the generic reject changes no simulation state.
    private static readonly Type[] HeldTypes =
    {
        typeof(ChoiceLetter_AcceptJoiner), typeof(ChoiceLetter_AcceptVisitors), typeof(ChoiceLetter_RansomDemand),
        typeof(ChoiceLetter_AcceptCreepJoiner), typeof(ChoiceLetter_ChoosePawn), typeof(ChoiceLetter_BabyToChild),
        typeof(ChoiceLetter_GrowthMoment),
    };

    /// <summary>
    /// Whether the cull must keep the letter (W5 safety, lead ruling 2b). In a multifaction game a letter of a type with a
    /// synced choice stays in every archive until it is answered, so its choice command resolves on every PC alike. The
    /// vanilla rule reads the PC's own letter stack, which players change locally. This reads the letter's type and the
    /// saved answered set only; it reads no clock, since ticks differ between world and map contexts. A missing world
    /// comp holds the letter. Without a client or multifaction it holds nothing and the vanilla rule applies.
    /// <para>
    /// An unanswered choice letter that times out, and one raised before this set was saved, is never answered. The cap
    /// below bounds how many of them one archive keeps.
    /// </para>
    /// </summary>
    public static bool HeldOpen(Letter letter)
    {
        if (!Applies || !IsHeldType(letter)) return false;

        return SetOrNull()?.Contains(letter.ID) != true;
    }

    /// <summary>Whether the letter is one of the held choice types. The colonist bar badge (Q3) lists these.</summary>
    public static bool IsChoiceLetter(Letter letter) => IsHeldType(letter);

    private static bool IsHeldType(Letter letter)
    {
        foreach (var type in HeldTypes)
            if (type.IsInstanceOfType(letter))
                return true;

        return false;
    }

    /// <summary>The most held letters one archive keeps (see <see cref="CullHeldPastCap"/>).</summary>
    public const int MaxHeldPerArchive = 1000;

    /// <summary>
    /// Bounds the held letters of one archive (W5 fix round 1). Past <see cref="MaxHeldPerArchive"/>, the held letters
    /// with the lowest ids are removed until the archive holds that many again.
    /// <para>
    /// The count covers the held letters only. Every PC holds the same held letters in each archive: a letter enters it
    /// from synced code, and no PC culls a held letter. The archive's other entries differ per PC (live messages, pins,
    /// and letters culled by the vanilla rule, which reads the PC's own stack), so they are neither counted nor read
    /// here. Nothing here reads the letter stack, a pin, a clock or Rand.
    /// </para>
    /// <para>
    /// A removed letter is unanswered, so the answered set holds no entry for it. It is gone from the archive on every
    /// PC, so a later choice command for it finds no letter on any PC and is dropped everywhere. A PC that still shows
    /// it in its stack keeps a letter whose choices do nothing. Two other saved references to such a letter,
    /// GrowthMomentSession.letter and QuestPart_CreepJoinerOutcomes.letter, can resolve to null on a PC that joins
    /// after the cull while the PCs that stayed keep the object. A cap cull of a letter that is still in a PC's letter
    /// stack logs a cross-reference error at that PC's next join point.
    /// </para>
    /// </summary>
    public static void CullHeldPastCap(Archive archive)
    {
        if (!Applies) return;

        var held = new List<Letter>();
        foreach (var item in archive.ArchivablesListForReading)
            if (item is Letter letter && HeldOpen(letter))
                held.Add(letter);

        if (held.Count <= MaxHeldPerArchive) return;

        held.Sort(ById);
        for (var i = 0; i < held.Count - MaxHeldPerArchive; i++)
            archive.Remove(held[i]);
    }

    private static int ById(Letter a, Letter b) => a.ID.CompareTo(b.ID);
}

// W5 fix round 1: after a letter enters an archive, the archive keeps at most LetterAnswers.MaxHeldPerArchive held
// letters. The held count changes only when a letter is added (from synced code on every PC) or answered, so the cull
// runs at the same adds on every PC. A message add, which some PCs accept and others do not, never triggers it. When
// ArchiveAddPatch redirects the add to a colony's archive, the inner Add on that archive runs this postfix there; the
// outer call's archive does not hold the letter and is left alone. Without a client, at the main menu and in a game
// without multifaction the postfix returns before it scans the archive.
[HarmonyPatch(typeof(Archive), nameof(Archive.Add))]
static class HeldLettersStayUnderTheCap
{
    static void Postfix(Archive __instance, IArchivable archivable, bool __result)
    {
        if (__result && archivable is Letter && LetterAnswers.Applies && __instance.Contains(archivable))
            LetterAnswers.CullHeldPastCap(__instance);
    }
}

// Lead ruling 2b: Archive.CheckCullArchivables, the getter's only reader, keeps a held letter in every archive. The
// getter is the explicit interface implementation Letter.RimWorld.IArchivable.get_CanCullArchivedNow (decompile
// Verse/Letter.cs:51); no subclass overrides it. Without a client, at the main menu, while Multiplayer.game is null and
// in a game without multifaction the prefix passes through to the vanilla getter.
[HarmonyPatch]
static class UnansweredChoiceLetterStaysArchived
{
    static MethodBase TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(Letter), "RimWorld.IArchivable.get_CanCullArchivedNow");

    static bool Prefix(Letter __instance, ref bool __result)
    {
        if (!LetterAnswers.HeldOpen(__instance)) return true;

        __result = false;
        return false;
    }
}
