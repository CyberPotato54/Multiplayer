using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Compiles methods or whole classes of a client file next to stand-ins of the game types they read, as
/// <see cref="DeterminismPicksTest"/> does. Attributes are removed, so a patch class compiles without its target. The
/// stand-ins sit in the global namespace and may hold a driver class that builds a scene and reads it back.
/// </summary>
internal sealed class AnomalyStubCode(Assembly assembly)
{
    public Type Type(string name) => assembly.GetType(name) ?? throw new InvalidOperationException("no type " + name);

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    // An overloaded name is told apart by the argument count (the helpers of ClockStamps have a form with and one without
    // a TickManager); two overloads of the same count need the caller to pick the method itself.
    public object? Call(string type, string method, params object?[] args)
    {
        var named = Type(type).GetMethods(Any).Where(m => m.Name == method).ToList();
        var found = named.Count == 1 ? named[0] : named.Single(m => m.GetParameters().Length == args.Length);
        return found.Invoke(null, args);
    }

    public T Get<T>(string type, string field) => (T)Type(type).GetField(field, Any)!.GetValue(null)!;

    public void Set(string type, string field, object? value) => Type(type).GetField(field, Any)!.SetValue(null, value);

    private const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Reflection;
        using System.Reflection.Emit;
        using HarmonyLib;

