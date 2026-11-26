using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// With async time on, MultiplayerAsyncQuest keeps the quests in a world list and in one list per map, and every entry is
/// one QuestTick per world or map tick. Three paths add a quest: QuestGen.Generate's postfix (every client, at
/// generation), Quest.Accept's prefix and Game.FinalizeInit's postfix (a load). Quest.Accept is a sync method, so a
/// click in the quest tab runs the prefix on the clicking client and sends a command, and the command runs Accept, with
/// the prefix again, on every client. The client cannot be referenced from this project, so the fixture compiles the
/// client's MultiplayerAsyncQuest.cs with small stand-ins for the game types and runs its patch bodies in the order
/// Harmony and the sync transpiler run them. The wiring tests at the end pin that order in the client's source.
/// </summary>
[TestFixture]
public class AsyncQuestCacheTest
{
    private const string QuestSource = "AsyncTime/MultiplayerAsyncQuest.cs";
    private const string Comp = "Multiplayer.Client.Comp.";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheClientsQuestCache()
    {
        asm = ClientCompile.Compile("AsyncQuestCacheUnderTest", [QuestSource], GameStandIns);
    }

    [SetUp]
    public void FreshGame()
    {
        CallStatic(Comp + "MultiplayerAsyncQuest", "Reset");
        CallStatic("Probe.Game", "Reset");
    }

    // ---- The paths that add a quest ----

    [Test]
    public void AWorldQuestAcceptedFromTheQuestTabTicksOnceOnTheClickingClient()
    {
        var quest = NewQuest("q");
        Generate(quest);
        Click(quest);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
    }

    [Test]
    public void AWorldQuestAcceptedFromTheQuestTabTicksOnceOnTheOtherClients()
    {
        var quest = NewQuest("q");
        Generate(quest);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
    }

    [Test]
    public void TheClickingClientTicksTheWorldQuestsLikeTheOthersBeforeAndAfterTheCommand()
    {
        // Between the click and its command the clicking client keeps ticking; any entry it adds or moves there changes
        // the QuestTick calls and their order on that client only.
        string Run(bool clicks)
        {
            FreshGame();
            var first = NewQuest("q1");
            var second = NewQuest("q2");
            Generate(first);
            Generate(second);
            if (clicks) Click(first);
            var beforeCommand = TickWorld();
            RunAcceptCommand(first);
            return beforeCommand + " | " + TickWorld();
        }

        var clicker = Run(clicks: true);
        var other = Run(clicks: false);

        Assert.That(other, Is.EqualTo("q1,q2 | q1,q2"));
        Assert.That(clicker, Is.EqualTo(other));
    }

