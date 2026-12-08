using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// D7: the registry of everything a colony sitter must not do with goods or people. It scans the client source, as syntax,
/// for these registrations: <c>SyncMethod.Register/Lambda/LambdaInGetter/LocalFunc</c>, <c>SyncDelegate.Lambda/LambdaInGetter/
/// LocalFunc</c>, the <c>[SyncMethod]</c> attribute, <c>Sync.Field/Fields</c> (named by the last <c>nameof</c>), the
/// <c>SyncActions</c> world-object caravan menus (<c>PatchAll(nameof(...))</c>) and <c>Sync.RegisterSyncMethod(method)</c> made
/// in a loop (named by the first <c>nameof</c> in the declaration of the collection the loop walks). A registration whose
/// name or trailing comment suggests that goods or people leave the colony, or whose name is on the keyword-free list below
/// (names that carry no keyword but matter), must be either refused for a sitter (it carries <c>RefusedForSitters</c>, or its
/// name is in <see cref="SitterRules.RefusedNames"/> with a guard of its own) or on the allow list with a one-line reason.
/// So is every arrival action of the game the client names or the pinned list of the game's own.
/// A new registration that matches and is neither fails here: decide it. What it does NOT see: a registration made by a form
/// not listed (another mod's, or by a name built from strings), and a <c>GetGizmos</c> or <c>CompGetGizmosExtra</c> lambda
/// whose comment carries no keyword: that net depends on the words of the comment, and a match can still be waved through
/// with a wrong reason, so the allow list is reviewed, not trusted.
/// </summary>
[TestFixture]
public class SitterRegistryTest
{
    // What suggests that goods or people leave: the name of the registration (type and method) and its trailing comment.
    private static readonly Regex Suggests = new(
        "launch|send|give|gift|trade|release|banish|abandon|transport|caravan|shuttle|ransom|tribute|emancipat|fulfill|" +
        "settle|attack|surrender|hand ?over|deliver|sell|sacrific|export|donat|offer|ship|pod",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Names that carry no keyword of Suggests but matter: each must be decided like a match.
    private static readonly string[] KeywordFree =
    [
        "Quest.Accept",
        "Pawn_JobTracker.TryTakeOrderedJob",
        "DesignationManager.AddDesignation",
        "WorldObject.GetFloatMenuOptions",
        "ITargetingSource.OrderForceTarget",
        "Pawn_GuestTracker.slaveInteractionMode"
    ];

    private sealed record Registration(string Key, string BaseKey, string File, string Comment, bool Flagged, bool DebugOnly);

    private static readonly string[] RegisterCalls = ["Register", "Lambda", "LambdaInGetter", "LocalFunc"];

    private static string ClientDir()
    {
        var any = ClientSource.File("Syncing/Game/SyncMethods.cs");
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(any)!, "..", ".."));
    }

    private static string CommentOf(StatementSyntax statement) =>
        string.Join(" ", statement.GetTrailingTrivia().Where(x => x.IsKind(SyntaxKind.SingleLineCommentTrivia))
            .Select(x => x.ToString().TrimStart('/', ' ')));

    // The whole text of a nameof (Type.Member), or null when the expression is not a nameof
    private static string? NameOfText(ExpressionSyntax e) =>
        e is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } } n
            ? n.ArgumentList.Arguments[0].Expression.ToString()
            : null;

    private static string? NameOf(ExpressionSyntax e) => e switch
    {
        InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } } n =>
            n.ArgumentList.Arguments[0].Expression.ToString().Split('.').Last(),
        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression) => l.Token.ValueText,
        _ => null
    };

    private static List<Registration> Registrations()
    {
        var result = new List<Registration>();
        foreach (var path in Directory.EnumerateFiles(ClientDir(), "*.cs", SearchOption.AllDirectories))
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;

            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
            var file = Path.GetRelativePath(ClientDir(), path).Replace('\\', '/');

            foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner } access) continue;
                var callee = access.Name.Identifier.Text;
                var statementOfCall = call.Ancestors().OfType<StatementSyntax>().FirstOrDefault();

                // Sync.Field(type, path..., nameof(Type.field)) and Sync.Fields(type, path, nameof(..), nameof(..), ...)
                if (owner.Identifier.Text == "Sync" && callee is "Field" or "Fields" && statementOfCall != null)
                {
                    var fieldArgs = call.ArgumentList.Arguments;
                    var named = callee == "Field" ? fieldArgs.Skip(fieldArgs.Count - 1) : fieldArgs.Skip(2);
                    foreach (var name in named.Select(a => NameOfText(a.Expression)).Where(n => n != null))
                        result.Add(new Registration(name!, name!, file, CommentOf(statementOfCall), false, false));
                    continue;
                }

                // the world-object caravan menus: SyncActions registers WorldObject.GetFloatMenuOptions by PatchAll(nameof(..))
                if (callee == "PatchAll" && call.ArgumentList.Arguments.Count == 1 && statementOfCall != null &&
                    NameOfText(call.ArgumentList.Arguments[0].Expression) is { } patched)
                {
                    result.Add(new Registration(patched, patched, file, CommentOf(statementOfCall), false, false));
                    continue;
                }

                // Sync.RegisterSyncMethod(method) made in a loop: named by the nameof in the declaration of what the loop walks
                if (owner.Identifier.Text == "Sync" && callee == "RegisterSyncMethod" &&
                    call.ArgumentList.Arguments is [{ Expression: IdentifierNameSyntax }, ..] && statementOfCall != null &&
                    call.Ancestors().OfType<ForEachStatementSyntax>().Any())
                {
                    var loop = call.Ancestors().OfType<ForEachStatementSyntax>().FirstOrDefault();
                    var collection = (loop?.Expression as IdentifierNameSyntax)?.Identifier.Text;
                    var declaration = loop?.Ancestors().OfType<BlockSyntax>()
                        .SelectMany(b => b.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                        .FirstOrDefault(v => v.Identifier.Text == collection);
                    var loopName = declaration?.Initializer == null ? null
                        : declaration.Initializer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                            .Select(i => NameOfText(i)).FirstOrDefault(n => n != null);
                    var loopKey = loopName ?? $"<unnamed loop registration in {file}>";
                    result.Add(new Registration(loopKey, loopKey, file, CommentOf(statementOfCall),
                        loop != null && loop.ToString().Contains("RefusedForSitters"), false));
                    continue;
                }

                if (owner.Identifier.Text is not ("SyncMethod" or "SyncDelegate")) continue;
                if (!RegisterCalls.Contains(access.Name.Identifier.Text)) continue;

                var args = call.ArgumentList.Arguments;
                if (args.Count < 2 || args[0].Expression is not TypeOfExpressionSyntax type) continue;
                var method = NameOf(args[1].Expression);
                if (method == null) continue;

                var baseKey = $"{type.Type}.{method}";
                var key = baseKey;
                if (access.Name.Identifier.Text is "Lambda" or "LambdaInGetter" &&
                    args.Count > 2 && args[2].Expression is LiteralExpressionSyntax { Token.Value: int ordinal })
                    key += "#" + ordinal;

                var statement = call.Ancestors().OfType<StatementSyntax>().First();
                var statementText = statement.ToString();
                result.Add(new Registration(key, baseKey, file, CommentOf(statement),
                    statementText.Contains("RefusedForSitters") || statementText.Contains("refusedForSitters: true"), statementText.Contains("SetDebugOnly")));
            }

            foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var attribute = method.AttributeLists.SelectMany(l => l.Attributes)
                    .FirstOrDefault(a => a.Name.ToString() is "SyncMethod" or "SyncMethodAttribute");
                if (attribute == null) continue;
                var typeName = method.Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text;
                var key = $"{typeName}.{method.Identifier.Text}";
                result.Add(new Registration(key, key, file, "", false, attribute.ToString().Contains("debugOnly = true")));
            }
        }

        return result;
    }

    // A lambda is refused by its own flag only (another lambda of the same method may be allowed, as dismiss is); a method by
    // its flag or by a name of the refused list that has a guard of its own.
    private static bool IsRefused(Registration r) =>
        r.Flagged || !r.Key.Contains('#') && SitterRules.RefusedNames.Contains(r.BaseKey);

    // The launches that the launch rule of PodGiftPatches judges (SitterLaunchRefused, by the arrival action), by registration.
    private static readonly Dictionary<string, string> ViaLaunchRule = new()
    {
        ["CompLaunchable.TryLaunch"] = "nameof(CompLaunchable.TryLaunch)",
        ["CaravanShuttleUtility.LaunchShuttle"] = "nameof(CaravanShuttleUtility.LaunchShuttle)",
        ["ShipJob_Wait.Launch"] = "typeof(ShipJob_Wait), \"Launch\"",
        ["RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan"] = "nameof(RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan)"
    };

    private static bool IsClassified(Registration r) =>
        IsRefused(r) || r.DebugOnly || ViaLaunchRule.ContainsKey(r.BaseKey) ||
        IsAllowed(r, SitterRegistryAllowList.Registrations);

    private static bool IsAllowed(Registration r, IReadOnlyDictionary<string, string> allow) =>
        allow.ContainsKey(r.Key) || allow.ContainsKey(r.BaseKey + "#*") && r.Key.StartsWith(r.BaseKey + "#") ||
        allow.ContainsKey(r.BaseKey);

    [Test]
    public void EveryRegistrationThatSuggestsGoodsOrPeopleLeaving_IsRefusedForASitter_OrAllowedWithAReason()
    {
        var all = Registrations();
        all.Count.Should().BeGreaterThan(300, "the scan must find the client's registrations");

        var unclassified = all.Where(r => Suggests.IsMatch(r.BaseKey + " " + r.Comment) || KeywordFree.Contains(r.BaseKey))
            .Where(r => !IsClassified(r))
            .Select(r => $"{r.Key} ({r.File}) // {r.Comment}").Distinct().OrderBy(s => s).ToList();

        string.Join("\n", unclassified).Should().BeEmpty(
            "each registration that suggests goods or people leaving is refused for a sitter (RefusedForSitters or a name of " +
            "SitterRules.RefusedNames with its own guard) or goes on SitterRegistryAllowList with a reason");
    }

    [Test]
    public void TheAllowList_NamesOnlyRegistrationsThatExist_AndNoRefusedOne_AndEachHasAReason()
    {
        var all = Registrations();
        var allow = SitterRegistryAllowList.Registrations;

        foreach (var (key, reason) in allow)
        {
            reason.Trim().Length.Should().BeGreaterThan(10, $"{key} needs a one-line reason");
            reason.Should().NotContain("\n", $"{key}: one line");

            var matches = all.Where(r => key.EndsWith("#*") ? r.Key.StartsWith(key[..^1]) : r.Key == key).ToList();
            matches.Should().NotBeEmpty($"{key} is on the allow list but no such registration exists any more");
            matches.Should().OnlyContain(r => !IsRefused(r), $"{key} is allowed but also refused: pick one");
        }
    }

    [Test]
    public void TheLaunchesOfTheLaunchRule_AreReallyPatchedByIt_AndTheRuleJudgesTheArrivalAction()
    {
        var text = string.Concat(File.ReadAllText(ClientSource.File("Persistent/PodGiftPatches.cs")).Where(c => !char.IsWhiteSpace(c)));
        foreach (var (key, pattern) in ViaLaunchRule)
            text.Should().Contain(string.Concat(pattern.Where(c => !char.IsWhiteSpace(c))), $"{key} is judged by the launch rule");

        text.Should().Contain("if(SitterLaunchRefused(arrivalAction))returnfalse;");
        text.Should().Contain("if(GiftLaunchInCommand.SitterLaunchRefused(arrivalAction))returnfalse;");
    }

    [Test]
    public void TheFlaggedRegistrations_AreAllNamedInTheRefusedList()
    {
        // a flag with no name in SitterRules.RefusedNames would never be seen by the other tests
        foreach (var r in Registrations().Where(r => r.Flagged))
            SitterRules.RefusedNames.Should().Contain(r.BaseKey, $"{r.Key} carries RefusedForSitters");
    }

    [Test]
    public void EveryLoopRegistration_IsNamedByTheMethodItRegisters()
    {
        Registrations().Select(r => r.BaseKey).Should().NotContain(k => k.StartsWith("<unnamed"),
            "a Sync.RegisterSyncMethod(method) in a loop must be recognisable by a nameof in the collection's declaration");
    }

    [Test]
    public void TheKeywordFreeNames_AllExist_SoTheListIsNotStale()
    {
        var keys = Registrations().Select(r => r.BaseKey).ToHashSet();

        foreach (var name in KeywordFree)
            keys.Should().Contain(name, $"{name} is on the keyword-free list but no such registration exists any more");
    }

    // ---- arrival actions ----

    private static readonly Regex ArrivalName = new(@"\b(?:Transporters|Caravan)ArrivalAction_\w+", RegexOptions.Compiled);

    private static string LaunchSwitch()
    {
        var method = ClientSource.Method("Persistent/PodGiftPatches.cs", "GiftLaunchInCommand", "SitterLaunchRefused");
        return method.ToString();
    }

    [Test]
    public void EveryArrivalActionOfTheGame_IsRefusedOrAllowedWithAReason_AndARefusedOneIsInTheLaunchRule()
    {
        var arrival = SitterRegistryAllowList.ArrivalActions;

        // the ones the client source names are all decided
        var named = Directory.EnumerateFiles(ClientDir(), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(p => ArrivalName.Matches(File.ReadAllText(p)).Select(m => m.Value)).Distinct().ToList();
        // our own subclass of the game's landing action
        named.Remove("TransportersArrivalAction_LandWithNote");
        named.Should().OnlyContain(n => arrival.ContainsKey(n), "an arrival action the client names must be decided");

        var launch = LaunchSwitch();
        foreach (var (name, entry) in arrival)
        {
            entry.Reason.Trim().Length.Should().BeGreaterThan(10, $"{name} needs a one-line reason");
            if (entry.Refused && name.StartsWith("Caravan"))
                string.Concat(File.ReadAllText(ClientSource.File("Factions/SitterCaravanPath.cs")).Where(c => !char.IsWhiteSpace(c)))
                    .Should().Contain(name, $"{name} is refused where the order is given");
            else if (entry.Refused)
                launch.Should().Contain($"case {name}", $"{name} is refused for a sitter, so the launch rule must judge it");
            else if (name.StartsWith("Transporters"))
                launch.Should().NotContain($"case {name}", $"{name} is allowed, but the launch rule judges it");
        }

        arrival["CaravanArrivalAction_AttackSettlement"].Refused.Should().BeTrue();
        // the three that enter a map are judged by the owner of the map (SitterCaravanPathTest runs the rule)
        foreach (var enters in new[] { "CaravanArrivalAction_Enter", "CaravanArrivalAction_VisitEscapeShip", "CaravanArrivalAction_VisitSite" })
            arrival[enters].Refused.Should().BeTrue($"{enters} enters a map, and another colony's is refused for a sitter");
    }

    [Test]
    public void EveryArrivalActionClassOfTheGameDecompile_IsOnTheList_WhenTheDecompileIsThere()
    {
        var decompile = Environment.GetEnvironmentVariable("MP_GAME_DECOMPILE") ?? "";
        Assume.That(decompile.Length > 0 && Directory.Exists(decompile), "set MP_GAME_DECOMPILE to the game decompile to run this test");

        var found = Directory.EnumerateFiles(decompile, "*ArrivalAction_*.cs", SearchOption.AllDirectories)
            .Select(Path.GetFileNameWithoutExtension).Where(n => ArrivalName.IsMatch(n!)).ToList();
        found.Should().NotBeEmpty();
        found.Should().OnlyContain(n => SitterRegistryAllowList.ArrivalActions.ContainsKey(n!),
            "an arrival action of the game that the list does not know");
    }
}

