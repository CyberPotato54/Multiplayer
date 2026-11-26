using System.Globalization;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>One colonist's reading of the fields TimestampFixer does not touch (plan visit link, Task 25b, deviation
/// 28): the stamps a link's time shift would leave wrong. Abilities hold each ability's cooldown end tick and Shots
/// each verb's last shot tick, both as name and tick. Values only.</summary>
public sealed record ProbeReading(string Name, int MapId, int MapTicks, int PawnId, long Age, int Sleep, int Lovin,
    int Escape, IReadOnlyList<(string Name, int Tick)> Abilities, int Xp, int Job, int Ingest, int Combat, int Rec,
    int Wearout, IReadOnlyList<(string Name, int Tick)> Shots)
{
    public bool Equals(ProbeReading? other) =>
        other != null && Name == other.Name && MapId == other.MapId && MapTicks == other.MapTicks &&
        PawnId == other.PawnId && Age == other.Age && Sleep == other.Sleep && Lovin == other.Lovin &&
        Escape == other.Escape && Abilities.SequenceEqual(other.Abilities) && Xp == other.Xp && Job == other.Job &&
        Ingest == other.Ingest && Combat == other.Combat && Rec == other.Rec && Wearout == other.Wearout &&
        Shots.SequenceEqual(other.Shots);

    public override int GetHashCode()
    {
        var h = 17;
        foreach (var n in new[] { MapId, MapTicks, PawnId, Sleep, Lovin, Escape, Xp, Job, Ingest, Combat, Rec, Wearout,
                     Abilities.Count, Shots.Count })
            h = unchecked(h * 31 + n);
        return unchecked(h * 31 + Name.GetHashCode()) ^ Age.GetHashCode();
    }
}

/// <summary>The driver's "probe name=&lt;n&gt; map=&lt;m&gt; pawn=&lt;id&gt; ..." event, one per free colonist: a pure
/// formatter and parser. An empty list is a dash.</summary>
public static class ProbeLine
{
    public const string EventName = "probe";

    private const string Dash = "-";

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Pairs(IEnumerable<(string Name, int Tick)> pairs)
    {
        var text = string.Join(",", pairs.Select(p => p.Name + ":" + N(p.Tick)));
        return text.Length == 0 ? Dash : text;
    }

    public static (string Key, string Value)[] Fields(ProbeReading r) => new[]
    {
        ("name", r.Name),
        ("map", N(r.MapId)),
        ("pawn", N(r.PawnId)),
        ("mapTicks", N(r.MapTicks)),
        ("age", N(r.Age)),
        ("sleep", N(r.Sleep)),
        ("lovin", N(r.Lovin)),
        ("escape", N(r.Escape)),
        ("abilities", Pairs(r.Abilities)),
        ("xp", N(r.Xp)),
        ("job", N(r.Job)),
        ("ingest", N(r.Ingest)),
        ("combat", N(r.Combat)),
        ("rec", N(r.Rec)),
        ("wear", N(r.Wearout)),
        ("shots", Pairs(r.Shots))
    };

    /// <summary>Reads a "probe" event back. False for another event, a missing field or a value that does not
    /// parse.</summary>
    public static bool TryParse(HarnessEvent e, out ProbeReading reading)
    {
        reading = null!;
        if (e.Name != EventName)
            return false;
        var name = e.Get("name");
        var map = e.GetInt("map");
        var pawn = e.GetInt("pawn");
        var mapTicks = e.GetInt("mapTicks");
        var ageText = e.Get("age");
        var sleep = e.GetInt("sleep");
        var lovin = e.GetInt("lovin");
        var escape = e.GetInt("escape");
        var xp = e.GetInt("xp");
        var job = e.GetInt("job");
        var ingest = e.GetInt("ingest");
        var combat = e.GetInt("combat");
        var rec = e.GetInt("rec");
        var wear = e.GetInt("wear");
        if (name == null || map == null || pawn == null || mapTicks == null || ageText == null || sleep == null ||
            lovin == null || escape == null || xp == null || job == null || ingest == null || combat == null ||
            rec == null || wear == null)
            return false;
        if (!long.TryParse(ageText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var age))
            return false;
        if (!TryPairs(e.Get("abilities"), out var abilities) || !TryPairs(e.Get("shots"), out var shots))
            return false;
        reading = new ProbeReading(name, map.Value, mapTicks.Value, pawn.Value, age, sleep.Value, lovin.Value,
            escape.Value, abilities, xp.Value, job.Value, ingest.Value, combat.Value, rec.Value, wear.Value, shots);
        return true;
    }

    private static bool TryPairs(string? text, out List<(string, int)> pairs)
    {
        pairs = new List<(string, int)>();
        if (text == null)
            return false;
        if (text == Dash)
            return true;
        foreach (var part in text.Split(','))
        {
            var colon = part.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(part.Substring(colon + 1), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var tick))
                return false;
            pairs.Add((part.Substring(0, colon), tick));
        }

        return true;
    }
}
