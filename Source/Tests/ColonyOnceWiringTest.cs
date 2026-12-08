using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Stage 2, O3: the storyteller comp patch and the record patch of the once-only opening quests, read as syntax. A
/// storyteller turn cannot be run by a test, so the wiring is pinned: what the prefix asks, what it reads, which
/// result it sets, and when the record is written. The decision itself is the table of ColonyOnceRuleTest.
/// </summary>
[TestFixture]
public class ColonyOnceWiringTest
{
    private const string File = "Factions/ColonyOnce.cs";

    private static string Squash(string text) => Regex.Replace(text, @"\s+", "");

    // The file without comments, so a word in a comment never counts as code.
    private static string Code()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(text, @"//[^\n]*", "");
    }

    private static List<string> Attributes(string type) =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type)
            .AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())).ToList();

    [Test]
    public void TheIntervalPatchIsOnTheOnceFixedCompAndHandsTheResultToTheDecision()
    {
        Assert.That(Attributes("ColonyOnceIntervalPatch"), Is.EqualTo(new[]
        {
            "HarmonyPatch(typeof(StorytellerComp_SingleOnceFixed),nameof(StorytellerComp_SingleOnceFixed.MakeIntervalIncidents))",
        }));

        var prefix = ClientSource.Method(File, "ColonyOnceIntervalPatch", "Prefix");
        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"));
        Assert.That(prefix.ParameterList.Parameters.Select(p => Squash(p.ToString())), Is.EqualTo(new[]
        {
            "StorytellerComp_SingleOnceFixed__instance", "IIncidentTargettarget",
            "refIEnumerable<FiringIncident>__result",
        }));
        Assert.That(Squash(prefix.ToString()), Does.Contain("ColonyOnce.Intercept(__instance,target,ref__result)"));
    }

    [Test]
    public void ThePrefixSkipsTheOriginalOnlyWhenTheRuleAnswersAnythingButNotMine()
    {
        var intercept = Squash(ClientSource.Method(File, "ColonyOnce", "Intercept").ToString());

        Assert.That(intercept, Does.Contain("ColonyOnceRule.Decide("));
        // named facts, so no two arguments of one type can be swapped
        Assert.That(intercept, Does.Contain("newColonyOnceFacts"));
        Assert.That(intercept, Does.Contain("FreeColonists=colonists.Count"));
        Assert.That(intercept, Does.Contain("HomeBiomeExtreme=home!=null&&home.Biome.isExtremeBiome"));
        Assert.That(intercept, Does.Contain("SkipOnExtremeBiome=props.skipIfOnExtremeBiome"));
        Assert.That(intercept, Does.Contain("FireAfterDays=props.fireAfterDaysPassed"));
        Assert.That(intercept, Does.Contain("MinColonistCount=props.minColonistCount"));
        Assert.That(intercept, Does.Contain("if(decision==ColonyOnceDecision.NotMine)returntrue;"));
        Assert.That(intercept, Does.Contain("returnfalse;"));
        // a Done and a Wait give nothing, a Fire gives the one incident the vanilla comp would have made
        Assert.That(intercept, Does.Contain("__result=Enumerable.Empty<FiringIncident>()"));
        Assert.That(intercept,
            Does.Contain("newFiringIncident(incident,comp,comp.GenerateParms(incident.category,target))"));
        Assert.That(intercept, Does.Contain("incident.TargetAllowed(target)"));
    }

    [Test]
    public void TheFactsAreTheColonysOwnAndCarryNoViewerOrRandomNumber()
    {
        var code = Code();

        foreach (var token in new[]
                 {
                     "Rand.", "Find.CurrentMap", "Multiplayer.MapContext", "DateTime", "Time.", "Find.Selector",
                     "Find.CameraDriver", "Multiplayer.RealPlayerFaction", "Find.AnyPlayerHomeMap",
                 })
            Assert.That(code, Does.Not.Contain(token), token);

        var intercept = Squash(ClientSource.Method(File, "ColonyOnce", "Intercept").ToString());
        Assert.That(intercept, Does.Contain("Faction.OfPlayer"));

        var facts = Squash(File_ColonyOnceCode());
        Assert.That(facts, Does.Contain("MapRouting.IsHomeOf(map,colony)"));
        Assert.That(facts, Does.Contain("!HeldMaps.IsHeld(map)"));
        Assert.That(facts, Does.Contain("PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists"));
        Assert.That(facts, Does.Contain("Biome.isExtremeBiome"));
        Assert.That(facts, Does.Contain("MainTitle().seniority>=minTitle.seniority"));
        Assert.That(facts, Does.Contain("QuestOwners.ColonyOf(q)==colony.loadID"));
        Assert.That(facts, Does.Contain("q.root==incident.questScriptDef"));
        Assert.That(facts, Does.Contain("OrderBy(m=>m.uniqueID)"));
    }

    // The code of the ColonyOnce class (the decision and its fact readers), without comments.
    private static string File_ColonyOnceCode()
    {
        var methods = ClientSource.Methods(File, "ColonyOnce");
        return string.Concat(methods.Select(m => m.ToString()));
    }

    [Test]
    public void ABackfilledQuestIsRecordedAndTheRecordIsTheOnlyOtherSourceOfAlreadyFired()
    {
        var intercept = Squash(ClientSource.Method(File, "ColonyOnce", "Intercept").ToString());

        Assert.That(intercept, Does.Contain("table.Has(colony.loadID,incident.defName)"));
        Assert.That(intercept, Does.Contain("table.Mark(colony.loadID,incident.defName)"));
    }

    [Test]
    public void TheNotifyPatchRecordsAnUnforcedFiringOnTheWorldForARealColony()
    {
        Assert.That(Attributes("ColonyOnceFiredPatch"), Is.EqualTo(new[]
        {
            "HarmonyPatch(typeof(StoryState),nameof(StoryState.Notify_IncidentFired))",
        }));
        var postfix = ClientSource.Method(File, "ColonyOnceFiredPatch", "Postfix");
        Assert.That(postfix.ParameterList.Parameters.Select(p => Squash(p.ToString())),
            Is.EqualTo(new[] { "StoryState__instance", "FiringIncidentfi" }));
        Assert.That(Squash(postfix.ToString()), Does.Contain("ColonyOnce.NoteFired(__instance,fi)"));

        var note = Squash(ClientSource.Method(File, "ColonyOnce", "NoteFired").ToString());
        Assert.That(note, Does.Contain("fi.parms.forced"));
        Assert.That(note, Does.Contain("fi.parms.target!=storyState.Target"));
        Assert.That(note, Does.Contain("storyState.TargetisnotWorld"));
        Assert.That(note, Does.Contain("ColonyOnceRule.Incidents"));
        Assert.That(note, Does.Contain("PlayerFactions.IsReal(Faction.OfPlayer)"));
        Assert.That(note, Does.Contain("table.Mark(Faction.OfPlayer.loadID,fi.def.defName)"));
    }

    [Test]
    public void TheRecordIsWrittenOnlyInsideTheWorldTick_InBothWriters()
    {
        var intercept = Squash(ClientSource.Method(File, "ColonyOnce", "Intercept").ToString());
        Assert.That(intercept, Does.Contain("if(AsyncWorldTimeComp.tickingWorld)table.Mark(colony.loadID,incident.defName);"));
        Assert.That(Regex.Matches(intercept, @"table\.Mark\(").Count, Is.EqualTo(1));
        Assert.That(intercept.IndexOf("tickingWorld", StringComparison.Ordinal),
            Is.LessThan(intercept.IndexOf("table.Mark(", StringComparison.Ordinal)));

        var note = Squash(ClientSource.Method(File, "ColonyOnce", "NoteFired").ToString());
        Assert.That(note, Does.Contain("if(!AsyncWorldTimeComp.tickingWorld)return;"));
        Assert.That(note.IndexOf("tickingWorld", StringComparison.Ordinal),
            Is.LessThan(note.IndexOf("table.Mark(", StringComparison.Ordinal)));
    }

    [Test]
    public void BothPatchesLiveInTheOnceFile()
    {
        var classes = ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.AttributeLists.SelectMany(l => l.Attributes).Any(a => a.Name.ToString() == "HarmonyPatch"))
            .Select(c => c.Identifier.Text).ToList();

        Assert.That(classes, Is.SupersetOf(new[] { "ColonyOnceIntervalPatch", "ColonyOnceFiredPatch" }));
    }

    [Test]
    public void TheCommonRuleAndTableReadNoGameType()
    {
        foreach (var path in new[] { "Multifaction/ColonyOnceRule.cs", "Multifaction/ColonyOnceTable.cs" })
        {
            var text = System.IO.File.ReadAllText(ClientSource.CommonFile(path));
            Assert.That(text, Does.Not.Contain("Rand."));
            Assert.That(text, Does.Not.Contain("using Verse"));
            Assert.That(text, Does.Not.Contain("using RimWorld"));
        }
    }
}