/// <summary>
/// The decisions of <see cref="SitterRegistryTest"/>: what a colony sitter may still do although the name of the registration
/// suggests that goods or people leave. Keys are <c>Type.Method</c>, <c>Type.Method#ordinal</c> for a lambda (<c>#*</c> for
/// every lambda of the method). One line of reason each.
/// </summary>
internal static class SitterRegistryAllowList
{
    private const string Own = "a session or order of the sitter's own colony: its pawns and goods stay the colony's";
    private const string GravCancel = "cancels a gravship launch the owner began (greyed out unless the server allows unsafe actions); nothing is spent or sent";
    private const string GravPlace = "places or aborts the landing of a gravship the owner already launched; refusing it would strand the ship";
    private const string Setting = "a setting or a map-local order: nothing leaves the colony";

    public static readonly IReadOnlyDictionary<string, string> Registrations = new Dictionary<string, string>
    {
        ["DesignationManager.AddDesignation"] = "adds any designation, among them releasing an animal to the wild: the animal leaves the colony's hands, which is not on the owner's list; reported to the lead, left as it is",
        ["Pawn_HealthTracker.beCarriedByCaravanIfSick"] = "a pawn's own setting whether the caravan carries it when it is sick; nothing leaves",
        ["Quest.Accept"] = "accepting a quest hands nothing over; what a quest asks to be given goes through QuestHandOff.Give, which is refused for a sitter",
        ["WorldObject.GetFloatMenuOptions"] = "the actions of a world object's caravan menu: an attack and entering another colony's map are refused where the order is given (SitterCaravanPath), a gift or a trade opens its own refused command",
        ["Building_OrbitalTradeBeacon.MakeMatchingStockpile"] = "makes a stockpile zone round the beacon; it moves nothing",
        ["Building_PassengerShuttle.GetGizmos#2"] = "fills the shuttle's fuel from the colony's own cargo; the shuttle stays",
        ["Building_PodLauncher.GetGizmos#0"] = "builds a pod on the launcher; nothing leaves until a launch, which the launch rule judges",
        ["Building_PodLauncher.ToggleAutoBuildTransportPods"] = Setting,
        ["Building_TurretGun.OrderAttack"] = Setting,
        ["CancelDialogSplitCaravanCtor.CreateSplittingSession"] = Own,
        ["Caravan_ForageTracker.Forage"] = "the caravan forages food for itself",
        ["Caravan_PathFollower.Paused"] = "pauses or resumes the caravan's walk",
        ["Caravan.GetRefuelGizmo#2"] = "fills the shuttle's fuel from the colony's own cargo; the shuttle stays",
        ["CaravanFormingSession.Cancel"] = Own,
        ["CaravanFormingSession.ChooseRoute"] = Own,
        ["CaravanFormingSession.DebugTryFormCaravanInstantly"] = "dev button of the forming window, which the server gives to the host and admins only",
        ["CaravanFormingSession.Reset"] = Own,
        ["CaravanFormingSession.SetAutoSelectTravelSupplies"] = Own,
        ["CaravanFormingSession.TryFormAndSendCaravan"] = "the new caravan is the colony's own; the pods and shuttles that carry things away are judged at their launch",
        ["CaravanFormingSession.TryReformCaravan"] = Own,
        ["CaravanFormingUtility.LateJoinFormingCaravan"] = Own,
        ["CaravanFormingUtility.RemovePawnFromCaravan"] = Own,
        ["CaravanFormingUtility.StopFormingCaravan"] = Own,
        ["CaravanMergeUtility.TryMergeSelectedCaravans"] = Own,
        ["CaravanSplittingSession.AcceptSplitSession"] = Own,
        ["CaravanSplittingSession.CancelSplittingSession"] = Own,
        ["CaravanSplittingSession.ResetSplittingSession"] = Own,
        ["CaravanVisitUtility.TradeCommand#0"] = "opens a trade session; the deal itself runs in MpTradeSession.TryExecute, which refuses a sitter",
        ["ChoiceLetter_AcceptVisitors.Option_Accept#0"] = "people join the colony; nothing leaves",
        ["ChoiceLetter_AcceptVisitors.Option_RejectWithCharityConfirmation#1"] = "declining a joiner costs the colony nothing",
        ["ChoiceLetter.Option_Reject#0"] = "refusing a ransom demand pays nothing; paying it (ChoiceLetter_RansomDemand.Choices) is refused",
        ["Command_LoadToTransporter.ProcessInput"] = "opens the loading session, which loads nothing; loading a quest shuttle is refused at TransporterLoading.TryAccept, and a launch is judged at the launch",
        ["Command_SetPlantToGrow.ProcessInput#2"] = "chooses what a plant grows; the comment on that line is a note about transporters, not an effect",
        ["CompBiosculpterPod.CompGetGizmosExtra#*"] = "settings and the eject of a biosculpter pod: the occupant stays on the map",
        ["CompChimera.CompGetGizmosExtra#0"] = Setting,
        ["CompGlower.CompGetGizmosExtra#2"] = "a light's colour",
        ["CompGlower.SetGlowColorInternal"] = "a light's colour",
        ["CompInteractableRocketswarmLauncher.TargetLocation#0"] = "orders a turret to fire at a target on the map",
        ["CompLaunchable.CompGetGizmosExtra#3"] = "resets the launch cooldown (a dev button); the launch itself is judged at TryLaunch",
        ["CompPilotConsole.CompGetGizmosExtra#1"] = "dev button (launch instantly), which the server gives to the host and admins only",
        ["CompPilotConsole.StartChoosingDestination_NewTemp#4"] = GravCancel,
        ["CompPowerTrader.CompGetGizmosExtra#0"] = Setting,
        ["CompSendSignalOnCountdown.CompGetGizmosExtra#0"] = Setting,
        ["CompTransporter.CancelLoad"] = "cancels a loading; the goods stay on the map",
        ["DialogFormCaravanCtorPatch.StartFormingCaravan"] = Own,
        ["FactionCreator.SendPawn"] = "stores a freshly made starting pawn for a new colony; no pawn of the sat colony",
        ["FloatMenuOptionProvider_CarryToBiosculpterPod.GetOptionsFor#0"] = "carries a pawn into a pod on the same map",
        ["GravshipUtility.PreLaunchConfirmation#4"] = GravCancel,
        ["ITab_ContentsTransporter.OnDropThing"] = "unloads a transporter on the map",
        ["ITab_ContentsTransporter.OnDropToLoadThing"] = "unloads a transporter on the map",
        ["MpTradeSession.Reset"] = "a trade window operation; the deal itself runs in MpTradeSession.TryExecute, which refuses a sitter",
        ["MpTradeSession.ToggleGiftMode"] = "a trade window operation; the deal itself runs in MpTradeSession.TryExecute, which refuses a sitter",
        ["MultiplayerGameComp.SetVisitLink"] = "the admin switch of the visit link; the server only accepts it from an admin",
        ["Pawn_ConnectionsTracker.GetGizmos#3"] = "returns a pawn to its healing pod on the map",
        ["Pawn_PlayerSettings.GetGizmos#1"] = "releasing animals into the wild is not on the owner's list; reported to the lead, left as it is",
        ["Pawn_PlayerSettings.GetGizmos#2"] = Setting,
        ["Pawn_TrainingTracker.GetGizmos#0"] = Setting,
        ["Pawn_TrainingTracker.GetGizmos#3"] = Setting,
        ["RitualSession.SetGravshipRitualData"] = "sets the ritual's options (visitors, animals, mechs); the start of the ritual is refused for a sitter",
        ["RoyalTitlePermitWorker_DropResources.CallResourcesToCaravan"] = "the resources arrive at the caravan; nothing leaves",
        ["SettleInEmptyTileUtility.SetupCamp#0"] = "a temporary camp of the caravan; the plan allows it",
        ["ShipJob_Wait.GetJobGizmos#0"] = "unloads the shuttle on the map; nothing leaves",
        ["ShipUtility.StartupHibernatingParts"] = "starts the reactor of a ship; the owner check allows only the colony whose map the ship stands on (a sitter on his own colony's map included), and it sends nothing away (the launches are refused)",
        ["TradingWindow.CancelTradeSession"] = "closes a trade window; the deal itself runs in MpTradeSession.TryExecute, which refuses a sitter",
        ["TransporterLoading.DebugTryLoadInstantly"] = "dev button of the loading window, which the server gives to the host and admins only",
        ["TransporterLoading.Remove"] = Own,
        ["TransporterLoading.Reset"] = Own,
        ["WITab_Caravan_Gear.MoveDraggedItemToInventory"] = "moves an item between pawns of one caravan",
        ["WITab_Caravan_Gear.TryEquipDraggedItem"] = "moves an item between pawns of one caravan",
        ["WorldComponent_GravshipController.AbortLanding"] = GravPlace,
        ["WorldComponent_GravshipController.PlaceGravship"] = GravPlace,
    };

