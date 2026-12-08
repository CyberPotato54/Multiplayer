using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// The alias fix of colony difficulty: <c>Storyteller</c>'s constructor stores the <c>Difficulty</c> it is given, so
/// <c>FactionWorldData.New</c> used to give a new colony (and the spectator) the very object of the faction whose storyteller
/// was current. An edit of one colony's dial then changed all of them on a live client. The test compiles the real
/// <c>New</c> and <c>NewStoryteller</c> of the client together with the real <c>DifficultyCopy</c>, against small stand-ins of the
/// game types, and checks object identity.
/// </summary>
[TestFixture]
public class FactionWorldDataNewTest
{
    private const string Stubs = """
        using System;
        namespace RimWorld
        {
            public class AnomalyPlaystyleDef : Verse.Def { public string defName; }

            public class DifficultyDef
            {
                public string defName;
                public bool isCustom;
                public float threatScale = 1f;
                public float cropYieldFactor = 1f;
                public bool classicMortars;
            }

            public class Difficulty
            {
                public float threatScale = 1f;
                public float cropYieldFactor = 1f;
                public bool classicMortars;
                public float anomalyThreatsInactiveFraction = 0.08f;
                public float anomalyThreatsActiveFraction = 0.3f;
                public float? overrideAnomalyThreatsFraction;
                public float studyEfficiencyFactor = 1f;
                public float minThreatPointsRangeCeiling = 70f;
                private AnomalyPlaystyleDef anomalyPlaystyleDef;
                private object minThreatPointsRangeCeilingCurveCached;

                public Difficulty() { }
                public Difficulty(DifficultyDef src) { CopyFrom(src); }

                public AnomalyPlaystyleDef AnomalyPlaystyleDef
                {
                    get => anomalyPlaystyleDef;
                    set => anomalyPlaystyleDef = value;
                }

                public object Curve => minThreatPointsRangeCeilingCurveCached;

                public void CopyFrom(DifficultyDef src)
                {
                    threatScale = src.threatScale;
                    cropYieldFactor = src.cropYieldFactor;
                    classicMortars = src.classicMortars;
                    SetMinThreatPointsCurve();
                }

                public void SetMinThreatPointsCurve() { minThreatPointsRangeCeilingCurveCached = new object(); }
            }

            public class StorytellerDef { public string defName; }

            public class Storyteller
            {
                public StorytellerDef def;
                public DifficultyDef difficultyDef;
                public Difficulty difficulty = new Difficulty();

                public Storyteller() { }

                // The real constructor stores the reference it is given. That is the whole bug.
                public Storyteller(StorytellerDef def, DifficultyDef difficultyDef, Difficulty difficulty)
                {
                    this.def = def;
                    this.difficultyDef = difficultyDef;
                    this.difficulty = difficulty;
                }
            }

            public class ResearchManager { }
            public class DrugPolicyDatabase { }
            public class OutfitDatabase { }
            public class FoodRestrictionDatabase { }
            public class PlaySettings { }
            public class History { }
            public class StoryWatcher { }

            public static class ModsConfig { public static bool AnomalyActive = true; }
        }

        namespace Verse
        {
            public static class Find { public static RimWorld.Storyteller Storyteller; }

            public class Def { }

            public static class Log { public static void Error(string text) { } }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer { public static bool dontSync; }

            public partial class FactionWorldData
            {
                public int factionId;
                public RimWorld.ResearchManager researchManager;
                public RimWorld.OutfitDatabase outfitDatabase;
                public RimWorld.DrugPolicyDatabase drugPolicyDatabase;
                public RimWorld.FoodRestrictionDatabase foodRestrictionDatabase;
                public RimWorld.PlaySettings playSettings;
                public RimWorld.History history;
                public RimWorld.Storyteller storyteller;
                public RimWorld.StoryWatcher storyWatcher;
            }
        }
        """;

