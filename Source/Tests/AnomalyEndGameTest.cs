using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// The void monolith's end game, level 3 and after (plan-L2 Task 8; behind L6's MONO-AWAKEN by default). ANO-NEW-5:
/// the end game's camera jumps and credits show only on the PCs of the activator's players. ANO-NEW-7: CloseMetalHell
/// stamps the world clock, which GameComponent_Anomaly compares the stamps with. ANO-NEW-8: Embrace and Disrupt run
/// under the activator's faction, so Disrupt rehumanizes that colony's pawns.
/// </summary>
[TestFixture]
public class AnomalyEndGameTest
{
    private const string File = "Patches/AnomalyEndGame.cs";

    // Colony A (the activator's) and colony B are real player factions, the spectator is not.
    private const string Stubs = """
        public class Faction { public bool IsPlayer; public string name; }
        public class Map { }
        public class Pawn { public Faction Faction; public Map MapHeld; }
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public class AsyncWorldTimeComp { public int worldTicks; public static bool inWorldDoSingleTick; }
        public class MultiplayerGameComp { public bool multifaction = true; public bool asyncTime = true; }
        public class MultiplayerGame { public MultiplayerGameComp gameComp; public AsyncWorldTimeComp asyncWorldTimeComp; }
        public static class GenTicks { public static int TicksGame { get { return Find.TickManager.TicksGame; } } }
        public static class Multiplayer
        {
            public static object Client = new object();
            public static MultiplayerGameComp GameComp = new MultiplayerGameComp();
            public static AsyncWorldTimeComp AsyncWorldTime = new AsyncWorldTimeComp();
            public static MultiplayerGame game = new MultiplayerGame { gameComp = GameComp, asyncWorldTimeComp = AsyncWorldTime };
            public static Faction RealPlayerFaction;
        }
        public static class PlayerFactions
        {
            public static Faction spectator = new Faction { IsPlayer = true, name = "spectator" };
            public static bool IsReal(Faction f) { return f != null && f.IsPlayer && f != spectator; }
        }
        public static class FactionExtensions
        {
            public static List<string> calls = new List<string>();
            public static void PushFaction(this Map map, Faction f, bool force = false) { calls.Add("push " + (map == null ? "world" : "map") + " " + f.name + " " + force); }
            public static Faction PopFaction() { calls.Add("pop"); return null; }
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public class CompVoidNode { public int closeTick = -99999; public Pawn interactedPawn; }
        public class QuestPart_MetalHell { public Pawn pawnToSend; }
        public static class VoidAwakeningUtility { public static void EmbraceTheVoid(Pawn pawn) { } public static void DisruptTheLink(Pawn pawn) { } }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class Scene
        {
            public static Faction colonyA = new Faction { IsPlayer = true, name = "A" };
            public static Faction colonyB = new Faction { IsPlayer = true, name = "B" };
            public static Pawn activator = new Pawn { Faction = colonyA, MapHeld = new Map() };
        }
        """;

    private static readonly string[] Classes =
    [
        "EndGameViewer", "EndGameOutcomeForTheActivator", "VoidNodeCloseViewer", "MetalHellSkipViewer",
        "EndGameCameraJump", "EndGameCredits", "CloseMetalHellWorldClock",
    ];

    private static AnomalyStubCode Code() =>
        AnomalyStubCode.ClassesOf(Stubs, ("AsyncTime/ClockStamps.cs", ["ClockStamps"]), (File, Classes));

    private static object Faction(AnomalyStubCode code, string name) =>
        name == "spectator" ? code.Get<object>("PlayerFactions", "spectator") : code.Get<object>("Scene", name);

    private static void Viewer(AnomalyStubCode code, string? faction) =>
        code.Set("EndGameViewer", "faction", faction == null ? null : Faction(code, faction));

    private static bool Jumps(AnomalyStubCode code) => (bool)code.Call("EndGameCameraJump", "Prefix")!;

    private static bool Credits(AnomalyStubCode code) => (bool)code.Call("EndGameCredits", "Prefix")!;

    // ---- ANO-NEW-5 ----

