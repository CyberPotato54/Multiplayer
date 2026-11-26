using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client.Factions;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using RimWorld.Utility;
using UnityEngine;
using Verse;

namespace Multiplayer.Client.Patches
{
    // The void monolith's end game, level 3 and after. L6's MONO-AWAKEN guard keeps the activation greyed out by default
    // until the rig row R-MONO-END passes; these fixes are what that row tests.

    // ANO-NEW-5: the end game's cutscene jumps the camera and opens the credits full screen (decompile
    // RimWorld.QuestGen/QuestPart_MetalHell.cs:104, RimWorld/CompVoidNode.cs:65, RimWorld/GameVictoryUtility.cs:33-46),
    // inside ticks that run on every PC. While an end game step runs, faction names whose players see them. The value
    // is set the same on every PC; only the two UI gates below compare it with the local player's faction.
    static class EndGameViewer
    {
        internal static Faction faction;

        // True while an end game step runs. A step whose activator has no faction then shows on no PC of a multifaction
        // game, where before every PC showed it (QA1 N5). Outside a step everything shows.
        internal static bool inStep;

        internal struct Scope
        {
            public Faction faction;
            public bool inStep;
        }

        internal static Scope Enter(Faction viewer)
        {
            var previous = new Scope { faction = faction, inStep = inStep };
            faction = viewer;
            inStep = true;
            return previous;
        }

        internal static void Exit(Scope previous)
        {
            faction = previous.faction;
            inStep = previous.inStep;
        }

        // A camera jump or the credits change no saved state (Screen_Credits draws no Rand in its constructor)
        internal static bool Shows() =>
            Multiplayer.Client == null ||
            (faction == null ? !inStep || Multiplayer.GameComp is not { multifaction: true } : Multiplayer.RealPlayerFaction == faction);
    }

    [HarmonyPatch(typeof(CameraJumper), nameof(CameraJumper.TryJump), typeof(GlobalTargetInfo), typeof(CameraJumper.MovementMode))]
    static class EndGameCameraJump
    {
        static bool Prefix() => EndGameViewer.Shows();
    }

    [HarmonyPatch(typeof(GameVictoryUtility), nameof(GameVictoryUtility.ShowCredits))]
    static class EndGameCredits
    {
        static bool Prefix() => EndGameViewer.Shows();
    }

    // The Disrupt and Embrace options call CloseNode inside the synced dialog click, on every PC. It silences the music,
    // jumps the camera and starts a white fade (decompile RimWorld/CompVoidNode.cs:115-125); only ShowCredits' clear fade
    // undoes the white, so the fade, the silence and the credits song (CompTick, :55-58) follow the credits' gate.
    [HarmonyPatch(typeof(CompVoidNode), nameof(CompVoidNode.CloseNode))]
    static class VoidNodeCloseNodeViewer
    {
        static void Prefix(CompVoidNode __instance, out EndGameViewer.Scope __state) =>
            __state = EndGameViewer.Enter(__instance.interactedPawn?.Faction);

        static void Finalizer(EndGameViewer.Scope __state) => EndGameViewer.Exit(__state);
    }

    [HarmonyPatch(typeof(ScreenFader), nameof(ScreenFader.StartFade), typeof(Color), typeof(float), typeof(float))]
    static class EndGameScreenFade
    {
        static bool Prefix() => EndGameViewer.Shows();
    }

    [HarmonyPatch(typeof(MusicManagerPlay), nameof(MusicManagerPlay.ForceSilenceFor))]
    static class EndGameSilence
    {
        static bool Prefix() => EndGameViewer.Shows();
    }

    [HarmonyPatch(typeof(MusicManagerPlay), nameof(MusicManagerPlay.ForcePlaySong))]
    static class EndGameCreditsSong
    {
        static bool Prefix() => EndGameViewer.Shows();
    }

    // The void node's closing tick (closeTick > 0) jumps the camera and calls Embrace or Disrupt
    [HarmonyPatch(typeof(CompVoidNode), nameof(CompVoidNode.CompTick))]
    static class VoidNodeCloseViewer
    {
        static void Prefix(CompVoidNode __instance, out EndGameViewer.Scope __state)
        {
            __state = new EndGameViewer.Scope { faction = EndGameViewer.faction, inStep = EndGameViewer.inStep };
            if (__instance.closeTick > 0)
                EndGameViewer.Enter(__instance.interactedPawn?.Faction);
        }

