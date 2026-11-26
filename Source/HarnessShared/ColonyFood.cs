using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The meals the caravan's pawns take: the stack sizes for each pawn in order, or a refusal text when the food
/// that fits does not last.</summary>
public sealed record CaravanMealPlan(IReadOnlyList<IReadOnlyList<int>> PawnStacks, string? Refusal)
{
    /// <summary>The meals of every pawn together.</summary>
    public int Meals => PawnStacks.Sum(p => p.Sum());
}

/// <summary>The living pawns of a saved caravan and the survival meals they carry.</summary>
public sealed record CaravanFood(int Pawns, int Meals);

/// <summary>The food of the economy seeds' colonies and caravan (ledger ruling A93 c, deviation 27). Vanilla 1.6
/// forbids every Crashlanded starting item, so a colony starts with no food it may eat; the seeds allow the survival
/// meals and add a top-up that lasts the chain and the runs on it. The arithmetic and the readers of the saved food are
/// pure and live here; the driver and the facts verb call them.</summary>
public static class ColonyFood
{
    /// <summary>The meal the Crashlanded scenario ships and the top-up adds.</summary>
    public const string MealDefName = "MealSurvivalPack";

    /// <summary>Need_Food.BaseFoodFallPerTick 2.6666667E-05 times 60,000 ticks.</summary>
    public const double NutritionPerColonistPerDay = 1.6;

    public const int TicksPerDay = 60000;

    /// <summary>Nutrition and mass of one survival meal; a stack holds ten.</summary>
    public const double MealNutrition = 0.9;

    public const double MealMass = 0.3;
    public const int StackSize = 10;

    /// <summary>The nutrition of one pemmican, which the caravan already carries 20 of per pawn.</summary>
    public const double PemmicanNutrition = 0.05;

    /// <summary>MassUtility.Capacity is the body size times this many kilograms.</summary>
    public const double MassPerPawn = 35;

    /// <summary>The seed ticks the top-ups are sized for: one stock-read run moves map 0 by about 162,000 map ticks,
    /// and the chain and its runs reach a few hundred thousand more.</summary>
    public const int BudgetTicks = 1_000_000;

    /// <summary>The colonists a colony's top-up feeds.</summary>
    public const int BudgetColonists = 3;

    /// <summary>The survival meals the Crashlanded scenario gives a colony: 5 stacks of 10 in the pods and the stacks
    /// the map generation scatters, 57 on the seeds' maps.</summary>
    public const int CrashlandedKitMeals = 57;

    /// <summary>The kit's medicine: allowed too (ledger ruling A96 c), so a downed colonist is tended.</summary>
    public const string MedicineDefName = "MedicineIndustrial";

    /// <summary>The defs the seeds allow from the starting kit: the survival meals and the medicine.</summary>
    public static readonly IReadOnlyList<string> KitDefs = [MealDefName, MedicineDefName];

    /// <summary>What the pawns eat over the ticks.</summary>
    public static double NutritionNeeded(int pawns, int ticks) =>
        pawns * NutritionPerColonistPerDay * ticks / TicksPerDay;

    /// <summary>The whole meals that feed the pawns for the ticks after the nutrition already carried.</summary>
    public static int MealsFor(int pawns, int ticks, double carriedNutrition)
    {
        var missing = NutritionNeeded(pawns, ticks) - carriedNutrition;
        return missing <= 0 ? 0 : (int)Math.Ceiling(missing / MealNutrition - 1e-9);
    }

    /// <summary>The stacks of ten that hold the meals.</summary>
    public static int Stacks(int meals) => meals <= 0 ? 0 : (meals + StackSize - 1) / StackSize;

    /// <summary>The meals to add to a kit of <paramref name="have"/> meals so it holds <paramref name="needed"/>, in
    /// whole stacks.</summary>
    public static int TopUpMeals(int needed, int have) => Stacks(needed - have) * StackSize;

