using HarmonyLib;
using Multiplayer.Common;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Patches;

/// <summary>
/// BIO-5: a baby that nobody named before its naming deadline gets the generated default name, from the simulation.
/// In the game the letter forces the naming dialog open at the deadline; DontAutoOpenLettersOnTimeout stops that in
/// multiplayer, and the old default choice only ran from OpenLetter, so it never ran and the placeholder stayed.
/// <para>
/// This runs in Pawn.TickRare, which every client runs for the same pawn in the same tick of the map. It acts only inside
/// the tick of the map that holds the pawn (AsyncTimeComp.tickingMap), where TicksGame is that map's mapTicks, the clock a
/// birth's deadline is on. A pawn that is not on a map, or that is on another map than the one ticking, waits. It reads
/// the pawn's saved name and deadline, the map clock and the pawn's thingIDNumber, and it draws names from a pushed Rand
/// state seeded with the pawn's id, so the map's random stream is untouched. It reads no letter, window, viewed map or
/// local faction, and it shows no message.
/// </para>
/// <para>
/// The default name is what the naming dialog shows when it opens: the generated first name, the nickname only when one
/// was set, the last name as it is. A name already chosen (the synced Pawn.Name setter also clears the deadline) is left
/// as it is.
/// </para>
/// </summary>
[HarmonyPatch(typeof(Pawn), nameof(Pawn.TickRare))]
static class BabyNamingDeadline
{
    static void Postfix(Pawn __instance) => Apply(__instance);

    internal static bool Apply(Pawn pawn)
    {
        if (Multiplayer.Client == null) return false;
        if (pawn.babyNamingDeadline < 0) return false;

        var map = pawn.MapHeld;
        if (map == null || AsyncTimeComp.tickingMap != map) return false;
        if (!BabyNamingRule.IsDue(pawn.babyNamingDeadline, Find.TickManager.TicksGame)) return false;

        // Cleared first, so a name generator that throws is not asked again every 250 ticks
        pawn.babyNamingDeadline = -1;

        if (pawn.Name is NameTriple current && current.First == "Baby".Translate().CapitalizeFirst())
        {
            var name = DefaultName(pawn, current);
            if (name != null)
                pawn.Name = name;
        }

        return true;
    }

    static Name DefaultName(Pawn pawn, NameTriple current)
    {
        Name generated;
        Rand.PushState();
        try
        {
            Rand.Seed = pawn.thingIDNumber;
            generated = PawnBioAndNameGenerator.GeneratePawnName(pawn, NameStyle.Full, xenotype: pawn.genes?.Xenotype);
        }
        finally
        {
            Rand.PopState();
        }

        var first = generated is NameTriple triple ? triple.First : (generated as NameSingle)?.Name;
        var name = new NameTriple(first ?? "", current.NickSet ? current.Nick : null, current.Last ?? "");
        if (name.IsValid) return name;

        // An empty first or last name: the generated name whole, or the placeholder stays
        return generated is NameTriple { IsValid: true } ? generated : null;
    }
}