        static void Finalizer(EndGameViewer.Scope __state) => EndGameViewer.Exit(__state);
    }

    // The skip into the metal hell jumps the camera to the sent pawn
    [HarmonyPatch(typeof(QuestPart_MetalHell), nameof(QuestPart_MetalHell.QuestPartTick))]
    static class MetalHellSkipViewer
    {
        static void Prefix(QuestPart_MetalHell __instance, out EndGameViewer.Scope __state) =>
            __state = EndGameViewer.Enter(__instance.pawnToSend?.Faction);

        static void Finalizer(EndGameViewer.Scope __state) => EndGameViewer.Exit(__state);
    }

    // ANO-NEW-8: Embrace and Disrupt run in the metal hell's tick. Its parent is a PocketMapParent made without a
    // faction (decompile Verse/PocketMapUtility.cs:13-16), so a multifaction game ticks it under the spectator, and
    // DisruptTheLink's PawnsFinder...OfPlayerFaction (RimWorld.Utility/VoidAwakeningUtility.cs:75-83) found no colony's
    // pawns. Both run under the activator's faction. The push names no map: CloseMetalHell destroys the pocket map
    // inside the method (:104). Both also set the end game's viewer for the credits.
    [HarmonyPatch]
    static class EndGameOutcomeForTheActivator
    {
        internal struct State
        {
            public EndGameViewer.Scope previousViewer;
            public bool pushed;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VoidAwakeningUtility), nameof(VoidAwakeningUtility.EmbraceTheVoid));
            yield return AccessTools.Method(typeof(VoidAwakeningUtility), nameof(VoidAwakeningUtility.DisruptTheLink));
        }

        static void Prefix(Pawn pawn, out State __state)
        {
            __state = new State { previousViewer = EndGameViewer.Enter(pawn?.Faction) };

            if (Multiplayer.Client == null || !Multiplayer.GameComp.multifaction) return;
            var faction = pawn?.Faction;
            if (!PlayerFactions.IsReal(faction)) return;

            FactionExtensions.PushFaction(null, faction, force: true);
            __state.pushed = true;
        }

        static void Finalizer(State __state)
        {
            if (__state.pushed)
                FactionExtensions.PopFaction();
            EndGameViewer.Exit(__state.previousViewer);
        }
    }

    // ANO-NEW-7: CloseMetalHell stamps metalHellClosedTick and metalHellReturnTick with TicksGame (decompile
    // RimWorld.Utility/VoidAwakeningUtility.cs:102-103) in the metal hell's tick, so on that map's clock.
    // GameComponent_Anomaly.GameComponentTick compares them with the world clock (GameComponent_Anomaly.cs:318, :340).
    // With async time the clocks differ: the disrupt goodwill fired on a wrong tick or never, and the pawns returned
    // early or late. Both stamps take the world clock.
    [HarmonyPatch(typeof(VoidAwakeningUtility), "CloseMetalHell")]
    static class CloseMetalHellWorldClock
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> insts)
        {
            var ticksGame = AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TicksGame));
            var worldClock = AccessTools.Method(typeof(CloseMetalHellWorldClock), nameof(WorldClock));
            int replaced = 0;

            foreach (var inst in insts)
            {
                if (inst.Calls(ticksGame))
                {
                    // The TickManager on the stack becomes WorldClock's argument; labels kept
                    inst.opcode = OpCodes.Call;
                    inst.operand = worldClock;
                    replaced++;
                }

                yield return inst;
            }

            if (replaced != 2)
                Log.Error($"CloseMetalHellWorldClock: expected 2 TicksGame reads in VoidAwakeningUtility.CloseMetalHell, found {replaced}");
        }

        internal static int WorldClock(TickManager tm) =>
            Multiplayer.Client != null && Multiplayer.GameComp.asyncTime ? Multiplayer.AsyncWorldTime.worldTicks : tm.TicksGame;
    }
}
