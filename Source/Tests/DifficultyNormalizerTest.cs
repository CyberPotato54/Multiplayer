using System.Reflection;
using System.Text;
using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// The rule "a live object equals a reloaded one" of colony difficulty. The test compiles the real
/// <c>DifficultyNormalizer</c> of the client against stand-ins of the game's <c>Difficulty</c>, <c>DifficultyDef</c> and
/// <c>Storyteller</c>. The stand-ins carry the dial fields (generated from <see cref="DifficultyRanges"/> and its flags), a
/// small in-memory saver (<c>Scribe_Values</c>, <c>Scribe_Defs</c>, <c>Scribe_Deep</c> with the game's default and force-save
/// semantics) and a transcription of the decompiled <c>Storyteller.ExposeData</c> and
/// <c>SetupNonCustomDifficultyAnomalySettings</c>. A normalised difficulty is saved and loaded through them and compared field by
/// field with the live object. What this does NOT cover: the real saver and the real XML (rig row R-CD4 carries those), the
/// fields of <c>Difficulty</c> that the picker never offers beyond the two that the stand-in carries. A built-in difficulty whose
/// def disagrees with the world-wide <c>classicMortars</c> cannot survive a bare reload; the load step
/// (<c>ColonyDifficulty.PinWorldWideDialsInAll</c>, also compiled here) restores it, and those tests run reload plus load step.
/// </summary>
[TestFixture]
public class DifficultyNormalizerTest
{
    // The stand-in's fields and its ExposeData come from the transcription of the decompiled Difficulty.ExposeData
    // (DifficultyDecompile), not from DifficultyRanges: a field that the ranges name but the game does not save is then a field
    // the stand-in does not save either, and the round trip sees it.
    internal static string BuildStubs()
    {
        var fields = new StringBuilder();
        var defFields = new StringBuilder();
        var copy = new StringBuilder();
        var expose = new StringBuilder();
        foreach (var f in DifficultyDecompile.Saved)
        {
            var init = f.Initial == "null" ? "" : " = " + f.Initial;
            fields.Append($"public {f.Type} {f.Name}{init};\n");
            defFields.Append($"public {f.Type} {f.Name}{(f.Name == "minThreatPointsRangeCeiling" ? " = 70f" : init)};\n");
            copy.Append($"{f.Name} = src.{f.Name};\n");
            expose.Append(f.Type == "float?"
                ? $"Scribe_Values.Look(ref {f.Name}, \"{f.Name}\");\n"
                : $"Scribe_Values.Look(ref {f.Name}, \"{f.Name}\", {f.LookDefault});\n");
        }

        return $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;

            namespace RimWorld
            {
                public interface IExposable { void ExposeData(); }

                public class AnomalyPlaystyleDef : Verse.Def { public string defName; }

                public static class AnomalyPlaystyleDefOf { public static AnomalyPlaystyleDef Standard = new AnomalyPlaystyleDef { defName = "Standard" }; }

                public class DifficultyDef
                {
                    public string defName;
                    public bool isCustom;
                    {{defFields}}
                }

                public class Difficulty : IExposable
                {
                    private AnomalyPlaystyleDef anomalyPlaystyleDef;
                    private object minThreatPointsRangeCeilingCurveCached;
                    public bool childShamblersAllowed = true; // not saved by ExposeData, not set by CopyFrom
                    {{fields}}

                    public Difficulty() { }
                    public Difficulty(DifficultyDef src) { CopyFrom(src); }

                    public AnomalyPlaystyleDef AnomalyPlaystyleDef
                    {
                        get => anomalyPlaystyleDef ?? AnomalyPlaystyleDefOf.Standard;
                        set => anomalyPlaystyleDef = value;
                    }

                    public void CopyFrom(DifficultyDef src)
                    {
                        if (Multiplayer.Client.Multiplayer.ShouldSync) { Multiplayer.Client.Multiplayer.sent++; return; }
                        {{copy}}
                        SetMinThreatPointsCurve();
                    }

                    // Transcribed from the decompiled Difficulty.ExposeData.
                    public void ExposeData()
                    {
                        {{expose}}
                        Scribe_Defs.Look(ref anomalyPlaystyleDef, "anomalyPlaystyleDef");
                        if (Scribe.mode == LoadSaveMode.LoadingVars)
                        {
                            maintenanceCostFactor = Math.Max(0.01f, maintenanceCostFactor);
                            SetMinThreatPointsCurve();
                        }
                        if (Scribe.mode == LoadSaveMode.PostLoadInit && Verse.ModsConfig.AnomalyActive && anomalyPlaystyleDef == null)
                            anomalyPlaystyleDef = AnomalyPlaystyleDefOf.Standard;
                    }

                    public void SetMinThreatPointsCurve() { minThreatPointsRangeCeilingCurveCached = new object(); }
                }

                public class StorytellerDef { public string defName; }

                public class Storyteller : IExposable
                {
                    public StorytellerDef def;
                    public DifficultyDef difficultyDef;
                    public Difficulty difficulty = new Difficulty();
                    private float anomalyThreatsInactiveFraction = 0.08f;
                    private float anomalyThreatsActiveFraction = 0.3f;
                    private float? overrideAnomalyThreatsFraction;
                    private float studyEfficiencyFactor = 1f;
                    private AnomalyPlaystyleDef anomalyPlaystyleDef;

                    public Storyteller() { }
                    public void Notify_DefChanged() { }
                    public Storyteller(StorytellerDef def, DifficultyDef difficultyDef, Difficulty difficulty)
                    {
                        this.def = def;
                        this.difficultyDef = difficultyDef;
                        this.difficulty = difficulty;
                    }

                    // Transcribed from the decompiled Storyteller.ExposeData (the parts that touch the difficulty).
                    public void ExposeData()
                    {
                        Scribe_Defs.Look(ref def, "def");
                        Scribe_Defs.Look(ref difficultyDef, "difficulty");
                        if (difficultyDef.isCustom)
                            Scribe_Deep.Look(ref difficulty, "customDifficulty", difficultyDef);
                        else if (Scribe.mode == LoadSaveMode.LoadingVars)
                            difficulty = new Difficulty(difficultyDef);
                        if (Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.Saving)
                            SetupNonCustomDifficultyAnomalySettings();
                    }

                    private void SetupNonCustomDifficultyAnomalySettings()
                    {
                        if (Verse.ModsConfig.AnomalyActive && !difficultyDef.isCustom)
                        {
                            if (Scribe.mode == LoadSaveMode.LoadingVars)
                            {
                                Scribe_Values.Look(ref difficulty.anomalyThreatsInactiveFraction, "anomalyThreatsInactiveFraction", 0.08f);
                                Scribe_Values.Look(ref difficulty.anomalyThreatsActiveFraction, "anomalyThreatsActiveFraction", 0.3f);
                                Scribe_Values.Look(ref difficulty.overrideAnomalyThreatsFraction, "overrideAnomalyThreatsFraction");
                                Scribe_Values.Look(ref difficulty.studyEfficiencyFactor, "studyEfficiencyFactor", 1f);
                                Scribe_Defs.Look(ref anomalyPlaystyleDef, "anomalyPlaystyleDef");
                                difficulty.AnomalyPlaystyleDef = anomalyPlaystyleDef;
                            }
                            else if (Scribe.mode == LoadSaveMode.Saving)
                            {
                                anomalyThreatsInactiveFraction = difficulty.anomalyThreatsInactiveFraction;
                                anomalyThreatsActiveFraction = difficulty.anomalyThreatsActiveFraction;
                                overrideAnomalyThreatsFraction = difficulty.overrideAnomalyThreatsFraction;
                                studyEfficiencyFactor = difficulty.studyEfficiencyFactor;
                                anomalyPlaystyleDef = difficulty.AnomalyPlaystyleDef;
                                Scribe_Values.Look(ref anomalyThreatsInactiveFraction, "anomalyThreatsInactiveFraction", 0.08f);
                                Scribe_Values.Look(ref anomalyThreatsActiveFraction, "anomalyThreatsActiveFraction", 0.3f);
                                Scribe_Values.Look(ref overrideAnomalyThreatsFraction, "overrideAnomalyThreatsFraction");
                                Scribe_Values.Look(ref studyEfficiencyFactor, "studyEfficiencyFactor", 1f);
                                Scribe_Defs.Look(ref anomalyPlaystyleDef, "anomalyPlaystyleDef");
                            }
                        }
                    }
                }

                public static class RecipeDefGenerator
                {
                    public static int resets;
                    public static object storytellerDuringReset;
                    public static void ResetRecipeIngredientsForDifficulty()
                    {
                        resets++;
                        storytellerDuringReset = Verse.Current.Game.storyteller;
                    }
                }

                // The game's cost list caches: keyed by the Difficulty reference, so an edit in place is invisible to them.
                public static class CostListCache
                {
                    public static object cachedDifficulty;
                    public static bool value;
                    public static bool ClassicMortars(Difficulty d)
                    {
                        if (!ReferenceEquals(cachedDifficulty, d)) { cachedDifficulty = d; value = d.classicMortars; }
                        return value;
                    }
                }

                public enum LoadSaveMode { Inactive, Saving, LoadingVars, PostLoadInit }

                // A small in-memory saver with the semantics of the game's: a value equal to its default is not written
                // unless forced, and a missing label reads as the default.
                public static class Scribe
                {
                    public static LoadSaveMode mode;
                    public static Dictionary<string, object> node = new Dictionary<string, object>();
                }

                public static class Scribe_Values
                {
                    public static void Look<T>(ref T value, string label, T defaultValue = default, bool forceSave = false)
                    {
                        if (Scribe.mode == LoadSaveMode.Saving)
                        {
                            if (forceSave || !Equals(value, defaultValue)) Scribe.node[label] = value;
                        }
                        else if (Scribe.mode == LoadSaveMode.LoadingVars)
                            value = Scribe.node.TryGetValue(label, out var o) ? (T)o : defaultValue;
                    }
                }

                public static class Scribe_Defs
                {
                    public static void Look<T>(ref T def, string label) where T : class
                    {
                        if (Scribe.mode == LoadSaveMode.Saving) { if (def != null) Scribe.node[label] = def; }
                        else if (Scribe.mode == LoadSaveMode.LoadingVars) def = Scribe.node.TryGetValue(label, out var o) ? (T)o : null;
                    }
                }

                public static class Scribe_Deep
                {
                    public static void Look<T>(ref T value, string label, params object[] ctorArgs) where T : class
                    {
                        var outer = Scribe.node;
                        if (Scribe.mode == LoadSaveMode.Saving)
                        {
                            if (value == null) return;
                            var child = new Dictionary<string, object>();
                            outer[label] = child;
                            Scribe.node = child;
                            ((IExposable)(object)value).ExposeData();
                        }
                        else if (Scribe.mode == LoadSaveMode.LoadingVars)
                        {
                            if (!outer.TryGetValue(label, out var o)) { value = null; return; }
                            Scribe.node = (Dictionary<string, object>)o;
                            value = (T)Activator.CreateInstance(typeof(T), ctorArgs);
                            ((IExposable)(object)value).ExposeData();
                        }
                        Scribe.node = outer;
                    }
                }

                public static class SaveLoad
                {
                    // Saves the storyteller and loads a fresh one from what was saved, then runs the post-load pass.
                    public static Storyteller Reload(Storyteller live)
                    {
                        Scribe.node = new Dictionary<string, object>();
                        Scribe.mode = LoadSaveMode.Saving;
                        live.ExposeData();
                        Scribe.mode = LoadSaveMode.LoadingVars;
                        var loaded = new Storyteller();
                        loaded.ExposeData();
                        Scribe.mode = LoadSaveMode.PostLoadInit;
                        loaded.difficulty.ExposeData();
                        Scribe.mode = LoadSaveMode.Inactive;
                        return loaded;
                    }
                }
            }

            namespace Multiplayer.Client
            {
                // The mod's interception of a synced method: in the interface with sync on, the call is skipped and counted.
                public class MultiplayerGameComp { public bool multifaction = true; }
                public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }

                public static class Multiplayer
                {
                    public static MultiplayerGame game = new MultiplayerGame();
                    public static bool dontSync;
                    public static bool InInterface;
                    public static int sent;
                    public static bool ShouldSync => InInterface && !dontSync;
                }
            }