    /// <summary>The meals the caravan's pawns take for the ticks, in whole stacks of ten spread over the pawns (stack
    /// i goes to pawn i modulo the pawn count). The caravan holds as many stacks as fit under its capacity with
    /// <see cref="CaravanSpareMass"/> to spare after the mass it carries now (worn gear and inventory, as the game
    /// counts them), and no more than the ticks need after the nutrition already carried. A text replaces the plan when
    /// the caravan's food (the carried nutrition and those meals) lasts its pawns under <see cref="CaravanMinTicks"/>
    /// world ticks (or the ticks, when fewer) at <see cref="NutritionPerColonistPerDay"/> each; foraging is not
    /// counted.</summary>
    public static CaravanMealPlan CaravanMeals(int pawns, int ticks, double carriedNutrition, double massCarried,
        double capacity)
    {
        if (pawns <= 0)
            return new CaravanMealPlan([], null);
        var fit = (int)Math.Floor((capacity - massCarried - CaravanSpareMass) / (StackSize * MealMass) + 1e-9);
        var stacks = Math.Max(0, Math.Min(Stacks(MealsFor(pawns, ticks, carriedNutrition)), fit));
        var nutrition = carriedNutrition + stacks * StackSize * MealNutrition;
        var floor = Math.Min(ticks, CaravanMinTicks);
        if (nutrition < NutritionNeeded(pawns, floor) - 1e-9)
        {
            var lasts = Math.Floor(nutrition / (pawns * NutritionPerColonistPerDay) * TicksPerDay + 1e-6);
            return new CaravanMealPlan([], "the caravan cannot carry the meals that feed its pawns for " +
                floor + " ticks: its food lasts " + lasts.ToString("F0", CultureInfo.InvariantCulture) +
                " ticks with " + stacks + " stacks (" + massCarried.ToString("F1", CultureInfo.InvariantCulture) +
                " kg carried of " + capacity.ToString("F1", CultureInfo.InvariantCulture) + " kg)");
        }

        var perPawn = Enumerable.Range(0, pawns).Select(_ => new List<int>()).ToList();
        for (var i = 0; i < stacks; i++)
            perPawn[i % pawns].Add(StackSize);
        return new CaravanMealPlan(stacks == 0 ? [] : perPawn.Select(p => (IReadOnlyList<int>)p).ToList(), null);
    }

    /// <summary>The kilograms a caravan keeps free below its capacity after the meals.</summary>
    public const double CaravanSpareMass = 1.0;

    /// <summary>The world ticks the caravan's food must last for its pawns, or the seed is refused.</summary>
    public const int CaravanMinTicks = 600_000;

    /// <summary>The fewest pawns a trade seed's caravan holds: a caravan of one is immobilized by its own inventory,
    /// and when its last pawn dies it is gone.</summary>
    public const int MinCaravanPawns = 2;

    /// <summary>The seed fact that holds the living pawns of the caravan in the run's last saved world.</summary>
    public const string CaravanPawnsFact = "caravanPawns";

