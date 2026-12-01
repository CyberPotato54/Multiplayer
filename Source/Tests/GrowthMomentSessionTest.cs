using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// BIO-1 and BIO-2 (design-dlc-pack 4.1). A growth moment session belongs to the map its child was on when the letter
/// came. The client cannot be referenced from this project, so the fixture compiles the client's
/// GrowthMomentSession.cs with small stand-ins for the game and client types it reads and drives the session the way
/// the map tick, the letter stack and the window do.
/// </summary>
[TestFixture]
public class GrowthMomentSessionTest
{
    private const string SessionFile = "Persistent/GrowthMomentSession.cs";
    private const string SessionType = "Multiplayer.Client.Persistent.GrowthMomentSession";
    private const string WindowType = "Multiplayer.Client.Persistent.GrowthMomentWindow";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheClientsGrowthMomentSession()
    {
        asm = ClientCompile.Compile("GrowthMomentUnderTest", [SessionFile, "Persistent/SessionIssuer.cs"], StandIns);
    }

    [SetUp]
    public void FreshGame() => Probe("Reset");

    // ---- BIO-1: the child leaves the session's map ----

    [Test]
    public void ALoadedSession_KnowsItsMapBeforeTheChildIsSpawned()
    {
        var mapA = NewMap();
        var child = NewChild(null, FactionA());
        var session = LoadedSession(mapA, NewLetter(child));

        Assert.That(Get(session, "Map"), Is.SameAs(mapA));
    }

