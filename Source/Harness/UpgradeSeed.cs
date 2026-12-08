using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Multiplayer.Harness;

/// What a seed's world save says that the upgrade row needs: whether it carries the 0.1.3 repair marker (a save of this tree's 0.1.3 line
/// always writes `colonyClockRules`, forced; a 0.1.2 save has no such node), the storyteller of each faction's world data as
/// `<def>/<difficulty>` by faction id (the spectator's and every other colony's), and the same text for the game's own storyteller,
/// which is colony A's (the host's): `savegame/game/storyteller`.
public sealed record SeedWorld(bool ClockRules, IReadOnlyDictionary<int, string> Storytellers, string? Game = null);

public sealed class UpgradeSeedException(string message) : Exception(message);

/// What the derive did: the command files it dropped and, for colony A (the game's storyteller) and colony B, the storyteller before and after as `<def>/<difficulty>`.
public sealed record UpgradeSeedResult(int DroppedCommandFiles, string Before, string After, string GameBefore = "none", string GameAfter = "none");

/// One field of the game's `Difficulty`, as `Difficulty.ExposeData` saves it (RimWorld 1.6.4871; a `Scribe_Values.Look` call, in the order of the calls):
/// its type, the default of the call (a value equal to it is not written, a missing node reads as it) and the field's initial value, as C# literals.
public sealed record DifficultyField(string Name, string Type, string LookDefault, string Initial);

/// <summary>
/// The derived seed of the row `upgrade-012`. A 0.1.2 harness cannot give one colony another storyteller or difficulty, and a host's
/// change of them on 0.1.2 is saved in the storyteller of that colony (FactionWorldData.ExposeData, lr-v0.1.2
/// Source/Client/Comp/World/FactionWorldData.cs:33, `Scribe_Deep.Look(ref storyteller, "storyteller")`; colony A's, the host's, is the
/// game's own, `savegame/game/storyteller`). The game's `Storyteller.ExposeData` writes `def`, `difficulty` (the difficulty def's name),
/// the incident queue and ticks, and then either `customDifficulty` (a whole `Difficulty`, only for the Custom def) or, for a built-in
/// difficulty, the five Anomaly values (`SetupNonCustomDifficultyAnomalySettings`; the dials of a built-in difficulty are not saved, the
/// game rebuilds them from the def at a load). The tool writes exactly those shapes, from the decompiled game: colony A becomes
/// Cassandra on the Custom difficulty as the storyteller UI would leave it for a host who picked Custom (a copy of Rough, `StorytellerUI`
/// `difficultyValues.CopyFrom(DifficultyDefOf.Rough)`, see <see cref="RoughValues"/>) with five dials of its own changed and its Anomaly fractions kept
/// (its classic mortars on, which is the Look call's default and so has no node); colony B becomes Randy on Rough, whose node a real save writes with the study factor 1.
/// It refuses every save whose shape it does not recognise, so a changed game or a seed of another kind never gets a partial edit.
/// It also drops the command files, which hold what 0.1.2's clients sent after the last join point, as this build's sync table moved.
/// </summary>
public static class UpgradeSeed
{
    public const string FromStoryteller = "Cassandra", FromDifficulty = "Peaceful", Storyteller = "Randy", Difficulty = "Rough";

    /// <summary>The difficulty def colony A holds in the derived seed (the game's Custom def, DifficultyRig.CustomDefName).</summary>
    public const string CustomDifficultyDef = "Custom";

    /// <summary>Colony A's classic mortars in the saved Custom difficulty: on. The world default (the spectator's storyteller) has them off, so
    /// the pin of a load (ColonyDifficulty.PinAfterLoad) must turn A's off. The Look call's default is `true`, so the save has no node for it.</summary>
    public const bool ClassicMortars = true, WorldClassicMortars = false;

