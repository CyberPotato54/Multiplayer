using System.Reflection;
using HarmonyLib;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// IncidentWorker.CanFireNow and QuestScriptDef.CanRun keep their last answer under the viewing client's TicksGame (and,
/// for a quest, the points), and a hit skips the check's Rand draws. An interface call (the dev menus and tables, and the
/// ritual windows built outside a command: the social card's role-change menu, a psylink target's float menu, and the
/// ability confirmation that CancelTargetableAbilityWithConfirmation asks for; not the faction comms dialog, which is
/// built in the map tick) stamps that cache on one PC, and a later simulated call at the same tick value then
/// skips draws the other PCs make. The fixture compiles the client's UiCanRunCache.cs (with FactionAddContext.cs, which
/// owns the "in a tick or command" test) against stand-ins whose CanFireNow and CanRun keep the game's cache and count
/// their draws, patches the stand-ins with the real patch classes through Harmony, and drives interface, tick and
/// command calls.
/// </summary>
[TestFixture]
public class UiCanRunCacheTest
{
    private const string PatchSource = "Patches/UiCanRunCache.cs";
    private const string ContextSource = "Factions/FactionAddContext.cs";
    private const string Ns = "Multiplayer.Client.";

    private Assembly asm = null!;
    private Harmony harmony = null!;

    [OneTimeSetUp]
    public void CompileAndPatch()
    {
        asm = ClientCompile.Compile("UiCanRunCacheUnderTest", [PatchSource, ContextSource], GameStandIns);

        harmony = new Harmony("tests.ui-can-run-cache." + Guid.NewGuid().ToString("N"));
        foreach (var patch in new[] { "IncidentCanFireNowUi", "QuestCanRunUi" })
            harmony.CreateClassProcessor(asm.GetType(Ns + patch)!).Patch();
    }

    [OneTimeTearDown]
    public void Unpatch() => harmony.UnpatchAll(harmony.Id);

    [SetUp]
    public void FreshGame() => Call("Reset");

    // ---- IncidentWorker.CanFireNow ----

    [Test]
    public void AnInterfaceIncidentCheck_AnswersAndLeavesTheStamp()
    {
        Assert.That(Call("FireIncident"), Is.True);

        Assert.That(Call("IncidentStamp"), Is.EqualTo("0/False"));
        Assert.That(Call("IncidentDraws"), Is.EqualTo(1));
    }

    [Test]
    public void AnInterfaceIncidentCheck_DoesNotMakeALaterTickCallSkipItsDraws()
    {
        Call("FireIncident");

        Call("TickAMap");
        Call("FireIncident");

        Assert.That(Call("IncidentDraws"), Is.EqualTo(2), "the simulated call at the same tick made its own draws");
        Assert.That(Call("IncidentStamp"), Is.EqualTo("100/True"));
    }

    [Test]
    public void AMapTickIncidentCheck_WritesTheStampAndALaterOneHitsIt()
    {
        Call("TickAMap");

        Call("FireIncident");
        Call("FireIncident");

        Assert.That(Call("IncidentStamp"), Is.EqualTo("100/True"));
        Assert.That(Call("IncidentDraws"), Is.EqualTo(1));
    }

    [Test]
    public void AWorldTickIncidentCheck_WritesTheStamp()
    {
        Call("TickTheWorld");

        Call("FireIncident");

        Assert.That(Call("IncidentStamp"), Is.EqualTo("100/True"));
    }

    [Test]
    public void ACommandIncidentCheck_WritesTheStamp()
    {
        Call("ExecuteACommand");

        Call("FireIncident");

        Assert.That(Call("IncidentStamp"), Is.EqualTo("100/True"));
    }

    [Test]
    public void AnInterfaceIncidentCheck_AfterATickCallReadsTheStampAndLeavesItAlone()
    {
        Call("TickAMap");
        Call("FireIncident");
        Call("EndTicks");

        Assert.That(Call("FireIncident"), Is.True);

        Assert.That(Call("IncidentStamp"), Is.EqualTo("100/True"));
        Assert.That(Call("IncidentDraws"), Is.EqualTo(1));
    }