    private static Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        var methods = ClientSource.Methods("Comp/World/FactionWorldData.cs", "FactionWorldData")
            .Where(m => m.Identifier.Text is "New" or "NewStoryteller")
            .Select(m => m.ToFullString());
        var wrapper = "using RimWorld; using Verse; using Multiplayer.Client.Factions;\n" +
                      "namespace Multiplayer.Client { public partial class FactionWorldData {\n" +
                      string.Join("\n", methods) + "\n} }";
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.CompileText("FactionWorldDataNewUnderTest",
            [wrapper, File.ReadAllText(ClientSource.File("Factions/DifficultyCopy.cs")), File.ReadAllText(ClientSource.File("Factions/DraftSync.cs")), File.ReadAllText(ClientSource.File("Factions/DifficultyFieldWatch.cs"))], Stubs,
            typeof(Multiplayer.Common.Multifaction.DifficultyRanges).Assembly.Location, mscorlib);
    }

    private static object Make(string type, string field, object value)
    {
        var o = Activator.CreateInstance(asm.GetType(type)!)!;
        o.GetType().GetField(field)!.SetValue(o, value);
        return o;
    }

    private static T Get<T>(object o, string field) => (T)o.GetType().GetField(field)!.GetValue(o)!;

    private static void Set(object o, string field, object? value) => o.GetType().GetField(field)!.SetValue(o, value);

    private static object NewDef(string name, bool custom, float threat = 1f)
    {
        var def = Activator.CreateInstance(asm.GetType("RimWorld.DifficultyDef")!)!;
        Set(def, "defName", name);
        Set(def, "isCustom", custom);
        Set(def, "threatScale", threat);
        return def;
    }


    private static void SetCurrent(object storyteller) =>
        asm.GetType("Verse.Find")!.GetField("Storyteller")!.SetValue(null, storyteller);

    /// <summary>
    /// Makes a colony's data from <paramref name="source"/>. The current storyteller is set to the source too, so the call
    /// reads the same on the version before the fix (<c>New(int)</c>, which reads <c>Find.Storyteller</c>) and after it
    /// (<c>New(int, Storyteller)</c>).
    /// </summary>
    private static object Colony(int id, object source)
    {
        SetCurrent(source);
        var method = asm.GetType("Multiplayer.Client.FactionWorldData")!.GetMethod("New")!;
        var args = method.GetParameters().Length == 1 ? new object[] { id } : new[] { (object)id, source };
        return method.Invoke(null, args)!;
    }

    private static object DifficultyOf(object colony) => Get<object>(Get<object>(colony, "storyteller"), "difficulty");

    private static object SourceStoryteller(object difficultyDef, object difficulty)
    {
        var teller = Activator.CreateInstance(asm.GetType("RimWorld.Storyteller")!)!;
        Set(teller, "def", Activator.CreateInstance(asm.GetType("RimWorld.StorytellerDef")!));
        Set(teller, "difficultyDef", difficultyDef);
        Set(teller, "difficulty", difficulty);
        return teller;
    }

    [Test]
    public void TwoColoniesMadeByNewDoNotShareADifficultyObject()
    {
        var def = NewDef("Rough", custom: false, threat: 1.5f);
        var spectatorDifficulty = Activator.CreateInstance(asm.GetType("RimWorld.Difficulty")!, def)!;
        var spectator = SourceStoryteller(def, spectatorDifficulty);

        var colonyA = Colony(2, spectator);
        var colonyB = Colony(3, spectator);

        DifficultyOf(colonyA).Should().NotBeSameAs(DifficultyOf(colonyB));
        DifficultyOf(colonyA).Should().NotBeSameAs(spectatorDifficulty);
        DifficultyOf(colonyB).Should().NotBeSameAs(spectatorDifficulty);
    }

    [Test]
    public void AnEditOfOneColonysDialLeavesTheOtherColonyAndTheSpectatorUnchanged()
    {
        var def = NewDef("Rough", custom: false, threat: 1.5f);
        var spectatorDifficulty = Activator.CreateInstance(asm.GetType("RimWorld.Difficulty")!, def)!;
        var spectator = SourceStoryteller(def, spectatorDifficulty);
        var colonyA = Colony(2, spectator);
        var colonyB = Colony(3, spectator);

        Set(DifficultyOf(colonyA), "threatScale", 4f);

        Get<float>(DifficultyOf(colonyB), "threatScale").Should().Be(1.5f);
        Get<float>(spectatorDifficulty, "threatScale").Should().Be(1.5f);
        Get<float>(DifficultyOf(colonyA), "threatScale").Should().Be(4f);
    }

    [Test]
    public void ACustomDifficultyIsCopiedFieldByFieldAndNotShared()
    {
        var def = NewDef("Custom", custom: true);
        var difficulty = Activator.CreateInstance(asm.GetType("RimWorld.Difficulty")!, def)!;
        Set(difficulty, "threatScale", 3.5f);
        Set(difficulty, "cropYieldFactor", 0.25f);
        Set(difficulty, "classicMortars", true);
        Set(difficulty, "overrideAnomalyThreatsFraction", 0.4f);
        var source = SourceStoryteller(def, difficulty);

        var colony = Colony(5, source);
        var copy = DifficultyOf(colony);

        copy.Should().NotBeSameAs(difficulty);
        foreach (var field in difficulty.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
            field.GetValue(copy).Should().Be(field.GetValue(difficulty), field.Name);

        // The cached threat curve is rebuilt for the copy, not shared with the source.
        copy.GetType().GetProperty("Curve")!.GetValue(copy).Should().NotBeSameAs(difficulty.GetType().GetProperty("Curve")!.GetValue(difficulty));
    }

    [Test]
    public void ABuiltInDifficultyIsWhatAReloadMakesOfIt()
    {
        // A live object of a built-in def with a dial edited away from the def (the way a client that never reloaded can hold
        // it) copies to the def's values, plus the Anomaly values: the object a client that loads the save reads.
        var def = NewDef("Rough", custom: false, threat: 1.5f);
        var live = Activator.CreateInstance(asm.GetType("RimWorld.Difficulty")!, def)!;
        Set(live, "threatScale", 9f);
        Set(live, "anomalyThreatsActiveFraction", 0.7f);
        Set(live, "studyEfficiencyFactor", 2f);
        var playstyle = Activator.CreateInstance(asm.GetType("RimWorld.AnomalyPlaystyleDef")!)!;
        live.GetType().GetProperty("AnomalyPlaystyleDef")!.SetValue(live, playstyle);

        var copy = DifficultyOf(Colony(6, SourceStoryteller(def, live)));

        Get<float>(copy, "threatScale").Should().Be(1.5f);
        Get<float>(copy, "anomalyThreatsActiveFraction").Should().Be(0.7f);
        Get<float>(copy, "studyEfficiencyFactor").Should().Be(2f);
        copy.GetType().GetProperty("AnomalyPlaystyleDef")!.GetValue(copy).Should().BeSameAs(playstyle);
    }

    [Test]
    public void TheStorytellerKeepsItsDefsAndGetsItsOwnObject()
    {
        var def = NewDef("Rough", custom: false);
        var source = SourceStoryteller(def, Activator.CreateInstance(asm.GetType("RimWorld.Difficulty")!, def)!);
        var colony = Colony(7, source);
        var teller = Get<object>(colony, "storyteller");

        teller.Should().NotBeSameAs(source);
        Get<object>(teller, "def").Should().BeSameAs(Get<object>(source, "def"));
        Get<object>(teller, "difficultyDef").Should().BeSameAs(def);
        Get<int>(colony, "factionId").Should().Be(7);
    }

    // The wiring: the real files, read as syntax.

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void NewHasNoFindStorytellerDifficultyPassedStraightToTheConstructor()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Comp/World/FactionWorldData.cs")));
        text.Should().NotContain("newStoryteller(Find.Storyteller.def,Find.Storyteller.difficultyDef,Find.Storyteller.difficulty)");
        text.Should().NotContain(",Find.Storyteller.difficulty)");
        text.Should().Contain("DifficultyCopy.Of(");
    }

    [Test]
    public void NewTakesASourceStorytellerAndTheLoadFallbackCopiesToo()
    {
        var method = ClientSource.Method("Comp/World/FactionWorldData.cs", "FactionWorldData", "New");
        method.ParameterList.Parameters.Select(p => p.Identifier.Text).Should().Equal("factionId", "source");
        ClientSource.Method("Comp/World/FactionWorldData.cs", "FactionWorldData", "ExposeData")
            .ToString().Should().Contain("NewStoryteller(Find.Storyteller)");
    }

    [Test]
    public void NewFactionWithIdeoPassesTheWorldDefaultAsTheSource()
    {
        var creator = ClientSource.Method("Factions/FactionCreator.cs", "FactionCreator", "NewFactionWithIdeo");
        var call = creator.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "FactionWorldData.New");
        call.ArgumentList.Arguments.Should().HaveCount(2);
        Squash(call.ArgumentList.Arguments[1].ToString()).Should().Be("WorldDefault()");

        var world = Squash(ClientSource.Method("Factions/FactionCreator.cs", "FactionCreator", "WorldDefault").ToString());
        world.Should().Contain("spectatorFaction").And.Contain("factionData").And.Contain("returndata.storyteller");
    }

    [Test]
    public void TheWorldCreationPathsKeepCallingNewWithNoSourceAndNowCopy()
    {
        Squash(File.ReadAllText(ClientSource.File("Networking/HostUtil.cs"))).Should()
            .Contain("FactionWorldData.New(spectator.loadID)");
        Squash(File.ReadAllText(ClientSource.File("Comp/World/MultiplayerWorldComp.cs"))).Should()
            .Contain("FactionWorldData.New(spectatorFaction.loadID)");
    }
}
