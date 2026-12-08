using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// IDEO-4 (v0.1.3 DLC final fixes): vanilla's Ideo.RecacheColonistBelieverCount and
/// FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns both ask whether a Dialog_ConfigureIdeo window is open on this PC
/// (the window that QuestPart_NewColony, the Archonexus colony move, opens; the reform dialog is another class). In a
/// multiplayer game both reads answer "closed" through IdeoDialogBlind.DialogOpen, whatever window any PC has open, so the
/// daily repair, the new colony's start and the game's own ticks give the same result everywhere; single player keeps the
/// game's answer. The helper is compiled from the client file next to stand-ins and driven by reflection; the callers are
/// read as syntax.
/// </summary>
[TestFixture]
public class IdeoDialogBlindTest
{
    private const string File = "Patches/IdeoDialogBlind.cs";

    // Notify_GameStarted of the stand-in does what vanilla's chain does: it asks the dialog read (as the transpiled
    // RecacheColonistBelieverCount does) and records the answer.
    private const string Stubs = """
        public static class Multiplayer { public static object Client = new object(); }
        public class Dialog_ConfigureIdeo { }
        public class WindowStack { public bool dialogOpen; public bool IsOpen<T>() { return dialogOpen; } }
        public static class Find { public static WindowStack WindowStack = new WindowStack(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public class Ideo
        {
            public List<bool> seen = new List<bool>();
            public bool throws;
            public void Notify_GameStarted()
            {
                seen.Add(IdeoDialogBlind.DialogOpen(Find.WindowStack));
                if (throws) throw new System.Exception("boom");
            }
        }
        """;

    private static AnomalyStubCode Code() => AnomalyStubCode.Classes(Stubs, File, "IdeoDialogBlind");

    private static void OpenDialog(AnomalyStubCode code, bool open) =>
        code.Get<object>("Find", "WindowStack").GetType().GetField("dialogOpen")!.SetValue(code.Get<object>("Find", "WindowStack"), open);

    private static List<bool> Seen(object ideo) => (List<bool>)ideo.GetType().GetField("seen")!.GetValue(ideo)!;

    private static MethodInfo Read(AnomalyStubCode code) =>
        code.Type("WindowStack").GetMethod("IsOpen")!.MakeGenericMethod(code.Type("Dialog_ConfigureIdeo"));

    private static List<CodeInstruction> Body(AnomalyStubCode code, int reads)
    {
        var body = new List<CodeInstruction> { new(OpCodes.Nop) };
        for (int i = 0; i < reads; i++)
            body.Add(new CodeInstruction(OpCodes.Callvirt, Read(code)));
        body.Add(new CodeInstruction(OpCodes.Ret));
        return body;
    }

    private static List<CodeInstruction> Replace(AnomalyStubCode code, List<CodeInstruction> body, bool forRecache) =>
        ((IEnumerable<CodeInstruction>)code.Call("IdeoDialogBlind", "ReplaceDialogRead", body, forRecache)!).ToList();

    private static object NewIdeo(AnomalyStubCode code) => Activator.CreateInstance(code.Type("Ideo"))!;

    private static void SetApplied(AnomalyStubCode code, bool recache, bool tracker)
    {
        code.Set("IdeoDialogBlind", "RecacheApplied", recache);
        code.Set("IdeoDialogBlind", "TrackerApplied", tracker);
    }

    private static void InGame(AnomalyStubCode code, bool multiplayer) =>
        code.Set("Multiplayer", "Client", multiplayer ? new object() : null);

    // Ruling: in every multiplayer game the read answers closed, whatever window is open, with no scope around the call.
    [Test]
    public void InAMultiplayerGame_TheReadAnswersClosed_WhateverWindowIsOpen()
    {
        var code = Code();
        OpenDialog(code, true);
        var windows = code.Get<object>("Find", "WindowStack");

        Assert.That(code.Call("IdeoDialogBlind", "DialogOpen", windows), Is.EqualTo(false));
        OpenDialog(code, false);
        Assert.That(code.Call("IdeoDialogBlind", "DialogOpen", windows), Is.EqualTo(false));
    }

    [Test]
    public void InSinglePlayer_TheGamesOwnAnswerStands()
    {
        var code = Code();
        InGame(code, false);
        var windows = code.Get<object>("Find", "WindowStack");

        OpenDialog(code, true);
        Assert.That(code.Call("IdeoDialogBlind", "DialogOpen", windows), Is.EqualTo(true));
        OpenDialog(code, false);
        Assert.That(code.Call("IdeoDialogBlind", "DialogOpen", windows), Is.EqualTo(false));
    }

