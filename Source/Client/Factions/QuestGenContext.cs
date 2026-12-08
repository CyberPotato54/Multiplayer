#nullable enable
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace Multiplayer.Client.Factions;

internal readonly struct ParentScope
{
    public readonly int? Previous;
    public readonly bool Pushed;

    public ParentScope(int? previous, bool pushed)
    {
        Previous = previous;
        Pushed = pushed;
    }
}

/// <summary>
/// The one place that makes a quest generate for a colony when the faction in force is not one (v0.1.3, WORLD-CTX).
/// A quest a storyteller turn makes is already generated under that colony (the repeater pushes it), so nothing is pushed
/// there. Two routes read the spectator: a quest that another quest starts (a sub-quest generator or an add-quest part
/// ticking in a world or temporary-map context) and an item or a hack on a temporary map. <see cref="Enter"/> pushes the
/// colony <see cref="QuestGenColonyRule.Pick"/> names, for the length of one generation entry point; the patch
/// finalizers call <see cref="Leave"/>, so a throw inside the generation never leaves a colony pushed. It reads synced
/// state only (the faction in force, the real player factions, the saved owner record, the ticking map and the map
/// owner) and draws no random number.
/// </summary>
internal static class QuestGenContext
{
    /// <summary>
    /// The colony that owns the quest whose part is running now, or null. Set by the two parent-scope patches for the
    /// length of the part's entry point and restored by their finalizers.
    /// </summary>
    internal static int? ParentOwner;

    /// <summary>
    /// Pushes the colony the rule names and answers true, or pushes nothing and answers false. The push is the last
    /// thing done, so a true answer always means a pushed colony that <see cref="Leave"/> must pop.
    /// </summary>
    internal static bool Enter(Slate? slate)
    {
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true }) return false;
        if (!FactionAddContext.InTickOrCommand) return false;
        if (PlayerFactions.IsReal(Faction.OfPlayer)) return false; // the commonest case: nothing to do

        var inMapTick = AsyncTimeComp.tickingMap != null;
        if (ParentOwner == null && !inMapTick) return false; // no parent and no map: the rule cannot name a colony

        int? mapOwner = null;
        if (inMapTick && slate != null && slate.TryGet<Map>("map", out var map))
            mapOwner = MapRouting.OwnerOf(map)?.loadID;

        var real = PlayerFactions.AllReal().Select(f => f.loadID).ToList();
        var colony = QuestGenColonyRule.Pick(Faction.OfPlayer?.loadID, ParentOwner, mapOwner, inMapTick, real);
        if (colony == null) return false;

        var faction = Find.FactionManager.GetById(colony.Value);
        if (faction == null) return false;

        FactionExtensions.PushFaction(null, faction, force: true);
        return true;
    }

    internal static void Leave() => FactionExtensions.PopFaction();

    /// <summary>
    /// Sets <see cref="ParentOwner"/> to the quest's colony (null when it has none or is not a real colony). When the
    /// faction in force is not a real colony and the parent has one, the part also runs under that colony (same guards
    /// as <see cref="Enter"/>), so the slate, the next sub-quest's CanRun and the threat points a part reads are the
    /// colony's. The push is the last thing done. <see cref="LeaveParent"/> undoes both.
    /// </summary>
    internal static ParentScope EnterParent(Quest? quest)
    {
        var previous = ParentOwner;
        if (Multiplayer.Client == null || Multiplayer.game?.gameComp is not { multifaction: true })
            return new ParentScope(previous, false);

        var owner = QuestOwners.OwnerOf(quest);
        var colony = owner is { } id ? Find.FactionManager.GetById(id) : null;
        var real = colony != null && PlayerFactions.IsReal(colony);
        ParentOwner = real ? owner : null;
        if (!real || !FactionAddContext.InTickOrCommand || PlayerFactions.IsReal(Faction.OfPlayer))
            return new ParentScope(previous, false);

        // No catch here. After a throwing prefix Harmony passes a default ParentScope to the finalizer, so LeaveParent sets
        // ParentOwner to null (not to the previous value) for that aborted part tick, and pops nothing.
        FactionExtensions.PushFaction(null, colony, force: true);
        return new ParentScope(previous, true);
    }

    internal static void LeaveParent(ParentScope scope)
    {
        try
        {
            if (scope.Pushed) Leave();
        }
        finally
        {
            ParentOwner = scope.Previous;
        }
    }

    /// <summary>
    /// Whether a patch target was found. A missing one logs one error and the patch is not applied (Harmony skips a patch
    /// class whose Prepare answers false), so a game version that renames a method costs the fix, not the game.
    /// </summary>
    internal static bool Found(MethodBase? target, string name)
    {
        if (target != null) return true;

        Log.Error($"Quest context patch {name} is not applied: the method was not found. Quests started by another " +
                  "quest or by an item on a site map are generated for the spectator again.");
        return false;
    }
}

