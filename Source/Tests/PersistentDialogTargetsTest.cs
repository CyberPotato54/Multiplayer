using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// PD1: a persistent dialog option whose delegate target is a thing or a comp saves and loads. The target rules are a pure
/// helper (compiled here with stand-ins); the save and load code of PersistentDialogs.cs is read as syntax, because it
/// needs the game's Scribe.
/// </summary>
[TestFixture]
public class PersistentDialogTargetsTest
{
    private const string Dialogs = "Persistent/PersistentDialogs.cs";
    private const string Targets = "Persistent/PersistentDialogTargets.cs";

    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using System.Runtime.CompilerServices;

        namespace Verse
        {
            public enum LookMode { Undefined, Value, Deep, Reference, Def, Collection }
            public interface ILoadReferenceable { }
            public interface IExposable { }
            public class Def { }
            public static class ParseHelper
            {
                public static bool HandlesType(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string);
            }
            public class Thing : ILoadReferenceable { }
            public class ThingWithComps : Thing { public List<ThingComp> AllComps = new List<ThingComp>(); }
            public abstract class ThingComp { public ThingWithComps parent; }
        }

        namespace Multiplayer.Client
        {
            public static class Extensions
            {
                public static bool IsCompilerGenerated(this Type type)
                {
                    while (type != null)
                    {
                        if (type.GetCustomAttributes(false).Any(a => a is CompilerGeneratedAttribute)) return true;
                        type = type.DeclaringType;
                    }
                    return false;
                }

                public static FieldInfo[] GetDeclaredInstanceFields(this Type type) =>
                    type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            }
        }

        namespace Probe
        {
            public class Effecter { }
            public class Pawn : Verse.Thing { }
            public class PlainBox { public int n; }

            public class PlainThing : Verse.ThingWithComps { public Effecter effecter; public int n; }
            public class LoadableThing : Verse.ThingWithComps { public Pawn pawn; public int n; public string text; }
            public class NoFieldThing : Verse.Thing { }
            public class NodeLikeComp : Verse.ThingComp { private int closeTick; public Effecter fx; }
            public class ExposableComp : Verse.ThingComp, Verse.IExposable { }
            public class NotAThing { public int n; }
            public class ListThing : Verse.Thing { public List<int> numbers; }

            public static class Targets
            {
                public static object Closure() { int x = 3; Func<int> f = () => x; return f.Target; }
                public static object StaticLambda() { Func<int> f = () => 1; return f.Target; }
                public static object Kind(object o) => Multiplayer.Client.PersistentDialogTargets.Kind(o).ToString();
                public static bool Saves(Type t) => Multiplayer.Client.PersistentDialogTargets.SavesFields(t);
                public static bool Unloadable(Type t) => Multiplayer.Client.PersistentDialogTargets.IsUnloadablePlain(t);
                public static bool IsComp(Type t) => Multiplayer.Client.PersistentDialogTargets.IsComp(t);
                public static object Mode() => (int)Multiplayer.Client.PersistentDialogTargets.CompMode;

