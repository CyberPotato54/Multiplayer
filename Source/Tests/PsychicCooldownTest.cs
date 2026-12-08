using FluentAssertions;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// ANO-10, P1 (v0.1.3 DLC clocks): the psychic ritual cooldown is a row per colony on the world clock. The rule and the table are
/// pure; the five patches are compiled from the client file next to stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class PsychicCooldownTest
{
    private const string File = "Patches/PsychicCooldownColony.cs";

    private static readonly string[] Classes =
    [
        "PsychicCooldownColony", "PsychicRegisterCooldownColony", "PsychicClearCooldownColony", "PsychicClearAllCooldownsColony",
        "PsychicCanInvokeColony", "PsychicCooldownSweepColony",
    ];

    // ---- the rule ----

    [TestCase(1000, 240, 1000 + 600000)]
    [TestCase(0, 0, 0)]
    [TestCase(int.MaxValue - 5, 120, int.MaxValue)]
    public void Available_IsNowPlusTheHoursInLong_ClampedToInt(int now, int hours, int expected) =>
        PsychicCooldownRule.Available(now, hours).Should().Be(expected);

    [TestCase(1000, 1500, 500)]
    [TestCase(1000, 1000, 0)]
    [TestCase(1000, 10, 0)]
    public void Remaining_IsNeverBelowZero(int now, int available, int expected) =>
        PsychicCooldownRule.Remaining(now, available).Should().Be(expected);

    [Test]
    public void Sweep_RemovesTheDueCooldowns_KeepsTheOthers_AndReturnsThePairsInTableOrder()
    {
        var table = new ColonyStampTable();
        table.Set(9, "psychic:Chronophagy", 500);
        table.Set(7, "psychic:SummonAnimals", 1000);
        table.Set(7, "psychic:Skipabduction", 1001);
        table.Set(7, "boss:called", 10);
        table.Set(8, "quest:Something", 20);

        var removed = PsychicCooldownRule.Sweep(table, 1000);

        removed.Should().Equal((7, "SummonAnimals"), (9, "Chronophagy"));
        table.Get(7, "psychic:Skipabduction").Should().Be(1001, "one tick not yet due");
        table.Get(7, "boss:called").Should().Be(10, "a row of another kind stays");
        table.Get(8, "quest:Something").Should().Be(20, "a row of another owner stays");
        table.Count.Should().Be(3);
    }

    [Test]
    public void ACooldownOfOneColony_DoesNotAppearInAnother()
    {
        var table = new ColonyStampTable();
        table.Set(7, ColonyStampKeys.Psychic("SummonAnimals"), PsychicCooldownRule.Available(1000, 240));

        table.Get(8, ColonyStampKeys.Psychic("SummonAnimals")).Should().BeNull();
    }

    // ---- the patches, driven on stand-ins ----

    private const string Stubs = """
        public class Faction { public int loadID; }
        public class Map { }
        public class ResearchProjectDef { public bool IsFinished = true; }
        public class PsychicRitualDef { public string defName; public string label; public int cooldownHours; public ResearchProjectDef researchPrerequisite; }
        public struct AcceptanceReport
        {
            public bool Accepted; public string Reason;
            public AcceptanceReport(string reason) { Accepted = false; Reason = reason; }
            public static AcceptanceReport Yes() { return new AcceptanceReport { Accepted = true }; }
        }
        public class TaggedText { public string text; public string Resolve() { return text; } }
        public static class TextExt
        {
            public static TaggedText Translate(this string key, string arg) { return new TaggedText { text = key + ":" + arg }; }
            public static string ToStringTicksToPeriod(this int ticks) { return ticks + "t"; }
        }
        public class MessageTypeDef { }
        public static class MessageTypeDefOf { public static MessageTypeDef PositiveEvent = new MessageTypeDef(); }
        public static class Messages
        {
            public static List<string> raised = new List<string>();
            public static void Message(TaggedText text, MessageTypeDef type) { raised.Add(text.text + "@" + WorldTickOwnerContext.depth); }
        }
        public static class ModsConfig { public static bool AnomalyActive = true; }
        public static class AsyncWorldTimeComp { public static bool tickingWorld = true; }
        public static class WorldTickOwnerContext
        {
            public static bool Active = true; public static int depth; public static List<string> log = new List<string>();
            public static bool TryPush(Faction f) { if (f == null) return false; depth = f.loadID; log.Add("push" + f.loadID); return true; }
        }
        public static class FactionExtensions { public static void PopFaction() { WorldTickOwnerContext.depth = 0; WorldTickOwnerContext.log.Add("pop"); } }
        public class FactionManager { public Faction GetById(int id) { return new Faction { loadID = id }; } }
        public static class Find { public static FactionManager FactionManager = new FactionManager(); }
        public static class DefDatabase<T> where T : class
        {
            public static Dictionary<string, T> defs = new Dictionary<string, T>();
            public static T GetNamedSilentFail(string name) { T d; defs.TryGetValue(name, out d); return d; }
        }
        public static class ColonyContext
        {
            public static Faction actor; public static Faction current; public static Faction ofMap;
            public static Faction Actor() { return actor; }
            public static Faction Current() { return current; }
            public static Faction OfMap(Map map) { return ofMap; }
        }
        public static class ColonyStamps { public static ColonyStampTable Table = new ColonyStampTable(); }
        public static class ClockStamps { public static int world; public static int WorldClock() { return world; } }
        public static class Multiplayer { public static object Client = new object(); public static bool InInterface; }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class MpUtil { public static List<string> kept = new List<string>(); public static void MarkNoInlining(MethodBase m) { kept.Add(m.Name); } }
        public class GameComponent_PsychicRitualManager
        {
            public void RegisterCooldown(PsychicRitualDef psychicRitualDef) { }
            public void ClearCooldown(PsychicRitualDef psychicRitualDef) { }
            public void ClearAllCooldowns() { }
            public AcceptanceReport CanInvoke(PsychicRitualDef psychicRitualDef, Map map) { return AcceptanceReport.Yes(); }
            public void GameComponentTick() { }
        }
        """;

    private static AnomalyStubCode Code(string stubs = Stubs) =>
        AnomalyStubCode.Classes(stubs + "\n" + CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/ClockRepairRule.cs", "Multifaction/PsychicCooldownRule.cs"),
            File, Classes);

    private static object Faction(AnomalyStubCode code, int id)
    {
        var faction = Activator.CreateInstance(code.Type("Faction"))!;
        code.Type("Faction").GetField("loadID")!.SetValue(faction, id);
        return faction;
    }

    private static object Def(AnomalyStubCode code, string name, int hours, bool researched = true)
    {
        var def = Activator.CreateInstance(code.Type("PsychicRitualDef"))!;
        var type = code.Type("PsychicRitualDef");
        type.GetField("defName")!.SetValue(def, name);
        type.GetField("label")!.SetValue(def, name.ToLowerInvariant());
        type.GetField("cooldownHours")!.SetValue(def, hours);
        var research = Activator.CreateInstance(code.Type("ResearchProjectDef"))!;
        code.Type("ResearchProjectDef").GetField("IsFinished")!.SetValue(research, researched);
        type.GetField("researchPrerequisite")!.SetValue(def, research);
        return def;
    }

    private static void Colony(AnomalyStubCode code, int? actor, int? current = null, int? ofMap = null)
    {
        object? Make(int? id) => id == null ? null : Faction(code, id.Value);
        code.Set("ColonyContext", "actor", Make(actor));
        code.Set("ColonyContext", "current", Make(current ?? actor));
        code.Set("ColonyContext", "ofMap", Make(ofMap ?? current ?? actor));
    }

    private static StubTable Table(AnomalyStubCode code) => new(code.Get<object>("ColonyStamps", "Table"));

    private static void World(AnomalyStubCode code, int now) => code.Set("ClockStamps", "world", now);

    private static bool Register(AnomalyStubCode code, object def) => (bool)code.Call("PsychicRegisterCooldownColony", "Prefix", def)!;

    private static bool Clear(AnomalyStubCode code, object def) => (bool)code.Call("PsychicClearCooldownColony", "Prefix", def)!;

    // The postfix of CanInvoke on an answer that was accepted, as a (accepted, reason) pair.
    private static (bool accepted, string? reason) CanInvoke(AnomalyStubCode code, object def, bool vanillaAccepted = true)
    {
        var result = Activator.CreateInstance(code.Type("AcceptanceReport"))!;
        code.Type("AcceptanceReport").GetField("Accepted")!.SetValue(result, vanillaAccepted);
        code.Type("AcceptanceReport").GetField("Reason")!.SetValue(result, vanillaAccepted ? null : "vanilla reason");
        var args = new object?[] { def, Activator.CreateInstance(code.Type("Map")), result };
        code.Call("PsychicCanInvokeColony", "Postfix", args);
        var after = args[2]!;
        return ((bool)code.Type("AcceptanceReport").GetField("Accepted")!.GetValue(after)!,
            (string?)code.Type("AcceptanceReport").GetField("Reason")!.GetValue(after));
    }

    [Test]
    public void ACast_IsARowOfTheActingColony_OnTheWorldClock_AndSkipsTheOriginal()
    {
        var code = Code();
        Colony(code, 7);
        World(code, 1000);

        Register(code, Def(code, "SummonAnimals", 240)).Should().BeFalse();

        Table(code).Get(7, "psychic:SummonAnimals").Should().Be(1000 + 240 * 2500);
        Table(code).Count.Should().Be(1);
    }

    [Test]
    public void ACast_IsWrittenForTheActor_NotForTheColonyInForce()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        Colony(code, 7, current: 8);
        World(code, 1000);

        Register(code, summon).Should().BeFalse();

        Table(code).Get(7, "psychic:SummonAnimals").Should().Be(1000 + 240 * 2500);
        Table(code).Get(8, "psychic:SummonAnimals").Should().BeNull();
        Table(code).Count.Should().Be(1);
    }

    [Test]
    public void WithNoActor_TheCastRunsTheOriginal_AndNoRowIsWrittenForTheColonyInForce()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        Colony(code, null, current: 8);

        Register(code, summon).Should().BeTrue("the original runs");

        Table(code).Count.Should().Be(0);
    }

    [Test]
    public void AnotherColonysAnswer_IsUnaffectedByTheCast()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        Colony(code, 7);
        World(code, 1000);
        Register(code, summon);

        Colony(code, 7);
        CanInvoke(code, summon).accepted.Should().BeFalse("colony 7 cast it");
        Colony(code, 8);
        CanInvoke(code, summon).accepted.Should().BeTrue("colony 8 did not");
    }

    [Test]
    public void TheReason_IsTheGamesOwnTextWithTheRemainingPeriod_ForTheColonyOfTheMap()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 1);
        Colony(code, 7);
        World(code, 1000);
        Register(code, summon);

        World(code, 1500);
        Colony(code, null, current: 8, ofMap: 7); // the interface: the viewer is colony 8 and looks at colony 7's map

        var answer = CanInvoke(code, summon);

        answer.accepted.Should().BeFalse();
        answer.reason.Should().Be("PsychicRitualOnCooldown:2000t");
    }

    [Test]
    public void TheCooldownEndsOnTheTickItsRowSays()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 1);
        Colony(code, 7);
        World(code, 1000);
        Register(code, summon);

        World(code, 1000 + 2499);
        CanInvoke(code, summon).accepted.Should().BeFalse();
        World(code, 1000 + 2500);
        CanInvoke(code, summon).accepted.Should().BeTrue();
    }

    [Test]
    public void ACooldownLength_DoesNotDependOnTheClockOfTheMapThatReadsIt()
    {
        // Clocks a year apart: the row holds the world clock, and every reader reads the world clock.
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        Colony(code, 7);
        World(code, 3_600_000);
        Register(code, summon);

        World(code, 3_600_000 + 1000);
        CanInvoke(code, summon).reason.Should().Be("PsychicRitualOnCooldown:599000t");
    }

    [Test]
    public void WhenTheOriginalRefuses_ThePostfixLeavesItsAnswerAlone()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        Colony(code, 7);
        World(code, 1000);
        Register(code, summon);

        CanInvoke(code, summon, vanillaAccepted: false).reason.Should().Be("vanilla reason");
    }

    [Test]
    public void ACancel_ClearsTheActingColonysRowOnly()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        World(code, 1000);
        Colony(code, 7);
        Register(code, summon);
        Colony(code, 8);
        Register(code, summon);

        Colony(code, 7);
        Clear(code, summon).Should().BeFalse();

        Table(code).Get(7, "psychic:SummonAnimals").Should().BeNull();
        Table(code).Get(8, "psychic:SummonAnimals").Should().NotBeNull();
    }

    [Test]
    public void TheDevClear_ClearsEveryColonysCooldowns_AndNoOtherRow_AndOnlyInTheCommand()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        World(code, 1000);
        Colony(code, 7);
        Register(code, summon);
        Colony(code, 8);
        Register(code, summon);
        Table(code).Set(8, "boss:called", 5);

        code.Set("Multiplayer", "InInterface", true);
        code.Call("PsychicClearAllCooldownsColony", "Postfix");
        Table(code).Count.Should().Be(3, "the sync prefix skipped the original in the interface; the command clears");

        code.Set("Multiplayer", "InInterface", false);
        code.Call("PsychicClearAllCooldownsColony", "Postfix");
        Table(code).Count.Should().Be(1);
        Table(code).Get(8, "boss:called").Should().Be(5);
    }

    private static void AddDef(AnomalyStubCode code, object def)
    {
        var database = code.Type("DefDatabase`1").MakeGenericType(code.Type("PsychicRitualDef"));
        var defs = (System.Collections.IDictionary)database.GetField("defs")!.GetValue(null)!;
        defs[(string)def.GetType().GetField("defName")!.GetValue(def)!] = def;
    }

    private static void Sweep(AnomalyStubCode code) => code.Call("PsychicCooldownSweepColony", "Postfix");

    private static List<string> Messages(AnomalyStubCode code) => code.Get<List<string>>("Messages", "raised");

    [Test]
    public void TheWorldTickSweep_RemovesTheDueRow_AndRaisesTheMessageUnderTheColonyThatOwnedIt()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 1);
        var chrono = Def(code, "Chronophagy", 1, researched: false);
        AddDef(code, summon);
        AddDef(code, chrono);
        Table(code).Set(7, "psychic:SummonAnimals", 1000);
        Table(code).Set(9, "psychic:Chronophagy", 900);
        Table(code).Set(8, "psychic:SummonAnimals", 1001);
        World(code, 1000);

        Sweep(code);

        Table(code).Get(7, "psychic:SummonAnimals").Should().BeNull();
        Table(code).Get(8, "psychic:SummonAnimals").Should().Be(1001);
        Messages(code).Should().Equal("PsychicRitualCanBeCastAgain:summonanimals@7");
        code.Get<List<string>>("WorldTickOwnerContext", "log").Should().Equal("push7", "pop", "push9", "pop");
    }

    [Test]
    public void TheSweep_ADueRowOfAnUnknownDefGoesWithoutAMessage()
    {
        var code = Code();
        Table(code).Set(7, "psychic:RemovedByAMod", 10);
        World(code, 1000);

        Sweep(code);

        Table(code).Count.Should().Be(0);
        Messages(code).Should().BeEmpty();
    }

    [Test]
    public void TheSweep_RunsOnlyInTheWorldTick_AndOnlyWithAClient()
    {
        var code = Code();
        Table(code).Set(7, "psychic:SummonAnimals", 10);
        World(code, 1000);

        code.Set("AsyncWorldTimeComp", "tickingWorld", false);
        Sweep(code);
        Table(code).Count.Should().Be(1, "not the world tick");

        code.Set("AsyncWorldTimeComp", "tickingWorld", true);
        code.Set("Multiplayer", "Client", null);
        Sweep(code);
        Table(code).Count.Should().Be(1, "no client");
    }

    [Test]
    public void TheSweep_WithoutMultifaction_RaisesTheMessageWithNoPush()
    {
        var code = Code();
        AddDef(code, Def(code, "SummonAnimals", 1));
        Table(code).Set(7, "psychic:SummonAnimals", 10);
        World(code, 1000);
        code.Set("WorldTickOwnerContext", "Active", false);

        Sweep(code);

        Messages(code).Should().Equal("PsychicRitualCanBeCastAgain:summonanimals@0");
        code.Get<List<string>>("WorldTickOwnerContext", "log").Should().BeEmpty();
    }

    // ---- no client, no colony ----

    [Test]
    public void WithoutAClient_NothingIsWritten_AndTheOriginalsRun()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        code.Set("Multiplayer", "Client", null);
        Colony(code, 7);

        Register(code, summon).Should().BeTrue();
        Clear(code, summon).Should().BeTrue();
        CanInvoke(code, summon).accepted.Should().BeTrue();
        Table(code).Count.Should().Be(0);
    }

    [Test]
    public void WithNoActingColony_TheOriginalsRun_SoTheGamesOwnTableIsUsed()
    {
        var code = Code();
        var summon = Def(code, "SummonAnimals", 240);
        Colony(code, null);

        Register(code, summon).Should().BeTrue();
        Clear(code, summon).Should().BeTrue();
        Table(code).Count.Should().Be(0);
    }

    // ---- fail cases ----

    [Test]
    public void Prepare_WithAllFiveTargets_AppliesAndKeepsThemOutOfInlining()
    {
        var code = Code();

        code.Call("PsychicRegisterCooldownColony", "Prepare").Should().Be(true);

        code.Get<List<string>>("MpUtil", "kept").Should().BeEquivalentTo(
            "RegisterCooldown", "ClearCooldown", "ClearAllCooldowns", "CanInvoke", "GameComponentTick");
        code.Get<List<string>>("Log", "errors").Should().BeEmpty();
    }

    [Test]
    public void Prepare_WhenOneTargetIsMissing_TurnsEveryPatchOff_AndLogsOneError()
    {
        var code = Code(Stubs.Replace("public void ClearCooldown(PsychicRitualDef psychicRitualDef) { }", ""));

        foreach (var patch in Classes.Skip(1))
            code.Call(patch, "Prepare").Should().Be(false, patch);

        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("ClearCooldown");
    }

    // ---- wiring ----

    [Test]
    public void TheWriters_ReadTheActor_AndNoPatchReadsTheViewersFactionAsTheActor()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));

        text.Should().Contain("ColonyContext.Actor()");
        text.Should().Contain("ColonyContext.OfMap(map)");
        text.Should().NotContain("RealPlayerFaction");
        text.Should().NotContain("Faction.OfPlayer");
    }

    [Test]
    public void TheSweep_PushesTheOwnerThroughWorldTickOwnerContext()
    {
        var text = string.Concat(System.IO.File.ReadAllText(ClientSource.File(File)).Where(c => !char.IsWhiteSpace(c)));

        text.Should().Contain("WorldTickOwnerContext.TryPush(faction)");
        text.Should().Contain("AsyncWorldTimeComp.tickingWorld");
    }
}