    [Test]
    public void AnInterfaceIncidentCheck_ThatThrows_StillRestoresTheStamp()
    {
        Call("ThrowInIncident");

        Assert.That(() => Call("FireIncident"), NUnit.Framework.Throws.InnerException.TypeOf<InvalidOperationException>());

        Assert.That(Call("IncidentStamp"), Is.EqualTo("0/False"));
    }

    [Test]
    public void WithoutAClient_TheIncidentCheckIsVanilla()
    {
        Call("RemoveClient");

        Call("FireIncident");

        Assert.That(Call("IncidentStamp"), Is.EqualTo("100/True"));
    }

    // ---- QuestScriptDef.CanRun ----

    [Test]
    public void AnInterfaceQuestCheck_AnswersAndLeavesTheStamp()
    {
        Assert.That(Call("RunQuest", 50), Is.True);

        Assert.That(Call("QuestStamp"), Is.EqualTo("0/0/False"));
        Assert.That(Call("QuestDraws"), Is.EqualTo(1));
    }

    [Test]
    public void AnInterfaceQuestCheck_DoesNotMakeALaterTickCallSkipItsDraws()
    {
        Call("RunQuest", 50);

        Call("TickAMap");
        Call("RunQuest", 50);

        Assert.That(Call("QuestDraws"), Is.EqualTo(2), "the simulated call at the same tick and points made its own draws");
        Assert.That(Call("QuestStamp"), Is.EqualTo("100/50/True"));
    }

    [Test]
    public void AMapTickQuestCheck_WritesTheStampAndALaterOneHitsIt()
    {
        Call("TickAMap");

        Call("RunQuest", 50);
        Call("RunQuest", 50);
        Call("RunQuest", 60);

        Assert.That(Call("QuestStamp"), Is.EqualTo("100/60/True"));
        Assert.That(Call("QuestDraws"), Is.EqualTo(2), "the same points hit, other points ran");
    }

    [Test]
    public void ACommandQuestCheck_WritesTheStamp()
    {
        Call("ExecuteACommand");

        Call("RunQuest", 50);

        Assert.That(Call("QuestStamp"), Is.EqualTo("100/50/True"));
    }

    [Test]
    public void TheFloatOverloadFromTheInterface_LeavesTheStampToo()
    {
        Call("RunQuestByPoints", 50f);

        Assert.That(Call("QuestStamp"), Is.EqualTo("0/0/False"));
    }

    [Test]
    public void AnInterfaceQuestCheck_AfterATickCallReadsTheStampAndLeavesItAlone()
    {
        Call("TickAMap");
        Call("RunQuest", 50);
        Call("EndTicks");

        Call("RunQuest", 50);

        Assert.That(Call("QuestStamp"), Is.EqualTo("100/50/True"));
        Assert.That(Call("QuestDraws"), Is.EqualTo(1));
    }

    [Test]
    public void AnInterfaceQuestCheck_ThatThrows_StillRestoresTheStamp()
    {
        Call("ThrowInQuest");

        Assert.That(() => Call("RunQuest", 50), NUnit.Framework.Throws.InnerException.TypeOf<InvalidOperationException>());

        Assert.That(Call("QuestStamp"), Is.EqualTo("0/0/False"));
    }

    [Test]
    public void WithoutAClient_TheQuestCheckIsVanilla()
    {
        Call("RemoveClient");

        Call("RunQuest", 50);

        Assert.That(Call("QuestStamp"), Is.EqualTo("100/50/True"));
    }

    // ---- Other points, nesting, the cell finder's statics ----

    [Test]
    public void AnInterfaceQuestCheckWithOtherPoints_RestoresTheTickStampOfTheFirst()
    {
        Call("TickAMap");
        Call("RunQuest", 60);
        Call("EndTicks");

        Call("RunQuest", 50);

        Assert.That(Call("QuestStamp"), Is.EqualTo("100/60/True"));
        Assert.That(Call("QuestDraws"), Is.EqualTo(2));
    }

