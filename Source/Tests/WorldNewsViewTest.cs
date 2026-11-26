using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;
using Tests.Exchange;

namespace Tests;

/// <summary>
/// W5 (spec 6.8): world-wide news for every player. The spectator-only marks name the items raised inside a goodwill or
/// relation change of the spectator; they keep their insertion order, hold at most <see cref="SpectatorNewsMarks.Cap"/>
/// entries and are saved with the world. The synced letter reader looks in the installed archive first, then in the
/// spectator's. The wiring tests read the client's source through its syntax. The History view lists a colony player's
/// own archive merged in id order with the spectator's entries whose route at display time is that colony or world-wide
/// and that are not marked spectator-only. The view tests compile the client's ArchiveRouting.cs and WorldNewsView.cs
/// with the stand-ins of <see cref="ArchiveRoutingAdapterTest"/> and a few more; factions A 16, the spectator 17, B 18.
/// </summary>
[TestFixture]
public class WorldNewsViewTest
{
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";
    private const string SyncDictFile = "Syncing/Dict/SyncDictRimWorld.cs";
    private const string RoutingSource = "Factions/ArchiveRouting.cs";
    private const string ViewSource = "Factions/WorldNewsView.cs";
    private const string RoutingType = "Multiplayer.Client.Factions.ArchiveRouting";
    private const string ViewType = "Multiplayer.Client.Factions.WorldNewsView";
    private const string TabPatchType = "Multiplayer.Client.Factions.HistoryTabWorldNewsPatch";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheView()
    {
        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        asm = ClientCompile.Compile("WorldNewsViewUnderTest", [RoutingSource, ViewSource],
            ArchiveRoutingAdapterTest.GameStandIns + ViewStandIns, typeof(ArchiveRouteRule).Assembly.Location,
            Path.Combine(frameworkDir, "mscorlib.dll"), Path.Combine(frameworkDir, "System.Reflection.Primitives.dll"));
    }

    // A colony player's interface: A's data is installed, Faction.OfPlayer and the real player faction are A, no tick or
    // command runs, and the clock moves on.
    [SetUp]
    public void AColonyPlayersInterface()
    {
        Routing("Reset");
        Probe("Reset");
        View("Reset");
    }

    // ---- Shows (Common) ----