    /// <summary>A text when the seed's caravan is not known to hold two pawns, else null.</summary>
    public static string? CaravanRefusal(string seed, string? pawns, string? caravan)
    {
        var name = caravan == null ? "the caravan" : "caravan " + caravan;
        if (pawns == null)
            return $"{name} of seed {seed} has no {CaravanPawnsFact} fact: run facts on the run that saved it";
        if (int.TryParse(pawns, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= MinCaravanPawns)
            return null;
        return $"{name} of seed {seed} holds {pawns} pawn{(pawns == "1" ? "" : "s")}, needs {MinCaravanPawns}: " +
               "a caravan " +
               "of fewer is immobilized or gone, so every caravan row would test nothing; build the seed again";
    }

    /// <summary>Whether a map's starting pods are done: no pod falls, none stays closed and the kit's stacks are
    /// spawned.</summary>
    public static bool PodsSettled(int falling, int unopened, int kitStacks) =>
        falling == 0 && unopened == 0 && kitStacks > 0;

    // The save readers: the text of a saved map or world, as the facts verb reads server\Saved.

    private static XDocument Parse(string xml, string what)
    {
        try
        {
            return XDocument.Parse(xml);
        }
        catch (XmlException e)
        {
            throw new InvalidDataException($"the saved {what} is not readable: " + e.Message);
        }
    }

    /// <summary>Whether the text starts like an XML document, so a reader can take it up; the saves of a run always do.
    /// A text that starts like one but breaks later still throws InvalidDataException from the readers.</summary>
    public static bool IsXml(string text) => text.TrimStart().StartsWith("<", StringComparison.Ordinal);

    private static int StackOf(XElement thing) =>
        int.TryParse((string?)thing.Element("stackCount"), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n
            : 1;

    private static bool Living(XElement pawn) =>
        (string?)pawn.Element("healthTracker")?.Element("healthState") != "Dead";

    // The living humans of the faction among a map's things.
    private static IEnumerable<XElement> ColonistsOf(XDocument doc, int faction) =>
        doc.Descendants("thing").Where(t => (string?)t.Attribute("Class") == "Pawn" &&
                                            (string?)t.Element("def") == "Human" &&
                                            (string?)t.Element("faction") == "Faction_" +
                                            faction.ToString(CultureInfo.InvariantCulture) && Living(t));

    /// <summary>The survival meals of a map that the faction's allowed set holds (its customFactionMapData unforbidden
    /// list), counted in stacked meals.</summary>
    public static int AllowedMeals(string mapXml, int faction)
    {
        var doc = Parse(mapXml, "map");
        var id = faction.ToString(CultureInfo.InvariantCulture);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in doc.Descendants("customFactionMapData").Descendants("values").Elements("li"))
            if ((string?)entry.Element("factionId") == id)
                foreach (var thing in entry.Element("unforbidden")?.Elements("li") ?? [])
                    allowed.Add(thing.Value);
        return doc.Descendants("thing")
            .Where(t => (string?)t.Element("def") == MealDefName &&
                        allowed.Contains("Thing_" + (string?)t.Element("id")))
            .Sum(StackOf);
    }

    /// <summary>The living humans of the faction on a map.</summary>
    public static int Colonists(string mapXml, int faction) => ColonistsOf(Parse(mapXml, "map"), faction).Count();

    /// <summary>The living humans of the faction on a map that carry a Malnutrition hediff.</summary>
    public static int Hungry(string mapXml, int faction) =>
        ColonistsOf(Parse(mapXml, "map"), faction).Count(p => p.Descendants("hediffs").Elements("li")
            .Any(h => (string?)h.Element("def") == "Malnutrition"));

    /// <summary>The caravan's living pawns and the survival meals in their inventories, read through the caravan's
    /// Thing_ references into the world's pawns; null when the world holds no caravan of that id. A reference the save
    /// does not list as a pawn is not counted.</summary>
    public static CaravanFood? CaravanOf(string worldXml, string caravanId)
    {
        var doc = Parse(worldXml, "world");
        var caravan = doc.Descendants("li").FirstOrDefault(l => (string?)l.Attribute("Class") == "Caravan" &&
                                                                (string?)l.Element("ID") == caravanId);
        if (caravan == null) return null;
        var refs = (caravan.Element("pawns")?.Element("innerList")?.Elements("li") ?? [])
            .Select(l => l.Value.StartsWith("Thing_", StringComparison.Ordinal) ? l.Value.Substring(6) : l.Value)
            .ToList();
        var wanted = new HashSet<string>(refs, StringComparer.Ordinal);
        var pawns = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var l in doc.Descendants("li"))
        {
            var id = (string?)l.Element("id");
            if (id != null && wanted.Contains(id) && l.Element("healthTracker") != null)
                pawns.TryAdd(id, l);
        }

        var count = 0;
        var meals = 0;
        foreach (var id in refs)
        {
            if (!pawns.TryGetValue(id, out var pawn) || !Living(pawn)) continue;
            count++;
            var items = pawn.Element("inventory")?.Element("innerContainer")?.Element("innerList")?.Elements("li");
            foreach (var item in items ?? [])
                if ((string?)item.Element("def") == MealDefName)
                    meals += StackOf(item);
        }

        return new CaravanFood(count, meals);
    }

    // The argument forms.

    private static readonly Regex StartingItem =
        new(@"^([A-Za-z0-9_]+):([1-9][0-9]{0,5})$", RegexOptions.CultureInvariant);

    private static readonly Regex DefName = new(@"^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant);

    /// <summary>A text when the create-faction item is not Def:count with a count of 1 or more, else null.</summary>
    public static string? CheckStartingItem(string text) => StartingItem.IsMatch(text)
        ? null
        : $"the starting item must be Def:count with a count of 1 or more, got '{text}'";

    /// <summary>The def and the count of a create-faction item; throws FormatException for a bad one.</summary>
    public static (string Def, int Count) ParseStartingItem(string text)
    {
        var m = StartingItem.Match(text);
        if (!m.Success)
            throw new FormatException(CheckStartingItem(text));
        return (m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>A text when the unforbid defs are not a comma list of def names, else null.</summary>
    public static string? CheckDefList(string text) =>
        text.Length > 0 && text.Split(',').All(d => DefName.IsMatch(d))
            ? null
            : $"the defs must be a comma list of def names, got '{text}'";

    /// <summary>The def names of an unforbid list; throws FormatException for a bad one.</summary>
    public static string[] ParseDefList(string text)
    {
        if (CheckDefList(text) is { } bad)
            throw new FormatException(bad);
        return text.Split(',');
    }
}
