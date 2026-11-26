using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// W1 (spec 6.2 rule 1, 6.5): inside a tick or a command, a message or letter archived under a context-only push of a
/// colony goes to that colony's archive, and the letter stays in that colony's players' stacks. The fixture compiles the
/// client's ArchiveRouting.cs with stand-ins for the game and client types it reads. Factions: A 16, the spectator 17,
/// B 18; each has its own archive in its FactionWorldData, and Find.Archive returns the installed one. The wiring tests
/// read the client's patches through their syntax. W2 (spec 6.2 rule 2 to 6.5): in the spectator's context an item goes
/// to the colony its quest, the current quest, its look targets, its related faction, the current world object or the
/// ticking map names, and a removed map leaves every faction's archive. W5 (spec 6.8): a world-wide letter is kept on
/// every PC, and an item raised inside a goodwill or relation change of the spectator is the spectator's alone and is
/// marked in the world comp's spectatorOnlyNews.
/// </summary>
[TestFixture]
public class ArchiveRoutingAdapterTest
{
    private const string RoutingSource = "Factions/ArchiveRouting.cs";
    private const string RoutingType = "Multiplayer.Client.Factions.ArchiveRouting";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheRouter()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.Compile("ArchiveRoutingUnderTest", [RoutingSource], GameStandIns,
            typeof(ArchiveRouteRule).Assembly.Location, mscorlib);
    }

    // The P3 world tick: Faction.OfPlayer is A through a context-only push and the spectator's data is installed. The
    // router's own Reset drops the held letters and the markers, as a new game or the end of a session does.
    [SetUp]
    public void P3WorldTick()
    {
        Routing("Reset");
        Probe("Reset");
    }

    [Test]
    public void P3Letter_LandsInTheOwnersArchive()
    {
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        var redirected = TryRedirect(Archive("Spectator"), letter, out var added);
        EndLetter();

        Assert.That(redirected, Is.True);
        Assert.That(added, Is.True);
        Assert.That(Holds("A", letter), Is.True);
        Assert.That(Holds("Spectator", letter), Is.False);
    }

    [Test]
    public void P3Letter_StaysInTheOwnersStackOnly()
    {
        BeginLetter(Probe("NewLetter"), 0);

        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        Assert.That(KeepsLetter("Spectator"), Is.False);
        EndLetter();
    }

    [Test]
    public void P3Message_LandsInTheOwnersArchive()
    {
        var message = Probe("NewMessage");

        var redirected = TryRedirect(Archive("Spectator"), message, out var added);

        Assert.That(redirected, Is.True);
        Assert.That(added, Is.True);
        Assert.That(Holds("A", message), Is.True);
        Assert.That(Holds("Spectator", message), Is.False);
    }

    [Test]
    public void ADuplicateAdd_ReportsTheTargetsResult()
    {
        var message = Probe("NewMessage");
        TryRedirect(Archive("Spectator"), message, out _);

        var redirected = TryRedirect(Archive("Spectator"), message, out var added);

        Assert.That(redirected, Is.True);
        Assert.That(added, Is.False);
    }

    [Test]
    public void AFullPush_PassesThrough()
    {
        Probe("Install", "A");
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        var redirected = TryRedirect(Archive("A"), letter, out var added);
        EndLetter();

        Assert.That(redirected, Is.False);
        Assert.That(added, Is.False);
    }

    [Test]
    public void AnAddOnAnotherArchive_PassesThrough()
    {
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        var redirected = TryRedirect(Archive("B"), letter, out _);
        EndLetter();

        Assert.That(redirected, Is.False);
        Assert.That(Holds("A", letter), Is.False);
    }

    [Test]
    public void InTheInterface_NothingRoutes()
    {
        Probe("SetInTickOrCommand", false);
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.False);
        Assert.That(TryRedirect(Archive("Spectator"), Probe("NewMessage"), out _), Is.False);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        Assert.That(KeepsLetter("Spectator"), Is.False);
        EndLetter();
    }

    [Test]
    public void WithoutAClient_EverythingPassesThrough()
    {
        Probe("RemoveClientAndGame");
        var letter = Probe("NewLetter");

        Assert.DoesNotThrow(() => BeginLetter(letter, 0));
        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.False);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        Assert.That(KeepsLetter("Spectator"), Is.False);
        Assert.That(ArchiveOf(16), Is.Null);
        Assert.DoesNotThrow(EndLetter);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
    }

    [Test]
    public void NotMultifaction_EverythingPassesThrough()
    {
        Probe("SetMultifaction", false);
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.False);
        Assert.That(TryRedirect(Archive("Spectator"), Probe("NewMessage"), out _), Is.False);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        EndLetter();
    }

    [Test]
    public void AColonyWithoutFactionData_PassesThrough()
    {
        Probe("RemoveFactionData", "A");
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        var redirected = true;
        Assert.DoesNotThrow(() => redirected = TryRedirect(Archive("Spectator"), letter, out _));
        EndLetter();

        Assert.That(redirected, Is.False);
        Assert.That(ArchiveOf(16), Is.Null);
    }

    [Test]
    public void AMissingWorldComp_PassesThrough()
    {
        var spectatorArchive = Archive("Spectator");
        Probe("RemoveWorldComp");
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        var redirected = true;
        Assert.DoesNotThrow(() => redirected = TryRedirect(spectatorArchive, letter, out _));
        EndLetter();

        Assert.That(redirected, Is.False);
        Assert.That(ArchiveOf(16), Is.Null);
    }

    // The queued letter holds no route, so the keeper follows today's rule: it reads Faction.OfPlayer when asked, and a
    // context that changes afterwards changes the answer. A held Colony(A) route would keep answering A.
    [Test]
    public void ADelayedLetter_HoldsNoRoute()
    {
        BeginLetter(Probe("NewLetter"), 600);

        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);

        Probe("SetOfPlayer", "B");
        Assert.That(KeepsLetter("B"), Is.True);
        Assert.That(KeepsLetter("A"), Is.False);
        EndLetter();
    }

    // Letter.Received() of the outer letter raises a second one under another context. After the inner call ends, the
    // outer letter keeps its own route and keeper although Faction.OfPlayer is now B.
    [Test]
    public void ANestedLetter_KeepsTheOuterRoute()
    {
        var outer = Probe("NewLetter");
        BeginLetter(outer, 0);

        Probe("SetOfPlayer", "B");
        var inner = Probe("NewLetter");
        BeginLetter(inner, 0);
        Assert.That(KeepsLetter("B"), Is.True);
        Assert.That(KeepsLetter("A"), Is.False);
        EndLetter();

        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        Assert.That(TryRedirect(Archive("Spectator"), outer, out _), Is.True);
        Assert.That(Holds("A", outer), Is.True);
        EndLetter();
    }

    // A route that throws still holds one entry, so the finalizer's pop removes this call's entry and the outer letter
    // keeps its route.
    [Test]
    public void ARouteThatThrows_StillHoldsOneEntry()
    {
        BeginLetter(Probe("NewLetter"), 0);
        Probe("SetOfPlayer", "B");
        Probe("SetAllRealThrows", true);

        Assert.Throws<TargetInvocationException>(() => BeginLetter(Probe("NewLetter"), 0));
        EndLetter();

        Probe("SetAllRealThrows", false);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        EndLetter();
    }

    [Test]
    public void AnEndWithoutABegin_DoesNotThrow()
    {
        Assert.DoesNotThrow(EndLetter);
        Assert.That(KeepsLetter("A"), Is.True);
    }

    // ---- W2: rule 2 in the spectator's context (spec 6.2 to 6.4) ----

    [Test]
    public void ASpectatorContextLetterNamingAsPawn_LandsInAsArchiveAndStack()
    {
        Probe("SpectatorContext");
        var letter = Probe("LetterNamingThing", Probe("PawnOf", "A"));
        BeginLetter(letter, 0);

        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        Assert.That(KeepsLetter("Spectator"), Is.False);
        var redirected = TryRedirect(Archive("Spectator"), letter, out var added);
        EndLetter();

        Assert.That(redirected, Is.True);
        Assert.That(added, Is.True);
        Assert.That(Holds("A", letter), Is.True);
        Assert.That(Holds("Spectator", letter), Is.False);
    }

    [Test]
    public void AQuestLetter_FollowsTheQuestsAccepter()
    {
        Probe("SpectatorContext");
        var letter = Probe("QuestLetter", Probe("QuestAcceptedBy", "B"));

        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.True);
        Assert.That(Holds("B", letter), Is.True);
        Assert.That(Holds("Spectator", letter), Is.False);
    }

    // W3: the quest's owner record comes before its accepter (spec 6.4).
    [Test]
    public void AQuestLetter_FollowsTheQuestsOwnerRecord()
    {
        Probe("SpectatorContext");
        var quest = Probe("QuestAcceptedBy", "B");
        Probe("RecordOwner", quest, "A");
        var letter = Probe("QuestLetter", quest);

        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.True);
        Assert.That(Holds("A", letter), Is.True);
        Assert.That(Holds("B", letter), Is.False);
    }

    // The rule reads the parent through the lookup the router builds from the chain of Quest.parent.
    [Test]
    public void AChildQuestsLetter_FollowsTheParentsAccepter()
    {
        Probe("SpectatorContext");
        var letter = Probe("QuestLetter", Probe("ChildOf", Probe("QuestAcceptedBy", "B")));

        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.True);
        Assert.That(Holds("B", letter), Is.True);
    }

    [Test]
    public void AQuestDialog_FollowsTheCurrentQuest()
    {
        Probe("SpectatorContext");
        var dialog = Probe("NewDialog");

        PushQuest(Probe("QuestAcceptedBy", "B"));
        var redirected = TryRedirect(Archive("Spectator"), dialog, out _);
        PopQuest();

        Assert.That(redirected, Is.True);
        Assert.That(Holds("B", dialog), Is.True);
        Assert.That(Holds("Spectator", dialog), Is.False);
    }

    [Test]
    public void AWorldObjectsMessage_FollowsTheCurrentWorldObject()
    {
        Probe("SpectatorContext");
        var message = Probe("NewMessage");

        PushWorldObject(Probe("SiteWithMapOwnedBy", "A", 5));
        var redirected = TryRedirect(Archive("Spectator"), message, out _);
        PopWorldObject();

        Assert.That(redirected, Is.True);
        Assert.That(Holds("A", message), Is.True);
        Assert.That(Holds("Spectator", message), Is.False);
    }

    [Test]
    public void AnUnownedMapsLetter_FollowsTheTickingMapsOwner()
    {
        Probe("SpectatorContext");
        Probe("TickingMapOwnedBy", "B");
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        Assert.That(KeepsLetter("B"), Is.True);
        Assert.That(KeepsLetter("A"), Is.False);
        var redirected = TryRedirect(Archive("Spectator"), letter, out _);
        EndLetter();

        Assert.That(redirected, Is.True);
        Assert.That(Holds("B", letter), Is.True);
    }

    // W5 (spec 6.8) changed the keeper of a world-wide letter from the spectator to every PC.
    [Test]
    public void ANonPlayerRelatedFaction_GoesWorldWide()
    {
        Probe("SpectatorContext");
        var letter = Probe("LetterRelatedTo", "Npc");
        BeginLetter(letter, 0);

        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.False);
        Assert.That(KeepsLetter("Spectator"), Is.True);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.True);
        EndLetter();

        Assert.That(Holds("A", letter), Is.False);
        Assert.That(Holds("B", letter), Is.False);
        Assert.That(Marked(letter), Is.False);
    }

    // ---- W5: world-wide news and the spectator's own news (spec 6.8) ----

    [Test]
    public void AWorldWideLetter_IsKeptOnEveryPC()
    {
        Probe("SpectatorContext");
        var letter = Probe("NewLetter");
        BeginLetter(letter, 0);

        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.True);
        Assert.That(KeepsLetter("Spectator"), Is.True);
        Assert.That(TryRedirect(Archive("Spectator"), letter, out _), Is.False);
        EndLetter();

        Assert.That(Marked(letter), Is.False);
        Assert.That(MarkCount(), Is.EqualTo(0));
    }

    // Natural goodwill drift (F1) changes the spectator's goodwill with an NPC faction under the spectator's context.
    // Its letter is the spectator's alone: only the spectator keeps it, it stays in the installed spectator archive and
    // its load id is marked so the shared view leaves it out. The mark wins over the letter's own facts.
    [Test]
    public void ASpectatorRelationLetter_IsTheSpectatorsAlone()
    {
        Probe("SpectatorContext");
        var letter = Probe("LetterNamingThing", Probe("PawnOf", "A"));

        PushSpectatorRelation(Probe("FactionNamed", "Spectator"), Probe("FactionNamed", "Npc"));
        BeginLetter(letter, 0);
        Assert.That(KeepsLetter("Spectator"), Is.True);
        Assert.That(KeepsLetter("A"), Is.False);
        Assert.That(KeepsLetter("B"), Is.False);
        var redirected = TryRedirect(Archive("Spectator"), letter, out var added);
        EndLetter();
        PopSpectatorRelation();

        Assert.That(redirected, Is.False);
        Assert.That(added, Is.False);
        Assert.That(Holds("A", letter), Is.False);
        Assert.That(Holds("B", letter), Is.False);
        Assert.That(Marked(letter), Is.True);
        Assert.That(MarkCount(), Is.EqualTo(1));

        // The original Archive.Add then files it in the installed archive, the spectator's.
        Assert.That(Probe("AddToInstalled", letter), Is.True);
        Assert.That(Holds("Spectator", letter), Is.True);
    }

    [Test]
    public void ASpectatorRelationMessage_IsMarkedOnce()
    {
        Probe("SpectatorContext");
        var message = Probe("NewMessage");

        PushSpectatorRelation(Probe("FactionNamed", "Npc"), Probe("FactionNamed", "Spectator"));
        Assert.That(TryRedirect(Archive("Spectator"), message, out _), Is.False);
        Assert.That(TryRedirect(Archive("Spectator"), message, out _), Is.False);
        PopSpectatorRelation();

        Assert.That(Marked(message), Is.True);
        Assert.That(MarkCount(), Is.EqualTo(1));
    }

    [Test]
    public void ARelationChangeBetweenColonyAndNpc_IsNotMarked()
    {
        var letter = Probe("NewLetter");

        PushSpectatorRelation(Probe("FactionNamed", "A"), Probe("FactionNamed", "Npc"));
        BeginLetter(letter, 0);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.False);
        Assert.That(KeepsLetter("Spectator"), Is.False);
        var redirected = TryRedirect(Archive("Spectator"), letter, out _);
        EndLetter();
        PopSpectatorRelation();

        Assert.That(redirected, Is.True);
        Assert.That(Holds("A", letter), Is.True);
        Assert.That(Marked(letter), Is.False);
    }

    // Under the spectator's context a change between a colony and an NPC is no mark: rule 2 decides, and a letter
    // naming nothing is world-wide news.
    [Test]
    public void ARelationChangeBetweenColonyAndNpc_UnderTheSpectator_FollowsRule2()
    {
        Probe("SpectatorContext");
        var letter = Probe("NewLetter");

        PushSpectatorRelation(Probe("FactionNamed", "A"), Probe("FactionNamed", "Npc"));
        BeginLetter(letter, 0);
        Assert.That(KeepsLetter("A"), Is.True);
        Assert.That(KeepsLetter("B"), Is.True);
        Assert.That(KeepsLetter("Spectator"), Is.True);
        EndLetter();
        PopSpectatorRelation();

        Assert.That(Marked(letter), Is.False);
    }

    // The relation marker nests: the innermost change decides, and its pop gives the outer one back.
    [Test]
    public void TheRelationMarkerNests()
    {
        Probe("SpectatorContext");

        PushSpectatorRelation(Probe("FactionNamed", "Spectator"), Probe("FactionNamed", "Npc"));
        PushSpectatorRelation(Probe("FactionNamed", "B"), Probe("FactionNamed", "Npc"));
        var inner = Probe("NewMessage");
        TryRedirect(Archive("Spectator"), inner, out _);
        PopSpectatorRelation();
        var outer = Probe("NewMessage");
        TryRedirect(Archive("Spectator"), outer, out _);
        PopSpectatorRelation();
        var after = Probe("NewMessage");
        TryRedirect(Archive("Spectator"), after, out _);

        Assert.That(Marked(inner), Is.False);
        Assert.That(Marked(outer), Is.True);
        Assert.That(Marked(after), Is.False);
        Assert.DoesNotThrow(PopSpectatorRelation);
    }

    // Outside ticks and commands (a load, the creation pages) the marker may be pushed, but the router does not act, so
    // nothing is marked.
    [Test]
    public void ASpectatorRelationOutsideTicks_MarksNothing()
    {
        Probe("SpectatorContext");
        Probe("SetInTickOrCommand", false);
        var message = Probe("NewMessage");

        PushSpectatorRelation(Probe("FactionNamed", "Spectator"), Probe("FactionNamed", "Npc"));
        Assert.That(TryRedirect(Archive("Spectator"), message, out _), Is.False);
        PopSpectatorRelation();

        Assert.That(MarkCount(), Is.EqualTo(0));
    }

    // Without a spectator faction no side is the spectator, also a null side.
    [Test]
    public void WithoutASpectatorFaction_NoChangeIsTheSpectators()
    {
        Probe("SpectatorContext");
        Probe("RemoveSpectatorFaction");
        var message = Probe("NewMessage");

        PushSpectatorRelation(null, Probe("FactionNamed", "Npc"));
        Assert.That(TryRedirect(Archive("Spectator"), message, out _), Is.False);
        PopSpectatorRelation();

        Assert.That(MarkCount(), Is.EqualTo(0));
        Assert.That(SpectatorArchive(), Is.Null);
    }

    [Test]
    public void TheSpectatorArchive_IsNullSafe()
    {
        Assert.That(SpectatorArchive(), Is.SameAs(Archive("Spectator")));

        Probe("RemoveFactionData", "Spectator");
        Assert.That(SpectatorArchive(), Is.Null);

        Probe("RemoveWorldComp");
        Assert.That(SpectatorArchive(), Is.Null);

        Probe("RemoveClientAndGame");
        Assert.That(SpectatorArchive(), Is.Null);
        Assert.DoesNotThrow(() => PushSpectatorRelation(Probe("FactionNamed", "Spectator"), null));
        Assert.DoesNotThrow(PopSpectatorRelation);
    }

    [Test]
    public void WithoutAWorldComp_ASpectatorRelationDoesNotThrow()
    {
        Probe("SpectatorContext");
        var message = Probe("NewMessage");
        PushSpectatorRelation(Probe("FactionNamed", "Spectator"), Probe("FactionNamed", "Npc"));
        Probe("RemoveWorldComp");

        Assert.DoesNotThrow(() => TryRedirect(Archive("Spectator"), message, out _));
        PopSpectatorRelation();
    }

    [Test]
    public void TheMarkersNest()
    {
        Probe("SpectatorContext");
        var dialog = Probe("NewDialog");

        PushQuest(Probe("QuestAcceptedBy", "A"));
        PushQuest(Probe("QuestAcceptedBy", "B"));
        PopQuest();
        var redirected = TryRedirect(Archive("Spectator"), dialog, out _);
        PopQuest();

        Assert.That(redirected, Is.True);
        Assert.That(Holds("A", dialog), Is.True);
        Assert.That(Holds("B", dialog), Is.False);
        Assert.That(TryRedirect(Archive("Spectator"), Probe("NewDialog"), out _), Is.False);
    }

    [Test]
    public void APopWithoutAPush_DoesNotThrow()
    {
        Assert.DoesNotThrow(PopQuest);
        Assert.DoesNotThrow(PopWorldObject);
    }

    // A leftover entry from an earlier session would become a stale current quest, world object or held letter on one
    // PC only. Reset drops all three.
    [Test]
    public void Reset_DropsTheMarkersAndTheHeldLetters()
    {
        Probe("SpectatorContext");
        PushQuest(Probe("QuestAcceptedBy", "B"));
        PushWorldObject(Probe("SiteWithMapOwnedBy", "B", 5));
        PushSpectatorRelation(Probe("FactionNamed", "Spectator"), Probe("FactionNamed", "Npc"));
        BeginLetter(Probe("LetterNamingThing", Probe("PawnOf", "A")), 0);

        Routing("Reset");

        Assert.That(KeepsLetter("Spectator"), Is.True);
        Assert.That(KeepsLetter("A"), Is.False);
        var dialog = Probe("NewDialog");
        Assert.That(TryRedirect(Archive("Spectator"), dialog, out _), Is.False);
        Assert.That(Marked(dialog), Is.False, "the relation marker is dropped too");
    }

    // The stand-in quest hides an invisible pawn from its look targets while DebugSettings.showHiddenPawns is off, as
    // GlobalTargetInfo.IsValid does. Every PC routes the quest's letter alike whatever its own toggle, and the toggle
    // keeps its value.
    [TestCase(false)]
    [TestCase(true)]
    public void AQuestNamingAHiddenPawn_RoutesAlikeWhateverTheDebugToggle(bool shown)
    {
        Probe("SpectatorContext");
        Probe("SetShowHiddenPawns", shown);
        var letter = Probe("QuestLetter", Probe("QuestTargeting", Probe("HiddenPawnOf", "B")));

        var redirected = TryRedirect(Archive("Spectator"), letter, out _);

        Assert.That(redirected, Is.True);
        Assert.That(Holds("B", letter), Is.True);
        Assert.That(Probe("ShowHiddenPawns"), Is.EqualTo(shown));
    }

    // Rule 1 still decides a real context: A's push files the dialog under A although the current quest names B.
    [Test]
    public void ARealContext_StillWinsOverTheMarkers()
    {
        var dialog = Probe("NewDialog");

        PushQuest(Probe("QuestAcceptedBy", "B"));
        TryRedirect(Archive("Spectator"), dialog, out _);
        PopQuest();

        Assert.That(Holds("A", dialog), Is.True);
        Assert.That(Holds("B", dialog), Is.False);
    }

    // ---- The facts of a target (spec 6.3) ----

    [Test]
    public void TargetFacts_OfAPawn_ReadItsFactionHostCaravanAndMap()
    {
        var facts = TargetFactsOf(Probe("ThingTarget", Probe("GuestPawn", "Npc", "B", "A", "B")))!;

        Assert.That(facts.Kind, Is.EqualTo(TargetKind.Pawn));
        Assert.That(facts.FactionId, Is.EqualTo(30));
        Assert.That(facts.HostFactionId, Is.EqualTo(18));
        Assert.That(facts.CaravanFactionId, Is.EqualTo(16));
        Assert.That(facts.MapOwnerId, Is.EqualTo(18));
    }

    [Test]
    public void TargetFacts_OfACellAndAWorldObject_ReadTheMapsOwner()
    {
        var cell = TargetFactsOf(Probe("CellTarget", Probe("MapOwnedBy", "B")))!;
        var site = TargetFactsOf(Probe("WorldObjectTarget", Probe("SiteWithMapOwnedBy", "A", 3)))!;
        var bare = TargetFactsOf(Probe("WorldObjectTarget", Probe("SiteWithoutMap", 4)))!;

        Assert.That((cell.Kind, cell.MapOwnerId), Is.EqualTo((TargetKind.Cell, (int?)18)));
        Assert.That((site.Kind, site.FactionId, site.MapOwnerId), Is.EqualTo((TargetKind.WorldObject, (int?)null, (int?)16)));
        Assert.That((bare.Kind, bare.FactionId, bare.MapOwnerId), Is.EqualTo((TargetKind.WorldObject, (int?)null, (int?)null)));
    }

    [Test]
    public void TargetFacts_OfATile_ListItsMapParentsThenItsCaravans()
    {
        Probe("SiteWithMapOwnedBy", "B", 7);
        Probe("SiteWithoutMap", 7);
        Probe("SiteWithMapOwnedBy", "A", 8);
        Probe("SiteWithMapOwnedBy", "Nobody", 7);
        Probe("CaravanOf", "B", 8);
        Probe("CaravanOf", "A", 7);
        Probe("CaravanOf", "Npc", 7);

        var facts = TargetFactsOf(Probe("TileTarget", 7))!;

        Assert.That(facts.Kind, Is.EqualTo(TargetKind.Tile));
        Assert.That(facts.TileMapOwnerIds, Is.EqualTo(new int?[] { 18, null }));
        Assert.That(facts.TileCaravanFactionIds, Is.EqualTo(new[] { 16, 30 }));
    }

    [Test]
    public void TargetFacts_OfAnInvalidTarget_IsNull()
    {
        Assert.That(TargetFactsOf(Probe("InvalidTarget")), Is.Null);
    }

    // ---- Map removal (Review Focus 5) ----

    [Test]
    public void MapRemoval_ReachesEveryFactionsArchive()
    {
        var map = Probe("MapOwnedBy", "A");

        NotifyMapRemovedEverywhere(Archive("Spectator"), map);

        Assert.That(RemovedCount("A", map), Is.EqualTo(1));
        Assert.That(RemovedCount("B", map), Is.EqualTo(1));
        Assert.That(RemovedCount("Spectator", map), Is.EqualTo(0));
    }

    // The other archives' own Notify_MapRemoved calls reach the postfix again and pass through.
    [Test]
    public void MapRemoval_OnAnotherArchive_PassesThrough()
    {
        var map = Probe("MapOwnedBy", "A");

        NotifyMapRemovedEverywhere(Archive("A"), map);

        Assert.That(RemovedCount("A", map), Is.EqualTo(0));
        Assert.That(RemovedCount("B", map), Is.EqualTo(0));
        Assert.That(RemovedCount("Spectator", map), Is.EqualTo(0));
    }

    [Test]
    public void MapRemoval_WithoutAClient_DoesNothing()
    {
        var map = Probe("MapOwnedBy", "A");
        Probe("RemoveClient");

        Assert.DoesNotThrow(() => NotifyMapRemovedEverywhere(Archive("Spectator"), map));
        Assert.That(RemovedCount("B", map), Is.EqualTo(0));

        Probe("RemoveClientAndGame");
        Assert.DoesNotThrow(() => NotifyMapRemovedEverywhere(Archive("Spectator"), map));
    }

    [Test]
    public void MapRemoval_WithoutAWorldComp_DoesNotThrow()
    {
        var map = Probe("MapOwnedBy", "A");
        Probe("RemoveWorldComp");

        Assert.DoesNotThrow(() => NotifyMapRemovedEverywhere(Archive("Spectator"), map));
    }

    // ---- Wiring ----

    [Test]
    public void ArchiveAddPatch_RefusesTheThreeLocalItemsBeforeTheRouter()
    {
        var statements = ClientSource.Method("Patches/UniqueIds.cs", "ArchiveAddPatch", "Prefix").Body!.Statements;

        Assert.That(Squash(statements[0]), Is.EqualTo("if(Multiplayer.Client==null)returntrue;"));

        var refusals = statements.Select((s, i) => (s, i))
            .Where(p => p.s is IfStatementSyntax { Statement: ReturnStatementSyntax r } && Squash(r) == "returnfalse;")
            .Select(p => p.i).ToList();
        var router = statements.Select((s, i) => (s, i))
            .Where(p => ClientSource.Calls(p.s).Contains("ArchiveRouting.TryRedirect"))
            .Select(p => p.i).ToList();

        Assert.That(refusals, Has.Count.EqualTo(3));
        Assert.That(router, Has.Count.EqualTo(1));
        Assert.That(refusals, Has.All.LessThan(router[0]));
        Assert.That(Squash(statements[router[0]]),
            Is.EqualTo("if(ArchiveRouting.TryRedirect(__instance,archivable,outvaradded)){__result=added;returnfalse;}"));
        Assert.That(Squash(statements.Last()), Is.EqualTo("returntrue;"));
    }

    [Test]
    public void ArchiveAddPatch_TakesTheInstanceAndTheResult()
    {
        var prefix = ClientSource.Method("Patches/UniqueIds.cs", "ArchiveAddPatch", "Prefix");

        Assert.That(prefix.ParameterList.Parameters.Select(p => p.ToString()),
            Is.EqualTo(new[] { "Archive __instance", "IArchivable archivable", "ref bool __result" }));
        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"));
    }

    [Test]
    public void LetterPatches_AskTheKeeper()
    {
        const string file = "Factions/MultifactionPatches.cs";
        var postfix = ClientSource.Method(file, "LetterStackReceiveOnlyMyFaction", "Postfix");
        var sound = ClientSource.Method(file, "LetterStackReceiveSoundOnlyMyFaction", "PlaySoundReplacement");

        Assert.That(Squash(postfix.Body!),
            Does.Contain("if(!ArchiveRouting.KeepsLetter(Multiplayer.RealPlayerFaction))__instance.letters.Remove(let);"));
        Assert.That(Squash(sound.Body!),
            Does.Contain("if(ArchiveRouting.KeepsLetter(Multiplayer.RealPlayerFaction))sound.PlayOneShotOnCamera(map);"));
        Assert.That(Squash(postfix.Body!), Does.Not.Contain("Faction.OfPlayer"));
        Assert.That(Squash(sound.Body!), Does.Not.Contain("Faction.OfPlayer"));
    }

    [Test]
    public void LetterRoutePatch_TargetsTheLetterOverload()
    {
        const string file = "Factions/ArchiveRoutingPatches.cs";
        var patchClass = ClientSource.Root(file).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "LetterRoutePatch");
        var attribute = patchClass.AttributeLists.SelectMany(l => l.Attributes).Single(a => a.Name.ToString() == "HarmonyPatch");

        Assert.That(Squash(attribute.ArgumentList!), Is.EqualTo(
            "(typeof(LetterStack),nameof(LetterStack.ReceiveLetter),typeof(Letter),typeof(string),typeof(int),typeof(bool))"));

        var prefix = ClientSource.Method(file, "LetterRoutePatch", "Prefix");
        var finalizer = ClientSource.Method(file, "LetterRoutePatch", "Finalizer");

        Assert.That(prefix.ParameterList.Parameters.Select(p => p.ToString()),
            Is.EqualTo(new[] { "Letter let", "int delayTicks" }));
        Assert.That(ClientSource.Calls(prefix), Is.EqualTo(new[] { "ArchiveRouting.BeginLetter" }));
        Assert.That(finalizer.ParameterList.Parameters, Is.Empty);
        Assert.That(finalizer.ReturnType.ToString(), Is.EqualTo("void"));
        Assert.That(ClientSource.Calls(finalizer), Is.EqualTo(new[] { "ArchiveRouting.EndLetter" }));
    }

    // W1b (spec 2.4): the caravan camera check already answers false in ticks and commands.
    [Test]
    public void CaravanVisibleToCameraPatch_StillForcesFalseInTicks()
    {
        var postfix = ClientSource.Method("Patches/Determinism.cs", "CaravanVisibleToCameraPatch", "Postfix");

        Assert.That(Squash(postfix.Body!), Is.EqualTo("{if(!Multiplayer.InInterface)__result=false;}"));
    }

    // The world object marker rides on the existing prefix and finalizer. The prefix pushes it inside the client guard,
    // before the faction branch, and records the push in __state. The finalizer pops it when __state says it was
    // pushed, in a finally, so a throwing FactionContext.Pop cannot skip it.
    [Test]
    public void WorldObjectMethodPatches_PushesAndPopsTheMarker()
    {
        const string file = "Patches/WorldObjectMethodPatches.cs";
        var prefix = ClientSource.Method(file, "WorldObjectMethodPatches", "Prefix");
        var finalizer = ClientSource.Method(file, "WorldObjectMethodPatches", "Finalizer");

        Assert.That(prefix.ParameterList.Parameters.Select(p => p.ToString()),
            Is.EqualTo(new[] { "WorldObject __instance", "ref bool __state" }));
        Assert.That(Squash(prefix.Body!), Is.EqualTo(
            "{if(Multiplayer.Client==null)return;ArchiveRouting.PushWorldObject(__instance);__state=true;" +
            "if(__instance.def.canHaveFaction)FactionContext.Push(__instance.Faction);}"));
        Assert.That(finalizer.ParameterList.Parameters.Select(p => p.ToString()),
            Is.EqualTo(new[] { "WorldObject __instance", "bool __state" }));
        Assert.That(Squash(finalizer.Body!), Is.EqualTo(
            "{try{if(Multiplayer.Client!=null&&__instance.def.canHaveFaction)FactionContext.Pop();}" +
            "finally{if(__state)ArchiveRouting.PopWorldObject();}}"));
    }

    // The quest marker's finalizer pops only what its prefix pushed, whatever Multiplayer.Client is by then.
    [Test]
    public void QuestMarkerPatch_PopsOnlyWhatItPushed()
    {
        const string file = "Factions/ArchiveRoutingPatches.cs";
        var prefix = ClientSource.Method(file, "QuestMarkerPatch", "Prefix");
        var finalizer = ClientSource.Method(file, "QuestMarkerPatch", "Finalizer");

        Assert.That(prefix.ParameterList.Parameters.Select(p => p.ToString()),
            Is.EqualTo(new[] { "Quest __instance", "ref bool __state" }));
        Assert.That(Squash(prefix.Body!),
            Is.EqualTo("{__state=Multiplayer.Client!=null;if(__state)ArchiveRouting.PushQuest(__instance);}"));
        Assert.That(finalizer.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "bool __state" }));
        Assert.That(finalizer.ReturnType.ToString(), Is.EqualTo("void"));
        Assert.That(Squash(finalizer.Body!), Is.EqualTo("{if(__state)ArchiveRouting.PopQuest();}"));
    }

    // Every load builds a new MultiplayerGame, and StopMultiplayer ends the session: both drop the router's held letters
    // and markers, so a leftover entry never reaches another session.
    [Test]
    public void Reset_RunsOnEveryLoadAndAtTheEndOfASession()
    {
        var constructors = ClientSource.Root("MultiplayerGame.cs").DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Where(c => c.Identifier.Text == "MultiplayerGame").ToList();
        Assert.That(constructors, Has.Count.EqualTo(1));
        var stop = ClientSource.Method("Multiplayer.cs", "Multiplayer", "StopMultiplayer");

        foreach (var body in new SyntaxNode[] { constructors[0], stop })
            Assert.That(ClientSource.Calls(body).Count(c => c == "ArchiveRouting.Reset"), Is.EqualTo(1),
                body.ToString()[..40]);
    }

    // Some QuestPart.QuestLookTargets overrides reach GlobalTargetInfo.IsValid, which reads the local
    // DebugSettings.showHiddenPawns. The router reads the quest's look targets only in one helper, with the toggle on
    // and restored in a finally.
    [Test]
    public void QuestLookTargets_AreReadWithHiddenPawnsShown()
    {
        var helper = ClientSource.Method(RoutingSource, "ArchiveRouting", "LookTargetsOf");
        var uses = ClientSource.Root(RoutingSource).DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Where(m => m.Name.Identifier.Text == "QuestLookTargets").ToList();

        Assert.That(Squash(helper.Body!), Is.EqualTo(
            "{varshown=DebugSettings.showHiddenPawns;DebugSettings.showHiddenPawns=true;" +
            "try{returnquest.QuestLookTargets.ToList();}finally{DebugSettings.showHiddenPawns=shown;}}"));
        Assert.That(uses, Has.Count.EqualTo(1));
        Assert.That(uses[0].Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text, Is.EqualTo("LookTargetsOf"));
    }

    [Test]
    public void QuestMarkerPatch_TargetsTheFourMethods()
    {
        const string file = "Factions/ArchiveRoutingPatches.cs";
        var targets = ClientSource.Method(file, "QuestMarkerPatch", "TargetMethods");
        var prefix = ClientSource.Method(file, "QuestMarkerPatch", "Prefix");
        var finalizer = ClientSource.Method(file, "QuestMarkerPatch", "Finalizer");

        Assert.That(targets.Body!.Statements.OfType<YieldStatementSyntax>().Select(y => Squash(y.Expression!)), Is.EqualTo(new[]
        {
            "AccessTools.DeclaredMethod(typeof(Quest),nameof(Quest.QuestTick),Type.EmptyTypes)",
            "AccessTools.DeclaredMethod(typeof(Quest),nameof(Quest.Notify_SignalReceived),[typeof(Signal)])",
            "AccessTools.DeclaredMethod(typeof(Quest),nameof(Quest.End),[typeof(QuestEndOutcome),typeof(bool),typeof(bool)])",
            "AccessTools.DeclaredMethod(typeof(Quest),nameof(Quest.CleanupQuestParts),Type.EmptyTypes)",
        }));
        Assert.That(ClientSource.Calls(prefix), Is.EqualTo(new[] { "ArchiveRouting.PushQuest" }));
        Assert.That(ClientSource.Calls(finalizer), Is.EqualTo(new[] { "ArchiveRouting.PopQuest" }));
    }

    // The relation marker (spec 6.8): each of the three Faction methods has one overload in the game (decompile
    // RimWorld/Faction.cs:579, :628, :641), and each names its other side "other". The prefix pushes only with a client
    // and records the push in __state; the finalizer pops only what its prefix pushed.
    [Test]
    public void SpectatorRelationMarkerPatch_TargetsTheThreeRelationMethods()
    {
        const string file = "Factions/ArchiveRoutingPatches.cs";
        var targets = ClientSource.Method(file, "SpectatorRelationMarkerPatch", "TargetMethods");
        var prefix = ClientSource.Method(file, "SpectatorRelationMarkerPatch", "Prefix");
        var finalizer = ClientSource.Method(file, "SpectatorRelationMarkerPatch", "Finalizer");

        Assert.That(targets.Body!.Statements.OfType<YieldStatementSyntax>().Select(y => Squash(y.Expression!)), Is.EqualTo(new[]
        {
            "AccessTools.DeclaredMethod(typeof(Faction),nameof(Faction.TryAffectGoodwillWith)," +
            "[typeof(Faction),typeof(int),typeof(bool),typeof(bool),typeof(HistoryEventDef),typeof(GlobalTargetInfo?)])",
            "AccessTools.DeclaredMethod(typeof(Faction),nameof(Faction.Notify_GoodwillSituationsChanged)," +
            "[typeof(Faction),typeof(bool),typeof(string),typeof(GlobalTargetInfo?)])",
            "AccessTools.DeclaredMethod(typeof(Faction),nameof(Faction.SetRelationDirect)," +
            "[typeof(Faction),typeof(FactionRelationKind),typeof(bool),typeof(string),typeof(GlobalTargetInfo?)])",
        }));

        Assert.That(prefix.ParameterList.Parameters.Select(p => p.ToString()),
            Is.EqualTo(new[] { "Faction __instance", "Faction other", "ref bool __state" }));
        Assert.That(Squash(prefix.Body!), Is.EqualTo(
            "{__state=Multiplayer.Client!=null;if(__state)ArchiveRouting.PushSpectatorRelation(__instance,other);}"));
        Assert.That(finalizer.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "bool __state" }));
        Assert.That(finalizer.ReturnType.ToString(), Is.EqualTo("void"));
        Assert.That(Squash(finalizer.Body!), Is.EqualTo("{if(__state)ArchiveRouting.PopSpectatorRelation();}"));
    }

    // The mark is read only by the route; the route reads the top of the relation stack in the facts of rule 2.
    [Test]
    public void TheRelationMark_IsReadOnlyByTheRoute()
    {
        var uses = ClientSource.Root(RoutingSource).DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(i => i.Identifier.Text == "relations")
            .Select(i => i.Ancestors().OfType<MemberDeclarationSyntax>().First())
            .Select(m => m switch
            {
                MethodDeclarationSyntax method => method.Identifier.Text,
                PropertyDeclarationSyntax property => property.Identifier.Text,
                _ => m.GetType().Name,
            })
            .Distinct().OrderBy(n => n).ToList();

        Assert.That(uses, Is.EqualTo(new[] { "PopSpectatorRelation", "PushSpectatorRelation", "Reset", "RouteOf" }));
    }

    [Test]
    public void MapRemovedEverywherePatch_TellsTheRouter()
    {
        const string file = "Factions/ArchiveRoutingPatches.cs";
        var patchClass = ClientSource.Root(file).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "MapRemovedEverywherePatch");
        var attribute = patchClass.AttributeLists.SelectMany(l => l.Attributes).Single(a => a.Name.ToString() == "HarmonyPatch");
        var postfix = ClientSource.Method(file, "MapRemovedEverywherePatch", "Postfix");

        Assert.That(Squash(attribute.ArgumentList!), Is.EqualTo("(typeof(Archive),nameof(Archive.Notify_MapRemoved))"));
        Assert.That(postfix.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "Archive __instance", "Map map" }));
        Assert.That(ClientSource.Calls(postfix), Is.EqualTo(new[] { "ArchiveRouting.NotifyMapRemovedEverywhere" }));
    }

    // ---- Driving the compiled router ----

    private static string Squash(SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private object? Probe(string method, params object?[] args) => Call("Probe.World", method, args);

    private object? Routing(string method, params object?[] args) => Call(RoutingType, method, args);

    private object? Call(string type, string method, object?[] args) =>
        asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, args);

    private object Archive(string faction) => Probe("ArchiveOfName", faction)!;

    private bool Holds(string faction, object? item) => (bool)Probe("Holds", faction, item)!;

    private void BeginLetter(object? letter, int delayTicks) => Routing("BeginLetter", letter, delayTicks);

    private void EndLetter() => Routing("EndLetter");

    private bool KeepsLetter(string faction) => (bool)Routing("KeepsLetter", Probe("FactionNamed", faction))!;

    private object? ArchiveOf(int id) => Routing("ArchiveOf", id);

    private void PushQuest(object? quest) => Routing("PushQuest", quest);

    private void PopQuest() => Routing("PopQuest");

    private void PushWorldObject(object? worldObject) => Routing("PushWorldObject", worldObject);

    private void PopWorldObject() => Routing("PopWorldObject");

    private void PushSpectatorRelation(object? a, object? b) => Routing("PushSpectatorRelation", a, b);

    private void PopSpectatorRelation() => Routing("PopSpectatorRelation");

    private object? SpectatorArchive() => Routing("SpectatorArchive");

    private bool Marked(object? item) => (bool)Probe("Marked", item)!;

    private int MarkCount() => (int)Probe("MarkCount")!;

    private void NotifyMapRemovedEverywhere(object archive, object? map) => Routing("NotifyMapRemovedEverywhere", archive, map);

    private TargetFacts? TargetFactsOf(object? target) => (TargetFacts?)Routing("TargetFactsOf", target);

    private int RemovedCount(string faction, object? map) => (int)Probe("RemovedCount", faction, map)!;

    private bool TryRedirect(object archive, object? item, out bool added)
    {
        var args = new[] { archive, item, null };
        var result = (bool)Routing("TryRedirect", args)!;
        added = (bool)args[2]!;
        return result;
    }

    // Stand-ins for the game and client types ArchiveRouting.cs reads, with the members it uses, and a probe.
    // FactionAddContext.InTickOrCommand, PlayerFactions.AllReal, MapRouting.OwnerOf and QuestOwners.OwnerOf are settable
    // stubs. Archive.Add
    // refuses a duplicate as the game's does, and Archive.Notify_MapRemoved records its map. A tile is an int here and a
    // PlanetTile in the game; the router compares tiles with ==, which both have.
    internal const string GameStandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace RimWorld
        {
            public partial interface IArchivable
            {
                Verse.LookTargets LookTargets { get; }
                string GetUniqueLoadID();
            }

            public partial class Archive
            {
                public List<IArchivable> items = new List<IArchivable>();
                public List<Verse.Map> removed = new List<Verse.Map>();

                public bool Add(IArchivable archivable)
                {
                    if (archivable == null || items.Contains(archivable)) return false;
                    items.Add(archivable);
                    return true;
                }

                public void Notify_MapRemoved(Verse.Map map) => removed.Add(map);
            }

            public partial class ArchivedDialog : IArchivable
            {
                public int ID;
                public Faction relatedFaction;
                Verse.LookTargets IArchivable.LookTargets => null;
                public string GetUniqueLoadID() => "ArchivedDialog_" + ID;
            }

            public sealed class History
            {
                public Archive archive = new Archive();
            }

            public class Faction
            {
                public string name;
                public int loadID = -1;
                public static Faction OfPlayer => Verse.Find.FactionManager.ofPlayer;
            }

            public class FactionManager
            {
                public Faction ofPlayer;
            }

            public class QuestPart { }

            public class Quest
            {
                public int id;
                public Quest parent;
                public List<QuestPart> parts = new List<QuestPart>();
                public Verse.Pawn accepterPawn;
                public List<RimWorld.Planet.GlobalTargetInfo> lookTargets = new List<RimWorld.Planet.GlobalTargetInfo>();
                public List<QuestPart> PartsListForReading => parts;
                public Verse.Pawn AccepterPawn => accepterPawn;
                public IEnumerable<RimWorld.Planet.GlobalTargetInfo> QuestLookTargets =>
                    lookTargets.Where(t => Verse.DebugSettings.showHiddenPawns || !(t.Pawn is { hidden: true }));
            }
        }

        namespace RimWorld.Planet
        {
            public class WorldObject
            {
                public RimWorld.Faction factionInt;
                public int Tile = -1;
                public bool destroyed;
                public RimWorld.Faction Faction => factionInt;
                public bool Destroyed => destroyed;
            }

            public class MapParent : WorldObject
            {
                public Verse.Map map;
                public bool HasMap => map != null;
                public Verse.Map Map => map;
            }

            public class Caravan : WorldObject { }

            public class WorldObjectsHolder
            {
                public List<MapParent> MapParents = new List<MapParent>();
                public List<Caravan> Caravans = new List<Caravan>();
            }

            public static class CaravanUtility
            {
                public static Caravan GetCaravan(this Verse.Thing thing) => thing.caravan;
            }

            public struct GlobalTargetInfo
            {
                private Verse.Thing thingInt;
                private bool cellValid;
                private Verse.Map mapInt;
                private WorldObject worldObjectInt;
                private int tileInt;

                public GlobalTargetInfo(Verse.Thing thing) : this() { thingInt = thing; tileInt = -1; }
                public GlobalTargetInfo(WorldObject worldObject) : this() { worldObjectInt = worldObject; tileInt = -1; }

                public static GlobalTargetInfo AtCell(Verse.Map map) => new GlobalTargetInfo { cellValid = true, mapInt = map, tileInt = -1 };
                public static GlobalTargetInfo AtTile(int tile) => new GlobalTargetInfo { tileInt = tile };
                public static GlobalTargetInfo Invalid => new GlobalTargetInfo { tileInt = -1 };

                public bool HasThing => thingInt != null;
                public Verse.Thing Thing => thingInt;
                public Verse.Pawn Pawn => thingInt as Verse.Pawn;
                public bool HasWorldObject => worldObjectInt != null;
                public WorldObject WorldObject => worldObjectInt;
                public bool IsMapTarget => HasThing || cellValid;
                public bool IsWorldTarget => HasWorldObject || tileInt >= 0;
                public Verse.Map Map => thingInt != null ? thingInt.MapHeld : mapInt;
                public int Tile => worldObjectInt != null ? worldObjectInt.Tile : tileInt;
            }
        }

        namespace Verse
        {
            public class LookTargets
            {
                public List<RimWorld.Planet.GlobalTargetInfo> targets = new List<RimWorld.Planet.GlobalTargetInfo>();
            }

            public abstract partial class Letter : RimWorld.IArchivable
            {
                public int ID;
                public RimWorld.Faction relatedFaction;
                public LookTargets lookTargets;
                LookTargets RimWorld.IArchivable.LookTargets => lookTargets;
                public string GetUniqueLoadID() => "Letter_" + ID;
            }

            public class ChoiceLetter : Letter
            {
                public RimWorld.Quest quest;
            }

            public partial class Message : RimWorld.IArchivable
            {
                public int ID;
                public RimWorld.Quest quest;
                public LookTargets lookTargets;
                LookTargets RimWorld.IArchivable.LookTargets => lookTargets;
                public string GetUniqueLoadID() => "Message_" + ID;
            }

            public class Map { }

            public class Thing
            {
                public RimWorld.Faction factionInt;
                public Map mapHeld;
                public RimWorld.Planet.Caravan caravan;
                public bool destroyed;
                public RimWorld.Faction Faction => factionInt;
                public bool Destroyed => destroyed;
                public Map MapHeld => mapHeld;
            }

            public static class DebugSettings
            {
                public static bool showHiddenPawns;
            }

            public class Pawn : Thing
            {
                public bool hidden;
                public RimWorld.Faction hostFaction;
                public RimWorld.Faction HostFaction => hostFaction;
            }

            public static class Find
            {
                public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager();
                public static RimWorld.History History;
                public static RimWorld.Archive Archive => History?.archive;
                public static RimWorld.Planet.WorldObjectsHolder WorldObjects = new RimWorld.Planet.WorldObjectsHolder();
            }
        }

        namespace Multiplayer.Client
        {
            public static partial class Multiplayer
            {
                public static object Client;
                public static MultiplayerGame game;
            }

            public class AsyncTimeComp
            {
                public static Verse.Map tickingMap;
            }

            public partial class MultiplayerGame
            {
                public Comp.MultiplayerGameComp gameComp;
                public MultiplayerWorldComp worldComp;
            }

            public class MultiplayerWorldComp
            {
                public SortedDictionary<int, FactionWorldData> factionData = new SortedDictionary<int, FactionWorldData>();
                public RimWorld.Faction spectatorFaction;
                public global::Multiplayer.Common.Multifaction.SpectatorNewsMarks spectatorOnlyNews =
                    new global::Multiplayer.Common.Multifaction.SpectatorNewsMarks();
            }

            public class FactionWorldData
            {
                public RimWorld.History history;
            }
        }

        namespace Multiplayer.Client.Comp
        {
            public class MultiplayerGameComp
            {
                public bool multifaction;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class FactionAddContext
            {
                public static bool InTickOrCommand;
            }

            public static class PlayerFactions
            {
                public static List<RimWorld.Faction> real = new List<RimWorld.Faction>();
                public static bool throws;
                public static int calls;

                public static IEnumerable<RimWorld.Faction> AllReal()
                {
                    calls++;
                    if (throws) throw new InvalidOperationException("AllReal throws");
                    return real;
                }
            }

            public static class MapRouting
            {
                public static Dictionary<Verse.Map, RimWorld.Faction> owners = new Dictionary<Verse.Map, RimWorld.Faction>();

                public static RimWorld.Faction OwnerOf(Verse.Map map) =>
                    map != null && owners.TryGetValue(map, out var owner) ? owner : null;
            }

            public static class QuestOwners
            {
                public static Dictionary<int, int> owners = new Dictionary<int, int>();

                public static int? OwnerOf(RimWorld.Quest quest) =>
                    quest != null && owners.TryGetValue(quest.id, out var owner) ? owner : (int?)null;
            }
        }

        namespace Probe
        {
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.Factions;
            using RimWorld;
            using RimWorld.Planet;
            using Verse;

            public static class World
            {
                public static Faction A, Spectator, B, Npc;
                private static Dictionary<string, History> histories;
                private static int nextQuestId;
                private static int nextItemId;

                public static void Reset()
                {
                    A = new Faction { name = "A", loadID = 16 };
                    Spectator = new Faction { name = "Spectator", loadID = 17 };
                    B = new Faction { name = "B", loadID = 18 };
                    Npc = new Faction { name = "Npc", loadID = 30 };
                    nextQuestId = 0;
                    nextItemId = 0;
                    Find.WorldObjects = new WorldObjectsHolder();
                    MapRouting.owners = new Dictionary<Map, Faction>();
                    QuestOwners.owners = new Dictionary<int, int>();
                    AsyncTimeComp.tickingMap = null;
                    DebugSettings.showHiddenPawns = false;
                    histories = new Dictionary<string, History>
                    {
                        ["A"] = new History(), ["Spectator"] = new History(), ["B"] = new History(),
                    };

                    var worldComp = new MultiplayerWorldComp { spectatorFaction = Spectator };
                    worldComp.factionData[16] = new FactionWorldData { history = histories["A"] };
                    worldComp.factionData[17] = new FactionWorldData { history = histories["Spectator"] };
                    worldComp.factionData[18] = new FactionWorldData { history = histories["B"] };

                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame
                    {
                        gameComp = new global::Multiplayer.Client.Comp.MultiplayerGameComp { multifaction = true },
                        worldComp = worldComp,
                    };

                    FactionAddContext.InTickOrCommand = true;
                    PlayerFactions.real = new List<Faction> { A, B };
                    PlayerFactions.throws = false;
                    Find.FactionManager.ofPlayer = A;
                    Find.History = histories["Spectator"];
                }

                public static Faction FactionNamed(string name) =>
                    name == "A" ? A : name == "B" ? B : name == "Spectator" ? Spectator : name == "Npc" ? Npc : null;

                // The P1 world tick: the spectator's full push.
                public static void SpectatorContext() => Find.FactionManager.ofPlayer = Spectator;

                public static Pawn PawnOf(string name) => new Pawn { factionInt = FactionNamed(name) };

                public static Map MapOwnedBy(string name)
                {
                    var map = new Map();
                    if (FactionNamed(name) is { } owner) MapRouting.owners[map] = owner;
                    return map;
                }

                public static Letter LetterNaming(GlobalTargetInfo target)
                {
                    var letter = new ChoiceLetter { ID = ++nextItemId, lookTargets = new LookTargets() };
                    letter.lookTargets.targets.Add(target);
                    return letter;
                }

                public static Letter LetterNamingThing(Thing thing) => LetterNaming(new GlobalTargetInfo(thing));
                public static Letter QuestLetter(Quest quest) => new ChoiceLetter { ID = ++nextItemId, quest = quest };
                public static Letter LetterRelatedTo(string name) =>
                    new ChoiceLetter { ID = ++nextItemId, relatedFaction = FactionNamed(name) };
                public static ArchivedDialog NewDialog() => new ArchivedDialog { ID = ++nextItemId };

                public static Quest QuestAcceptedBy(string name) =>
                    new Quest { id = ++nextQuestId, accepterPawn = PawnOf(name) };

                public static Quest ChildOf(Quest parent) => new Quest { id = ++nextQuestId, parent = parent };

                public static MapParent SiteWithMapOwnedBy(string name, int tile)
                {
                    var site = new MapParent { map = MapOwnedBy(name), Tile = tile };
                    Find.WorldObjects.MapParents.Add(site);
                    return site;
                }

                public static Caravan CaravanOf(string name, int tile)
                {
                    var caravan = new Caravan { factionInt = FactionNamed(name), Tile = tile };
                    Find.WorldObjects.Caravans.Add(caravan);
                    return caravan;
                }

                public static void TickingMapOwnedBy(string name) => AsyncTimeComp.tickingMap = MapOwnedBy(name);

                public static GlobalTargetInfo ThingTarget(Thing thing) => new GlobalTargetInfo(thing);
                public static GlobalTargetInfo WorldObjectTarget(WorldObject worldObject) => new GlobalTargetInfo(worldObject);
                public static GlobalTargetInfo CellTarget(Map map) => GlobalTargetInfo.AtCell(map);
                public static GlobalTargetInfo TileTarget(int tile) => GlobalTargetInfo.AtTile(tile);
                public static GlobalTargetInfo InvalidTarget() => GlobalTargetInfo.Invalid;

                public static Pawn GuestPawn(string faction, string host, string caravanFaction, string mapOwner) =>
                    new Pawn
                    {
                        factionInt = FactionNamed(faction), hostFaction = FactionNamed(host),
                        caravan = new Caravan { factionInt = FactionNamed(caravanFaction) }, mapHeld = MapOwnedBy(mapOwner),
                    };

                public static MapParent SiteWithoutMap(int tile)
                {
                    var site = new MapParent { Tile = tile };
                    Find.WorldObjects.MapParents.Add(site);
                    return site;
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;

                public static Pawn HiddenPawnOf(string name) => new Pawn { factionInt = FactionNamed(name), hidden = true };

                public static Quest QuestTargeting(Thing thing)
                {
                    var quest = new Quest { id = ++nextQuestId };
                    quest.lookTargets.Add(new GlobalTargetInfo(thing));
                    return quest;
                }

                public static void RecordOwner(Quest quest, string name) => QuestOwners.owners[quest.id] = FactionNamed(name).loadID;

                public static void SetShowHiddenPawns(bool value) => DebugSettings.showHiddenPawns = value;
                public static bool ShowHiddenPawns() => DebugSettings.showHiddenPawns;

                public static int RemovedCount(string name, Map map) =>
                    histories[name].archive.removed.FindAll(m => m == map).Count;

                public static Archive ArchiveOfName(string name) => histories[name].archive;
                public static bool Holds(string name, IArchivable item) => histories[name].archive.items.Contains(item);
                public static Letter NewLetter() => new ChoiceLetter { ID = ++nextItemId };
                public static Message NewMessage() => new Message { ID = ++nextItemId };
                public static bool AddToInstalled(IArchivable item) => Find.Archive.Add(item);

                public static bool Marked(IArchivable item) =>
                    global::Multiplayer.Client.Multiplayer.game.worldComp.spectatorOnlyNews.Contains(item.GetUniqueLoadID());

                public static int MarkCount() =>
                    global::Multiplayer.Client.Multiplayer.game.worldComp.spectatorOnlyNews.ToSaved().Count;

                public static void RemoveSpectatorFaction() =>
                    global::Multiplayer.Client.Multiplayer.game.worldComp.spectatorFaction = null;

                public static void Install(string name) => Find.History = histories[name];
                public static void SetOfPlayer(string name) => Find.FactionManager.ofPlayer = FactionNamed(name);
                public static void SetInTickOrCommand(bool value) => FactionAddContext.InTickOrCommand = value;
                public static void SetAllRealThrows(bool value) => PlayerFactions.throws = value;
                public static void SetMultifaction(bool value) =>
                    global::Multiplayer.Client.Multiplayer.game.gameComp.multifaction = value;
                public static void RemoveFactionData(string name) =>
                    global::Multiplayer.Client.Multiplayer.game.worldComp.factionData.Remove(FactionNamed(name).loadID);
                public static void RemoveWorldComp() => global::Multiplayer.Client.Multiplayer.game.worldComp = null;

                public static void RemoveClientAndGame()
                {
                    global::Multiplayer.Client.Multiplayer.Client = null;
                    global::Multiplayer.Client.Multiplayer.game = null;
                }
            }
        }
        """;
}
