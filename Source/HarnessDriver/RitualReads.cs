using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Multiplayer.Harness.Shared;
using RimWorld;
using Verse;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies, and no lambda of Mp takes or captures one. The reads of the
    // ritual obligation rows (v0.1.3, IDEO-4) are pure reads: they enumerate the colony's pawns and the ritual precepts' active
    // obligations and write nothing, draw no random number and push no faction. The colonists that should hold an obligation are
    // judged with the rule of the game's own triggers (RitualObligationTrigger_Scarification and _Blinding.Recache), applied
    // to the pawns of the colony named, not to the faction the game has pushed, which differs between the two roles of a multifaction game.
    internal static partial class Mp
    {
        // A colony's pawn as the game's own IsColonist judges it, for a faction that is not the one pushed now: humanlike, in the
        // faction, a slave only when it is secure, not a subhuman.
        private static bool IsColonistOf(Pawn pawn, Faction faction) =>
            pawn.Faction == faction && pawn.RaceProps.Humanlike && (!pawn.IsSlave || pawn.guest.SlaveIsSecure) && !pawn.IsSubhuman;

        private static Faction ColonyFaction(string subject)
        {
            var id = ColonyId(subject);
            return id == null ? null : FactionById(id.Value);
        }

        // The ritual precepts of the colony's ideoligions that hold a trigger of the kind, with their ritual name.
        private static List<Precept_Ritual> RitualsOf(Faction faction, Type trigger)
        {
            var list = new List<Precept_Ritual>();
            if (faction == null || faction.ideos == null)
                return list;
            foreach (var ideo in faction.ideos.AllIdeos)
                foreach (var precept in ideo.PreceptsListForReading)
                    if (precept is Precept_Ritual ritual && ritual.obligationTriggers.Any(t => trigger.IsInstanceOfType(t)))
                        list.Add(ritual);
            return list;
        }

        private static bool Holds(Precept_Ritual ritual, Pawn pawn)
        {
            if (ritual.activeObligations == null)
                return false;
            foreach (var obligation in ritual.activeObligations)
                if (obligation.targetA.Thing == pawn)
                    return true;
            return false;
        }

        /// <summary>How many of the colony's pawns should hold the obligation of each ritual of the two kinds and do, in the order
        /// Scarification, Blinding (a ritual of an ideoligion the colony holds more than once counts once per precept).</summary>
        public static List<RitualCoverage> RitualCoverageOf(Faction faction)
        {
            var coverage = new List<RitualCoverage>();
            if (faction == null)
                return coverage;
            var pawns = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive.Where(p => IsColonistOf(p, faction)).ToList();
            foreach (var ritual in RitualsOf(faction, typeof(RitualObligationTrigger_Scarification)))
            {
                var should = pawns.Where(p => p.Ideo != null && p.Ideo == ritual.ideo && !p.IsPrisoner &&
                                              ritual.ideo.RequiredScars > p.health.hediffSet.GetHediffCount(HediffDefOf.Scarification)).ToList();
                coverage.Add(new RitualCoverage(RitualRows.Scarification, should.Count(p => Holds(ritual, p)), should.Count));
            }

            foreach (var ritual in RitualsOf(faction, typeof(RitualObligationTrigger_Blinding)))
            {
                var should = pawns.Where(p => p.Ideo != null && p.Ideo == ritual.ideo && !p.IsPrisoner &&
                                              p.health.hediffSet.GetNotMissingParts().Any(part => part.def == BodyPartDefOf.Eye)).ToList();
                coverage.Add(new RitualCoverage(RitualRows.Blinding, should.Count(p => Holds(ritual, p)), should.Count));
            }

            return coverage;
        }

        /// <summary>`ritual-gaps` (the text) and `ritual-gap-count` (the number) of a colony; none for a colony the PC does not
        /// know.</summary>
        public static string RitualGapsText(string subject, bool count)
        {
            var faction = ColonyFaction(subject);
            if (faction == null)
                return "none";
            var coverage = RitualCoverageOf(faction);
            return count
                ? RitualRows.GapCount(coverage).ToString(CultureInfo.InvariantCulture)
                : RitualRows.GapsText(coverage);
        }

        /// <summary>The map clock of the colony's first home map (the lowest map id whose parent faction is the colony), as a whole
        /// number; none when the colony has no map.</summary>
        public static string ColonyTicksText(string subject)
        {
            var faction = ColonyFaction(subject);
            if (faction == null)
                return "none";
            Map first = null;
            foreach (var map in Find.Maps)
                if (map.ParentFaction == faction && (first == null || map.uniqueID < first.uniqueID))
                    first = map;
            return first == null ? "none" : MapTicks(first).ToString(CultureInfo.InvariantCulture);
        }

        // The saved stamp of an obligation: a private field of RitualObligation.
        private static int StampOf(RitualObligation obligation) => FieldInt(obligation, "triggeredTick");

        // The (pawn id, stamp) of every obligation of the rituals of a colony's ideoligions that hold a trigger of the kind.
        private static List<KeyValuePair<int, int>> StampsOf(Faction faction, Type trigger)
        {
            var list = new List<KeyValuePair<int, int>>();
            foreach (var ritual in RitualsOf(faction, trigger))
                if (ritual.activeObligations != null)
                    foreach (var obligation in ritual.activeObligations)
                        list.Add(new KeyValuePair<int, int>(obligation.targetA.Thing == null ? -1 : obligation.targetA.Thing.thingIDNumber,
                            StampOf(obligation)));
            return list;
        }

        /// <summary>`ritual-age` (the funeral of a member who died) and `ritual-corpse-age` (the funeral of a member whose corpse is
        /// gone): the age of the colony's newest obligation of the kind on the world clock, read between ticks (the world clock is the
        /// comp's worldTicks there, which is what the stamp of the product takes). none for a colony the PC does not know.</summary>
        public static string RitualAgeText(string subject, bool corpse)
        {
            var faction = ColonyFaction(subject);
            if (faction == null)
                return "none";
            var trigger = corpse ? typeof(RitualObligationTrigger_MemberCorpseDestroyed) : typeof(RitualObligationTrigger_MemberDied);
            var rituals = RitualsOf(faction, trigger);
            var stamps = StampsOf(faction, trigger).Select(p => p.Value).ToList();
            return RitualRows.AgeText(rituals.Count > 0, stamps, WorldTicks());
        }

        /// <summary>`clock-gap`: the map clock minus the world clock.</summary>
        public static string ClockGapText(int mapId) => RitualRows.GapText(TickableTicks(mapId), WorldTicks());

        /// <summary>`repair-phase`: the map clock's position in its game day (the product's repair runs at 30000), `gone` for a map
        /// that does not exist.</summary>
        public static string RepairPhaseText(int mapId) => RitualRows.PhaseText(TickableTicks(mapId));

        /// <summary>The ids of the pawns that hold an obligation of each ritual of the two kinds, per player faction: one read
        /// event per faction (`ritual.f<id>`), text `s=<ids> b=<ids> f=<pawn@stamp> c=<pawn@stamp>` (the funeral and corpse obligations with their saved stamps); and one per map (`phase.m<id>`) with the repair phase. The
        /// verdict compares the two roles' events at one tick.</summary>
        public static List<KeyValuePair<string, string>> RitualReadEvents()
        {
            var events = new List<KeyValuePair<string, string>>();
            foreach (var faction in Reads.PlayerFactions())
            {
                var scarified = new List<int>();
                foreach (var ritual in RitualsOf(faction, typeof(RitualObligationTrigger_Scarification)))
                    if (ritual.activeObligations != null)
                        foreach (var obligation in ritual.activeObligations)
                            if (obligation.targetA.Thing != null)
                                scarified.Add(obligation.targetA.Thing.thingIDNumber);
                var blinded = new List<int>();
                foreach (var ritual in RitualsOf(faction, typeof(RitualObligationTrigger_Blinding)))
                    if (ritual.activeObligations != null)
                        foreach (var obligation in ritual.activeObligations)
                            if (obligation.targetA.Thing != null)
                                blinded.Add(obligation.targetA.Thing.thingIDNumber);
                events.Add(new KeyValuePair<string, string>("ritual.f" + Reads.Num(faction.loadID),
                    "s=" + RitualRows.ListText(scarified) + " b=" + RitualRows.ListText(blinded) + " f=" +
                    RitualRows.StampsText(StampsOf(faction, typeof(RitualObligationTrigger_MemberDied))) + " c=" +
                    RitualRows.StampsText(StampsOf(faction, typeof(RitualObligationTrigger_MemberCorpseDestroyed)))));
            }

            foreach (var map in Find.Maps.OrderBy(m => m.uniqueID))
                events.Add(new KeyValuePair<string, string>("phase.m" + Reads.Num(map.uniqueID), RitualRows.PhaseText(MapTicks(map))));
            return events;
        }
    }

    /// <summary>ritual-read: each player faction's Scarification and Blinding obligations (the ids of the pawns that hold one) and each
    /// map's repair phase, as read events. Both roles run it as a tick step at one timer, so the verdict compares what the two
    /// PCs hold (Verdict.ReadDifferences). It reads no pushed faction and writes no game state.</summary>
    internal sealed class RitualReadVerb : Verb
    {
        private readonly PlanRunner runner;

        public RitualReadVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (Current.Game == null)
                throw new InvalidOperationException("ritual-read needs a game");
            foreach (var pair in Mp.RitualReadEvents())
                Reads.Write(runner, pair.Key, pair.Value);
        }
    }
}
