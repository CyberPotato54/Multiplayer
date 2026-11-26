using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// The void monolith, levels 0 to 2 and the activation confirmation (design 5, plan-L2 Tasks 2 to 7). Wiring tests read
/// the client's syntax; behaviour tests compile the patch classes next to stand-ins of the game types they read
/// (<see cref="AnomalyStubCode"/>).
/// </summary>
[TestFixture]
public class AnomalyMonolithTest
{
    private static string Squash(string text) => AnomalyStubCode.Squash(text);

    private static List<InvocationExpressionSyntax> Invocations(SyntaxNode node, string expression) =>
        node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => Squash(i.Expression.ToString()) == expression).ToList();

    // ---- Task 2: the investigate float option (ANO-NEW-6) and the monolith's dialogs across a load (ANO-NEW-1) ----

    [Test]
    public void TheInvestigateFloatOption_IsASyncDelegate()
    {
        var lambdas = Invocations(ClientSource.Root("Syncing/Game/SyncAnomaly.cs"), "SyncDelegate.Lambda");

        Assert.That(lambdas, Has.Count.EqualTo(1));
        Assert.That(lambdas[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "typeof(Building_VoidMonolith)", "nameof(Building_VoidMonolith.GetFloatMenuOptions)", "1" }));
    }

    [Test]
    public void SyncAnomaly_IsInitialisedWithTheOthers()
    {
        var init = Squash(ClientSource.Method("Syncing/Game/SyncGame.cs", "SyncGame", "Init").ToString());
        var delegates = init.IndexOf("TryInit(\"SyncDelegates\",SyncDelegates.Init);", StringComparison.Ordinal);
        var anomaly = init.IndexOf("TryInit(\"SyncAnomaly\",SyncAnomaly.Init);", StringComparison.Ordinal);

        Assert.That(delegates, Is.GreaterThanOrEqualTo(0));
        Assert.That(anomaly, Is.GreaterThan(delegates));
        Assert.That(Squash(ClientSource.Method("Syncing/Game/SyncAnomaly.cs", "SyncAnomaly", "Init").Modifiers.ToString()),
            Is.EqualTo("publicstatic"));
    }

    // L2 does not edit SyncDelegates.cs. The Activate option (ordinal 0) stays registered there.
    [Test]
    public void TheActivateFloatOption_StaysRegisteredInSyncDelegates()
    {
        var lambdas = Invocations(ClientSource.Root("Syncing/Game/SyncDelegates.cs"), "SyncDelegate.Lambda")
            .Select(i => string.Join(",", i.ArgumentList.Arguments.Select(a => Squash(a.ToString()))))
            .Where(a => a.StartsWith("typeof(Building_VoidMonolith)", StringComparison.Ordinal))
            .ToList();

        Assert.That(lambdas, Is.EqualTo(new[] { "typeof(Building_VoidMonolith),nameof(Building_VoidMonolith.GetFloatMenuOptions),0" }));
    }

    // A persistent dialog's option delegate is rebuilt on load through CheckMethodAllowed, which throws for a declaring
    // type outside the list. The monolith's delegates sit in Building_VoidMonolith and its nested display classes.
    [Test]
    public void TheMonolithsDialogDelegates_AreAllowed()
    {
        var root = ClientSource.Root("Syncing/DelegateSerialization.cs");
        var field = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.Text == "allowedDeclaringTypes");
        var types = field.Initializer!.DescendantNodes().OfType<TypeOfExpressionSyntax>().Select(t => t.Type.ToString()).ToList();

        Assert.That(types, Does.Contain("Building_VoidMonolith"));
        Assert.That(types.IndexOf("Building_VoidMonolith"), Is.GreaterThan(types.IndexOf("ShipUtility")));

        var allowed = ClientSource.Method("Syncing/DelegateSerialization.cs", "DelegateSerialization", "IsDeclaringTypeAllowed");
        Assert.That(Squash(allowed.ToString()),
            Does.Contain("while(declaringType.DeclaringType!=null)declaringType=declaringType.DeclaringType;"));

        // The walk itself, over stand-ins: nested display classes resolve to the monolith
        var code = AnomalyStubCode.MethodsWith("""
            public class Building { }
            public class Building_VoidMonolith : Building
            {
                public class DisplayClass66_0 { }
                public class Shared { public class Deeper { } }
            }
            public class GravEngine : Building { public class DisplayClass1_0 { } }
            """, "DelegateSerialization", "public static Type[] allowedDeclaringTypes;", allowed);
        code.Set("DelegateSerialization", "allowedDeclaringTypes", new[] { code.Type("Building_VoidMonolith") });
        Assert.That(code.Call("DelegateSerialization", "IsDeclaringTypeAllowed", code.Type("Building_VoidMonolith+DisplayClass66_0")), Is.True);
        Assert.That(code.Call("DelegateSerialization", "IsDeclaringTypeAllowed", code.Type("Building_VoidMonolith+Shared+Deeper")), Is.True);
        Assert.That(code.Call("DelegateSerialization", "IsDeclaringTypeAllowed", code.Type("GravEngine+DisplayClass1_0")), Is.False);
    }

    // ---- Task 3: the sightstealer reveal on map ticks (ANO-1) ----

    private const string MonolithFile = "Patches/AnomalyMonolith.cs";

    // Scene.Vanilla plays Notify_BecameVisible's choice and write after the early-return check (decompile
    // RimWorld/CompSightstealer.cs:147-155) with a real time of 12.5.
    private const string SightstealerStubs = """
        public class MultiplayerMapComp { public int lastSightstealerNotifiedTick = -99999; }
        public class Map { public MultiplayerMapComp comp = new MultiplayerMapComp(); }
        public static class MpExtensions { public static MultiplayerMapComp MpComp(this Map map) { return map.comp; } }
        public class ThingWithComps { public Map MapHeld = new Map(); }
        public class CompSightstealer { public static float lastNotified = -99999f; public ThingWithComps parent = new ThingWithComps(); }
        public class TickManager { public int TicksGame; }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class Multiplayer { public static object Client = new object(); }
        public static class Scene
        {
            public static CompSightstealer comp = new CompSightstealer();
            public static int GetLast() { return comp.parent.MapHeld.comp.lastSightstealerNotifiedTick; }
            public static void SetLast(int tick) { comp.parent.MapHeld.comp.lastSightstealerNotifiedTick = tick; }
            public static void SetTicks(int ticks) { Find.TickManager.TicksGame = ticks; }
            public static string Vanilla(bool earlyReturn)
            {
                if (earlyReturn) return null;
                string choice = 12.5f > CompSightstealer.lastNotified + 60f ? "letter" : "message";
                CompSightstealer.lastNotified = 12.5f;
                return choice;
            }
        }
        """;

    private static AnomalyStubCode Sightstealer() =>
        AnomalyStubCode.Classes(SightstealerStubs, MonolithFile, "SightstealerRevealOnTicks");

    // Prefix, vanilla, postfix at the given map tick; returns vanilla's choice (null on the early return).
    private static string? Reveal(AnomalyStubCode code, int ticks, bool earlyReturn = false)
    {
        code.Call("Scene", "SetTicks", ticks);
        var comp = code.Get<object>("Scene", "comp");
        var prefix = new object?[] { comp, null };
        code.Call("SightstealerRevealOnTicks", "Prefix", prefix);
        var choice = (string?)code.Call("Scene", "Vanilla", earlyReturn);
        code.Call("SightstealerRevealOnTicks", "Postfix", comp, prefix[1]);
        return choice;
    }

    private static int LastTick(AnomalyStubCode code) => (int)code.Call("Scene", "GetLast")!;

    private static void SetLastTick(AnomalyStubCode code, int tick) => code.Call("Scene", "SetLast", tick);

    [Test]
    public void TheFirstReveal_IsALetter_AndStampsTheTick()
    {
        var code = Sightstealer();
        // A real time far ahead of the reveal must not decide anything in multiplayer
        code.Set("CompSightstealer", "lastNotified", 1e9f);

        Assert.That(Reveal(code, 5000), Is.EqualTo("letter"));
        Assert.That(LastTick(code), Is.EqualTo(5000));
    }

    [Test]
    public void ARevealWithinTheWindow_IsAMessage()
    {
        var code = Sightstealer();
        SetLastTick(code, 5000);
        code.Set("CompSightstealer", "lastNotified", -1e9f);

        Assert.That(Reveal(code, 8599), Is.EqualTo("message"));
        Assert.That(LastTick(code), Is.EqualTo(8599), "vanilla restarts the window on a message too");
    }

    [Test]
    public void TheWindow_IsCountedInTheMapsTicks()
    {
        var code = Sightstealer();
        SetLastTick(code, 5000);

        Assert.That(Reveal(code, 8600), Is.EqualTo("letter"), "3,600 ticks are vanilla's 60 seconds");
        Assert.That(LastTick(code), Is.EqualTo(8600));
    }

    [Test]
    public void AnEarlyReturn_StampsNothing()
    {
        var code = Sightstealer();
        SetLastTick(code, 5000);
        code.Set("CompSightstealer", "lastNotified", 7.5f);

        Assert.That(Reveal(code, 9000, earlyReturn: true), Is.Null);
        Assert.That(LastTick(code), Is.EqualTo(5000));
        Assert.That(code.Get<float>("CompSightstealer", "lastNotified"), Is.EqualTo(7.5f),
            "the static keeps its real time for a later single player game");
    }

    [Test]
    public void WithoutAClient_VanillaDecides()
    {
        var code = Sightstealer();
        code.Set("Multiplayer", "Client", null);
        code.Set("CompSightstealer", "lastNotified", -20f);

        Assert.That(Reveal(code, 100), Is.EqualTo("message"), "12.5 is not later than -20 + 60 seconds of real time");
        Assert.That(code.Get<float>("CompSightstealer", "lastNotified"), Is.EqualTo(12.5f));
        Assert.That(LastTick(code), Is.EqualTo(-99999));
    }

    [Test]
    public void TheTick_IsSaved()
    {
        var root = ClientSource.Root("Comp/Map/MultiplayerMapComp.cs");
        var field = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.Text == "lastSightstealerNotifiedTick");
        Assert.That(Squash(field.Initializer!.Value.ToString()), Is.EqualTo("-99999"));

        var expose = ClientSource.Method("Comp/Map/MultiplayerMapComp.cs", "MultiplayerMapComp", "ExposeData");
        var looks = Invocations(expose, "Scribe_Values.Look")
            .Select(i => string.Join(",", i.ArgumentList.Arguments.Select(a => Squash(a.ToString())))).ToList();
        Assert.That(looks, Does.Contain("reflastSightstealerNotifiedTick,\"lastSightstealerNotifiedTick\",-99999"));

        var patch = ClientSource.Root(MonolithFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "SightstealerRevealOnTicks");
        Assert.That(Squash(patch.AttributeLists.ToString()),
            Does.Contain("HarmonyPatch(typeof(CompSightstealer),nameof(CompSightstealer.Notify_BecameVisible))"));
    }

    // ---- Task 4: the pit gate's camera shake draw (ANO-3) ----

    // MTBEventOccurs advances the state; PushState/PopState save and restore it.
    private const string PitGateStubs = """
        public class Map { }
        public static class Find { public static Map current; public static Map CurrentMap { get { return current; } } }
        public static class Rand
        {
            public static Stack<int> stack = new Stack<int>();
            public static int state = 1;
            public static void PushState() { stack.Push(state); }
            public static void PopState() { state = stack.Pop(); }
            public static bool MTBEventOccurs(float mtb, float mtbUnit, float checkDuration) { state = state * 31 + 7; return state % 2 == 0; }
        }
        public class PitGate { public Map Map { get { return null; } } }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class Multiplayer { public static object Client = new object(); }
        """;

    private static AnomalyStubCode PitGate() => AnomalyStubCode.Classes(PitGateStubs, MonolithFile, "PitGateShakeDraw");

    private static List<CodeInstruction> Transpile(AnomalyStubCode code, string type, params CodeInstruction[] instructions) =>
        ((IEnumerable<CodeInstruction>)code.Call(type, "Transpiler", instructions.ToList())!).ToList();

    private static System.Reflection.MethodInfo Method(AnomalyStubCode code, string type, string name) =>
        code.Type(type).GetMethod(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                                        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance)!;

    // PitGate.Tick (decompile RimWorld/PitGate.cs:139 and :165): the shake draw after Find.CurrentMap == Map, then the
    // emergence warning's draw, which stays on the map's stream.
    [Test]
    public void TheDrawAfterTheCurrentMapRead_IsReplaced_AndTheSecondDrawStays()
    {
        var code = PitGate();
        var mtb = Method(code, "Rand", "MTBEventOccurs");
        var label = new System.Reflection.Emit.Label();
        var shake = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, mtb) { labels = { label } };
        var warning = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, mtb);
        var input = new[]
        {
            new CodeInstruction(System.Reflection.Emit.OpCodes.Call, code.Type("Find").GetProperty("CurrentMap")!.GetGetMethod()),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Call, code.Type("PitGate").GetProperty("Map")!.GetGetMethod()),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Bne_Un_S, new System.Reflection.Emit.Label()),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 2f),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 60f),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 1f),
            shake,
            new CodeInstruction(System.Reflection.Emit.OpCodes.Pop),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 2f),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 60000f),
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 1f),
            warning,
        };

        var result = Transpile(code, "PitGateShakeDraw", input);

        Assert.That(result, Has.Count.EqualTo(input.Length));
        Assert.That(result[7].opcode, Is.EqualTo(System.Reflection.Emit.OpCodes.Call));
        Assert.That(result[7].operand, Is.SameAs(Method(code, "PitGateShakeDraw", "ShakeChance")));
        Assert.That(result[7].labels, Is.EqualTo(new[] { label }));
        Assert.That(result[12], Is.SameAs(warning));
        Assert.That(result[12].operand, Is.SameAs(mtb));
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);
    }

    [Test]
    public void NoDrawAfterTheCurrentMapRead_LogsOneError()
    {
        var code = PitGate();
        var mtb = Method(code, "Rand", "MTBEventOccurs");
        var draw = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, mtb);

        var result = Transpile(code, "PitGateShakeDraw",
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R4, 2f), draw,
            new CodeInstruction(System.Reflection.Emit.OpCodes.Ret));

        Assert.That(result[1], Is.SameAs(draw));
        Assert.That(draw.operand, Is.SameAs(mtb));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("PitGateShakeDraw").And.Contain("found 0"));
    }

    [Test]
    public void TheShakeChance_InMultiplayer_RestoresTheState()
    {
        var code = PitGate();
        code.Set("Rand", "state", 12345);

        for (var i = 0; i < 5; i++)
            code.Call("PitGateShakeDraw", "ShakeChance", 2f, 60f, 1f);

        Assert.That(code.Get<int>("Rand", "state"), Is.EqualTo(12345));
        Assert.That(code.Get<Stack<int>>("Rand", "stack"), Is.Empty);
    }

    [Test]
    public void TheShakeChance_OutsideMultiplayer_DrawsWithoutAPush()
    {
        var code = PitGate();
        code.Set("Multiplayer", "Client", null);
        code.Set("Rand", "state", 12345);

        code.Call("PitGateShakeDraw", "ShakeChance", 2f, 60f, 1f);

        Assert.That(code.Get<int>("Rand", "state"), Is.EqualTo(12345 * 31 + 7));
        Assert.That(code.Get<Stack<int>>("Rand", "stack"), Is.Empty);
    }

    // ---- Task 5: the level 3 confirmation moves into the interface (ANO-7) ----

    // The monolith's gizmos and options as GetGizmos and GetFloatMenuOptions build them (decompile
    // RimWorld/Building_VoidMonolith.cs:654-665, :713-732), and a recorder for the window stack.
    private const string ConfirmStubs = """
        public class Texture2D { }
        public class Gizmo { }
        public class Command : Gizmo { public Texture2D icon; public bool Disabled; }
        public class Command_Action : Command { public Action action; }
        public class Command_Target : Command_Action { }
        public struct TaggedString
        {
            public string raw;
            public TaggedString(string s) { raw = s; }
            public TaggedString CapitalizeFirst() { return new TaggedString(char.ToUpper(raw[0]) + raw.Substring(1)); }
            public static implicit operator string(TaggedString t) { return t.raw; }
            public static implicit operator TaggedString(string s) { return new TaggedString(s); }
        }
        public static class TextExtensions
        {
            public static TaggedString Formatted(this TaggedString t, string arg) { return new TaggedString(t.raw.Replace("{0}", arg)); }
            public static TaggedString Translate(this string key) { return new TaggedString("T:" + key); }
        }
        public class FloatMenuOption
        {
            public string Label; public Action action;
            public FloatMenuOption(string label, Action action) { Label = label.TrimEnd(); this.action = action; }
        }
        public class MonolithLevelDef { public TaggedString activateFloatMenuText; }
        public static class MonolithLevelDefOf
        {
            public static MonolithLevelDef Waking = new MonolithLevelDef { activateFloatMenuText = "investigate {0}" };
            public static MonolithLevelDef VoidAwakened = new MonolithLevelDef();
        }
        public class GameComponent_Anomaly { public MonolithLevelDef LevelDef = MonolithLevelDefOf.Waking; public MonolithLevelDef NextLevelDef = MonolithLevelDefOf.VoidAwakened; }
        public class Window { }
        public class Dialog_MessageBox : Window
        {
            public string text; public Action confirm;
            public static Dialog_MessageBox CreateConfirmation(TaggedString text, Action confirmedAct) { return new Dialog_MessageBox { text = text, confirm = confirmedAct }; }
        }
        public class WindowStack { public List<Window> windows = new List<Window>(); public void Add(Window w) { windows.Add(w); } }
        public static class Find { public static GameComponent_Anomaly Anomaly = new GameComponent_Anomaly(); public static WindowStack WindowStack = new WindowStack(); }
        public class Building_VoidMonolith
        {
            public static Texture2D icon = new Texture2D();
            public Texture2D UIIcon { get { return icon; } }
            public string Label = "void monolith";
        }
        public static class Multiplayer { public static object Client = new object(); public static bool InInterface = true; }
        public static class Scene
        {
            public static int ran;
            public static Building_VoidMonolith monolith = new Building_VoidMonolith();
            public static Command_Action ActivateGizmo() { return new Command_Action { icon = monolith.UIIcon, action = () => ran++ }; }
            public static FloatMenuOption ActivateOption() { return new FloatMenuOption("Investigate void monolith", () => ran++); }
            public static Action Act(object o) { return o is Command_Action c ? c.action : ((FloatMenuOption)o).action; }
            public static Dialog_MessageBox Box() { return Find.WindowStack.windows.Count == 0 ? null : (Dialog_MessageBox)Find.WindowStack.windows[Find.WindowStack.windows.Count - 1]; }
        }
        """;

    private static AnomalyStubCode Confirm() =>
        AnomalyStubCode.Classes(ConfirmStubs, MonolithFile, "MonolithActivation", "MonolithActivateConfirmGizmo", "MonolithActivateConfirmOption");

    // Runs a postfix over the given items and returns what it passes on.
    private static List<object> Pass(AnomalyStubCode code, string patch, params object[] items)
    {
        var itemType = code.Type(patch == "MonolithActivateConfirmGizmo" ? "Gizmo" : "FloatMenuOption");
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;
        foreach (var item in items) list.Add(item);
        var result = (System.Collections.IEnumerable)code.Call(patch, "Postfix", list, code.Get<object>("Scene", "monolith"))!;
        return result.Cast<object>().ToList();
    }

    private static Action Act(AnomalyStubCode code, object item) => (Action)code.Call("Scene", "Act", item)!;

    [Test]
    public void AtLevelTwo_TheActivateGizmo_AsksFirst()
    {
        var code = Confirm();
        var gizmo = code.Call("Scene", "ActivateGizmo")!;

        var passed = Pass(code, "MonolithActivateConfirmGizmo", gizmo);
        Assert.That(passed, Is.EqualTo(new[] { gizmo }));
        Act(code, gizmo)();

        Assert.That(code.Get<int>("Scene", "ran"), Is.EqualTo(0), "the order waits for the box");
        var box = code.Call("Scene", "Box")!;
        Assert.That(box.GetType().GetField("text")!.GetValue(box), Is.EqualTo("T:VoidAwakeningConfirmationText"));
        ((Action)box.GetType().GetField("confirm")!.GetValue(box)!)();
        Assert.That(code.Get<int>("Scene", "ran"), Is.EqualTo(1), "Confirm runs the original action once");
    }

    [Test]
    public void AtLevelTwo_TheActivateOption_AsksFirst()
    {
        var code = Confirm();
        var option = code.Call("Scene", "ActivateOption")!;

        Assert.That(Pass(code, "MonolithActivateConfirmOption", option), Is.EqualTo(new[] { option }));
        Act(code, option)();

        Assert.That(code.Get<int>("Scene", "ran"), Is.EqualTo(0));
        var box = code.Call("Scene", "Box")!;
        ((Action)box.GetType().GetField("confirm")!.GetValue(box)!)();
        Assert.That(code.Get<int>("Scene", "ran"), Is.EqualTo(1));
        Assert.That(option.GetType().GetField("Label")!.GetValue(option), Is.EqualTo("Investigate void monolith"), "the label stays");
    }

    // A248: vanilla's FloatMenuOption.Label setter trims the end (Verse/FloatMenuOption.cs:105-118; the stand-in's
    // constructor does the same), so a translation whose option text ends in a space reaches the menu trimmed. The
    // rule trims its label too, so the option still asks first.
    [Test]
    public void ATranslationWithATrailingSpace_StillAsksFirst()
    {
        var code = Confirm();
        var waking = code.Get<object>("MonolithLevelDefOf", "Waking");
        waking.GetType().GetField("activateFloatMenuText")!
            .SetValue(waking, Activator.CreateInstance(code.Type("TaggedString"), "investigate {0} "));
        Action original = () => { };
        var option = Activator.CreateInstance(code.Type("FloatMenuOption"), "Investigate void monolith ", original)!;

        Pass(code, "MonolithActivateConfirmOption", option);

        Assert.That(Act(code, option), Is.Not.SameAs(original), "the option asks first");
        Assert.That(code.Call("MonolithActivation", "IsActivateOption", option, code.Get<object>("Scene", "monolith")), Is.True);
    }

    [Test]
    public void BelowLevelTwo_NothingIsWrapped()
    {
        var code = Confirm();
        var anomaly = code.Get<object>("Find", "Anomaly");
        anomaly.GetType().GetField("NextLevelDef")!.SetValue(anomaly, code.Get<object>("MonolithLevelDefOf", "Waking"));
        var gizmo = code.Call("Scene", "ActivateGizmo")!;
        var option = code.Call("Scene", "ActivateOption")!;
        var gizmoAction = Act(code, gizmo);
        var optionAction = Act(code, option);

        Pass(code, "MonolithActivateConfirmGizmo", gizmo);
        Pass(code, "MonolithActivateConfirmOption", option);

        Assert.That(Act(code, gizmo), Is.SameAs(gizmoAction));
        Assert.That(Act(code, option), Is.SameAs(optionAction));
    }

    // QA1 N4: AsksFirst reads Find.Anomaly as UnsafeActions.NextIsVoidAwakening does. No component, or a null level
    // on both sides (no Anomaly DLC), does not ask and does not throw.
    [Test]
    public void AsksFirst_WithoutTheAnomalyComponentOrItsLevels_IsFalse()
    {
        var code = Confirm();
        Assert.That(code.Call("MonolithActivation", "AsksFirst"), Is.EqualTo(true));

        var anomaly = code.Get<object>("Find", "Anomaly");
        code.Set("Find", "Anomaly", null);
        Assert.That(code.Call("MonolithActivation", "AsksFirst"), Is.EqualTo(false));

        code.Set("Find", "Anomaly", anomaly);
        anomaly.GetType().GetField("NextLevelDef")!.SetValue(anomaly, null);
        code.Set("MonolithLevelDefOf", "VoidAwakened", null);
        Assert.That(code.Call("MonolithActivation", "AsksFirst"), Is.EqualTo(false));
    }

    [Test]
    public void OtherGizmosAndOptions_AreLeftAlone()
    {
        var code = Confirm();
        Action devAction = () => { }, questAction = () => { }, targetAction = () => { }, otherAction = () => { };
        var dev = Activator.CreateInstance(code.Type("Command_Action"))!;
        dev.GetType().GetField("action")!.SetValue(dev, devAction);
        var quest = Activator.CreateInstance(code.Type("Command_Action"))!;
        quest.GetType().GetField("icon")!.SetValue(quest, Activator.CreateInstance(code.Type("Texture2D")));
        quest.GetType().GetField("action")!.SetValue(quest, questAction);
        var subtype = Activator.CreateInstance(code.Type("Command_Target"))!;
        subtype.GetType().GetField("icon")!.SetValue(subtype, code.Get<object>("Building_VoidMonolith", "icon"));
        subtype.GetType().GetField("action")!.SetValue(subtype, targetAction);
        var other = Activator.CreateInstance(code.Type("FloatMenuOption"), "Study void monolith", otherAction)!;

        Assert.That(Pass(code, "MonolithActivateConfirmGizmo", dev, quest, subtype), Is.EqualTo(new[] { dev, quest, subtype }));
        Pass(code, "MonolithActivateConfirmOption", other);

        Assert.That(Act(code, dev), Is.SameAs(devAction));
        Assert.That(Act(code, quest), Is.SameAs(questAction));
        Assert.That(Act(code, subtype), Is.SameAs(targetAction));
        Assert.That(Act(code, other), Is.SameAs(otherAction));
    }

    // Review focus 4, the rule shared with L6's MONO-AWAKEN: a disabled gizmo keeps its action and an option without an
    // action stays without one, so L6's greying holds in either Harmony order.
    [Test]
    public void ADisabledGizmoAndAnActionlessOption_AreLeftAlone()
    {
        var code = Confirm();
        var gizmo = code.Call("Scene", "ActivateGizmo")!;
        gizmo.GetType().GetField("Disabled")!.SetValue(gizmo, true);
        var action = Act(code, gizmo);
        var option = Activator.CreateInstance(code.Type("FloatMenuOption"), "Investigate void monolith", null)!;

        Pass(code, "MonolithActivateConfirmGizmo", gizmo);
        Pass(code, "MonolithActivateConfirmOption", option);

        Assert.That(Act(code, gizmo), Is.SameAs(action));
        Assert.That(gizmo.GetType().GetField("Disabled")!.GetValue(gizmo), Is.True);
        Assert.That(option.GetType().GetField("action")!.GetValue(option), Is.Null);
        Assert.That(code.Call("MonolithActivation", "IsActivateOption", option, code.Get<object>("Scene", "monolith")), Is.False);
    }

    [Test]
    public void TheWraps_OutsideTheInterface_ChangeNothing()
    {
        var code = Confirm();
        code.Set("Multiplayer", "InInterface", false);
        var gizmo = code.Call("Scene", "ActivateGizmo")!;
        var option = code.Call("Scene", "ActivateOption")!;
        var gizmoAction = Act(code, gizmo);
        var optionAction = Act(code, option);

        Pass(code, "MonolithActivateConfirmGizmo", gizmo);
        Pass(code, "MonolithActivateConfirmOption", option);

        Assert.That(Act(code, gizmo), Is.SameAs(gizmoAction));
        Assert.That(Act(code, option), Is.SameAs(optionAction));
    }

    // The toil's action is JobDriver_ActivateMonolith.<MakeNewToils>b__6_1 in 1.6.4871 (it calls
    // Dialog_MessageBox.CreateConfirmation and WindowStack.Add). In multiplayer it does nothing on every PC; the toil
    // stays, so the toil indices stay.
    [Test]
    public void TheToilsConfirmation_DoesNothingInMultiplayer()
    {
        var target = Squash(ClientSource.Method(MonolithFile, "ActivateMonolithConfirmToil", "TargetMethod").ToString());
        Assert.That(target, Does.Contain(
            "MpMethodUtil.GetLambda(typeof(JobDriver_ActivateMonolith),nameof(JobDriver_ActivateMonolith.MakeNewToils),lambdaOrdinal:1)"));

        var prefix = ClientSource.Method(MonolithFile, "ActivateMonolithConfirmToil", "Prefix");
        Assert.That(Squash(prefix.ExpressionBody?.Expression.ToString() ?? ""), Is.EqualTo("Multiplayer.Client==null"));
        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"));

        var prepare = Squash(ClientSource.Method(MonolithFile, "ActivateMonolithConfirmToil", "Prepare").ToString());
        Assert.That(prepare, Does.Contain("AnomalyLambdas.Calls(original,typeof(Dialog_MessageBox),nameof(Dialog_MessageBox.CreateConfirmation)"));
        Assert.That(ClientSource.Calls(ClientSource.Method(MonolithFile, "AnomalyLambdas", "Calls")), Does.Contain("Log.Error"));
    }

    // The ordinal check every lambda patch's Prepare uses: the found method must reference the expected callee, else one
    // error and no patch. Run over methods of a compiled stand-in assembly.
    [Test]
    public void TheLambdaCheck_AcceptsTheExpectedCalleeAndRejectsAnother()
    {
        var code = AnomalyStubCode.Classes("""
            public class Dialog_MessageBox { public static object CreateConfirmation(string text) { return text; } }
            public class Dialog_EntityCodex { }
            public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
            public static class Lambdas
            {
                public static object Confirm() { return Dialog_MessageBox.CreateConfirmation("x"); }
                public static object Codex() { return new Dialog_EntityCodex(); }
                public static int Other() { return 3; }
            }
            """, MonolithFile, "AnomalyLambdas");
        MethodBase M(string name) => code.Type("Lambdas").GetMethod(name)!;

        Assert.That(code.Call("AnomalyLambdas", "Calls", M("Confirm"), code.Type("Dialog_MessageBox"), "CreateConfirmation", "P1"), Is.True);
        Assert.That(code.Call("AnomalyLambdas", "Calls", M("Codex"), code.Type("Dialog_EntityCodex"), ".ctor", "P2"), Is.True);
        Assert.That(code.Call("AnomalyLambdas", "Calls", null, code.Type("Dialog_EntityCodex"), ".ctor", "P3"), Is.True,
            "Harmony's first Prepare call has no original");
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);

        Assert.That(code.Call("AnomalyLambdas", "Calls", M("Other"), code.Type("Dialog_MessageBox"), "CreateConfirmation", "P4"), Is.False);
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("P4").And.Contain("Other").And.Contain("CreateConfirmation"));
    }

    // ---- Task 6: issuer-only boxes from synced clicks (ANO-8, ANO-NEW-2) ----

    private const string IssuerStubs = """
        public static class Multiplayer { public static bool ExecutingCmds; public static object Client = new object(); }
        public static class TickPatch { public static bool currentExecutingCmdIssuedBySelf; }
        public struct LocalOnlyScope : IDisposable
        {
            public static int entered, disposed;
            public static LocalOnlyScope Enter() { entered++; return new LocalOnlyScope(); }
            public void Dispose() { disposed++; }
        }
        """;

    private static AnomalyStubCode Issuer(bool executing, bool self, bool client = true)
    {
        var code = AnomalyStubCode.Classes(IssuerStubs, MonolithFile, "IssuerOnlyWindow", "GoldenCubeConfirmOnIssuer");
        code.Set("Multiplayer", "ExecutingCmds", executing);
        code.Set("Multiplayer", "Client", client ? new object() : null);
        code.Set("TickPatch", "currentExecutingCmdIssuedBySelf", self);
        return code;
    }

    // Prefix then finalizer, as Harmony runs them around OrderDeactivation; returns the prefix's result.
    private static bool RunGoldenCube(AnomalyStubCode code)
    {
        var args = new object?[] { null };
        var run = (bool)code.Call("GoldenCubeConfirmOnIssuer", "Prefix", args)!;
        Assert.That(code.Get<int>("LocalOnlyScope", "disposed"), Is.EqualTo(0), "the scope is open while the box opens");
        code.Call("GoldenCubeConfirmOnIssuer", "Finalizer", args[0]);
        return run;
    }

    [Test]
    public void OnAnotherPc_TheBoxIsNotOpened()
    {
        var code = Issuer(executing: true, self: false);

        Assert.That(RunGoldenCube(code), Is.False);
        Assert.That(code.Get<int>("LocalOnlyScope", "entered"), Is.EqualTo(0));
        Assert.That(code.Get<int>("LocalOnlyScope", "disposed"), Is.EqualTo(0));
    }

    [Test]
    public void OnTheIssuer_TheBoxOpensInsideALocalOnlyScope()
    {
        var code = Issuer(executing: true, self: true);

        Assert.That(RunGoldenCube(code), Is.True);
        Assert.That(code.Get<int>("LocalOnlyScope", "entered"), Is.EqualTo(1));
        Assert.That(code.Get<int>("LocalOnlyScope", "disposed"), Is.EqualTo(1));
    }

    [Test]
    public void WithoutACommand_TheBoxOpensAsInVanilla()
    {
        foreach (var code in new[] { Issuer(executing: false, self: false), Issuer(executing: false, self: false, client: false) })
        {
            Assert.That(RunGoldenCube(code), Is.True);
            Assert.That(code.Get<int>("LocalOnlyScope", "entered"), Is.EqualTo(0));
            Assert.That(code.Get<int>("LocalOnlyScope", "disposed"), Is.EqualTo(0));
        }
    }

    // OpenActivatedDialog's three interface options in 1.6.4871: "View quest" <OpenActivatedDialog>b__65_0 (calls
    // MainTabWindow_Quests.Select), "View research" <>c.<OpenActivatedDialog>b__65_1 (MainTabWindow_Research.set_CurTab),
    // "Entity codex" <>c.<OpenActivatedDialog>b__65_2 (new Dialog_EntityCodex).
    [Test]
    public void TheLevelDialogOptions_TargetTheThreeInterfaceLambdas()
    {
        var targets = Squash(ClientSource.Method(MonolithFile, "MonolithLevelDialogOptionsOnIssuer", "TargetMethods").ToString());
        foreach (var n in new[] { 0, 1, 2 })
            Assert.That(targets, Does.Contain(
                $"MpMethodUtil.GetLambda(typeof(Building_VoidMonolith),\"OpenActivatedDialog\",lambdaOrdinal:{n})"));

        var prepare = Squash(ClientSource.Method(MonolithFile, "MonolithLevelDialogOptionsOnIssuer", "Prepare").ToString());
        Assert.That(prepare, Does.Contain("typeof(MainTabWindow_Quests),nameof(MainTabWindow_Quests.Select)"));
        Assert.That(prepare, Does.Contain("typeof(MainTabWindow_Research),\"set_CurTab\""));
        Assert.That(prepare, Does.Contain("typeof(Dialog_EntityCodex),\".ctor\""));

        // The same rule as the golden cube's
        foreach (var name in new[] { "Prefix", "Finalizer" })
            Assert.That(Squash(ClientSource.Method(MonolithFile, "MonolithLevelDialogOptionsOnIssuer", name).Body?.ToString()
                               ?? ClientSource.Method(MonolithFile, "MonolithLevelDialogOptionsOnIssuer", name).ExpressionBody!.ToString()),
                Is.EqualTo(Squash(ClientSource.Method(MonolithFile, "GoldenCubeConfirmOnIssuer", name).Body?.ToString()
                                  ?? ClientSource.Method(MonolithFile, "GoldenCubeConfirmOnIssuer", name).ExpressionBody!.ToString())), name);

        var cube = ClientSource.Root(MonolithFile).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "GoldenCubeConfirmOnIssuer");
        Assert.That(Squash(cube.AttributeLists.ToString()), Does.Contain("HarmonyPatch(typeof(CompGoldenCube),\"OrderDeactivation\")"));
    }

    // ---- Task 7: the level's incidents (ANO-NEW-3) and the disrupt goodwill (ANO-NEW-4) ----

    // The spectator ticks the world in a multifaction game: Find.AnyPlayerHomeMap is the first colony map, colony A's.
    private const string LevelStubs = """
        public class Map { public string name; }
        public class Faction { public bool IsPlayer; public string name; }
        public class Pawn { public Faction Faction; }
        public class Building_VoidMonolith { public Map MapHeld; }
        public class MonolithLevelDef { }
        public static class MonolithLevelDefOf { public static MonolithLevelDef Disrupted = new MonolithLevelDef(), Embraced = new MonolithLevelDef(); }
        public class GameComponent_Anomaly
        {
            public Building_VoidMonolith monolith;
            public int metalHellClosedTick;
            public MonolithLevelDef levelDef;
            public Pawn voidNodeActivator;
        }
        public class TickManager { public int TicksGame; }
        public static class Find
        {
            public static Map homeA = new Map { name = "A" };
            public static Map AnyPlayerHomeMap { get { return homeA; } }
            public static TickManager TickManager = new TickManager();
        }
        public class MultiplayerGameComp { public bool multifaction = true; }
        public static class Multiplayer { public static object Client = new object(); public static MultiplayerGameComp GameComp = new MultiplayerGameComp(); }
        public static class PlayerFactions
        {
            public static Faction spectator = new Faction { IsPlayer = true, name = "spectator" };
            public static bool IsReal(Faction f) { return f != null && f.IsPlayer && f != spectator; }
        }
        public static class FactionExtensions
        {
            public static List<string> calls = new List<string>();
            public static void PushFaction(this Map map, Faction f, bool force = false) { calls.Add("push " + (map == null ? "world" : map.name) + " " + f.name + " " + force); }
            public static Faction PopFaction() { calls.Add("pop"); return null; }
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class Scene
        {
            public static Map mapB = new Map { name = "B" };
            public static Faction colonyB = new Faction { IsPlayer = true, name = "B" };
            public static GameComponent_Anomaly anomaly = new GameComponent_Anomaly
            {
                monolith = new Building_VoidMonolith { MapHeld = mapB },
                metalHellClosedTick = 1000,
                levelDef = MonolithLevelDefOf.Disrupted,
                voidNodeActivator = new Pawn { Faction = colonyB },
            };
            public static void SetTicks(int ticks) { Find.TickManager.TicksGame = ticks; }
        }
        """;

    private static AnomalyStubCode Level() =>
        AnomalyStubCode.Classes(LevelStubs, MonolithFile, "LevelIncidentTarget", "DisruptGoodwillForTheActivator");

    private static object Anomaly(AnomalyStubCode code) => code.Get<object>("Scene", "anomaly");

    private static void SetField(object o, string name, object? value) => o.GetType().GetField(name)!.SetValue(o, value);

    private static string? MapName(object? map) => (string?)map?.GetType().GetField("name")!.GetValue(map);

    [Test]
    public void TheLevelIncident_TargetsTheMonolithsMap()
    {
        var code = Level();
        Assert.That(MapName(code.Call("LevelIncidentTarget", "TargetFor", Anomaly(code))), Is.EqualTo("B"));
    }

    [Test]
    public void WithoutAMonolith_TheTargetIsAnyPlayerHome()
    {
        var code = Level();
        SetField(Anomaly(code), "monolith", null);
        Assert.That(MapName(code.Call("LevelIncidentTarget", "TargetFor", Anomaly(code))), Is.EqualTo("A"));

        // A monolith that is held by nothing
        var code2 = Level();
        SetField(code2.Get<object>("Scene", "anomaly").GetType().GetField("monolith")!.GetValue(Anomaly(code2))!, "MapHeld", null);
        Assert.That(MapName(code2.Call("LevelIncidentTarget", "TargetFor", Anomaly(code2))), Is.EqualTo("A"));
    }

    [Test]
    public void WithoutAClient_TheTargetIsAnyPlayerHome()
    {
        var code = Level();
        code.Set("Multiplayer", "Client", null);
        Assert.That(MapName(code.Call("LevelIncidentTarget", "TargetFor", Anomaly(code))), Is.EqualTo("A"));
    }

    // GameComponent_Anomaly.GameComponentTick's one read (decompile RimWorld/GameComponent_Anomaly.cs:296, the target of
    // each incidentsOnReached parms).
    [Test]
    public void TheTranspiler_ReplacesTheOneHomeMapRead()
    {
        var code = Level();
        var getter = code.Type("Find").GetProperty("AnyPlayerHomeMap")!.GetGetMethod()!;
        var label = new System.Reflection.Emit.Label();
        var before = new CodeInstruction(System.Reflection.Emit.OpCodes.Dup);
        var read = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, getter) { labels = { label } };
        var after = new CodeInstruction(System.Reflection.Emit.OpCodes.Stfld, code.Type("Building_VoidMonolith").GetField("MapHeld"));

        var result = Transpile(code, "LevelIncidentTarget", before, read, after);

        Assert.That(result, Has.Count.EqualTo(4));
        Assert.That(result[0], Is.SameAs(before));
        Assert.That(result[1].opcode, Is.EqualTo(System.Reflection.Emit.OpCodes.Ldarg_0));
        Assert.That(result[1].labels, Is.EqualTo(new[] { label }));
        Assert.That(result[2].opcode, Is.EqualTo(System.Reflection.Emit.OpCodes.Call));
        Assert.That(result[2].operand, Is.SameAs(Method(code, "LevelIncidentTarget", "TargetFor")));
        Assert.That(result[2].labels, Is.Empty);
        Assert.That(result[3], Is.SameAs(after));
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);
    }

    [Test]
    public void NoHomeMapRead_LogsOneError()
    {
        var code = Level();
        var result = Transpile(code, "LevelIncidentTarget", new CodeInstruction(System.Reflection.Emit.OpCodes.Ret));

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(new[] { System.Reflection.Emit.OpCodes.Ret }));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("LevelIncidentTarget").And.Contain("found 0"));
    }

    // Prefix then finalizer around GameComponentTick at the given world tick; returns the recorded pushes and pops.
    private static List<string> RunGoodwill(AnomalyStubCode code, int ticks)
    {
        code.Call("Scene", "SetTicks", ticks);
        var args = new object?[] { Anomaly(code), null };
        code.Call("DisruptGoodwillForTheActivator", "Prefix", args);
        code.Call("DisruptGoodwillForTheActivator", "Finalizer", args[1]);
        return code.Get<List<string>>("FactionExtensions", "calls");
    }

    // The +50 goodwill runs at metalHellClosedTick + 60 (decompile GameComponent_Anomaly.cs:340-350) for Faction.OfPlayer.
    [Test]
    public void OnTheDisruptTick_TheActivatorsFactionIsPushed_AndPopped()
    {
        var code = Level();
        Assert.That(RunGoodwill(code, 1060), Is.EqualTo(new[] { "push world B True", "pop" }));
    }

    // Review finding 2: with B's faction pushed, vanilla's loop gives +50 to every visible humanlike faction other than
    // Faction.OfPlayer, and other player colonies are such factions. Their goodwill with B is player-set in a multifaction
    // game (a declared war would turn neutral at goodwill 0, FactionRelation.CheckKindThresholds), so on that tick a
    // player faction's goodwill change with another player faction is skipped. Other factions change as in vanilla.
    [Test]
    public void TheDisruptGoodwill_LeavesOtherPlayerFactionsAlone()
    {
        var code = AnomalyStubCode.Classes(LevelStubs, MonolithFile, "DisruptGoodwillForTheActivator", "DisruptGoodwillSkipsPlayerFactions");
        var colonyC = Activator.CreateInstance(code.Type("Faction"))!;
        SetField(colonyC, "IsPlayer", true);
        var pirates = Activator.CreateInstance(code.Type("Faction"))!;
        var colonyB = code.Get<object>("Scene", "colonyB");

        bool Affect(object faction, object other)
        {
            var args = new object?[] { faction, other, true };
            var run = (bool)code.Call("DisruptGoodwillSkipsPlayerFactions", "Prefix", args)!;
            if (!run) Assert.That(args[2], Is.False, "a skipped change reports no change");
            return run;
        }

        // Outside the disrupt tick everything runs
        Assert.That(Affect(colonyC, colonyB), Is.True);

        code.Call("Scene", "SetTicks", 1060);
        var args = new object?[] { Anomaly(code), null };
        code.Call("DisruptGoodwillForTheActivator", "Prefix", args);
        Assert.That(Affect(colonyC, colonyB), Is.False, "colony C keeps its relation with B");
        Assert.That(Affect(code.Get<object>("PlayerFactions", "spectator"), colonyB), Is.False);
        Assert.That(Affect(pirates, colonyB), Is.True, "the pirates gain goodwill with B as in vanilla");
        code.Call("DisruptGoodwillForTheActivator", "Finalizer", args[1]);

        Assert.That(Affect(colonyC, colonyB), Is.True, "the finalizer ends the window");
    }

    [Test]
    public void OnOtherTicks_OrWithoutARealActivator_NothingIsPushed()
    {
        Assert.That(RunGoodwill(Level(), 1059), Is.Empty);
        Assert.That(RunGoodwill(Level(), 1061), Is.Empty);

        var embraced = Level();
        SetField(Anomaly(embraced), "levelDef", embraced.Get<object>("MonolithLevelDefOf", "Embraced"));
        Assert.That(RunGoodwill(embraced, 1060), Is.Empty);

        var noActivator = Level();
        SetField(Anomaly(noActivator), "voidNodeActivator", null);
        Assert.That(RunGoodwill(noActivator, 1060), Is.Empty);

        var spectator = Level();
        var activator = Anomaly(spectator).GetType().GetField("voidNodeActivator")!.GetValue(Anomaly(spectator))!;
        SetField(activator, "Faction", spectator.Get<object>("PlayerFactions", "spectator"));
        Assert.That(RunGoodwill(spectator, 1060), Is.Empty);

        var single = Level();
        single.Get<object>("Multiplayer", "GameComp").GetType().GetField("multifaction")!.SetValue(single.Get<object>("Multiplayer", "GameComp"), false);
        Assert.That(RunGoodwill(single, 1060), Is.Empty, "Faction.OfPlayer is the one player faction already");

        var noClient = Level();
        noClient.Set("Multiplayer", "Client", null);
        Assert.That(RunGoodwill(noClient, 1060), Is.Empty);
    }
}
