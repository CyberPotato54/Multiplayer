using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Upstream wave 2, items 12 and 13 (pick plan 2026-11-17). The client cannot be referenced from this project, so the
// behaviour tests compile the client's own method text against small stubs of the game types and run it, and the
// wiring tests read the client source. The rig rows run the patches in the game.
[TestFixture]
public class DeterminismPicksTest
{
    // A compiled stub assembly. Impl holds the client methods under test, the stub classes sit next to it.
    private sealed class Compiled(Assembly assembly)
    {
        public Type Impl => assembly.GetType("Impl")!;
        public Type Stub(string name) => assembly.GetType(name)!;

        public object? Call(string method, params object?[] args) =>
            Impl.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args);

        public T Field<T>(string type, string name) =>
            (T)Stub(type).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        public void Set(string type, string name, object? value) =>
            Stub(type).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, value);
    }

    private static Compiled Compile(string stubs, params MethodDeclarationSyntax[] methods)
    {
        var members = string.Join("\n", methods.Select(m => m.WithAttributeLists(default).ToFullString()));
        var source = "using System;\nusing System.Collections.Generic;\n" + stubs +
                     $"\npublic static class Impl {{\n{members}\n}}\n";

        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location)).ToList();
        var compilation = CSharpCompilation.Create("DeterminismStub" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Disable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True,
            string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + source);
        stream.Position = 0;
        return new Compiled(new AssemblyLoadContext(null, true).LoadFromStream(stream));
    }

    private static string Text(string relativePath) => System.IO.File.ReadAllText(ClientSource.File(relativePath));

    // ---- 9e5f9503: the Rand stack restore ----

    private const string RandStubs = """
        public static class Rand
        {
            public static Stack<ulong> stateStack = new Stack<ulong>();
            public static void PopState() { stateStack.Pop(); }
        }
        public static class Log
        {
            public static List<string> errors = new List<string>();
            public static void ErrorOnce(string text, int key) { errors.Add(text); }
        }
        """;

    private static Compiled RandStack() => Compile(RandStubs,
        ClientSource.Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "RestoreRandStack"));

    [Test]
    public void RestoreRandStack_UnwindsLeftoverPushesToTheDepthAndLogsOnce()
    {
        var code = RandStack();
        var stack = code.Field<Stack<ulong>>("Rand", "stateStack");
        // The context's own entry (depth 1 plus the one it pushed) and two pushes an exception left behind
        for (ulong i = 0; i < 4; i++) stack.Push(i);

        code.Call("RestoreRandStack", 2, "the context");

        Assert.That(stack, Has.Count.EqualTo(2));
        Assert.That(stack.Peek(), Is.EqualTo(1UL), "pops from the top, so the context's own entries stay");
        var errors = code.Field<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("the context").And.Contain("stack depth 4").And.Contain("expected 2"));
    }

    [Test]
    public void RestoreRandStack_WhenTheStackIsAtTheDepth_ChangesNothingAndLogsNothing()
    {
        var code = RandStack();
        var stack = code.Field<Stack<ulong>>("Rand", "stateStack");
        stack.Push(7);
        stack.Push(8);

        code.Call("RestoreRandStack", 2, "the context");

        Assert.That(stack, Has.Count.EqualTo(2));
        Assert.That(code.Field<List<string>>("Log", "errors"), Is.Empty);
    }

    [TestCase("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "Tick")]
    [TestCase("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "ExecuteCmd")]
    [TestCase("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "Tick")]
    [TestCase("AsyncTime/AsyncWorldTimeComp.cs", "AsyncWorldTimeComp", "ExecuteCmd")]
    public void TickAndExecuteCmd_RememberTheDepthAndRestoreItBeforeThePostContext(string file, string type, string name)
    {
        var text = ClientSource.Method(file, type, name).ToFullString();

        var depth = text.IndexOf("int randDepth = Rand.stateStack.Count;", StringComparison.Ordinal);
        var pre = text.IndexOf("PreContext();", StringComparison.Ordinal);
        var restore = text.IndexOf("RestoreRandStack(randDepth + 1, this);", StringComparison.Ordinal);
        var post = text.LastIndexOf("PostContext();", StringComparison.Ordinal);
        Assert.That(depth, Is.GreaterThanOrEqualTo(0), "the depth is remembered");
        Assert.That(depth, Is.LessThan(pre), "before PreContext pushes the context's own state");
        Assert.That(restore, Is.GreaterThan(pre).And.LessThan(post), "unwound before PostContext saves the state");
    }

    [Test]
    public void SeedPatches_PopInFinalizersSoAThrowingMethodLeavesNoPush()
    {
        foreach (var type in new[] { "SeedGameLoad", "SeedMapLoad", "SeedMapFinalizeLoading", "SeedCaravanEnter", "SeedGrammar", "SeedPawnGraphics" })
        {
            var root = ClientSource.Root("Patches/Seeds.cs");
            var declaration = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == type);
            var names = declaration.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text).ToList();
            Assert.That(names, Does.Contain("Finalizer"), type);
            Assert.That(names, Does.Not.Contain("Postfix"), type);
        }
    }

    // ---- de54848d: the watched field is restored when the watched method throws ----

    private const string WatchStubs = """
        public class FieldData { public string name; public bool failOnHandle; public object handler = "handler"; }
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        """;

    // The methods under test name watchedStack and HandleWatchedField unqualified, so they sit in a class which holds both.
    private static Compiled WatchInClass()
    {
        var method = (string name) => ClientSource.Method("Syncing/SyncFieldUtil.cs", "SyncFieldUtil", name);
        var members = string.Join("\n", new[] { "FieldWatchPatchPrefix", "FieldWatchPatchFinalizer", "WatchScope", "PopWatchScope" }
            .Select(n => method(n).WithAttributeLists(default).ToFullString()));
        return Compile(WatchStubs + $$"""
            public static class SyncFieldUtil
            {
                public static Stack<FieldData> watchedStack = new Stack<FieldData>();
                public static List<string> restored = new List<string>();
                static void HandleWatchedField(FieldData data)
                {
                    restored.Add(data.name);
                    if (data.failOnHandle) throw new InvalidOperationException("handling " + data.name);
                }
                {{members}}
            }
            """);
    }

    private static void Push(Compiled code, string name, bool failOnHandle = false)
    {
        var data = Activator.CreateInstance(code.Stub("FieldData"))!;
        code.Stub("FieldData").GetField("name")!.SetValue(data, name);
        code.Stub("FieldData").GetField("failOnHandle")!.SetValue(data, failOnHandle);
        var stack = code.Field<object>("SyncFieldUtil", "watchedStack");
        stack.GetType().GetMethod("Push")!.Invoke(stack, [data]);
    }

    private static List<string> Restored(Compiled code) => code.Field<List<string>>("SyncFieldUtil", "restored");

    private static int StackCount(Compiled code) =>
        (int)code.Field<object>("SyncFieldUtil", "watchedStack").GetType().GetProperty("Count")!
            .GetValue(code.Field<object>("SyncFieldUtil", "watchedStack"))!;

    private static object? Call(Compiled code, string method, params object?[] args) =>
        code.Stub("SyncFieldUtil").GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, args);

    [Test]
    public void WatchedFieldIsRestored_WhenTheWatchedMethodThrows()
    {
        var code = WatchInClass();

        // The Harmony prefix opens the scope, the method watches a field and throws, the finalizer still runs
        var state = new object?[] { null };
        Call(code, "FieldWatchPatchPrefix", state);
        Assert.That(state[0], Is.EqualTo(true));
        Push(code, "Bill.paused");
        try
        {
            throw new InvalidOperationException("the watched UI method threw");
        }
        catch (InvalidOperationException)
        {
            // Harmony runs the finalizer on the way out of the patched method
            Call(code, "FieldWatchPatchFinalizer", true);
        }

        Assert.That(Restored(code), Is.EqualTo(new[] { "Bill.paused" }));
        Assert.That(StackCount(code), Is.EqualTo(0), "the watch stack is balanced");
    }

    [Test]
    public void WatchScope_RestoresTheFieldAndKeepsTheStackBalanced_WhenTheActionThrows()
    {
        var code = WatchInClass();
        var action = (Action)(() => throw new InvalidOperationException("menu action threw"));
        var scope = (Action)Call(code, "WatchScope", (Action)(() => Push(code, "Bill.repeatCount")), action)!;

        Assert.That(scope, NUnit.Framework.Throws.InvalidOperationException.With.Message.EqualTo("menu action threw"));

        Assert.That(Restored(code), Is.EqualTo(new[] { "Bill.repeatCount" }));
        Assert.That(StackCount(code), Is.EqualTo(0));
    }

    [Test]
    public void PopWatchScope_PopsTheWholeScopeEvenIfHandlingOneEntryThrows()
    {
        var code = WatchInClass();
        var state = new object?[] { null };
        Call(code, "FieldWatchPatchPrefix", state);
        Push(code, "first");
        Push(code, "second", failOnHandle: true);
        Push(code, "third");

        Call(code, "FieldWatchPatchFinalizer", true);

        Assert.That(Restored(code), Is.EqualTo(new[] { "third", "second", "first" }));
        Assert.That(StackCount(code), Is.EqualTo(0));
        Assert.That(code.Field<List<string>>("Log", "errors"), Has.Count.EqualTo(1));
    }

    [Test]
    public void FieldWatchPatches_UseAFinalizerAndNotAPostfix()
    {
        var method = ClientSource.Method("Syncing/SyncFieldUtil.cs", "SyncFieldUtil", "ApplyWatchFieldPatches");
        var patch = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString().EndsWith("PatchMeasure"));
        var named = patch.ArgumentList.Arguments.Where(a => a.NameColon != null).Select(a => a.NameColon!.Name.ToString()).ToList();

        Assert.That(named, Does.Contain("finalizer"));
        Assert.That(named, Does.Not.Contain("postfix"));
        Assert.That(method.ToFullString(), Does.Contain("FieldWatchPatchFinalizer").And.Not.Contain("nameof(FieldWatchPostfix)"));
    }

    [Test]
    public void FloatMenuAndDropdownWatchWrappers_UseTheScopeThatClosesInAFinally()
    {
        var text = Text("Syncing/Game/SyncFields.cs");
        Assert.That(text, Does.Contain("SyncFieldUtil.WatchScope(watchAction, entry.option.action)"));
        Assert.That(text, Does.Contain("SyncFieldUtil.WatchScope(watchAction, entry.action)"));
        Assert.That(text, Does.Not.Contain("SyncFieldUtil.FieldWatchPostfix"));

        var scope = ClientSource.Method("Syncing/SyncFieldUtil.cs", "SyncFieldUtil", "WatchScope");
        Assert.That(scope.DescendantNodes().OfType<TryStatementSyntax>().Single().Finally, Is.Not.Null);
    }

    // ---- 34b4e085: MpFinalizer, and the dontSync reset ----

    private static Compiled DontSync() => Compile("""
        public static class Multiplayer { public static bool dontSync; }
        """,
        ClientSource.Method("Syncing/Game/SyncMethods.cs", "SyncMethods", "StorageSettingsClipboardCopy_Prefix"),
        ClientSource.Method("Syncing/Game/SyncMethods.cs", "SyncMethods", "StorageSettingsClipboardCopy_Finalizer"));

    [TestCase(false)]
    [TestCase(true)]
    public void StorageSettingsClipboardCopyFinalizer_ResetsDontSyncToTheOuterValue_EvenWhenCopyThrew(bool outer)
    {
        var code = DontSync();
        code.Set("Multiplayer", "dontSync", outer);

        var state = new object?[] { null };
        code.Call("StorageSettingsClipboardCopy_Prefix", state);
        Assert.That(code.Field<bool>("Multiplayer", "dontSync"), Is.True, "Copy runs local-only");
        // Copy throws here, so no postfix would run. The finalizer does.
        code.Call("StorageSettingsClipboardCopy_Finalizer", state[0]);

        Assert.That(code.Field<bool>("Multiplayer", "dontSync"), Is.EqualTo(outer));
    }

    [Test]
    public void StorageSettingsClipboardCopy_IsPatchedWithAFinalizerAndNoPostfix()
    {
        var root = ClientSource.Root("Syncing/Game/SyncMethods.cs");
        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.AttributeLists.SelectMany(l => l.Attributes)
                .Any(a => a.ToString().Contains("StorageSettingsClipboard")))
            .ToDictionary(m => m.Identifier.Text, m => m.AttributeLists.SelectMany(l => l.Attributes).First().Name.ToString());

        Assert.That(methods["StorageSettingsClipboardCopy_Prefix"], Is.EqualTo("MpPrefix"));
        Assert.That(methods["StorageSettingsClipboardCopy_Finalizer"], Is.EqualTo("MpFinalizer"));
        Assert.That(methods.Values, Does.Not.Contain("MpPostfix"));
    }

    [Test]
    public void MpPatchAttributes_HandOnAFinalizerToHarmony()
    {
        var root = ClientSource.Root("Util/MpPatch.cs");
        var finalizer = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "MpFinalizer");
        Assert.That(finalizer.BaseList!.Types.Single().ToString(), Is.EqualTo("MpPatch"));
        Assert.That(finalizer.Members.OfType<ConstructorDeclarationSyntax>().Count(), Is.EqualTo(5));

        var text = Text("Util/MpPatch.cs");
        Assert.That(text, Does.Contain("(attr is MpFinalizer) ? patch : null"));
    }

    [Test]
    public void GrowthMomentLetter_PopsItsSeededStateInAFinalizerOnlyIfItPushed()
    {
        var code = Compile("""
            public static class Rand
            {
                public static Stack<ulong> stateStack = new Stack<ulong>();
                public static void PushState(int seed) { stateStack.Push((ulong)seed); }
                public static void PopState() { stateStack.Pop(); }
            }
            public static class Gen { public static int HashCombineInt(int a, int b) { return a ^ b; } }
            public class ChoiceLetter_GrowthMoment { public Pawn pawn = new Pawn(); public int arrivalTick = 5; }
            public class Pawn { public int thingIDNumber = 3; }
            """,
            ClientSource.Method("Syncing/Game/SyncDelegates.cs", "SyncDelegates", "PreLetterChoices"),
            ClientSource.Method("Syncing/Game/SyncDelegates.cs", "SyncDelegates", "PostLetterChoices"));
        var stack = code.Field<Stack<ulong>>("Rand", "stateStack");

        var state = new object?[] { Activator.CreateInstance(code.Stub("ChoiceLetter_GrowthMoment")), null };
        code.Call("PreLetterChoices", state);
        Assert.That(stack, Has.Count.EqualTo(1));
        code.Call("PostLetterChoices", state[1]);
        Assert.That(stack, Is.Empty);

        code.Call("PostLetterChoices", false);
        Assert.That(stack, Is.Empty, "a finalizer after a prefix that never pushed leaves the stack alone");
    }

    // ---- the other picks ----

    [Test]
    public void FastTileFinderPatch_CoversClosestAndAlwaysRecomputesInTheSimulation()
    {
        var text = Text("Patches/Determinism.cs");
        Assert.That(text, Does.Contain("yield return AccessTools.Method(typeof(FastTileFinder), nameof(FastTileFinder.Closest));"));
        Assert.That(text, Does.Contain("if (Multiplayer.Client != null && !Multiplayer.InInterface)"));
        Assert.That(text, Does.Contain("__instance.tileChangedSinceQuery = true;"));
    }

    [Test]
    public void IssuerOnlyCode_RunsInsideALocalOnlyScope()
    {
        var sites = new[]
        {
            "AsyncTime/AsyncTimeComp.cs", "Factions/FactionCreator.cs", "Persistent/CaravanFormingPatches.cs",
            "Persistent/GrowthMomentSession.cs", "Persistent/PsychicRitualSession.cs", "Persistent/RitualPatches.cs",
            "Persistent/TransporterLoadingPatches.cs", "Patches/AnomalyMonolith.cs",
        };

        foreach (var site in sites)
            Assert.That(ClientSource.Root(site).DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == "LocalOnlyScope.Enter"), Is.True, site);

        var scope = ClientSource.Root("Patches/Seeds.cs").DescendantNodes().OfType<StructDeclarationSyntax>()
            .Single(s => s.Identifier.Text == "LocalOnlyScope");
        var enter = scope.Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Enter").ToString();
        Assert.That(enter, Does.Contain("Rand.PushState()").And.Contain("DeferredStackTracing.ignoreTraces++")
            .And.Contain("useLocalIdsOverride = true"));
        var dispose = scope.Members.OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Dispose").ToString();
        Assert.That(dispose, Does.Contain("Rand.PopState()").And.Contain("ignoreTraces--").And.Contain("useLocalIdsOverride = prevLocalIds"));
    }

    [Test]
    public void SoundAndMusicEntryPoints_AreSeededOnTheMainThreadOnly()
    {
        var seeds = ClientSource.Method("Patches/Seeds.cs", "RandPatches", "PrefixMainThread").ToString();
        Assert.That(seeds, Does.Contain("if (!UnityData.IsInMainThread) return;"));

        var text = Text("MultiplayerStatic.cs");
        Assert.That(text, Does.Contain("TryPatch(m, randPatchPrefixMainThread, finalizer: randPatchFinalizer)"));
        foreach (var target in new[] { "PlayOneShot", "TrySpawnSustainer", "AggregateOrSpawnSustainerFor", "ForcePlaySong", "StartNewSong" })
            Assert.That(text, Does.Contain(target));
    }
}
