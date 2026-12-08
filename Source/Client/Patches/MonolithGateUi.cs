#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Persistent;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;
using RimWorld;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Patches;

// The interface of the void monolith's owner gate (v0.1.3 plan-monolith-end, Task G3). Another colony sees the monolith's
// windows, gizmos and float options and cannot press them: each is drawn greyed with MonolithTexts.NotYourMonolith, the same
// text source as the gate's refusal. This file only draws. It writes no saved field for longer than one draw (a dialog option's
// disabled flag is set for the draw and put back in a finalizer), changes no simulation state and sends nothing; the verdict
// reads the local player's own colony, which is a fact of the interface only. The synced gates of MonolithGates.cs decide
// the same question for a command, from the command's own faction.
//
// A dialog is judged by the owner of its own map, the owner the click gate judges by; where no colony owns the map nothing is
// greyed, because the click is allowed (MonolithDialogs.ClickAllowed).
//
// A gate that failed to apply greys nothing: the interface says closed only where the command is closed
// (MonolithGateState). A UI patch that failed to apply leaves the button looking open while the command still refuses it.

/// <summary>Which colony the local player is in, against the monolith's owner. Interface only.</summary>
internal static class MonolithUi
{
    private static int frame = -1;
    private static bool notOwner;
    private static string reason = MonolithTexts.NotYourMonolith;

    // One dialog map per frame is enough: a window draws every option of one dialog
    private static int dialogFrame = -1;
    private static object? dialogMap;
    private static bool dialogNotOwner;

    /// <summary>
    /// The cheap test every helper of this file runs first: a game without a client or without multifaction has no owner
    /// gate, so it reads nothing else (no anomaly state, no icon, no walk over the maps' dialogs).
    /// </summary>
    internal static bool Applies() => Multiplayer.Client != null && SessionIssuer.Applies;

    private static int LocalFactionId() => Multiplayer.RealPlayerFaction?.loadID ?? ScheduledCommand.NoFaction;

    /// <summary>
    /// True in a multifaction game when the local player's real colony is not the monolith's owner (or there is no owner).
    /// The command gates refuse everyone in that case, so the gizmos and options of the monolith and its comps say closed.
    /// Cached for one frame: the owner is read from the map's pawns, and a window asks for each option and gizmo. The local
    /// colony is null while the client's faction is still loading: that is no colony, so nothing is open.
    /// </summary>
    internal static bool NotOwner()
    {
        if (!Applies()) return false;

        var now = Time.frameCount;
        if (now != frame)
        {
            frame = now;
            var real = PlayerFactions.AllReal().Select(f => f.loadID).ToList();
            var owner = MonolithOwner.Faction();
            notOwner = !MonolithGate.Allows(owner?.loadID, LocalFactionId(), real);
            reason = owner == null && !MonolithOwner.Exists() ? MonolithTexts.NoMonolith : MonolithTexts.NotYourMonolith;
        }

        return notOwner;
    }

    /// <summary>The reason text of a grey from <see cref="NotOwner"/>: no monolith, or a monolith of another colony.</summary>
    internal static string Reason => reason;

    /// <summary>
    /// Whether the local colony is not the owner of the dialog's map (<see cref="MonolithDialogs.OwnerOf"/>, the owner the
    /// click gate judges by). False when no colony owns the map: the gate lets that click through and nothing is greyed.
    /// </summary>
    internal static bool NotOwnerOfDialog(PersistentDialog dialog)
    {
        if (!Applies()) return false;

        var now = Time.frameCount;
        if (now != dialogFrame || !ReferenceEquals(dialogMap, dialog.map))
        {
            dialogFrame = now;
            dialogMap = dialog.map;
            var owner = MonolithDialogs.OwnerOf(dialog);
            dialogNotOwner = owner != null && !MonolithGate.Allows(owner.loadID, LocalFactionId(),
                PlayerFactions.AllReal().Select(f => f.loadID).ToList());
        }

        return dialogNotOwner;
    }

    // The owner test comes before the which test: a game that has no owner gate asks nothing of the gizmo
    internal static IEnumerable<Gizmo> GreyGizmos(IEnumerable<Gizmo> gizmos, bool gateApplied, Func<Gizmo, bool> which)
    {
        foreach (var gizmo in gizmos)
        {
            // A command that is already disabled keeps its own reason
            if (gateApplied && NotOwner() && gizmo is Command { Disabled: false } command && which(gizmo))
                command.Disable(Reason);

            yield return gizmo;
        }
    }

    internal static IEnumerable<FloatMenuOption> GreyOptions(IEnumerable<FloatMenuOption> options, bool gateApplied,
        Func<FloatMenuOption, bool> which)
    {
        foreach (var option in options)
        {
            if (gateApplied && NotOwner() && !option.Disabled && which(option))
            {
                option.Disabled = true;
                option.Label = option.Label + " (" + Reason.UncapitalizeFirst().TrimEnd('.') + ")";
            }

            yield return option;
        }
    }