    [Test]
    public void ANestedInterfaceCheck_RestoresEveryStampExactly()
    {
        Call("NestInQuest");

        Call("RunQuest", 50);

        Assert.That(Call("QuestStamp"), Is.EqualTo("0/0/False"));
        Assert.That(Call("IncidentStamp"), Is.EqualTo("0/False"));
        Assert.That(Call("QuestDraws"), Is.EqualTo(2), "the outer and the nested same-def check both ran");
        Assert.That(Call("IncidentDraws"), Is.EqualTo(2), "no stamp survives, so the nested check ran in both quest runs");
    }

    [Test]
    public void ANestedInterfaceCheckAfterATickStamp_RestoresThatStamp()
    {
        Call("TickAMap");
        Call("RunQuest", 40);
        Call("EndTicks");
        Call("NestInQuest");

        Call("RunQuest", 50);

        Assert.That(Call("QuestStamp"), Is.EqualTo("100/40/True"));
    }

    [Test]
    public void AnInterfaceQuestCheckThatReachesTheCellFinder_LeavesItsCandidatesAlone()
    {
        Call("FinderOn", 1);

        Call("RunQuest", 50);

        Assert.That(Call("Candidates"), Is.EqualTo("-99999:"));
    }

    [Test]
    public void AnInterfaceQuestCheck_DoesNotMakeALaterTickPickOnAnotherMapReuseTheCandidates()
    {
        Call("FinderOn", 1);
        Call("RunQuest", 50);

        Call("TickAMap");
        Call("FinderOn", 2);
        Call("RunQuest", 60);

        Assert.That(Call("Candidates"), Is.EqualTo("100:2"));
    }

    [Test]
    public void ATickQuestCheckThatReachesTheCellFinder_KeepsItsCandidates()
    {
        Call("TickAMap");
        Call("FinderOn", 1);

        Call("RunQuest", 50);

        Assert.That(Call("Candidates"), Is.EqualTo("100:1"));
    }

    [Test]
    public void AnInterfaceQuestCheckAfterATickPick_RestoresThePickedCandidates()
    {
        Call("TickAMap");
        Call("FinderOn", 1);
        Call("RunQuest", 50);
        Call("EndTicks");
        Call("FinderOn", 2);

        Call("RunQuest", 60);

        Assert.That(Call("Candidates"), Is.EqualTo("100:1"));
    }

    // ---- Prepare and wiring ----

    [Test]
    public void ThePatchesPrepareWhenTheFieldsAreThere()
    {
        foreach (var patch in new[] { "IncidentCanFireNowUi", "QuestCanRunUi" })
            Assert.That(asm.GetType(Ns + patch)!.GetMethod("Prepare", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, null), Is.True);
    }

    [Test]
    public void APatchPrepareFailsLoudWhenAFieldIsGone()
    {
        var rule = asm.GetType(Ns + "UiCanRunCache")!;
        var require = rule.GetMethod("RequireFields", BindingFlags.Static | BindingFlags.Public)!;

        var thrown = Assert.Throws<TargetInvocationException>(
            () => require.Invoke(null, [asm.GetType("RimWorld.IncidentWorker"), new[] { "noSuchField" }]))!;

        Assert.That(thrown.InnerException, Is.TypeOf<InvalidOperationException>());
        Assert.That(thrown.InnerException!.Message, Does.Contain("noSuchField"));
    }

    [Test]
    public void ThePatchesTargetTheTwoCaches()
    {
        var root = ClientSource.Root(PatchSource);
        string TargetOf(string cls) => string.Concat(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == cls).AttributeLists.SelectMany(l => l.Attributes)
            .Single(a => a.Name.ToString() == "HarmonyPatch").ArgumentList!.ToString().Where(c => !char.IsWhiteSpace(c)));

