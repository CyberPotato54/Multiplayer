using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.Factions;
using Multiplayer.Client.Util;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches
{
    // ANO-1: Notify_BecameVisible chooses a letter or a message by real time against a static, unsaved field
    // (decompile RimWorld/CompSightstealer.cs:27, :147-155), so the clients chose differently. In multiplayer the
    // choice is made on the map's ticks, with the last notify tick saved in the map's MultiplayerMapComp. The prefix
    // steers vanilla's own comparison through the static; vanilla writes the static on both the letter and the message
    // path and skips the write on its early return, so the postfix stamps the tick exactly when vanilla wrote it.
    [HarmonyPatch(typeof(CompSightstealer), nameof(CompSightstealer.Notify_BecameVisible))]
    static class SightstealerRevealOnTicks
    {
        // CompSightstealer.NotifyCooldownSeconds (60 s, decompile CompSightstealer.cs:29) at 60 ticks per second
        const int SightstealerNotifyTicks = 3600;

        static void Prefix(CompSightstealer __instance, out float __state)
        {
            __state = CompSightstealer.lastNotified;
            if (Multiplayer.Client == null) return;
            var comp = __instance.parent.MapHeld?.MpComp();
            if (comp == null) return;

            bool due = Find.TickManager.TicksGame >= comp.lastSightstealerNotifiedTick + SightstealerNotifyTicks;
            CompSightstealer.lastNotified = due ? float.NegativeInfinity : float.PositiveInfinity;
        }

        static void Postfix(CompSightstealer __instance, float __state)
        {
            if (Multiplayer.Client == null) return;
            var comp = __instance.parent.MapHeld?.MpComp();
            if (comp == null) return;

            if (float.IsInfinity(CompSightstealer.lastNotified))
                // The early return: nothing was sent. The static keeps its real time for a later single player game.
                CompSightstealer.lastNotified = __state;
            else
                comp.lastSightstealerNotifiedTick = Find.TickManager.TicksGame;
        }
    }

    // ANO-3: PitGate.Tick draws Rand.MTBEventOccurs for the camera shake only when Find.CurrentMap == Map (decompile
    // RimWorld/PitGate.cs:139), so the map's random stream moved on the viewing clients only. The draw keeps its
    // place and runs between a push and a pop. The emergence warning's draw (:165) stays on the map's stream, so the
    // whole Tick is not pushed.
    [HarmonyPatch(typeof(PitGate), "Tick")]
    static class PitGateShakeDraw
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
        {
            var currentMap = AccessTools.PropertyGetter(typeof(Find), nameof(Find.CurrentMap));
            var mtb = AccessTools.Method(typeof(Rand), nameof(Rand.MTBEventOccurs), [typeof(float), typeof(float), typeof(float)]);
            var shakeChance = AccessTools.Method(typeof(PitGateShakeDraw), nameof(ShakeChance));

            bool afterCurrentMap = false;
            int replaced = 0;

            foreach (var inst in insts)
            {
                if (inst.Calls(currentMap))
                {
                    afterCurrentMap = true;
                }
                else if (afterCurrentMap && inst.Calls(mtb))
                {
                    // Same stack shape, labels kept
                    inst.opcode = OpCodes.Call;
                    inst.operand = shakeChance;
                    afterCurrentMap = false;
                    replaced++;
                }

                yield return inst;
            }

            if (replaced != 1)
                Log.Error($"PitGateShakeDraw: expected 1 shake draw in PitGate.Tick, found {replaced}");
        }

        internal static bool ShakeChance(float mtb, float mtbUnit, float checkDuration)
        {
            if (Multiplayer.Client == null)
                return Rand.MTBEventOccurs(mtb, mtbUnit, checkDuration);

            Rand.PushState();
            try
            {
                return Rand.MTBEventOccurs(mtb, mtbUnit, checkDuration);
            }
            finally
            {
                Rand.PopState();
            }
        }
    }

    // A lambda found by its ordinal (MpMethodUtil.GetLambda) is another lambda when the game's compiler numbered them
    // differently. Each lambda patch's Prepare checks the callee its lambda must reference; a mismatch is one error and
    // no patch.
    static class AnomalyLambdas
    {
        internal static bool Calls(MethodBase lambda, Type type, string name, string patch)
        {
            // Harmony's first Prepare call has no original
            if (lambda == null) return true;

            try
            {
                if (PatchProcessor.GetOriginalInstructions(lambda)
                    .Any(i => i.operand is MethodBase m && m.DeclaringType == type && m.Name == name))
                    return true;
            }
            catch (Exception e)
            {
                Log.Error($"{patch}: reading {lambda.DeclaringType}.{lambda.Name} failed, not patched: {e}");
                return false;
            }

            Log.Error($"{patch}: {lambda.DeclaringType}.{lambda.Name} does not call {type.Name}.{name}, not patched");
            return false;
        }
    }

    // ANO-7: at level 2 the activation job opens the void awakening confirmation from a toil on every PC, and Go back
    // ends the job on that PC only (decompile RimWorld/JobDriver_ActivateMonolith.cs:43-54). In multiplayer the toil's
    // action does nothing; the toil stays, so the toil indices stay. The confirmation moves before the order, into the
    // interface (MonolithActivateConfirmGizmo, MonolithActivateConfirmOption).
    [HarmonyPatch]
    static class ActivateMonolithConfirmToil
    {
        // <MakeNewToils>b__6_1 in 1.6.4871
        static MethodBase TargetMethod() =>
            MpMethodUtil.GetLambda(typeof(JobDriver_ActivateMonolith), nameof(JobDriver_ActivateMonolith.MakeNewToils), lambdaOrdinal: 1);

        static bool Prepare(MethodBase original) =>
            AnomalyLambdas.Calls(original, typeof(Dialog_MessageBox), nameof(Dialog_MessageBox.CreateConfirmation), nameof(ActivateMonolithConfirmToil));

        static bool Prefix() => Multiplayer.Client == null;
    }

    // The rule shared with L6's MONO-AWAKEN guard ("Interface for L6", plan-L2): which gizmo and which float option
    // activate the monolith, and when the activation asks first.
    static class MonolithActivation
    {
        // The same test as UnsafeActions.NextIsVoidAwakening (QA1 N4): no Anomaly component, or a null level on both
        // sides without the DLC, is not a match.
        internal static bool AsksFirst() =>
            Multiplayer.InInterface && Find.Anomaly?.NextLevelDef is { } next && next == MonolithLevelDefOf.VoidAwakened;

        // GetGizmos gives UIIcon to the Activate command only (decompile Building_VoidMonolith.cs:654-665)
        internal static bool IsActivateGizmo(Gizmo g, Building_VoidMonolith m) =>
            g.GetType() == typeof(Command_Action) && ((Command_Action)g).icon == m.UIIcon;

        // The label GetFloatMenuOptions gives the Activate option (decompile Building_VoidMonolith.cs:729-732), trimmed
        // at the end as FloatMenuOption's Label setter trims it (FloatMenuOption.cs:117), so a translation that ends
        // in a space still matches (A248)
        internal static bool IsActivateOption(FloatMenuOption o, Building_VoidMonolith m) =>
            o.action != null && o.Label == ((string)Find.Anomaly.LevelDef.activateFloatMenuText.Formatted(m.Label).CapitalizeFirst()).TrimEnd();

        // Confirm runs the original from the interface: the targeter (then the synced OrderForceTarget) for the gizmo,
        // the synced delegate <GetFloatMenuOptions>b__0 for the option. Go back does nothing.
        internal static Action Confirmed(Action original) => () =>
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("VoidAwakeningConfirmationText".Translate(), original));
    }

    // A disabled command keeps its action, so a gizmo L6 greyed out stays as it is in either Harmony order
    [HarmonyPatch(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetGizmos))]
    static class MonolithActivateConfirmGizmo
    {
        static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Building_VoidMonolith __instance)
        {
            foreach (var gizmo in __result)
            {
                if (gizmo is Command_Action { Disabled: false } command && MonolithActivation.AsksFirst() &&
                    MonolithActivation.IsActivateGizmo(command, __instance))
                    command.action = MonolithActivation.Confirmed(command.action);

                yield return gizmo;
            }
        }
    }

    // An option without an action (L6's greyed out one) is not the Activate option
    [HarmonyPatch(typeof(Building_VoidMonolith), nameof(Building_VoidMonolith.GetFloatMenuOptions))]
    static class MonolithActivateConfirmOption
    {
        static IEnumerable<FloatMenuOption> Postfix(IEnumerable<FloatMenuOption> __result, Building_VoidMonolith __instance)
        {
            foreach (var option in __result)
            {
                if (MonolithActivation.AsksFirst() && MonolithActivation.IsActivateOption(option, __instance))
                    option.action = MonolithActivation.Confirmed(option.action);

                yield return option;
            }
        }
    }

    // A window opened by a synced click is for the clicking player only: on the other PCs the body is skipped, on the
    // issuer it runs inside a LocalOnlyScope. Outside a command (the interface, single player) it runs as in vanilla.
    static class IssuerOnlyWindow
    {
        internal static bool IssuerOnly(out LocalOnlyScope? scope)
        {
            scope = null;
            if (Multiplayer.Client == null || !Multiplayer.ExecutingCmds)
                return true;
            if (!TickPatch.currentExecutingCmdIssuedBySelf)
                return false;

            scope = LocalOnlyScope.Enter();
            return true;
        }
    }

    // ANO-8: CompGoldenCube.OrderForceTarget is synced (the ITargetingSource loop, SyncMethods.cs) and calls
    // OrderDeactivation, which opens the confirmation on every PC; any PC's Confirm then ordered the pawn (decompile
    // RimWorld/CompGoldenCube.cs:23-28, :209-233). The Confirm's TryTakeOrderedJob stays a synced call from the interface.
    [HarmonyPatch(typeof(CompGoldenCube), "OrderDeactivation")]
    static class GoldenCubeConfirmOnIssuer
    {
        static bool Prefix(out LocalOnlyScope? __state) => IssuerOnlyWindow.IssuerOnly(out __state);

        static void Finalizer(LocalOnlyScope? __state) => __state?.Dispose();
    }

    // ANO-NEW-2: the level dialog's "View quest", "View research" and "Entity codex" options run inside the synced
    // PersistentDialog.Click on every PC and switched every player's tab (decompile Building_VoidMonolith.cs:328-373)
    [HarmonyPatch]
    static class MonolithLevelDialogOptionsOnIssuer
    {
        // <OpenActivatedDialog>b__65_0, <>c.<OpenActivatedDialog>b__65_1 and _2 in 1.6.4871
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return MpMethodUtil.GetLambda(typeof(Building_VoidMonolith), "OpenActivatedDialog", lambdaOrdinal: 0);
            yield return MpMethodUtil.GetLambda(typeof(Building_VoidMonolith), "OpenActivatedDialog", lambdaOrdinal: 1);
            yield return MpMethodUtil.GetLambda(typeof(Building_VoidMonolith), "OpenActivatedDialog", lambdaOrdinal: 2);
        }

        // The ordinal is the number after the lambda name's last underscore
        static bool Prepare(MethodBase original)
        {
            if (original == null) return true;

            return original.Name.Substring(original.Name.LastIndexOf('_') + 1) switch
            {
                "0" => AnomalyLambdas.Calls(original, typeof(MainTabWindow_Quests), nameof(MainTabWindow_Quests.Select), nameof(MonolithLevelDialogOptionsOnIssuer)),
                "1" => AnomalyLambdas.Calls(original, typeof(MainTabWindow_Research), "set_CurTab", nameof(MonolithLevelDialogOptionsOnIssuer)),
                "2" => AnomalyLambdas.Calls(original, typeof(Dialog_EntityCodex), ".ctor", nameof(MonolithLevelDialogOptionsOnIssuer)),
                _ => AnomalyLambdas.Calls(original, typeof(Building_VoidMonolith), "an option of OpenActivatedDialog", nameof(MonolithLevelDialogOptionsOnIssuer)),
            };
        }

        static bool Prefix(out LocalOnlyScope? __state) => IssuerOnlyWindow.IssuerOnly(out __state);

        static void Finalizer(LocalOnlyScope? __state) => __state?.Dispose();
    }

    // ANO-NEW-3: the level's incidents target Find.AnyPlayerHomeMap in the world tick (decompile
    // RimWorld/GameComponent_Anomaly.cs:296). Under the spectator that is the first colony map in Find.Maps; the
    // incidents now land on the monolith's colony. A held monolith colony then falls under L3's held-map rule.
    [HarmonyPatch(typeof(GameComponent_Anomaly), nameof(GameComponent_Anomaly.GameComponentTick))]
    static class LevelIncidentTarget
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
        {
            var homeMap = AccessTools.PropertyGetter(typeof(Find), nameof(Find.AnyPlayerHomeMap));
            var targetFor = AccessTools.Method(typeof(LevelIncidentTarget), nameof(TargetFor));
            int replaced = 0;

            foreach (var inst in insts)
            {
                if (inst.Calls(homeMap))
                {
                    // ldarg.0 takes the call's labels, then call TargetFor(this)
                    inst.opcode = OpCodes.Ldarg_0;
                    inst.operand = null;
                    yield return inst;
                    yield return new CodeInstruction(OpCodes.Call, targetFor);
                    replaced++;
                    continue;
                }

                yield return inst;
            }

            if (replaced != 1)
                Log.Error($"LevelIncidentTarget: expected 1 Find.AnyPlayerHomeMap read in GameComponent_Anomaly.GameComponentTick, found {replaced}");
        }

        internal static Map TargetFor(GameComponent_Anomaly anomaly) =>
            Multiplayer.Client != null ? anomaly.monolith?.MapHeld ?? Find.AnyPlayerHomeMap : Find.AnyPlayerHomeMap;
    }

    // ANO-NEW-4: after Disrupt, the +50 goodwill goes to Faction.OfPlayer in the world tick, the spectator (decompile
    // GameComponent_Anomaly.cs:340-350). On that one world tick GameComponentTick runs under the void node activator's
    // faction. The other blocks of that tick (quest check, harbinger trees, corpse trackers, a returning metal hell
    // group) are about the activator's colony or faction free. The stamp compared is on the world clock
    // (CloseMetalHellWorldClock, AnomalyEndGame.cs).
    [HarmonyPatch(typeof(GameComponent_Anomaly), nameof(GameComponent_Anomaly.GameComponentTick))]
    static class DisruptGoodwillForTheActivator
    {
        // True while that tick runs under the activator's faction
        internal static bool running;

        static void Prefix(GameComponent_Anomaly __instance, out bool __state)
        {
            __state = false;
            if (Multiplayer.Client == null || !Multiplayer.GameComp.multifaction) return;
            if (Find.TickManager.TicksGame != __instance.metalHellClosedTick + 60) return;
            if (__instance.levelDef != MonolithLevelDefOf.Disrupted) return;

            var faction = __instance.voidNodeActivator?.Faction;
            if (!PlayerFactions.IsReal(faction)) return;

            FactionExtensions.PushFaction(null, faction, force: true);
            __state = true;
            running = true;
        }

        static void Finalizer(bool __state)
        {
            if (!__state) return;
            running = false;
            FactionExtensions.PopFaction();
        }
    }

    // With the activator's faction pushed, vanilla's loop (GameComponent_Anomaly.cs:342-348) also gives +50 to the other
    // player colonies (humanlike, visible, not permanent enemies) and to the spectator. Goodwill between player factions
    // is player-set in a multifaction game, and +50 would end a declared war (FactionRelation.CheckKindThresholds turns
    // Hostile into Neutral at goodwill 0). On that tick a player faction's goodwill change with another player faction
    // is skipped; every other faction changes as in vanilla.
    [HarmonyPatch(typeof(Faction), nameof(Faction.TryAffectGoodwillWith))]
    static class DisruptGoodwillSkipsPlayerFactions
    {
        static bool Prefix(Faction __instance, Faction other, ref bool __result)
        {
            if (!DisruptGoodwillForTheActivator.running || !__instance.IsPlayer || other is not { IsPlayer: true })
                return true;

            __result = false;
            return false;
        }
    }
}