    // The dev gizmos of the comps stay as they are (dev tools)
    internal static bool IsPlayerCommand(Gizmo gizmo) =>
        !(gizmo is Command command && command.defaultLabel != null && command.defaultLabel.StartsWith("DEV:"));
}

/// <summary>
/// The monolith dialogs this client closed while it was not their owner. Client local and never saved or sent: the dialog
/// stays in the map's saved list for the owner's players, and only ForceShowDialogs on this screen skips it.
/// </summary>
/// <remarks>
/// Another colony's player who views the owner's map sees every option greyed and cannot answer, but the window would come
/// back every frame (ForceShowDialogs adds the first of the map's dialogs again, and a dialog window pauses and absorbs input
/// around it). The player closes it for themselves instead, and it stays closed for them for as long as it exists: they
/// cannot answer it, so showing it again after a map switch would only lock them again. It comes back for a player who
/// becomes its owner, and it is forgotten when the dialog is gone or the game is left.
/// </remarks>
internal static class MonolithPins
{
    private static readonly HashSet<int> closed = new HashSet<int>();
    private static object? game;

    // The set belongs to one running game: a new game (a join after leaving) starts empty, whatever ids it uses
    private static void Bind(object? current)
    {
        if (ReferenceEquals(game, current)) return;

        closed.Clear();
        game = current;
    }

    // The dialogs this client may close for itself: the monolith's, greyed for it
    private static bool Pinnable(PersistentDialog dialog) =>
        MonolithUi.Applies() && MonolithGateState.Dialogs && MonolithDialogs.IsMonolithDialog(dialog) &&
        MonolithUi.NotOwnerOfDialog(dialog);

    /// <summary>The window of the dialog was closed in the interface: remember it if this client cannot answer it.</summary>
    internal static void Closed(object? current, PersistentDialog dialog)
    {
        if (!MonolithUi.Applies()) return;

        Bind(current);
        if (Pinnable(dialog)) closed.Add(dialog.id);
    }

    /// <summary>
    /// The first of the map's dialogs this client has not closed, or null. The set forgets the dialogs that no map holds
    /// any more (<paramref name="all"/> lists every map's) and those this client can now answer or that are no longer greyed
    /// for it.
    /// </summary>
    internal static PersistentDialog? First(object? current, IReadOnlyList<PersistentDialog> onMap, Func<IEnumerable<PersistentDialog>> all)
    {
        Bind(current);

        if (closed.Count > 0)
        {
            var keep = new HashSet<int>(all().Where(Pinnable).Select(d => d.id));
            closed.RemoveWhere(id => !keep.Contains(id));
        }

        foreach (var dialog in onMap)
            if (!closed.Contains(dialog.id))
                return dialog;

        return null;
    }
}

// The window of a persistent dialog closed in the interface (the close button or Escape). A synced close is the owner's answer
// and is handled where it was (WindowStackTryRemove); this only notes what this client closed for itself.
[HarmonyPatch]
static class MonolithDialogClosePin
{
    static MethodBase? TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(WindowStack), nameof(WindowStack.TryRemove), new[] { typeof(Window), typeof(bool) });

    static bool Prepare() => MonolithGates.Prepared(nameof(MonolithDialogClosePin), TargetMethod,
        m => m is MethodInfo { ReturnType: var r } && r == typeof(bool), "WindowStack.TryRemove(Window, bool)");

    static void Postfix(Window window, bool __result)
    {
        if (!__result || !Multiplayer.InInterface) return;

        var dialog = PersistentDialog.FindDialog(window);
        if (dialog != null) MonolithPins.Closed(Multiplayer.game, dialog);
    }
}

/// <summary>What a draw changed on a dialog option, so the finalizer puts exactly that back.</summary>
internal struct OptionGrey
{
    internal bool applied;
    internal bool disabled;
    internal string? reason;
}

internal static class MonolithOptionGrey
{
    private static bool failureLogged;

    /// <summary>
    /// For a monolith dialog read by another colony: disables the option for this draw. An option that is already disabled is
    /// left as it is.
    /// </summary>
    internal static OptionGrey Begin(DiaOption option)
    {
        var state = default(OptionGrey);
        if (!MonolithGateState.Dialogs || option.disabled) return state;
        if (!MonolithUi.Applies()) return state;

        // A draw never throws from this prefix: a failed verdict leaves the option as it is, logged once
        try
        {
            var dialog = option.dialog == null ? null : PersistentDialog.FindDialog(option.dialog);
            if (dialog == null || !MonolithDialogs.IsMonolithDialog(dialog)) return state;
            if (!MonolithUi.NotOwnerOfDialog(dialog)) return state;
        }
        catch (Exception e)
        {
            if (!failureLogged)
            {
                failureLogged = true;
                Log.Error("Void monolith: the dialog grey failed and is skipped: " + e.Message);
            }

            return state;
        }

        state.applied = true;
        state.disabled = option.disabled;
        state.reason = option.disabledReason;
        option.disabled = true;
        option.disabledReason = MonolithTexts.NotYourMonolith;
        return state;
    }

