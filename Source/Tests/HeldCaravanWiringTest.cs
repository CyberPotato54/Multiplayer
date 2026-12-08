using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// Held caravans (v0.1.3 item A, Task A2). The hooks are Harmony patches on game methods, so they are read as syntax: the
/// three patches with their targets (one transpiler on the world pawn tick, no patch on a hot method), the pair that builds
/// and clears the set around World.WorldTick, and the two filters that keep incidents away from a held caravan. The rule
/// itself (HeldCaravanRule, HeldPawnSet) is tested directly in HeldCaravanRuleTest.
/// </summary>
[TestFixture]
public class HeldCaravanWiringTest
{
    private const string File = "Factions/HeldCaravans.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string Text => Squash(System.IO.File.ReadAllText(ClientSource.File(File)));

    private static string Body(string type, string method) =>
        Squash(ClientSource.Method(File, type, method).ToString());

    [Test]
    public void TheThreePatches_HaveTheirTargets()
    {
        Assert.That(Text, Does.Contain("[HarmonyPatch(typeof(World),nameof(World.WorldTick))]"));
        Assert.That(Text, Does.Contain("[HarmonyPatch(typeof(WorldObject),nameof(WorldObject.DoTick))]"));
        Assert.That(Text, Does.Contain("[HarmonyPatch(typeof(WorldPawns),nameof(WorldPawns.WorldPawnsTick))]"));
    }

    // The hot methods are not patched: a pawn on a map pays nothing for the hold.
    [Test]
    public void NoPatchRemains_OnTheHotTickMethods()
    {
        var text = Text;
        Assert.That(text, Does.Not.Contain("[HarmonyPatch(typeof(Thing)"));
        Assert.That(text, Does.Not.Contain("[HarmonyPatch(typeof(Pawn)"));
        Assert.That(text, Does.Not.Contain("DeclaredMethod(typeof(Pawn)"));
        Assert.That(text, Does.Not.Contain("HeldCaravansThingTick"));
        Assert.That(text, Does.Not.Contain("HeldCaravansPawnTick"));
        Assert.That(text.Split(new[] { "[HarmonyPatch(" }, StringSplitOptions.None).Length - 1, Is.EqualTo(3));
    }

    [Test]
    public void TheWorldPawnsTranspiler_ReplacesTheOneThingDoTickCall_AndFallsBackOnAWrongCount()
    {
        var text = Text;
        Assert.That(text, Does.Contain("constintExpectedCalls=1;"));
        Assert.That(text, Does.Contain("AccessTools.Method(typeof(Thing),nameof(Thing.DoTick))"));
        Assert.That(text, Does.Contain("AccessTools.Method(typeof(HeldCaravans),nameof(HeldCaravans.TickUnlessHeld))"));

        var body = Body("HeldCaravansWorldPawnsTick", "Transpiler");
        Assert.That(body, Does.Contain("CallReplacement.Replace("));
        Assert.That(body, Does.Contain("ExpectedCalls"));
        // a wrong count: one error naming the method, the instructions come back unchanged (Replace returns them)
        Assert.That(body, Does.Contain("if(found!=ExpectedCalls)"));
        Assert.That(body, Does.Contain("Log.Error(").And.Contain("WorldPawns.WorldPawnsTick"));
    }

