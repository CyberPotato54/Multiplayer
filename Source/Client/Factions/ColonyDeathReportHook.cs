using HarmonyLib;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

// Only the patch target is here, because the interface-only guard bans the name of that method in a file that only
// draws. The hook reads the letter and queues a line in ColonyReports; it changes nothing.
[HarmonyPatch(typeof(LetterStack), nameof(LetterStack.ReceiveLetter), typeof(Letter), typeof(string), typeof(int), typeof(bool))]
static class ColonyDeathReportHook
{
    static void Postfix(Letter let) => ColonyReports.OnDeathLetter(let);
}
