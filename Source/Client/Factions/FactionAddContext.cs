using HarmonyLib;
using Multiplayer.Client.AsyncTime;
using RimWorld;

namespace Multiplayer.Client.Factions;

// FactionManager.Add and Remove both call the private RecacheFactions (decompile RimWorld/FactionManager.cs:100 and
// :136), which sets ofPlayer to the first player faction (:303-313). Inside a tick or a command the pushed colony is
// often another one, and the rest of the push then reads that first colony on every PC (spec 2.5, W0). The postfix
// puts ofPlayer back right after the recache, so it also holds for the code that runs after it inside Add
// (map.events.Notify_FactionAdded, :101-104), inside Remove (QuestManager, IdeoManager, TaleManager and map
// notifications, :137-143) and for the Remove that FactionManagerTick runs in the world tick (:155-160). Everything
// else RecacheFactions recomputes stays. The patch acts only with a client, in a multifaction game, while the world
// tick, a map tick or a command runs. Outside ticks and commands the creation path keeps its own helpers,
// FactionExtensions.AddKeepingOfPlayer and RemoveKeepingOfPlayer.
[HarmonyPatch(typeof(FactionManager), "RecacheFactions")]
public static class FactionAddContext
{
    public static bool InTickOrCommand =>
        AsyncWorldTimeComp.tickingWorld || AsyncTimeComp.tickingMap != null || Multiplayer.ExecutingCmds;

    internal static void Prefix(FactionManager __instance, out Faction __state)
    {
        // GameComp is read through game?.gameComp: Multiplayer.GameComp throws while game is null, and a load sets
        // gameComp only after it creates the MultiplayerGame (SavingPatches.cs:22-33).
        var multifaction = Multiplayer.game?.gameComp is { multifaction: true };
        __state = Multiplayer.Client != null && multifaction && InTickOrCommand ? __instance.ofPlayer : null;
    }

    internal static void Postfix(FactionManager __instance, Faction __state)
    {
        if (__state != null && __instance.allFactions.Contains(__state))
            __instance.ofPlayer = __state;
    }
}
