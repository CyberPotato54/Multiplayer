using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// Stage 3 T2 (v0.1.3 quests for a colony): the writers of a colony's rare quest stamps. The writers are read as syntax (the
/// guards and where each one is called from) and the class is compiled from the client file next to stand-ins and driven.
/// </summary>
[TestFixture]
public class QuestCooldownStampsWiringTest
{
    private const string File = "Factions/QuestCooldownStamps.cs";

    private static string Squash(string text) => Regex.Replace(text, @"\s+", "");

    private static string Code()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(text, @"//[^\n]*", "");
    }

    private static List<string> Attributes(string type) =>
        ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type)
            .AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())).ToList();

    [Test]
    public void TheQuestWriterIsAPostfixOfQuestManagerAdd()
    {
        Attributes("QuestCooldownStampOnAdd").Should().Equal(
            "HarmonyPatch(typeof(QuestManager),nameof(QuestManager.Add))");
        var postfix = ClientSource.Method(File, "QuestCooldownStampOnAdd", "Postfix");
        Squash(postfix.ToString()).Should().Contain("QuestCooldownStamps.StampQuest(quest)");
    }

    [Test]
    public void TheQuestWriterGuardsInOrder_ThenWritesTheWorldClockForTheOwner()
    {
        var body = Squash(ClientSource.Method(File, "QuestCooldownStamps", "StampQuest").ToString());
        var order = new[]
        {
            "Multiplayer.Client==null",
            "gameComp is not {multifaction:true}".Replace(" ", ""),
            "!FactionAddContext.InTickOrCommand",
            "root.minRefireDays<=0f",
            "QuestOwners.OwnerOf(quest)",
            "PlayerFactions.IsReal(",
            "table.Set(",
        };
        var at = -1;
        foreach (var part in order)
        {
            var next = body.IndexOf(part, at + 1, StringComparison.Ordinal);
            next.Should().BeGreaterThan(at, $"'{part}' comes after the one before it");
            at = next;
        }

        body.Should().Contain("QuestCooldownKeys.Quest(root.defName)");
        body.Should().Contain("ClockStamps.WorldClock()");
    }

    [Test]
    public void TheIncidentWriterIsAPostfixOfNotifyIncidentFired_AndWritesOnlyInTheWorldTick()
    {
        Attributes("QuestCooldownStampOnIncident").Should().Equal(
            "HarmonyPatch(typeof(StoryState),nameof(StoryState.Notify_IncidentFired))");
        Squash(ClientSource.Method(File, "QuestCooldownStampOnIncident", "Postfix").ToString())
            .Should().Contain("QuestCooldownStamps.StampIncident(__instance,fi)");

        var body = Squash(ClientSource.Method(File, "QuestCooldownStamps", "StampIncident").ToString());
        // The dev future incidents simulation (a synced global command) calls Notify_IncidentFired for simulated incidents.
        body.Should().Contain("if(!AsyncWorldTimeComp.tickingWorld)return;");
        body.Should().Contain("fi.parms.forced");
        body.Should().Contain("fi.parms.target!=storyState.Target");
        body.Should().Contain("storyState.TargetisnotWorld");
        body.Should().Contain("fi.def.minRefireDays<=0f");
        body.Should().Contain("fi.def.WorkerisnotIncidentWorker_GiveQuest");
        body.Should().Contain("PlayerFactions.IsReal(Faction.OfPlayer)");
        body.Should().Contain("QuestCooldownKeys.Incident(fi.def.defName)");
        body.Should().Contain("ClockStamps.WorldClock()");
    }

    [Test]
    public void TheWritersReadNoViewerStateAndDrawNoRandomNumber()
    {
        var code = Code();
        foreach (var token in new[]
                 {
                     "Rand.", "TicksGame", "Find.CurrentMap", "Multiplayer.MapContext", "Multiplayer.RealPlayerFaction",
                     "DateTime", "Find.Selector", "Find.AnyPlayerHomeMap",
                 })
            code.Should().NotContain(token);
    }

    // ---- behaviour on stand-ins ----

    private static AnomalyStubCode Code2() => AnomalyStubCode.Classes(QuestCooldownStubs.All, File, "QuestCooldownStamps");

    [Test]
    public void AQuestOfARootWithNoCooldown_WritesNothing()
    {
        var code = Code2();
        QuestCooldownStubs.Faction(code, 16);
        var quest = QuestCooldownStubs.Quest(code, QuestCooldownStubs.Root(code, "Plain", 0f), 16);

        code.Call("QuestCooldownStamps", "StampQuest", quest);

        QuestCooldownStubs.Table(code).Count.Should().Be(0);
    }

    [Test]
    public void AQuestOwnedByNobody_WritesNothing()
    {
        var code = Code2();
        QuestCooldownStubs.Faction(code, 16);
        var quest = QuestCooldownStubs.Quest(code, QuestCooldownStubs.Root(code, "SanguophageShip", 200f), -1);

        code.Call("QuestCooldownStamps", "StampQuest", quest);

        QuestCooldownStubs.Table(code).Count.Should().Be(0);
    }

    [Test]
    public void TwoColoniesWriteTwoRows_OnTheWorldClock()
    {
        var code = Code2();
        QuestCooldownStubs.Faction(code, 16);
        QuestCooldownStubs.Faction(code, 18);
        var root = QuestCooldownStubs.Root(code, "SanguophageShip", 200f);
        code.Set("ClockStamps", "world", 123_456);

        code.Call("QuestCooldownStamps", "StampQuest", QuestCooldownStubs.Quest(code, root, 16, 1));
        code.Set("ClockStamps", "world", 200_000);
        code.Call("QuestCooldownStamps", "StampQuest", QuestCooldownStubs.Quest(code, root, 18, 2));

        var table = QuestCooldownStubs.Table(code);
        table.Count.Should().Be(2);
        table.Get(16, "quest:SanguophageShip").Should().Be(123_456);
        table.Get(18, "quest:SanguophageShip").Should().Be(200_000);
    }

    [Test]
    public void ANonRealOwner_AMissingTable_NoClientAndNoMultifaction_WriteNothing()
    {
        var code = Code2();
        QuestCooldownStubs.Faction(code, 5, real: false);
        QuestCooldownStubs.Faction(code, 16);
        var root = QuestCooldownStubs.Root(code, "SurveySite", 30f);

        code.Call("QuestCooldownStamps", "StampQuest", QuestCooldownStubs.Quest(code, root, 5));
        QuestCooldownStubs.Table(code).Count.Should().Be(0, "the spectator is no colony");

        code.Set("FactionAddContext", "InTickOrCommand", false);
        code.Call("QuestCooldownStamps", "StampQuest", QuestCooldownStubs.Quest(code, root, 16));
        QuestCooldownStubs.Table(code).Count.Should().Be(0, "the interface writes nothing");
        code.Set("FactionAddContext", "InTickOrCommand", true);

        code.Set("Multiplayer", "Client", null);
        code.Call("QuestCooldownStamps", "StampQuest", QuestCooldownStubs.Quest(code, root, 16));
        QuestCooldownStubs.Table(code).Count.Should().Be(0, "no client");
        code.Set("Multiplayer", "Client", new object());

        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("multifaction")!.SetValue(comp, false);
        code.Call("QuestCooldownStamps", "StampQuest", QuestCooldownStubs.Quest(code, root, 16));
        QuestCooldownStubs.Table(code).Count.Should().Be(0, "no multifaction");
    }

    private static (AnomalyStubCode code, object state, object def) Incident(string worker = "IncidentWorker_GiveQuest",
        float days = 45f)
    {
        var code = Code2();
        QuestCooldownStubs.Faction(code, 16);
        QuestCooldownStubs.Faction(code, 18);
        QuestCooldownStubs.InForce(code, code.Get<object>("Find", "FactionManager").GetType().GetMethod("GetById")!
            .Invoke(code.Get<object>("Find", "FactionManager"), [16]));
        var def = QuestCooldownStubs.New(code, "IncidentDef");
        QuestCooldownStubs.SetField(def, "defName", "GiveQuest_DistressCall");
        QuestCooldownStubs.SetField(def, "minRefireDays", days);
        QuestCooldownStubs.SetField(def, "Worker", QuestCooldownStubs.New(code, worker));
        var state = QuestCooldownStubs.New(code, "StoryState");
        QuestCooldownStubs.SetField(state, "Target", QuestCooldownStubs.New(code, "World"));
        return (code, state, def);
    }

    private static object Fired(AnomalyStubCode code, object state, object def, bool forced = false, object? target = null)
    {
        var parms = QuestCooldownStubs.New(code, "IncidentParms");
        QuestCooldownStubs.SetField(parms, "forced", forced);
        QuestCooldownStubs.SetField(parms, "target", target ?? state.GetType().GetField("Target")!.GetValue(state));
        var fi = QuestCooldownStubs.New(code, "FiringIncident");
        QuestCooldownStubs.SetField(fi, "def", def);
        QuestCooldownStubs.SetField(fi, "parms", parms);
        return fi;
    }

    [Test]
    public void ADistressCallFiredInTheWorldTick_StampsTheColonyInForce()
    {
        var (code, state, def) = Incident();
        code.Set("ClockStamps", "world", 777_000);

        code.Call("QuestCooldownStamps", "StampIncident", state, Fired(code, state, def));

        QuestCooldownStubs.Table(code).Get(16, "incident:GiveQuest_DistressCall").Should().Be(777_000);
        QuestCooldownStubs.Table(code).Get(18, "incident:GiveQuest_DistressCall").Should().BeNull();
    }

    [Test]
    public void TheSimulationAndTheOtherCasesWriteNoIncidentStamp()
    {
        var (code, state, def) = Incident();

        code.Set("AsyncWorldTimeComp", "tickingWorld", false);
        code.Call("QuestCooldownStamps", "StampIncident", state, Fired(code, state, def));
        code.Set("AsyncWorldTimeComp", "tickingWorld", true);
        code.Call("QuestCooldownStamps", "StampIncident", state, Fired(code, state, def, forced: true));
        code.Call("QuestCooldownStamps", "StampIncident", state, Fired(code, state, def, target: new object()));
        QuestCooldownStubs.Table(code).Count.Should().Be(0, "a simulated, forced or other target firing writes nothing");

        var (code2, state2, def2) = Incident(days: 0f);
        code2.Call("QuestCooldownStamps", "StampIncident", state2, Fired(code2, state2, def2));
        QuestCooldownStubs.Table(code2).Count.Should().Be(0, "no cooldown");

        var (code3, state3, def3) = Incident(worker: "IncidentWorker_MakeGameCondition");
        code3.Call("QuestCooldownStamps", "StampIncident", state3, Fired(code3, state3, def3));
        QuestCooldownStubs.Table(code3).Count.Should().Be(0, "not a GiveQuest worker");

        var (code4, state4, def4) = Incident();
        QuestCooldownStubs.InForce(code4, null);
        code4.Call("QuestCooldownStamps", "StampIncident", state4, Fired(code4, state4, def4));
        QuestCooldownStubs.Table(code4).Count.Should().Be(0, "no colony in force");

        var (code5, state5, def5) = Incident(worker: "IncidentWorker_GiveQuest_Map");
        QuestCooldownStubs.SetField(state5, "Target", new object());
        code5.Call("QuestCooldownStamps", "StampIncident", state5, Fired(code5, state5, def5));
        QuestCooldownStubs.Table(code5).Count.Should().Be(0, "a map's state is not the world's");
    }
}
