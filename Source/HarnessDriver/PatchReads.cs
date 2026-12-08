using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Guardrails;
using Multiplayer.Client.Patches;
using Multiplayer.Harness.Shared;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies, and no lambda of Mp takes or captures one. The read key
    // `patch` (v0.1.3, the DLC small fixes): a pure read that says whether one of the patches that can fail without a sign is
    // really applied on this client. It writes nothing and draws nothing. The body the game runs now comes from
    // PatchProcessor.GetCurrentInstructions, which applies every registered transpiler to the original body again: the product's
    // transpilers only count and replace instructions in the list they are given and set their own applied flag to what that
    // run found, so a second run changes nothing the first did not. A transpiler that finds the wrong count logs its one error
    // line a second time, which the row's end check counts: a build whose patch failed is red here and in the log.
    internal static partial class Mp
    {
        public static string PatchText(string name)
        {
            switch (name)
            {
                case PatchRows.IdeoRecache:
                    return PatchRows.Text(CallPatchEvidence(
                        AccessTools.Method(typeof(Ideo), nameof(Ideo.RecacheColonistBelieverCount)),
                        typeof(IdeoRecacheDialogBlind),
                        AccessTools.Method(typeof(WindowStack), nameof(WindowStack.IsOpen), null, new[] { typeof(Dialog_ConfigureIdeo) }),
                        AccessTools.Method(typeof(IdeoDialogBlind), nameof(IdeoDialogBlind.DialogOpen)),
                        IdeoDialogBlind.RecacheApplied));
                case PatchRows.IdeoTracker:
                    return PatchRows.Text(CallPatchEvidence(
                        AccessTools.Method(typeof(FactionIdeosTracker), nameof(FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns)),
                        typeof(IdeoTrackerDialogBlind),
                        AccessTools.Method(typeof(WindowStack), nameof(WindowStack.IsOpen), null, new[] { typeof(Dialog_ConfigureIdeo) }),
                        AccessTools.Method(typeof(IdeoDialogBlind), nameof(IdeoDialogBlind.DialogOpen)),
                        IdeoDialogBlind.TrackerApplied));
                case PatchRows.LayerKey:
                    return PatchRows.Text(CallPatchEvidence(
                        AccessTools.Method(typeof(WorldComponent_LocationGenerator), nameof(WorldComponent_LocationGenerator.WorldComponentTick)),
                        typeof(LocationGeneratorLayerKeyPatch),
                        AccessTools.Method(typeof(object), nameof(object.GetHashCode)),
                        AccessTools.Method(typeof(LocationGeneratorLayerKeyPatch), nameof(LocationGeneratorLayerKeyPatch.LayerKey)),
                        LocationGeneratorLayerKeyPatch.Applied));
                case PatchRows.RitualClock:
                    return PatchRows.Text(CallPatchEvidence(
                        AccessTools.Constructor(typeof(RitualObligation),
                            new[] { typeof(Precept_Ritual), typeof(TargetInfo), typeof(TargetInfo), typeof(TargetInfo) }),
                        typeof(RitualObligationClock),
                        AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame)),
                        // WorldClock has two overloads, (TickManager) and (): a lookup by name alone takes the parameterless one, and the
                        // transpiler emits the other (rig round 6 read off:replaced on an applied patch)
                        AccessTools.Method(typeof(ClockStamps), nameof(ClockStamps.WorldClock), new[] { typeof(TickManager) }),
                        null));
                case PatchRows.ScannerClock:
                    return PatchRows.Text(new List<KeyValuePair<string, bool>>
                    {
                        new KeyValuePair<string, bool>(PatchRows.Registered,
                            HasPatch(AccessTools.Method(typeof(CompOrbitalScanner), nameof(CompOrbitalScanner.ReceiveSignal)),
                                typeof(OrbitalScannerClock), postfix: true)),
                    });
                case PatchRows.ArchonPair:
                    return PatchRows.Text(new List<KeyValuePair<string, bool>>
                    {
                        new KeyValuePair<string, bool>(PatchRows.Whole, ArchonexusPair.Whole),
                        new KeyValuePair<string, bool>(PatchRows.Registered + "-guard",
                            HasPatch(AccessTools.Method(typeof(QuestUtility), nameof(QuestUtility.CanAcceptQuest), new[] { typeof(Quest) }),
                                typeof(ArchonexusAcceptGuard), postfix: true)),
                        new KeyValuePair<string, bool>(PatchRows.Registered + "-cancel",
                            HasPatch(AccessTools.Method(typeof(Quest), nameof(Quest.Accept)), typeof(ArchonexusAcceptCancel), postfix: false)),
                    });
                case PatchRows.OrbitPair:
                    return PatchRows.Text(new List<KeyValuePair<string, bool>>
                    {
                        new KeyValuePair<string, bool>(PatchRows.Whole, OrbitPair.Whole),
                        new KeyValuePair<string, bool>(PatchRows.Registered + "-cancel",
                            HasPatch(AccessTools.Method(typeof(CompLaunchable), nameof(CompLaunchable.TryLaunch)),
                                typeof(OrbitTravelCancel), postfix: false)),
                        new KeyValuePair<string, bool>(PatchRows.Registered + "-guard",
                            HasPatch(AccessTools.Method(typeof(TransportersArrivalAction_VisitSpace),
                                nameof(TransportersArrivalAction_VisitSpace.GetFloatMenuOptions)), typeof(OrbitTravelGuard), postfix: true)),
                    });
                default:
                    return "unknown patch " + name;
            }
        }

        // A patch of the class on the method, as a prefix or a postfix: the owner is the patch method's class.
        private static bool HasPatch(MethodBase method, Type owner, bool postfix)
        {
            if (method == null)
                return false;
            var info = Harmony.GetPatchInfo(method);
            if (info == null)
                return false;
            foreach (var patch in postfix ? info.Postfixes : info.Prefixes)
                if (patch.PatchMethod.DeclaringType == owner)
                    return true;
            return false;
        }

        // The evidence of a transpiler: registered, the original body's reads of `read`, the reads and the replacing calls of the
        // body the game runs now.
        private static List<KeyValuePair<string, bool>> CallPatchEvidence(MethodBase method, Type owner, MethodInfo read,
            MethodInfo replacement, bool? flag)
        {
            if (method == null || read == null || replacement == null)
                return new List<KeyValuePair<string, bool>> { new KeyValuePair<string, bool>("method-found", false) };
            var registered = false;
            var info = Harmony.GetPatchInfo(method);
            if (info != null)
                foreach (var patch in info.Transpilers)
                    if (patch.PatchMethod.DeclaringType == owner)
                        registered = true;
            var original = 0;
            foreach (var pair in PatchProcessor.ReadMethodBody(method))
                if ((pair.Key == OpCodes.Call || pair.Key == OpCodes.Callvirt) && pair.Value as MethodBase == read)
                    original++;
            var now = PatchProcessor.GetCurrentInstructions(method, int.MaxValue);
            var left = 0;
            var replaced = 0;
            foreach (var instruction in now)
            {
                if (instruction.Calls(read))
                    left++;
                if (instruction.Calls(replacement))
                    replaced++;
            }

            return PatchRows.TranspilerEvidence(registered, original, left, replaced, flag);
        }
    }
}