                public static object Find(object parent, string typeName) =>
                    Multiplayer.Client.PersistentDialogTargets.FindComp((Verse.ThingWithComps)parent, typeName);
            }
        }
        """;

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void Compile() => asm = ClientCompile.Compile("PersistentDialogTargetsUnderTest", [Targets], StandIns);

    private object Probe(string name) => Activator.CreateInstance(asm.GetType("Probe." + name)!)!;

    private Type ProbeType(string name) => asm.GetType("Probe." + name)!;

    private object? Call(string method, params object?[] args) =>
        asm.GetType("Probe.Targets")!.GetMethod(method)!.Invoke(null, args);

    [Test]
    public void KindNamesAClosureAReferenceACompAndTheRest()
    {
        Call("Kind", Call("Closure")).Should().Be("Closure");
        Call("Kind", Call("StaticLambda")).Should().Be("Closure");
        Call("Kind", Probe("Pawn")).Should().Be("Reference");
        Call("Kind", Probe("PlainThing")).Should().Be("Reference");
        Call("Kind", Probe("NodeLikeComp")).Should().Be("Comp");
        Call("Kind", Probe("NotAThing")).Should().Be("Other");
    }

    [Test]
    public void AClosureKeepsItsFields()
    {
        Call("Saves", Call("Closure")!.GetType()).Should().Be(true);
        Call("Saves", Call("StaticLambda")!.GetType()).Should().Be(true);
    }

    [Test]
    public void AComp_NeverSavesFields()
    {
        Call("Saves", ProbeType("NodeLikeComp")).Should().Be(false);
        Call("Saves", ProbeType("ExposableComp")).Should().Be(true, "an exposable comp keeps its 0.1.2 save and is not a plain object");
    }

    [Test]
    public void AThingWithAFieldOfAPlainTypeSavesNoFields()
    {
        // The monolith holds effecters and sustainers: 0.1.2 saved each as a plain object and failed to load it
        Call("Saves", ProbeType("PlainThing")).Should().Be(false);
        Call("Saves", ProbeType("ListThing")).Should().Be(false);
    }

    [Test]
    public void AThingWhoseFieldsAllLoadedOn012KeepsItsSavedBytes()
    {
        Call("Saves", ProbeType("LoadableThing")).Should().Be(true);
        Call("Saves", ProbeType("NoFieldThing")).Should().Be(true);
    }

    [Test]
    public void ThePlainObjectRuleIsTheOneNoLoaderHas()
    {
        Call("Unloadable", ProbeType("PlainBox")).Should().Be(true);
        Call("Unloadable", ProbeType("Effecter")).Should().Be(true);
        Call("Unloadable", ProbeType("Pawn")).Should().Be(false, "a reference");
        Call("Unloadable", typeof(int)).Should().Be(false);
        Call("Unloadable", typeof(string)).Should().Be(false);
        Call("Unloadable", typeof(Action)).Should().Be(false, "a delegate");
        Call("Unloadable", ProbeType("ExposableComp")).Should().Be(false);
        Call("Unloadable", Call("Closure")!.GetType()).Should().Be(false);
    }

    [Test]
    public void TheCompModeIs102AndOnlyACompTypeIsAComp()
    {
        Call("Mode").Should().Be(102);
        Call("IsComp", ProbeType("NodeLikeComp")).Should().Be(true);
        Call("IsComp", ProbeType("PlainThing")).Should().Be(false);
        Call("IsComp", ProbeType("NotAThing")).Should().Be(false);
    }

    [Test]
    public void FindCompTakesTheFirstCompOfTheTypeName()
    {
        var parent = Probe("NoFieldThing");
        var thing = Activator.CreateInstance(asm.GetType("Verse.ThingWithComps")!)!;
        var comps = (System.Collections.IList)thing.GetType().GetField("AllComps")!.GetValue(thing)!;
        var a = Probe("ExposableComp");
        var b = Probe("NodeLikeComp");
        comps.Add(a);
        comps.Add(b);

        Call("Find", thing, "Probe.NodeLikeComp").Should().BeSameAs(b);
        Call("Find", thing, "Probe.Nothing").Should().BeNull();
        Call("Find", thing, null).Should().BeNull();
        Call("Find", null, "Probe.NodeLikeComp").Should().BeNull();
        parent.Should().NotBeNull();
    }

    // ---- wiring of the save code ----

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static MethodDeclarationSyntax DelegateValues() =>
        ClientSource.Root(Dialogs).DescendantNodes().OfType<MethodDeclarationSyntax>()
            .First(m => m.Identifier.Text == "DelegateValues");

    [Test]
    public void DelegateValues_YieldsTheFieldsOnlyBehindSavesFields()
    {
        var body = Squash(DelegateValues().ToString());
        var guard = body.IndexOf("PersistentDialogTargets.SavesFields(target.GetType())", StringComparison.Ordinal);
        var loop = body.IndexOf("foreach(varfieldintarget.GetType().GetDeclaredInstanceFields())", StringComparison.Ordinal);
        var targetSave = body.IndexOf("yieldreturnnewFieldSave(this,target.GetType(),target);", StringComparison.Ordinal);

        targetSave.Should().BeGreaterThan(0, "the target itself is still saved");
        guard.Should().BeGreaterThan(targetSave);
        loop.Should().BeGreaterThan(guard, "the field loop sits behind the rule");
        body.Substring(guard - 30, 30).Should().Contain("if(!", "a target that does not save fields leaves the method");
    }

    [Test]
    public void FieldSave_PicksTheCompModeOnlyWhereThePlainObjectModeWasPicked()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Dialogs)));
        var comp = text.IndexOf("elseif(PersistentDialogTargets.IsComp(type))mode=PersistentDialogTargets.CompMode;else" +
                                "mode=PlainObjectMode;", StringComparison.Ordinal);
        var exposable = text.IndexOf("elseif(typeof(IExposable).IsAssignableFrom(type))mode=LookMode.Deep;", StringComparison.Ordinal);

        exposable.Should().BeGreaterThan(0);
        comp.Should().BeGreaterThan(exposable, "every mode 0.1.2 could load is chosen first, so only a plain object changes");
    }

    [Test]
    public void FieldSave_WritesTheParentThingAndTheTypeNameAndFindsTheCompOnResolve()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Dialogs)));
        var start = text.IndexOf("elseif(mode==PersistentDialogTargets.CompMode)", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var block = text.Substring(start, 900);

        block.Should().Contain("Scribe_References.Look(refcompParent,\"compParent\")");
        block.Should().Contain("Scribe_Values.Look(refcompType,\"compType\")");
        block.Should().Contain("Scribe.mode==LoadSaveMode.ResolvingCrossRefs");
        block.Should().Contain("PersistentDialogTargets.FindComp(compParent,compType)");
    }

    [Test]
    public void TheNewFileDeclaresTheCompModeAs102()
    {
        Squash(File.ReadAllText(ClientSource.File(Targets))).Should().Contain("CompMode=(LookMode)102;");
    }
}