    internal static void End(DiaOption option, OptionGrey state)
    {
        if (!state.applied) return;
        option.disabled = state.disabled;
        option.disabledReason = state.reason;
    }
}

// The window: every option of a monolith dialog is drawn disabled with the reason for another colony. The window itself stays
// open so that colony can read it. PersistentDialog saves disabled and disabledReason, so the draw puts both back.
[HarmonyPatch]
static class MonolithDialogOptionsGrey
{
    static MethodBase? TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(DiaOption), nameof(DiaOption.OptOnGUI), new[] { typeof(Rect), typeof(bool) });

    static bool Prepare() => MonolithGates.Prepared(nameof(MonolithDialogOptionsGrey), TargetMethod,
        m => m is MethodInfo { ReturnType: var r } && r == typeof(float), "DiaOption.OptOnGUI(Rect, bool)");

    static void Prefix(DiaOption __instance, out OptionGrey __state) => __state = MonolithOptionGrey.Begin(__instance);

    static void Finalizer(DiaOption __instance, OptionGrey __state) => MonolithOptionGrey.End(__instance, __state);
}

// The monolith's Activate (and Investigate) gizmo
[HarmonyPatch]
static class MonolithGizmosGrey
{
    static MethodBase? TargetMethod() => AccessTools.DeclaredMethod(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetGizmos));

    static bool Prepare() => MonolithGates.Prepared(nameof(MonolithGizmosGrey), TargetMethod,
        m => m is MethodInfo { ReturnType: var r } && r == typeof(IEnumerable<Gizmo>), "Building_VoidMonolith.GetGizmos");

    static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Building_VoidMonolith __instance) =>
        MonolithUi.GreyGizmos(__result, MonolithGateState.Monolith, g => MonolithActivation.IsActivateGizmo(g, __instance));
}

// The monolith's Activate and Investigate float options
[HarmonyPatch]
static class MonolithOptionsGrey
{
    static MethodBase? TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions));

    static bool Prepare() => MonolithGates.Prepared(nameof(MonolithOptionsGrey), TargetMethod,
        m => m is MethodInfo { ReturnType: var r } && r == typeof(IEnumerable<FloatMenuOption>), "Building_VoidMonolith.GetFloatMenuOptions");

    static IEnumerable<FloatMenuOption> Postfix(IEnumerable<FloatMenuOption> __result, Building_VoidMonolith __instance) =>
        MonolithUi.GreyOptions(__result, MonolithGateState.Monolith, o => MonolithActivation.IsActivateOption(o, __instance));
}

// The gizmos of the structures, the node and the gleaming monolith. The three override CompGetGizmosExtra in CompVoidStructure
// (the gleaming comp inherits it) and CompVoidNode, and each calls the base comp's gizmos.
[HarmonyPatch]
static class MonolithCompGizmosGrey
{
    static IEnumerable<MethodBase?> Methods()
    {
        yield return AccessTools.DeclaredMethod(typeof(CompVoidStructure), nameof(CompVoidStructure.CompGetGizmosExtra));
        yield return AccessTools.DeclaredMethod(typeof(CompVoidNode), nameof(CompVoidNode.CompGetGizmosExtra));
    }

    static IEnumerable<MethodBase> TargetMethods() => Methods().Select(m => m!);

    // Both or none
    static bool Prepare() => MonolithGates.Prepared(nameof(MonolithCompGizmosGrey),
        () => Methods().All(m => m != null) ? Methods().First() : null,
        _ => Methods().All(m => m is MethodInfo { ReturnType: var r } && r == typeof(IEnumerable<Gizmo>)),
        "CompVoidStructure.CompGetGizmosExtra and CompVoidNode.CompGetGizmosExtra");

    static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result) =>
        MonolithUi.GreyGizmos(__result, MonolithGateState.Comps, MonolithUi.IsPlayerCommand);
}

// The float options of the same comps
[HarmonyPatch]
static class MonolithCompOptionsGrey
{
    static IEnumerable<MethodBase?> Methods()
    {
        yield return AccessTools.DeclaredMethod(typeof(CompVoidStructure), nameof(CompVoidStructure.CompFloatMenuOptions));
        yield return AccessTools.DeclaredMethod(typeof(CompVoidNode), nameof(CompVoidNode.CompFloatMenuOptions));
    }

    static IEnumerable<MethodBase> TargetMethods() => Methods().Select(m => m!);

    // Both or none
    static bool Prepare() => MonolithGates.Prepared(nameof(MonolithCompOptionsGrey),
        () => Methods().All(m => m != null) ? Methods().First() : null,
        _ => Methods().All(m => m is MethodInfo { ReturnType: var r } && r == typeof(IEnumerable<FloatMenuOption>)),
        "CompVoidStructure.CompFloatMenuOptions and CompVoidNode.CompFloatMenuOptions");

    static IEnumerable<FloatMenuOption> Postfix(IEnumerable<FloatMenuOption> __result) =>
        MonolithUi.GreyOptions(__result, MonolithGateState.Comps, _ => true);
}