// A patch pair on one generation entry point. The prefix keeps nothing after the line that assigns __state, so a throw
// cannot come between the push and the state that tells the finalizer to pop it. The finalizer runs on a throw.

[HarmonyPatch]
static class QuestGenContextCanRun
{
    static MethodBase? TargetMethod() => AccessTools.Method(typeof(QuestScriptDef), nameof(QuestScriptDef.CanRun),
        [typeof(Slate), typeof(IIncidentTarget)]);

    static bool Prepare() => QuestGenContext.Found(TargetMethod(), "QuestScriptDef.CanRun");

    static void Prefix(Slate slate, ref bool __state)
    {
        if (Multiplayer.Client == null) return;
        __state = QuestGenContext.Enter(slate);
    }

    static void Finalizer(bool __state)
    {
        if (__state) QuestGenContext.Leave();
    }
}

[HarmonyPatch]
static class QuestGenContextMakeAvailable
{
    static MethodBase? TargetMethod() => AccessTools.Method(typeof(QuestUtility),
        nameof(QuestUtility.GenerateQuestAndMakeAvailable), [typeof(QuestScriptDef), typeof(Slate)]);

    static bool Prepare() => QuestGenContext.Found(TargetMethod(), "QuestUtility.GenerateQuestAndMakeAvailable");

    static void Prefix(Slate vars, ref bool __state)
    {
        if (Multiplayer.Client == null) return;
        __state = QuestGenContext.Enter(vars);
    }

    static void Finalizer(bool __state)
    {
        if (__state) QuestGenContext.Leave();
    }
}

[HarmonyPatch]
static class QuestGenContextGenerate
{
    static MethodBase? TargetMethod() => AccessTools.Method(typeof(QuestGen), nameof(QuestGen.Generate),
        [typeof(QuestScriptDef), typeof(Slate)]);

    static bool Prepare() => QuestGenContext.Found(TargetMethod(), "QuestGen.Generate");

    static void Prefix(Slate initialVars, ref bool __state)
    {
        if (Multiplayer.Client == null) return;
        __state = QuestGenContext.Enter(initialVars);
    }

    static void Finalizer(bool __state)
    {
        if (__state) QuestGenContext.Leave();
    }
}

// The parent scope. The part entry points are wrapped, not the generation call, and push the parent's colony when none
// is in force, so GetNextSubquestDef's CanRun, InitSlate and GetSlate (DefaultThreatPointsNow, the lodgers' faction)
// see the parent's colony. QuestPart_AddGiverQuest,
// QuestPart_AddQuestRefugeeDelayedReward, QuestPart_AddQuest_RefugeeBetrayal and
// QuestPart_SubquestGenerator_ArchonexusVictory call the base method (decompile 1.6.4871), so the base is the one place.
// QuestPart_SubquestGenerator_Gravcores overrides QuestPartTick without the base and stays with the gravship.

[HarmonyPatch]
static class ParentScopeSubquestGenerator
{
    static MethodBase? TargetMethod() => AccessTools.Method(typeof(QuestPart_SubquestGenerator),
        nameof(QuestPart_SubquestGenerator.QuestPartTick));

    static bool Prepare() => QuestGenContext.Found(TargetMethod(), "QuestPart_SubquestGenerator.QuestPartTick");

    static void Prefix(QuestPart_SubquestGenerator __instance, ref ParentScope __state) =>
        __state = QuestGenContext.EnterParent(__instance.quest);

    static void Finalizer(ParentScope __state) => QuestGenContext.LeaveParent(__state);
}

[HarmonyPatch]
static class ParentScopeAddQuest
{
    static MethodBase? TargetMethod() => AccessTools.Method(typeof(QuestPart_AddQuest),
        nameof(QuestPart_AddQuest.Notify_QuestSignalReceived), [typeof(Signal)]);

    static bool Prepare() => QuestGenContext.Found(TargetMethod(), "QuestPart_AddQuest.Notify_QuestSignalReceived");

    static void Prefix(QuestPart_AddQuest __instance, ref ParentScope __state) =>
        __state = QuestGenContext.EnterParent(__instance.quest);

    static void Finalizer(ParentScope __state) => QuestGenContext.LeaveParent(__state);
}
