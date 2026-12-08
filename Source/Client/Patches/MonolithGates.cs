#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Persistent;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;
using Verse.AI;

namespace Multiplayer.Client.Patches;

// The owner gates of the void monolith's sequence (v0.1.3 plan-monolith-end, Task G2). The monolith is one per world; its
// colony is the one whose map holds it (the node's pocket map follows its source map). Only that colony's players press the
// monolith's buttons, activate its structures and answer its dialogs. Each gate refuses a command inside the synced body, so a
// modified client that sends the command anyway is refused on every client with the same verdict: the verdict reads the
// executing command's own faction id (SessionIssuer) and the saved owner of the monolith's map, never the local player, the
// camera, the selection or the ambient player faction. Without multifaction, or while no command executes, every gate passes.
//
// Each gate is a prefix before every other prefix (MpPriority.MpFirst) that only acts inside a command. The sync layer itself
// is a transpiler inside the method body, so it never runs for a refused command and no job id is taken for a refused order.
// A refusal changes nothing. Each patch checks its target in Prepare: a missing or changed target logs one error, patches
// nothing and leaves the flag in MonolithGateState false, so the interface (MonolithGateUi) does not grey what is not gated.
// Building_VoidMonolith.Activate and CompVoidNode.CompTick run in ticks and are never gated.

/// <summary>The colony that owns the void monolith.</summary>
public static class MonolithOwner
{
    /// <summary>
    /// The routing owner of the map that holds the monolith (MapRouting.OwnerOf), or null with no monolith or when the map has
    /// no real player faction. World state only.
    /// </summary>
    public static RimWorld.Faction? Faction() => MapRouting.OwnerOf(Find.Anomaly?.monolith?.MapHeld);

    /// <summary>Whether the world has a void monolith (the anomaly state's, saved). Only the words of a refusal read it.</summary>
    public static bool Exists() => Find.Anomaly?.monolith != null;
}

/// <summary>Whether each gate applied. The interface greys a button only where its command gate is in place.</summary>
internal static class MonolithGateState
{
    internal static bool DialogClick;
    internal static bool OrderActivation;
    internal static bool MonolithOrder;
    internal static bool InvestigateOption;
    internal static bool OrderedJob;
    internal static bool CompOrder;

    /// <summary>The monolith's gizmos and float options: the order, the activation, the Investigate option and the ordered job.</summary>
    internal static bool Monolith => OrderActivation && MonolithOrder && InvestigateOption && OrderedJob;

    /// <summary>The gizmos and float options of the structures, the node and the gleaming monolith comp.</summary>
    internal static bool Comps => CompOrder && OrderedJob;

    internal static bool Dialogs => DialogClick;
}

internal static class MonolithGates
{
    /// <summary>
    /// True outside a command, outside multifaction, and for the command of the monolith colony's faction. False, with one
    /// warning line, for any other faction's command.
    /// </summary>
    internal static bool Allowed()
    {
        if (!Multiplayer.ExecutingCmds) return true;
        if (!SessionIssuer.Applies || SessionIssuer.executingFactionId == null) return true;
        return SessionIssuer.Allows(MonolithOwner.Faction(), MonolithTexts.Subject);
    }

    /// <summary>
    /// The Prepare of a gate: true when its target is found and has the shape the prefix needs. Otherwise one error naming the
    /// patch, and false, so Harmony patches nothing of it. Never throws.
    /// </summary>
    internal static bool Prepared(string patch, Func<MethodBase?> find, Func<MethodBase, bool> shape, string expects)
    {
        MethodBase? target;
        try
        {
            target = find();
        }
        catch (Exception e)
        {
            Log.Error($"{patch}: finding {expects} failed, not patched: {e.Message}");
            return false;
        }

        if (target == null)
        {
            Log.Error($"{patch}: {expects} was not found, not patched");
            return false;
        }

        bool fits;
        try
        {
            fits = shape(target);
        }
        catch (Exception e)
        {
            Log.Error($"{patch}: reading {expects} failed, not patched: {e.Message}");
            return false;
        }

        if (!fits)
        {
            Log.Error($"{patch}: {target.DeclaringType}.{target.Name} is not {expects}, not patched");
            return false;
        }

        return true;
    }

    internal static bool ReturnsBool(MethodBase m) => m is MethodInfo { ReturnType: var r } && r == typeof(bool);

    internal static bool ReturnsVoid(MethodBase m) => m is MethodInfo { ReturnType: var r } && r == typeof(void);

    internal static bool HasJobParameter(MethodBase m) =>
        ReturnsBool(m) && m.GetParameters().Any(p => p.Name == "job" && p.ParameterType == typeof(Job));
}

