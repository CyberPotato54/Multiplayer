using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness;

namespace Tests.Harness;

/// <summary>
/// The derive tool of the upgrade seed (`derive-upgrade-seed`): it edits an exported 0.1.2 world save so that colony B holds another
/// storyteller and a built-in difficulty with other dials, colony A (the game's own storyteller) holds a Custom difficulty with dials of
/// its own and classic mortars on, and drops the commands that 0.1.2's clients sent after the last join point. It refuses a save whose
/// shape it does not recognise. The fixture is a small world save in the shape of the real one (the storyteller nodes as 0.1.2 saves
/// them; the real save's three nodes were read from the seed `two-colony-trade`: A is `savegame/game/storyteller`, the spectator 17 and B 18
/// are in `factionData`). The Custom node is checked against `DifficultyDecompile`, the list of `Difficulty.ExposeData`.
/// </summary>
[TestFixture]
public class UpgradeSeedTest
{
    private SavedFixture f = null!;

    [SetUp]
    public void SetUp() => f = new SavedFixture();

    [TearDown]
    public void TearDown() => f.Dispose();

    private const string Peaceful = "<def>Cassandra</def><difficulty>Peaceful</difficulty><incidentQueue><queuedIncidents /></incidentQueue>" +
        "<lastIncidentTick>162000</lastIncidentTick><anomalyThreatsInactiveFraction>0.0799999982</anomalyThreatsInactiveFraction>" +
        "<anomalyThreatsActiveFraction>0.300000012</anomalyThreatsActiveFraction><studyEfficiencyFactor>2</studyEfficiencyFactor>" +
        "<anomalyPlaystyleDef>Standard</anomalyPlaystyleDef>";

    private const string Bom = "﻿";

    internal static string World(string bTeller = Peaceful, string extra = "", string aTeller = Peaceful, int current = 16) =>
        Bom + "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<savegame><game><storyteller>" + aTeller + "</storyteller><world><components />" +
        "<mpWorldComp><timer>44582</timer><currentFactionId>" + current + "</currentFactionId><factionData><keys><li>17</li><li>18</li></keys><values>" +
        "<li><factionId>17</factionId><history /><storyteller>" + Peaceful + "</storyteller></li>" +
        "<li><factionId>18</factionId><history /><storyteller>" + bTeller + "</storyteller></li>" +
        "</values></factionData></mpWorldComp></world></game>" + extra + "</savegame>";

    private string Zip(string world, bool commands = true, string name = "in.zip", string colonies = "faction=16 map=0\nfaction=18 map=1\n")
    {
        var path = f.In(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string entry, byte[] bytes) { using var s = zip.CreateEntry(entry).Open(); s.Write(bytes, 0, bytes.Length); }
        Add("world/000_save", new UTF8Encoding(false).GetBytes(world));
        if (commands)
            Add("world/000_cmds", SavedFixture.Cmds(2, 7));
        Add("maps/000_0_save", [4, 5]);
        if (commands)
        {
            Add("maps/000_0_cmds", SavedFixture.Cmds(1, 8));
            Add("maps/000_-1_cmds", SavedFixture.Cmds(1, 9));
        }

        Add("maps/000_1_save", [6]);
        Add("info", SavedFixture.Info(40, 1200));
        Add("harness/colonies.txt", Encoding.UTF8.GetBytes(colonies));
        return path;
    }