    [Test]
    public void AChildOffEveryMap_TickRemovesTheSessionWithoutThrowing()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child));
        Assert.That(session, Is.Not.Null);

        // A caravan or a transport pod: the child is on no map at all.
        Set(child, "Map", null);
        Set(child, "MapHeld", null);

        Assert.DoesNotThrow(() => Tick(session!));
        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    [Test]
    public void GetSessionFor_AChildOffEveryMap_ReturnsNullWithoutThrowing()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        Set(child, "Map", null);
        Set(child, "MapHeld", null);

        Assert.DoesNotThrow(() => GetSessionFor(child));

        // The session's map removes it at its next tick; from then on no lookup finds it.
        Tick(session);
        object? found = "not called";
        Assert.DoesNotThrow(() => found = GetSessionFor(child));
        Assert.That(found, Is.Null);
    }

    [Test]
    public void TryAddSession_ForAChildOffEveryMap_AddsNothingWithoutThrowing()
    {
        var mapA = NewMap();
        var child = NewChild(null, FactionA());

        object? added = "not called";
        Assert.DoesNotThrow(() => added = AddSession(NewLetter(child)));
        Assert.That(added, Is.Null);
        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    [Test]
    public void ADeadChild_TickEndsTheSession()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;

        // A dead pawn is despawned and its corpse holds it on the map. The letter is not at its timeout.
        Set(child, "Dead", true);
        Set(child, "Map", null);
        Set(child, "MapHeld", mapA);

        Assert.DoesNotThrow(() => Tick(session));
        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    [Test]
    public void ASessionWhoseLetterDidNotResolve_IsInvalidWithoutThrowing()
    {
        var mapA = NewMap();
        var session = LoadedSession(mapA, null);

        object? valid = "not read";
        Assert.DoesNotThrow(() => valid = Get(session, "IsSessionValid"));
        Assert.That(valid, Is.False);
    }

    // ---- A load: SessionManager drops every session whose IsSessionValid is false right after exposing, before
    // pawns spawn ----

    [Test]
    public void IsSessionValid_RightAfterLoad_DoesNotReadTheChildsMap()
    {
        var mapA = NewMap();
        var child = NewChild(null, FactionA());
        var session = LoadedSession(mapA, NewLetter(child));

        Assert.That(Get(session, "IsSessionValid"), Is.True,
            "a client that loads keeps the session the other clients keep");
    }

    [Test]
    public void AnAwayChild_DoesNotPauseTheMap()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        Set(child, "Map", null);
        Set(child, "MapHeld", null);
        SetMapTicks(mapA, 999);

        Assert.That(Call(session, "IsCurrentlyPausing", mapA), Is.False);
    }

    // ---- A child held on the map without being spawned (growth vat, carried, shuttle): MapHeld ----

    [Test]
    public void AChildInAGrowthVat_KeepsItsSession()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        Set(child, "Map", null);
        Set(child, "MapHeld", mapA);

        Tick(session);
        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1));

        SetMapTicks(mapA, 999);
        Assert.That(Call(session, "IsCurrentlyPausing", mapA), Is.True);
    }

    [Test]
    public void TryAddSession_ForAChildInAVat_CreatesTheSessionOnTheVatsMap()
    {
        var mapA = NewMap();
        var child = NewChild(null, FactionA());
        Set(child, "MapHeld", mapA);

        var session = AddSession(NewLetter(child));

        Assert.That(session, Is.Not.Null);
        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1));
        Assert.That(Get(session!, "Map"), Is.SameAs(mapA));
    }

    [Test]
    public void GetSessionFor_SkipsASessionTheChildLeft()
    {
        var mapA = NewMap();
        var mapB = NewMap();
        var child = NewChild(mapA, FactionA());
        var letter = NewLetter(child);
        AddSession(letter);

        // The child moves to another colony map; mapA has not ticked yet, so its stale session is still there.
        Set(child, "Map", mapB);
        Set(child, "MapHeld", mapB);
        var onB = AddSession(letter);

        Assert.That(onB, Is.Not.Null);
        Assert.That(SessionsOn(mapB), Has.Count.EqualTo(1));
        Assert.That(GetSessionFor(child), Is.SameAs(onB));
    }

    [Test]
    public void ADeadChildStillOnTheMap_EndsTheSession()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var letter = NewLetter(child);
        var session = AddSession(letter)!;
        Set(child, "Dead", true);
        Set(child, "Map", null);
        Set(child, "MapHeld", mapA);

        Tick(session);
        Assert.That(SessionsOn(mapA), Is.Empty);

        Assert.That(AddSession(letter), Is.Null, "a dead child gets no new session");
        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    [Test]
    public void MakingTheChoice_StopsThePauseAndTheNextTickRemovesTheSession()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var letter = NewLetter(child);
        var session = AddSession(letter)!;
        SetMapTicks(mapA, 999);

        // The synced MakeChoices ran on every client; the window's postfix follows it.
        Set(letter, "choiceMade", true);
        CallStatic(WindowType, "MakeChoicesPatch", letter);

        Assert.That(Call(session, "IsCurrentlyPausing", mapA), Is.False);
        Assert.That(Call(session, "GetBlockingWindowOptions", Entry(mapA)), Is.Null);

        Tick(session);
        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    // ---- The child leaves the player factions while on the map (banished, sold to a trader still on the map) ----

    [Test]
    public void ABanishedChildAtTheTimeout_EndsTheSessionAndDoesNotPauseTheMap()
    {
        // Only the child's players get the window, so a session for a child with no faction could never be answered
        // and would pause its map for good.
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        Set(child, "Faction", null);
        SetMapTicks(mapA, 999);

        Assert.That(Call(session, "IsCurrentlyPausing", mapA), Is.False);
        Tick(session);
        Assert.That(SessionsOn(mapA), Is.Empty);
        Assert.That(WindowsAdded(), Is.Empty);
    }

    [Test]
    public void AChildSoldToANonPlayerFactionAtTheTimeout_EndsTheSessionAndDoesNotPauseTheMap()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        Set(child, "Faction", Probe("TraderFaction"));
        SetMapTicks(mapA, 999);

        Assert.That(Call(session, "IsCurrentlyPausing", mapA), Is.False);
        Tick(session);
        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    [Test]
    public void PostClose_NeverTicksTheSession()
    {
        // UI code must not change the simulation. Behaviour alone cannot show this after a1e00595: GetSessionFor only
        // finds active sessions, which a tick does not remove.
        var postClose = ClientSource.Method(SessionFile, "GrowthMomentWindow", "PostClose");
        Assert.That(ClientSource.Calls(postClose).Where(c => c.EndsWith("Tick")), Is.Empty);
    }

    // ---- BIO-2: who gets the window ----

    [Test]
    public void AtTheTimeout_OnlyTheChildsPlayersGetTheWindow()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        SetLocalFaction(FactionB());
        SetMapTicks(mapA, 999);

        Tick(session);

        Assert.That(WindowsAdded(), Is.Empty);
        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1));
    }

    [Test]
    public void AtTheTimeout_TheChildsPlayersGetTheWindow()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        SetLocalFaction(FactionA());
        SetMapTicks(mapA, 999);

        Tick(session);

        Assert.That(WindowsAdded(), Has.Count.EqualTo(1));
    }

    [Test]
    public void AtTheTimeout_TheWindowOpensInsideALocalOnlyScope()
    {
        // The tick opens the window on the child's players' clients only. Opening it can draw Rand or take unique ids,
        // so it runs in LocalOnlyScope (Patches/Seeds.cs), which keeps both local to that client.
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        SetLocalFaction(FactionA());
        SetMapTicks(mapA, 999);

        Tick(session);

        Assert.That(WindowsAdded(), Has.Count.EqualTo(1));
        Assert.That(DepthsAtAdd(), Is.EqualTo(new[] { 1 }), "LocalOnlyScope depth when the window was added");
        Assert.That(ScopeDepth(), Is.EqualTo(0), "the scope is closed after the tick");
    }

    [Test]
    public void TheTick_OpensItsWindowInsideLocalOnlyScope()
    {
        var root = ClientSource.Root(SessionFile);

        var tick = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "Tick" &&
                         m.Ancestors().OfType<TypeDeclarationSyntax>().First().Identifier.Text == "GrowthMomentSession");
        var opens = tick.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "OpenWindow").ToList();
        Assert.That(opens, Is.Not.Empty, "the tick opens the window");
        foreach (var open in opens)
            Assert.That(open.Ancestors().OfType<UsingStatementSyntax>().Any(IsLocalOnlyScope), Is.True,
                $"{open} in GrowthMomentSession.Tick sits in using (LocalOnlyScope.Enter())");

        var issuer = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "OpenSessionWindow");
        Assert.That(issuer.DescendantNodes().OfType<UsingStatementSyntax>()
                .Any(u => IsLocalOnlyScope(u) && u.Statement.ToString().Contains("OpenWindow()")), Is.True,
            "OpenSessionWindow keeps its LocalOnlyScope around the issuer's window");
    }

    [Test]
    public void TheColonistBarOption_IsOnlyForTheChildsPlayers()
    {
        // R-BIO2: a player of faction B visits A's map with a colonist, so the colonist bar shows A's map entry.
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        SetLocalFaction(FactionB());

        Assert.That(Call(session, "GetBlockingWindowOptions", Entry(mapA)), Is.Null);
    }

    [Test]
    public void TheColonistBarOption_ForTheChildsPlayers_OpensTheWindow()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var session = AddSession(NewLetter(child))!;
        SetLocalFaction(FactionA());

        var option = Call(session, "GetBlockingWindowOptions", Entry(mapA));

        Assert.That(option, Is.Not.Null);
        Assert.That(Get(option!, "action"), Is.Not.Null);
    }

    private static bool IsLocalOnlyScope(UsingStatementSyntax statement) =>
        statement.Expression is InvocationExpressionSyntax { Expression: var callee } &&
        callee.ToString() == "LocalOnlyScope.Enter";

    [Test]
    public void TryAddSession_DrawsTheChoicesOnEveryClient()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var letter = NewLetter(child);
        // A client of another faction never opens the window, so only the session can draw the choices there.
        SetLocalFaction(FactionB());

        AddSession(letter);

        Assert.That(Get(letter, "trySetChoicesCalls"), Is.EqualTo(1));
    }

    [Test]
    public void ClosingTheWindow_NeverRemovesTheSession()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var letter = NewLetter(child);
        AddSession(letter);
        var window = NewWindow(letter);
        Set(letter, "choiceMade", true);

        Call(window, "PostClose");

        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1), "only the map tick removes a session");
    }

    [Test]
    public void WithoutAClient_TheLetterPatchAddsNoSession()
    {
        var mapA = NewMap();
        var child = NewChild(mapA, FactionA());
        var letter = NewLetter(child);
        Probe("SetClient", (object?)null);

        CallStatic(WindowType, "ReceiveLetterPatch", letter, 0);

        Assert.That(SessionsOn(mapA), Is.Empty);
    }

    // ---- SEC1 N5: the trait and passion indexes come from another client's command ----

    private object SessionWithChoices(out object letter)
    {
        var mapA = NewMap();
        letter = NewLetter(NewChild(mapA, FactionA()));
        Probe("AddChoices", letter, 2, 3);
        return AddSession(letter)!;
    }

    private void UpdateChoices(object session, int trait, int[]? passions) =>
        Probe("UpdateChoices", session, trait, passions);

    private static List<int> Passions(object session) =>
        ((System.Collections.IEnumerable)Get(session, "passionIndexes")!).Cast<int>().ToList();

    [Test]
    public void OutOfRangeIndexes_AreDropped_AndTheWindowStillOpens()
    {
        var session = SessionWithChoices(out var letter);

        UpdateChoices(session, 99, [0, 7, -3, 2, 0, int.MaxValue]);

        Assert.That(Get(session, "traitIdx"), Is.EqualTo(-1), "an unknown trait is no choice");
        Assert.That(Passions(session), Is.EqualTo(new[] { 0, 2 }), "unknown and repeated passions are left out");
        Assert.That(Get(session, "uiDirty"), Is.EqualTo(true));

        object? window = null;
        Assert.DoesNotThrow(() => window = NewWindow(letter));
        Assert.That(Get(window!, "chosenTrait"), Is.Null);
        var passions = (System.Collections.IList)Get(letter, "passionChoices")!;
        Assert.That(((System.Collections.IEnumerable)Get(window!, "chosenPassions")!).Cast<object>(),
            Is.EqualTo(new[] { passions[0], passions[2] }));
    }

    [TestCase(-5)]
    [TestCase(2)]
    [TestCase(int.MinValue)]
    public void AnUnknownTrait_IsNoChoice(int trait)
    {
        var session = SessionWithChoices(out _);
        UpdateChoices(session, trait, []);
        Assert.That(Get(session, "traitIdx"), Is.EqualTo(-1));
    }

    [TestCase(-2)]
    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(1)]
    public void AKnownTrait_AndNoTrait_AreKept(int trait)
    {
        var session = SessionWithChoices(out _);
        UpdateChoices(session, trait, [1]);
        Assert.That(Get(session, "traitIdx"), Is.EqualTo(trait));
        Assert.That(Passions(session), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void ANullPassionList_IsEmpty()
    {
        var session = SessionWithChoices(out var letter);
        UpdateChoices(session, 0, null);
        Assert.That(Passions(session), Is.Empty);
        Assert.DoesNotThrow(() => NewWindow(letter));
    }

    // A saved session read back with an index its letter does not have (an older build stored it unchecked)
    [Test]
    public void ASavedOutOfRangeIndex_OpensTheWindowWithNoChoice()
    {
        var session = SessionWithChoices(out var letter);
        Set(session, "traitIdx", 5);
        Set(session, "passionIndexes", new List<int> { 9, 1 });

        object? window = null;
        Assert.DoesNotThrow(() => window = NewWindow(letter));
        Assert.That(Get(window!, "chosenTrait"), Is.Null);
        Assert.That(((System.Collections.IEnumerable)Get(window!, "chosenPassions")!).Cast<object>().Count(), Is.EqualTo(1));
    }

    // ---- v0.1.1: a synced command acts only for the child's own faction ----
    // A command runs under its issuer's faction on every client (AsyncTimeComp and AsyncWorldTimeComp push
    // cmd.GetFaction(), which the server takes from the sending player). A modified client can send the synced
    // methods directly, so each one that changes the choices or ends the moment checks that faction itself.

    private void Multifaction(object issuer)
    {
        Probe("SetMultifaction", true);
        Probe("SetIssuer", issuer);
    }

    private List<string> Warnings() => ((System.Collections.IEnumerable)Probe("Warnings")!).Cast<string>().ToList();

    [Test]
    public void UpdateChoices_FromTheChildsFaction_ChangesTheChoices()
    {
        var session = SessionWithChoices(out _);
        Multifaction(FactionA());

        UpdateChoices(session, 1, [0, 2]);

        Assert.That(Get(session, "traitIdx"), Is.EqualTo(1));
        Assert.That(Passions(session), Is.EqualTo(new[] { 0, 2 }));
        Assert.That(Get(session, "uiDirty"), Is.EqualTo(true));
        Assert.That(Warnings(), Is.Empty);
    }

    [Test]
    public void UpdateChoices_FromAnotherPlayerFaction_ChangesNothingAndLogsOnce()
    {
        var session = SessionWithChoices(out _);
        UpdateChoices(session, 0, [1]);
        Set(session, "uiDirty", false);
        Multifaction(FactionB());

        UpdateChoices(session, 1, [0, 2]);

        Assert.That(Get(session, "traitIdx"), Is.EqualTo(0));
        Assert.That(Passions(session), Is.EqualTo(new[] { 1 }));
        Assert.That(Get(session, "uiDirty"), Is.EqualTo(false));
        var warnings = Warnings();
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.Contain("child").And.Contain("12").And.Contain("11"));
    }

    // The command's faction id counts, not Faction.OfPlayer (set to the child's faction here, which would pass).
    // -1 is ScheduledCommand.NoFaction, 99 names no faction, 13 is a raider faction.
    [TestCase(-1)]
    [TestCase(99)]
    [TestCase(13)]
    public void UpdateChoices_FromACommandWithoutAPlayerFaction_ChangesNothingAndLogsOnce(int id)
    {
        var session = SessionWithChoices(out _);
        UpdateChoices(session, 0, [1]);
        Set(session, "uiDirty", false);
        Probe("SetMultifaction", true);
        Probe("SetExecuting", id, FactionA());

        UpdateChoices(session, 1, [0, 2]);

        Assert.That(Get(session, "traitIdx"), Is.EqualTo(0));
        Assert.That(Get(session, "uiDirty"), Is.EqualTo(false));
        var warnings = Warnings();
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.Contain($"faction {id}"));
    }

    [Test]
    public void UpdateChoices_FromTheChildsFaction_ChangesTheChoicesWhenTheAmbientFactionIsAnother()
    {
        var session = SessionWithChoices(out _);
        Probe("SetMultifaction", true);
        Probe("SetExecuting", 11, FactionB());

        UpdateChoices(session, 1, [2]);

        Assert.That(Get(session, "traitIdx"), Is.EqualTo(1));
        Assert.That(Warnings(), Is.Empty);
    }

    [Test]
    public void TheAddSessionCommand_FromACommandWithoutAPlayerFaction_IsRefused()
    {
        var letter = NewLetter(NewChild(NewMap(), FactionA()));
        Probe("SetMultifaction", true);
        Probe("SetExecuting", 99, FactionA());

        Assert.That(CallStatic(SessionType, "RefusesAddSessionCommand", null, new[] { letter }), Is.True);
        Assert.That(Warnings(), Has.Count.EqualTo(1));
    }

    [Test]
    public void UpdateChoices_WithoutMultifaction_ChangesTheChoicesForAnyIssuer()
    {
        var session = SessionWithChoices(out _);
        Probe("SetIssuer", FactionB());

        UpdateChoices(session, 1, [2]);

        Assert.That(Get(session, "traitIdx"), Is.EqualTo(1));
        Assert.That(Passions(session), Is.EqualTo(new[] { 2 }));
        Assert.That(Warnings(), Is.Empty);
    }

    // The letter's MakeChoices is registered in SyncDelegates; its cancel calls RefusesLetterCommand.
    [Test]
    public void TheChoiceCommand_FromTheChildsFaction_Runs()
    {
        var letter = NewLetter(NewChild(NewMap(), FactionA()));
        Multifaction(FactionA());

        Assert.That(CallStatic(SessionType, "RefusesLetterCommand", letter), Is.False);
        Assert.That(Warnings(), Is.Empty);
    }

    [Test]
    public void TheChoiceCommand_FromAnotherPlayerFaction_IsRefusedAndLogsOnce()
    {
        var letter = NewLetter(NewChild(NewMap(), FactionA()));
        Multifaction(FactionB());

        Assert.That(CallStatic(SessionType, "RefusesLetterCommand", letter), Is.True);
        Assert.That(Warnings(), Has.Count.EqualTo(1));
    }

    // SyncMethod.Handle as it runs a TryAddSession command: the cancel first, the method only when it passes
    private object? AddSessionByCommand(object letter) =>
        (bool)CallStatic(SessionType, "RefusesAddSessionCommand", null, new[] { letter })!
            ? null
            : AddSession(letter);

    [Test]
    public void AForgedAddSessionCommand_FromAnotherPlayerFaction_AddsNoSessionAndLogsOnce()
    {
        var mapA = NewMap();
        var letter = NewLetter(NewChild(mapA, FactionA()));
        Multifaction(FactionB());

        AddSessionByCommand(letter);

        Assert.That(SessionsOn(mapA), Is.Empty);
        Assert.That(Warnings(), Has.Count.EqualTo(1));
    }

    [Test]
    public void AnAddSessionCommand_FromTheChildsFaction_AddsTheSession()
    {
        var mapA = NewMap();
        var letter = NewLetter(NewChild(mapA, FactionA()));
        Multifaction(FactionA());

        AddSessionByCommand(letter);

        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1));
        Assert.That(Warnings(), Is.Empty);
    }

    [Test]
    public void TheLetterStacksDirectCall_AddsTheSessionUnderAnyTickingContext()
    {
        // In the simulation no command executes and Faction.OfPlayer is the ticking context. The direct call has no cancel.
        var mapA = NewMap();
        var letter = NewLetter(NewChild(mapA, FactionA()));
        Probe("SetMultifaction", true);
        Probe("SetTicking", FactionB());

        CallStatic(WindowType, "ReceiveLetterPatch", letter, 0);

        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1));
        Assert.That(Warnings(), Is.Empty);
    }

    [Test]
    public void TheChoiceCommand_WithoutMultifaction_RunsForAnyIssuer()
    {
        var letter = NewLetter(NewChild(NewMap(), FactionA()));
        Probe("SetIssuer", FactionB());

        Assert.That(CallStatic(SessionType, "RefusesLetterCommand", letter), Is.False);
        Assert.That(Warnings(), Is.Empty);
    }

    [Test]
    public void OpenSessionWindow_FromAnotherPlayerFaction_AddsNoSessionAndLogsOnce()
    {
        var mapA = NewMap();
        var letter = NewLetter(NewChild(mapA, FactionA()));
        Multifaction(FactionB());

        CallStatic(WindowType, "OpenSessionWindow", letter);

        Assert.That(SessionsOn(mapA), Is.Empty);
        Assert.That(Warnings(), Has.Count.EqualTo(1));
    }

    [Test]
    public void OpenSessionWindow_FromTheChildsFaction_AddsTheSession()
    {
        var mapA = NewMap();
        var letter = NewLetter(NewChild(mapA, FactionA()));
        Multifaction(FactionA());

        CallStatic(WindowType, "OpenSessionWindow", letter);

        Assert.That(SessionsOn(mapA), Has.Count.EqualTo(1));
        Assert.That(Warnings(), Is.Empty);
    }

    private static readonly string[] GrowthTypes =
        ["ChoiceLetter_GrowthMoment", "Dialog_GrowthMomentChoices", "GrowthMomentSession", "GrowthMomentWindow"];

    private static bool IsSyncAttribute(AttributeSyntax a) => a.Name.ToString() is "SyncMethod" or "SyncField";

    [Test]
    public void EverySyncedEntryPoint_GoesThroughTheIssuerCheck()
    {
        // The session file: every [SyncMethod] and [SyncField] member
        var root = ClientSource.Root(SessionFile);
        var fields = root.DescendantNodes().OfType<MemberDeclarationSyntax>()
            .Where(m => m is FieldDeclarationSyntax or PropertyDeclarationSyntax)
            .Where(m => m.AttributeLists.SelectMany(l => l.Attributes).Any(IsSyncAttribute)).ToList();
        Assert.That(fields, Is.Empty, "a synced field on the growth moment needs the issuer check");

        var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.AttributeLists.SelectMany(l => l.Attributes).Any(IsSyncAttribute)).ToList();
        Assert.That(methods.Select(m => m.Identifier.Text),
            Is.EquivalentTo(new[] { "UpdateChoices", "OpenSessionWindow" }));

        foreach (var method in methods)
        {
            var first = method.Body!.Statements.First();
            Assert.That(first is IfStatementSyntax { Condition: PrefixUnaryExpressionSyntax { Operand: InvocationExpressionSyntax call } } &&
                        call.Expression.ToString().EndsWith("IssuerMayChoose") &&
                        ((IfStatementSyntax)first).Statement is ReturnStatementSyntax, Is.True,
                $"{method.Identifier.Text} starts with if (!IssuerMayChoose(...)) return");
        }

        // Every other client file: no synced method takes or sits in a growth moment type, and every registration on
        // one has the issuer check as its cancel
        var clientDir = Path.GetDirectoryName(ClientSource.File(SessionFile))!;
        clientDir = Path.GetDirectoryName(clientDir)!;
        var registrations = new List<InvocationExpressionSyntax>();
        foreach (var file in Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(clientDir, file).Replace('\\', '/');
            if (relative == SessionFile || relative.StartsWith("obj/") || relative.StartsWith("bin/")) continue;
            var fileRoot = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();

            var synced = fileRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.AttributeLists.SelectMany(l => l.Attributes).Any(IsSyncAttribute))
                .Where(m => m.ParameterList.Parameters.Any(p => GrowthTypes.Contains(p.Type?.ToString())) ||
                            m.Ancestors().OfType<TypeDeclarationSyntax>().Any(t => GrowthTypes.Contains(t.Identifier.Text)));
            Assert.That(synced.Select(m => $"{relative}: {m.Identifier.Text}"), Is.Empty);

            registrations.AddRange(fileRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(i => i.Expression.ToString().StartsWith("SyncMethod.") || i.Expression.ToString().StartsWith("SyncDelegate.") ||
                            i.Expression.ToString().StartsWith("Sync.") || i.Expression.ToString().StartsWith("MpSync"))
                .Where(i => i.ArgumentList.Arguments.Any(a => GrowthTypes.Any(t => a.ToString() == $"typeof({t})"))));
        }

        const string makeChoices =
            "SyncMethod.Register(typeof(ChoiceLetter_GrowthMoment), nameof(ChoiceLetter_GrowthMoment.MakeChoices))";
        const string addSession =
            "SyncMethod.Register(typeof(GrowthMomentSession), nameof(GrowthMomentSession.TryAddSession))";
        Assert.That(registrations.Select(r => r.ToString()), Is.EquivalentTo(new[] { makeChoices, addSession }));

        // TryAddSession: Register(...).CancelIf(RefusesAddSessionCommand)
        var add = registrations.Single(r => r.ToString() == addSession);
        var cancel = (add.Parent as MemberAccessExpressionSyntax)?.Parent as InvocationExpressionSyntax;
        Assert.That(cancel?.Expression.ToString(), Does.EndWith(".CancelIf"));
        Assert.That(cancel!.ArgumentList.Arguments.Single().ToString(),
            Is.EqualTo("GrowthMomentSession.RefusesAddSessionCommand"));

        // MakeChoices: LetterChoice(Register(...), refuse: RefusesLetterCommand)
        var guard = registrations.Single(r => r.ToString() == makeChoices).Parent?.Parent?.Parent as InvocationExpressionSyntax;
        Assert.That(guard?.Expression.ToString(), Is.EqualTo("LetterChoice"));
        Assert.That(guard!.ArgumentList.Arguments.Select(a => a.ToString()),
            Does.Contain("refuse: GrowthMomentSession.RefusesLetterCommand"));

        var letterChoice = string.Concat(ClientSource.Method("Syncing/Game/SyncDelegates.cs", "SyncDelegates", "LetterChoice")
            .ToString().Where(c => !char.IsWhiteSpace(c)));
        Assert.That(letterChoice,
            Does.Contain("sync.CancelIf((target,_)=>LetterAnswers.IsAnswered(target)||refuse!=null&&refuse(target));"));
    }

    // ---- Driving the compiled session ----

    private object NewMap() => Probe("NewMap")!;
    private object FactionA() => Probe("FactionA")!;
    private object FactionB() => Probe("FactionB")!;
    private object NewChild(object? map, object faction) => Probe("NewChild", map, faction)!;
    private object NewLetter(object child) => Probe("NewLetter", child)!;
    private void SetLocalFaction(object faction) => Probe("SetLocalFaction", faction);
    private void SetMapTicks(object map, int ticks) => Probe("SetMapTicks", map, ticks);
    private List<object> WindowsAdded() => ((System.Collections.IEnumerable)Probe("WindowsAdded")!).Cast<object>().ToList();
    private List<int> DepthsAtAdd() => ((System.Collections.IEnumerable)Probe("DepthsAtAdd")!).Cast<int>().ToList();
    private int ScopeDepth() => (int)Probe("ScopeDepth")!;

    private List<object> SessionsOn(object map) =>
        ((System.Collections.IEnumerable)Probe("SessionsOn", map)!).Cast<object>().ToList();

    // The letter stack and the synced OpenSessionWindow add a session through the static TryAddSession.
    private object? AddSession(object letter) => CallStatic(SessionType, "TryAddSession", letter);

    private object? GetSessionFor(object child) => CallStatic(SessionType, "GetSessionFor", child);

    // The loader builds a saved session with its map's constructor argument and then resolves the letter reference.
    private object LoadedSession(object map, object? letter)
    {
        var session = Activator.CreateInstance(asm.GetType(SessionType)!, map)!;
        Set(session, "letter", letter);
        return session;
    }

    private object NewWindow(object letter)
    {
        var text = Get(letter, "text");
        return Unwrap(() => Activator.CreateInstance(asm.GetType(WindowType)!, text, letter))!;
    }

    private void Tick(object session) => Call(session, "Tick");

    // A colonist bar entry for a map (RimWorld.ColonistBar.Entry, a struct).
    private object Entry(object map)
    {
        var entry = Activator.CreateInstance(asm.GetType("RimWorld.ColonistBar+Entry")!)!;
        Set(entry, "map", map);
        return entry;
    }

    private object? Probe(string method, params object?[] args) => CallStatic("Probe.World", method, args);

    private object? CallStatic(string type, string method, params object?[] args)
    {
        var info = asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(info, Is.Not.Null, $"{type}.{method}");
        return Unwrap(() => info!.Invoke(null, args));
    }

    private static object? Call(object target, string method, params object?[] args)
    {
        var info = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(info, Is.Not.Null, $"{target.GetType().Name}.{method}");
        return Unwrap(() => info!.Invoke(target, args));
    }

    private static object? Get(object target, string member)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetField(member, flags | BindingFlags.DeclaredOnly) is { } field) return field.GetValue(target);
            if (type.GetProperty(member, flags | BindingFlags.DeclaredOnly) is { } property)
                return Unwrap(() => property.GetValue(target));
        }

        Assert.Fail($"{target.GetType().Name} has no member {member}");
        return null;
    }

    private static void Set(object target, string field, object? value)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetField(field, flags) is not { } info) continue;
            info.SetValue(target, value);
            return;
        }

        Assert.Fail($"{target.GetType().Name} has no field {field}");
    }

    // Reflection wraps what the client code throws; rethrow the original so a failure names it.
    private static object? Unwrap(Func<object?> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException e) when (e.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    // Stand-ins for the game, the Multiplayer API and the client types GrowthMomentSession.cs reads, with the members
    // it uses, and a probe. They compile both the file at f1efeada and the file after the #996 picks. MpComp and
    // AsyncTime look the comp up by map as the client's Util/Extensions.cs does, so a null map gives a null comp.
    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Multiplayer.API
        {
            [AttributeUsage(AttributeTargets.Method)]
            public class SyncMethodAttribute : Attribute { }

            public interface ITickingSession { void Tick(); }

            public abstract class Session
            {
                public int SessionId;
                public virtual Verse.Map Map => null;
                public virtual bool IsSessionValid => true;
                public virtual bool IsCurrentlyPausing(Verse.Map map) => false;
                public virtual Verse.FloatMenuOption GetBlockingWindowOptions(RimWorld.ColonistBar.Entry entry) => null;
                public virtual void PostAddSession() { }
                public virtual void PostRemoveSession() { }
            }

            public abstract class ExposableSession : Session
            {
                protected ExposableSession(Verse.Map map) { }
                public virtual void ExposeData() { }
            }
        }

        namespace UnityEngine
        {
            public struct Rect { }
        }

        namespace Verse
        {
            public class Map { }

            public class Name { public string ToStringShort => "child"; }

            public class Pawn
            {
                public Map Map;
                public Map MapHeld;
                public bool Dead;
                public bool Destroyed;
                public RimWorld.Faction Faction;
                public Name Name = new Name();
            }

            public struct TaggedString
            {
                public string raw;
                public TaggedString(string raw) { this.raw = raw; }
                public static implicit operator string(TaggedString t) => t.raw;
                public static implicit operator TaggedString(string s) => new TaggedString(s);
            }

            public class FloatMenuOption
            {
                public string Label;
                public Action action;
                public FloatMenuOption(string label, Action action) { Label = label; this.action = action; }
            }

            public class Window
            {
                public virtual void DoWindowContents(UnityEngine.Rect inRect) { }
                public virtual void PostClose() { }
                public void Close() { }
            }

            public class WindowStack
            {
                public List<Window> added = new List<Window>();
                public List<int> depthAtAdd = new List<int>();

                public void Add(Window window)
                {
                    added.Add(window);
                    depthAtAdd.Add(global::Multiplayer.Client.LocalOnlyScope.Depth);
                }
            }

            public static class Find
            {
                public static List<Map> Maps = new List<Map>();
                public static WindowStack WindowStack = new WindowStack();
                public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager();
            }

            public class Letter { public int ID; }

            public class LetterWithTimeout : Letter
            {
                public bool TimeoutActive;
                public int disappearAtTick;
            }

            public class LetterStack
            {
                public void ReceiveLetter(Letter let, string debugInfo = null, int delayTicks = 0, bool playSound = true) { }
            }

            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static List<string> warnings = new List<string>();
                public static void Error(string text) => errors.Add(text);
                public static void Warning(string text) => warnings.Add(text);
            }

            public enum LookMode { Undefined, Value, Deep, Reference }

            public static class Scribe_References
            {
                public static void Look<T>(ref T refee, string label, bool saveDestroyedThings = false) { }
            }

            public static class Scribe_Values
            {
                public static void Look<T>(ref T value, string label, T defaultValue = default, bool forceSave = false) { }
            }

            public static class Scribe_Collections
            {
                public static void Look<T>(ref List<T> list, string label, LookMode lookMode = LookMode.Undefined, params object[] ctorArgs) { }
            }

            public static class StandInExtensions
            {
                public static TaggedString Translate(this string key, params object[] args) => new TaggedString(key);
                public static bool DestroyedOrNull(this Pawn pawn) => pawn == null || pawn.Destroyed;

                public static void CopyToList<T>(this List<T> from, List<T> to)
                {
                    to.Clear();
                    to.AddRange(from);
                }
            }
        }

        namespace RimWorld
        {
            public class Faction
            {
                public string name;
                public int loadID;
                public bool isPlayer = true;
                public bool IsPlayer => isPlayer;

                // The faction a command executes under: AsyncTimeComp and AsyncWorldTimeComp push the issuer's faction
                public static Faction ofPlayer;
                public static Faction OfPlayer => ofPlayer;
            }

            public class FactionManager
            {
                public List<Faction> AllFactionsListForReading = new List<Faction>();
            }

            public class SkillDef { }
            public class Trait { }

            public class ColonistBar
            {
                public struct Entry { public Verse.Map map; }
            }

            public class ChoiceLetter_GrowthMoment : Verse.LetterWithTimeout
            {
                public static Trait NoTrait = new Trait();
                public Verse.Pawn pawn;
                public Verse.TaggedString text;
                public bool choiceMade;
                public List<Trait> traitChoices = new List<Trait>();
                public List<SkillDef> passionChoices = new List<SkillDef>();
                public int trySetChoicesCalls;

                // Vanilla: choiceMade || pawn.DestroyedOrNull()
                public bool ArchiveView => choiceMade || pawn == null || pawn.Destroyed;

                public void TrySetChoices() => trySetChoicesCalls++;
                public void MakeChoices(List<SkillDef> skills, Trait trait) => choiceMade = true;
            }

            public class Dialog_GrowthMomentChoices : Verse.Window
            {
                public ChoiceLetter_GrowthMoment letter;
                public Trait chosenTrait;
                public List<SkillDef> chosenPassions = new List<SkillDef>();

                public Dialog_GrowthMomentChoices(Verse.TaggedString text, ChoiceLetter_GrowthMoment letter) =>
                    this.letter = letter;
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static bool ExecutingCmds;
                public static RimWorld.Faction RealPlayerFaction;
                public static MultiplayerGame game = new MultiplayerGame();
            }

            public class MultiplayerGame
            {
                public List<AsyncTimeComp> asyncTimeComps = new List<AsyncTimeComp>();
                public List<MultiplayerMapComp> mapComps = new List<MultiplayerMapComp>();
                public MultiplayerGameComp gameComp = new MultiplayerGameComp();
            }

            public class MultiplayerGameComp { public bool multifaction; }

            public static class TickPatch { public static bool currentExecutingCmdIssuedBySelf; }

            public struct LocalOnlyScope : IDisposable
            {
                public static int Depth;

                public static LocalOnlyScope Enter()
                {
                    Depth++;
                    return new LocalOnlyScope();
                }

                public void Dispose() => Depth--;
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public class MpPrefix : Attribute
            {
                public MpPrefix(Type type, string method, Type[] argTypes = null) { }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public class MpPostfix : Attribute
            {
                public MpPostfix(Type type, string method, Type[] argTypes = null) { }
            }

            public class MultiplayerMapComp
            {
                public Verse.Map map;
                public global::Multiplayer.Client.Persistent.SessionManager sessionManager =
                    new global::Multiplayer.Client.Persistent.SessionManager();
            }

            public class AsyncTimeComp
            {
                public Verse.Map map;
                public int mapTicks;
            }

            public static class Extensions
            {
                public static AsyncTimeComp AsyncTime(this Verse.Map map) =>
                    Multiplayer.game.asyncTimeComps.FirstOrDefault(c => c.map == map);

                public static MultiplayerMapComp MpComp(this Verse.Map map) =>
                    Multiplayer.game.mapComps.FirstOrDefault(c => c.map == map);
            }
        }

        namespace Multiplayer.Client.Persistent
        {
            public class SessionManager
            {
                public List<global::Multiplayer.API.Session> sessions = new List<global::Multiplayer.API.Session>();

                public bool AddSession(global::Multiplayer.API.Session session)
                {
                    sessions.Add(session);
                    session.PostAddSession();
                    return true;
                }

                public bool RemoveSession(global::Multiplayer.API.Session session)
                {
                    if (!sessions.Remove(session)) return false;
                    session.PostRemoveSession();
                    return true;
                }

                public T GetFirstOfType<T>(Func<T, bool> predicate) where T : global::Multiplayer.API.Session =>
                    sessions.OfType<T>().FirstOrDefault(predicate);
            }
        }

        namespace Probe
        {
            using Mp = global::Multiplayer.Client.Multiplayer;

            public static class World
            {
                public static RimWorld.Faction A = new RimWorld.Faction { name = "A", loadID = 11 };
                public static RimWorld.Faction B = new RimWorld.Faction { name = "B", loadID = 12 };
                public static RimWorld.Faction Raiders = new RimWorld.Faction { name = "raiders", loadID = 13, isPlayer = false };

                public static void Reset()
                {
                    Verse.Find.FactionManager = new RimWorld.FactionManager();
                    Verse.Find.FactionManager.AllFactionsListForReading.AddRange(new[] { A, B, Raiders });
                    global::Multiplayer.Client.Persistent.SessionIssuer.executingFactionId = null;
                    Verse.Find.Maps = new List<Verse.Map>();
                    Verse.Find.WindowStack = new Verse.WindowStack();
                    Verse.Log.errors.Clear();
                    Verse.Log.warnings.Clear();
                    RimWorld.Faction.ofPlayer = A;
                    Mp.Client = new object();
                    Mp.ExecutingCmds = false;
                    Mp.RealPlayerFaction = A;
                    Mp.game = new global::Multiplayer.Client.MultiplayerGame();
                    global::Multiplayer.Client.TickPatch.currentExecutingCmdIssuedBySelf = false;
                    global::Multiplayer.Client.LocalOnlyScope.Depth = 0;
                }

                public static RimWorld.Faction FactionA() => A;
                public static RimWorld.Faction FactionB() => B;
                public static RimWorld.Faction TraderFaction() => new RimWorld.Faction { name = "trader", isPlayer = false };
                public static void SetClient(object client) => Mp.Client = client;
                public static void SetMultifaction(bool on) => Mp.game.gameComp.multifaction = on;

                // A command from this faction is executing. Faction.OfPlayer is the other player faction, so a check that
                // read the ambient faction instead of the command's would get every answer wrong.
                public static void SetIssuer(RimWorld.Faction faction) =>
                    SetExecuting(faction.loadID, faction == A ? B : A);

                public static void SetExecuting(int factionId, RimWorld.Faction ambient)
                {
                    global::Multiplayer.Client.Persistent.SessionIssuer.executingFactionId = factionId;
                    RimWorld.Faction.ofPlayer = ambient;
                }

                // No command is executing: the simulation, with this ticking context
                public static void SetTicking(RimWorld.Faction ambient)
                {
                    global::Multiplayer.Client.Persistent.SessionIssuer.executingFactionId = null;
                    RimWorld.Faction.ofPlayer = ambient;
                }

                public static RimWorld.Faction RaidersFaction() => Raiders;
                public static List<string> Warnings() => Verse.Log.warnings;
                public static void SetLocalFaction(RimWorld.Faction faction) => Mp.RealPlayerFaction = faction;

                public static Verse.Map NewMap()
                {
                    var map = new Verse.Map();
                    Verse.Find.Maps.Add(map);
                    Mp.game.mapComps.Add(new global::Multiplayer.Client.MultiplayerMapComp { map = map });
                    Mp.game.asyncTimeComps.Add(new global::Multiplayer.Client.AsyncTimeComp { map = map });
                    return map;
                }

                public static void SetMapTicks(Verse.Map map, int ticks) =>
                    Mp.game.asyncTimeComps.Single(c => c.map == map).mapTicks = ticks;

                public static Verse.Pawn NewChild(Verse.Map map, RimWorld.Faction faction) =>
                    new Verse.Pawn { Map = map, MapHeld = map, Faction = faction };

                public static RimWorld.ChoiceLetter_GrowthMoment NewLetter(Verse.Pawn child) =>
                    new RimWorld.ChoiceLetter_GrowthMoment { pawn = child, TimeoutActive = true, disappearAtTick = 1000 };

                public static void AddChoices(RimWorld.ChoiceLetter_GrowthMoment letter, int traits, int passions)
                {
                    for (var i = 0; i < traits; i++) letter.traitChoices.Add(new RimWorld.Trait());
                    for (var i = 0; i < passions; i++) letter.passionChoices.Add(new RimWorld.SkillDef());
                }

                public static void UpdateChoices(global::Multiplayer.Client.Persistent.GrowthMomentSession session,
                    int traitIdx, int[] passions) =>
                    session.UpdateChoices(traitIdx, passions == null ? null : passions.ToList());

                public static List<global::Multiplayer.API.Session> SessionsOn(Verse.Map map) =>
                    Mp.game.mapComps.Single(c => c.map == map).sessionManager.sessions;

                public static List<Verse.Window> WindowsAdded() => Verse.Find.WindowStack.added;
                public static List<int> DepthsAtAdd() => Verse.Find.WindowStack.depthAtAdd;
                public static int ScopeDepth() => global::Multiplayer.Client.LocalOnlyScope.Depth;
            }
        }
        """;
}
