using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Verse;

namespace Multiplayer.Client.Patches
{
    [HarmonyPatch(typeof(FishShadowComponent), nameof(FishShadowComponent.MapComponentTick))]
    public static class FishShadowComponent_MapComponentTick_Patch
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo objectHash = AccessTools.Method(typeof(object), nameof(object.GetHashCode));
            MethodInfo waterBodyHash = AccessTools.Method(typeof(FishShadowComponent_MapComponentTick_Patch), nameof(FishShadowComponent_MapComponentTick_Patch.WaterBodyHash));

            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(objectHash))
                    yield return new CodeInstruction(OpCodes.Call, waterBodyHash);
                else
                    yield return instruction;
            }
        }

        public static int WaterBodyHash(WaterBody body)
        {
            if (Multiplayer.Client == null)
                return body.GetHashCode();

            return Gen.HashCombineInt(body.map?.uniqueID ?? 0, body.rootCell.x, body.rootCell.z, (int)body.waterBodyType);
        }
    }

    // OD-7: WorldComponent_LocationGenerator.WorldComponentTick refills the generated locations of a planet layer at
    // GenTicks.IsTickInterval(planetLayer.GetHashCode().HashOffset(), 90000) (decompile WorldComponent_LocationGenerator.cs:39).
    // PlanetLayer has no GetHashCode override, so that offset is the object's identity hash, which differs on every PC: the
    // refill, which draws random numbers and adds world objects, would run at a different world tick on each. The call is
    // replaced by the layer's id, which the world saves (PlanetLayer.layerId, the key of WorldGrid's layer dictionary), so it
    // is the same on every PC and after a save and load. Single player keeps the game's hash. Same pattern as the patch
    // above: exactly one match, else one error and the method as the game wrote it. Applied is what the last run found; the
    // ORBIT-TRAVEL guards read it (OrbitTravelRule): without this fix a co-op game keeps the orbit block.
    [HarmonyPatch(typeof(WorldComponent_LocationGenerator), nameof(WorldComponent_LocationGenerator.WorldComponentTick))]
    public static class LocationGeneratorLayerKeyPatch
    {
        internal static bool Applied;

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo objectHash = AccessTools.Method(typeof(object), nameof(object.GetHashCode));
            MethodInfo layerKey = AccessTools.Method(typeof(LocationGeneratorLayerKeyPatch), nameof(LayerKey));
            var original = new List<CodeInstruction>(instructions);

            int found = 0;
            foreach (CodeInstruction instruction in original)
                if (instruction.Calls(objectHash))
                    found++;

            if (found != 1)
            {
                Log.Error($"{nameof(LocationGeneratorLayerKeyPatch)}: expected 1 call of object.GetHashCode in WorldComponent_LocationGenerator.WorldComponentTick, found {found}. " +
                          "Was the game changed? The patch changed nothing, and the orbit block stays on in every multiplayer game.");
                Applied = false;
                return original;
            }

            foreach (CodeInstruction instruction in original)
                if (instruction.Calls(objectHash))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = layerKey;
                }

            Applied = true;
            return original;
        }

        public static int LayerKey(PlanetLayer layer)
        {
            if (Multiplayer.Client == null)
                return layer.GetHashCode();

            return layer.LayerID;
        }
    }

    // Suppress auto-popup of Dialog_NamePlayerGravship in MP.
    // Manual rename via inspect tab (IRenameable) is already synced by SyncMethods.
    [HarmonyPatch(typeof(Building_GravEngine), nameof(Building_GravEngine.UpdateSubstructureIfNeeded))]
    public static class SuppressGravshipNamingDialog
    {
        static void Prefix(ref bool ___haveShownNameDialog)
        {
            if (Multiplayer.Client == null) return;

            ___haveShownNameDialog = true;
        }
    }

    [HarmonyPatch(typeof(CompStatue), nameof(CompStatue.InitFakePawn))]
    public static class PatchInitFakePawnToNotSyncPawnName
    {
        static void Prefix(ref bool __state)
        {
            if (Multiplayer.Client == null) return;

            if(!Multiplayer.dontSync)
            {
                Multiplayer.dontSync = true;
                __state = true;
            }
        }

        static void Finalizer(bool __state)
        {
            if (__state)
                Multiplayer.dontSync = false;
        }
    }
}
