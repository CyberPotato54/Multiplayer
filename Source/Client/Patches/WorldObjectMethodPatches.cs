using HarmonyLib;
using Multiplayer.Client.Factions;
using RimWorld.Planet;

namespace Multiplayer.Client.Patches;

// The prefix also marks the current world object for the archive router (spec 6.5) inside the client check and records
// the push in __state. The finalizer unmarks it when __state says it was pushed, in a finally, so a throwing
// FactionContext.Pop never leaves the marker behind.
public static class WorldObjectMethodPatches
{
    [HarmonyPriority(MpPriority.MpFirst)]
    public static void Prefix(WorldObject __instance, ref bool __state)
    {
        if (Multiplayer.Client == null) return;

        ArchiveRouting.PushWorldObject(__instance);
        __state = true;

        if (__instance.def.canHaveFaction)
            FactionContext.Push(__instance.Faction);
    }

    [HarmonyPriority(MpPriority.MpLast)]
    public static void Finalizer(WorldObject __instance, bool __state)
    {
        try
        {
            if (Multiplayer.Client != null && __instance.def.canHaveFaction)
                FactionContext.Pop();
        }
        finally
        {
            if (__state) ArchiveRouting.PopWorldObject();
        }
    }
}