    private static Dictionary<string, byte[]> Entries(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        });
    }

    // ---- what the Custom node holds: written out by hand, not computed from the tool's table ----

    // A host who picks Custom in the storyteller UI gets a copy of Rough (StorytellerUI.DrawStorytellerSelectionInterface: `difficultyValues.CopyFrom(DifficultyDefOf.Rough)`,
    // RimWorld 1.6.4871), then changes dials. Rough's values are Core Defs/Misc/DifficultyDefs/Difficulties.xml (threatScale 1, adaptationEffectFactor 0.9,
    // nomadicMineableResourcesFactor 0.5, scariaRotChance 0.6, mood 0, the rest the DifficultyDef defaults, study factor 1). The five dials changed on top: threatScale 0.4,
    // cropYieldFactor 2, colonistMoodOffset 7, researchSpeedFactor 1.5, tradePriceFactorLoss 0.25. A save leaves out a value equal to its Look call's default
    // (so no node for the flags that are true by default, for classicMortars on, fishingYieldFactor 1, raidLootPointsFactor 1, minThreatPointsRangeCeiling 70, the 0.08 and 0.3
    // Anomaly fractions and study factor 1); floats print as G9 (0.4f is 0.400000006, 0.6f is 0.600000024, 0.9f is 0.899999976).
    internal const string ExpectedCustomNode =
        "<customDifficulty><threatScale>0.400000006</threatScale><allowBigThreats>True</allowBigThreats><allowIntroThreats>True</allowIntroThreats>" +
        "<allowCaveHives>True</allowCaveHives><allowViolentQuests>True</allowViolentQuests><predatorsHuntHumanlikes>True</predatorsHuntHumanlikes>" +
        "<scariaRotChance>0.600000024</scariaRotChance><colonistMoodOffset>7</colonistMoodOffset><tradePriceFactorLoss>0.25</tradePriceFactorLoss>" +
        "<cropYieldFactor>2</cropYieldFactor><mineYieldFactor>1</mineYieldFactor><butcherYieldFactor>1</butcherYieldFactor>" +
        "<researchSpeedFactor>1.5</researchSpeedFactor><diseaseIntervalFactor>1</diseaseIntervalFactor><enemyReproductionRateFactor>1</enemyReproductionRateFactor>" +
        "<playerPawnInfectionChanceFactor>1</playerPawnInfectionChanceFactor><manhunterChanceOnDamageFactor>1</manhunterChanceOnDamageFactor>" +
        "<deepDrillInfestationChanceFactor>1</deepDrillInfestationChanceFactor><wastepackInfestationChanceFactor>1</wastepackInfestationChanceFactor>" +
        "<nomadicMineableResourcesFactor>0.5</nomadicMineableResourcesFactor><foodPoisonChanceFactor>1</foodPoisonChanceFactor>" +
        "<maintenanceCostFactor>1</maintenanceCostFactor><enemyDeathOnDownedChanceFactor>1</enemyDeathOnDownedChanceFactor>" +
        "<adaptationGrowthRateFactorOverZero>1</adaptationGrowthRateFactorOverZero><adaptationEffectFactor>0.899999976</adaptationEffectFactor>" +
        "<questRewardValueFactor>1</questRewardValueFactor><unwaveringPrisoners>True</unwaveringPrisoners><childRaidersAllowed>False</childRaidersAllowed>" +
        "<anomalyPlaystyleDef>Standard</anomalyPlaystyleDef></customDifficulty>";

    private static readonly Dictionary<string, float> Changed = new()
    {
        ["threatScale"] = 0.4f, ["cropYieldFactor"] = 2f, ["colonistMoodOffset"] = 7f, ["researchSpeedFactor"] = 1.5f, ["tradePriceFactorLoss"] = 0.25f,
    };

    private static string Text(float value) => value.ToString("G9", System.Globalization.CultureInfo.InvariantCulture);

    private const string ACustom = "<def>Cassandra</def><difficulty>Custom</difficulty><incidentQueue><queuedIncidents /></incidentQueue>" +
        "<lastIncidentTick>162000</lastIncidentTick>";

    private static string BRough => Peaceful.Replace("<def>Cassandra</def><difficulty>Peaceful</difficulty>", "<def>Randy</def><difficulty>Rough</difficulty>")
        .Replace("<studyEfficiencyFactor>2</studyEfficiencyFactor>", "<studyEfficiencyFactor>1</studyEfficiencyFactor>");

    [Test]
    public void TheEdit_GivesAACustomDifficulty_AndBTheOtherStorytellerAndDifficulty_AndLeavesTheRestAsItWas()
    {
        var edited = UpgradeSeed.EditWorld(World(), 18);
        UpgradeSeed.ReadStorytellers(edited).Should().Equal(new Dictionary<int, string>
        {
            [17] = "Cassandra/Peaceful", [18] = "Randy/Rough"
        });
        UpgradeSeed.ReadGameStoryteller(edited).Should().Be("Cassandra/Custom");
        // B: a built-in difficulty keeps the nodes Peaceful's save had, with Rough's study factor 1 (a real 0.1.2 save of Rough writes the node, value 1).
        var b = edited[(edited.IndexOf("<factionId>18", StringComparison.Ordinal))..];
        b.Should().Contain("<def>Randy</def><difficulty>Rough</difficulty>").And.Contain("<studyEfficiencyFactor>1</studyEfficiencyFactor>");
        b.Should().Contain("<lastIncidentTick>162000</lastIncidentTick>").And.Contain("<anomalyPlaystyleDef>Standard</anomalyPlaystyleDef>");
        // The spectator's node (the world default) is as it was.
        edited.Should().Contain("<factionId>17</factionId><history /><storyteller>" + Peaceful + "</storyteller>");
        edited.Should().StartWith("<?xml").And.Contain("<timer>44582</timer>");
    }

    [Test]
    public void TheCustomNode_HoldsExactlyTheCallsOfDifficultyExposeData_InTheirOrder_WithTheChangedDials()
    {
        var edited = UpgradeSeed.EditWorld(World(), 18);
        var a = edited[..edited.IndexOf("</storyteller>", StringComparison.Ordinal)];
        a.Should().Contain(ACustom + ExpectedCustomNode, "the saved node of a colony on Custom: the five Anomaly nodes of a built-in difficulty are gone, `customDifficulty` takes their place");
        a.Should().NotContain("<studyEfficiencyFactor>2</studyEfficiencyFactor>", "a host cannot reach study factor 2 on Custom: the node starts from Rough (1, no node)");
        // Classic mortars on is the Look call's own default, so the save has no node for it; a colony with them off would write False.
        a.Should().NotContain("classicMortars");
        // Three or more dials are not any built-in def's; the others are Rough's, which the UI copies when Custom is picked.
        foreach (var (field, value) in Changed)
            a.Should().Contain($"<{field}>{Text(value)}</{field}>");
        a.Should().Contain("<scariaRotChance>0.600000024</scariaRotChance>").And.Contain("<adaptationEffectFactor>0.899999976</adaptationEffectFactor>")
            .And.Contain("<nomadicMineableResourcesFactor>0.5</nomadicMineableResourcesFactor>").And.NotContain("studyEfficiencyFactor");
        a.Should().NotContain("anomalyThreatsInactiveFraction", "0.08 is the Look default; the real nodes of a non-custom save are written by SetupNonCustomDifficultyAnomalySettings");
    }

    [Test]
    public void TheToolsFieldTable_IsTheDecompilesList_InOrder_WithTheLookDefaults()
    {
        UpgradeSeed.SavedFields.Select(x => x.Name).Should().Equal(DifficultyDecompile.Saved.Select(x => x.Name));
        foreach (var (mine, theirs) in UpgradeSeed.SavedFields.Zip(DifficultyDecompile.Saved))
        {
            mine.Type.Should().Be(theirs.Type, mine.Name);
            mine.LookDefault.Should().Be(theirs.LookDefault, mine.Name);
            mine.Initial.Should().Be(theirs.Initial, mine.Name);
        }

        UpgradeSeed.CustomDials.Select(x => x.Field).Should().Equal(Changed.Keys);
        UpgradeSeed.CustomDials.Select(x => x.Value).Should().Equal(Changed.Values);
        UpgradeSeed.CustomDials.Count.Should().BeGreaterThanOrEqualTo(3);
        foreach (var (field, value) in UpgradeSeed.CustomDials)
        {
            DifficultyDecompile.BuiltInDefs.Values.Should().NotContain(def => def.Any(x => x.Field == field && x.Value == value), $"{field} {value} is the value of a built-in def, which a rebuild would restore");
            DifficultyRanges.Check(field, value).Should().BeNull($"{field} {value} lies in the picker's range");
        }
    }

    [Test]
    public void TheRoughValuesOfTheTool_AreTheRoughDefsOwn_AndTheOnesTheClassInitialDoesNotHave()
    {
        var rough = DifficultyDecompile.BuiltInDefs["Rough"].ToDictionary(x => x.Field, x => x.Value);
        foreach (var (field, value) in UpgradeSeed.RoughValues.Where(x => x.Field != "studyEfficiencyFactor"))
            rough[field].Should().Be(value, field);
        rough.Should().NotContainKey("studyEfficiencyFactor", "Rough sets none: the DifficultyDef default 1");
        UpgradeSeed.RoughValues.Single(x => x.Field == "studyEfficiencyFactor").Value.Should().Be(1f);
        // Every Rough value that is not the class's initial value is in the tool's list.
        foreach (var (field, value) in rough)
        {
            var initial = DifficultyDecompile.Saved.Single(x => x.Name == field).Initial.TrimEnd('f');
            if (float.Parse(initial, System.Globalization.CultureInfo.InvariantCulture) != value)
                UpgradeSeed.RoughValues.Select(x => x.Field).Should().Contain(field);
        }
    }

    [Test]
    public void TheDeriveOfAFixture_EqualsTheInput_ExceptTheKnownEdits()
    {
        var input = Zip(World());
        var output = f.In("out.zip");
        UpgradeSeed.Derive(input, output, 18);
        var expected = World()
            .Replace("<storyteller>" + Peaceful + "</storyteller><world>", "<storyteller>" + ACustom + ExpectedCustomNode + "</storyteller><world>")
            .Replace("<factionId>18</factionId><history /><storyteller>" + Peaceful, "<factionId>18</factionId><history /><storyteller>" + BRough);
        Encoding.UTF8.GetString(Entries(output)["world/000_save"]).TrimStart('﻿').Should().Be(expected.TrimStart('﻿'));
    }

    [Test]
    public void TheRead_FindsEveryFactionDataStoryteller_AndTheGames()
    {
        UpgradeSeed.ReadStorytellers(World()).Should().Equal(new Dictionary<int, string>
        {
            [17] = "Cassandra/Peaceful", [18] = "Cassandra/Peaceful"
        });
        UpgradeSeed.ReadStorytellers("<savegame />").Should().BeEmpty();
        UpgradeSeed.ReadGameStoryteller(World()).Should().Be("Cassandra/Peaceful");
        UpgradeSeed.ReadGameStoryteller("<savegame />").Should().BeNull();
        // An entry without a storyteller does not take the next entry's.
        UpgradeSeed.ReadStorytellers("<factionData><values><li><factionId>5</factionId><history /></li><li><factionId>6</factionId><storyteller><def>A</def><difficulty>B</difficulty></storyteller></li></values></factionData>")
            .Should().Equal(new Dictionary<int, string> { [6] = "A/B" });
    }

    [Test]
    public void TheSaveItDoesNotRecognise_IsRefused_AndNothingIsWritten()
    {
        void Refused(string world, string reason, int faction = 18)
        {
            var act = () => UpgradeSeed.EditWorld(world, faction);
            act.Should().Throw<UpgradeSeedException>().Which.Message.Should().Contain(reason);
        }

        Refused(World(), "faction 19", 19);
        Refused(World(Peaceful.Replace("Cassandra", "Randy")), "Randy/Peaceful");
        Refused(World(Peaceful.Replace("Peaceful", "Custom")), "Cassandra/Custom");
        Refused(World(Peaceful.Replace("<studyEfficiencyFactor>2</studyEfficiencyFactor>", "<studyEfficiencyFactor>3</studyEfficiencyFactor>")), "studyEfficiencyFactor");
        Refused(World(Peaceful.Replace("<studyEfficiencyFactor>2</studyEfficiencyFactor>", "")), "studyEfficiencyFactor");
        // Colony A, the game's own storyteller, must be the economy seed's too, with the Anomaly nodes a built-in difficulty saves.
        Refused(World(aTeller: Peaceful.Replace("Cassandra", "Randy")), "Randy/Peaceful");
        Refused(World(aTeller: Peaceful.Replace("Peaceful", "Rough")), "Cassandra/Rough");
        Refused(World(aTeller: Peaceful.Replace("<studyEfficiencyFactor>2</studyEfficiencyFactor>", "")), "studyEfficiencyFactor");
        Refused(World(aTeller: Peaceful + "<overrideAnomalyThreatsFraction>0.5</overrideAnomalyThreatsFraction>"), "overrideAnomalyThreatsFraction");
        Refused(World(aTeller: Peaceful.Replace("<anomalyPlaystyleDef>Standard</anomalyPlaystyleDef>", "")), "anomalyPlaystyleDef");
        Refused(World(extra: "<game><storyteller>" + Peaceful + "</storyteller></game>"), "one storyteller");
        Refused(World(extra: "<factionData><values /></factionData>"), "one factionData");
        Refused(World(extra: "<colonyClockRules>1</colonyClockRules>"), "colonyClockRules");
        Refused("<savegame><game /></savegame>", "one factionData");
        Refused("not xml", "XML");

        var input = Zip(World(extra: "<colonyClockRules>1</colonyClockRules>"));
        var output = f.In("out.zip");
        var run = () => UpgradeSeed.Derive(input, output, 18);
        run.Should().Throw<UpgradeSeedException>();
        File.Exists(output).Should().BeFalse("no partial seed is left");
    }

    [Test]
    public void TheGamesOwnStoryteller_MustBeColonyAs_ElseTheEditIsRefusedWithItsText()
    {
        // 0.1.2 saves the current faction's data as the game's own objects: a join point cut by another colony would make `savegame/game/storyteller` that colony's.
        var act = () => UpgradeSeed.EditWorld(World(current: 18), 18, aFaction: 16);
        act.Should().Throw<UpgradeSeedException>().Which.Message.Should().Contain("currentFactionId").And.Contain("18").And.Contain("16");
        var input = Zip(World(current: 17));
        var output = f.In("out.zip");
        var derive = () => UpgradeSeed.Derive(input, output, 18);
        derive.Should().Throw<UpgradeSeedException>().Which.Message.Should().Contain("currentFactionId");
        File.Exists(output).Should().BeFalse();
        UpgradeSeed.EditWorld(World(current: 16), 18, aFaction: 16).Should().Contain("Cassandra</def><difficulty>Custom");
    }

    [Test]
    public void TheRefusalOfTheMarker_SaysWhatItProves_AndWhatItDoesNot()
    {
        var act = () => UpgradeSeed.EditWorld(World(extra: "<colonyClockRules>1</colonyClockRules>"), 18);
        act.Should().Throw<UpgradeSeedException>().Which.Message.Should().Contain("colonyClockRules").And.Contain("0.1.3");
    }

    [Test]
    public void TheDerive_EditsTheWorld_DropsTheCommands_AndKeepsTheOtherEntriesByte_ForByte()
    {
        var input = Zip(World());
        var output = f.In("out.zip");

        var result = UpgradeSeed.Derive(input, output, 18);

        result.DroppedCommandFiles.Should().Be(3, "the world's, map 0's and a map with a negative id");
        var before = Entries(input);
        var after = Entries(output);
        after.Keys.Should().BeEquivalentTo("world/000_save", "maps/000_0_save", "maps/000_1_save", "info", "harness/colonies.txt");
        foreach (var name in new[] { "maps/000_0_save", "maps/000_1_save", "info", "harness/colonies.txt" })
            after[name].Should().Equal(before[name], name);
        after["world/000_save"].Should().NotEqual(before["world/000_save"]);
        var text = Encoding.UTF8.GetString(after["world/000_save"]);
        UpgradeSeed.ReadStorytellers(text)[18].Should().Be("Randy/Rough");
        UpgradeSeed.ReadGameStoryteller(text).Should().Be("Cassandra/Custom");
        SeedInfo.FromZip("t", output).Colonies.Should().NotBeNull();
    }

    [Test]
    public void TheInspection_ReadsTheStorytellersAndTheRepairMarker_OfAZip()
    {
        var plain = UpgradeSeed.Inspect(Zip(World()));
        plain!.ClockRules.Should().BeFalse();
        plain.Storytellers[18].Should().Be("Cassandra/Peaceful");
        plain.Game.Should().Be("Cassandra/Peaceful");
        UpgradeSeed.Inspect(Zip(World(extra: "<colonyClockRules>1</colonyClockRules>"), name: "m.zip"))!.ClockRules.Should().BeTrue();
        var noWorld = f.In("none.zip");
        using (var z = ZipFile.Open(noWorld, ZipArchiveMode.Create)) { using var s = z.CreateEntry("info").Open(); s.WriteByte(1); }
        UpgradeSeed.Inspect(noWorld).Should().BeNull();
    }

    [Test]
    public void TheVerb_IsRegistered_AndPrintsWhatItDid_OrItsUsage()
    {
        var input = Zip(World());
        var output = f.In("out.zip");
        var text = new StringWriter();
        UpgradeSeedVerb.Execute(HarnessArgs.Parse(["derive-upgrade-seed", "--in", input, "--out", output, "--faction", "18"]), text).Should().Be(ExitCodes.Pass);
        text.ToString().Should().StartWith("derived ").And.Contain("Randy/Rough").And.Contain("Cassandra/Custom").And.Contain("3 command");
        File.Exists(output).Should().BeTrue();

        var usage = new StringWriter();
        UpgradeSeedVerb.Execute(HarnessArgs.Parse(["derive-upgrade-seed", "--in", input]), usage).Should().Be(ExitCodes.Error);
        usage.ToString().Should().Contain("usage: derive-upgrade-seed");

        var refused = new StringWriter();
        UpgradeSeedVerb.Execute(HarnessArgs.Parse(["derive-upgrade-seed", "--in", input, "--out", f.In("o2.zip"), "--faction", "19"]), refused).Should().Be(ExitCodes.Error);
        refused.ToString().Should().Contain("faction 19");
        File.Exists(f.In("o2.zip")).Should().BeFalse();
        File.ReadAllText(Path.Combine(DlcRowsScenariosTest.Root("Source/Harness"), "HarnessMain.cs")).Should().Contain("[\"derive-upgrade-seed\"]");
    }

    [Test]
    public void TheVerb_WithNoFaction_TakesTheSecondColonyOfTheZip_AndRefusesAZipWithOne()
    {
        var output = f.In("out.zip");
        var text = new StringWriter();
        UpgradeSeedVerb.Execute(HarnessArgs.Parse(["derive-upgrade-seed", "--in", Zip(World()), "--out", output]), text).Should().Be(ExitCodes.Pass, text.ToString());
        text.ToString().Should().Contain("faction 18 Cassandra/Peaceful -> Randy/Rough");
        UpgradeSeed.ReadStorytellers(Encoding.UTF8.GetString(Entries(output)["world/000_save"]))[18].Should().Be("Randy/Rough");

        var one = new StringWriter();
        UpgradeSeedVerb.Execute(HarnessArgs.Parse(["derive-upgrade-seed", "--in", Zip(World(), name: "one.zip", colonies: "faction=16 map=0\n"), "--out", f.In("o3.zip")]), one)
            .Should().Be(ExitCodes.Error);
        one.ToString().Should().Contain("--faction");
        File.Exists(f.In("o3.zip")).Should().BeFalse();
    }
}