        Assert.That(TargetOf("IncidentCanFireNowUi"), Is.EqualTo("(typeof(IncidentWorker),nameof(IncidentWorker.CanFireNow))"));
        Assert.That(TargetOf("QuestCanRunUi"),
            Is.EqualTo("(typeof(QuestScriptDef),nameof(QuestScriptDef.CanRun),new[]{typeof(Slate),typeof(IIncidentTarget)})"));
    }

    [Test]
    public void EachPatchSavesInThePrefixAndRestoresInAFinalizer()
    {
        foreach (var cls in new[] { "IncidentCanFireNowUi", "QuestCanRunUi" })
        {
            var type = asm.GetType(Ns + cls)!;
            Assert.That(type.GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic), Is.Not.Null, cls);
            Assert.That(type.GetMethod("Finalizer", BindingFlags.Static | BindingFlags.NonPublic), Is.Not.Null, cls);
            Assert.That(type.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic), Is.Null, cls);
        }
    }

    // ---- Driving the compiled patches ----

    private object? Call(string method, params object?[] args)
    {
        var m = asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!;
        return m.Invoke(null, args);
    }

    // Stand-ins: the game's two caches with their keys and draws, and the client state that FactionAddContext reads.
    // CanFireNow and CanRun are the game's bodies (decompile IncidentWorker.cs:140-153, QuestScriptDef.cs:162-198)
    // with the draws of TestRun and CanFireNowSub counted in a probe.
    private const string GameStandIns =
        """
        using System;
        using System.Collections.Generic;

        namespace Verse
        {
            public class Map { }

            public class TickManager { public int TicksGame; }

            public static class Find { public static TickManager TickManager = new TickManager(); }
        }

        namespace RimWorld
        {
            public class Faction
            {
                public string name;
                public bool IsPlayer;
            }

            public class FactionManager
            {
                public Faction ofPlayer;
                public List<Faction> allFactions = new List<Faction>();
                private void RecacheFactions() { }
            }

            public interface IIncidentTarget { }

            public class IncidentParms { }

            public class IncidentWorker
            {
                public int lastCheckCanRunTick;
                public bool lastCanRunResult;
                public bool throwInSub;

                public bool CanFireNow(IncidentParms parms)
                {
                    if (lastCheckCanRunTick == Verse.Find.TickManager.TicksGame)
                    {
                        return lastCanRunResult;
                    }
                    lastCheckCanRunTick = Verse.Find.TickManager.TicksGame;
                    lastCanRunResult = CanFireNowSub(parms);
                    return lastCanRunResult;
                }

                protected virtual bool CanFireNowSub(IncidentParms parms)
                {
                    Probe.Game.incidentDraws++;
                    if (throwInSub) throw new InvalidOperationException("sub");
                    return true;
                }
            }

            public struct LocationCandidate { public int cell; }

            public static class LargeBuildingCellFinder
            {
                public static int lastCalculatedCandidatesTick = -99999;
                public static List<LocationCandidate> locationCandidates = new List<LocationCandidate>();

                // The game's TryFindCell: candidates are recalculated for the map only when the tick differs.
                public static void TryFindCell(int map)
                {
                    if (lastCalculatedCandidatesTick != Verse.Find.TickManager.TicksGame)
                    {
                        locationCandidates.Clear();
                        locationCandidates.Add(new LocationCandidate { cell = map });
                        lastCalculatedCandidatesTick = Verse.Find.TickManager.TicksGame;
                    }
                }
            }

            public class QuestScriptDef
            {
                public int finderMap = -1;
                public bool nestSelf;
                public IncidentWorker nestWorker;

                public int lastCheckCanRunTick;
                public int lastCheckCanRunPoints;
                public bool lastCanRunResult;
                public bool throwInTestRun;

                public bool CanRun(QuestGen.Slate slate, IIncidentTarget target)
                {
                    int var = slate.points;
                    if (lastCheckCanRunTick == Verse.Find.TickManager.TicksGame && lastCheckCanRunPoints == var)
                    {
                        return lastCanRunResult;
                    }
                    lastCheckCanRunTick = Verse.Find.TickManager.TicksGame;
                    lastCheckCanRunPoints = var;
                    try
                    {
                        lastCanRunResult = target != null && TestRun();
                    }
                    catch (Exception)
                    {
                        lastCanRunResult = false;
                        throw;
                    }
                    return lastCanRunResult;
                }

                public bool CanRun(float points, IIncidentTarget target) =>
                    CanRun(new QuestGen.Slate { points = (int)points }, target);

                private bool TestRun()
                {
                    Probe.Game.questDraws++;
                    if (finderMap >= 0) LargeBuildingCellFinder.TryFindCell(finderMap);
                    if (nestSelf)
                    {
                        nestSelf = false;
                        CanRun(new QuestGen.Slate { points = 60 }, new Probe.Target());
                    }
                    if (nestWorker != null) nestWorker.CanFireNow(new IncidentParms());
                    if (throwInTestRun) throw new InvalidOperationException("testrun");
                    return true;
                }
            }
        }

        namespace RimWorld.QuestGen
        {
            public class Slate { public int points; }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client = new object();
                public static MultiplayerGame game;
                public static bool ExecutingCmds;
            }

            public class MultiplayerGame { public Comp.MultiplayerGameComp gameComp; }

            public class AsyncTimeComp { public static Verse.Map tickingMap; }
        }

        namespace Multiplayer.Client.Comp
        {
            public class MultiplayerGameComp { public bool multifaction; }
        }

        namespace Multiplayer.Client.AsyncTime
        {
            public class AsyncWorldTimeComp { public static bool tickingWorld; }
        }

        namespace Probe
        {
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.AsyncTime;
            using RimWorld;

            public class Target : IIncidentTarget { }

            public static class Game
            {
                public static int incidentDraws;
                public static int questDraws;
                static IncidentWorker worker;
                static QuestScriptDef def;

                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame
                    {
                        gameComp = new global::Multiplayer.Client.Comp.MultiplayerGameComp { multifaction = true },
                    };
                    EndTicks();
                    Verse.Find.TickManager.TicksGame = 100;
                    incidentDraws = 0;
                    questDraws = 0;
                    worker = new IncidentWorker();
                    def = new QuestScriptDef();
                    LargeBuildingCellFinder.lastCalculatedCandidatesTick = -99999;
                    LargeBuildingCellFinder.locationCandidates.Clear();
                }

                public static void EndTicks()
                {
                    global::Multiplayer.Client.Multiplayer.ExecutingCmds = false;
                    AsyncWorldTimeComp.tickingWorld = false;
                    AsyncTimeComp.tickingMap = null;
                }

                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void TickAMap() => AsyncTimeComp.tickingMap = new Verse.Map();
                public static void TickTheWorld() => AsyncWorldTimeComp.tickingWorld = true;
                public static void ExecuteACommand() => global::Multiplayer.Client.Multiplayer.ExecutingCmds = true;
                public static void ThrowInIncident() => worker.throwInSub = true;
                public static void ThrowInQuest() => def.throwInTestRun = true;
                public static void FinderOn(int map) => def.finderMap = map;
                public static void NestInQuest()
                {
                    def.nestSelf = true;
                    def.nestWorker = worker;
                }
                public static string Candidates() => LargeBuildingCellFinder.lastCalculatedCandidatesTick + ":" +
                    string.Join(",", LargeBuildingCellFinder.locationCandidates.ConvertAll(c => c.cell.ToString()));

                public static bool FireIncident() => worker.CanFireNow(new IncidentParms());
                public static int IncidentDraws() => incidentDraws;
                public static string IncidentStamp() => worker.lastCheckCanRunTick + "/" + worker.lastCanRunResult;

                public static bool RunQuest(int points) =>
                    def.CanRun(new RimWorld.QuestGen.Slate { points = points }, new Target());
                public static bool RunQuestByPoints(float points) => def.CanRun(points, new Target());
                public static int QuestDraws() => questDraws;
                public static string QuestStamp() =>
                    def.lastCheckCanRunTick + "/" + def.lastCheckCanRunPoints + "/" + def.lastCanRunResult;
            }
        }
        """;
}