    // The vanilla chain (the stand-in's Notify_GameStarted) sees the same answer with the dialog open or closed.
    [TestCase(true)]
    [TestCase(false)]
    public void TheRepairsPath_SeesNoDialog_WhetherTheDialogIsOpenOrNot(bool open)
    {
        var code = Code();
        SetApplied(code, true, true);
        OpenDialog(code, open);
        var ideo = NewIdeo(code);

        var ran = (bool)code.Call("IdeoDialogBlind", "NotifyGameStarted", ideo)!;

        Assert.That(ran, Is.True);
        Assert.That(Seen(ideo), Is.EqualTo(new[] { false }), "the read inside the call must answer closed");
    }

    // No depth counter: the answer does not depend on being inside NotifyGameStarted, so a vanilla tick is covered too.
    [Test]
    public void TheReadIsBlind_AlsoOutsideTheCall_AndAfterAThrowingCall()
    {
        var code = Code();
        SetApplied(code, true, true);
        OpenDialog(code, true);
        var windows = code.Get<object>("Find", "WindowStack");
        var ideo = NewIdeo(code);
        ideo.GetType().GetField("throws")!.SetValue(ideo, true);

        Assert.Throws<TargetInvocationException>(() => code.Call("IdeoDialogBlind", "NotifyGameStarted", ideo));

        Assert.That(code.Call("IdeoDialogBlind", "DialogOpen", windows), Is.EqualTo(false));
        Assert.That(ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "IdeoDialogBlind").ToString(), Does.Not.Contain("depth"));
    }

    // Both callers are off together unless both reads are replaced.
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void WhenAReadIsNotReplaced_NothingRuns(bool recache, bool tracker)
    {
        var code = Code();
        SetApplied(code, recache, tracker);
        OpenDialog(code, true);
        var ideo = NewIdeo(code);

        var ran = (bool)code.Call("IdeoDialogBlind", "NotifyGameStarted", ideo)!;

        Assert.That(ran, Is.False);
        Assert.That(Seen(ideo), Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TheOneRead_BecomesTheBlindRead_AndOnlyItsOwnFlagIsSet(bool forRecache)
    {
        var code = Code();
        var body = Body(code, 1);
        var blind = code.Type("IdeoDialogBlind").GetMethod("DialogOpen", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!;

        var result = Replace(code, body, forRecache);

        Assert.That(result, Has.Count.EqualTo(3));
        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(result[1].operand, Is.SameAs(blind));
        Assert.That(code.Get<bool>("IdeoDialogBlind", "RecacheApplied"), Is.EqualTo(forRecache));
        Assert.That(code.Get<bool>("IdeoDialogBlind", "TrackerApplied"), Is.EqualTo(!forRecache));
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);
    }

    [Test]
    public void WhenBothReadsAreReplaced_TheCallersRun()
    {
        var code = Code();
        Replace(code, Body(code, 1), true);
        Replace(code, Body(code, 1), false);
        var ideo = NewIdeo(code);

        Assert.That((bool)code.Call("IdeoDialogBlind", "NotifyGameStarted", ideo)!, Is.True);
    }

    [TestCase(0, true)]
    [TestCase(2, true)]
    [TestCase(0, false)]
    [TestCase(2, false)]
    public void AnyOtherNumberOfReads_LogsOneError_ChangesNothing_AndLeavesThePatchOff(int reads, bool forRecache)
    {
        var code = Code();
        var body = Body(code, reads);

        var result = Replace(code, body, forRecache);

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(body.Select(i => i.opcode)));
        Assert.That(result.Where(i => i.opcode == OpCodes.Callvirt).Select(i => i.operand), Is.All.EqualTo(Read(code)));
        Assert.That(code.Get<bool>("IdeoDialogBlind", forRecache ? "RecacheApplied" : "TrackerApplied"), Is.False);
        Assert.That(code.Type("IdeoDialogBlind").GetProperty("Applied", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!.GetValue(null), Is.EqualTo(false));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("IdeoDialogBlind").And.Contain($"found {reads}"));
    }

    // M1: Harmony runs the transpiler again when a later patch lands on the method. A run that finds another count must
    // clear the flag that an earlier run set; a run that finds one read sets it again, and a second run is the same as the first.
    [Test]
    public void TheFlag_IsWhatTheLastRunFound()
    {
        var code = Code();

        Replace(code, Body(code, 1), true);
        Assert.That(code.Get<bool>("IdeoDialogBlind", "RecacheApplied"), Is.True);

        Replace(code, Body(code, 2), true);
        Assert.That(code.Get<bool>("IdeoDialogBlind", "RecacheApplied"), Is.False, "a re-run that did not replace the read");

        Replace(code, Body(code, 1), true);
        Replace(code, Body(code, 1), true);
        Assert.That(code.Get<bool>("IdeoDialogBlind", "RecacheApplied"), Is.True, "a re-run on the original body");
    }

    // The fork's own transpiler on the same method swaps another call and never touches the dialog read, so the two compose
    // in either order.
    [Test]
    public void TheForksOtherTranspilerOnTheBelieverCount_NeverTouchesTheDialogRead()
    {
        var text = ClientSource.Root("Factions/MultifactionPatches.cs").DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "RecacheColonistBelieverCountPatch").ToString();

        Assert.That(text, Does.Not.Contain("IsOpen").And.Not.Contain("Dialog_ConfigureIdeo").And.Not.Contain("WindowStack"));
    }

    [Test]
    public void ThePatches_TargetTheTwoReads_AndUseTheHelper()
    {
        var root = ClientSource.Root(File);
        string Attribute(string name) => string.Concat(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name).AttributeLists.ToString().Where(c => !char.IsWhiteSpace(c)));

        Assert.That(Attribute("IdeoRecacheDialogBlind"), Is.EqualTo("[HarmonyPatch(typeof(Ideo),nameof(Ideo.RecacheColonistBelieverCount))]"));
        Assert.That(Attribute("IdeoTrackerDialogBlind"),
            Is.EqualTo("[HarmonyPatch(typeof(FactionIdeosTracker),nameof(FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns))]"));
        string Body(string cls) => string.Concat(ClientSource.Method(File, cls, "Transpiler").ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(Body("IdeoRecacheDialogBlind"), Does.Contain("IdeoDialogBlind.ReplaceDialogRead(insts,true)"));
        Assert.That(Body("IdeoTrackerDialogBlind"), Does.Contain("IdeoDialogBlind.ReplaceDialogRead(insts,false)"));
    }

    // The texts say which dialog it is: the Archonexus one, not the reform dialog.
    [Test]
    public void TheTexts_NameTheArchonexusDialog_NotTheReformDialog()
    {
        foreach (var file in new[] { "Patches/IdeoDialogBlind.cs", "Patches/RitualObligationRepair.cs", "Factions/FactionCreator.cs" })
        {
            var text = System.IO.File.ReadAllText(ClientSource.File(file));
            Assert.That(text, Does.Not.Contain("reform dialog"), file);
        }

        Assert.That(System.IO.File.ReadAllText(ClientSource.File(File)), Does.Contain("QuestPart_NewColony").And.Contain("Dialog_ReformIdeo"));
    }

    // The two callers of Ideo.Notify_GameStarted in this fork's code. Neither may call it directly: a direct call would
    // reach the dialog read.
    [TestCase("Patches/RitualObligationRepair.cs")]
    [TestCase("Factions/FactionCreator.cs")]
    public void EveryCallerOfNotifyGameStarted_GoesThroughTheBlindHelper(string file)
    {
        var calls = ClientSource.Root(file).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(i => string.Concat(i.ToString().Where(c => !char.IsWhiteSpace(c))))
            .Where(t => t.Contains("Notify_GameStarted") || t.Contains("NotifyGameStarted")).ToList();

        Assert.That(calls, Is.EqualTo(new[] { "IdeoDialogBlind.NotifyGameStarted(ideo)" }));
    }

    [Test]
    public void NoOtherClientFile_CallsNotifyGameStartedOnAnIdeo()
    {
        var direct = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetDirectoryName(ClientSource.File("Patches/RitualObligationRepair.cs")))!, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)) continue;
            if (Path.GetFileName(file) == "IdeoDialogBlind.cs") continue;
            var text = System.IO.File.ReadAllText(file);
            if (text.Contains(".Notify_GameStarted()")) direct.Add(Path.GetFileName(file));
        }

        Assert.That(direct, Is.Empty);
    }
}
