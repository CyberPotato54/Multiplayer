using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// Map generation for a settle, a site visit, an attack and a gravship landing runs in a queued long event, between ticks,
// where Find.Storyteller is each client's own colony's. MapGenFactionPatch installs the map owner's world data for the
// generation and puts back exactly the references it replaced; the site visit setters make Faction.OfPlayer the caravan's
// colony on every client. The client cannot be referenced from this project, so these read the source (the rule itself is
// tested in MapGenOwnerRuleTest; the rig and the game are what run it).
[TestFixture]
public class MapGenOwnerWiringTest
{
    private const string File = "Factions/FactionContextSetters.cs";
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";
    private const string SnapshotFile = "Factions/WorldDataSnapshot.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string Body(string type, string method) => Squash(ClientSource.Method(File, type, method).ToString());

    private static string Attributes(string type) =>
        Squash(string.Concat(ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type).AttributeLists.Select(a => a.ToString())));

    [Test]
    public void ThePrefix_InstallsTheOwnersWorldData_OnlyInAMultifactionGame()
    {
        var prefix = Body("MapGenFactionPatch", "Prefix");
        Assert.That(prefix, Does.Contain("MapGenContext.Applies"));
        Assert.That(prefix, Does.Contain("MapGenOwnerRule.Pick("));
        Assert.That(prefix, Does.Contain("spectatorFaction"));
        Assert.That(prefix, Does.Contain("WorldDataSnapshot.Capture()"));
        Assert.That(prefix, Does.Contain("Multiplayer.WorldComp.SetFaction("));

        // The owner is the map parent's faction, or for a Camp that does not exist yet the acting faction. Not the acting faction
        // alone, and not "a player faction for any parent": an enemy settlement or a site gives the spectator (Pick's second argument
        // is whether the parent's faction is a player faction).
        Assert.That(prefix, Does.Contain("varparent=Find.WorldObjects.MapParentAt(tile);"));
        Assert.That(prefix, Does.Contain("varparentFaction=parent!=null?parent.Faction:NewParentFaction(suggestedMapParentDef,factionToSet);"));
        Assert.That(prefix, Does.Contain("MapGenOwnerRule.Pick(parentFaction,parentFactionis{IsPlayer:true},spectator)"));
        Assert.That(prefix, Does.Contain("Multiplayer.WorldComp.SetFaction(owner)"));
        Assert.That(prefix, Does.Contain("varspectator=Multiplayer.WorldComp.spectatorFaction;"));

        // what is saved is what was installed before this patch changed it
        Assert.That(prefix.IndexOf("WorldDataSnapshot.Capture()", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(prefix.IndexOf("Multiplayer.WorldComp.SetFaction(", StringComparison.Ordinal)));
        Assert.That(prefix.IndexOf("__state.installed=true;", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(prefix.IndexOf("Multiplayer.WorldComp.SetFaction(", StringComparison.Ordinal)));

        // Faction.OfPlayer stays the acting faction: the context is pushed first, nothing pops it before the generation
        Assert.That(prefix.IndexOf("FactionContext.Push(", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(prefix.IndexOf("SetFaction(", StringComparison.Ordinal)));
    }

    [Test]
    public void TheFinalizer_RestoresTheSavedReferences_ThenPopsTheContext()
    {
        var finalizer = Body("MapGenFactionPatch", "Finalizer");
        Assert.That(finalizer, Does.Contain("if(__state.installed)__state.saved.Restore();"));
        Assert.That(finalizer.IndexOf("Restore()", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(finalizer.IndexOf("FactionContext.Pop()", StringComparison.Ordinal)));
    }

    // A camp's parent does not exist when generation starts; vanilla gives the camp to the caravan's colony right after, and the map
    // is ticked under that colony (AsyncTimeComp.PreContext), so it is generated under that colony too.
    [Test]
    public void ACampThatDoesNotExistYet_IsOwnedByTheActingFaction()
    {
        Assert.That(Squash(ClientSource.Method(File, "MapGenFactionPatch", "Prefix").ParameterList.ToString()),
            Does.Contain("WorldObjectDefsuggestedMapParentDef"));
        Assert.That(Body("MapGenFactionPatch", "NewParentFaction"),
            Does.Contain("returnsuggestedMapParentDef==WorldObjectDefOf.Camp?acting:null;"));
    }

    // PopFaction restores nothing when the faction pushed was null or the acting one (FactionContext.Push pushes null)
    [Test]
    public void TheMapGenPatch_DoesNotUsePushFactionOrPopFaction()
    {
        var all = Body("MapGenFactionPatch", "Prefix") + Body("MapGenFactionPatch", "Finalizer");
        Assert.That(all, Does.Not.Contain("PushFaction(").And.Not.Contain("PopFaction("));
    }

    // The snapshot restores exactly what SetFaction swaps
    [Test]
    public void TheSnapshot_HoldsTheFieldsSetFactionSwaps()
    {
        var setFaction = ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "SetFaction");
        var swapped = setFaction.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => a.Left.ToString()).Where(l => l.StartsWith("game.")).Select(l => l.Substring(5)).OrderBy(x => x).ToList();
        Assert.That(swapped, Has.Count.EqualTo(8));

        var restore = ClientSource.Method(SnapshotFile, "WorldDataSnapshot", "Restore");
        var restored = restore.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => a.Left.ToString()).Where(l => l.StartsWith("game.")).Select(l => l.Substring(5)).OrderBy(x => x).ToList();
        Assert.That(restored, Is.EqualTo(swapped));

        var text = Squash(System.IO.File.ReadAllText(ClientSource.File(SnapshotFile)));
        foreach (var field in swapped)
            Assert.That(text, Does.Contain($"{field}=game.{field};"), field);
    }

    [TestCase("CaravanVisitSiteFactionPatch", "CaravanArrivalAction_VisitSite", "DoEnter")]
    [TestCase("CaravanVisitEscapeShipFactionPatch", "CaravanArrivalAction_VisitEscapeShip", "DoArrivalAction")]
    public void TheSiteVisitSetter_PushesTheCaravansFaction_Guarded(string type, string target, string method)
    {
        Assert.That(Attributes(type), Does.Contain($"HarmonyPatch(typeof({target}),\"{method}\")"));

        var prefix = Body(type, "Prefix");
        Assert.That(prefix, Does.Contain("__state=MapGenContext.Applies;"));
        Assert.That(prefix, Does.Contain("if(__state)FactionContext.Push(caravan.Faction);"));

        // popped only when pushed: a pop without a push would take another patch's entry off the stack
        var finalizer = Body(type, "Finalizer");
        Assert.That(finalizer, Does.Contain("if(__state)FactionContext.Pop();"));
    }

    // Pods and shuttles arrive through TravellingTransporters.DoArrivalAction, in a queued long event when the action makes a map
    // (ShouldUseLongEvent). Every arrival action (VisitSite, AttackSettlement, TransportShip, VisitSpace) reads Faction.OfPlayer for
    // goodwill, letters and the landing spot, so one setter on the one caller pushes the sending colony, which the world object holds.
    [Test]
    public void TheTransportersArrivalSetter_PushesTheWorldObjectsFaction_Guarded()
    {
        const string type = "TravellingTransportersArrivalFactionPatch";
        Assert.That(Attributes(type), Does.Contain("HarmonyPatch(typeof(TravellingTransporters),\"DoArrivalAction\")"));

        var prefix = Body(type, "Prefix");
        Assert.That(prefix, Does.Contain("__state=MapGenContext.Applies;"));
        Assert.That(prefix, Does.Contain("if(__state)FactionContext.Push(__instance.Faction);"));

        var finalizer = Body(type, "Finalizer");
        Assert.That(finalizer, Does.Contain("if(__state)FactionContext.Pop();"));
    }

    // The long events that queue map generation with no faction pushed: the peace talks disaster (a world event, so the spectator's
    // data), the camp (the caravan's colony is the owner, decided in MapGenFactionPatch) and the labyrinth (a pocket map, which
    // bypasses MapGenFactionPatch: acting faction the source map's, owner the spectator).
    [Test]
    public void TheLongEventScope_PushesAndInstallsOnlyInAMultifactionGame_AndPutsBackInOrder()
    {
        var begin = Body("LongEventScope", "Begin");
        Assert.That(begin, Does.Contain("if(!MapGenContext.Applies)returnscope;"));
        Assert.That(begin, Does.Contain("FactionContext.Push(acting);"));
        Assert.That(begin.IndexOf("scope.saved=WorldDataSnapshot.Capture();", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(begin.IndexOf("Multiplayer.WorldComp.SetFaction(Multiplayer.WorldComp.spectatorFaction);", StringComparison.Ordinal)));
        Assert.That(begin, Does.Contain("if(installSpectatorData)"));

        // installed is set before SetFaction, and a throw anywhere after the push ends the partial scope (the push would leak)
        Assert.That(begin.IndexOf("scope.installed=true;", StringComparison.Ordinal),
            Is.GreaterThan(-1).And.LessThan(begin.IndexOf("Multiplayer.WorldComp.SetFaction(", StringComparison.Ordinal)));
        Assert.That(begin, Does.Contain("catch{scope.End();throw;}"));
        Assert.That(begin.IndexOf("FactionContext.Push(acting);", StringComparison.Ordinal),
            Is.LessThan(begin.IndexOf("try{", StringComparison.Ordinal)));

        var end = Body("LongEventScope", "End");
        Assert.That(end, Does.Contain("if(installed)saved.Restore();"));
        Assert.That(end, Does.Contain("if(pushed)FactionContext.Pop();"));
        Assert.That(end.IndexOf("Restore()", StringComparison.Ordinal), Is.LessThan(end.IndexOf("FactionContext.Pop()", StringComparison.Ordinal)));
        Assert.That(begin + end, Does.Not.Contain("PushFaction(").And.Not.Contain("PopFaction("));
    }

    [TestCase("PeaceTalksDisasterFactionPatch", "MpMethodUtil.GetLambda(typeof(PeaceTalks),\"Outcome_Disaster\",lambdaOrdinal:0)",
        "LongEventScope.Begin(___caravan.Faction,true)")]
    [TestCase("CampGenerationFactionPatch", "MpMethodUtil.GetLambda(typeof(SettleInEmptyTileUtility),nameof(SettleInEmptyTileUtility.SetupCamp),lambdaOrdinal:1)",
        "LongEventScope.Begin(___caravan.Faction,false)")]
    [TestCase("LabyrinthGenerationFactionPatch", "MpMethodUtil.GetLambda(typeof(CompObelisk_Abductor),\"GenerateLabyrinth\",lambdaOrdinal:0)",
        "LongEventScope.Begin(SourceFaction(__instance),true)")]
    public void TheQueuedLongEventSetters_UseTheScope(string type, string lambda, string begin)
    {
        Assert.That(Body(type, "TargetMethod"), Does.Contain(lambda));
        Assert.That(Body(type, "Prefix"), Does.Contain(begin));
        Assert.That(Body(type, "Finalizer"), Does.Contain("__state.End();"));
    }

    [Test]
    public void TheLabyrinthsActingFaction_IsTheSourceMapsPlayerColony_ElseTheSpectator()
    {
        // outside a multifaction client game nothing is read from the world comp (it does not exist in a single player game)
        Assert.That(Body("LabyrinthGenerationFactionPatch", "SourceFaction"), Is.EqualTo(
            "staticFactionSourceFaction(objectclosure){if(!MapGenContext.Applies)returnnull;" +
            "varfaction=((CompObelisk_Abductor)closureThis.GetValue(closure)).parent.MapHeld?.ParentFaction;" +
            "returnfactionis{IsPlayer:true}?faction:Multiplayer.WorldComp.spectatorFaction;}"));
    }

    // The outcomes of the peace talks that run in the world tick (backfire, flounder, success, triumph) change the goodwill and write
    // the letter of Faction.OfPlayer, which in the world tick is the spectator: the visiting colony's caravan is the one that talked.
    // The setter sits on the four outcome methods and not on Notify_CaravanArrived, so the quest's Resolved signal, the skill learning
    // and Destroy stay in the context they ran in.
    [Test]
    public void ThePeaceTalksOutcomeSetter_PushesTheCaravansFaction_OnTheFourOutcomes_Guarded()
    {
        const string type = "PeaceTalksOutcomeFactionPatch";
        var targets = Body(type, "TargetMethods");
        foreach (var outcome in new[] { "Outcome_Backfire", "Outcome_TalksFlounder", "Outcome_Success", "Outcome_Triumph" })
            Assert.That(targets, Does.Contain($"\"{outcome}\""), outcome);
        Assert.That(targets, Does.Not.Contain("Outcome_Disaster").And.Not.Contain("Notify_CaravanArrived"));

        var prefix = Body(type, "Prefix");
        Assert.That(prefix, Does.Contain("__state=MapGenContext.Applies;"));
        Assert.That(prefix, Does.Contain("if(__state)FactionContext.Push(caravan.Faction);"));
        Assert.That(Body(type, "Finalizer"), Does.Contain("if(__state)FactionContext.Pop();"));

        Assert.That(Squash(System.IO.File.ReadAllText(ClientSource.File(File))),
            Does.Not.Contain("HarmonyPatch(typeof(PeaceTalks),nameof(PeaceTalks.Notify_CaravanArrived))"));
    }

    // The scope's own pair, pinned in full: restore before the pop, each only for what Begin did
    [Test]
    public void TheLongEventScope_EndIsExactly_RestoreThenPop() =>
        Assert.That(Body("LongEventScope", "End"), Is.EqualTo("publicvoidEnd(){if(installed)saved.Restore();if(pushed)FactionContext.Pop();}"));

    // The labyrinth reads the closure's captured comp by the compiler's name; a different name would fail at the first labyrinth
    [Test]
    public void TheLabyrinthPatch_ReadsTheClosuresThisField_ByItsCompilerName() =>
        Assert.That(Body("LabyrinthGenerationFactionPatch", "TargetMethod"),
            Does.Contain("closureThis=AccessTools.Field(lambda.DeclaringType,\"<>4__this\");"));

    [Test]
    public void TheApplyGuard_IsAMultifactionClientGame() =>
        Assert.That(Squash(System.IO.File.ReadAllText(ClientSource.File(File))),
            Does.Contain("staticboolApplies=>Multiplayer.Client!=null&&Multiplayer.game?.gameComp is{multifaction:true};".Replace(" ", "")));
}