/// <summary>The dialogs of the monolith's sequence: the level dialogs, the Investigate dialog and the node's choice.</summary>
internal static class MonolithDialogs
{
    /// <summary>
    /// A dialog is the monolith's only when it runs monolith code (<see cref="RunsMonolithCode"/>), whatever map it is on: a
    /// research, quest or comms dialog on the monolith colony's map is answered as on 0.1.2. A delegate that fails to rebuild
    /// after a load fails on every client alike, because every client reloads at a join point (AsyncWorldTimeComp queues
    /// CreateJoinPointAndUpload, which runs SaveLoad.SaveReloadAndCreateSnapshot) and a joiner loads that same snapshot, so
    /// this verdict agrees on every client (law 2). The owner is still judged by the dialog's own map (<see cref="OwnerOf"/>).
    /// </summary>
    internal static bool IsMonolithDialog(PersistentDialog dialog) => RunsMonolithCode(dialog);

    /// <summary>
    /// The colony whose players answer a monolith dialog: the routing owner of the dialog's own map (MapRouting.OwnerOf, which
    /// follows a pocket map's source chain), the same world state on every client. Null when no real colony owns the map.
    /// </summary>
    internal static RimWorld.Faction? OwnerOf(PersistentDialog dialog) => MapRouting.OwnerOf(dialog.map);

    /// <summary>
    /// The gate of PersistentDialog.Click, run inside the synced command: false only for a click of a monolith dialog by a
    /// faction that is not the owner of the dialog's map. A dialog whose map has no owner (no real colony owns it, or the
    /// monolith is gone and its map with it) is allowed, as on 0.1.2, and the interface greys nothing for it: a dialog that
    /// nobody may answer would be pinned on every screen (the window comes back every frame), which is worse than a click
    /// without an owner.
    /// </summary>
    internal static bool ClickAllowed(PersistentDialog dialog)
    {
        if (!Multiplayer.ExecutingCmds) return true;
        if (!SessionIssuer.Applies || SessionIssuer.executingFactionId == null) return true;
        if (!IsMonolithDialog(dialog)) return true;

        var owner = OwnerOf(dialog);
        if (owner == null) return true;

        return SessionIssuer.Allows(owner, MonolithTexts.Subject);
    }

    /// <summary>
    /// Whether any option of the dialog runs code of the monolith or the node: an action or late bound link whose method is
    /// declared in Building_VoidMonolith or CompVoidNode (or a closure nested in either), or whose target is one of them. It
    /// reads the delegates, which a dialog loaded from a save rebuilds the same way, so every client agrees.
    /// </summary>
    internal static bool RunsMonolithCode(PersistentDialog dialog)
    {
        var root = dialog.Dialog?.curNode;
        if (root == null) return false;

        foreach (var node in root.TraverseNodes())
            foreach (var option in node.options)
                if (BelongsToMonolith(option.action) || BelongsToMonolith(option.linkLateBind))
                    return true;

        return false;
    }

    internal static bool BelongsToMonolith(Delegate? del)
    {
        if (del == null) return false;
        return IsMonolithType(del.Method.DeclaringType) || (del.Target != null && IsMonolithType(del.Target.GetType()));
    }

    private static bool IsMonolithType(Type? type)
    {
        if (type == null) return false;
        while (type.DeclaringType != null)
            type = type.DeclaringType;
        return typeof(Building_VoidMonolith).IsAssignableFrom(type) || typeof(CompVoidNode).IsAssignableFrom(type);
    }
}

/// <summary>The jobs of the sequence: the monolith's own two, and the interaction with a structure, the node or the gleaming monolith.</summary>
internal static class MonolithJobs
{
    internal static bool IsMonolithJob(Job? job)
    {
        var def = job?.def;
        if (def == null) return false;
        if (def == JobDefOf.ActivateMonolith || def == JobDefOf.InvestigateMonolith) return true;
        return def == JobDefOf.InteractThing && IsVoidInteractable(job!.targetA.Thing);
    }

    internal static bool IsVoidInteractable(Thing? thing) =>
        thing is ThingWithComps t && (t.GetComp<CompVoidStructure>() != null || t.GetComp<CompVoidNode>() != null);

    internal static bool IsVoidComp(CompInteractable comp) => comp is CompVoidStructure || comp is CompVoidNode;
}

// Gate 1: every persistent dialog's click is this one synced method. The check comes before the version is compared, so a
// refused click does not advance it. The owner is the one of the dialog's own map (MonolithDialogs.ClickAllowed).
[HarmonyPatch]
static class MonolithDialogClickGate
{
    static MethodBase? TargetMethod() => AccessTools.DeclaredMethod(typeof(PersistentDialog), nameof(PersistentDialog.Click));

    static bool Prepare() => MonolithGateState.DialogClick = MonolithGates.Prepared(nameof(MonolithDialogClickGate), TargetMethod,
        MonolithGates.ReturnsVoid, "PersistentDialog.Click");

    [HarmonyPriority(MpPriority.MpFirst)]
    static bool Prefix(PersistentDialog __instance) => MonolithDialogs.ClickAllowed(__instance);
}