    /// <summary>The dials colony A's Custom difficulty holds that no built-in def has (so a product that rebuilds the dials from a def fails), within the picker's ranges.</summary>
    public static readonly IReadOnlyList<(string Field, float Value)> CustomDials =
    [
        ("threatScale", 0.4f), ("cropYieldFactor", 2f), ("colonistMoodOffset", 7f), ("researchSpeedFactor", 1.5f), ("tradePriceFactorLoss", 0.25f),
    ];

    /// <summary>The values of Rough that differ from the class's initial values, and the study factor: a host who picks Custom in the storyteller UI gets
    /// `difficultyValues.CopyFrom(DifficultyDefOf.Rough)` (RimWorld 1.6.4871, `RimWorld.StorytellerUI.DrawStorytellerSelectionInterface`, the radio button of the
    /// Custom def), so the unchanged dials of a Custom node are Rough's. Source: Core Defs/Misc/DifficultyDefs/Difficulties.xml of 1.6.4871, def Rough
    /// (scariaRotChance 0.600, adaptationEffectFactor 0.9, nomadicMineableResourcesFactor 0.5; no studyEfficiencyFactor, so the DifficultyDef default 1), the
    /// other fields of Rough being the DifficultyDef defaults, which equal the class's initial values but for minThreatPointsRangeCeiling (70, the Look default).</summary>
    public static readonly IReadOnlyList<(string Field, float Value)> RoughValues =
    [
        ("scariaRotChance", 0.6f), ("adaptationEffectFactor", 0.9f), ("nomadicMineableResourcesFactor", 0.5f), ("studyEfficiencyFactor", 1f),
    ];

    /// <summary>Every field `Difficulty.ExposeData` saves with a `Scribe_Values.Look` call, in the order of the calls (read from the game's IL, RimWorld 1.6.4871;
    /// the same list as Tests/Helper/DifficultyDecompile.cs, which a test compares). `anomalyPlaystyleDef`, a `Scribe_Defs.Look`, follows them.</summary>
    public static readonly IReadOnlyList<DifficultyField> SavedFields =
    [
        new("threatScale", "float", "0f", "1f"),
        new("allowBigThreats", "bool", "false", "true"),
        new("allowIntroThreats", "bool", "false", "true"),
        new("allowCaveHives", "bool", "false", "true"),
        new("peacefulTemples", "bool", "false", "false"),
        new("allowViolentQuests", "bool", "false", "true"),
        new("babiesAreHealthy", "bool", "false", "false"),
        new("noBabiesOrChildren", "bool", "false", "false"),
        new("predatorsHuntHumanlikes", "bool", "false", "true"),
        new("scariaRotChance", "float", "0f", "0f"),
        new("colonistMoodOffset", "float", "0f", "0f"),
        new("tradePriceFactorLoss", "float", "0f", "0f"),
        new("cropYieldFactor", "float", "0f", "1f"),
        new("mineYieldFactor", "float", "0f", "1f"),
        new("butcherYieldFactor", "float", "0f", "1f"),
        new("fishingYieldFactor", "float", "1f", "1f"),
        new("researchSpeedFactor", "float", "0f", "1f"),
        new("diseaseIntervalFactor", "float", "0f", "1f"),
        new("enemyReproductionRateFactor", "float", "0f", "1f"),
        new("playerPawnInfectionChanceFactor", "float", "0f", "1f"),
        new("manhunterChanceOnDamageFactor", "float", "0f", "1f"),
        new("deepDrillInfestationChanceFactor", "float", "0f", "1f"),
        new("wastepackInfestationChanceFactor", "float", "0f", "1f"),
        new("nomadicMineableResourcesFactor", "float", "1f", "1f"),
        new("foodPoisonChanceFactor", "float", "0f", "1f"),
        new("maintenanceCostFactor", "float", "0f", "1f"),
        new("enemyDeathOnDownedChanceFactor", "float", "0f", "1f"),
        new("adaptationGrowthRateFactorOverZero", "float", "0f", "1f"),
        new("adaptationEffectFactor", "float", "0f", "1f"),
        new("questRewardValueFactor", "float", "0f", "1f"),
        new("raidLootPointsFactor", "float", "1f", "1f"),
        new("allowTraps", "bool", "true", "true"),
        new("allowTurrets", "bool", "true", "true"),
        new("allowMortars", "bool", "true", "true"),
        new("classicMortars", "bool", "true", "false"),
        new("allowExtremeWeatherIncidents", "bool", "true", "true"),
        new("fixedWealthMode", "bool", "false", "false"),
        new("fixedWealthTimeFactor", "float", "1f", "1f"),
        new("friendlyFireChanceFactor", "float", "0.4f", "0.4f"),
        new("allowInstantKillChance", "float", "1f", "1f"),
        new("lowPopConversionBoost", "float", "3f", "3f"),
        new("minThreatPointsRangeCeiling", "float", "70f", "0f"),
        new("adultAgingRate", "float", "1f", "1f"),
        new("childAgingRate", "float", "4f", "4f"),
        new("unwaveringPrisoners", "bool", "false", "true"),
        new("childRaidersAllowed", "bool", "true", "false"),
        new("anomalyThreatsInactiveFraction", "float", "0.08f", "0.08f"),
        new("anomalyThreatsActiveFraction", "float", "0.3f", "0.3f"),
        new("overrideAnomalyThreatsFraction", "float?", "null", "null"),
        new("studyEfficiencyFactor", "float", "1f", "1f"),
    ];

