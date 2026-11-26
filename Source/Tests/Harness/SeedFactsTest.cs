using System.IO.Compression;
using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// The facts of a seed (Part C, plan variables and facts) and the facts verb (economy plan Task 10).
[TestFixture]
public class SeedFactsTest
{
    private string root = null!;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "mp-facts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
    }

    private static HarnessEvent Bind(string name, string value) =>
        HarnessEvent.Create(Recordings.EventTime, "bind", ("name", name), ("value", value));

    // The facts file.

    [Test]
    public void WriteThenRead_GivesTheSameValuesInKeyOrder()
    {
        var path = Path.Combine(root, "facts.txt");
        var facts = new SeedFacts(new Dictionary<string, string>
        {
            ["pod2"] = "502", ["a-b"] = "9", ["aMap"] = "0", ["aFaction"] = "16"
        });

        facts.Write(path);

        File.ReadAllLines(path).Should().Equal("a-b=9", "aFaction=16", "aMap=0", "pod2=502");
        var back = SeedFacts.Read(path);
        back.Values.Should().Equal(facts.Values.OrderBy(p => p.Key, StringComparer.Ordinal));
        back["pod2"].Should().Be("502");
    }

    [Test]
    public void Read_SkipsCommentsAndBlankLines_AndKeepsAnEqualsSignInTheValue()
    {
        var path = Path.Combine(root, "facts.txt");
        File.WriteAllText(path, "# the facts\n\naMap=0\n  # indented comment\nkey=a=b\n");

        var facts = SeedFacts.Read(path);

        facts.Values.Should().HaveCount(2);
        facts["aMap"].Should().Be("0");
        facts["key"].Should().Be("a=b");
    }

    [Test]
    public void Read_ADuplicateKey_Throws()
    {
        var path = Path.Combine(root, "facts.txt");
        File.WriteAllText(path, "aMap=0\naMap=0\n");

        var act = () => SeedFacts.Read(path);

        act.Should().Throw<InvalidDataException>().WithMessage("*aMap*");
    }

    [TestCase("novalue")]
    [TestCase("=5")]
    [TestCase("a b=5")]
    [TestCase("aMap=")]
    public void Read_AMalformedLine_Throws(string line)
    {
        var path = Path.Combine(root, "facts.txt");
        File.WriteAllText(path, line + "\n");

        var act = () => SeedFacts.Read(path);

        act.Should().Throw<InvalidDataException>().WithMessage("*line 1*");
    }

    [Test]
    public void With_AddsTheBindEventsOnly_AndKeepsTheOriginalUntouched()
    {
        var facts = new SeedFacts(new Dictionary<string, string> { ["aMap"] = "0" });
        var other = HarnessEvent.Create(Recordings.EventTime, "step", ("name", "x"), ("value", "y"));

        var more = facts.With([Bind("bMap", "1"), other, Bind("bTile", "9")]);

        more.Values.Keys.Should().BeEquivalentTo("aMap", "bMap", "bTile");
        facts.Values.Should().HaveCount(1);
    }

    [Test]
    public void With_TheSameValueTwice_IsNotAConflict()
    {
        var facts = new SeedFacts(new Dictionary<string, string> { ["aMap"] = "0" });

        var more = facts.With([Bind("aMap", "0"), Bind("bMap", "1"), Bind("bMap", "1")]);

        more["aMap"].Should().Be("0");
        more["bMap"].Should().Be("1");
    }

    [Test]
    public void With_AConflictingValue_Throws()
    {
        var facts = new SeedFacts(new Dictionary<string, string> { ["aMap"] = "0" });

        var act = () => facts.With([Bind("aMap", "2")]);
        var twice = () => facts.With([Bind("bMap", "1"), Bind("bMap", "2")]);

        act.Should().Throw<InvalidDataException>().WithMessage("*aMap*");
        twice.Should().Throw<InvalidDataException>().WithMessage("*bMap*");
    }

    [Test]
    public void TheIndexer_NamesAMissingKey()
    {
        var facts = new SeedFacts(new Dictionary<string, string>());

        var act = () => facts["pod2"];

        act.Should().Throw<KeyNotFoundException>().WithMessage("*pod2*");
    }

    // The facts verb.

    private string RunDir => Path.Combine(root, "runs", "20261116-100000-econ-seed-c");

    private string SeedsPath(string name, string file) => Path.Combine(root, "seeds", name, file);

    private void WriteRunTxt(string seed = "econ-ab", string scenario = "econ-seed-c")
    {
        Directory.CreateDirectory(RunDir);
        File.WriteAllText(Path.Combine(RunDir, "run.txt"),
            $"scenario={scenario}\nseed={seed}\nbuild=abc1234\nmodVersion=0.11.5+abc1234\ngame=1.6.4871 rev590\n");
        File.WriteAllText(Path.Combine(RunDir, "verdict.json"), "{ \"result\": \"pass\" }");
    }

    private void WriteEvents(string role, params HarnessEvent[] events)
    {
        var dir = RunLayout.HarnessDir(RunDir, role);
        Directory.CreateDirectory(dir);
        File.AppendAllLines(Path.Combine(dir, "events.log"), events.Select(EventLine.Format));
    }

    private void WriteInputFacts(string seed, params (string Key, string Value)[] values)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SeedsPath(seed, "facts.txt"))!);
        new SeedFacts(values.ToDictionary(v => v.Key, v => v.Value)).Write(SeedsPath(seed, "facts.txt"));
    }

    private void WriteServerLog(params string[] lines)
    {
        var dir = Path.Combine(RunDir, "server");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "server.log"), lines.Select(l => "10:00:01.000 " + l));
    }

    private void WriteSaved()
    {
        using var sf = new SavedFixture();
        var zip = sf.BuildReplayZip("saved.zip");
        new StandalonePersistence(Path.Combine(RunDir, "server")).SeedFromSaveZip(zip);
    }

    private string Verb(params string[] args)
    {
        var output = new StringWriter();
        lastCode = HarnessMain.Run(args.Append("--root").Append(root).ToArray(), output);
        return output.ToString();
    }

    private int lastCode;

    private static readonly (string, string)[] ColonyFacts =
        [("aFaction", "16"), ("aMap", "0"), ("bFaction", "17"), ("bMap", "3")];

    [Test]
    public void Facts_WritesTheInputFactsAndTheRunsBinds()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"), Bind("aMap", "0"));
        WriteEvents("b", Bind("bTile", "9"));

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0, text);
        var facts = SeedFacts.Read(SeedsPath("trade", "facts.txt"));
        facts.Values.Keys.Should().BeEquivalentTo("aFaction", "aMap", "bFaction", "bMap", "arrived", "bTile");
        facts["arrived"].Should().Be("20000");
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeFalse();
    }

    // Two runs at once (design-parallel-rig.md section 9): facts writes under the writer lock of its seed and reads the
    // run's input seed under a reader lock.
    [Test]
    public void Facts_IsRefusedWhileARunHoldsTheSeed()
    {
        File.WriteAllText(Path.Combine(root, "harness.toml"), "concurrentRuns = 2\n");
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        var layout = new RunLayout(root);

        using (SeedLock.TryRead(layout, "trade"))
        {
            var text = Verb("facts", RunDir, "trade");

            lastCode.Should().Be(4, text);
            text.Should().Contain("refused: seed trade is in use by another run");
            File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
        }

        using (SeedLock.TryWrite(layout, "econ-ab"))
        {
            var text = Verb("facts", RunDir, "trade");

            lastCode.Should().Be(4, text);
            text.Should().Contain("refused: seed econ-ab is in use by another run");
        }

        using (SeedLock.TryRead(layout, "econ-ab"))
        {
            var text = Verb("facts", RunDir, "trade");
            lastCode.Should().Be(0, text);
        }

        SeedFacts.Read(SeedsPath("trade", "facts.txt"))["aFaction"].Should().Be("16");
    }

    [Test]
    public void Facts_WithOneConcurrentRun_TakesNoSeedLock()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        using var writer = SeedLock.TryWrite(new RunLayout(root), "trade");

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0, text);
    }

    [Test]
    public void Facts_ABadHarnessToml_IsAnError()
    {
        File.WriteAllText(Path.Combine(root, "harness.toml"), "concurrentRuns = 3\n");
        WriteRunTxt();

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("harness.toml: concurrentRuns must be 1 or 2");
    }

    [Test]
    public void Facts_OfASeedRun_ReadsTheSeedRolesBinds()
    {
        Directory.CreateDirectory(RunDir);
        File.WriteAllText(Path.Combine(RunDir, "run.txt"), "seed=econ-a\nregistry=unchanged\n");
        WriteEvents("seed", SeedStep("econ-seed-a", "true"), Bind("aMap", "0"), Bind("pod1", "501"));

        var text = Verb("facts", "20261116-100000-econ-seed-c", "econ-a");

        lastCode.Should().Be(0, text);
        SeedFacts.Read(SeedsPath("econ-a", "facts.txt")).Values.Should()
            .Equal(new Dictionary<string, string> { ["aMap"] = "0", ["pod1"] = "501" });
    }

    // The beacon's power comes from the run's last saved map (ledger ruling A93 b).

    private void WriteSavedMap(int mapId, string xml)
    {
        var dir = Path.Combine(RunDir, "server", "Saved", "maps");
        Directory.CreateDirectory(dir);
        using var file = File.Create(Path.Combine(dir, mapId + ".dat"));
        using var gz = new GZipStream(file, CompressionMode.Compress);
        var bytes = System.Text.Encoding.UTF8.GetBytes(xml);
        gz.Write(bytes, 0, bytes.Length);
    }

    private static string BeaconMap(string power) =>
        "<savegame><things><thing Class=\"Building_OrbitalTradeBeacon\"><def>OrbitalTradeBeacon</def>" +
        "<id>OrbitalTradeBeacon7002</id><map>0</map>" + power + "</thing></things></savegame>";

    [TestCase("", "true")]
    [TestCase("<powerOn>False</powerOn>", "false")]
    public void Facts_TakeBeaconPoweredFromTheSavedMapsBeacon(string power, string expected)
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aBeacon", "7002"), ("aMap", "0"), ("beaconPowered", "stale"));
        WriteSavedMap(0, BeaconMap(power));

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0, text);
        SeedFacts.Read(SeedsPath("trade", "facts.txt"))["beaconPowered"].Should().Be(expected);
    }

    [Test]
    public void Facts_DropBeaconPowered_WhenTheSavedMapHasNoSuchBeacon()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aBeacon", "7777"), ("aMap", "0"), ("beaconPowered", "true"));
        WriteSavedMap(0, BeaconMap(""));

        Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0);
        SeedFacts.Read(SeedsPath("trade", "facts.txt")).Has("beaconPowered").Should().BeFalse();
    }

    [Test]
    public void Facts_LeaveBeaconPoweredAlone_WhenTheRunSavedNoMap()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aBeacon", "7002"), ("aMap", "0"), ("beaconPowered", "true"));

        Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0);
        SeedFacts.Read(SeedsPath("trade", "facts.txt"))["beaconPowered"].Should().Be("true");
    }

    [Test]
    public void Facts_OfAFactsFileWithoutABeacon_AddNoBeaconPowered()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aMap", "0"));
        WriteSavedMap(0, BeaconMap(""));

        Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0);
        SeedFacts.Read(SeedsPath("trade", "facts.txt")).Has("beaconPowered").Should().BeFalse();
    }

    // The food of the colonies and the caravan comes from the run's last saved maps and world (ledger ruling A93 c).

    private void WriteSavedWorld(string xml)
    {
        var dir = Path.Combine(RunDir, "server", "Saved");
        Directory.CreateDirectory(dir);
        using var file = File.Create(Path.Combine(dir, "world.dat"));
        using var gz = new GZipStream(file, CompressionMode.Compress);
        var bytes = System.Text.Encoding.UTF8.GetBytes(xml);
        gz.Write(bytes, 0, bytes.Length);
    }

    private static string FoodMap(int faction, int living, int hungry, int meals, bool allowed)
    {
        var things = new System.Text.StringBuilder();
        for (var i = 0; i < living; i++)
            things.Append($"<thing Class=\"Pawn\"><def>Human</def><id>Human{faction}{i}</id>" +
                          $"<faction>Faction_{faction}</faction><healthTracker><hediffSet><hediffs>" +
                          (i < hungry ? "<li><def>Malnutrition</def></li>" : "") +
                          "</hediffs></hediffSet></healthTracker></thing>");
        things.Append($"<thing Class=\"ThingWithComps\"><def>MealSurvivalPack</def><id>MealSurvivalPack{faction}</id>" +
                      $"<stackCount>{meals}</stackCount></thing>");
        return "<li><things>" + things + "</things><mpMapComp><customFactionMapData><keys><li>" + faction +
               "</li></keys><values>" + $"<li><factionId>{faction}</factionId><unforbidden>" +
               (allowed ? $"<li>Thing_MealSurvivalPack{faction}</li>" : "") + "</unforbidden></li></values>" +
               "</customFactionMapData></mpMapComp></li>";
    }

    private static string FoodWorld(int meals) =>
        "<savegame><li Class=\"Caravan\"><ID>13</ID><pawns><innerList><li>Thing_Human1</li><li>Thing_Human2</li>" +
        "</innerList></pawns></li><pawns><li><id>Human1</id><healthTracker /><inventory><innerContainer><innerList>" +
        "<li><def>MealSurvivalPack</def>" +
        $"<stackCount>{meals}</stackCount></li></innerList></innerContainer></inventory></li>" +
        "<li><id>Human2</id><healthTracker><healthState>Dead</healthState></healthTracker></li></pawns></savegame>";

    [Test]
    public void Facts_TakeTheColoniesAndTheCaravansFoodFromTheSavedMapsAndWorld()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aFaction", "16"), ("aMap", "0"), ("bFaction", "18"), ("bMap", "1"),
            ("caravan", "13"));
        WriteSavedMap(0, FoodMap(16, 1, 0, 97, true));
        WriteSavedMap(1, FoodMap(18, 3, 2, 57, true));
        WriteSavedWorld(FoodWorld(30));

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0, text);
        var facts = SeedFacts.Read(SeedsPath("trade", "facts.txt"));
        facts["aColonists"].Should().Be("1");
        facts["aHungry"].Should().Be("0");
        facts["aMeals"].Should().Be("97");
        facts["bColonists"].Should().Be("3");
        facts["bHungry"].Should().Be("2");
        facts["bMeals"].Should().Be("57");
        facts["caravanPawns"].Should().Be("1");
        facts["caravanMeals"].Should().Be("30");
    }

    [Test]
    public void Facts_CountOnlyMealsInTheFactionsAllowedSet()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aFaction", "16"), ("aMap", "0"));
        WriteSavedMap(0, FoodMap(16, 1, 0, 97, false));

        Verb("facts", RunDir, "trade");

        SeedFacts.Read(SeedsPath("trade", "facts.txt"))["aMeals"].Should().Be("0");
    }

    [Test]
    public void Facts_LeaveTheFoodFactsAlone_WhenTheRunSavedNoFile()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aFaction", "16"), ("aMap", "0"), ("bFaction", "18"), ("bMap", "1"),
            ("caravan", "13"), ("aMeals", "5"), ("caravanPawns", "2"));

        Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0);
        var facts = SeedFacts.Read(SeedsPath("trade", "facts.txt"));
        facts["aMeals"].Should().Be("5");
        facts["caravanPawns"].Should().Be("2");
        facts.Has("bColonists").Should().BeFalse();
        facts.Has("caravanMeals").Should().BeFalse();
    }

    [Test]
    public void Facts_DropTheCaravanFacts_WhenTheSavedWorldHoldsNoSuchCaravan()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("caravan", "77"), ("caravanPawns", "2"), ("caravanMeals", "5"));
        WriteSavedWorld(FoodWorld(30));

        Verb("facts", RunDir, "trade");

        var facts = SeedFacts.Read(SeedsPath("trade", "facts.txt"));
        facts.Has("caravanPawns").Should().BeFalse();
        facts.Has("caravanMeals").Should().BeFalse();
    }

    [Test]
    public void Facts_LeaveTheFoodFactsAlone_WhenASavedFileIsNoXml()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aFaction", "16"), ("aMap", "0"), ("caravan", "13"));
        WriteSavedMap(0, "\u0004junk");
        WriteSavedWorld("\u0004junk");

        Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0);
        SeedFacts.Read(SeedsPath("trade", "facts.txt")).Values.Keys.Should()
            .BeEquivalentTo("aFaction", "aMap", "caravan");
    }

    [Test]
    public void Facts_OfAFactsFileWithoutColonies_AddNoFoodFacts()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aBeacon", "7002"));
        WriteSavedMap(0, FoodMap(16, 1, 0, 97, true));
        WriteSavedWorld(FoodWorld(30));

        Verb("facts", RunDir, "trade");

        SeedFacts.Read(SeedsPath("trade", "facts.txt")).Values.Keys.Should().BeEquivalentTo("aBeacon");
    }

    private static HarnessEvent SeedStep(string verb, string ok) =>
        HarnessEvent.Create(Recordings.EventTime, "step", ("n", "1"), ("verb", verb), ("ok", ok));

    [Test]
    public void Facts_OfAFailedSeedRun_IsExit3_AndWritesNothing()
    {
        Directory.CreateDirectory(RunDir);
        File.WriteAllText(Path.Combine(RunDir, "run.txt"), "seed=econ-a\nregistry=unchanged\n");
        WriteEvents("seed", Bind("aMap", "0"));
        Verb("facts", RunDir, "econ-a");
        lastCode.Should().Be(3);

        WriteEvents("seed", SeedStep("econ-seed-a", "false"));
        Verb("facts", RunDir, "econ-a");
        lastCode.Should().Be(3);

        WriteEvents("seed", SeedStep("seed", "true"));
        Verb("facts", RunDir, "econ-a");
        lastCode.Should().Be(3);
        File.Exists(SeedsPath("econ-a", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Facts_OfARigRunWithoutAVerdict_IsExit3_AndWritesNothing()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"));
        File.Delete(Path.Combine(RunDir, "verdict.json"));

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("no verdict.json");
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Facts_AConflictOrAMissingRun_IsExit3_AndWritesNothing()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aMap", "0"));
        WriteEvents("a", Bind("aMap", "7"));

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("aMap");
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();

        Verb("facts", Path.Combine(root, "runs", "nope"), "trade");
        lastCode.Should().Be(3);
        Verb("facts", RunDir);
        lastCode.Should().Be(3);
        Verb("facts", RunDir, "../x");
        lastCode.Should().Be(3);
    }

    [Test]
    public void Facts_ARunWhoseVerdictIsNotPass_IsExit3_AndWritesNothing()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"));
        File.WriteAllText(Path.Combine(RunDir, "verdict.json"), "{ \"result\": \"fail\", \"reason\": \"check\" }");

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("fail");
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Export_RefusesWithoutArrival()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteServerLog("Join point completed at tick 20100.");
        WriteSaved();

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(3);
        text.Should().Contain("the caravan did not arrive");
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeFalse();
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Export_AJoinPointAtTheArrivalTick_Counts()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"));
        WriteServerLog("Join point completed at tick 20000.");
        WriteSaved();

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(0, text);
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeTrue();
    }

    [Test]
    public void Export_RefusesWithoutAJoinPointAfterArrival()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"));
        WriteServerLog("Join point completed at tick 19000.");
        WriteSaved();

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(3);
        text.Should().Contain("no join point completed after the arrival (tick 20000)");
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeFalse();
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Export_ARunThatBindsArrived_ReplacesTheInputSeedsArrival()
    {
        // dlc-seed runs on two-colony-trade, whose facts hold the arrival of the run that made it.
        WriteRunTxt();
        WriteInputFacts("econ-ab", [.. ColonyFacts, ("arrived", "14837")]);
        WriteEvents("a", Bind("arrived", "20000"));
        WriteServerLog("Join point completed at tick 20100.");
        WriteSaved();

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(0, text);
        SeedFacts.Read(SeedsPath("trade", "facts.txt"))["arrived"].Should().Be("20000");
    }

    [Test]
    public void Facts_AConflictOnAnotherKey_StillThrows_WhenTheRunBindsArrived()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aMap", "0"), ("arrived", "14837"));
        WriteEvents("a", Bind("arrived", "20000"), Bind("aMap", "7"));

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("aMap");
    }

    [Test]
    public void Export_AJoinPointStartedButNotCompleted_DoesNotCount()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"));
        WriteServerLog("Join point started at tick 20100 by HarnessA.", "> joinpoint",
            "ERR Join point completed at tick 20100.");
        WriteSaved();

        Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(3);
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeFalse();
    }

    [Test]
    public void Export_WritesTheSeedWithBothColonies()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "20000"));
        WriteServerLog("Join point completed at tick 19000.", "Join point completed at tick 20100.");
        WriteSaved();

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(0, text);
        using (var zip = ZipFile.OpenRead(SeedsPath("trade", "seed.zip")))
        {
            using var reader = new StreamReader(zip.GetEntry("harness/colonies.txt")!.Open());
            reader.ReadToEnd().Should().Be("faction=16 map=0\nfaction=17 map=3\n");
        }

        SeedFacts.Read(SeedsPath("trade", "facts.txt"))["arrived"].Should().Be("20000");
        var seedText = File.ReadAllText(SeedsPath("trade", "seed.txt"));
        seedText.Should().Contain("from=econ-ab").And.Contain("colonies=16:0,17:3")
            .And.Contain("run=20261116-100000-econ-seed-c").And.Contain("build=abc1234");
        SeedInfo.FromZip("trade", SeedsPath("trade", "seed.zip")).Colonies
            .Should().Equal(new SeedColony(16, 0), new SeedColony(17, 3));
    }

    [Test]
    public void Export_WithoutTheColonyFacts_IsExit3()
    {
        WriteRunTxt();
        WriteInputFacts("econ-ab", ("aFaction", "16"), ("aMap", "0"), ("bFaction", "17"));
        WriteEvents("a", Bind("arrived", "20000"));
        WriteServerLog("Join point completed at tick 20100.");
        WriteSaved();

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(3);
        text.Should().Contain("bMap");
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeFalse();
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Facts_IsAVerb_AndTheUsageNamesIt()
    {
        HarnessMain.Verbs.Should().ContainKey("facts");
        var text = Verb("help");
        text.Should().Contain("facts");
    }

    // The generation a seed-making run's facts are read from (ruling A96 d).

    private void WriteSeedMakingRun(string scenario, int ticks)
    {
        Directory.CreateDirectory(RunDir);
        File.WriteAllText(Path.Combine(RunDir, "run.txt"),
            $"scenario={scenario}\nseed=econ-ab\nbuild=abc1234\nmodVersion=0.11.5+abc1234\ngame=1.6.4871 rev590\n" +
            $"ticks={ticks}\n");
        File.WriteAllText(Path.Combine(RunDir, "verdict.json"), "{ \"result\": \"pass\" }");
    }

    private void WriteSavedAt(int tick)
    {
        using var sf = new SavedFixture();
        var zip = sf.In("saved-at.zip");
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var (entry, bytes) in new[]
                     {
                         ("info", SavedFixture.Info(tick, tick, 16)), ("world/000_save", new byte[] { 1, 2, 3 }),
                         ("maps/000_0_save", new byte[] { 4, 5 }), ("maps/000_3_save", new byte[] { 6 }),
                     })
            {
                using var s = z.CreateEntry(entry).Open();
                s.Write(bytes, 0, bytes.Length);
            }
        }

        new StandalonePersistence(Path.Combine(RunDir, "server")).SeedFromSaveZip(zip);
    }

    [Test]
    public void Facts_OfASeedMakingRun_RefuseAJoinPointBeforeTheRunsLastTimer()
    {
        WriteSeedMakingRun("econ-seed-c", 36000);
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "13000"));
        WriteServerLog("Join point completed at tick 13033.");
        WriteSavedAt(36230);

        var text = Verb("facts", RunDir, "trade");

        lastCode.Should().Be(3);
        text.Should().Contain("13033").And.Contain("36000").And.Contain("last timer");
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Export_OfASeedMakingRun_RefusesAJoinPointBeforeTheRunsLastTimer()
    {
        WriteSeedMakingRun("econ-seed-c", 36000);
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "13000"));
        WriteServerLog("Join point completed at tick 13033.");
        WriteSavedAt(36230);

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(3);
        text.Should().Contain("last timer");
        File.Exists(SeedsPath("trade", "seed.zip")).Should().BeFalse();
        File.Exists(SeedsPath("trade", "facts.txt")).Should().BeFalse();
    }

    [Test]
    public void Export_OfASeedMakingRun_WithTheFinalJoinPoint_WritesTheSeedAtTheStopTick()
    {
        WriteSeedMakingRun("econ-seed-c", 36000);
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteEvents("a", Bind("arrived", "13000"));
        WriteServerLog("Join point completed at tick 13033.", "Join point completed at tick 36012.");
        WriteSavedAt(39230);

        var text = Verb("facts", RunDir, "trade", "--export");

        lastCode.Should().Be(0, text);
        SeedInfo.FromZip("trade", SeedsPath("trade", "seed.zip")).StartTimer.Should().Be(39230);
    }

    [Test]
    public void Facts_OfASeedMakingRun_RefuseAStoredTickBeforeTheLastJoinPoint()
    {
        WriteSeedMakingRun("econ-seed-b", 9000);
        WriteInputFacts("econ-a", ColonyFacts);
        WriteServerLog("Join point completed at tick 9000.", "Join point completed at tick 9200.");
        WriteSavedAt(9000);

        var text = Verb("facts", RunDir, "econ-ab");

        lastCode.Should().Be(3);
        text.Should().Contain("9000").And.Contain("9200");
    }

    [Test]
    public void Facts_OfASeedMakingRun_RefuseARunWithoutAStoredWorld()
    {
        WriteSeedMakingRun("econ-seed-b", 9000);
        WriteInputFacts("econ-a", ColonyFacts);
        WriteServerLog("Join point completed at tick 9000.");

        var text = Verb("facts", RunDir, "econ-ab");

        lastCode.Should().Be(3);
        text.Should().Contain("state.bin");
    }

    [Test]
    public void Facts_OfASeedMakingRun_AtTheFinalJoinPoint_Pass()
    {
        WriteSeedMakingRun("econ-seed-b", 9000);
        WriteInputFacts("econ-a", ColonyFacts);
        WriteServerLog("Join point completed at tick 4100.", "Join point completed at tick 9004.");
        WriteSavedAt(12050);

        var text = Verb("facts", RunDir, "econ-ab");

        lastCode.Should().Be(0, text);
    }

    [Test]
    public void Facts_OfARunThatMakesNoSeed_DoNotLookAtTheStoredWorld()
    {
        WriteSeedMakingRun("pods-usable", 18000);
        WriteInputFacts("econ-ab", ColonyFacts);
        WriteServerLog("Join point completed at tick 6000.");
        WriteSavedAt(6000);

        Verb("facts", RunDir, "trade");

        lastCode.Should().Be(0);
    }
}
