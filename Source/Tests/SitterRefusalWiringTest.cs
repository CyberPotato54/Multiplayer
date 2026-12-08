using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// D7 B7: what a sitter may not do. Each name of <see cref="SitterRules.RefusedNames"/> is guarded in exactly one place of the
/// client, and this test names that place, so a name added to the list without a guard fails here. The files are read as
/// syntax.
/// </summary>
[TestFixture]
public class SitterRefusalWiringTest
{
    private const string Methods = "Syncing/Game/SyncMethods.cs";
    private const string Delegates = "Syncing/Game/SyncDelegates.cs";
    private const string Handler = "Syncing/Handler/SyncMethod.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> FlaggedStatements(string file) =>
        ClientSource.Root(file).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax m && m.Name.Identifier.Text == "RefusedForSitters")
            .Select(i => i.Ancestors().OfType<StatementSyntax>().First())
            .Select(s => Squash(s.ToString())).Distinct().ToList();

    // name of RefusedNames -> how many registrations carry the flag
    private static readonly (string File, string Type, string Method, int Count)[] Flagged =
    [
        (Methods, "QuestHandOff", "Give", 1),
        (Methods, "PawnBanishUtility", "Banish", 1),
        (Methods, "SettlementAbandonUtility", "Abandon", 1),
        (Methods, "SettleInEmptyTileUtility", "Settle", 1),
        (Methods, "SettleInExistingMapUtility", "Settle", 1),
        (Methods, "SettlementUtility", "Attack", 1),
        (Methods, "Building_ShipComputerCore", "TryLaunch", 1),
        (Methods, "Pawn_JobTracker", "TryTakeOrderedJob", 1),
        (Methods, "TradeRequestComp", "Fulfill", 1),
        (Methods, "ColonyDifficulty", "Apply", 1),
        (Methods, "Pawn_GuestTracker", "SetExclusiveInteraction", 1),
        (Methods, "ITab_Pawn_Gear", "InterfaceDrop", 1),
        (Delegates, "FactionGiftUtility", "OfferGiftsCommand", 1),
        (Delegates, "ShipJob_Wait", "GetJobGizmos", 1),
        (Delegates, "CompShuttle", "CompGetGizmosExtra", 1),
        (Delegates, "CompPilotConsole", "StartChoosingDestination_NewTemp", 1),
        (Delegates, "RitualOutcomeEffectWorker_GravshipLaunch", "Apply", 1),
        (Delegates, "CaravanAbandonOrBanishUtility", "TryAbandonOrBanishViaInterface", 2),
        (Delegates, "CaravanAbandonOrBanishUtility", "TryAbandonSpecificCountViaInterface", 2),
    ];

    // name of RefusedNames -> the file and the text that guards it by hand
    private static readonly (string Name, string File, string Text)[] Direct =
    [
        ("MpTradeSession.TryExecute", "Persistent/Trading.cs", "SitterGuard.Refuses(\"Trade\")"),
        ("GiftLaunchInCommand", "Persistent/PodGiftPatches.cs", "SitterGuard.Refuses("),
        ("PawnClaims.Claim", "Factions/PawnClaims.cs", "SitterGuard.Refuses(\"Pawn claim\")"),
        ("PawnClaims.Release", "Factions/PawnClaims.cs", "SitterGuard.Refuses(\"Pawn claim\")"),
        ("PawnClaims.TakeOver", "Factions/PawnClaims.cs", "SitterGuard.Refuses(\"Pawn claim\")"),
        ("PawnChangeRelationGizmo.SetRelation", "Factions/MultifactionPatches.cs", "SitterGuard.Refuses(\"Faction relation\")"),
        ("Pawn_GuestTracker.slaveInteractionMode", "Syncing/Game/SyncFields.cs", "SitterGuard.Refuses("),
        ("IncidentWorker_CaravanDemand.ActionGive", "Factions/SitterDialogOptions.cs", "ActionGive"),
        ("FactionDialogMaker.RequestAICoreQuest", "Factions/SitterDialogOptions.cs", "RequestAICoreQuest"),
        ("Caravan_PathFollower.StartPath", "Factions/SitterCaravanPath.cs", "SitterGuard.Refuses("),
        ("ITargetingSource.OrderForceTarget", "Syncing/Game/SyncMethods.cs", "RefusedForSitters(_=>SitterGuard.IsOnAnotherColonysMap())"),
        ("TransporterLoading.TryAccept", "Persistent/TransporterLoadingSession.cs", "SitterShuttles.LoadingRefused("),
        ("RitualSession.Start", "Persistent/RitualSession.cs", "SitterGuard.Refuses(\"Gravship launch\")"),
    ];

    [Test]
    public void EveryRefusedName_HasOneGuard_AndTheTablesNameNothingElse()
    {
        var covered = Flagged.Select(f => $"{f.Type}.{f.Method}").Concat(Direct.Select(d => d.Name)).ToList();

        covered.Add("ChoiceLetter_RansomDemand.Choices"); // by the letter helper, see TheRansomLetter_...
        foreach (var name in SitterRules.RefusedNames)
            covered.Should().Contain(name, "a name of the list needs a guard in the tables of this test");
        foreach (var name in covered.Distinct())
            SitterRules.RefusedNames.Should().Contain(name, "a guard of this test needs its name in SitterRules");
    }

    [Test]
    public void TheFlaggedRegistrations_AreExactlyTheFlaggedNames_AndNoOtherRegistrationHasTheFlag()
    {
        foreach (var file in new[] { Methods, Delegates })
        {
            var statements = FlaggedStatements(file);
            var expected = Flagged.Where(f => f.File == file).ToList();

            foreach (var f in expected)
            {
                // a lambda registration names the type and the method it is in; ordinals are separate statements
                var perStatement = statements.Count(s => s.Contains($"typeof({f.Type})") && s.Contains($"nameof({f.Type}.{f.Method})"));
                perStatement.Should().Be(f.Count, $"{f.Type}.{f.Method} in {file}");
            }

            // the letter helper sets the flag from one named argument (the ransom is the only registration that passes it), and
            // the loop that registers the targeting sources flags the royal permits (the test below)
            var helper = file == Delegates ? 1 : file == Methods ? 1 : 0;
            statements.Count.Should().Be(expected.Sum(f => f.Count) + helper, $"no other registration of {file} carries the flag");
        }
    }

    [Test]
    public void TheRansomLetter_PassesTheFlagToTheLetterHelper_AndNoOtherLetterDoes()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Delegates)));

        text.Should().Contain(Squash("nameof(ChoiceLetter_RansomDemand.Choices), 0), refusedForSitters: true)"));
        text.Split("refusedForSitters:true").Length.Should().Be(2);
        text.Should().Contain("if(refusedForSitters)sync.RefusedForSitters();");
    }

    [Test]
    public void TheHandler_HasTheFlag_AndRefusesAfterTheArgumentsAreReadAndBeforeAnythingChanges()
    {
        var text = File.ReadAllText(ClientSource.File(Handler));
        Squash(text).Should().Contain("publicSyncMethodRefusedForSitters(");

        var handle = ClientSource.Method(Handler, "SyncMethod", "Handle");
        var statements = handle.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        var nullTest = statements.FindIndex(s => s.StartsWith("if(cancelIfAnyArgNull&&"));
        var refusal = statements.FindIndex(s => s.Contains("refusedForSitters") && s.Contains("SitterGuard.Refuses(ToString())"));
        var cancelIf = statements.FindIndex(s => s.StartsWith("if(cancelIf!=null"));
        var invoke = statements.FindIndex(s => s.Contains("methodDelegate.Invoke"));
        var before = statements.FindIndex(s => s.Contains("beforeCall?.Invoke"));

        nullTest.Should().BeGreaterThan(0);
        refusal.Should().BeGreaterThan(nullTest);
        refusal.Should().BeLessThan(cancelIf, "a refused command must not reach the cancel predicate or the pre-invoke");
        refusal.Should().BeLessThan(before);
        refusal.Should().BeLessThan(invoke);
    }

    [Test]
    public void TheHandler_CanRefuseOnlyForSomeArguments()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(Handler)));

        text.Should().Contain("RefusedForSitters(Func<object[],bool>when=null)");
        text.Should().Contain("refusedForSittersWhen==null||refusedForSittersWhen(args)");
    }

    [TestCase("Persistent/Trading.cs")]
    [TestCase("Persistent/PodGiftPatches.cs")]
    [TestCase("Factions/PawnClaims.cs")]
    [TestCase("Factions/MultifactionPatches.cs")]
    [TestCase("Syncing/Game/SyncFields.cs")]
    public void TheDirectGuards_ArePresentInTheirFiles(string file)
    {
        var text = Squash(File.ReadAllText(ClientSource.File(file)));
        foreach (var d in Direct.Where(d => d.File == file))
            text.Should().Contain(Squash(d.Text), d.Name);
    }

    [Test]
    public void TheTradeGuard_FollowsTheIssuerCheck_AndRunsBeforeTheDealIsTouched()
    {
        var method = ClientSource.Method("Persistent/Trading.cs", "MpTradeSession", "TryExecute");
        var statements = method.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        statements[0].Should().Be("if(!SessionIssuer.Allows(this))return;");
        statements[1].Should().Be("if(SitterGuard.Refuses(\"Trade\"))return;");
    }

    [Test]
    public void TheClaimGuards_AreTheSecondStatementOfEachMethod_AfterTheIssuerCheckAndBeforeThePruneThatWouldWrite()
    {
        foreach (var name in new[] { "Claim", "Release", "TakeOver" })
        {
            var method = ClientSource.Method("Factions/PawnClaims.cs", "PawnClaims", name);
            var first = Squash(method.Body!.Statements[1].ToString());
            first.Should().Be(Squash("if (SitterGuard.Refuses(\"Pawn claim\")) return;"), name);
        }
    }

    [Test]
    public void TheClaimGate_ShowsNoReasonToALocalSitter_SoTheClickReachesTheCommandsOwnRefusal()
    {
        var gate = Squash(ClientSource.Method("Factions/PawnClaimGate.cs", "PawnClaimGate", "Reason").ToString());

        gate.Should().Contain("SitterGuard.LocalIsSitterOf(pawn.Faction)");
    }

    [Test]
    public void TheLaunchGuards_RunBeforeTheLoadingRuleAndBeforeAnythingIsChanged()
    {
        var inCommand = Squash(ClientSource.Method("Persistent/PodGiftPatches.cs", "GiftLaunchInCommand", "Prefix").ToString());
        inCommand.IndexOf("SitterLaunch", StringComparison.Ordinal).Should().BeGreaterThan(0);
        inCommand.IndexOf("SitterLaunch", StringComparison.Ordinal).Should()
            .BeLessThan(inCommand.IndexOf("arrivalAction=new", StringComparison.Ordinal), "a refused launch rewrites nothing");

        var other = Squash(ClientSource.Method("Persistent/PodGiftPatches.cs", "GiftLaunchOnOtherPaths", "Prefix").ToString());
        other.Should().Contain("SitterLaunch");
    }

    [Test]
    public void TheLaunchDecision_IsThePureRuleOfCommon_AndTheEmptyTableReturnsFirst()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Persistent/PodGiftPatches.cs")));

        text.Should().Contain("SitterRules.RefusesLaunch(");
        text.Should().Contain("if(!SitterGuard.Active)returnfalse;");
    }

    [Test]
    public void TheCaravanPathGuard_RefusesTheAttackArrivalAction_AndFailsLoudlyWhenTheTargetIsGone()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Factions/SitterCaravanPath.cs")));

        text.Should().Contain("CaravanArrivalAction_AttackSettlement");
        text.Should().Contain("__result=false;returnfalse;");
        text.Should().Contain("staticboolPrepare()");
        text.Should().Contain("Log.Error(");
        text.Should().Contain("SitterGuard.NoteMissing(");
    }

    [Test]
    public void TheDialogOptionGuard_FindsItsTwoOptionsByTheirCallsAndIsCheckedBeforeAnOptionActivates()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Factions/SitterDialogOptions.cs")));
        text.Should().Contain("ActionGive").And.Contain("LaunchThingsOfType");
        text.Should().Contain("SitterGuard.NoteMissing(");

        // both ways a dialog option is clicked in a command
        var sync = ClientSource.Method("Patches/Patches.cs", "NodeTreeDialogSync", "SyncDialogOptionByIndex");
        var syncText = Squash(sync.ToString());
        syncText.IndexOf("SitterDialogOptions.Refuses(", StringComparison.Ordinal).Should().BeGreaterThan(0);
        syncText.IndexOf("SitterDialogOptions.Refuses(", StringComparison.Ordinal).Should()
            .BeLessThan(syncText.IndexOf("option.Activate()", StringComparison.Ordinal));

        var click = Squash(ClientSource.Method("Persistent/PersistentDialogs.cs", "PersistentDialog", "Click").ToString());
        click.IndexOf("SitterDialogOptions.Refuses(", StringComparison.Ordinal).Should().BeGreaterThan(0);
        click.IndexOf("SitterDialogOptions.Refuses(", StringComparison.Ordinal).Should()
            .BeLessThan(click.IndexOf(".Activate()", StringComparison.Ordinal));
        click.IndexOf("SitterDialogOptions.Refuses(", StringComparison.Ordinal).Should()
            .BeLessThan(click.IndexOf("this.ver++", StringComparison.Ordinal), "a refused click leaves the dialog as it was");
    }

    [Test]
    public void TheSlaveEmancipationGuard_IsAFieldCancel_ThatOnlyJudgesTheEmancipateValue()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Syncing/Game/SyncFields.cs")));

        text.Should().Contain("SlaveInteractionModeDefOf.Emancipate&&SitterGuard.Refuses(");
    }

    [Test]
    public void TheDropGuard_JudgesTheMapOfTheCommand_NotTheViewersMap()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Factions/SitterGuard.cs")));

        text.Should().Contain("AsyncTimeComp.executingCmdMap");
        text.Should().Contain("MapRouting.OwnerOf(");
    }

    [Test]
    public void TheGuardsThatCouldBeMissing_AreRecorded_ForTheOwnersSignal()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Factions/SitterGuard.cs")));

        text.Should().Contain("publicstaticboolActive");
        text.Should().Contain("publicstaticvoidNoteMissing(");
        text.Should().Contain("publicstaticIReadOnlyList<string>MissingGuards");
    }

    [Test]
    public void EveryGuardThatDoesWorkFirst_ReturnsOnAnEmptyTableBeforeReadingAnythingElse()
    {
        var path = Squash(ClientSource.Method("Factions/SitterCaravanPath.cs", "SitterCaravanPath", "Prefix").Body!.Statements[0].ToString());
        path.Should().Be("if(!SitterGuard.Active)returntrue;");

        var dialog = Squash(ClientSource.Method("Factions/SitterDialogOptions.cs", "SitterDialogOptions", "Refuses").Body!.Statements[0].ToString());
        dialog.Should().Be("if(!SitterGuard.Active)returnfalse;");

        var launch = Squash(ClientSource.Method("Persistent/PodGiftPatches.cs", "GiftLaunchInCommand", "SitterLaunchRefused").Body!.Statements[0].ToString());
        launch.Should().Be("if(!SitterGuard.Active)returnfalse;");
    }

    [Test]
    public void ThePredicateOfAFlag_IsOnlyReadAfterTheTableIsKnownNonEmpty()
    {
        // RefusedForSitters calls the predicate only when the flag is set, and the handler asks SitterGuard.Refuses last
        var handler = Squash(ClientSource.Method(Handler, "SyncMethod", "Handle").ToString());
        handler.Should().Contain("refusedForSitters&&SitterGuard.Active&&(refusedForSittersWhen==null||refusedForSittersWhen(args))&&SitterGuard.Refuses(ToString())");
    }

    // ---- the pure launch rule ----

    [TestCase(SitterRules.LaunchTarget.Other, false, false)]
    [TestCase(SitterRules.LaunchTarget.Other, true, false)]
    [TestCase(SitterRules.LaunchTarget.GiveGift, false, true)]
    [TestCase(SitterRules.LaunchTarget.AttackSettlement, false, true)]
    [TestCase(SitterRules.LaunchTarget.GiveToCaravan, false, false)]
    [TestCase(SitterRules.LaunchTarget.GiveToCaravan, true, true)]
    [TestCase(SitterRules.LaunchTarget.LandOnMap, false, false)]
    [TestCase(SitterRules.LaunchTarget.LandOnMap, true, true)]
    public void ALaunch_IsRefusedForGiftsAndAttacks_AndForALandingOnAnotherColony(SitterRules.LaunchTarget target, bool another, bool refused) =>
        SitterRules.RefusesLaunch(target, another).Should().Be(refused);

    // A shuttle's landing is an attack when it lands at a settlement of another faction than the sender's colony, and
    // otherwise a landing on a map (refused when that map is another colony's)
    [TestCase(true, SitterRules.LaunchTarget.AttackSettlement)]
    [TestCase(false, SitterRules.LaunchTarget.LandOnMap)]
    public void AShuttleLanding_IsAnAttackAtAnotherFactionsSettlement_AndALandingOtherwise(bool atAnotherFactionsSettlement,
        SitterRules.LaunchTarget expected) =>
        SitterRules.TransportShipTarget(atAnotherFactionsSettlement).Should().Be(expected);

    [TestCase(true, false, true)]
    [TestCase(false, false, false)]
    [TestCase(false, true, true)]
    public void AShuttleLanding_IsRefusedForAnAttackAndForAnotherColonysMap_OnlyThen(bool atAnotherFactionsSettlement,
        bool onAnotherColonysMap, bool refused) =>
        SitterRules.RefusesLaunch(SitterRules.TransportShipTarget(atAnotherFactionsSettlement), onAnotherColonysMap)
            .Should().Be(refused);

    [Test]
    public void TheLaunchRule_JudgesTheShuttleArrivalAction_ByTheSettlementAndTheMapOwner()
    {
        var text = Squash(LaunchRuleSource());

        text.Should().Contain("caseTransportersArrivalAction_TransportShipship:");
        text.Should().Contain("SitterRules.TransportShipTarget(");
        text.Should().Contain("ship.mapParentisSettlementsettlement&&settlement.Faction!=sender");
    }

    private static string LaunchRuleSource() =>
        ClientSource.Method("Persistent/PodGiftPatches.cs", "GiftLaunchInCommand", "SitterLaunchRefused").ToString();

    [Test]
    public void TheSendLoadedShuttleLambda_IsRefusedForASitter()
    {
        var statements = FlaggedStatements(Delegates);

        statements.Should().Contain(s => s.Contains("typeof(ShipJob_Wait)") && s.Contains("nameof(ShipJob_Wait.GetJobGizmos),1)"),
            "Send loaded shuttle moves the cargo and the people away for good");
        statements.Should().NotContain(s => s.Contains("nameof(ShipJob_Wait.GetJobGizmos),0)"), "dismiss only unloads");
        SitterRules.RefusedNames.Should().Contain("ShipJob_Wait.GetJobGizmos");
    }

    [Test]
    public void TheCaravanOfAGiftLaunch_IsReadFromATypedFieldResolvedAtStartup_AndAMissingFieldIsLoudAndRecorded()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Persistent/PodGiftPatches.cs")));

        text.Should().NotContain("Traverse.Create(action).Field(\"caravan\")", "a silent lookup by name fails open without a trace");
        text.Should().Contain("AccessTools.Field(typeof(TransportersArrivalAction_GiveToCaravan),\"caravan\")");
        text.Should().Contain("SitterGuard.NoteMissing(\"TransportersArrivalAction_GiveToCaravan.caravan\")");
        text.Should().Contain("Log.Error($\"Sitterguard"+"TransportersArrivalAction_GiveToCaravan.caravan");
        Squash(File.ReadAllText(ClientSource.File(Delegates))).Should().Contain("GiftLaunchInCommand.ResolveSitterFields();");
        // fail closed: a field that is not found counts as another colony's caravan (the pure rule is SitterRulesTest's)
        text.Should().Contain("another=SitterRules.GiveToCaravanIsAnotherColonys(giveToCaravanField!=null,");
        text.Should().NotContain("A sitter can still give pods to another colony's caravan");
    }

    [Test]
    public void TheRefusedList_NamesTheNewPathsOfTheAudit()
    {
        SitterRules.RefusedNames.Should().Contain([
            "TradeRequestComp.Fulfill", "ChoiceLetter_RansomDemand.Choices", "PawnChangeRelationGizmo.SetRelation",
            "Pawn_GuestTracker.SetExclusiveInteraction", "Pawn_GuestTracker.slaveInteractionMode",
            "ITab_Pawn_Gear.InterfaceDrop", "IncidentWorker_CaravanDemand.ActionGive",
            "FactionDialogMaker.RequestAICoreQuest", "Caravan_PathFollower.StartPath"
        ]);
    }

    // ---- the gravship launch ----

    [Test]
    public void TheGravshipLaunch_IsRefusedAtTheRitualStart_AndAtBothCommitPoints_ButTheCancelsAndTheLandingStayOpen()
    {
        var statements = FlaggedStatements(Delegates);

        // lambda 5 of the destination picker launches to the confirmed tile; lambda 4 cancels the picker
        statements.Should().Contain(s => s.Contains("nameof(CompPilotConsole.StartChoosingDestination_NewTemp),5)"));
        statements.Should().NotContain(s => s.Contains("nameof(CompPilotConsole.StartChoosingDestination_NewTemp),4)"), "cancel stays open");
        // lambda 0 of the ritual outcome confirms the pre-launch dialog; lambda 4 of the pre-launch confirmation cancels it
        statements.Should().Contain(s => s.Contains("nameof(RitualOutcomeEffectWorker_GravshipLaunch.Apply),0)"));
        statements.Should().NotContain(s => s.Contains("GravshipUtility") || s.Contains("WorldComponent_GravshipController"));
        SitterRules.RefusedNames.Should().Contain(["CompPilotConsole.StartChoosingDestination_NewTemp",
            "RitualOutcomeEffectWorker_GravshipLaunch.Apply", "RitualSession.Start"]);
        SitterRules.RefusedNames.Should().NotContain(["WorldComponent_GravshipController.PlaceGravship",
            "WorldComponent_GravshipController.AbortLanding", "ShipUtility.StartupHibernatingParts"]);
    }

    [Test]
    public void TheRitualStart_RefusesAGravshipRitualForASitter_AfterTheUnsafeCheck_AndLeavesTheSessionAndTheRitualUntouched()
    {
        var body = ClientSource.Method("Persistent/RitualSession.cs", "RitualSession", "Start").Body!.Statements
            .Select(s => Squash(s.ToString())).ToList();

        var unsafeCheck = body.FindIndex(s => s.StartsWith("if(data.isGravshipRitual&&!UnsafeActions.Allowed)"));
        var refusal = body.FindIndex(s => s.Contains("SitterGuard.Refuses(\"Gravshiplaunch\")"));
        var prepare = body.FindIndex(s => s.StartsWith("if(data.isGravshipRitual){") && s.Contains("forceVisitorsToLeave"));
        var action = body.FindIndex(s => s.StartsWith("if(data.action!=null"));

        unsafeCheck.Should().BeGreaterThanOrEqualTo(0);
        refusal.Should().BeGreaterThan(unsafeCheck);
        refusal.Should().BeLessThan(prepare, "a refused start changes no ritual setting");
        refusal.Should().BeLessThan(action, "a refused start does not run the ritual action");
        // it consumes nothing: no Remove, so the owner's ritual setup survives; the sitter can still cancel the session
        body[refusal].Should().Be("if(data.isGravshipRitual&&SitterGuard.Refuses(\"Gravshiplaunch\"))return;");
    }

    // ---- loading a quest shuttle (M1) ----

    [Test]
    public void TheQuestShuttleLoad_IsRefusedAtTheLoadingAccept_TheAutoloadToggle_AndTheBoardingOrder()
    {
        // the accept starts the loading, after the session owner check and before the loading is touched
        var accept = ClientSource.Method("Persistent/TransporterLoadingSession.cs", "TransporterLoading", "TryAccept").Body!.Statements
            .Select(s => Squash(s.ToString())).ToList();
        accept[0].Should().StartWith("if(!SessionIssuer.Allows(this))");
        accept[1].Should().Be("if(SitterShuttles.LoadingRefused(transporters))return;");

        // the toggle is refused whole: the game offers it for a quest shuttle only (CompShuttle.Autoloadable is false for the player's own)
        FlaggedStatements(Delegates).Should().Contain(s => s.Contains("typeof(CompShuttle)") && s.Contains("nameof(CompShuttle.CompGetGizmosExtra),1)"));

        // the boarding order: the job is judged by its definition and target, only for a sitter
        FlaggedStatements(Methods).Should().Contain(s => s.Contains("nameof(Pawn_JobTracker.TryTakeOrderedJob)") &&
                                                         s.Contains("RefusedForSitters(args=>SitterShuttles.BoardingRefused(args))"));
        SitterRules.RefusedNames.Should().Contain(["TransporterLoading.TryAccept", "CompShuttle.CompGetGizmosExtra",
            "Pawn_JobTracker.TryTakeOrderedJob"]);
    }

    // ---- royal permits on another colony's map (M4) ----

    [Test]
    public void TheRoyalPermits_AreRefusedForASitter_WhenTheirMapIsAnotherColonys_ByTheLoopThatRegistersThem()
    {
        var loop = ClientSource.Root(Methods).DescendantNodes().OfType<ForEachStatementSyntax>()
            .Single(l => Squash(l.ToString()).Contains("Sync.RegisterSyncMethod(method);") && Squash(l.ToString()).Contains("CompTargetable"));
        var text = Squash(loop.ToString());

        // only the permit workers (an orbital strike, military aid, laborers, resources, a shuttle); the other targeting sources are untouched
        text.Should().Contain("if(typeof(RoyalTitlePermitWorker_Targeted).IsAssignableFrom(method.DeclaringType))sync.RefusedForSitters(_=>SitterGuard.IsOnAnotherColonysMap());");
        SitterRules.RefusedNames.Should().Contain("ITargetingSource.OrderForceTarget");
    }
}