    public const string WorldEntry = "world/000_save";

    /// <summary>The largest world save the seed reader looks into (bytes, decompressed); a bigger one reads as unknown (`SeedInfo.World` null).</summary>
    private const long ReadLimit = 96L * 1024 * 1024;

    private static readonly Regex CommandEntry = new(@"^(world/000_cmds|maps/000_-?\d+_cmds)$", RegexOptions.CultureInvariant);

    // An entry's storyteller: the first one after its factionId and before the next entry's factionId (an entry without one does not take the next's).
    private static readonly Regex FactionStoryteller = new(
        @"<li><factionId>(?<id>-?\d+)</factionId>(?:(?!<factionId>).)*?<storyteller><def>(?<def>[^<]*)</def><difficulty>(?<difficulty>[^<]*)</difficulty>",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex GameStoryteller = new(
        @"<storyteller><def>(?<def>[^<]*)</def><difficulty>(?<difficulty>[^<]*)</difficulty>", RegexOptions.CultureInvariant);

    /// <summary>The storyteller of every faction's world data in the save text, `<def>/<difficulty>` by faction id.</summary>
    public static IReadOnlyDictionary<int, string> ReadStorytellers(string xml)
    {
        var result = new SortedDictionary<int, string>();
        var start = xml.IndexOf("<factionData>", StringComparison.Ordinal);
        if (start < 0) return result;
        var end = xml.IndexOf("</factionData>", start, StringComparison.Ordinal);
        foreach (Match m in FactionStoryteller.Matches(end < 0 ? xml[start..] : xml[start..end]))
            result[int.Parse(m.Groups["id"].Value)] = m.Groups["def"].Value + "/" + m.Groups["difficulty"].Value;
        return result;
    }

    /// <summary>The game's own storyteller (colony A's) of the save text as `<def>/<difficulty>`: the first storyteller before the faction data. Null when there is none.</summary>
    public static string? ReadGameStoryteller(string xml)
    {
        var end = xml.IndexOf("<factionData>", StringComparison.Ordinal);
        var m = GameStoryteller.Match(end < 0 ? xml : xml[..end]);
        return m.Success ? m.Groups["def"].Value + "/" + m.Groups["difficulty"].Value : null;
    }

    /// <summary>Reads a seed zip's world save; null when it holds none or it is too large to read.</summary>
    public static SeedWorld? Inspect(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return Inspect(zip);
    }

    public static SeedWorld? Inspect(ZipArchive zip)
    {
        var entry = zip.GetEntry(WorldEntry);
        if (entry == null || entry.Length > ReadLimit) return null;
        using var reader = new StreamReader(entry.Open(), new UTF8Encoding(false), true);
        var text = reader.ReadToEnd();
        return new SeedWorld(text.Contains("<colonyClockRules>", StringComparison.Ordinal), ReadStorytellers(text), ReadGameStoryteller(text));
    }

    private static string Text(float value) => value.ToString("G9", CultureInfo.InvariantCulture);

    private static float Float(string literal) => float.Parse(literal.TrimEnd('f'), CultureInfo.InvariantCulture);

    /// <summary>The `customDifficulty` node of colony A: every saved field in the game's order, a value equal to the call's default left out, as `Scribe_Values.Look` writes
    /// them (floats as the game prints them, `G9`; yes or no as `True` and `False`), then `anomalyPlaystyleDef`. The value of a field is the class's initial value, but for
    /// the <see cref="CustomDials"/>, <see cref="RoughValues"/> (what a copy of Rough holds), `minThreatPointsRangeCeiling` (the call's default), `classicMortars`
    /// (<see cref="ClassicMortars"/>) and the two Anomaly fractions that are A's own from its saved node.</summary>
    public static XElement CustomDifficultyNode(float inactiveFraction, float activeFraction, string playstyle)
    {
        var node = new XElement("customDifficulty");
        foreach (var field in SavedFields)
        {
            if (field.Type == "bool")
            {
                var value = field.Name == "classicMortars" ? ClassicMortars : bool.Parse(field.Initial);
                if (value != bool.Parse(field.LookDefault))
                    node.Add(new XElement(field.Name, value ? "True" : "False"));
            }
            else if (field.Type == "float")
            {
                var changed = CustomDials.Concat(RoughValues).Where(d => d.Field == field.Name).Select(d => (float?)d.Value).FirstOrDefault();
                var value = changed
                            ?? field.Name switch
                            {
                                "anomalyThreatsInactiveFraction" => inactiveFraction,
                                "anomalyThreatsActiveFraction" => activeFraction,
                                "minThreatPointsRangeCeiling" => Float(field.LookDefault),
                                _ => Float(field.Initial),
                            };
                if (value != Float(field.LookDefault))
                    node.Add(new XElement(field.Name, Text(value)));
            }
            // float?: overrideAnomalyThreatsFraction is null, which a save leaves out
        }

        node.Add(new XElement("anomalyPlaystyleDef", playstyle));
        return node;
    }

    private static readonly string[] AnomalyNodes =
        ["anomalyThreatsInactiveFraction", "anomalyThreatsActiveFraction", "studyEfficiencyFactor", "anomalyPlaystyleDef"];

    private static XElement Single(XElement parent, string name, string what)
    {
        var all = parent.Elements(name).ToList();
        return all.Count == 1 ? all[0] : throw new UpgradeSeedException($"{what} has {all.Count} {name} nodes, not the one a built-in difficulty saves: the shape is not the one this tool knows");
    }

    /// <summary>The world save text with colony A's (the game's) storyteller changed from Cassandra on Peaceful to Cassandra on a Custom difficulty, and colony
    /// <paramref name="faction"/>'s (B's) from Cassandra on Peaceful to Randy on Rough.
    /// When <paramref name="aFaction"/> is given, the game's own storyteller must be that colony's: 0.1.2 saves the current faction's data as the game's own objects
    /// (`currentFactionId`), so a join point cut by another colony would make `savegame/game/storyteller` that colony's. Refuses (UpgradeSeedException) any save that is not the shape described above.</summary>
    public static string EditWorld(string xml, int faction, int? aFaction = null)
    {
        xml = xml.TrimStart('\uFEFF');
        if (xml.Contains("<colonyClockRules>", StringComparison.Ordinal))
            throw new UpgradeSeedException(
                "the world save holds the repair marker colonyClockRules: a save of this tree's 0.1.3 line writes it at every save, so this is not a 0.1.2 world " +
                "(a 0.1.2 save has none; so has a save of a build between 0.1.2 and the commit that added the marker, which this check cannot tell from 0.1.2: read the build line of step 1)");
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException e)
        {
            throw new UpgradeSeedException("the world save is no XML: " + e.Message);
        }

        if (aFaction is { } a)
        {
            var current = doc.Descendants("currentFactionId").Select(e => e.Value).ToList();
            if (current.Count != 1 || current[0] != a.ToString())
                throw new UpgradeSeedException(
                    $"the world save's currentFactionId is {(current.Count == 1 ? current[0] : "missing or repeated")}, not colony A's {a}: `savegame/game/storyteller` is the storyteller of that " +
                    "colony, not of colony A, so the tool would edit the wrong one (export the seed from a run whose last join point was cut by colony A)");
        }

        var data = doc.Descendants("factionData").ToList();
        if (data.Count != 1)
            throw new UpgradeSeedException($"expected one factionData in the world save, found {data.Count}");
        var entries = (data[0].Element("values")?.Elements("li") ?? []).Where(li => (string?)li.Element("factionId") == faction.ToString()).ToList();
        if (entries.Count != 1)
            throw new UpgradeSeedException($"expected one world data entry of faction {faction}, found {entries.Count}");
        var teller = entries[0].Element("storyteller") ?? throw new UpgradeSeedException($"faction {faction} has no storyteller node");
        var game = (doc.Root?.Elements("game").Elements("storyteller") ?? []).ToList();
        if (game.Count != 1)
            throw new UpgradeSeedException($"expected one storyteller of the game (colony A's) in the world save, found {game.Count}");

        // Colony B: a built-in difficulty, Peaceful's nodes with Rough's study factor.
        var (def, difficulty, study) = Check(teller, $"faction {faction}");
        // Colony A, the game's own storyteller: the same shape, which becomes a Custom difficulty copied from its saved values.
        var (_, aDifficulty, _) = Check(game[0], "colony A (the game's own storyteller)");
        var inactive = Single(game[0], AnomalyNodes[0], "colony A").Value;
        var active = Single(game[0], AnomalyNodes[1], "colony A").Value;
        var playstyle = Single(game[0], AnomalyNodes[3], "colony A").Value;
        if (game[0].Elements("overrideAnomalyThreatsFraction").Any())
            throw new UpgradeSeedException("colony A has an overrideAnomalyThreatsFraction node: the shape is not the one this tool knows");

        def.Value = Storyteller;
        difficulty.Value = Difficulty;
        study.Value = "1";

        aDifficulty.Value = CustomDifficultyDef;
        foreach (var name in AnomalyNodes)
            game[0].Element(name)!.Remove();
        game[0].Add(CustomDifficultyNode(Float(inactive), Float(active), playstyle));

        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings
               {
                   Encoding = new UTF8Encoding(true), Indent = false, NewLineHandling = NewLineHandling.None,
                   OmitXmlDeclaration = doc.Declaration == null
               }))
            doc.Save(writer);
        return new UTF8Encoding(false).GetString(buffer.ToArray()).TrimStart('\uFEFF');
    }

    // A storyteller node of a built-in difficulty as 0.1.2 saves Peaceful for the economy seeds: Cassandra, Peaceful and a study factor of 2.
    private static (XElement Def, XElement Difficulty, XElement Study) Check(XElement teller, string who)
    {
        var def = teller.Element("def");
        var difficulty = teller.Element("difficulty");
        if (def == null || difficulty == null || teller.Elements("def").Count() != 1 || teller.Elements("difficulty").Count() != 1)
            throw new UpgradeSeedException($"the storyteller node of {who} has no single def and difficulty");
        if (def.Value != FromStoryteller || difficulty.Value != FromDifficulty)
            throw new UpgradeSeedException(
                $"the storyteller of {who} is {def.Value}/{difficulty.Value}, not {FromStoryteller}/{FromDifficulty} (the economy seeds' own)");
        var study = teller.Elements("studyEfficiencyFactor").ToList();
        if (study.Count != 1 || study[0].Value != "2")
            throw new UpgradeSeedException(
                $"the storyteller node of {who} has no studyEfficiencyFactor 2, the node Peaceful saves: the shape is not the one this tool knows");
        return (def, difficulty, study[0]);
    }

    /// <summary>Writes <paramref name="output"/> from <paramref name="input"/>: every entry but the command files as it was, the world
    /// save edited (colony A the game's, colony B <paramref name="faction"/>). Nothing is left behind when it refuses.</summary>
    public static UpgradeSeedResult Derive(string input, string output, int faction)
    {
        var tmp = output + ".tmp";
        try
        {
            string before, after, gameBefore, gameAfter;
            var dropped = 0;
            using (var src = ZipFile.OpenRead(input))
            {
                var world = src.GetEntry(WorldEntry) ?? throw new UpgradeSeedException($"{input} has no {WorldEntry} entry");
                string text;
                using (var r = new StreamReader(world.Open(), new UTF8Encoding(false), true))
                    text = r.ReadToEnd();
                before = ReadStorytellers(text).GetValueOrDefault(faction, "none");
                gameBefore = ReadGameStoryteller(text) ?? "none";
                var edited = EditWorld(text, faction, SeedInfo.FromZip("input", input).Colonies is { Count: >= 1 } colonies ? colonies[0].FactionId : null);
                after = ReadStorytellers(edited).GetValueOrDefault(faction, "none");
                gameAfter = ReadGameStoryteller(edited) ?? "none";

                using var dst = ZipFile.Open(tmp, ZipArchiveMode.Create);
                foreach (var entry in src.Entries)
                {
                    if (CommandEntry.IsMatch(entry.FullName))
                    {
                        dropped++;
                        continue;
                    }

                    byte[] bytes;
                    if (entry.FullName == WorldEntry)
                        bytes = new UTF8Encoding(true).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(edited)).ToArray();
                    else
                    {
                        using var s = entry.Open();
                        using var ms = new MemoryStream();
                        s.CopyTo(ms);
                        bytes = ms.ToArray();
                    }

                    using var o = dst.CreateEntry(entry.FullName).Open();
                    o.Write(bytes, 0, bytes.Length);
                }
            }

            File.Move(tmp, output, true);
            return new UpgradeSeedResult(dropped, before, after, gameBefore, gameAfter);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { }
            throw;
        }
    }
}

