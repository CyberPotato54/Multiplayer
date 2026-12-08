using FluentAssertions;

namespace Tests;

/// <summary>
/// Pins the reader table "Colony difficulty: who reads the dials" in docs/maintainer-ops.md: the heading exists and every file
/// the design names as a reader of the storyteller dials has a row with a class A, B or C and a DLC cell.
/// The test reads the doc only; it does not read the decompile.
/// </summary>
[TestFixture]
public class ColonyDifficultyReadersDocTest
{
    private const string Heading = "## Colony difficulty: who reads the dials";

    // The minimum set from the design (classes A, B and C and the pinned recipe readers).
    private static readonly string[] PinnedFiles =
    {
        "Pawn_AgeTracker.cs", "GameComponent_Anomaly.cs", "StorytellerUtility.cs", "RecipeDefGenerator.cs", "TradeUtility.cs",
        "ThreatsGenerator.cs", "IncidentWorker.cs", "IncidentWorker_RaidEnemy.cs", "IncidentWorker_Disease.cs",
        "IncidentWorker_WildManWandersIn.cs", "IncidentWorker_WastepackInfestation.cs", "Storyteller.cs",
        "StorytellerComp_RandomMain.cs", "StorytellerComp_Disease.cs", "StorytellerComp_ClassicIntro.cs",
        "StorytellerComp_DeepDrillInfestation.cs", "StorytellerComp_OnOffCycle.cs", "StorytellerComp_FactionInteraction.cs",
        "StorytellerComp_Triggered.cs", "StorytellerComp_DissolutionTriggered.cs", "StoryWatcher_Adaptation.cs", "Map.cs",
        "Pawn_MindState.cs", "LordToil_Siege.cs", "CompSpawnerHives.cs", "CompSpawnerPawn.cs", "GenLeaving.cs",
        "Pawn_HealthTracker.cs", "Hediff_Pregnant.cs", "HediffGiver.cs", "HediffComp_Infecter.cs", "Projectile.cs",
        "DamageWorker_AddInjury.cs", "Need_Mood.cs", "Pawn_GuestTracker.cs", "FoodUtility.cs", "Plant.cs", "Thing.cs",
        "CompRefuelable.cs", "JobDriver_ManTurret.cs", "CompStudiable.cs", "ResearchManager.cs", "ThingDef.cs",
        "VerbProperties.cs", "QuestGen_Rewards.cs", "MechhiveUtility.cs", "QuestNode_Raid.cs", "Tradeable.cs",
        "StockGenerator_Tomes.cs", "StockGenerator_Slaves.cs", "StockGenerator_ReinforcedBarrels.cs",
        "ThingSetMakerUtility.cs", "PawnGenerator.cs", "PawnGroupMakerUtility.cs", "RaidAgeRestrictionWorker_Children.cs",
        "MutantUtility.cs", "CaravanArrivalAction_VisitEscapeShip.cs", "ShipUtility.cs", "CostListForDifficulty.cs",
        "CostListCalculator.cs", "Page_ChooseIdeoPreset.cs", "GenStep_ScatterLumpsMineable.cs", "AlertsReadout.cs",
        "TutorSystem.cs", "MainTabWindow_History.cs", "MainTabWindow_Research.cs", "Designator_Build.cs",
        "StatPart_Difficulty.cs", "PlantProperties.cs", "PawnUtility.cs", "EntityCodexEntryDef.cs", "SocialCardUtility.cs",
        "Building_GrowthVat.cs", "Recipe_ExtractOvum.cs", "PlayerItemAccessibilityUtility.cs", "Difficulty.cs",
        "AnomalyUtility.cs", "GenStep_ScatterShrines.cs", "SymbolResolver_Interior_AncientTemple.cs",
        "PawnGroupKindWorker_Shamblers.cs", "CompObelisk_Duplicator.cs", "PsychicRitualToil_SummonShamblers.cs",
        "TileMutatorWorker_LavaFlow.cs", "ConversionUtility.cs", "InteractionWorker_ConvertIdeoAttempt.cs",
        "PregnancyUtility.cs", "HumanEmbryo.cs", "RitualBehaviorWorker_ChildBirth.cs", "RitualOutcomeEffectWorker_ChildBirth.cs",
        "QuestNode_Root_Hospitality_Refugee.cs", "QuestNode_Root_Mission.cs", "QuestNode_Root_DistressCall.cs",
        "QuestNode_Root_Beggars.cs", "QuestNode_Root_WorkSite.cs", "Page_SelectStorytellerInGame.cs",
    };

    private static string[] SectionLines()
    {
        string? dir = TestContext.CurrentContext.TestDirectory;
        string? path = null;
        for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "docs", "maintainer-ops.md");
            if (File.Exists(candidate)) { path = candidate; break; }
        }

        Assume.That(path, Is.Not.Null, "docs/maintainer-ops.md is not in this tree (the public export leaves it out)");
        var lines = File.ReadAllLines(path!);
        var start = Array.FindIndex(lines, l => l.TrimEnd() == Heading);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "heading missing: " + Heading);
        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("## "));
        return lines.Skip(start + 1).Take((end < 0 ? lines.Length : end) - start - 1).ToArray();
    }

    private static List<string[]> TableRows() =>
        SectionLines().Where(l => l.StartsWith("| `"))
            .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray()).ToList();

    [Test]
    public void TheHeadingAndTheTableExist()
    {
        TableRows().Should().NotBeEmpty();
        SectionLines().Should().Contain(l => l.StartsWith("| File | Reads | Class | Rule or context | DLC |"));
    }

    [Test]
    public void EveryRowHasAClassAndADlcCell()
    {
        foreach (var row in TableRows())
        {
            row.Should().HaveCount(5, "row " + row[0]);
            row[2].Should().BeOneOf("A", "B", "C");
            row[3].Should().NotBeEmpty();
            row[4].Should().NotBeEmpty();
        }
    }

    [Test]
    public void EveryPinnedFileHasARow()
    {
        var named = TableRows().Select(r => r[0].Trim('`')).ToHashSet();
        PinnedFiles.Where(f => !named.Contains(f)).Should().BeEmpty("these readers are named by the design but missing from the table");
    }

    [Test]
    public void TheAuditCoversTheWholeGrep()
    {
        // 145 files from the grep plus the two indirect readers; a RimWorld update only adds rows.
        TableRows().Count.Should().BeGreaterThanOrEqualTo(145);
    }

    [Test]
    public void TheDocNamesTheGrepsForAnUpdate()
    {
        var text = string.Join("\n", SectionLines());
        text.Should().Contain("Repeat the two greps after every RimWorld update and add the new files.");
        text.Should().Contain("Find\\.Storyteller").And.Contain("Current\\.Game\\.storyteller");
    }

    [Test]
    public void PinnedDialsAreNamedInThePinnedRows()
    {
        var rows = TableRows().ToDictionary(r => r[0].Trim('`'), r => r);
        rows["GameComponent_Anomaly.cs"][2].Should().Be("B");
        rows["RecipeDefGenerator.cs"][2].Should().Be("B");
        rows["Pawn_AgeTracker.cs"][2].Should().Be("B");
        rows["StorytellerUtility.cs"][2].Should().Be("A");
        rows["AlertsReadout.cs"][2].Should().Be("C");
    }
}