            namespace Verse
            {
                public static class ModsConfig { public static bool AnomalyActive = true; }

                public class Game { public RimWorld.Storyteller storyteller; }

                public class Def { }

                public static class Log
                {
                    public static List<string> errors = new List<string>();
                    public static void Error(string text) { errors.Add(text); }
                }

                public static class Current { public static Game Game = new Game(); }
            }
            """;
    }

    private static Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.Compile("DifficultyNormalizerUnderTest", ["Factions/DifficultyNormalizer.cs", "Factions/DifficultyCopy.cs", "Factions/DraftSync.cs", "Factions/DifficultyFieldWatch.cs", "Factions/ColonyDifficultyPin.cs"], BuildStubs(),
            typeof(DifficultyRanges).Assembly.Location, mscorlib);
    }

    [SetUp]
    public void AnomalyOn()
    {
        Multifaction(true);
        SetAnomaly(true);
        T("RecipeDefGenerator").GetField("resets")!.SetValue(null, 0);
        T("RecipeDefGenerator").GetField("storytellerDuringReset")!.SetValue(null, null);
        T("CostListCache").GetField("cachedDifficulty")!.SetValue(null, null);
        Set(asm.GetType("Verse.Current")!.GetField("Game")!.GetValue(null)!, "storyteller", null);
    }

    private static void Multifaction(bool on) =>
        Set(Get<object>(asm.GetType("Multiplayer.Client.Multiplayer")!.GetField("game")!.GetValue(null)!, "gameComp"), "multifaction", on);

    private static void SetAnomaly(bool on) =>
        asm.GetType("Verse.ModsConfig")!.GetField("AnomalyActive")!.SetValue(null, on);

    private static Type T(string name) => asm.GetType("RimWorld." + name)!;

    private static object New(string type) => Activator.CreateInstance(T(type))!;

    private static object Def(string name, bool custom, Action<object>? edit = null)
    {
        var def = New("DifficultyDef");
        Set(def, "defName", name);
        Set(def, "isCustom", custom);
        edit?.Invoke(def);
        return def;
    }

    private static object Dial(object def, Action<object>? edit = null)
    {
        var difficulty = Activator.CreateInstance(T("Difficulty"), def)!;
        edit?.Invoke(difficulty);
        return difficulty;
    }

    private static object Teller(object def, object difficultyDef, object difficulty) =>
        Activator.CreateInstance(T("Storyteller"), def, difficultyDef, difficulty)!;

    private static object StorytellerDef(string name)
    {
        var d = New("StorytellerDef");
        Set(d, "defName", name);
        return d;
    }

    private static void Set(object o, string field, object? value) =>
        o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(o, value);

    private static object? Get(object o, string field) =>
        o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(o);

    private static T Get<T>(object o, string field) => (T)Get(o, field)!;

    private static object Normalize(object sent, object def, object current, out string? problem)
    {
        var args = new[] { sent, def, current, null };
        var result = asm.GetType("Multiplayer.Client.Factions.DifficultyNormalizer")!.GetMethod("Normalize")!.Invoke(null, args)!;
        problem = (string?)args[3];
        return result;
    }

    private static Type Command() => asm.GetType("Multiplayer.Client.Factions.ColonyDifficulty")!;

    // What Apply does after the normaliser: the world-wide dials come from the world default, or stay the colony's own when
    // there is none.
    private static object Apply(object sent, object def, object current, object? world, out string? problem)
    {
        var result = Normalize(sent, def, current, out problem);
        var source = world != null ? Get<object>(world, "difficulty") : Get<object>(current, "difficulty");
        Command().GetMethod("PinWorldWideDials")!.Invoke(null, [result, source]);
        return result;
    }

    // The load step (and the change of the world default): the same function over every colony's storyteller, then the recipes.
    private static void PinAll(IEnumerable<object> tellers, object? worldDefault)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(T("Storyteller")))!;
        foreach (var t in tellers) list.Add(t);
        Command().GetMethod("PinEveryColony")!.Invoke(null, [list, worldDefault]);
    }

    private static int Resets() => (int)T("RecipeDefGenerator").GetField("resets")!.GetValue(null)!;

    private static object Reload(object teller) => asm.GetType("RimWorld.SaveLoad")!.GetMethod("Reload")!.Invoke(null, [teller])!;

    private static void AssertSameFieldByField(object live, object reloaded)
    {
        foreach (var field in T("Difficulty").GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (field.Name.EndsWith("Cached")) continue;
            field.GetValue(reloaded).Should().Be(field.GetValue(live), "field " + field.Name);
        }

        asm.GetType("Multiplayer.Client.Factions.DifficultyNormalizer")!.GetMethod("Equal")!
            .Invoke(null, [live, reloaded]).Should().Be(true);
    }

    private static object CurrentTeller(object? playstyle = null)
    {
        var def = Def("Current", custom: false);
        var difficulty = Dial(def, d => { if (playstyle != null) T("Difficulty").GetProperty("AnomalyPlaystyleDef")!.SetValue(d, playstyle); });
        return Teller(StorytellerDef("Cassandra"), def, difficulty);
    }

    private static object WorldTeller(bool classicMortars)
    {
        var def = Def("World", custom: false);
        var difficulty = Dial(def, d => Set(d, "classicMortars", classicMortars));
        return Teller(StorytellerDef("Cassandra"), def, difficulty);
    }

    [Test]
    public void ABuiltInDifficultyIsTheDefPlusTheAnomalyValuesAndSurvivesAReload()
    {
        var rough = Def("Rough", custom: false, d => { Set(d, "threatScale", 1.5f); Set(d, "mineYieldFactor", 0.8f); });
        var sent = Dial(rough, d =>
        {
            Set(d, "threatScale", 4f); // not the def's: a reload would not keep it
            Set(d, "mineYieldFactor", 3f);
            Set(d, "classicMortars", true);
            Set(d, "anomalyThreatsInactiveFraction", 0.5f);
            Set(d, "anomalyThreatsActiveFraction", 0.6f);
            Set(d, "overrideAnomalyThreatsFraction", (float?)0.2f);
            Set(d, "studyEfficiencyFactor", 2.5f);
        });

        var result = Normalize(sent, rough, CurrentTeller(), out var problem);

        problem.Should().BeNull();
        Get<float>(result, "threatScale").Should().Be(1.5f);
        Get<float>(result, "mineYieldFactor").Should().Be(0.8f);
        Get<bool>(result, "classicMortars").Should().BeFalse("it follows the world default");
        Get<float>(result, "anomalyThreatsInactiveFraction").Should().Be(0.5f);
        Get<float>(result, "anomalyThreatsActiveFraction").Should().Be(0.6f);
        Get<float?>(result, "overrideAnomalyThreatsFraction").Should().Be(0.2f);
        Get<float>(result, "studyEfficiencyFactor").Should().Be(2.5f);

        var live = Teller(StorytellerDef("Cassandra"), rough, result);
        var reloaded = Reload(live);
        Get<object>(reloaded, "difficultyDef").Should().BeSameAs(rough);
        AssertSameFieldByField(result, Get<object>(reloaded, "difficulty"));
    }

    [Test]
    public void ACustomDifficultyIsTakenFieldByFieldAndSurvivesAReload()
    {
        var custom = Def("Custom", custom: true, d => Set(d, "minThreatPointsRangeCeiling", 80f));
        var sent = Dial(custom, d =>
        {
            foreach (var range in DifficultyRanges.All)
            {
                var field = T("Difficulty").GetField(range.Field)!;
                var mid = (range.Min + range.Max) / 2f;
                field.SetValue(d, field.FieldType == typeof(float?) ? (float?)mid : mid);
            }

            foreach (var flag in DifficultyRanges.Flags)
                Set(d, flag, !(bool)Get(d, flag)!);

            Set(d, "minThreatPointsRangeCeiling", 999f); // the picker does not offer it
        });

        var result = Normalize(sent, custom, CurrentTeller(), out var problem);

        problem.Should().BeNull();
        foreach (var range in DifficultyRanges.All)
            Get(result, range.Field).Should().Be(Get(sent, range.Field), range.Field);
        foreach (var flag in DifficultyRanges.Flags)
            Get(result, flag).Should().Be(Get(sent, flag), flag);
        Get<float>(result, "minThreatPointsRangeCeiling").Should().Be(80f, "a field the picker does not offer stays the def's");

        var live = Teller(StorytellerDef("Randy"), custom, result);
        var reloaded = Reload(live);
        AssertSameFieldByField(result, Get<object>(reloaded, "difficulty"));
    }

    [Test]
    public void ADialTheGameDoesNotSaveIsNeverTakenFromTheCommand()
    {
        // childShamblersAllowed: a picker checkbox, but ExposeData has no node for it, so a reload reads the initial value, true.
        var custom = Def("Custom", custom: true);
        var sent = Dial(custom, d => Set(d, "childShamblersAllowed", false));

        var result = Normalize(sent, custom, CurrentTeller(), out var problem);

        problem.Should().BeNull();
        Get<bool>(result, "childShamblersAllowed").Should().BeTrue("a reload gives the initial value");
        var reloaded = Reload(Teller(StorytellerDef("Randy"), custom, result));
        AssertSameFieldByField(result, Get<object>(reloaded, "difficulty"));
    }

    [Test]
    public void ACopyOfALiveDifficultyThatHoldsAnUnsavedValueEqualsTheReloadedOne()
    {
        // A live object that holds false (an old build, a debug action): a new colony copies it, a reload makes it true.
        var custom = Def("Custom", custom: true);
        var live = Dial(custom, d => { Set(d, "childShamblersAllowed", false); WithPlaystyle(d); });

        var copy = asm.GetType("Multiplayer.Client.Factions.DifficultyCopy")!.GetMethod("Of", [T("Difficulty"), T("DifficultyDef")])!
            .Invoke(null, [live, custom])!;

        Get<bool>(copy, "childShamblersAllowed").Should().BeTrue();
        var reloaded = Reload(Teller(StorytellerDef("Randy"), custom, copy));
        AssertSameFieldByField(copy, Get<object>(reloaded, "difficulty"));
    }

    private static void InTheInterface(bool on)
    {
        var m = asm.GetType("Multiplayer.Client.Multiplayer")!;
        m.GetField("InInterface")!.SetValue(null, on);
        m.GetField("sent")!.SetValue(null, 0);
        m.GetField("dontSync")!.SetValue(null, false);
    }

    private static int Sent() => (int)asm.GetType("Multiplayer.Client.Multiplayer")!.GetField("sent")!.GetValue(null)!;

    private static bool DontSync() => (bool)asm.GetType("Multiplayer.Client.Multiplayer")!.GetField("dontSync")!.GetValue(null)!;

    [Test]
    public void ACopyOfABuiltInDifficultyMadeInTheInterfaceIsWholeAndSendsNothing()
    {
        var rough = Def("Rough", custom: false, d => Set(d, "threatScale", 1.75f));
        var live = Dial(rough, d => WithPlaystyle(d));
        Get<float>(live, "threatScale").Should().Be(1.75f);

        InTheInterface(true);
        try
        {
            var copy = asm.GetType("Multiplayer.Client.Factions.DifficultyCopy")!.GetMethod("Of", [T("Difficulty"), T("DifficultyDef")])!
                .Invoke(null, [live, rough])!;
            Get<float>(copy, "threatScale").Should().Be(1.75f);
            Sent().Should().Be(0);
            DontSync().Should().BeFalse();
        }
        finally
        {
            InTheInterface(false);
        }
    }

    [Test]
    public void TheNormalisedDifficultyOfABuiltInDefMadeInTheInterfaceIsWholeAndSendsNothing()
    {
        var rough = Def("Rough", custom: false, d => Set(d, "threatScale", 1.75f));
        var live = Dial(rough, d => WithPlaystyle(d));
        var teller = Teller(StorytellerDef("Cassandra"), rough, live);

        InTheInterface(true);
        try
        {
            var normalised = Normalize(live, rough, teller, out var problem);
            problem.Should().BeNull();
            Get<float>(normalised, "threatScale").Should().Be(1.75f);
            Sent().Should().Be(0);
        }
        finally
        {
            InTheInterface(false);
        }
    }

    [Test]
    public void ARawNullPlaystyleAndTheDefaultPlaystyleAreTheSameDifficulty()
    {
        var custom = Def("Custom", custom: true);
        var withNull = Dial(custom);
        var withStandard = Dial(custom, d => WithPlaystyle(d));
        asm.GetType("Multiplayer.Client.Factions.DifficultyNormalizer")!.GetMethod("Equal")!
            .Invoke(null, [withNull, withStandard]).Should().Be(true);
    }

    [Test]
    public void AValueInTheSlackIsClampedToTheRangeBeforeItIsStored()
    {
        var custom = Def("Custom", custom: true);
        var sent = Dial(custom, d => { Set(d, "threatScale", 5.00005f); Set(d, "maintenanceCostFactor", 0.00995f); Set(d, "overrideAnomalyThreatsFraction", (float?)1.00005f); });
        var result = Normalize(sent, custom, CurrentTeller(), out var problem);
        problem.Should().BeNull();
        Get<float>(result, "threatScale").Should().Be(5f);
        Get<float>(result, "maintenanceCostFactor").Should().Be(0.01f);
        Get<float?>(result, "overrideAnomalyThreatsFraction").Should().Be(1f);
    }

    [Test]
    public void ACustomValueOutOfRangeIsRefusedNamingTheField()
    {
        var custom = Def("Custom", custom: true);
        var sent = Dial(custom, d => Set(d, "threatScale", 5.01f));
        Normalize(sent, custom, CurrentTeller(), out var problem);
        problem.Should().Be(ColonyDifficultyTexts.OutOfRangeFor("threatScale"));
    }

    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void ACustomValueThatIsNotFiniteIsRefused(float value)
    {
        var custom = Def("Custom", custom: true);
        var sent = Dial(custom, d => Set(d, "cropYieldFactor", value));
        Normalize(sent, custom, CurrentTeller(), out var problem);
        problem.Should().Be(ColonyDifficultyTexts.OutOfRangeFor("cropYieldFactor"));
    }

    [Test]
    public void ABuiltInDifficultyWithABadAnomalyValueIsRefused()
    {
        var rough = Def("Rough", custom: false);
        var sent = Dial(rough, d => Set(d, "studyEfficiencyFactor", 99f));
        Normalize(sent, rough, CurrentTeller(), out var problem);
        problem.Should().Be(ColonyDifficultyTexts.OutOfRangeFor("studyEfficiencyFactor"));
    }

    [Test]
    public void TheAnomalyPlaystyleComesFromTheColonysCurrentStorytellerAndSurvivesAReload()
    {
        var playstyle = New("AnomalyPlaystyleDef");
        Set(playstyle, "defName", "Current");
        var other = New("AnomalyPlaystyleDef");
        Set(other, "defName", "Sent");
        var rough = Def("Rough", custom: false);
        var sent = Dial(rough, d => T("Difficulty").GetProperty("AnomalyPlaystyleDef")!.SetValue(d, other));

        var result = Normalize(sent, rough, CurrentTeller(playstyle), out _);

        T("Difficulty").GetProperty("AnomalyPlaystyleDef")!.GetValue(result).Should().BeSameAs(playstyle);
        var reloaded = Reload(Teller(StorytellerDef("Cassandra"), rough, result));
        AssertSameFieldByField(result, Get<object>(reloaded, "difficulty"));
    }

    [Test]
    public void ABuiltInColonyHoldsTheWorldsMortarsLiveAndAReloadPlusTheLoadStepAgree()
    {
        // The def's classicMortars is false; the world default is custom with mortars on.
        var rough = Def("Rough", custom: false);
        var world = WorldTeller(true);
        var live = Apply(Dial(rough), rough, CurrentTeller(), world, out var problem);
        problem.Should().BeNull();
        Get<bool>(live, "classicMortars").Should().BeTrue("the colony follows the world default");

        var reloaded = Reload(Teller(StorytellerDef("Cassandra"), rough, live));
        Get<bool>(Get<object>(reloaded, "difficulty"), "classicMortars").Should().BeFalse("a bare reload rebuilds the def's value");

        PinAll([reloaded], world);
        AssertSameFieldByField(live, Get<object>(reloaded, "difficulty"));
    }

    [Test]
    public void WithoutAWorldDefaultTheColonysCurrentValueIsKeptNotTheCommands()
    {
        var custom = Def("Custom", custom: true);
        var current = CurrentTeller(); // classicMortars false
        Get<bool>(Apply(Dial(custom, d => Set(d, "classicMortars", true)), custom, current, null, out _), "classicMortars")
            .Should().BeFalse();

        // And the other way: a colony that has it on keeps it on when the command says off.
        Get<bool>(Apply(Dial(custom, d => Set(d, "classicMortars", false)), custom, WorldTeller(true), null, out _), "classicMortars")
            .Should().BeTrue();

        // The load step with no world default leaves every colony alone and does not rebuild the recipes.
        var colony = Teller(StorytellerDef("Cassandra"), custom, Dial(custom, d => Set(d, "classicMortars", true)));
        var before = Get<object>(colony, "difficulty");
        PinAll([colony], null);
        Get<object>(colony, "difficulty").Should().BeSameAs(before);
        Resets().Should().Be(0);
    }

    [Test]
    public void InAGameWithoutColoniesNothingIsPinnedAndNoRecipeIsRebuilt()
    {
        // A hosted game with multifaction off: the host changed classic mortars on the one live storyteller (the 0.1.2
        // host-only field path), the spectator's storyteller kept the value it was hosted with. A reload follows.
        Multifaction(false);
        var custom = Def("Custom", custom: true);
        var host = Teller(StorytellerDef("Cassandra"), custom, Dial(custom, d => Set(d, "classicMortars", true)));
        var spectator = Teller(StorytellerDef("Cassandra"), custom, Dial(custom, d => Set(d, "classicMortars", false)));
        var before = Get<object>(host, "difficulty");

        var reloadedHost = Reload(host);
        PinAll([reloadedHost, spectator], spectator);

        Get<bool>(Get<object>(reloadedHost, "difficulty"), "classicMortars").Should().BeTrue("the host's change survives the reload");
        Resets().Should().Be(0);
        Get<object>(host, "difficulty").Should().BeSameAs(before);

        // And the same step in a game with colonies still pins, so the guard is the flag and nothing else.
        Multifaction(true);
        PinAll([reloadedHost, spectator], spectator);
        Get<bool>(Get<object>(reloadedHost, "difficulty"), "classicMortars").Should().BeFalse();
        Resets().Should().Be(1);
    }

    private static object WithPlaystyle(object d)
    {
        T("Difficulty").GetProperty("AnomalyPlaystyleDef")!.SetValue(d, T("AnomalyPlaystyleDefOf").GetField("Standard")!.GetValue(null));
        return d;
    }

    [Test]
    public void AnAdminChangeOfTheWorldDefaultThenAReloadGivesEveryColonyTheSpectatorsValue()
    {
        var rough = Def("Rough", custom: false);
        var custom = Def("Custom", custom: true);
        var builtIn = Teller(StorytellerDef("Cassandra"), rough, Dial(rough, d => WithPlaystyle(d)));
        var customColony = Teller(StorytellerDef("Randy"), custom, Dial(custom, d => WithPlaystyle(d)));
        var spectator = WorldTeller(false);

        // AdminApply on the spectator: the spectator takes the sent value, then every colony is pinned to it.
        Set(Get<object>(spectator, "difficulty"), "classicMortars", true);
        PinAll([builtIn, customColony, spectator], spectator);
        Get<bool>(Get<object>(builtIn, "difficulty"), "classicMortars").Should().BeTrue();
        Get<bool>(Get<object>(customColony, "difficulty"), "classicMortars").Should().BeTrue();

        // A client that loads the save: the built-in colony rebuilds from its def, the custom one keeps its saved value; the
        // load step then gives both the spectator's value.
        var reloadedBuiltIn = Reload(builtIn);
        var reloadedCustom = Reload(customColony);
        Get<bool>(Get<object>(reloadedBuiltIn, "difficulty"), "classicMortars").Should().BeFalse();
        PinAll([reloadedBuiltIn, reloadedCustom], spectator);
        AssertSameFieldByField(Get<object>(builtIn, "difficulty"), Get<object>(reloadedBuiltIn, "difficulty"));
        AssertSameFieldByField(Get<object>(customColony, "difficulty"), Get<object>(reloadedCustom, "difficulty"));
    }

    [Test]
    public void AWorldSavedOn012WhoseColoniesDifferIsPinnedAtLoadAndTheRecipesAreRebuiltUnderTheSpectator()
    {
        var custom = Def("Custom", custom: true);
        var a = Teller(StorytellerDef("A"), custom, Dial(custom, d => Set(d, "classicMortars", true)));
        var b = Teller(StorytellerDef("B"), custom, Dial(custom, d => Set(d, "classicMortars", false)));
        var spectator = Teller(StorytellerDef("S"), custom, Dial(custom, d => Set(d, "classicMortars", true)));

        // A client that has colony B installed (the game's storyteller) while the load step runs.
        var game = asm.GetType("Verse.Current")!.GetField("Game")!.GetValue(null)!;
        Set(game, "storyteller", b);

        PinAll([a, b, spectator], spectator);

        Get<bool>(Get<object>(a, "difficulty"), "classicMortars").Should().BeTrue();
        Get<bool>(Get<object>(b, "difficulty"), "classicMortars").Should().BeTrue();
        Resets().Should().Be(1);
        T("RecipeDefGenerator").GetField("storytellerDuringReset")!.GetValue(null).Should().BeSameAs(spectator);
        Get<object>(game, "storyteller").Should().BeSameAs(b, "the installed colony is put back");
    }

    [Test]
    public void ThePinAssignsACopyOnlyWhenTheValueChangesAndTheCostCachesNeverGoStale()
    {
        var custom = Def("Custom", custom: true);
        var cached = Dial(custom, d => Set(d, "classicMortars", false));
        var colony = Teller(StorytellerDef("A"), custom, cached);
        var spectator = WorldTeller(true);

        // Another client last evaluated this colony's difficulty: its cache points at the old object.
        var cache = T("CostListCache");
        cache.GetMethod("ClassicMortars")!.Invoke(null, [cached]).Should().Be(false);

        PinAll([colony, spectator], spectator);

        var now = Get<object>(colony, "difficulty");
        now.Should().NotBeSameAs(cached, "a changed dial gets a new Difficulty object, so the reference-keyed caches refresh");
        cache.GetMethod("ClassicMortars")!.Invoke(null, [now]).Should().Be(true);
        Get<object>(colony, "difficultyDef").Should().BeSameAs(custom);

        // Already equal: the same object stays, nothing is replaced, so no cache is disturbed.
        PinAll([colony, spectator], spectator);
        Get<object>(colony, "difficulty").Should().BeSameAs(now);

        // The same state on a client that loaded the save: a fresh object, which no cache has seen.
        var loaded = Reload(colony);
        PinAll([loaded, spectator], spectator);
        cache.GetMethod("ClassicMortars")!.Invoke(null, [Get<object>(loaded, "difficulty")]).Should().Be(true);
    }

    [Test]
    public void ThePinWritesOnlyTheWorldWideDialsAndLeavesTheSpectatorAlone()
    {
        var rough = Def("Rough", custom: true);
        var spectator = WorldTeller(true);
        Set(Get<object>(spectator, "difficulty"), "threatScale", 3f);
        var colony = Teller(StorytellerDef("Cassandra"), rough, Dial(rough, d => Set(d, "threatScale", 1.5f)));
        var spectatorDifficulty = Get<object>(spectator, "difficulty");

        PinAll([spectator, colony], spectator);

        Get<float>(Get<object>(colony, "difficulty"), "threatScale").Should().Be(1.5f);
        Get<float>(Get<object>(spectator, "difficulty"), "threatScale").Should().Be(3f);
        Get<object>(spectator, "difficulty").Should().BeSameAs(spectatorDifficulty);
        Get<bool>(Get<object>(colony, "difficulty"), "classicMortars").Should().BeTrue();
        ColonyDifficultyPolicy.WorldWideDials.Should().Equal("classicMortars");
    }

    [Test]
    public void WithoutAnAnomalyTheBuiltInDifficultyIsExactlyTheDefAndSurvivesAReload()
    {
        SetAnomaly(false);
        var rough = Def("Rough", custom: false, d => Set(d, "threatScale", 2f));
        var sent = Dial(rough, d => { Set(d, "threatScale", 4f); Set(d, "studyEfficiencyFactor", 3f); });

        var result = Normalize(sent, rough, CurrentTeller(), out var problem);

        problem.Should().BeNull();
        AssertSameFieldByField(Dial(rough), result);
        var reloaded = Reload(Teller(StorytellerDef("Cassandra"), rough, result));
        AssertSameFieldByField(result, Get<object>(reloaded, "difficulty"));
    }

    [Test]
    public void ANormalisedObjectDoesNotShareAnythingWithTheCommandsObject()
    {
        var custom = Def("Custom", custom: true);
        var sent = Dial(custom);
        var result = Normalize(sent, custom, CurrentTeller(), out _);
        result.Should().NotBeSameAs(sent);
    }

    [Test]
    public void TheNormaliserIsAStandaloneFileOfTheClient()
    {
        var text = File.ReadAllText(ClientSource.File("Factions/DifficultyNormalizer.cs"));
        text.Should().NotContain("Rand.").And.NotContain("DateTime").And.NotContain("Faction.OfPlayer")
            .And.NotContain("Find.CurrentMap").And.NotContain("Multiplayer.MapContext");
    }
}