/// derive-upgrade-seed --in ZIP --out ZIP [--faction ID]
public static class UpgradeSeedVerb
{
    public const string Usage = "derive-upgrade-seed --in <exported 0.1.2 seed zip> --out <zip> [--faction <colony B's id, default the second colony of the zip>]: " +
                                "colony A (the game's own storyteller) takes a Custom difficulty with dials of its own, colony B takes Randy on Rough, the commands are dropped";

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var input = args.Option("in");
        var zip = args.Option("out");
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(zip) || args.Positional.Count != 0)
            return Fail(output);
        try
        {
            var faction = args.Option("faction") != null ? args.IntOption("faction", 0) : SecondColony(input);
            var r = UpgradeSeed.Derive(input, zip, faction);
            output.WriteLine($"derived {zip}: colony A {r.GameBefore} -> {r.GameAfter}, faction {faction} {r.Before} -> {r.After}, {r.DroppedCommandFiles} command file(s) dropped");
            return ExitCodes.Pass;
        }
        catch (Exception e) when (e is UpgradeSeedException or IOException or InvalidDataException or FormatException)
        {
            output.WriteLine(e.Message);
            return ExitCodes.Error;
        }
    }

    private static int SecondColony(string zipPath)
    {
        var colonies = SeedInfo.FromZip("input", zipPath).Colonies;
        if (colonies is not { Count: >= 2 })
            throw new UpgradeSeedException("the zip lists no second colony: give --faction <colony B's id>");
        return colonies[1].FactionId;
    }

    private static int Fail(TextWriter output)
    {
        output.WriteLine("usage: " + Usage);
        return ExitCodes.Error;
    }
}
