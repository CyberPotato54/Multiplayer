using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>How many of the colonists that should hold a ritual obligation hold one, for one ritual precept.</summary>
public sealed record RitualCoverage(string Ritual, int Covered, int Should);

/// <summary>
/// The pure rules of the ritual obligation rows (v0.1.3: IDEO-4, a colony created after the first has its Scarification and
/// Blinding obligations from its first ticks, and a colony from an older game gets them back at the daily repair tick). The
/// driver reads the game (the colony's pawns, the ritual precepts, their active obligations) and calls these.
/// </summary>
public static class RitualRows
{
    /// <summary>The two rituals whose obligation is made for every member (the two RitualObligationTrigger_EveryMember
    /// subclasses of the game).</summary>
    public const string Scarification = "Scarification", Blinding = "Blinding";

    /// <summary>A game day, and the tick of the day's own map clock at which the product's repair runs
    /// (RitualRepairRule: `mapTicks &gt; 0 &amp;&amp; mapTicks % 60000 == 30000`).</summary>
    public const int DayTicks = 60000, RepairOffset = 30000;

    /// <summary>The words of a reading that is not a gap: no ritual precept of the two kinds in the colony's ideoligions
    /// (the preset has neither, or the game is in classic mode), and no colonist that should hold an obligation.</summary>
    public const string NoRitual = "no-ritual", Nobody = "nobody", NoGaps = "none";

    /// <summary>`none` when every ritual covers every colonist that should hold an obligation; `no-ritual` when the colony has no
    /// ritual of the two kinds; `nobody` when it has one and no colonist should hold an obligation (a reading that proves
    /// nothing, so a row cannot pass on it); else `Ritual=covered/should` for every ritual, in the order given, joined by
    /// commas: `Scarification=0/4,Blinding=0/4`.</summary>
    public static string GapsText(IReadOnlyList<RitualCoverage> coverage)
    {
        if (coverage.Count == 0)
            return NoRitual;
        if (coverage.Sum(c => c.Should) == 0)
            return Nobody;
        if (coverage.All(c => c.Covered >= c.Should))
            return NoGaps;
        return string.Join(",", coverage.Select(c => $"{c.Ritual}={Num(c.Covered)}/{Num(c.Should)}"));
    }

    /// <summary>The number of colonists that should hold an obligation and do not; -1 for the readings that are no count
    /// (`no-ritual` and `nobody`). A watcher and a precondition use it: a number can be compared, the text cannot.</summary>
    public static int GapCount(IReadOnlyList<RitualCoverage> coverage) =>
        coverage.Count == 0 || coverage.Sum(c => c.Should) == 0
            ? -1
            : coverage.Sum(c => System.Math.Max(0, c.Should - c.Covered));

    /// <summary>The obligations of one ritual as the read event writes them: the sorted ids of the pawns that hold one, joined by
    /// `+`, or `-` for none. Two PCs that hold the same obligations write the same text.</summary>
    public static string ListText(IEnumerable<int> pawnIds)
    {
        var ids = pawnIds.OrderBy(i => i).ToList();
        return ids.Count == 0 ? "-" : string.Join("+", ids.Select(Num));
    }

    /// <summary>The nine days a funeral or corpse obligation lasts (RitualObligation.StageDays: 9) in ticks of the world clock.</summary>
    public const int ObligationLastsTicks = 9 * DayTicks;

    /// <summary>The reading of `ritual-age`: how old the newest funeral (or corpse) obligation of a colony is on the world clock,
    /// `world clock - triggeredTick`; `no-ritual` when the colony's ideoligions have no precept of that kind; `none` when there is
    /// no obligation. An obligation that is stamped on the world clock reads a small age, between 0 and the ticks that passed
    /// since it was made. One stamped on a map clock reads the gap between the map and the world: more than the nine days
    /// when the map is behind (the world's next ideo tick removes it), negative when the map is ahead.</summary>
    public static string AgeText(bool hasRitual, IReadOnlyList<int> stamps, int worldClock) =>
        !hasRitual ? NoRitual : stamps.Count == 0 ? "none" : Num(worldClock - stamps.Max());

    /// <summary>The reading of `ritual-corpse-skew`: the age of `ritual-corpse-age` as a number, `0` when there is no obligation (or
    /// no precept). The check on the clock of a stamp reads this one, so a corpse obligation that was not made is the leg
    /// precondition's business (the row ends inconclusive) and not a failed check; a stamp on the wrong clock still reads far
    /// outside the window.</summary>
    public static string SkewText(string ageText) => ageText is "none" or NoRitual ? "0" : ageText;

    /// <summary>The obligations of one colony as the read event writes them: `pawnId@stamp` for each, sorted, joined by `+`, or `-`.
    /// The stamp is the saved triggeredTick, so two PCs that stamped on the same clock write the same text.</summary>
    public static string StampsText(IEnumerable<KeyValuePair<int, int>> pawnAndStamp)
    {
        var list = pawnAndStamp.OrderBy(p => p.Key).ThenBy(p => p.Value).ToList();
        return list.Count == 0 ? "-" : string.Join("+", list.Select(p => Num(p.Key) + "@" + Num(p.Value)));
    }

    /// <summary>The reading of `clock-gap`: the map clock minus the world clock, `gone` for a map that does not exist. A time jump of
    /// a map or of the world is a gap of more than the nine days that an obligation lasts, which is what a row on the clock of a
    /// stamp needs to see a stamp on the wrong clock.</summary>
    public static string GapText(int mapTicks, int worldTicks) => mapTicks < 0 ? "gone" : Num(mapTicks - worldTicks);

    /// <summary>The position of a map clock in the game day, which the repair tick is a fixed point of.</summary>
    public static int Phase(int mapTicks) => mapTicks < 0 ? -1 : mapTicks % DayTicks;

    /// <summary>The reading of `repair-phase`: the phase, or `gone` for no map (the key's -1).</summary>
    public static string PhaseText(int mapTicks) => mapTicks < 0 ? "gone" : Num(Phase(mapTicks));

    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
}
