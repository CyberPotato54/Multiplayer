using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// PD1: the real <c>PersistentDialog&lt;T&gt;</c> code of PersistentDialogs.cs (the dialog, its node, option and FieldSave
/// classes, cut out of the client file and compiled here) is driven through the game's three Scribe passes in the game's
/// order: LoadingVars, ResolvingCrossRefs (every exposable in registration order, parents before their children), then
/// PostLoadInit (a set in registration order, children before their parent). The game's Scribe is a stand-in
/// (<c>Verse.Scribe</c> below): a node tree instead of XML, the same three passes, the same registration points as
/// <c>ScribeExtractor.SaveableFromNode</c> and the same per exposable error catch as <c>CrossRefHandler</c> and
/// <c>PostLoadIniter</c>. Only the real game can show that its own Scribe behaves as this stand-in does (rig row R-MONO-DLG).
/// </summary>
[TestFixture]
public class PersistentDialogLoadTest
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

        namespace RimWorld { }
        namespace HarmonyLib { }

        namespace Multiplayer.API
        {
            [AttributeUsage(AttributeTargets.Method)]
            public class SyncMethodAttribute : Attribute { }
        }

        namespace Multiplayer.Common
        {
            public static class Extensions
            {
                public static object GetDefaultValue(this Type t) => t.IsValueType ? Activator.CreateInstance(t) : null;
            }
        }

        namespace Multiplayer.Client
        {
            public static class MpReflection
            {
                // Only this assembly: other fixtures compile their own Probe types with the same names
                public static Type GetTypeByName(string name) =>
                    typeof(MpReflection).Assembly.GetType(name) ?? Type.GetType(name);

                public static void SetPropertyOrField(this object obj, string member, object value) =>
                    obj.GetType().GetField(member, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(obj, value);
            }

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

                public static MapComp MpComp(this Verse.Map map) => map.comp;

                public static IEnumerable<Verse.DiaNode> TraverseNodes(this Verse.DiaNode root, HashSet<Verse.DiaNode> processed = null)
                {
                    if (processed == null)
                        processed = new HashSet<Verse.DiaNode>();

                    if (!processed.Add(root)) yield break;

                    yield return root;

                    foreach (var opt in root.options)
                        if (opt.link != null)
                            foreach (var node in TraverseNodes(opt.link, processed))
                                yield return node;
                }
            }

            public class MapComp { public List<PersistentDialog> mapDialogs = new List<PersistentDialog>(); }

            // The sitter's guard of a dialog click (D7): nobody sits in these fixtures
            public static class SitterDialogOptions { public static bool Refuses(Verse.DiaOption option) => false; }

            // The allow list of the real DelegateSerialization (the root declaring type of the method decides): here, the probe's types.
            // A null method throws a null reference exception, as the real one does
            public static class DelegateSerialization
            {
                public static MethodInfo CheckMethodAllowed(MethodInfo method)
                {
                    var type = method.DeclaringType;
                    while (type.DeclaringType != null) type = type.DeclaringType;
                    if (type.Namespace == "Probe") return method;
                    throw new Exception("Delegate deserialization: method not allowed " + method);
                }
            }
        }

        namespace Multiplayer.Client.Saving
        {
            public static class Scribe_Custom
            {
                public static void LookValue<T>(T t, string label, bool force = false) => Verse.Scribe_Values.Look(ref t, label, forceSave: force);
            }
        }

        namespace Verse
        {
            public class StaticConstructorOnStartupAttribute : Attribute { }

            public enum LoadSaveMode { Inactive, Saving, LoadingVars, ResolvingCrossRefs, PostLoadInit }
            public enum LookMode { Undefined, Value, Deep, Reference, Def, Collection }
            public interface IExposable { void ExposeData(); }
            public interface ILoadReferenceable { string GetUniqueLoadID(); }

            public class Def { public string defName; public static Dictionary<string, Def> registry = new Dictionary<string, Def>(); }
            public class SoundDef : Def { }
            public static class SoundDefOf { public static SoundDef RadioComms_Ambience = new SoundDef { defName = "RadioComms_Ambience" }; }

            public static class ParseHelper
            {
                public static bool HandlesType(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string);
            }

            public class Thing : ILoadReferenceable
            {
                public int id;
                public bool Spawned = true;
                public virtual string GetUniqueLoadID() => "Thing_" + id;
            }

            public class ThingWithComps : Thing { public List<ThingComp> AllComps = new List<ThingComp>(); }
            public abstract class ThingComp { public ThingWithComps parent; }

            public class Map { public Multiplayer.Client.MapComp comp = new Multiplayer.Client.MapComp(); }

            public class UniqueIDsManager { public int next = 1000; public int GetNextThingID() => next++; }
            public static class Find
            {
                public static List<Map> Maps = new List<Map>();
                public static UniqueIDsManager UniqueIDsManager = new UniqueIDsManager();
            }

            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static List<string> warnings = new List<string>();
                public static void Error(string text) => errors.Add(text);
                public static void Warning(string text) => warnings.Add(text);
            }

            public static class GenCollection
            {
                public static V TryGetValue<K, V>(this Dictionary<K, V> dict, K key) => dict.TryGetValue(key, out var v) ? v : default;
            }

            public static class GenTypes
            {
                public static Type GetTypeInAnyAssembly(string name) =>
                    typeof(Multiplayer.Client.MpReflection).Assembly.GetType(name) ?? Type.GetType(name);
                public static Type GetTypeWithGenericDefinition(this Type type, Type definition)
                {
                    for (; type != null; type = type.BaseType)
                        if (type.IsGenericType && type.GetGenericTypeDefinition() == definition) return type;
                    return null;
                }
            }

            public class DiaNode
            {
                public string text;
                public List<DiaOption> options = new List<DiaOption>();
                public DiaNode(string text) { this.text = text; }
            }

            public class DiaOption
            {
                public string text;
                public bool resolveTree;
                public DiaNode link;
                public Action action;
                public Func<DiaNode> linkLateBind;
                public bool disabled;
                public string disabledReason;
                public SoundDef clickSound;
                public Dialog_NodeTree dialog;
                public void Activate() { action?.Invoke(); }
            }

            public class Window { }

            public class Dialog_NodeTree : Window
            {
                public DiaNode curNode;
                public string title;
                public bool doCloseX;
                public bool closeOnCancel;
                public SoundDef soundAmbient;

                public Dialog_NodeTree(DiaNode nodeRoot, bool delayInteractivity = false, bool radioMode = false, string title = null)
                {
                    curNode = nodeRoot;
                    this.title = title;
                    if (radioMode) soundAmbient = SoundDefOf.RadioComms_Ambience;
                }
            }

            // ---- the Scribe stand-in ----

            public class Node
            {
                public List<KeyValuePair<string, object>> items = new List<KeyValuePair<string, object>>();
                public void Set(string key, object value) => items.Add(new KeyValuePair<string, object>(key, value));
                public bool TryGet(string key, out object value)
                {
                    foreach (var kv in items) if (kv.Key == key) { value = kv.Value; return true; }
                    value = null;
                    return false;
                }
                public void Replace(string key, object value)
                {
                    for (var i = 0; i < items.Count; i++)
                        if (items[i].Key == key) { items[i] = new KeyValuePair<string, object>(key, value); return; }
                    throw new Exception("no node " + key);
                }

                public string Dump(string indent = "")
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var kv in items)
                    {
                        if (kv.Value is Node n) sb.Append(indent + kv.Key + ":\n" + n.Dump(indent + "  "));
                        else if (kv.Value is ListNode l)
                        {
                            sb.Append(indent + kv.Key + "[]:\n");
                            foreach (var item in l.items) sb.Append(indent + "  -\n" + item.Dump(indent + "    "));
                        }
                        else if (kv.Value is Dictionary<string, int> d)
                            sb.Append(indent + kv.Key + "={" + string.Join(",", d.Select(p => p.Key + ":" + p.Value)) + "}\n");
                        else sb.Append(indent + kv.Key + "=" + kv.Value + "\n");
                    }
                    return sb.ToString();
                }
            }

            public class ListNode { public List<Node> items = new List<Node>(); }

            public static class Scribe
            {
                public static LoadSaveMode mode;
                public static Node cur;
                public static IExposable curParent;
                public static List<IExposable> crossRefs = new List<IExposable>();
                public static HashSet<IExposable> postLoad = new HashSet<IExposable>();
                public static Dictionary<(object, string), string> refIds = new Dictionary<(object, string), string>();
                public static Dictionary<string, object> directory = new Dictionary<string, object>();

                public static void Write(IExposable exposable, Node child)
                {
                    var previous = cur;
                    cur = child;
                    try { exposable.ExposeData(); } finally { cur = previous; }
                }

                // ScribeExtractor.SaveableFromNode: registered for the cross reference pass before ExposeData and for the
                // post load pass after it
                public static object Create(Type type, Node node, object[] ctorArgs)
                {
                    try
                    {
                        var exposable = (IExposable)Activator.CreateInstance(type, ctorArgs);
                        crossRefs.Add(exposable);
                        var previousNode = cur;
                        var previousParent = curParent;
                        cur = node;
                        curParent = exposable;
                        try { exposable.ExposeData(); } finally { cur = previousNode; curParent = previousParent; }
                        postLoad.Add(exposable);
                        return exposable;
                    }
                    catch (Exception e)
                    {
                        Log.Error("SaveableFromNode exception: " + e);
                        return null;
                    }
                }
            }

            public static class Scribe_Values
            {
                public static void Look<T>(ref T value, string label, T defaultValue = default, bool forceSave = false)
                {
                    if (Scribe.mode == LoadSaveMode.Saving)
                    {
                        if (forceSave || !EqualityComparer<T>.Default.Equals(value, defaultValue)) Scribe.cur.Set(label, value);
                    }
                    else if (Scribe.mode == LoadSaveMode.LoadingVars)
                        value = Scribe.cur.TryGet(label, out var o) ? (T)o : defaultValue;
                }
            }

            public static class Scribe_Defs
            {
                public static void Look<T>(ref T value, string label) where T : Def
                {
                    if (Scribe.mode == LoadSaveMode.Saving) Scribe.cur.Set(label, value == null ? "null" : value.defName);
                    else if (Scribe.mode == LoadSaveMode.LoadingVars)
                        value = Scribe.cur.TryGet(label, out var o) && o is string name && Def.registry.TryGetValue(name, out var d) ? (T)d : null;
                }
            }

            public static class Scribe_References
            {
                public static void Look<T>(ref T refee, string label, bool saveDestroyedThings = false) where T : ILoadReferenceable
                {
                    if (Scribe.mode == LoadSaveMode.Saving)
                        Scribe.cur.Set(label, refee == null ? "null" : refee.GetUniqueLoadID());
                    else if (Scribe.mode == LoadSaveMode.LoadingVars)
                        Scribe.refIds[(Scribe.curParent, label)] = Scribe.cur.TryGet(label, out var o) ? (string)o : null;
                    else if (Scribe.mode == LoadSaveMode.ResolvingCrossRefs)
                    {
                        var id = Scribe.refIds[(Scribe.curParent, label)];
                        refee = id != null && Scribe.directory.TryGetValue(id, out var found) ? (T)found : default;
                    }
                }
            }

            public static class Scribe_Deep
            {
                public static void Look<T>(ref T target, string label, params object[] ctorArgs) where T : IExposable
                {
                    if (Scribe.mode == LoadSaveMode.Saving)
                    {
                        var child = new Node();
                        Scribe.Write(target, child);
                        Scribe.cur.Set(label, child);
                    }
                    else if (Scribe.mode == LoadSaveMode.LoadingVars)
                        target = Scribe.cur.TryGet(label, out var o) && o is Node n ? (T)Scribe.Create(typeof(T), n, ctorArgs) : default;
                }
            }

            public static class Scribe_Collections
            {
                public static void Look<T>(ref List<T> list, string label, LookMode lookMode = LookMode.Undefined, params object[] ctorArgs)
                {
                    if (Scribe.mode == LoadSaveMode.Saving)
                    {
                        var node = new ListNode();
                        foreach (var item in list)
                        {
                            var child = new Node();
                            Scribe.Write((IExposable)item, child);
                            node.items.Add(child);
                        }
                        Scribe.cur.Set(label, node);
                    }
                    else if (Scribe.mode == LoadSaveMode.LoadingVars)
                    {
                        list = new List<T>();
                        if (Scribe.cur.TryGet(label, out var o) && o is ListNode node)
                            foreach (var child in node.items) list.Add((T)Scribe.Create(typeof(T), child, ctorArgs));
                    }
                }

                public static void Look<K, V>(ref Dictionary<K, V> dict, string label, LookMode keyLookMode = LookMode.Undefined,
                    LookMode valueLookMode = LookMode.Undefined)
                {
                    if (Scribe.mode == LoadSaveMode.Saving) Scribe.cur.Set(label, new Dictionary<K, V>(dict));
                    else if (Scribe.mode == LoadSaveMode.LoadingVars)
                        dict = Scribe.cur.TryGet(label, out var o) ? new Dictionary<K, V>((Dictionary<K, V>)o) : null;
                }
            }
        }

        // ---- the game's objects the dialogs point at ----

        namespace Probe
        {
            using Verse;
            using Multiplayer.Client;

            public class Effecter { }

            public class Monolith : ThingWithComps
            {
                public Effecter fx = new Effecter();
                public List<int> numbers = new List<int>();
                public List<string> calls = new List<string>();

                public void ViewQuestMethod() => calls.Add("view");
                public Action ViewQuest() => ViewQuestMethod;
                public Action Lambda() => () => calls.Add("lambda");
                public Action Investigate(Thing pawn, int n, string s, Def d) => () => calls.Add("investigate " + pawn.GetUniqueLoadID() + " " + n + " " + s + " " + d.defName);
            }

            public class Pylon : ThingWithComps { }

            // A dialog that needs no thing: a display class with one value
            public class Plain
            {
                public static List<string> Calls = new List<string>();
                public Action Make(int n) => () => Calls.Add("plain " + n);
            }

            public class NodeComp : ThingComp
            {
                public Effecter fx = new Effecter();
                public List<string> calls = new List<string>();
                private void DisruptNode() => calls.Add("disrupt");
                public Action Disrupt() => DisruptNode;
                public Action Embrace() => () => calls.Add("embrace");
            }

            public class World
            {
                public Monolith monolith;
                public Pylon pylon;
                public NodeComp comp;
                public Thing pawn = new Thing { id = 3 };
                public Dictionary<string, object> directory = new Dictionary<string, object>();
            }

            public class Session
            {
                public List<PersistentDialog_NodeTree> dialogs = new List<PersistentDialog_NodeTree>();

                public void Resolve()
                {
                    Scribe.mode = LoadSaveMode.ResolvingCrossRefs;
                    foreach (var exposable in Scribe.crossRefs)
                    {
                        try { Scribe.curParent = exposable; exposable.ExposeData(); }
                        catch (Exception e) { Log.Error("Could not resolve cross refs: " + e); }
                    }
                    Scribe.curParent = null;
                }

                public void PostLoad()
                {
                    Scribe.mode = LoadSaveMode.PostLoadInit;
                    foreach (var exposable in Scribe.postLoad)
                    {
                        try { Scribe.curParent = exposable; exposable.ExposeData(); }
                        catch (Exception e) { Log.Error("Could not do PostLoadInit on " + exposable + ": " + e); }
                    }
                    Scribe.postLoad.Clear();
                    Scribe.curParent = null;
                    Scribe.mode = LoadSaveMode.Inactive;
                }

                // The value of each FieldSave of a dialog: its type name, or null while it is empty
                public string FieldValues(int dialog)
                {
                    var list = (System.Collections.IEnumerable)typeof(PersistentDialog<Dialog_NodeTree>).GetField("fieldValues",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(dialogs[dialog]);
                    var values = new List<string>();
                    foreach (var item in list)
                    {
                        var value = item.GetType().GetField("value").GetValue(item);
                        values.Add(value == null ? "null" : value.GetType().Name);
                    }
                    return string.Join(",", values);
                }

                public Action ActionOf(int dialog, int option) => dialogs[dialog].dialog.curNode.options[option].action;
            }

            public static class Rig
            {
                public static Map map = new Map();

                public static void Reset()
                {
                    Log.errors.Clear();
                    Log.warnings.Clear();
                    Scribe.mode = LoadSaveMode.Inactive;
                    Scribe.cur = null;
                    Scribe.curParent = null;
                    Scribe.crossRefs = new List<IExposable>();
                    Scribe.postLoad = new HashSet<IExposable>();
                    Scribe.refIds = new Dictionary<(object, string), string>();
                    Def.registry = new Dictionary<string, Def> { ["Click"] = new SoundDef { defName = "Click" } };
                    Plain.Calls.Clear();
                    Find.UniqueIDsManager = new UniqueIDsManager();
                }

                // A world with the monolith (thing 1), a pylon with a node comp (thing 2) and a pawn (thing 3)
                public static World NewWorld(bool monolith = true, bool pylon = true, bool comp = true)
                {
                    var w = new World();
                    if (monolith) { w.monolith = new Monolith { id = 1 }; w.directory["Thing_1"] = w.monolith; }
                    if (pylon)
                    {
                        w.pylon = new Pylon { id = 2 };
                        if (comp) { w.comp = new NodeComp { parent = w.pylon }; w.pylon.AllComps.Add(w.comp); }
                        w.directory["Thing_2"] = w.pylon;
                    }
                    w.directory["Thing_3"] = w.pawn;
                    return w;
                }

                public static DiaOption Option(string text, Action action, bool resolveTree = true) =>
                    new DiaOption { text = text, action = action, resolveTree = resolveTree };

                // kind: reference (two delegates on the monolith), reference1, comp (two delegates on the comp), comp1,
                // closure (a display class with a value, a string, a thing, a def and the monolith), missingMethod
                public static PersistentDialog_NodeTree NewDialog(World w, string kind)
                {
                    var root = new DiaNode("Hello");
                    switch (kind)
                    {
                        case "reference":
                            root.options.Add(Option("View", w.monolith.ViewQuest()));
                            root.options.Add(Option("Lambda", w.monolith.Lambda()));
                            break;
                        case "reference1":
                            root.options.Add(Option("View", w.monolith.ViewQuest()));
                            break;
                        case "comp":
                            root.options.Add(Option("Disrupt", w.comp.Disrupt()));
                            root.options.Add(Option("Embrace", w.comp.Embrace()));
                            break;
                        case "plain":
                            root.options.Add(Option("Plain", new Plain().Make(5)));
                            break;
                        case "comp1":
                            root.options.Add(Option("Disrupt", w.comp.Disrupt()));
                            break;
                        case "closure":
                            var d = new SoundDef { defName = "Click" };
                            root.options.Add(new DiaOption
                            {
                                text = "Investigate",
                                action = w.monolith.Investigate(w.pawn, 7, "x", d),
                                clickSound = d,
                                disabled = true,
                                disabledReason = "No"
                            });
                            root.options.Add(Option("Close", null));
                            break;
                        default: throw new Exception(kind);
                    }
                    return new PersistentDialog_NodeTree(map, new Dialog_NodeTree(root, false, false, "Title"));
                }

                public static Node Save(PersistentDialog_NodeTree dialog)
                {
                    Scribe.mode = LoadSaveMode.Saving;
                    var root = new Node();
                    Scribe.cur = root;
                    dialog.ExposeData();
                    Scribe.mode = LoadSaveMode.Inactive;
                    return root;
                }

                public static string Dump(Node tree) => tree.Dump();

                // The dialog's own saved id and the FieldSave nodes
                public static Node Field(Node tree, int index) => ((ListNode)Get(tree, "fieldValues")).items[index];

                private static object Get(Node node, string key) { node.TryGet(key, out var v); return v; }

                public static void Tamper(Node tree, int field, string key, object value) => Field(tree, field).Replace(key, value);

                public static string FieldKeys(Node tree, int index) => string.Join(",", Field(tree, index).items.Select(i => i.Key + "=" + i.Value));

                // LoadingVars of the dialogs, in order; the passes after it are the session's
                public static Session Load(World w, object[] trees)
                {
                    Scribe.directory = w.directory;
                    Scribe.mode = LoadSaveMode.LoadingVars;
                    var session = new Session();
                    foreach (Node tree in trees)
                        session.dialogs.Add((PersistentDialog_NodeTree)Scribe.Create(typeof(PersistentDialog_NodeTree), tree, new object[] { map }));
                    return session;
                }

                public static string Errors() => string.Join("\n---\n", Log.errors);
                public static int ErrorCount() => Log.errors.Count;
            }
        }
        """;

    private Assembly asm = null!;

    private static string DialogCode(string dialogsFileText) =>
        "using System; using System.Collections.Generic; using System.Linq; using System.Reflection; using HarmonyLib;" +
        " using Multiplayer.API; using Multiplayer.Client.Saving; using Multiplayer.Common; using RimWorld; using Verse;" +
        " namespace Multiplayer.Client { " + CutFrom(dialogsFileText, "PersistentDialog_NodeTree", false) +
        CutFrom(dialogsFileText, "PersistentDialog", false) + CutFrom(dialogsFileText, "PersistentDialog", true) + " }";

    private static string CutFrom(string fileText, string name, bool generic) =>
        Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(fileText).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name && (c.TypeParameterList != null) == generic)
            .WithoutLeadingTrivia().ToFullString();

    /// <summary>Compiles the dialog classes of the given file text (the current file, or an older one for a golden run).</summary>
    internal static Assembly CompileDialogs(string assemblyName, string dialogsFileText, bool withTargets) =>
        ClientCompile.CompileText(assemblyName,
            withTargets
                ? [DialogCode(dialogsFileText), File.ReadAllText(ClientSource.File(Targets))]
                : [DialogCode(dialogsFileText)],
            StandIns);

    [OneTimeSetUp]
    public void Compile() => asm = CompileDialogs("PersistentDialogLoadUnderTest", File.ReadAllText(ClientSource.File(Dialogs)), true);

    private object? Rig(string method, params object?[] args) => asm.GetType("Probe.Rig")!.GetMethod(method)!.Invoke(null, args);

    private object NewWorld(bool monolith = true, bool pylon = true, bool comp = true) => Rig("NewWorld", monolith, pylon, comp)!;

    private object Save(object world, string kind) => Rig("Save", Rig("NewDialog", world, kind))!;

    private object Load(object world, params object[] trees) => Rig("Load", world, trees)!;

    private static T Call<T>(object target, string method, params object[] args) =>
        (T)target.GetType().GetMethod(method)!.Invoke(target, args)!;

    private static object Field(object world, string name) => world.GetType().GetField(name)!.GetValue(world)!;

    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name)!.GetValue(target)!;

    private int ErrorCount() => (int)Rig("ErrorCount")!;

    [SetUp]
    public void Reset() => Rig("Reset");

    // ---- a Reference target ----

    [Test]
    public void AReferenceTargetsDelegateIsBuiltInTheLastPassWithTheTargetResolved()
    {
        var saved = Save(NewWorld(), "reference");
        var loaded = NewWorld();
        var session = Load(loaded, saved);

        Call<string>(session, "FieldValues", 0).Should().Be("null,null,null", "after LoadingVars nothing is built or resolved");

        Call<object?>(session, "Resolve");
        Call<string>(session, "FieldValues", 0).Should()
            .Be("null,Monolith,Action", "the first delegate came before its target in the pass and waits; the target resolved; " +
                                         "the second delegate on the same target was built in the same pass");

        Call<object?>(session, "PostLoad");
        ErrorCount().Should().Be(0, (string)Rig("Errors")!);

        var monolith = Field(loaded, "monolith");
        foreach (var option in new[] { 0, 1 })
        {
            var action = Call<Action>(session, "ActionOf", 0, option);
            action.Target.Should().BeSameAs(monolith, "the live target of the loading world, not a copy");
            action();
        }

        Get<List<string>>(monolith, "calls").Should().Equal("view", "lambda");
    }

    [Test]
    public void ASecondDelegateOnTheSameTargetIsBuiltInTheResolvePass()
    {
        var session = Load(NewWorld(), Save(NewWorld(), "reference"));
        Call<object?>(session, "Resolve");

        Call<string>(session, "FieldValues", 0).Split(',')[2].Should().Be("Action");
    }

    // ---- a comp target ----

    [Test]
    public void ACompTargetsDelegateIsBuiltInTheLastPassWithTheCompFound()
    {
        var saved = Save(NewWorld(), "comp");
        var loaded = NewWorld();
        var session = Load(loaded, saved);

        Call<string>(session, "FieldValues", 0).Should().Be("null,null,null");

        Call<object?>(session, "Resolve");
        Call<string>(session, "FieldValues", 0).Should().Be("null,NodeComp,Action", "the comp is found in the pass, after the first delegate");

        Call<object?>(session, "PostLoad");
        ErrorCount().Should().Be(0, (string)Rig("Errors")!);

        var comp = Field(loaded, "comp");
        foreach (var option in new[] { 0, 1 })
        {
            var action = Call<Action>(session, "ActionOf", 0, option);
            action.Target.Should().BeSameAs(comp, "the comp of the thing that loaded");
            action();
        }

        Get<List<string>>(comp, "calls").Should().Equal("disrupt", "embrace");
    }

    [Test]
    public void ACompIsSavedAsItsParentAndItsTypeNameAndNothingElse()
    {
        var saved = Save(NewWorld(), "comp");

        ((string)Rig("FieldKeys", saved, 1)!).Should()
            .Be("mode=102,type=Probe.NodeComp,compParent=Thing_2,compType=Probe.NodeComp");
    }

    // ---- a target that is not there ----

    // The broken dialog first, a healthy dialog that needs no thing second: one error line, an inert option, and the
    // healthy dialog still loads and works
    private void ABrokenDialogGivesOneErrorAnInertOptionAndTheOthersStillLoad(object loadedWorld, object brokenTree)
    {
        var healthy = Save(NewWorld(), "plain");
        var session = Load(loadedWorld, brokenTree, healthy);

        Call<object?>(session, "Resolve");
        Call<object?>(session, "PostLoad");

        ErrorCount().Should().Be(1, (string)Rig("Errors")!);
        Log_Errors().Single().Should().Contain("Persistent dialog delegate").And.Contain("did not load");
        Call<Action?>(session, "ActionOf", 0, 0).Should().BeNull("the option is inert");

        var other = Call<Action?>(session, "ActionOf", 1, 0);
        other.Should().NotBeNull("the other dialog loaded");
        other!();
        PlainCalls().Should().Equal("plain 5");
    }

    private List<string> PlainCalls() => ((System.Collections.IEnumerable)asm.GetType("Probe.Plain")!.GetField("Calls")!.GetValue(null)!).Cast<string>().ToList();

    private List<string> Log_Errors() => ((System.Collections.IEnumerable)asm.GetType("Verse.Log")!.GetField("errors")!.GetValue(null)!).Cast<string>().ToList();

    [Test]
    public void ANullTargetGivesOneErrorAndAnInertOption()
    {
        var saved = Save(NewWorld(), "reference1");
        Rig("Tamper", saved, 1, "value", "null");

        ABrokenDialogGivesOneErrorAnInertOptionAndTheOthersStillLoad(NewWorld(), saved);
    }

    [Test]
    public void ADestroyedThingGivesOneErrorAndAnInertOption()
    {
        var saved = Save(NewWorld(), "reference1");
        var loaded = NewWorld(monolith: false);

        ABrokenDialogGivesOneErrorAnInertOptionAndTheOthersStillLoad(loaded, saved);
    }

    [Test]
    public void ADestroyedPylonGivesOneErrorForItsCompDialogAndAnInertOption()
    {
        var saved = Save(NewWorld(), "comp1");
        var loaded = NewWorld(pylon: false, comp: false);

        ABrokenDialogGivesOneErrorAnInertOptionAndTheOthersStillLoad(loaded, saved);
    }

    [Test]
    public void AMissingCompGivesOneErrorAndAnInertOption()
    {
        var saved = Save(NewWorld(), "comp1");
        var loaded = NewWorld(monolith: true, pylon: true, comp: false);

        ABrokenDialogGivesOneErrorAnInertOptionAndTheOthersStillLoad(loaded, saved);
    }

    // ---- a delegate that cannot be built for another reason ----

    [Test]
    public void AClosureDelegateThatFailsInTheResolvePassLogsOneErrorAndNotTwo()
    {
        var saved = Save(NewWorld(), "closure");
        Rig("Tamper", saved, 0, "methodName", "NoSuchMethod");

        var session = Load(NewWorld(), saved);
        Call<object?>(session, "Resolve");
        Call<object?>(session, "PostLoad");

        ErrorCount().Should().Be(1, (string)Rig("Errors")!);
        Call<Action?>(session, "ActionOf", 0, 0).Should().BeNull();
    }

    [Test]
    public void ADelegateThatFailsAfterTheDeferralLogsOneError()
    {
        var saved = Save(NewWorld(), "reference1");
        Rig("Tamper", saved, 0, "methodName", "NoSuchMethod");

        var session = Load(NewWorld(), saved);
        Call<object?>(session, "Resolve");
        Call<object?>(session, "PostLoad");

        ErrorCount().Should().Be(1, (string)Rig("Errors")!);
        Call<Action?>(session, "ActionOf", 0, 0).Should().BeNull();
    }

    // ---- a closure target: what loaded before still loads, and writes the same bytes ----

    [Test]
    public void AClosureTargetsDelegateIsBuiltInTheResolvePassAndLoads()
    {
        var saved = Save(NewWorld(), "closure");
        var loaded = NewWorld();
        var session = Load(loaded, saved);

        Call<object?>(session, "Resolve");
        var values = Call<string>(session, "FieldValues", 0);
        values.Split(',')[0].Should().Be("Action", "a closure target exists after LoadingVars, so its delegate needs no deferral");

        Call<object?>(session, "PostLoad");
        ErrorCount().Should().Be(0, (string)Rig("Errors")!);

        Call<Action>(session, "ActionOf", 0, 0)();
        Get<List<string>>(Field(loaded, "monolith"), "calls").Should().Equal("investigate Thing_3 7 x Click");
    }

    /// <summary>
    /// The nodes a closure target dialog wrote with the file of 8fcd240b, the commit before PD1 (captured by running that
    /// file's classes through this rig). The closure is the monolith Investigate dialog's shape: a display class with a
    /// thing, two values, a def and the monolith, which loaded on 0.1.2.
    /// </summary>
    private const string GoldenClosure =
        """
        id=1000
        title=Title
        fieldValues[]:
          -
            mode=101
            type=System.Action
            methodType=Probe.Monolith+<>c__DisplayClass6_0
            methodName=<Investigate>b__0
            targetIndex=1
          -
            mode=100
            type=Probe.Monolith+<>c__DisplayClass6_0
            fields={<>4__this:2,pawn:3,n:4,s:5,d:6}
          -
            mode=Reference
            type=Probe.Monolith
            value=Thing_1
          -
            mode=Reference
            type=Verse.Thing
            value=Thing_3
          -
            mode=Value
            type=System.Int32
            value=7
          -
            mode=Value
            type=System.String
            value=x
          -
            mode=Def
            type=Verse.Def
            value=Click
        nodes[]:
          -
            text=Hello
            options[]:
              -
                text=Investigate
                linkIndex=-1
                disabled=True
                disabledReason=No
                clickSound=Click
                actionIndex=0
                linkLateBindIndex=-1
              -
                text=Close
                resolveTree=True
                linkIndex=-1
                clickSound=null
                actionIndex=-1
                linkLateBindIndex=-1

        """;

    [Test]
    public void AClosureTargetDialogWritesExactlyTheNodesItWroteBeforePD1()
    {
        var saved = Save(NewWorld(), "closure");

        // NUnit, not FluentAssertions: the dump has braces, which its message formatting does not take
        Assert.That(Normal((string)Rig("Dump", saved)!), Is.EqualTo(Normal(GoldenClosure)));
    }

    // Line ends, and the number the compiler gives a display class (it counts the methods of the class)
    private static string Normal(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.Replace("\r\n", "\n"), @"DisplayClass\d+_\d+", "DisplayClassN_0");

    [Test]
    public void AMonolithReferenceTargetWritesTheTargetAndNoFields()
    {
        // The one thing PD1 changed for a Reference target with a plain field: the fields go
        var saved = Save(NewWorld(), "reference1");

        var dump = Normal((string)Rig("Dump", saved)!);
        Assert.That(dump, Does.Contain("mode=Reference\n    type=Probe.Monolith\n    value=Thing_1\n"));
        Assert.That(dump, Does.Not.Contain("fx").And.Not.Contain("numbers"));
    }

}