    [Test]
    public void TheClickRunsNoQuestContextOnTheClickingClient()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(AcceptPrefixState(quest, shouldSync: true), Is.Null);
    }

    [Test]
    public void AQuestAcceptedOnItsHomeMapTicksOnceWithThatMap()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        Click(quest);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void AQuestWhoseHomeMapAppearsBeforeItsAcceptMovesFromTheWorldListToTheMapList()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        Generate(quest);
        PutOn(quest, map);
        RunAcceptCommand(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void CachingAQuestAgainKeepsItsPlaceInItsList()
    {
        var map = NewHomeMap();
        var quests = new[] { "q1", "q2", "q3" }.Select(NewQuest).ToList();
        foreach (var quest in quests)
        {
            PutOn(quest, map);
            Generate(quest);
        }

        RunAcceptCommand(quests[0]);

        Assert.That(TickMap(map), Is.EqualTo("q1,q2,q3"));
    }

    [Test]
    public void ALoadCachesEachQuestOnce()
    {
        var map = NewHomeMap();
        var world = NewQuest("w");
        var home = NewQuest("h");
        PutOn(home, map);
        CallStatic("Probe.Game", "AddToQuestManager", world);
        CallStatic("Probe.Game", "AddToQuestManager", home);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(TickWorld(), Is.EqualTo("w"));
        Assert.That(TickMap(map), Is.EqualTo("h"));
    }

    [Test]
    public void AbandoningAMapMovesItsQuestsToTheWorldListOnce()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        CallPatch("RemoveMapCacheOnAbandon", "Prefix", CallStatic("Probe.Game", "ParentOf", map));

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    // ---- Removal ----

    [Test]
    public void AnEndedQuestLeavesTheCacheAfterItsAccept()
    {
        var quest = NewQuest("q");
        Generate(quest);
        Click(quest);
        RunAcceptCommand(quest);

        End(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
    }

    [Test]
    public void RemovalClearsTheWorldListWhenAMapListAlsoHoldsTheQuest()
    {
        // `X?.Remove(quest) ?? false | worldQuestsCache.Remove(quest)` parses as `X?.Remove(quest) ?? (false | ...)`:
        // the world list is read only when no map list holds the quest.
        var map = NewHomeMap();
        var quest = NewQuest("q");
        WorldList().Add(quest);
        MapLists()[map] = NewQuestList(quest);

        var removed = (bool)CallStatic(Comp + "MultiplayerAsyncQuest", "TryRemoveCachedQuest", quest)!;

        Assert.That(removed, Is.True);
        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    [Test]
    public void RemovalOfAQuestNoListHoldsReportsFalse()
    {
        var quest = NewQuest("q");

        Assert.That((bool)CallStatic(Comp + "MultiplayerAsyncQuest", "TryRemoveCachedQuest", quest)!, Is.False);
    }

    // ---- The quest's map context when that map's context is already installed ----

    // QuestManager.Add sorts by TicksSinceAppeared and Quest.End runs CleanupQuestParts. Both run inside the tick of the
    // map that generated or ends the quest, so the quest patches must not open that map's bracket a second time (the
    // A219 WMD report: the nested bracket left the map's clock in the world clock).
    [TestCase("get_TicksSinceAppeared")]
    [TestCase("get_TicksSinceAccepted")]
    [TestCase("get_TicksSinceCleanup")]
    [TestCase("SetInitiallyAccepted")]
    [TestCase("CleanupQuestParts")]
    public void TheQuestContextDoesNotSwitchInsideItsOwnMapsContext(string target)
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(map);

        var targets = ((IEnumerable<MethodInfo>)Patch("SetContextForQuest", "TargetMethods").Invoke(null, null)!)
            .Select(m => m.Name);
        Assert.That(targets, Does.Contain(target));
        Assert.That(QuestPrefixState(quest), Is.Null, target);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    [Test]
    public void TheQuestContextSwitchesInsideAnotherMapsContext()
    {
        var map = NewHomeMap();
        var other = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(other);

        var state = QuestPrefixState(quest);
        Assert.That(state, Is.SameAs(map));
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(1));

        CallPatch("SetContextForQuest", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    [Test]
    public void TheQuestContextSwitchesOutsideEveryMapContext()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        var state = QuestPrefixState(quest);
        Assert.That(state, Is.SameAs(map));

        CallPatch("SetContextForQuest", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    [Test]
    public void AnAcceptInsideItsOwnMapsContextCachesTheQuestWithoutASecondContext()
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(map);

        Assert.That(AcceptPrefixState(quest, shouldSync: false), Is.Null);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));

        SetMapContext(null);
        Assert.That(TickMap(map), Is.EqualTo("q"), "the quest stays with its map");
    }

    [Test]
    public void AnAcceptInsideAnotherMapsContextSwitchesToTheQuestsMap()
    {
        var map = NewHomeMap();
        var other = NewHomeMap();
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);
        SetMapContext(other);

        var state = AcceptPrefixState(quest, shouldSync: false);
        Assert.That(state, Is.SameAs(map));

        CallPatch("SetContextForAccept", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0));
    }

    // ---- HELD-a: a colony quest lives with its colony (design 6.2 rule 1, 6.3) ----

    // Map.IsPlayerHome answers for Faction.OfPlayer. A load caches every quest at Game.FinalizeInit under whatever
    // faction is current then, so another colony's faction used to world-cache this colony's quest, which then ticked
    // while the colony was held. In multifaction the cache reads MapRouting's colony rule, which reads no local faction.
    [Test]
    public void AColonyQuest_StaysOnItsMap_AfterALoadUnderAnotherFaction()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: false, colony: true, hasOwner: true);
        var quest = NewQuest("q");
        PutOn(quest, map);
        CallStatic("Probe.Game", "AddToQuestManager", quest);

        CallPatch("SetupAsyncTimeLookupForQuests", "Postfix");

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    [Test]
    public void AColonyQuest_IsCachedToItsMapAtGeneration_UnderAnyFaction()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: false, colony: true, hasOwner: true);
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    // A site, or another faction's map: no colony, so the quest ticks with the world.
    [Test]
    public void AQuestNamingOnlyANonColonyMap_IsWorldCached()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: true, colony: false, hasOwner: false);
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    [Test]
    public void AColonyMapWithoutAnOwner_IsNotAQuestHome()
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: true, colony: true, hasOwner: false);
        var quest = NewQuest("q");
        PutOn(quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    // Without multifaction there is one player faction, so IsPlayerHome was already stable; the cache keeps it.
    [Test]
    public void WithoutMultifaction_IsPlayerHomeStillDecides()
    {
        var away = NewHomeMap();
        SetHome(away, isPlayerHome: false, colony: true, hasOwner: true);
        var first = NewQuest("q1");
        PutOn(first, away);
        Generate(first);

        var home = NewHomeMap();
        SetHome(home, isPlayerHome: true, colony: true, hasOwner: true);
        var second = NewQuest("q2");
        PutOn(second, home);
        Generate(second);

        Assert.That(TickWorld(), Is.EqualTo("q1"));
        Assert.That(TickMap(away), Is.EqualTo(""));
        Assert.That(TickMap(home), Is.EqualTo("q2"));
    }

    // Keyed on ownership, not on hold (design 6.3): holding a colony never moves its quests.
    [Test]
    public void TheCacheRule_NeverReadsTheHold()
    {
        var questMap = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "TryGetQuestMap");
        var questHome = ClientSource.Method(QuestSource, "MultiplayerAsyncQuest", "IsQuestHome");

        Assert.That(ClientSource.Calls(questMap), Does.Contain("IsQuestHome"));
        Assert.That(questMap.ToString(), Does.Not.Contain("IsPlayerHome"));
        Assert.That(Squash(questHome.ToString()),
            Does.Contain("Multiplayer.GameComp.multifaction?MapRouting.IsColonyMap(map)&&MapRouting.OwnerOf(map)!=null:map.IsPlayerHome"));
        Assert.That(questMap.ToString(), Does.Not.Contain("HeldMaps"));
        Assert.That(questHome.ToString(), Does.Not.Contain("HeldMaps"));
    }

    // ---- HELD-d: parts that act on a map without an incident (owner answer A233 (4)) ----

    // A skyfaller, a bossgroup or a surprise reinforcement lands on its part's map parent. Listed, the part makes its
    // quest a colony quest, so the quest waits with a held colony.
    [TestCase("QuestPart_Skyfaller")]
    [TestCase("QuestPart_BossgroupArrives")]
    [TestCase("QuestPart_SurpriseReinforcement")]
    public void TheThreeHeldDParts_MakeAColonyQuest(string part)
    {
        CallStatic("Probe.Game", "SetMultifaction", true);
        var map = NewHomeMap();
        SetHome(map, isPlayerHome: false, colony: true, hasOwner: true);
        var quest = NewQuest("q");
        CallStatic("Probe.Game", "PutOnWith", part, quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo(""));
        Assert.That(TickMap(map), Is.EqualTo("q"));
    }

    // Holds exist only in multifaction. A single faction async game keeps these quests on the world clock, as before.
    [TestCase("QuestPart_Skyfaller")]
    [TestCase("QuestPart_BossgroupArrives")]
    [TestCase("QuestPart_SurpriseReinforcement")]
    public void WithoutMultifaction_TheThreeHeldDParts_StayWorldQuests(string part)
    {
        var map = NewHomeMap();
        var quest = NewQuest("q");
        CallStatic("Probe.Game", "PutOnWith", part, quest, map);
        Generate(quest);

        Assert.That(TickWorld(), Is.EqualTo("q"));
        Assert.That(TickMap(map), Is.EqualTo(""));
    }

    [Test]
    public void QuestPartsToCheck_ListsSeventeenTypes()
    {
        var field = ClientSource.Root(QuestSource).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "questPartsToCheck"));
        var types = field.DescendantNodes().OfType<TypeOfExpressionSyntax>().Select(t => t.Type.ToString()).ToList();

        Assert.That(types, Has.Count.EqualTo(17));
        Assert.That(types.Distinct().Count(), Is.EqualTo(17));
        Assert.That(types.Skip(14), Is.EqualTo(new[]
        {
            "QuestPart_Skyfaller", "QuestPart_BossgroupArrives", "QuestPart_SurpriseReinforcement",
        }));
    }

    // ---- Wiring: the click order the fixture replays ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void QuestAcceptIsRegisteredAsASyncMethod()
    {
        var registrations = ClientSource.Root("Syncing/Game/SyncMethods.cs").DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Select(i => Squash(i.ToString()))
            .Count(s => s == "SyncMethod.Register(typeof(Quest),nameof(Quest.Accept))");

        Assert.That(registrations, Is.EqualTo(1));
    }

    [Test]
    public void TheSyncTranspilerSkipsTheBodyExactlyWhenShouldSync()
    {
        // A sync method is patched with a transpiler (the body's head), so Harmony prefixes run before it decides.
        var install = ClientSource.Method("Syncing/SyncUtil.cs", "SyncUtil", "PatchMethodForSync");
        Assert.That(Squash(install.Body!.ToString()),
            Is.EqualTo("{Multiplayer.harmony.PatchMeasure(method,transpiler:SyncTemplates.CreateTranspiler());}"));

        var general = ClientSource.Method("Syncing/SyncTemplates.cs", "SyncTemplates", "General");
        var first = general.Body!.Statements.First() as IfStatementSyntax;
        Assert.That(first, Is.Not.Null);
        Assert.That(Squash(first!.Condition.ToString()), Is.EqualTo("Multiplayer.ShouldSync"));
        Assert.That(Squash(first.Statement.ToString()), Does.EndWith("returnfalse;}"));
        Assert.That(Squash(general.Body.Statements.Last().ToString()), Is.EqualTo("returntrue;"));
    }

    [Test]
    public void ACommandRunsWithShouldSyncOff()
    {
        var root = ClientSource.Root("Multiplayer.cs");
        string Property(string name) => Squash(root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Single(p => p.Identifier.Text == name).ExpressionBody!.Expression.ToString());

        Assert.That(Property("ShouldSync"), Is.EqualTo("InInterface&&!dontSync"));
        Assert.That(Property("InInterface"), Does.Contain("&&!ExecutingCmds&&"));
    }

    // ---- Driving the compiled cache ----

    // QuestGen.Generate's postfix, on every client.
    private void Generate(object quest) => CallPatch("CacheQuestAfterGeneration", "Postfix", quest);

    // The quest tab's button on the clicking client: ShouldSync is on, so the sync transpiler sends the command and
    // skips Accept's body.
    private void Click(object quest) => CallAccept(quest, shouldSync: true);

    // The command, on every client: ShouldSync is off while commands execute.
    private void RunAcceptCommand(object quest) => CallAccept(quest, shouldSync: false);

    // Harmony runs SetContextForAccept's prefix, then Accept's transpiled body, then the postfix.
    private void CallAccept(object quest, bool shouldSync)
    {
        var state = AcceptPrefixState(quest, shouldSync);
        if (!shouldSync) quest.GetType().GetMethod("Accept")!.Invoke(quest, [null]);
        CallPatch("SetContextForAccept", "Postfix", state);
        Assert.That(CallStatic("Probe.Game", "OpenContexts"), Is.EqualTo(0), "every PreContext has its PostContext");
    }

    private object? AcceptPrefixState(object quest, bool shouldSync)
    {
        CallStatic("Probe.Game", "SetShouldSync", shouldSync);
        var args = new[] { quest, null };
        Patch("SetContextForAccept", "Prefix").Invoke(null, args);
        return args[1];
    }

    // SetContextForQuest's prefix, as Harmony runs it before a patched Quest getter or method.
    private object? QuestPrefixState(object quest)
    {
        var args = new[] { quest, null };
        Patch("SetContextForQuest", "Prefix").Invoke(null, args);
        return args[1];
    }

    // The map whose context is in force (Multiplayer.MapContext: the ticking map, else the command's map), or none.
    private void SetMapContext(object? map) => CallStatic("Probe.Game", "SetMapContext", map);

    private void End(object quest)
    {
        CallStatic("Probe.Game", "End", quest);
        CallPatch("RemoveQuestFromCacheOnQuestEnd", "Postfix", quest);
    }

    private object NewQuest(string name) => CallStatic("Probe.Game", "NewQuest", name)!;
    private object NewHomeMap() => CallStatic("Probe.Game", "NewHomeMap")!;
    private void PutOn(object quest, object map) => CallStatic("Probe.Game", "PutOn", quest, map);

    private void SetHome(object map, bool isPlayerHome, bool colony, bool hasOwner) =>
        CallStatic("Probe.Game", "SetHome", map, isPlayerHome, colony, hasOwner);

    private string TickWorld()
    {
        CallStatic(Comp + "MultiplayerAsyncQuest", "TickWorldQuests");
        return (string)CallStatic("Probe.Game", "TakeTicked")!;
    }

    private string TickMap(object map)
    {
        CallStatic(Comp + "MultiplayerAsyncQuest", "TickMapQuests", map);
        return (string)CallStatic("Probe.Game", "TakeTicked")!;
    }

    private System.Collections.IList WorldList() =>
        (System.Collections.IList)CacheField("worldQuestsCache");

    private System.Collections.IDictionary MapLists() =>
        (System.Collections.IDictionary)CacheField("mapQuestsCache");

    private object NewQuestList(object quest)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(quest.GetType()))!;
        list.Add(quest);
        return list;
    }

    private object CacheField(string name) =>
        asm.GetType(Comp + "MultiplayerAsyncQuest")!.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;

    private MethodInfo Patch(string type, string method) =>
        asm.GetType(Comp + type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;

    private void CallPatch(string type, string method, params object?[] args) => Patch(type, method).Invoke(null, args);

    private object? CallStatic(string type, string method, params object?[] args) =>
        asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, args);

    // Stand-ins for the game and client types MultiplayerAsyncQuest.cs reads, with the members it uses, and a probe.
    private const string GameStandIns =
        """
        using System.Collections.Generic;

        namespace Verse
        {
            public class Pawn { }
            public class Game { public void FinalizeInit() { } }
            public static class Log { public static void Message(string text) { } }
            public static class Find { public static RimWorld.QuestManager QuestManager = new RimWorld.QuestManager(); }

            public class Map
            {
                public bool IsPlayerHome = true;
                public bool colony = true;
                public RimWorld.Faction owner;
                public RimWorld.Planet.MapParent Parent;
                public global::Multiplayer.Client.AsyncTimeComp asyncTime;
            }
        }

        namespace RimWorld.Planet
        {
            public class MapParent
            {
                public Verse.Map Map { get; set; }
                public string Label => "home";
            }

            public static class SettlementAbandonUtility { public static void Abandon(MapParent settlement) { } }
        }

        namespace RimWorld.QuestGen
        {
            public static class QuestGen { public static RimWorld.Quest Generate() => null; }
        }

        namespace RimWorld
        {
            public class Faction { }
            public enum QuestState { NotYetAccepted, Ongoing, EndedSuccess }
            public enum QuestEndOutcome { Unknown, Success }

            public class QuestPart { }
            public class QuestPart_DropPods : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_SpawnThing : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_PawnsArrive : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_Incident : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_RandomRaid : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_ThreatsGenerator : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_Infestation : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_GameCondition : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_JoinPlayer : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_TrackWhenExitMentalState : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_RequirementsToAcceptBedroom : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_MechCluster : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_DropMonumentMarkerCopy : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_PawnsAvailable : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_Skyfaller : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_BossgroupArrives : QuestPart { public Planet.MapParent mapParent; }
            public class QuestPart_SurpriseReinforcement : QuestPart { public Planet.MapParent mapParent; }

            public class Quest
            {
                public string name;
                public List<QuestPart> parts = new List<QuestPart>();
                public QuestState State { get; set; } = QuestState.NotYetAccepted;

                public int TicksSinceAppeared => 0;
                public int TicksSinceAccepted => 0;
                public int TicksSinceCleanup => 0;
                public void SetInitiallyAccepted() { }
                public void CleanupQuestParts() { }

                public void Accept(Verse.Pawn by)
                {
                    if (State == QuestState.NotYetAccepted) State = QuestState.Ongoing;
                }

                public void End(QuestEndOutcome outcome, bool sendLetter = true, bool playSound = true) =>
                    State = QuestState.EndedSuccess;

                public void QuestTick() => Probe.Game.ticked.Add(name);
            }

            public class QuestManager
            {
                public List<Quest> QuestsListForReading = new List<Quest>();
                public void QuestManagerTick() { }
            }
        }

        namespace Multiplayer.Common
        {
            public static class MpVersion { public static bool IsDebug => false; }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client = new object();
                public static bool ShouldSync;
                public static Verse.Map MapContext;
                public static GameComp GameComp = new GameComp();
            }

            public class GameComp { public bool asyncTime = true; public bool multifaction; }

            public class AsyncTimeComp
            {
                public Verse.Map map;
                public void PreContext() => Probe.Game.openContexts++;
                public void PostContext() => Probe.Game.openContexts--;
            }

            public static class MapExtensions
            {
                public static AsyncTimeComp AsyncTime(this Verse.Map map) => map.asyncTime;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting
            {
                public static bool IsColonyMap(Verse.Map m) => m.colony;
                public static RimWorld.Faction OwnerOf(Verse.Map m) => m.owner;
            }
        }

        namespace Probe
        {
            public static class Game
            {
                public static List<string> ticked = new List<string>();
                public static int openContexts;

                public static void Reset()
                {
                    ticked.Clear();
                    openContexts = 0;
                    global::Multiplayer.Client.Multiplayer.ShouldSync = false;
                    global::Multiplayer.Client.Multiplayer.MapContext = null;
                    global::Multiplayer.Client.Multiplayer.GameComp.multifaction = false;
                    Verse.Find.QuestManager.QuestsListForReading.Clear();
                }

                public static void SetShouldSync(bool value) => global::Multiplayer.Client.Multiplayer.ShouldSync = value;

                public static void SetMapContext(global::Multiplayer.Client.AsyncTimeComp comp) =>
                    global::Multiplayer.Client.Multiplayer.MapContext = comp?.map;
                public static int OpenContexts() => openContexts;

                public static void SetMultifaction(bool value) => global::Multiplayer.Client.Multiplayer.GameComp.multifaction = value;

                // Map.IsPlayerHome as Faction.OfPlayer answers it, the faction-free colony rule and the routing owner.
                public static void SetHome(global::Multiplayer.Client.AsyncTimeComp comp, bool isPlayerHome, bool colony, bool hasOwner)
                {
                    comp.map.IsPlayerHome = isPlayerHome;
                    comp.map.colony = colony;
                    comp.map.owner = hasOwner ? new RimWorld.Faction() : null;
                }

                public static RimWorld.Quest NewQuest(string name) => new RimWorld.Quest { name = name };

                public static global::Multiplayer.Client.AsyncTimeComp NewHomeMap()
                {
                    var map = new Verse.Map();
                    map.Parent = new RimWorld.Planet.MapParent { Map = map };
                    map.asyncTime = new global::Multiplayer.Client.AsyncTimeComp { map = map };
                    return map.asyncTime;
                }

                public static RimWorld.Planet.MapParent ParentOf(global::Multiplayer.Client.AsyncTimeComp comp) =>
                    comp.map.Parent;

                public static void PutOn(RimWorld.Quest quest, global::Multiplayer.Client.AsyncTimeComp comp) =>
                    quest.parts.Add(new RimWorld.QuestPart_PawnsArrive { mapParent = comp.map.Parent });

                // A part of the named listed type that names the map's parent.
                public static void PutOnWith(string partType, RimWorld.Quest quest, global::Multiplayer.Client.AsyncTimeComp comp)
                {
                    var type = typeof(RimWorld.QuestPart).Assembly.GetType("RimWorld." + partType);
                    var part = (RimWorld.QuestPart)System.Activator.CreateInstance(type);
                    type.GetField("mapParent").SetValue(part, comp.map.Parent);
                    quest.parts.Add(part);
                }

                public static void AddToQuestManager(RimWorld.Quest quest) =>
                    Verse.Find.QuestManager.QuestsListForReading.Add(quest);

                public static void End(RimWorld.Quest quest) => quest.End(RimWorld.QuestEndOutcome.Success);

                public static string TakeTicked()
                {
                    var text = string.Join(",", ticked);
                    ticked.Clear();
                    return text;
                }
            }
        }
        """;
}