    [Test]
    public void TheHelper_IsTheOnlyPlaceThatReadsTheSetForAPawn()
    {
        var body = Squash(ClientSource.Method(File, "HeldCaravans", "TickUnlessHeld").ToString());
        Assert.That(body, Does.Contain("heldPawns.Skips(AsyncWorldTimeComp.tickingWorld,pawn)"));
        Assert.That(body, Does.Contain("pawn.DoTick()"));
        Assert.That(Text.Split(new[] { "heldPawns.Skips(" }, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
    }

    [Test]
    public void TheSet_IsBuiltInTheWorldTickPrefix_AndClearedInItsFinalizer_AndNowhereElse()
    {
        Assert.That(Body("HeldCaravansWorldTick", "Prefix"), Does.Contain("HeldCaravans.Rebuild()"));
        Assert.That(Body("HeldCaravansWorldTick", "Finalizer"), Does.Contain("HeldCaravans.EndWorldTick("));

        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ClientSource.File(File))!, ".."));
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var text = Squash(System.IO.File.ReadAllText(path));
            var name = Path.GetFileName(path);
            if (name != "HeldCaravans.cs")
            {
                Assert.That(text, Does.Not.Contain("HeldCaravans.Rebuild("), name);
                Assert.That(text, Does.Not.Contain("HeldCaravans.Clear("), name);
                Assert.That(text, Does.Not.Contain("heldPawns"), name);
            }
        }

        var inFile = Text;
        Assert.That(inFile.Split(new[] { "HeldCaravans.Rebuild(" }, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
        Assert.That(inFile.Split(new[] { "HeldCaravans.EndWorldTick(" }, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
        Assert.That(Body("HeldCaravans", "EndWorldTick"), Does.Contain("Clear();"));
    }

    // A throwing tick must leave the set empty: the finalizer clears with no condition and does not swallow the exception.
    [Test]
    public void TheFinalizer_ChecksTheHookAndClears_AndReturnsVoid()
    {
        var finalizer = ClientSource.Method(File, "HeldCaravansWorldTick", "Finalizer");
        Assert.That(finalizer.ReturnType.ToString(), Is.EqualTo("void"));
        Assert.That(Squash(finalizer.ToString()), Is.EqualTo("staticvoidFinalizer(Exception?__exception)=>HeldCaravans.EndWorldTick(__exception);"));

        // the check reads the set before it is cleared, and clears with no condition
        var end = Body("HeldCaravans", "EndWorldTick");
        Assert.That(end.IndexOf("heldPawns.Count", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(end.IndexOf("Clear()", StringComparison.Ordinal)));
        Assert.That(end, Does.Contain("exception==null").And.Contain("HeldCaravanRule.PawnTickBypassed(heldPawns.Count,helperCalls)"));
        Assert.That(end, Does.Contain("heldPawnTickBypassed=true").And.Contain("Log.Error("));
        Assert.That(end, Does.Not.Contain("PawnHoldActive="));
    }

    // I1: the switch is the transpiler's count AND the saved verdict of the game: a process static alone was never saved and
    // never reset, so a joiner or a second game in the process started with the hold on while the others had it off.
    [Test]
    public void ThePawnHoldFlag_IsTheHookAndTheSavedVerdict_AndWritesNothing()
    {
        var text = Text;
        Assert.That(text, Does.Contain("staticboolPawnHoldActive=>hookPlaced&&!SavedBypassed;"));
        Assert.That(text, Does.Not.Contain("PawnHoldActive=true"));
        Assert.That(text, Does.Not.Contain("PawnHoldActive=false"));
        Assert.That(text, Does.Contain("staticboolhookPlaced;"));
        // one write of the hook: the transpiler's count
        Assert.That(text.Split(new[] { "hookPlaced=" }, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
        Assert.That(Body("HeldCaravans", "PawnHookPlaced"), Does.Contain("hookPlaced=patched"));
        var transpiler = Body("HeldCaravansWorldPawnsTick", "Transpiler");
        Assert.That(transpiler, Does.Contain("HeldCaravans.PawnHookPlaced(found==ExpectedCalls)"));
        Assert.That(transpiler, Does.Contain(Squash("Held caravans are off for this session")));

        // the verdict is read from the game comp, never from a static, and a game without one reads false
        Assert.That(text, Does.Contain("SavedBypassed=>Multiplayer.game?.gameComp?.heldPawnTickBypassed??false;"));
    }

    // The verdict is saved with the game (forceSave, default false) so a join point carries it and a new game starts clean.
    [Test]
    public void TheBypassVerdict_IsSavedStateOfTheGameComp()
    {
        var comp = Squash(System.IO.File.ReadAllText(ClientSource.File("Comp/Game/MultiplayerGameComp.cs")));
        Assert.That(comp, Does.Contain("publicboolheldPawnTickBypassed;"));
        Assert.That(comp, Does.Contain("Scribe_Values.Look(refheldPawnTickBypassed,\"heldPawnTickBypassed\",false,true);"));
    }

    // Everything that decides or shows a hold reads one gate, so a half-hold cannot be drawn or applied.
    [Test]
    public void TheFlag_GatesTheVerdict_TheWalk_AndTheTexts()
    {
        Assert.That(Body("HeldCaravans", "IsHeldFaction"), Does.Contain("HeldCaravanRule.Holds(PawnHoldActive,homeMapIds,held)"));
        var nothing = Body("HeldCaravans", "NothingHeld");
        Assert.That(nothing, Does.Contain("!PawnHoldActive"));

        // the walk skips: Rebuild asks NothingHeld before it touches an object
        Assert.That(Body("HeldCaravans", "Rebuild"), Does.Contain("NothingHeld()"));

        // the lock, the inspect line, the storyteller filter and the incident filter all read IsHeld, which reads IsHeldFaction
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ClientSource.File(File))!, ".."));
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(path);
            if (name == "HeldCaravans.cs") continue;
            Assert.That(Squash(System.IO.File.ReadAllText(path)), Does.Not.Contain("PawnHoldActive=").And.Not.Contain("PawnHookPlaced("), name);
        }

        var leave = Squash(System.IO.File.ReadAllText(ClientSource.File("Session/LeavePath.cs")));
        Assert.That(leave, Does.Contain("LeaveCheck.Items(LeaveFactsReader.Read(faction),HeldCaravans.PawnHoldActive)"));
    }

    // The helper counts its calls; the count is cleared with the set and read only by the finalizer's check.
    [Test]
    public void TheHelper_CountsItsCalls_AndTheCountIsClearedWithTheSet()
    {
        Assert.That(Body("HeldCaravans", "TickUnlessHeld"), Does.Contain("helperCalls++"));
        Assert.That(Body("HeldCaravans", "Clear"), Does.Contain("helperCalls=0"));
    }

    [Test]
    public void TheDesyncReport_NamesTheHoldFlag()
    {
        var text = Squash(System.IO.File.ReadAllText(ClientSource.File("Desyncs/SaveableDesyncInfo.cs")));
        Assert.That(text, Does.Contain("AppendLine($\"Heldcaravansactive|||{HeldCaravans.PawnHoldActive}\")"));
    }

    [Test]
    public void TheWorldObjectPrefix_ReadsTheVerdictOfTheTick_AndDoesNotAskAgain()
    {
        var body = Squash(ClientSource.Method(File, "HeldCaravansWorldObjectTick", "Prefix").Body!.ToString());
        Assert.That(body, Does.Contain("if(Multiplayer.Client==null)returntrue;"));
        Assert.That(body, Does.EndWith("return!HeldCaravans.IsHeldThisTick(__instance);}"));
        Assert.That(body, Does.Not.Contain("IsHeld("));
    }

    // One IsHeld per caravan or pods object per world tick: the rebuild asks, the object prefix reads what it found.
    [Test]
    public void IsHeld_IsAskedOnceForAnObject_InTheRebuildOnly()
    {
        var text = Text;
        int Count(string needle) => text.Split(new[] { needle }, StringSplitOptions.None).Length - 1;
        Assert.That(Count("IsHeld(") - Count("ColonyIsHeld("), Is.EqualTo(3), "the definition and the two calls in Rebuild");
        var rebuild = Body("HeldCaravans", "Rebuild");
        Assert.That(rebuild, Does.Contain("heldObjects.Add("));
        Assert.That(Body("HeldCaravans", "Clear"), Does.Contain("heldObjects.Clear()"));
    }

    [Test]
    public void TheRebuild_AllocatesNothing_WhenNothingIsHeld()
    {
        var rebuild = Body("HeldCaravans", "Rebuild");
        Assert.That(rebuild, Does.Not.Contain("newList<Pawn>"));
        Assert.That(rebuild, Does.Contain("scratch.Clear()"));
        Assert.That(Text, Does.Contain("staticreadonlyList<Pawn>scratch=new();"));
        // the world objects are not even walked when no map is held
        Assert.That(rebuild.IndexOf("NothingHeld()", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(rebuild.IndexOf("foreach", StringComparison.Ordinal)));
    }

    [Test]
    public void TheColonyRule_TakesAListAndLoopsWithoutAnEnumerator()
    {
        var text = Squash(System.IO.File.ReadAllText(ClientSource.CommonFile("Multifaction/HeldCaravanRule.cs")));
        Assert.That(text, Does.Contain("ColonyIsHeld(IReadOnlyList<int>homeMapIds"));
        Assert.That(text, Does.Not.Contain("foreach"));
    }

    [Test]
    public void ThePrefixes_RunBeforeTheContextPrefixOfTheFork()
    {
        var text = Text;
        Assert.That(text.Split(new[] { "[HarmonyPriority(MpPriority.MpFirst+1)]" }, StringSplitOptions.None).Length - 1,
            Is.EqualTo(1));
    }

    [Test]
    public void PodsAreHeld_ThroughOneNamedSwitch()
    {
        var body = Squash(ClientSource.Method(File, "HeldCaravans", "IsHeld").ToString());
        Assert.That(body, Does.Contain("HeldCaravanRule.HoldPodsInFlight&&IsHeldFaction(o.Faction)"));
        Assert.That(Text.Split(new[] { "HoldPodsInFlight" }, StringSplitOptions.None).Length - 1, Is.EqualTo(1));
    }

    [Test]
    public void TheRule_ReadsOnlySyncedState()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        foreach (var local in new[] { "Rand.", "DateTime", "Find.CurrentMap", "MapContext", "OfPlayer", "Stopwatch" })
            Assert.That(text, Does.Not.Contain(local), local);

        Assert.That(Squash(ClientSource.Method(File, "HeldCaravans", "IsHeldFaction").ToString()),
            Does.Contain("MapRouting.IsHomeOf(map,faction)").And.Contain("HeldCaravanRule.Holds(PawnHoldActive,homeMapIds,held)"));
    }

    [Test]
    public void TheStorytellerTargets_LeaveOutAHeldCaravan()
    {
        var body = Squash(ClientSource.Method("AsyncTime/StorytellerPatches.cs", "StorytellerTargetsPatch", "Postfix").ToString());
        Assert.That(body, Does.Contain("if(caravan.IsPlayerControlled&&!HeldCaravans.IsHeld(caravan))__result.Add(caravan);"));
    }

    [Test]
    public void TheWorldIncidentFilter_DropsAnIncidentAimedAtAHeldCaravan()
    {
        var body = Squash(ClientSource.Method("Factions/HeldMaps.cs", "HeldMaps", "SkipsWorldIncident").ToString());
        Assert.That(body, Does.Contain("parms?.targetisCaravancaravan&&HeldCaravans.IsHeld(caravan)"));
        Assert.That(body, Does.Contain("-(caravan.ID+1)"));
    }
}
