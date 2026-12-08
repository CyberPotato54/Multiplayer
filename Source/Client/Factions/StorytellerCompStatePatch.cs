using HarmonyLib;
using RimWorld;

namespace Multiplayer.Client.Factions;

/// <summary>
/// <c>StorytellerComp_RefiringUniqueQuest.generateSkipped</c> is the one piece of storyteller comp state the game
/// does not save. <c>Initialize</c> sets it from the clock when it runs: true when the game is already past
/// <c>minDaysPassed</c>. With <c>generateSkipped</c> false the comp's quest test is the exact interval after the
/// threshold (<c>IntervalsPassed == minDays * 60 + 1</c>); with it true the test is "the game tick is at or past
/// minDays * 60000". A storyteller def change by command builds the comps at the command tick on every running
/// client, a client that loads the save later builds them at its load tick, so the two could disagree about firing
/// the quest. The value is therefore the same on every path in a multifaction game: true. A game without colonies
/// keeps the game's own value, as 0.1.2 did: there every client builds the comps at the same tick (a host-only change
/// is one command, a join point reloads every client at once), so the clock already gives the same answer. Before the
/// threshold day the test is then false on every client (nothing fires early); from the threshold on it holds at the
/// first interval, on every client at the same tick, and once the quest exists the comp takes its refire branch, so
/// it fires once and not twice.
/// </summary>
[HarmonyPatch(typeof(StorytellerComp_RefiringUniqueQuest), nameof(StorytellerComp_RefiringUniqueQuest.Initialize))]
public static class RefiringQuestStatePatch
{
    static void Postfix(StorytellerComp_RefiringUniqueQuest __instance)
    {
        if (Multiplayer.Client == null || !ColonyDifficulty.MultifactionOn()) return;
        __instance.generateSkipped = true;
    }
}
