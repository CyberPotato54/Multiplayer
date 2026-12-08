using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The pure half of the colony difficulty rows: the table of dial names the verbs and read keys accept, the text of a
/// reading, the argument rules of the verbs and the naming of a colony in a read subject. The driver reads and sends; the rules
/// that can be tested live here.</summary>
public static class DifficultyRig
{
    public enum DialKind { Float, Bool }

    /// <summary>One field of the game's Difficulty. `Settable` is false for a field no command may carry (the saved field that
    /// is not a dial).</summary>
    public sealed record Dial(string Name, DialKind Kind, bool Settable = true);

    /// <summary>The dials a verb may set and a read key may name, by field name, in the order of a `dial-line`. The floats are the
    /// ranged dials of the product's DifficultyRanges, then its flags, then the saved field that is no dial, then the one field
    /// the game does not save (childShamblersAllowed: a reload gives its initial value, so a row reads it before and after).
    /// DifficultyRigTest checks the table against the product's tables and the decompile transcription.</summary>
    public static readonly IReadOnlyList<Dial> Dials =
    [
        new("threatScale", DialKind.Float), new("wastepackInfestationChanceFactor", DialKind.Float),
        new("cropYieldFactor", DialKind.Float), new("mineYieldFactor", DialKind.Float),
        new("butcherYieldFactor", DialKind.Float), new("fishingYieldFactor", DialKind.Float),
        new("researchSpeedFactor", DialKind.Float), new("questRewardValueFactor", DialKind.Float),
        new("raidLootPointsFactor", DialKind.Float), new("tradePriceFactorLoss", DialKind.Float),
        new("maintenanceCostFactor", DialKind.Float), new("scariaRotChance", DialKind.Float),
        new("enemyDeathOnDownedChanceFactor", DialKind.Float), new("nomadicMineableResourcesFactor", DialKind.Float),
        new("lowPopConversionBoost", DialKind.Float), new("overrideAnomalyThreatsFraction", DialKind.Float),
        new("anomalyThreatsInactiveFraction", DialKind.Float), new("anomalyThreatsActiveFraction", DialKind.Float),
        new("studyEfficiencyFactor", DialKind.Float), new("childAgingRate", DialKind.Float),
        new("adultAgingRate", DialKind.Float), new("colonistMoodOffset", DialKind.Float),
        new("foodPoisonChanceFactor", DialKind.Float), new("manhunterChanceOnDamageFactor", DialKind.Float),
        new("playerPawnInfectionChanceFactor", DialKind.Float), new("diseaseIntervalFactor", DialKind.Float),
        new("enemyReproductionRateFactor", DialKind.Float), new("deepDrillInfestationChanceFactor", DialKind.Float),
        new("friendlyFireChanceFactor", DialKind.Float), new("allowInstantKillChance", DialKind.Float),
        new("adaptationGrowthRateFactorOverZero", DialKind.Float), new("adaptationEffectFactor", DialKind.Float),
        new("fixedWealthTimeFactor", DialKind.Float),
        new("allowBigThreats", DialKind.Bool), new("allowViolentQuests", DialKind.Bool),
        new("allowIntroThreats", DialKind.Bool), new("predatorsHuntHumanlikes", DialKind.Bool),
        new("allowExtremeWeatherIncidents", DialKind.Bool), new("noBabiesOrChildren", DialKind.Bool),
        new("babiesAreHealthy", DialKind.Bool), new("childRaidersAllowed", DialKind.Bool),
        new("peacefulTemples", DialKind.Bool), new("allowCaveHives", DialKind.Bool),
        new("unwaveringPrisoners", DialKind.Bool), new("allowTraps", DialKind.Bool),
        new("allowTurrets", DialKind.Bool), new("allowMortars", DialKind.Bool), new("classicMortars", DialKind.Bool),
        new("fixedWealthMode", DialKind.Bool),
        new("minThreatPointsRangeCeiling", DialKind.Float, Settable: false),
        new("childShamblersAllowed", DialKind.Bool),
    ];

    /// <summary>The name of the game's custom difficulty def (core Difficulties.xml, the def with isCustom), as the rows read
    /// it. The driver refuses a game whose custom def is named otherwise.</summary>
    public const string CustomDefName = "Custom";