    [Test]
    public void Shows_AColonyEntryOnlyForThatColony()
    {
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.Colony(16), false, 16), Is.True);
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.Colony(16), false, 18), Is.False);
    }

    [Test]
    public void Shows_WorldWideForEveryone()
    {
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.WorldWide, false, 16), Is.True);
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.WorldWide, false, 18), Is.True);
    }

    [Test]
    public void Shows_NeitherMarkedNorSpectatorOnly()
    {
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.WorldWide, true, 16), Is.False);
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.Colony(16), true, 16), Is.False);
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.SpectatorOnly, false, 16), Is.False);
        Assert.That(WorldNewsMerge.Shows(ArchiveRoute.SpectatorOnly, false, 17), Is.False);
    }

    // ---- Merge (Common) ----

    [Test]
    public void Merge_InterleavesByKey()
    {
        var merged = WorldNewsMerge.Merge(new[] { "o1", "o4" }, new[] { "s2", "s3" }, KeyOf, _ => true);

        Assert.That(merged, Is.EqualTo(new[] { "o1", "s2", "s3", "o4" }));
    }

    [Test]
    public void Merge_PutsTheOwnEntryFirstOnATie()
    {
        var merged = WorldNewsMerge.Merge(new[] { "o1", "o2", "o2b" }, new[] { "s2", "s2c", "s3" }, KeyOf, _ => true);

        Assert.That(merged, Is.EqualTo(new[] { "o1", "o2", "o2b", "s2", "s2c", "s3" }));
    }

    [Test]
    public void Merge_LeavesOutWhatDoesNotShow()
    {
        var asked = new List<string>();
        var merged = WorldNewsMerge.Merge(new[] { "o1", "o3" }, new[] { "s2", "s4", "s5" }, KeyOf,
            s => { asked.Add(s); return s != "s4"; });

        Assert.That(merged, Is.EqualTo(new[] { "o1", "s2", "o3", "s5" }));
        Assert.That(asked, Is.EqualTo(new[] { "s2", "s4", "s5" }), "shows is asked once per spectator entry, never for an own entry");
        Assert.That(WorldNewsMerge.Merge(Array.Empty<string>(), new[] { "s1" }, KeyOf, _ => false), Is.Empty);
        Assert.That(WorldNewsMerge.Merge(new[] { "o1" }, Array.Empty<string>(), KeyOf, _ => false), Is.EqualTo(new[] { "o1" }));
    }

    // "o4" and "s2c" have the keys 4 and 2: the digit after the side letter.
    private static int KeyOf(string entry) => entry[1] - '0';

    // ---- The display route (client, compiled) ----

    // Spec 6.8's example. An old caravan arrival in the spectator's archive names A's caravan: while the caravan exists
    // the route is A's colony and only A's tab lists it. Once the caravan is gone (destroyed in this session, or a dropped
    // reference after a load) the arrival names no colony and every tab lists it.
    [Test]
    public void AnOldCaravanArrival_ShowsForItsColonyOnlyWhileTheCaravanExists()
    {
        var caravan = Probe("CaravanOf", "A", 5);
        var arrival = Probe("LetterNaming", Probe("WorldObjectTarget", caravan));

        var whileItExists = DisplayRouteOf(arrival);
        Assert.That(whileItExists, Is.EqualTo(ArchiveRoute.Colony(16)));
        Assert.That(WorldNewsMerge.Shows(whileItExists, false, 16), Is.True);
        Assert.That(WorldNewsMerge.Shows(whileItExists, false, 18), Is.False);

        View("Destroy", caravan);
        var once = DisplayRouteOf(arrival);
        Assert.That(once, Is.EqualTo(ArchiveRoute.WorldWide));
        Assert.That(WorldNewsMerge.Shows(once, false, 16), Is.True);
        Assert.That(WorldNewsMerge.Shows(once, false, 18), Is.True);

        var afterALoad = Probe("LetterNaming", Probe("InvalidTarget"));
        Assert.That(DisplayRouteOf(afterALoad), Is.EqualTo(ArchiveRoute.WorldWide));
    }

    [Test]
    public void TheDisplayRoute_ReadsTheItemsQuestTargetsAndRelatedFaction()
    {
        Assert.That(DisplayRouteOf(Probe("QuestLetter", Probe("QuestAcceptedBy", "B"))), Is.EqualTo(ArchiveRoute.Colony(18)));
        Assert.That(DisplayRouteOf(Probe("LetterNamingThing", Probe("PawnOf", "B"))), Is.EqualTo(ArchiveRoute.Colony(18)));
        Assert.That(DisplayRouteOf(Probe("LetterRelatedTo", "A")), Is.EqualTo(ArchiveRoute.Colony(16)));
        Assert.That(DisplayRouteOf(Probe("LetterRelatedTo", "Npc")), Is.EqualTo(ArchiveRoute.WorldWide));

        var pawn = Probe("PawnOf", "B");
        var obituary = Probe("LetterNamingThing", pawn);
        View("Destroy", pawn);
        Assert.That(DisplayRouteOf(obituary), Is.EqualTo(ArchiveRoute.WorldWide), "a destroyed thing names no colony");
    }

    // The display route is taken in the interface on one PC: the local Faction.OfPlayer (a real colony there), the markers
    // and the ticking map do not count, and the router's own route of the same item is unchanged.
    [Test]
    public void TheDisplayRoute_ReadsNoContextMarkerOrTickingMap()
    {
        var news = Probe("NewMessage");
        Probe("SetOfPlayer", "A");
        Routing("PushQuest", Probe("QuestAcceptedBy", "B"));
        Routing("PushWorldObject", Probe("SiteWithMapOwnedBy", "B", 9));
        Routing("PushSpectatorRelation", Probe("FactionNamed", "Spectator"), Probe("FactionNamed", "B"));
        Probe("TickingMapOwnedBy", "B");

        Assert.That(DisplayRouteOf(news), Is.EqualTo(ArchiveRoute.WorldWide));
        Assert.That(Routing("RouteOf", news), Is.EqualTo(ArchiveRoute.Colony(16)));
    }

    // ---- The view (client, compiled) ----

    [Test]
    public void TheView_MergesTheSpectatorsNewsForAColony()
    {
        var own1 = OwnEntry("A", 1);
        var own4 = OwnEntry("A", 4);
        var worldWide2 = SpectatorEntry(Probe("LetterNaming", Probe("InvalidTarget")), 2);
        var forB3 = SpectatorEntry(Probe("LetterNamingThing", Probe("PawnOf", "B")), 3);
        var forA5 = SpectatorEntry(Probe("LetterNamingThing", Probe("PawnOf", "A")), 5);
        var marked6 = SpectatorEntry(Probe("LetterNaming", Probe("InvalidTarget")), 6);
        View("Mark", marked6);

        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.EqualTo(new[] { own1, worldWide2, own4, forA5 }));

        View("SetViewer", "B");
        Probe("Install", "B");
        Assert.That(ListFor(Probe("ArchiveOfName", "B")), Is.EqualTo(new[] { worldWide2, forB3 }));
    }

    // Each case starts from a fresh world in which the view merges, changes one thing and expects the archive's own list
    // back, the same instance. Multiplayer.RealPlayerFaction dereferences the game when there is a client, so the view
    // checks the game before it reads the viewer.
    [TestCase("the spectator views", "SetViewer", "Spectator")]
    [TestCase("no real player faction yet", "SetViewer", null)]
    [TestCase("the spectator's archive", "ViewSpectatorsArchive", null)]
    [TestCase("no spectator archive", "RemoveSpectatorData", null)]
    [TestCase("no spectator faction", "RemoveSpectatorFaction", null)]
    [TestCase("no world comp", "RemoveWorldComp", null)]
    [TestCase("not multifaction", "NotMultifaction", null)]
    [TestCase("single player or the main menu", "RemoveClient", null)]
    [TestCase("no client and no game", "RemoveClientAndGame", null)]
    [TestCase("a client and no game", "ClientWithoutGame", null)]
    public void TheView_ListsTheOwnArchiveOutsideAColonysMultifactionGame(string why, string change, string? arg)
    {
        OwnEntry("A", 1);
        SpectatorEntry(Probe("NewMessage"), 2);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.Not.SameAs(OwnList("A")), "the fixture merges");
        View("Advance", 1f);

        var viewed = change == "ViewSpectatorsArchive" ? "Spectator" : "A";
        if (change != "ViewSpectatorsArchive")
            View(change, arg);

        Assert.That(ListFor(Probe("ArchiveOfName", viewed)), Is.SameAs(OwnList(viewed)), why);
    }

    // The view keeps one merged list per own archive. It merges again when a list's count, the viewer or the spectator's
    // archive changes, or once the interval of real time has passed since the last merge. Each Advance also starts a
    // new frame, so a cache kept for one frame fails here.
    [Test]
    public void TheView_CachesOneListPerArchiveForAnInterval()
    {
        OwnEntry("A", 1);
        OwnEntry("B", 3);
        SpectatorEntry(Probe("NewMessage"), 2);

        var first = ListFor(Probe("ArchiveOfName", "A"));
        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(first), "inside the interval the view reads the cache");

        var ofB = ListFor(Probe("ArchiveOfName", "B"));
        Assert.That(ofB, Is.Not.SameAs(first));
        Assert.That(ofB.Cast<object>().Count(), Is.EqualTo(2), "B's own entry and the world-wide message");
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(first), "another archive leaves A's cache alone");

        var added = OwnEntry("A", 5);
        var changed = ListFor(Probe("ArchiveOfName", "A"));
        Assert.That(changed, Does.Contain(added), "a changed list is merged again");

        View("SetViewer", "B");
        var otherViewer = ListFor(Probe("ArchiveOfName", "A"));
        Assert.That(otherViewer, Is.Not.SameAs(changed), "another viewer is merged again");

        var replaced = View("ReplaceSpectatorArchive", Probe("NewMessage"));
        var otherSpectatorArchive = ListFor(Probe("ArchiveOfName", "A"));
        Assert.That(otherSpectatorArchive, Is.Not.SameAs(otherViewer), "another spectator archive is merged again");
        Assert.That(otherSpectatorArchive, Does.Contain(replaced));

        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(otherSpectatorArchive), "half the interval reads the cache");
        View("Advance", 0.49f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(otherSpectatorArchive), "just inside the interval");
        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.Not.SameAs(otherSpectatorArchive), "after the interval the view merges again");
    }

    // Inside the interval with unchanged inputs the view takes no route: the second call reads no look target and no
    // player faction. A merge reads the real player factions once, not once per entry.
    [Test]
    public void TheView_DoesNotRouteAgainInsideTheInterval()
    {
        OwnEntry("A", 1);
        View("Add", "Spectator", View("OtherCreatedAt", 2));
        View("Add", "Spectator", View("OtherCreatedAt", 3));
        View("Add", "Spectator", View("OtherCreatedAt", 4));
        View("ResetAllRealCalls");

        var first = ListFor(Probe("ArchiveOfName", "A"));
        Assert.That(first.Cast<object>().Count(), Is.EqualTo(4));
        Assert.That(View("LookTargetReads"), Is.EqualTo(3), "one route per spectator entry");
        Assert.That(View("AllRealCalls"), Is.EqualTo(1), "one read of the real player factions per merge");

        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(first));
        Assert.That(View("LookTargetReads"), Is.EqualTo(3), "the second call takes no route");
        Assert.That(View("AllRealCalls"), Is.EqualTo(1));
    }

    // A command can destroy a caravan while the game is paused. No list count changes and the tick does not move, so the
    // view lists the old arrival for every colony once the interval has passed.
    [Test]
    public void TheView_ListsADestroyedCaravansArrivalAfterTheInterval()
    {
        var caravan = Probe("CaravanOf", "A", 5);
        var arrival = SpectatorEntry(Probe("LetterNaming", Probe("WorldObjectTarget", caravan)), 2);
        View("SetViewer", "B");
        Probe("Install", "B");

        Assert.That(ListFor(Probe("ArchiveOfName", "B")), Does.Not.Contain(arrival));
        View("Destroy", caravan);
        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "B")), Does.Not.Contain(arrival), "inside the interval");
        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "B")), Does.Contain(arrival), "after the interval");
    }

    // One stale entry whose route throws is left out, and the rest of the page is listed. The fault is logged once.
    [Test]
    public void TheView_LeavesOutAnEntryWhoseRouteThrows()
    {
        var own1 = OwnEntry("A", 1);
        View("Add", "Spectator", View("StaleEntryAt", 2));
        var news3 = SpectatorEntry(Probe("NewMessage"), 3);

        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.EqualTo(new[] { own1, news3 }));
        Assert.That(LoggedErrors(), Has.Count.EqualTo(1));
        Assert.That(LoggedErrors()[0], Does.Contain("stale entry"));

        View("Advance", 1f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.EqualTo(new[] { own1, news3 }));
        Assert.That(LoggedErrors(), Has.Count.EqualTo(1), "the same entry logs once");
    }

    // A fault outside one entry's route (here the read of the real player factions) gives the own list, logs once and
    // is kept for the interval, so the tab does not throw and retry on every frame.
    [Test]
    public void TheView_ListsTheOwnArchiveWhenTheMergeThrows()
    {
        OwnEntry("A", 1);
        SpectatorEntry(Probe("NewMessage"), 2);
        Probe("SetAllRealThrows", true);
        View("ResetAllRealCalls");

        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(OwnList("A")));
        Assert.That(LoggedErrors(), Has.Count.EqualTo(1));
        Assert.That(LoggedErrors()[0], Does.Contain("AllReal throws"));

        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(OwnList("A")));
        Assert.That(View("AllRealCalls"), Is.EqualTo(1), "inside the interval the view does not merge again");

        View("Advance", 0.5f);
        Assert.That(ListFor(Probe("ArchiveOfName", "A")), Is.SameAs(OwnList("A")));
        Assert.That(LoggedErrors(), Has.Count.EqualTo(1), "the fault logs once");
    }

    [Test]
    public void TheView_KeyIsTheIdTheArchiveSortsBy()
    {
        Assert.That(View("KeyOf", View("DialogWithId", 7)), Is.EqualTo(7));
        Assert.That(View("KeyOf", View("LetterWithId", 8)), Is.EqualTo(8));
        Assert.That(View("KeyOf", View("MessageWithId", 9)), Is.EqualTo(9));
        Assert.That(View("KeyOf", View("OtherCreatedAt", 1234)), Is.EqualTo(1234));
    }

    // ---- The History tab patch ----

    // The tab's one read of the installed archive's list (decompile RimWorld/MainTabWindow_History.cs:159) takes the
    // view instead.
    [Test]
    public void TheView_ReplacesTheTabsArchiveRead()
    {
        var patch = ClientSource.Root(ViewSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "HistoryTabWorldNewsPatch");
        var attributes = patch.AttributeLists.SelectMany(l => l.Attributes).ToList();
        Assert.That(attributes, Has.Count.EqualTo(1));
        Assert.That(attributes[0].Name.ToString(), Is.EqualTo("HarmonyPatch"));
        Assert.That(attributes[0].ArgumentList!.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "typeof(MainTabWindow_History)", "\"DoMessagesPage\"" }));

        var transpiler = ClientSource.Method(ViewSource, "HistoryTabWorldNewsPatch", "Transpiler");
        var text = Squash(patch.ToString());
        Assert.That(text, Does.Contain("AccessTools.PropertyGetter(typeof(Archive),nameof(Archive.ArchivablesListForReading))"));
        Assert.That(text, Does.Contain("AccessTools.Method(typeof(WorldNewsView),nameof(WorldNewsView.ListFor))"));
        Assert.That(Squash(transpiler.ToString()), Does.Contain("OpCodes.Call"));
        Assert.That(ClientSource.Calls(transpiler), Does.Contain("Log.Error"));
    }

    // Nobody has read the game's IL for this read, so the transpiler matches the getter with either call opcode.
    [TestCase("callvirt")]
    [TestCase("call")]
    public void TheTranspiler_CallsTheViewInPlaceOfTheRead(string opcode)
    {
        var getter = asm.GetType("RimWorld.Archive")!.GetProperty("ArchivablesListForReading")!.GetGetMethod()!;
        var listFor = asm.GetType(ViewType)!.GetMethod("ListFor")!;
        var label = new Label();
        var read = new CodeInstruction(opcode == "call" ? OpCodes.Call : OpCodes.Callvirt, getter) { labels = { label } };
        var before = new CodeInstruction(OpCodes.Ldarg_0);
        var after = new CodeInstruction(OpCodes.Stloc_0);

        var result = Transpile(before, read, after);

        Assert.That(result, Has.Count.EqualTo(3));
        Assert.That(result[0], Is.SameAs(before));
        Assert.That(result[2], Is.SameAs(after));
        Assert.That(result[1].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(result[1].operand, Is.SameAs(listFor));
        Assert.That(result[1].labels, Is.EqualTo(new[] { label }));
        Assert.That(LoggedErrors(), Is.Empty);
    }

    [Test]
    public void TheTranspiler_LogsAnErrorWithoutTheRead()
    {
        var result = Transpile(new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ret));

        Assert.That(result.Select(i => i.opcode), Is.EqualTo(new[] { OpCodes.Ldarg_0, OpCodes.Ret }));
        Assert.That(LoggedErrors(), Has.Count.EqualTo(1));
        Assert.That(LoggedErrors()[0], Does.Contain("DoMessagesPage"));
    }

    // The harness driver (Mp.HistoryView) finds the view by name: Multiplayer.Client.Factions.WorldNewsView and
    // public static List<IArchivable> ListFor(Archive). The built client's metadata pins both.
    [Test]
    public void TheView_IsFoundByName()
    {
        var methods = IlCallScanner.MethodShapes(StockCallTable.ClientAssemblyPath(), ViewType)
            .Where(m => m.Name == "ListFor").ToList();

        Assert.That(methods, Has.Count.EqualTo(1));
        Assert.That(methods[0].IsPublic, Is.True);
        Assert.That(methods[0].IsStatic, Is.True);
        Assert.That(methods[0].ReturnType, Is.EqualTo("System.Collections.Generic.List<RimWorld.IArchivable>"));
        Assert.That(methods[0].ParameterTypes, Is.EqualTo(new[] { "RimWorld.Archive" }));
        Assert.That(IlCallScanner.TypeShapes(StockCallTable.ClientAssemblyPath(), "Multiplayer.Client")
            .Count(t => t.Name == ViewType), Is.EqualTo(1));
    }

    // ---- The marks ----

    [Test]
    public void Marks_KeepInsertionOrderAndTheCap()
    {
        var marks = new SpectatorNewsMarks();
        for (var i = 0; i <= SpectatorNewsMarks.Cap; i++)
            marks.Add("Letter_" + i);

        var saved = marks.ToSaved();
        Assert.That(SpectatorNewsMarks.Cap, Is.EqualTo(500));
        Assert.That(saved, Has.Count.EqualTo(500));
        Assert.That(saved[0], Is.EqualTo("Letter_1"));
        Assert.That(saved[499], Is.EqualTo("Letter_500"));
        Assert.That(marks.Contains("Letter_0"), Is.False);
        Assert.That(marks.Contains("Letter_1"), Is.True);
        Assert.That(marks.Contains("Letter_500"), Is.True);

        var loaded = SpectatorNewsMarks.FromSaved(saved);
        Assert.That(loaded.ToSaved(), Is.EqualTo(saved));
        Assert.That(loaded.Contains("Letter_250"), Is.True);
    }

    [Test]
    public void Marks_ASaveWithoutTheNodeIsEmpty()
    {
        Assert.That(SpectatorNewsMarks.FromSaved(null).ToSaved(), Is.Empty);
        Assert.That(SpectatorNewsMarks.FromSaved(new List<string>()).ToSaved(), Is.Empty);
        Assert.That(SpectatorNewsMarks.FromSaved(null).Contains("Letter_1"), Is.False);
    }

    [Test]
    public void Marks_AreNotAddedTwice()
    {
        var marks = new SpectatorNewsMarks();
        marks.Add("Letter_3");
        marks.Add("Message_4");
        marks.Add("Letter_3");

        Assert.That(marks.ToSaved(), Is.EqualTo(new[] { "Letter_3", "Message_4" }));
        Assert.That(SpectatorNewsMarks.FromSaved(new List<string> { "Letter_3", "Letter_3", "Message_4" }).ToSaved(),
            Is.EqualTo(new[] { "Letter_3", "Message_4" }));
    }

    [Test]
    public void Marks_AboveTheCapOnLoad_KeepTheNewest()
    {
        var saved = Enumerable.Range(0, SpectatorNewsMarks.Cap + 20).Select(i => "Message_" + i).ToList();

        var loaded = SpectatorNewsMarks.FromSaved(saved).ToSaved();

        Assert.That(loaded, Has.Count.EqualTo(SpectatorNewsMarks.Cap));
        Assert.That(loaded[0], Is.EqualTo("Message_20"));
        Assert.That(loaded.Last(), Is.EqualTo("Message_519"));
    }

    // ---- Wiring (syntax) ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static List<string> Conditions(SyntaxNode node) =>
        node.DescendantNodes().OfType<IfStatementSyntax>().Select(i => Squash(i.Condition.ToString())).ToList();

    // The letter reader runs inside the command on every PC. A letter kept in the spectator's archive (world-wide news
    // raised under the spectator) is found there when the issuer's installed archive lacks it.
    [Test]
    public void TheReader_FallsBackToTheSpectatorsArchive()
    {
        var readers = ClientSource.Root(SyncDictFile).DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>()
            .Where(l => l.ParameterList.Parameters.Count == 1 && l.ParameterList.Parameters[0].ToString() == "ByteReader data")
            .Where(l => Squash(l.ToString()).Contains("aisLetterl&&l.ID==id"))
            .ToList();
        Assert.That(readers, Has.Count.EqualTo(1));

        var returns = readers[0].DescendantNodes().OfType<ReturnStatementSyntax>().ToList();
        Assert.That(returns, Has.Count.EqualTo(1));
        var expression = Squash(returns[0].Expression!.ToString());

        Assert.That(expression, Does.Contain("??"));
        Assert.That(expression, Does.Contain("ArchiveRouting.SpectatorArchive()"));
        Assert.That(expression, Is.EqualTo(
            "(Letter)(Find.Archive.ArchivablesListForReading.Find(a=>aisLetterl&&l.ID==id)" +
            "??ArchiveRouting.SpectatorArchive()?.ArchivablesListForReading.Find(a=>aisLetterl&&l.ID==id))"));
    }

    [Test]
    public void WorldComp_SavesTheMarks()
    {
        var fields = ClientSource.Root(WorldCompFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "spectatorOnlyNews")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(fields[0].Declaration.Type.ToString(), Is.EqualTo("SpectatorNewsMarks"));
        Assert.That(fields[0].Modifiers.Select(m => m.Text), Does.Contain("public"));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Not.Null, "a new world has no marks");

        // ExposeData saves the marks right after the quest owners.
        var calls = ClientSource.Calls(ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "ExposeSpectatorOnlyNews"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("ExposeSpectatorOnlyNews"), Is.EqualTo(calls.IndexOf("questOwners.Expose") + 1));

        // One value list under "spectatorOnlyNews", written in Saving and read in LoadingVars only.
        var expose = ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeSpectatorOnlyNews");
        var guard = (IfStatementSyntax)expose.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));
        Assert.That(guard.Statement, Is.InstanceOf<ReturnStatementSyntax>());
        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Collections.Look").ToList();
        Assert.That(looks, Has.Count.EqualTo(1));
        Assert.That(looks[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "refsavedSpectatorOnlyNews", "\"spectatorOnlyNews\"", "LookMode.Value" }));
        Assert.That(Conditions(expose), Does.Contain("Scribe.mode==LoadSaveMode.Saving"));
        Assert.That(Conditions(expose), Does.Contain("Scribe.mode==LoadSaveMode.LoadingVars"));
        Assert.That(Squash(expose.ToString()), Does.Contain("savedSpectatorOnlyNews=spectatorOnlyNews.ToSaved()"));
        Assert.That(Squash(expose.ToString()),
            Does.Contain("spectatorOnlyNews=SpectatorNewsMarks.FromSaved(savedSpectatorOnlyNews)"));
        Assert.That(Squash(expose.ToString()), Does.Contain("savedSpectatorOnlyNews=null"));
    }

    // ---- Driving the compiled view ----

    private object? Probe(string method, params object?[] args) => Call("Probe.World", method, args);

    private object? View(string method, params object?[] args) => Call("Probe.View", method, args);

    private object? Routing(string method, params object?[] args) => Call(RoutingType, method, args);

    // An overloaded method (DisplayRouteOf) is picked by its number of arguments.
    private object? Call(string type, string method, object?[] args) =>
        asm.GetType(type)!.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(m => m.Name == method && m.GetParameters().Length == args.Length)
            .Invoke(null, args);

    private ArchiveRoute DisplayRouteOf(object? item) => (ArchiveRoute)Routing("DisplayRouteOf", item)!;

    private System.Collections.IList ListFor(object? archive) => (System.Collections.IList)Call(ViewType, "ListFor", [archive])!;

    private System.Collections.IList OwnList(string faction) =>
        (System.Collections.IList)asm.GetType("RimWorld.Archive")!.GetProperty("ArchivablesListForReading")!
            .GetValue(Probe("ArchiveOfName", faction))!;

    // A message with this id in a faction's own archive.
    private object OwnEntry(string faction, int id)
    {
        var message = View("MessageWithId", id)!;
        View("Add", faction, message);
        return message;
    }

    // An item given this id and added to the spectator's archive.
    private object SpectatorEntry(object? item, int id)
    {
        item!.GetType().GetField("ID")!.SetValue(item, id);
        View("Add", "Spectator", item);
        return item;
    }

    private List<CodeInstruction> Transpile(params CodeInstruction[] instructions) =>
        ((IEnumerable<CodeInstruction>)Call(TabPatchType, "Transpiler", [instructions.ToList()])!).ToList();

    private List<string> LoggedErrors() => (List<string>)asm.GetType("Verse.Log")!.GetField("errors")!.GetValue(null)!;

    // What WorldNewsView.cs reads beyond the router's stand-ins: the archive's list, the items' creation tick, the tab
    // type, Log.Error, Log.ErrorOnce, Time.realtimeSinceStartup and Multiplayer.RealPlayerFaction (which dereferences the
    // game with a client, as the client's does). Time.frameCount is kept so that a cache kept for one frame still
    // compiles and fails. Probe.View drives the interface: the viewer, the clock, destroyed targets and the marks.
    private const string ViewStandIns =
        """

        namespace RimWorld
        {
            public partial interface IArchivable
            {
                int CreatedTicksGame { get; }
            }

            public partial class Archive
            {
                public List<IArchivable> ArchivablesListForReading => items;
            }

            public partial class ArchivedDialog
            {
                public int CreatedTicksGame => -1;
            }

            // Counts the reads of its look targets (one per route). A stale one throws there, as a cleaned-up quest's
            // part can on an old entry.
            public class OtherArchivable : IArchivable
            {
                public static int lookTargetReads;
                public int created;
                public bool stale;

                Verse.LookTargets IArchivable.LookTargets
                {
                    get
                    {
                        lookTargetReads++;
                        if (stale) throw new System.InvalidOperationException("stale entry");
                        return null;
                    }
                }

                public string GetUniqueLoadID() => "Other_" + created;
                public int CreatedTicksGame => created;
            }

            public class MainTabWindow_History
            {
                private void DoMessagesPage() { }
            }
        }

        namespace Verse
        {
            public abstract partial class Letter
            {
                public int CreatedTicksGame => -1;
            }

            public partial class Message
            {
                public int CreatedTicksGame => -1;
            }

            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static HashSet<int> onceKeys = new HashSet<int>();
                public static void Error(string text) => errors.Add(text);

                public static void ErrorOnce(string text, int key)
                {
                    if (onceKeys.Add(key)) errors.Add(text);
                }
            }
        }

        namespace UnityEngine
        {
            public static class Time
            {
                public static int frameCount;
                public static float realtimeSinceStartup;
            }
        }

        namespace Multiplayer.Client
        {
            public static partial class Multiplayer
            {
                public static RimWorld.Faction RealPlayerFaction => Client != null ? game.RealPlayerFaction : RimWorld.Faction.OfPlayer;
            }

            public partial class MultiplayerGame
            {
                public RimWorld.Faction RealPlayerFaction;
            }
        }

        namespace Probe
        {
            using global::Multiplayer.Client.Factions;
            using RimWorld;
            using RimWorld.Planet;
            using Verse;

            public static class View
            {
                // A colony player's interface: A installed, Faction.OfPlayer and the real player faction A, no tick or
                // command, a later time and frame, no logged errors and no counted reads.
                public static void Reset()
                {
                    FactionAddContext.InTickOrCommand = false;
                    World.Install("A");
                    World.SetOfPlayer("A");
                    global::Multiplayer.Client.Multiplayer.game.RealPlayerFaction = World.A;
                    Advance(100f);
                    Log.errors.Clear();
                    Log.onceKeys.Clear();
                    OtherArchivable.lookTargetReads = 0;
                    PlayerFactions.calls = 0;
                }

                // Real time passes and a new frame starts.
                public static void Advance(float seconds)
                {
                    UnityEngine.Time.realtimeSinceStartup += seconds;
                    UnityEngine.Time.frameCount++;
                }

                public static int LookTargetReads() => OtherArchivable.lookTargetReads;
                public static void ResetAllRealCalls() => PlayerFactions.calls = 0;
                public static int AllRealCalls() => PlayerFactions.calls;

                public static OtherArchivable StaleEntryAt(int ticks) => new OtherArchivable { created = ticks, stale = true };

                // The spectator's faction data gets a new history whose archive holds one item: the list count stays.
                public static IArchivable ReplaceSpectatorArchive(IArchivable item)
                {
                    var history = new History();
                    history.archive.items.Add(item);
                    global::Multiplayer.Client.Multiplayer.game.worldComp.factionData[World.Spectator.loadID] =
                        new global::Multiplayer.Client.FactionWorldData { history = history };
                    return item;
                }

                public static void SetViewer(string name) =>
                    global::Multiplayer.Client.Multiplayer.game.RealPlayerFaction = World.FactionNamed(name);

                public static void RemoveSpectatorData(string _) => World.RemoveFactionData("Spectator");
                public static void RemoveSpectatorFaction(string _) => World.RemoveSpectatorFaction();
                public static void RemoveWorldComp(string _) => World.RemoveWorldComp();
                public static void NotMultifaction(string _) => World.SetMultifaction(false);
                public static void RemoveClient(string _) => World.RemoveClient();
                public static void RemoveClientAndGame(string _) => World.RemoveClientAndGame();

                public static void ClientWithoutGame(string _)
                {
                    World.RemoveClientAndGame();
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                }

                // Destroys a thing or a world object; a destroyed world object leaves the holder, as the game's does.
                public static void Destroy(object target)
                {
                    if (target is Thing thing) thing.destroyed = true;
                    if (target is WorldObject worldObject)
                    {
                        worldObject.destroyed = true;
                        if (worldObject is Caravan caravan) Find.WorldObjects.Caravans.Remove(caravan);
                    }
                }

                public static void Mark(IArchivable item) =>
                    global::Multiplayer.Client.Multiplayer.game.worldComp.spectatorOnlyNews.Add(item.GetUniqueLoadID());

                public static void Add(string faction, IArchivable item) => World.ArchiveOfName(faction).items.Add(item);

                public static int KeyOf(IArchivable item) => WorldNewsView.KeyOf(item);

                public static ArchivedDialog DialogWithId(int id) => new ArchivedDialog { ID = id };
                public static Letter LetterWithId(int id) => new ChoiceLetter { ID = id };
                public static Message MessageWithId(int id) => new Message { ID = id };
                public static OtherArchivable OtherCreatedAt(int ticks) => new OtherArchivable { created = ticks };
            }
        }
        """;
}