    [Test]
    public void TheCredits_OpenOnlyForTheActivatorsPlayers()
    {
        var code = Code();
        Viewer(code, "colonyA");

        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyB"));
        Assert.That(Credits(code), Is.False);
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "spectator"));
        Assert.That(Credits(code), Is.False);
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyA"));
        Assert.That(Credits(code), Is.True);
    }

    [Test]
    public void TheCameraJump_InTheEndGame_IsOnlyTheActivators()
    {
        var code = Code();
        Viewer(code, "colonyA");

        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyB"));
        Assert.That(Jumps(code), Is.False);
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyA"));
        Assert.That(Jumps(code), Is.True);
    }

    [Test]
    public void OutsideTheEndGameScope_JumpsAndCreditsPassThrough()
    {
        var code = Code();
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyB"));

        Assert.That(Jumps(code), Is.True);
        Assert.That(Credits(code), Is.True);
    }

    // The scopes set the viewer around the end game's ticks and outcomes. The finalizer restores the previous value,
    // also when the method threw.
    [Test]
    public void TheScopes_AreRestoredByTheirFinalizers()
    {
        var code = Code();
        Viewer(code, "colonyB");

        // The void node's closing tick: the viewer is the interacting pawn's faction while CompTick runs
        var node = Activator.CreateInstance(code.Type("CompVoidNode"))!;
        node.GetType().GetField("closeTick")!.SetValue(node, 500);
        node.GetType().GetField("interactedPawn")!.SetValue(node, code.Get<object>("Scene", "activator"));
        var args = new object?[] { node, null };
        code.Call("VoidNodeCloseViewer", "Prefix", args);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyA")));
        code.Call("VoidNodeCloseViewer", "Finalizer", args[1]);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyB")));

        // Before the node is closed the viewer stays
        node.GetType().GetField("closeTick")!.SetValue(node, -99999);
        args = [node, null];
        code.Call("VoidNodeCloseViewer", "Prefix", args);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyB")));
        code.Call("VoidNodeCloseViewer", "Finalizer", args[1]);

        // The metal hell's skip
        var part = Activator.CreateInstance(code.Type("QuestPart_MetalHell"))!;
        part.GetType().GetField("pawnToSend")!.SetValue(part, code.Get<object>("Scene", "activator"));
        args = [part, null];
        code.Call("MetalHellSkipViewer", "Prefix", args);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyA")));
        code.Call("MetalHellSkipViewer", "Finalizer", args[1]);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyB")));

        // Embrace and Disrupt
        args = [code.Get<object>("Scene", "activator"), null];
        code.Call("EndGameOutcomeForTheActivator", "Prefix", args);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyA")));
        code.Call("EndGameOutcomeForTheActivator", "Finalizer", args[1]);
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.SameAs(Faction(code, "colonyB")));
    }

    // QA1 N5: a step whose activator has no faction showed on every PC. In a multifaction game it now shows on none;
    // a single-faction game shows it as vanilla does. After the step everything passes through again.
    [Test]
    public void AStepWithAFactionlessActivator_ShowsOnNoPcOfAMultifactionGame()
    {
        var code = Code();
        var part = Activator.CreateInstance(code.Type("QuestPart_MetalHell"))!;
        var pawn = Activator.CreateInstance(code.Type("Pawn"))!;
        part.GetType().GetField("pawnToSend")!.SetValue(part, pawn);

        var args = new object?[] { part, null };
        code.Call("MetalHellSkipViewer", "Prefix", args);
        foreach (var local in new[] { "colonyA", "colonyB", "spectator" })
        {
            code.Set("Multiplayer", "RealPlayerFaction", Faction(code, local));
            Assert.That(Jumps(code), Is.False, local);
            Assert.That(Credits(code), Is.False, local);
        }

        var gameComp = code.Get<object>("Multiplayer", "GameComp");
        gameComp.GetType().GetField("multifaction")!.SetValue(gameComp, false);
        Assert.That(Jumps(code), Is.True, "a single-faction game shows the step");
        gameComp.GetType().GetField("multifaction")!.SetValue(gameComp, true);

        code.Call("MetalHellSkipViewer", "Finalizer", args[1]);
        Assert.That(Jumps(code), Is.True, "after the step");
        Assert.That(Credits(code), Is.True);

        // The node's close and Embrace or Disrupt with a factionless pawn
        var node = Activator.CreateInstance(code.Type("CompVoidNode"))!;
        node.GetType().GetField("interactedPawn")!.SetValue(node, pawn);
        node.GetType().GetField("closeTick")!.SetValue(node, 500);
        args = [node, null];
        code.Call("VoidNodeCloseViewer", "Prefix", args);
        Assert.That(Jumps(code), Is.False);
        code.Call("VoidNodeCloseViewer", "Finalizer", args[1]);
        Assert.That(Jumps(code), Is.True);

        args = [pawn, null];
        code.Call("EndGameOutcomeForTheActivator", "Prefix", args);
        Assert.That(Credits(code), Is.False);
        code.Call("EndGameOutcomeForTheActivator", "Finalizer", args[1]);
        Assert.That(Credits(code), Is.True);
    }

    // Review finding 1: the Disrupt and Embrace options call CompVoidNode.CloseNode inside the synced dialog click, on
    // every PC. It silences the music, jumps the camera and starts a white fade (decompile RimWorld/CompVoidNode.cs:
    // 115-125); only ShowCredits' clear fade undoes the white. With the credits on the activator's PCs only, the other
    // PCs stayed white. CloseNode runs with the activator as the viewer, and the fade, the silence and the credits song
    // follow the same gate as the camera jump.
    [Test]
    public void TheNodeClose_FadesAndSilencesOnlyForTheActivatorsPlayers()
    {
        var code = AnomalyStubCode.ClassesOf(Stubs, ("AsyncTime/ClockStamps.cs", ["ClockStamps"]),
            (File, [.. Classes, "VoidNodeCloseNodeViewer", "EndGameScreenFade", "EndGameSilence", "EndGameCreditsSong"]));
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyB"));
        bool Gates() => (bool)code.Call("EndGameScreenFade", "Prefix")! && (bool)code.Call("EndGameSilence", "Prefix")! &&
                        (bool)code.Call("EndGameCreditsSong", "Prefix")! && Jumps(code);

        Assert.That(Gates(), Is.True, "outside the end game the fade and the music run");

        var node = Activator.CreateInstance(code.Type("CompVoidNode"))!;
        node.GetType().GetField("interactedPawn")!.SetValue(node, code.Get<object>("Scene", "activator"));
        var args = new object?[] { node, null };
        code.Call("VoidNodeCloseNodeViewer", "Prefix", args);

        Assert.That((bool)code.Call("EndGameScreenFade", "Prefix")!, Is.False, "colony B's screen does not turn white");
        Assert.That((bool)code.Call("EndGameSilence", "Prefix")!, Is.False);
        Assert.That((bool)code.Call("EndGameCreditsSong", "Prefix")!, Is.False);
        Assert.That(Jumps(code), Is.False);
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyA"));
        Assert.That(Gates(), Is.True, "the activator's players see the whole close");

        code.Call("VoidNodeCloseNodeViewer", "Finalizer", args[1]);
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyB"));
        Assert.That(code.Get<object>("EndGameViewer", "faction"), Is.Null);
        Assert.That(Gates(), Is.True);

        var root = ClientSource.Root(File);
        string Attributes(string name) => AnomalyStubCode.Squash(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name).AttributeLists.ToString());
        Assert.That(Attributes("VoidNodeCloseNodeViewer"), Does.Contain("HarmonyPatch(typeof(CompVoidNode),nameof(CompVoidNode.CloseNode))"));
        Assert.That(Attributes("EndGameScreenFade"), Does.Contain(
            "HarmonyPatch(typeof(ScreenFader),nameof(ScreenFader.StartFade),typeof(Color),typeof(float),typeof(float))"));
        Assert.That(Attributes("EndGameSilence"), Does.Contain("HarmonyPatch(typeof(MusicManagerPlay),nameof(MusicManagerPlay.ForceSilenceFor))"));
        Assert.That(Attributes("EndGameCreditsSong"), Does.Contain("HarmonyPatch(typeof(MusicManagerPlay),nameof(MusicManagerPlay.ForcePlaySong))"));
    }

    // ---- ANO-NEW-7 ----

    // CloseMetalHell's two stamps (decompile RimWorld.Utility/VoidAwakeningUtility.cs:102-103), each a
    // Find.TickManager.TicksGame read.
    private static List<CodeInstruction> CloseMetalHellBody(AnomalyStubCode code, out CodeInstruction[] reads)
    {
        var tickManager = code.Type("Find").GetField("TickManager")!;
        var ticksGame = code.Type("TickManager").GetProperty("TicksGame")!.GetGetMethod()!;
        reads = [new CodeInstruction(OpCodes.Callvirt, ticksGame), new CodeInstruction(OpCodes.Callvirt, ticksGame) { labels = { new Label() } }];
        return
        [
            new CodeInstruction(OpCodes.Ldsfld, tickManager), reads[0], new CodeInstruction(OpCodes.Pop),
            new CodeInstruction(OpCodes.Ldsfld, tickManager), reads[1], new CodeInstruction(OpCodes.Ldc_I4, 60),
            new CodeInstruction(OpCodes.Add), new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Ret),
        ];
    }

    private static List<CodeInstruction> Transpile(AnomalyStubCode code, List<CodeInstruction> body) =>
        ((IEnumerable<CodeInstruction>)code.Call("CloseMetalHellWorldClock", "Transpiler", body)!).ToList();

    [Test]
    public void CloseMetalHell_StampsTheWorldClock()
    {
        var code = Code();
        var body = CloseMetalHellBody(code, out var reads);
        var label = reads[1].labels.Single();
        var worldClock = code.Type("ClockStamps").GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public |
                                                              System.Reflection.BindingFlags.Static)
            .Single(m => m.Name == "WorldClock" && m.GetParameters().Length == 1);

        var result = Transpile(code, body);

        Assert.That(result, Has.Count.EqualTo(body.Count));
        Assert.That(result.Count(i => i.opcode == OpCodes.Call && Equals(i.operand, worldClock)), Is.EqualTo(2));
        Assert.That(result[4].labels, Is.EqualTo(new[] { label }));
        Assert.That(code.Get<List<string>>("Log", "errors"), Is.Empty);

        // The pocket map's clock is 900, the world's 70,000
        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, 900);
        var world = code.Get<object>("Multiplayer", "AsyncWorldTime");
        world.GetType().GetField("worldTicks")!.SetValue(world, 70000);
        Assert.That(code.Call("ClockStamps", "WorldClock", tm), Is.EqualTo(70000));

        var none = Transpile(code, [new CodeInstruction(OpCodes.Ret)]);
        Assert.That(none, Has.Count.EqualTo(1));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("CloseMetalHellWorldClock").And.Contain("found 0"));
    }

    [Test]
    public void CloseMetalHell_WithAThirdRead_ChangesNothing_NotEvenTheFirstTwo()
    {
        var code = Code();
        var body = CloseMetalHellBody(code, out _);
        var ticksGame = code.Type("TickManager").GetProperty("TicksGame")!.GetGetMethod()!;
        body.Insert(body.Count - 1, new CodeInstruction(OpCodes.Callvirt, ticksGame));

        var result = Transpile(code, body);

        Assert.That(result.Count(i => i.opcode == OpCodes.Callvirt && ReferenceEquals(i.operand, ticksGame)), Is.EqualTo(3));
        Assert.That(result.Count(i => i.opcode == OpCodes.Call), Is.EqualTo(0));
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("CloseMetalHellWorldClock").And.Contain("expected 2").And.Contain("found 3"));
    }

    [Test]
    public void WithoutAsyncTime_TheClockIsTicksGame()
    {
        var code = Code();
        var gameComp = code.Get<object>("Multiplayer", "GameComp");
        gameComp.GetType().GetField("asyncTime")!.SetValue(gameComp, false);
        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, 900);
        var world = code.Get<object>("Multiplayer", "AsyncWorldTime");
        world.GetType().GetField("worldTicks")!.SetValue(world, 70000);

        Assert.That(code.Call("ClockStamps", "WorldClock", tm), Is.EqualTo(900));
    }

    [Test]
    public void WithoutAClient_EverythingPassesThrough()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        code.Set("Multiplayer", "GameComp", null);
        code.Set("Multiplayer", "AsyncWorldTime", null);
        code.Set("Multiplayer", "RealPlayerFaction", Faction(code, "colonyB"));
        Viewer(code, "colonyA");

        Assert.That(Jumps(code), Is.True);
        Assert.That(Credits(code), Is.True);

        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, 900);
        Assert.That(code.Call("ClockStamps", "WorldClock", tm), Is.EqualTo(900));

        var args = new object?[] { code.Get<object>("Scene", "activator"), null };
        code.Call("EndGameOutcomeForTheActivator", "Prefix", args);
        code.Call("EndGameOutcomeForTheActivator", "Finalizer", args[1]);
        Assert.That(code.Get<List<string>>("FactionExtensions", "calls"), Is.Empty);
    }

    // ---- ANO-NEW-8 ----

    // DisruptTheLink rehumanizes PawnsFinder's pawns of Faction.OfPlayer (VoidAwakeningUtility.cs:75-83). It runs in the
    // metal hell's tick, whose parent (a PocketMapParent made without a faction, PocketMapUtility.cs:13-16) gives the
    // spectator's context in a multifaction game. The push names no map: CloseMetalHell destroys the pocket map inside
    // the method (VoidAwakeningUtility.cs:104).
    [Test]
    public void DisruptAndEmbrace_RunUnderTheActivatorsFaction()
    {
        List<string> Run(AnomalyStubCode code)
        {
            var args = new object?[] { code.Get<object>("Scene", "activator"), null };
            code.Call("EndGameOutcomeForTheActivator", "Prefix", args);
            Assert.That(code.Get<List<string>>("FactionExtensions", "calls").Count(c => c == "pop"), Is.EqualTo(0));
            code.Call("EndGameOutcomeForTheActivator", "Finalizer", args[1]);
            return code.Get<List<string>>("FactionExtensions", "calls");
        }

        Assert.That(Run(Code()), Is.EqualTo(new[] { "push world A True", "pop" }));

        foreach (var faction in new[] { "spectator", null })
        {
            var code = Code();
            var activator = code.Get<object>("Scene", "activator");
            activator.GetType().GetField("Faction")!.SetValue(activator, faction == null ? null : Faction(code, faction));
            Assert.That(Run(code), Is.Empty, faction ?? "no faction");
        }

        var single = Code();
        var gameComp = single.Get<object>("Multiplayer", "GameComp");
        gameComp.GetType().GetField("multifaction")!.SetValue(gameComp, false);
        Assert.That(Run(single), Is.Empty);
    }

    [Test]
    public void ThePatches_TargetTheEndGameMethods()
    {
        var root = ClientSource.Root(File);
        string Attributes(string name) => AnomalyStubCode.Squash(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name).AttributeLists.ToString());

        Assert.That(Attributes("EndGameCameraJump"), Does.Contain(
            "HarmonyPatch(typeof(CameraJumper),nameof(CameraJumper.TryJump),typeof(GlobalTargetInfo),typeof(CameraJumper.MovementMode))"));
        Assert.That(Attributes("EndGameCredits"), Does.Contain("HarmonyPatch(typeof(GameVictoryUtility),nameof(GameVictoryUtility.ShowCredits))"));
        Assert.That(Attributes("CloseMetalHellWorldClock"), Does.Contain("HarmonyPatch(typeof(VoidAwakeningUtility),\"CloseMetalHell\")"));
        Assert.That(Attributes("VoidNodeCloseViewer"), Does.Contain("HarmonyPatch(typeof(CompVoidNode),nameof(CompVoidNode.CompTick))"));
        Assert.That(Attributes("MetalHellSkipViewer"), Does.Contain("HarmonyPatch(typeof(QuestPart_MetalHell),nameof(QuestPart_MetalHell.QuestPartTick))"));

        var targets = AnomalyStubCode.Squash(ClientSource.Method(File, "EndGameOutcomeForTheActivator", "TargetMethods").ToString());
        Assert.That(targets, Does.Contain("nameof(VoidAwakeningUtility.EmbraceTheVoid)").And.Contain("nameof(VoidAwakeningUtility.DisruptTheLink)"));
    }
}