    /// <summary>The unsaved dial: what a reload gives is the field's initial value, never the one a command carried.</summary>
    public const string UnsavedDial = "childShamblersAllowed";

    public static Dial? Find(string name)
    {
        foreach (var dial in Dials)
            if (dial.Name == name)
                return dial;
        return null;
    }

    public static bool IsDial(string name) => Find(name) != null;

    /// <summary>A float as a reading prints it: the shortest text that reads back as the same float (0.1, 1, 2.5), with the
    /// invariant culture.</summary>
    public static string FormatFloat(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static string FormatBool(bool value) => value ? "true" : "false";

    /// <summary>The text a `dial-line` read holds: name=value pairs in table order joined by `;`, then the playstyle name.
    /// `values` has one text per dial of <see cref="Dials"/>, in table order.</summary>
    public static string Line(IReadOnlyList<string> values, string playstyle)
    {
        var parts = new List<string>();
        for (var i = 0; i < Dials.Count; i++)
            parts.Add(Dials[i].Name + "=" + values[i]);
        parts.Add("playstyle=" + playstyle);
        return string.Join(";", parts);
    }

    /// <summary>The 16 hex digits of the FNV-1a hash of a dial line: the short text a row binds and compares.</summary>
    public static string Hash(string line) => Fnv64.Of(line).ToString("x16", CultureInfo.InvariantCulture);

    // ---- the verbs' arguments: field=value pairs ----

    /// <summary>One `field=value` argument of difficulty-set, parsed: the field, and the value as a float or a bool.</summary>
    public sealed record Assignment(Dial Dial, float Number, bool Flag);

    /// <summary>The assignments of the arguments from `start` on, or the reason one is refused.</summary>
    public static IReadOnlyList<Assignment>? ParseAssignments(IReadOnlyList<string> args, int start, out string? reason)
    {
        reason = null;
        var result = new List<Assignment>();
        var seen = new HashSet<string>();
        for (var i = start; i < args.Count; i++)
        {
            var eq = args[i].IndexOf('=');
            if (eq <= 0 || eq == args[i].Length - 1)
            {
                reason = $"a dial is written field=value, got '{args[i]}'";
                return null;
            }

            var name = args[i].Substring(0, eq);
            var text = args[i].Substring(eq + 1);
            if (Find(name) is not { } dial)
            {
                reason = $"'{name}' is no dial of the table: " + string.Join(", ", Dials.Select(d => d.Name));
                return null;
            }

            if (!dial.Settable)
            {
                reason = $"'{name}' is read only";
                return null;
            }

            if (!seen.Add(name))
            {
                reason = $"'{name}' is set twice";
                return null;
            }

            if (dial.Kind == DialKind.Bool)
            {
                if (text != "true" && text != "false")
                {
                    reason = $"{name} takes true or false, got '{text}'";
                    return null;
                }

                result.Add(new Assignment(dial, 0f, text == "true"));
            }
            else
            {
                // The range is the product's to refuse, so a row can send an out of range value; a number that is not finite
                // is no number of a plan.
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                    float.IsNaN(number) || float.IsInfinity(number))
                {
                    reason = $"{name} takes a number, got '{text}'";
                    return null;
                }

                result.Add(new Assignment(dial, number, false));
            }
        }

        return result;
    }

    // ---- the plan checks of the verbs ----

    private static string? Faction(string verb, string arg) =>
        DlcChecks.IdOrName(arg) ? null : $"{verb}: the faction must be a faction id or a $name, got '{arg}'";

    private static string? Def(string verb, string what, string arg) =>
        DlcChecks.IsDefName(arg) ? null : $"{verb}: the {what} must be one def name, got '{arg}'";

    /// <summary>difficulty-set and forge-difficulty-set: a colony, a difficulty def and any number of field=value dials. The
    /// reason the arguments are refused, or null.</summary>
    public static string? CheckSet(string verb, IReadOnlyList<string> args)
    {
        if (args.Count < 2)
            return $"{verb} takes a faction, a difficulty def and field=value dials, got {args.Count} arguments";
        if (Faction(verb, args[0]) is { } faction)
            return faction;
        if (Def(verb, "difficulty def", args[1]) is { } def)
            return def;
        ParseAssignments(args, 2, out var reason);
        return reason == null ? null : $"{verb}: {reason}";
    }