    internal sealed record Arrival(bool Refused, string Reason);

    public static readonly IReadOnlyDictionary<string, Arrival> ArrivalActions = new Dictionary<string, Arrival>
    {
        ["TransportersArrivalAction_GiveGift"] = new(true, "pods or a shuttle given to a faction"),
        ["TransportersArrivalAction_AttackSettlement"] = new(true, "pods or a shuttle landing to attack a settlement"),
        ["TransportersArrivalAction_GiveToCaravan"] = new(true, "pods given to another colony's caravan"),
        ["TransportersArrivalAction_LandInSpecificCell"] = new(true, "pods landing on another colony's map"),
        ["TransportersArrivalAction_TransportShip"] = new(true, "a shuttle attacking a settlement or landing on another colony's map"),
        ["TransportersArrivalAction_FormCaravan"] = new(false, "the pods land on an empty tile and become the sitter colony's own caravan"),
        ["TransportersArrivalAction_Trade"] = new(false, "opens a trade session; the deal itself is judged in MpTradeSession.TryExecute"),
        ["TransportersArrivalAction_VisitSettlement"] = new(false, "pods land at a settlement and stay the sitter colony's"),
        ["TransportersArrivalAction_VisitSite"] = new(false, "pods land at a site and stay the sitter colony's"),
        ["TransportersArrivalAction_VisitSpace"] = new(false, "pods land on an orbital map and stay the sitter colony's"),
        ["CaravanArrivalAction_AttackSettlement"] = new(true, "refused where the order is given (SitterCaravanPath), because it attacks in the simulation"),
        ["CaravanArrivalAction_Enter"] = new(true, "refused where the order is given (SitterCaravanPath) when the map is another colony's: on arrival the colony's pawns unload onto it, or the caravan arrives drafted"),
        ["CaravanArrivalAction_OfferGifts"] = new(false, "opens the gift dialog; the click is FactionGiftUtility.OfferGiftsCommand, which is refused"),
        ["CaravanArrivalAction_Trade"] = new(false, "opens a trade session; the deal itself is judged in MpTradeSession.TryExecute"),
        ["CaravanArrivalAction_VisitEscapeShip"] = new(true, "enters the ship's map and unloads there; refused where the order is given when the map is another colony's"),
        ["CaravanArrivalAction_VisitPeaceTalks"] = new(false, "a visit of a quest site; nothing is handed over"),
        ["CaravanArrivalAction_VisitSettlement"] = new(false, "a visit; nothing is handed over (a trade or a gift opens its own refused command)"),
        ["CaravanArrivalAction_VisitSite"] = new(true, "enters the site's map and unloads there; refused where the order is given when the map is another colony's"),
    };
}