        """;

    // The client methods go into one static class of the given name, so calls between them resolve unqualified.
    public static AnomalyStubCode Methods(string stubs, string className, params MethodDeclarationSyntax[] methods) =>
        MethodsWith(stubs, className, "", methods);

    // As Methods, with stand-in members (fields the methods read) in the same class.
    public static AnomalyStubCode MethodsWith(string stubs, string className, string standInMembers,
        params MethodDeclarationSyntax[] methods)
    {
        var members = string.Join("\n", methods.Select(m => m.WithAttributeLists(default).ToFullString()));
        return Emit(Usings + stubs + $"\npublic static class {className} {{\n{standInMembers}\n{members}\n}}\n");
    }

    // Whole classes of a client file, without their attributes and their members' attributes.
    public static AnomalyStubCode Classes(string stubs, string file, params string[] classNames) =>
        ClassesOf(stubs, (file, classNames));

    // As Classes, for classes of several client files.
    public static AnomalyStubCode ClassesOf(string stubs, params (string File, string[] Names)[] parts)
    {
        var classes = parts.SelectMany(part =>
        {
            var root = ClientSource.Root(part.File);
            return part.Names.Select(name =>
            {
                var found = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == name).ToList();
                if (found.Count == 0)
                {
                    // A struct (a small state value of a patch) has no attributes to strip.
                    var structs = root.DescendantNodes().OfType<StructDeclarationSyntax>().Where(c => c.Identifier.Text == name).ToList();
                    Assert.That(structs, Has.Count.EqualTo(1), $"class {name} in {part.File}");
                    return structs[0].ToFullString();
                }

                Assert.That(found, Has.Count.EqualTo(1), $"class {name} in {part.File}");
                return StripAttributes(found[0]).ToFullString();
            });
        });
        return Emit(Usings + stubs + "\n" + string.Join("\n", classes) + "\n");
    }

    private static ClassDeclarationSyntax StripAttributes(ClassDeclarationSyntax c) =>
        c.ReplaceNodes(c.DescendantNodesAndSelf().OfType<MemberDeclarationSyntax>(),
            (_, rewritten) => rewritten switch
            {
                MethodDeclarationSyntax m => m.WithAttributeLists(default)
                    .WithParameterList(m.ParameterList.WithParameters(SyntaxFactory.SeparatedList(
                        m.ParameterList.Parameters.Select(p => p.WithAttributeLists(default))))),
                BaseTypeDeclarationSyntax t => t.WithAttributeLists(default),
                FieldDeclarationSyntax f => f.WithAttributeLists(default),
                PropertyDeclarationSyntax p => p.WithAttributeLists(default),
                _ => rewritten,
            });

    private static AnomalyStubCode Emit(string source)
    {
        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[]
            {
                "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll",
                "netstandard.dll", "mscorlib.dll", "System.Reflection.Primitives.dll", "System.Reflection.Emit.ILGeneration.dll",
            }
            .Select(f => MetadataReference.CreateFromFile(Path.Combine(frameworkDir, f)))
            .Append(MetadataReference.CreateFromFile(typeof(HarmonyLib.Harmony).Assembly.Location));
        var compilation = CSharpCompilation.Create("AnomalyStub" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True,
            string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + source);
        stream.Position = 0;
        return new AnomalyStubCode(new AssemblyLoadContext(null, true).LoadFromStream(stream));
    }

    public static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}

/// <summary>
/// ANO-4, ANO-5 and ANO-6, the #996 picks 6605f20f, c6c9fa6f, 25558d45 and 64c25c49 (design 4.2). In multiplayer the
/// unnatural corpse is never seen by a camera and stays only while a player faction reserves it, and the psychic
/// ritual's offering is handed over from a snapshot of the invoker's inventory, no more than the required count.
/// </summary>
[TestFixture]
public class AnomalyPicksTest
{
    private const string File = "Patches/Anomaly.cs";

    // ---- ANO-4: the container escape's view rect ----

    private const string ViewStubs = """
        public struct CellRect { public static CellRect Empty; public int x; }
        public static class Multiplayer { public static object Client; }
        """;

    private static object?[] RunViewPrefix(bool client)
    {
        var code = AnomalyStubCode.Methods(ViewStubs, "Impl",
            ClientSource.Method(File, "AnomalyUtility_IsValidUnseenCell", "Prefix"));
        code.Set("Multiplayer", "Client", client ? new object() : null);
        var view = Activator.CreateInstance(code.Type("CellRect"))!;
        code.Type("CellRect").GetField("x")!.SetValue(view, 5);
        var args = new object?[] { view };
        code.Call("Impl", "Prefix", args);
        return [args[0], code.Type("CellRect").GetField("x")!.GetValue(args[0])];
    }

    [Test]
    public void TheCorpseView_IsEmptyInMultiplayer()
    {
        Assert.That(RunViewPrefix(client: true)[1], Is.EqualTo(0), "the view is CellRect.Empty");
    }

    [Test]
    public void TheCorpseView_PassesThroughWithoutAClient()
    {
        Assert.That(RunViewPrefix(client: false)[1], Is.EqualTo(5));
    }

    // ---- ANO-5: the corpse's view check ----

    // Factions: the spectator (a player faction) at 0, colony B at 1, pirates at 2.
    private const string CorpseStubs = """
        public class Faction { public bool IsPlayer; }
        public class FactionManager { public List<Faction> AllFactionsListForReading = new List<Faction>(); }
        public static class Find { public static FactionManager FactionManager = new FactionManager(); }
        public class Thing { }
        public class ReservationManager
        {
            public HashSet<Faction> by = new HashSet<Faction>();
            public bool IsReservedByAnyoneOf(Thing t, Faction f) { return by.Contains(f); }
        }
        public class Map { public ReservationManager reservationManager = new ReservationManager(); }
        public class UnnaturalCorpse : Thing { public bool SpawnedOrAnyParentSpawned; public Map MapHeld = new Map(); }
        public static class Multiplayer { public static object Client; }
        public static class Scene
        {
            public static Faction spectator = new Faction { IsPlayer = true };
            public static Faction colonyB = new Faction { IsPlayer = true };
            public static Faction pirates = new Faction { IsPlayer = false };
            public static UnnaturalCorpse Corpse(bool spawned, Faction reservedBy)
            {
                Find.FactionManager.AllFactionsListForReading = new List<Faction> { spectator, colonyB, pirates };
                var corpse = new UnnaturalCorpse { SpawnedOrAnyParentSpawned = spawned };
                if (reservedBy != null) corpse.MapHeld.reservationManager.by.Add(reservedBy);
                return corpse;
            }
        }
        """;

    // Runs the prefix with __result preset to the given value; returns (prefix result, __result).
    private static (bool runVanilla, bool outsideView) RunCorpsePrefix(bool client, bool spawned, string? reservedBy,
        bool resultBefore = false)
    {
        var code = AnomalyStubCode.Methods(CorpseStubs, "Impl",
            ClientSource.Method(File, "UnnaturalCorpse_IsOutsideView", "Prefix"),
            ClientSource.Method(File, "UnnaturalCorpse_IsOutsideView", "ReservedByAnyPlayer"));
        code.Set("Multiplayer", "Client", client ? new object() : null);
        var faction = reservedBy == null ? null : code.Get<object>("Scene", reservedBy);
        var corpse = code.Call("Scene", "Corpse", spawned, faction);
        var args = new object?[] { corpse, resultBefore };
        var runVanilla = (bool)code.Call("Impl", "Prefix", args)!;
        return (runVanilla, (bool)args[1]!);
    }

    [Test]
    public void TheCorpse_IsSeenOnlyWhileAPlayerFactionReservesIt()
    {
        Assert.That(RunCorpsePrefix(true, spawned: true, "colonyB"), Is.EqualTo((false, false)),
            "reserved by colony B's pawn on a map the spectator ticks: not outside the view");
        Assert.That(RunCorpsePrefix(true, spawned: true, "pirates"), Is.EqualTo((false, true)));
        Assert.That(RunCorpsePrefix(true, spawned: true, null), Is.EqualTo((false, true)));
        Assert.That(RunCorpsePrefix(true, spawned: false, "colonyB"), Is.EqualTo((false, true)));
    }

    [Test]
    public void TheCorpse_PassesThroughWithoutAClient()
    {
        Assert.That(RunCorpsePrefix(false, spawned: true, "colonyB", resultBefore: true), Is.EqualTo((true, true)));
        Assert.That(RunCorpsePrefix(false, spawned: true, "colonyB", resultBefore: false), Is.EqualTo((true, false)));
    }

    [Test]
    public void TheCorpsePatches_ReadNoCameraAndNoCurrentMap()
    {
        var root = ClientSource.Root(File);
        foreach (var name in new[] { "AnomalyUtility_IsValidUnseenCell", "UnnaturalCorpse_IsOutsideView" })
        {
            var found = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == name).ToList();
            Assert.That(found, Has.Count.EqualTo(1), name);
            var code = string.Concat(found[0].DescendantTokens().Select(t => t.Text));
            Assert.That(code, Does.Not.Contain("Find.CurrentMap").And.Not.Contain("CameraDriver")
                .And.Not.Contain("Faction.OfPlayer"), name);
        }
    }

    // ---- ANO-6: the psychic ritual's offering ----

    // A ThingOwner whose enumerator is the list's, so moving a whole stack during a live enumeration throws as in the game.
    private const string OfferingStubs = """
        public class Thing { public int stackCount; public bool allowed; }
        public class ThingOwner : IEnumerable<Thing>
        {
            public List<Thing> list = new List<Thing>();
            public IEnumerator<Thing> GetEnumerator() { return list.GetEnumerator(); }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }
            public int TryTransferToContainer(Thing t, ThingOwner to, int count)
            {
                int n = Math.Min(count, t.stackCount);
                if (n <= 0) return 0;
                if (n == t.stackCount) { list.Remove(t); to.list.Add(t); }
                else { t.stackCount -= n; to.list.Add(new Thing { stackCount = n, allowed = t.allowed }); }
                return n;
            }
        }
        public class Pawn_InventoryTracker
        {
            public ThingOwner innerContainer = new ThingOwner();
            public ThingOwner GetDirectlyHeldThings() { return innerContainer; }
        }
        public class Pawn_CarryTracker { public ThingOwner innerContainer = new ThingOwner(); }
        public class Pawn
        {
            public Pawn_InventoryTracker inventory = new Pawn_InventoryTracker();
            public Pawn_CarryTracker carryTracker = new Pawn_CarryTracker();
        }
        public class ThingFilter { public bool Allows(Thing t) { return t.allowed; } }
        public class IngredientCount
        {
            public ThingFilter filter = new ThingFilter();
            public float count;
            public float GetBaseCount() { return count; }
        }
        public static class Mathf { public static int CeilToInt(float f) { return (int)Math.Ceiling(f); } }
        public class PsychicRitualRoleDef { }
        public class PsychicRitualRoleAssignments
        {
            public List<Pawn> invokers = new List<Pawn>();
            public IEnumerable<Pawn> AssignedPawns(PsychicRitualRoleDef role) { return invokers; }
        }
        public class PsychicRitual { public PsychicRitualRoleAssignments assignments = new PsychicRitualRoleAssignments(); }
        public class PsychicRitualToil_InvokeHorax
        {
            public IngredientCount requiredOffering = new IngredientCount();
            public PsychicRitualRoleDef invokerRole = new PsychicRitualRoleDef();
        }
        public static class Multiplayer { public static object Client; }
        public static class Scene
        {
            public static PsychicRitualToil_InvokeHorax toil = new PsychicRitualToil_InvokeHorax();
            public static PsychicRitual ritual = new PsychicRitual();
            public static Pawn invoker = new Pawn();
            public static void Build(int[] allowedStacks, int others, float required)
            {
                foreach (var n in allowedStacks)
                    invoker.inventory.innerContainer.list.Add(new Thing { stackCount = n, allowed = true });
                if (others > 0) invoker.inventory.innerContainer.list.Add(new Thing { stackCount = others });
                ritual.assignments.invokers.Add(invoker);
                toil.requiredOffering.count = required;
            }
            public static int Carried() { return invoker.carryTracker.innerContainer.list.Sum(t => t.stackCount); }
            public static int InInventory(bool allowed)
            {
                return invoker.inventory.innerContainer.list.Where(t => t.allowed == allowed).Sum(t => t.stackCount);
            }
        }
        """;

    private static (AnomalyStubCode code, bool runVanilla) RunOffering(bool client, int[] allowedStacks, int others, float required)
    {
        var code = AnomalyStubCode.Methods(OfferingStubs, "Impl",
            ClientSource.Method(File, "PsychicRitualToil_InvokeHorax_HoldRequiredOfferings", "Prefix"),
            ClientSource.Method(File, "PsychicRitualToil_InvokeHorax_HoldRequiredOfferings", "HeldOfferingCount"));
        code.Set("Multiplayer", "Client", client ? new object() : null);
        code.Call("Scene", "Build", allowedStacks, others, required);
        var runVanilla = (bool)code.Call("Impl", "Prefix", code.Get<object>("Scene", "toil"), code.Get<object>("Scene", "ritual"))!;
        return (code, runVanilla);
    }

    [Test]
    public void TheOffering_IsHandedOverFromASnapshot_NoMoreThanRequired()
    {
        var (code, runVanilla) = RunOffering(true, [30], others: 5, required: 20);
        Assert.That(runVanilla, Is.False);
        Assert.That(code.Call("Scene", "Carried"), Is.EqualTo(20));
        Assert.That(code.Call("Scene", "InInventory", true), Is.EqualTo(10));
        Assert.That(code.Call("Scene", "InInventory", false), Is.EqualTo(5));

        // A whole stack leaves the inventory: a live enumeration would throw here
        (code, runVanilla) = RunOffering(true, [15, 10], others: 0, required: 20);
        Assert.That(runVanilla, Is.False);
        Assert.That(code.Call("Scene", "Carried"), Is.EqualTo(20));
        Assert.That(code.Call("Scene", "InInventory", true), Is.EqualTo(5));
    }

    [Test]
    public void TheOffering_PassesThroughWithoutAClient()
    {
        var (code, runVanilla) = RunOffering(false, [30], others: 5, required: 20);
        Assert.That(runVanilla, Is.True);
        Assert.That(code.Call("Scene", "Carried"), Is.EqualTo(0));
        Assert.That(code.Call("Scene", "InInventory", true), Is.EqualTo(30));
    }
}