    /// <summary>storyteller-set and forge-admin-apply: a colony and one def name (the storyteller def, or for the admin forge the
    /// difficulty def).</summary>
    public static string? CheckColonyAndDef(string verb, string what, IReadOnlyList<string> args)
    {
        if (args.Count != 2)
            return $"{verb} takes 2 arguments, got {args.Count}";
        return Faction(verb, args[0]) ?? Def(verb, what, args[1]);
    }

    public static string? CheckColonyOnly(string verb, IReadOnlyList<string> args)
    {
        if (args.Count != 1)
            return $"{verb} takes 1 arguments, got {args.Count}";
        return Faction(verb, args[0]);
    }

    public static string? CheckMode(IReadOnlyList<string> args)
    {
        const string verb = "forge-difficulty-mode";
        if (args.Count != 1)
            return $"{verb} takes 1 arguments, got {args.Count}";
        return args[0] is "free" or "locked" ? null : $"{verb}: the mode must be free or locked, got '{args[0]}'";
    }

    // ---- a colony named in a read subject ----

    public const string Spectator = "spectator", Newest = "newest";

    /// <summary>A colony in a read subject: a faction id or a $name, the word `spectator` (the world default's faction) or the
    /// word `newest` (the real colony with the highest faction id on the reading PC).</summary>
    public static bool IsColonyRef(string text) => DlcChecks.IdOrName(text) || text == Spectator || text == Newest;

    /// <summary>`&lt;colony&gt;:&lt;dial&gt;`.</summary>
    public static bool IsColonyDial(string subject)
    {
        var colon = subject.IndexOf(':');
        return colon > 0 && IsColonyRef(subject.Substring(0, colon)) && IsDial(subject.Substring(colon + 1));
    }

    /// <summary>`&lt;colony&gt;:&lt;colony&gt;`.</summary>
    public static bool IsColonyPair(string subject)
    {
        var colon = subject.IndexOf(':');
        return colon > 0 && IsColonyRef(subject.Substring(0, colon)) && IsColonyRef(subject.Substring(colon + 1));
    }

    /// <summary>`&lt;map id&gt;:&lt;map id&gt;`.</summary>
    public static bool IsMapPair(string subject)
    {
        var colon = subject.IndexOf(':');
        return colon > 0 && DlcChecks.IdOrName(subject.Substring(0, colon)) && DlcChecks.IdOrName(subject.Substring(colon + 1));
    }

    /// <summary>The faction id a colony reference names, from the ids of the real colonies and the spectator on the reading
    /// PC; null when it names none (a number that is no such faction counts as that faction: the read reports none).</summary>
    public static int? Resolve(string text, IReadOnlyCollection<int> realColonies, int? spectator)
    {
        if (text == Spectator)
            return spectator;
        if (text == Newest)
        {
            int? best = null;
            foreach (var id in realColonies)
                if (best == null || id > best)
                    best = id;
            return best;
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    /// <summary>The threat scale of the probe of `threat-probe`: the range maximum of the dial (DifficultyRanges), so the probe
    /// is the largest the picker can send. A test compares it with the range table.</summary>
    public const float ProbeThreatScale = 5f;

    /// <summary>The reading of `threat-points`: the threat points as a whole number (rounded half away from zero, never below 0),
    /// or `nan` for a value that is no number.</summary>
    public static string WholePoints(float points) =>
        float.IsNaN(points) ? "nan"
            : ((long)Math.Round(Math.Max(points, 0f), MidpointRounding.AwayFromZero)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The reading of `threat-ratio`: the threat points of the first map as a whole percent of the second's (100 is
    /// equal), or `none` when the second map's points are not above zero.</summary>
    public static string Percent(float first, float second) =>
        second > 0f ? ((long)Math.Round(first / second * 100.0, MidpointRounding.AwayFromZero)).ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";
}
