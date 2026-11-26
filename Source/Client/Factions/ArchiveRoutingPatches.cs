using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Factions;

// The route of a letter is taken once per ReceiveLetter call, in the prefix, before the transpiled sound call
// (LetterStackReceiveSoundOnlyMyFaction) and the keeper postfix (LetterStackReceiveOnlyMyFaction) read it. The
// finalizer runs after every postfix, also when the call throws, and pops the entry the prefix pushed.
[HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter), typeof(Letter), typeof(string), typeof(int), typeof(bool))]
static class LetterRoutePatch
{
    static void Prefix(Letter let, int delayTicks) => ArchiveRouting.BeginLetter(let, delayTicks);

    static void Finalizer() => ArchiveRouting.EndLetter();
}

// The current quest marker (spec 6.5). Each of the four methods has one overload in the game. The prefix pushes only
// with a client and records the push in __state; the finalizer pops only what its prefix pushed, also when the method
// throws. At the main menu and in single player nothing is pushed.
[HarmonyPatch]
static class QuestMarkerPatch
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(Quest), nameof(Quest.QuestTick), Type.EmptyTypes);
        yield return AccessTools.DeclaredMethod(typeof(Quest), nameof(Quest.Notify_SignalReceived), [typeof(Signal)]);
        yield return AccessTools.DeclaredMethod(typeof(Quest), nameof(Quest.End), [typeof(QuestEndOutcome), typeof(bool), typeof(bool)]);
        yield return AccessTools.DeclaredMethod(typeof(Quest), nameof(Quest.CleanupQuestParts), Type.EmptyTypes);
    }

    static void Prefix(Quest __instance, ref bool __state)
    {
        __state = Multiplayer.Client != null;
        if (__state) ArchiveRouting.PushQuest(__instance);
    }

    static void Finalizer(bool __state)
    {
        if (__state) ArchiveRouting.PopQuest();
    }
}

// The relation marker (spec 6.8): items raised inside a goodwill or relation change in which the spectator is one side
// (natural goodwill drift, F1) are the spectator's alone. Each of the three methods has one overload in the game
// (decompile RimWorld/Faction.cs:579, :628, :641) and names its other side "other". The prefix pushes only with a client
// and records the push in __state; the finalizer pops only what its prefix pushed, also when the method throws. At the
// main menu and in single player nothing is pushed. The methods also run at load and on the creation pages; the mark is
// read only by the route, which is taken only in ticks and commands of a multifaction game.
[HarmonyPatch]
static class SpectatorRelationMarkerPatch
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(Faction), nameof(Faction.TryAffectGoodwillWith),
            [typeof(Faction), typeof(int), typeof(bool), typeof(bool), typeof(HistoryEventDef), typeof(GlobalTargetInfo?)]);
        yield return AccessTools.DeclaredMethod(typeof(Faction), nameof(Faction.Notify_GoodwillSituationsChanged),
            [typeof(Faction), typeof(bool), typeof(string), typeof(GlobalTargetInfo?)]);
        yield return AccessTools.DeclaredMethod(typeof(Faction), nameof(Faction.SetRelationDirect),
            [typeof(Faction), typeof(FactionRelationKind), typeof(bool), typeof(string), typeof(GlobalTargetInfo?)]);
    }

    static void Prefix(Faction __instance, Faction other, ref bool __state)
    {
        __state = Multiplayer.Client != null;
        if (__state) ArchiveRouting.PushSpectatorRelation(__instance, other);
    }

    static void Finalizer(bool __state)
    {
        if (__state) ArchiveRouting.PopSpectatorRelation();
    }
}

// MapDeiniter tells only Find.Archive that a map is gone (Review Focus 5). The router tells the other factions' archives,
// whose own calls reach this postfix on an archive other than Find.Archive and pass through.
[HarmonyPatch(typeof(Archive), nameof(Archive.Notify_MapRemoved))]
static class MapRemovedEverywherePatch
{
    static void Postfix(Archive __instance, Map map) => ArchiveRouting.NotifyMapRemovedEverywhere(__instance, map);
}
