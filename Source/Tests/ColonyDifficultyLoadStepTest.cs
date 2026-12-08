using System.Reflection;
using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The load step of colony difficulty, <c>ColonyDifficulty.PinAfterLoad</c>, as a behaviour test: a world is built from stand-ins
/// (a spectator and colonies, each with its own storyteller def, difficulty def and dial values), the real <c>PinAfterLoad</c>
/// with the two private helpers it calls (<c>AllStorytellers</c>, <c>Assign</c>) is compiled out of the client file next to the
/// real <c>PinEveryColony</c> and <c>DifficultyCopy</c>, and the world is read back. The promise of 0.1.3: after a load every
/// colony keeps its own storyteller, difficulty and dials; only the classic mortars are the world default's.
/// What this does NOT cover: the call of <c>PinAfterLoad</c> at PostLoadInit in <c>MultiplayerWorldComp.ExposeData</c> (the
/// world comp pulls in the game; <c>ColonyDifficultyWiringTest</c> reads that line's text), the real saver and the real recipe
/// rebuild (rig row upgrade-012). There is no cooldown test: <c>PinAfterLoad</c> never reads or writes the cooldown table, so a
/// test of "no cooldown after the load step" could not fail on any change of the load step.
/// </summary>
[TestFixture]
public class ColonyDifficultyLoadStepTest
{
    private const string WorldStubs = """
        namespace RimWorld
        {
            public class Faction { public int loadID; }
        }

        namespace Multiplayer.Client
        {
            public class FactionWorldData { public RimWorld.Storyteller storyteller; }

            public class MultiplayerWorldComp
            {
                public RimWorld.Faction spectatorFaction;
                public System.Collections.Generic.SortedDictionary<int, FactionWorldData> factionData =
                    new System.Collections.Generic.SortedDictionary<int, FactionWorldData>();
            }
        }
        """;