// Gate 2: Building_VoidMonolith.OrderActivation orders the activation job and may add a message; reached from the synced float
// option and from OrderForceTarget. The whole method is skipped.
[HarmonyPatch]
static class MonolithOrderActivationGate
{
    static MethodBase? TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(Building_VoidMonolith), "OrderActivation", new[] { typeof(Pawn), typeof(bool) });

    static bool Prepare() => MonolithGateState.OrderActivation = MonolithGates.Prepared(nameof(MonolithOrderActivationGate),
        TargetMethod, MonolithGates.ReturnsVoid, "Building_VoidMonolith.OrderActivation(Pawn, bool)");

    [HarmonyPriority(MpPriority.MpFirst)]
    static bool Prefix() => MonolithGates.Allowed();
}

// Gate 3: Building_VoidMonolith.OrderForceTarget (the synced targeter route of the monolith's gizmo). At level 0 it orders the
// Investigate job and sets the proximity letter's flag; above it calls OrderActivation. The plan listed only the job and
// OrderActivation; this entry covers the flag and the message of the level 0 branch.
[HarmonyPatch]
static class MonolithOrderForceTargetGate
{
    static MethodBase? TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.OrderForceTarget), new[] { typeof(LocalTargetInfo) });

    static bool Prepare() => MonolithGateState.MonolithOrder = MonolithGates.Prepared(nameof(MonolithOrderForceTargetGate),
        TargetMethod, MonolithGates.ReturnsVoid, "Building_VoidMonolith.OrderForceTarget(LocalTargetInfo)");

    [HarmonyPriority(MpPriority.MpFirst)]
    static bool Prefix() => MonolithGates.Allowed();
}

// Gate 3b: the Investigate float option (lambda 1 of GetFloatMenuOptions, synced in SyncAnomaly) orders the job and then sets
// the proximity letter's flag, which the job gate does not cover.
[HarmonyPatch]
static class MonolithInvestigateOptionGate
{
    // <GetFloatMenuOptions>b__1 in 1.6.4871; ordinal 0 is the Activate option, which calls OrderActivation
    static MethodBase? TargetMethod() =>
        MpMethodUtil.GetLambda(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions), lambdaOrdinal: 1);

    static bool Prepare() => MonolithGateState.InvestigateOption = MonolithGates.Prepared(nameof(MonolithInvestigateOptionGate),
        TargetMethod, CallsTryTakeOrderedJob, "the Investigate option of Building_VoidMonolith.GetFloatMenuOptions");

    private static bool CallsTryTakeOrderedJob(MethodBase lambda) =>
        PatchProcessor.GetOriginalInstructions(lambda).Any(i =>
            i.operand is MethodBase m && m.DeclaringType == typeof(Pawn_JobTracker) && m.Name == nameof(Pawn_JobTracker.TryTakeOrderedJob));

    [HarmonyPriority(MpPriority.MpFirst)]
    static bool Prefix() => MonolithGates.Allowed();
}

// Gate 4: a forged order of one of the sequence's jobs. The pawn's own faction is not the question; the target's owner is.
[HarmonyPatch]
static class MonolithOrderedJobGate
{
    static IEnumerable<MethodBase?> Methods()
    {
        yield return AccessTools.DeclaredMethod(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob));
        yield return AccessTools.DeclaredMethod(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJobPrioritizedWork));
    }

    static IEnumerable<MethodBase> TargetMethods() => Methods().Select(m => m!);

    // Both methods or none: a half applied gate would leave one route to the job open
    static bool Prepare() => MonolithGateState.OrderedJob =
        MonolithGates.Prepared(nameof(MonolithOrderedJobGate), () => Methods().All(m => m != null) ? Methods().First() : null,
            _ => Methods().All(m => m != null && MonolithGates.HasJobParameter(m)),
            "Pawn_JobTracker.TryTakeOrderedJob and TryTakeOrderedJobPrioritizedWork (bool, with a job parameter)");

    [HarmonyPriority(MpPriority.MpFirst)]
    static bool Prefix(Job job, ref bool __result)
    {
        if (!Multiplayer.ExecutingCmds) return true;
        if (!MonolithJobs.IsMonolithJob(job)) return true;
        if (MonolithGates.Allowed()) return true;

        __result = false;
        return false;
    }
}

// Gate 5: the targeter route of the structures, the node and the gleaming monolith (all CompInteractable comps; the gleaming
// comp is a CompVoidStructure). Also reached from the comps' float menu option.
[HarmonyPatch]
static class MonolithCompOrderGate
{
    static MethodBase? TargetMethod() =>
        AccessTools.DeclaredMethod(typeof(CompInteractable), nameof(CompInteractable.OrderForceTarget), new[] { typeof(LocalTargetInfo) });

    static bool Prepare() => MonolithGateState.CompOrder = MonolithGates.Prepared(nameof(MonolithCompOrderGate), TargetMethod,
        MonolithGates.ReturnsVoid, "CompInteractable.OrderForceTarget(LocalTargetInfo)");

    [HarmonyPriority(MpPriority.MpFirst)]
    static bool Prefix(CompInteractable __instance)
    {
        if (!Multiplayer.ExecutingCmds) return true;
        if (!MonolithJobs.IsVoidComp(__instance)) return true;
        return MonolithGates.Allowed();
    }
}