    private static Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        const string file = "Factions/ColonyDifficulty.cs";
        var methods = new[] { "PinAfterLoad", "AllStorytellers", "Assign" }
            .Select(m => ClientSource.Method(file, "ColonyDifficulty", m).ToFullString());
        var step = "#nullable enable\nusing System.Collections.Generic;\nusing Multiplayer.Common.Multifaction;\nusing RimWorld;\nusing Verse;\n" +
                   "namespace Multiplayer.Client.Factions { public static partial class ColonyDifficulty {\n" +
                   string.Join("\n", methods) + "\n} }\n";

        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        var sources = new[] { "Factions/DifficultyNormalizer.cs", "Factions/DifficultyCopy.cs", "Factions/DraftSync.cs",
                "Factions/DifficultyFieldWatch.cs", "Factions/ColonyDifficultyPin.cs" }
            .Select(f => File.ReadAllText(ClientSource.File(f))).Append(step);
        asm = ClientCompile.CompileText("ColonyDifficultyLoadStepUnderTest", sources,
            DifficultyNormalizerTest.BuildStubs() + WorldStubs, typeof(DifficultyRanges).Assembly.Location, mscorlib);
    }

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static Type T(string name) => asm.GetType("RimWorld." + name)!;

    private static Type C(string name) => asm.GetType("Multiplayer.Client." + name)!;

    private static void Set(object o, string field, object? value) => o.GetType().GetField(field, Any)!.SetValue(o, value);

    private static object? Get(object o, string field) => o.GetType().GetField(field, Any)!.GetValue(o);

    private static object Def(string name, bool custom)
    {
        var def = Activator.CreateInstance(T("DifficultyDef"))!;
        Set(def, "defName", name);
        Set(def, "isCustom", custom);
        return def;
    }

    private static object StorytellerDef(string name)
    {
        var d = Activator.CreateInstance(T("StorytellerDef"))!;
        Set(d, "defName", name);
        return d;
    }

    // A storyteller whose difficulty is the def's values with the given dials written over them.
    private static object Teller(string storyteller, object difficultyDef, bool mortars, params (string Dial, object Value)[] dials)
    {
        var difficulty = Activator.CreateInstance(T("Difficulty"), difficultyDef)!;
        foreach (var (dial, value) in dials) Set(difficulty, dial, value);
        Set(difficulty, "classicMortars", mortars);
        return Activator.CreateInstance(T("Storyteller"), StorytellerDef(storyteller), difficultyDef, difficulty)!;
    }

    private sealed class Snapshot
    {
        public object? StorytellerDef, DifficultyDef, Difficulty;
        public Dictionary<string, object?> Dials = new();

        public static Snapshot Of(object teller)
        {
            var difficulty = Get(teller, "difficulty")!;
            var snap = new Snapshot { StorytellerDef = Get(teller, "def"), DifficultyDef = Get(teller, "difficultyDef"), Difficulty = difficulty };
            foreach (var f in difficulty.GetType().GetFields(Any))
                if (!f.IsStatic && !f.Name.EndsWith("Cached") && f.Name != "anomalyPlaystyleDef") snap.Dials[f.Name] = f.GetValue(difficulty);
            return snap;
        }
    }

    private static void AssertKeeps(object teller, Snapshot before, params string[] exceptDials)
    {
        Get(teller, "def").Should().BeSameAs(before.StorytellerDef, "the colony keeps its storyteller def");
        Get(teller, "difficultyDef").Should().BeSameAs(before.DifficultyDef, "the colony keeps its difficulty def");
        var difficulty = Get(teller, "difficulty")!;
        foreach (var (dial, value) in before.Dials)
        {
            if (exceptDials.Contains(dial)) continue;
            difficulty.GetType().GetField(dial, Any)!.GetValue(difficulty).Should().Be(value, "dial " + dial);
        }
    }

    // The world as a load leaves it: factions 1 (the spectator), then the colonies.
    private static object World(object spectator, params object[] colonies)
    {
        var world = Activator.CreateInstance(C("MultiplayerWorldComp"))!;
        var faction = Activator.CreateInstance(T("Faction"))!;
        Set(faction, "loadID", 1);
        Set(world, "spectatorFaction", faction);
        var data = (System.Collections.IDictionary)Get(world, "factionData")!;
        Add(data, 1, spectator);
        for (var i = 0; i < colonies.Length; i++) Add(data, 2 + i, colonies[i]);
        return world;
    }

    private static void Add(System.Collections.IDictionary data, int id, object teller)
    {
        var entry = Activator.CreateInstance(C("FactionWorldData"))!;
        Set(entry, "storyteller", teller);
        data[id] = entry;
    }

    private static void Load(object world)
    {
        var multiplayer = asm.GetType("Multiplayer.Client.Multiplayer")!;
        Set(Get(multiplayer.GetField("game")!.GetValue(null)!, "gameComp")!, "multifaction", true);
        asm.GetType("Multiplayer.Client.Factions.ColonyDifficulty")!.GetMethod("PinAfterLoad")!.Invoke(null, [world]);
    }

    [SetUp]
    public void Reset()
    {
        T("RecipeDefGenerator").GetField("resets")!.SetValue(null, 0);
        T("RecipeDefGenerator").GetField("storytellerDuringReset")!.SetValue(null, null);
    }

    [Test]
    public void TheLoadStepKeepsEachColonysStorytellerDifficultyAndDialsAndTheWorldDefaultsToo()
    {
        var custom = Def("Custom", custom: true);
        var rough = Def("Rough", custom: false);
        Set(rough, "threatScale", 1.5f);

        // The world default: its own storyteller, a Custom difficulty, mortars on.
        var spectator = Teller("Randy", custom, mortars: true, ("threatScale", 3f), ("colonistMoodOffset", 4f), ("cropYieldFactor", 2f));
        // Colony A: a built-in difficulty of another def, mortars off. Colony B: a Custom difficulty with several own dials.
        var a = Teller("Phoebe", rough, mortars: false);
        var b = Teller("Cassandra", custom, mortars: false, ("threatScale", 0.5f), ("colonistMoodOffset", -7f), ("cropYieldFactor", 0.25f),
            ("maintenanceCostFactor", 0.4f), ("allowViolentQuests", false));
        var (sBefore, aBefore, bBefore) = (Snapshot.Of(spectator), Snapshot.Of(a), Snapshot.Of(b));

        Load(World(spectator, a, b));

        AssertKeeps(a, aBefore, "classicMortars");
        AssertKeeps(b, bBefore, "classicMortars");
        AssertKeeps(spectator, sBefore);
        Get(spectator, "difficulty").Should().BeSameAs(sBefore.Difficulty, "the world default's difficulty object is untouched");
        Get(Get(b, "difficulty")!, "threatScale").Should().Be(0.5f);
        Get(Get(b, "difficulty")!, "colonistMoodOffset").Should().Be(-7f);
        Get(Get(a, "difficulty")!, "threatScale").Should().Be(1.5f);
    }

    [TestCase(false, true, TestName = "TheLoadStepTurnsAColonysMortarsOffWhenTheWorldDefaultHasThemOff")]
    [TestCase(true, false, TestName = "TheLoadStepTurnsAColonysMortarsOnWhenTheWorldDefaultHasThemOn")]
    public void TheLoadStepSetsTheColonysClassicMortarsToTheWorldDefaultsAndNothingElse(bool worldDefault, bool colony)
    {
        var custom = Def("Custom", custom: true);
        var spectator = Teller("Randy", custom, worldDefault, ("threatScale", 3f));
        var own = Teller("Cassandra", custom, colony, ("threatScale", 0.5f), ("colonistMoodOffset", -7f), ("allowViolentQuests", false));
        // A built-in difficulty is the def's values after a load, so the def carries the colony's own mortars value.
        var roughDef = Def("Rough", custom: false);
        Set(roughDef, "classicMortars", colony);
        var builtIn = Teller("Phoebe", roughDef, colony);
        var (ownBefore, builtInBefore, sBefore) = (Snapshot.Of(own), Snapshot.Of(builtIn), Snapshot.Of(spectator));

        Load(World(spectator, own, builtIn));

        Get(Get(own, "difficulty")!, "classicMortars").Should().Be(worldDefault);
        Get(Get(builtIn, "difficulty")!, "classicMortars").Should().Be(worldDefault);
        Get(Get(spectator, "difficulty")!, "classicMortars").Should().Be(worldDefault);
        AssertKeeps(own, ownBefore, "classicMortars");
        AssertKeeps(builtIn, builtInBefore, "classicMortars");
        AssertKeeps(spectator, sBefore);
        // The recipes are rebuilt once, under the world default.
        T("RecipeDefGenerator").GetField("resets")!.GetValue(null).Should().Be(1);
        T("RecipeDefGenerator").GetField("storytellerDuringReset")!.GetValue(null).Should().BeSameAs(spectator);
    }
}
