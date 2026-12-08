using System.Reflection;
using FluentAssertions;
using HarmonyLib;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// BIO-1, B1 (v0.1.3 DLC clocks): the mech boss summon wait and wave tier are a colony's, on the world clock. The rule is pure; the
/// patches are compiled from the client file next to stand-ins with the shape of the game's methods (checked against the decompile of
/// game 1.6.4871) and applied by Harmony, as the mod does.
/// </summary>
[TestFixture]
public class BossgroupColonyTest
{
    private const string File = "Patches/BossgroupColony.cs";
    private const int Year = 3_600_000;

    private static readonly string[] Classes =
    [
        "BossgroupColony", "BossgroupCanResolveColony", "BossgroupIsDisabledColony", "BossgroupLetterColony", "BossgroupDebugResetColony",
        "BossgroupNotifyCalledColony", "BossgroupTimesColony", "BossgroupResetProgressColony",
    ];

    // ---- the rule ----

    [TestCase(1000, 1000 - 119999, true)]
    [TestCase(1000, 1000 - 120000, false)]
    [TestCase(1000, BossgroupRule.Unset, false)]
    [TestCase(int.MaxValue, int.MinValue + 1, false)]
    public void OnCooldown_IsTheGamesTwoDayWait(int now, int last, bool expected) =>
        BossgroupRule.OnCooldown(now, last).Should().Be(expected);

    [TestCase(BossgroupRule.Unset, false)]
    [TestCase(0, false)]
    [TestCase(1, true)]
    public void IsSet_IsTheGamesFirstCallTest(int last, bool expected) => BossgroupRule.IsSet(last).Should().Be(expected);

    [Test]
    public void AColonysCall_LeavesAnotherColonysStampAndCountAtTheirDefaults()
    {
        var table = new ColonyStampTable();
        table.Set(7, ColonyStampKeys.BossCalled, 5000);
        table.Set(7, ColonyStampKeys.BossTimes("Diabolus"), 1);

        table.GetOr(8, ColonyStampKeys.BossCalled, BossgroupRule.Unset).Should().Be(BossgroupRule.Unset);
        table.GetOr(8, ColonyStampKeys.BossTimes("Diabolus"), 0).Should().Be(0);
    }

    // ---- stand-ins with the shape of the game's methods ----

    private const string Stubs = """
        public class Faction { public int loadID; }
        public class TickManager { public int ticks; public int TicksGame { get { return ticks; } } }
        public class BossgroupDef { public string defName; }
        public class GameComponent_Bossgroup
        {
            public int lastBossgroupCalled = -9999999;
            public Dictionary<BossgroupDef, int> timesCalledBossgroups = new Dictionary<BossgroupDef, int>();
            public int NumTimesCalledBossgroup(BossgroupDef bossgroupDef)
            {
                if (!timesCalledBossgroups.ContainsKey(bossgroupDef)) { timesCalledBossgroups.Add(bossgroupDef, 0); }
                return timesCalledBossgroups[bossgroupDef];
            }
            public void ResetProgress() { timesCalledBossgroups.Clear(); }
            public void Notify_BossgroupCalled(BossgroupDef bossgroupDef)
            {
                lastBossgroupCalled = Find.TickManager.TicksGame;
                if (timesCalledBossgroups.ContainsKey(bossgroupDef)) { timesCalledBossgroups[bossgroupDef]++; } else { timesCalledBossgroups.Add(bossgroupDef, 0); }
            }
        }
        public static class Find { public static TickManager TickManager = new TickManager(); public static GameComponent_Bossgroup BossgroupManager = new GameComponent_Bossgroup(); }
        public class BossgroupWorker
        {
            public virtual string CanResolve(object caller)
            {
                int lastBossgroupCalled = Find.BossgroupManager.lastBossgroupCalled;
                int num = Find.TickManager.TicksGame - lastBossgroupCalled;
                if (num < 120000) { return "avail:" + (120000 - num); }
                return "ok";
            }
        }
        public class Command_CallBossgroup
        {
            private bool IsDisabled(out string reason)
            {
                int lastBossgroupCalled = Find.BossgroupManager.lastBossgroupCalled;
                int num = Find.TickManager.TicksGame - lastBossgroupCalled;
                if (num < 120000) { reason = "avail:" + (120000 - num); return true; }
                reason = null;
                return false;
            }
        }
        public class CompUseEffect_CallBossgroup
        {
            public bool ShouldSendSpawnLetter { get { if (Find.BossgroupManager.lastBossgroupCalled > 0) { return false; } return true; } }
        }
        public static class DebugToolsMisc
        {
            private static void ResetBossgroupCooldown() { Find.BossgroupManager.lastBossgroupCalled = Find.TickManager.TicksGame - 120000; }
        }
        public static class ColonyContext
        {
            public static Faction actor; public static Faction current;
            public static Faction Actor() { return actor; }
            public static Faction Current() { return current; }
        }
        public static class ColonyStamps { public static ColonyStampTable Table = new ColonyStampTable(); }
        public static class ClockStamps
        {
            public static int world;
            public static int WorldClock() { return world; }
            public static int WorldClock(TickManager tm) { return world; }
        }
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class MpUtil { public static void MarkNoInlining(MethodBase m) { } }
        """;

    private static AnomalyStubCode Code(string stubs = Stubs) => AnomalyStubCode.Classes(
        stubs + "\n" + CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/ClockRepairRule.cs", "Multifaction/BossgroupRule.cs"), File, Classes);

    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static MethodInfo Prefix(AnomalyStubCode code, string patch) => code.Type(patch).GetMethod("Prefix", Any)!;

    private static MethodInfo Transpiler(AnomalyStubCode code, string patch) => code.Type(patch).GetMethod("Transpiler", Any)!;

    private static Harmony PatchAll(AnomalyStubCode code)
    {
        var harmony = new Harmony("tests.bossgroup-colony." + Guid.NewGuid().ToString("N"));
        void T(MethodBase original, string patch) => harmony.Patch(original, transpiler: new HarmonyMethod(Transpiler(code, patch)));
        void P(MethodBase original, string patch) => harmony.Patch(original, prefix: new HarmonyMethod(Prefix(code, patch)));
        var manager = code.Type("GameComponent_Bossgroup");

        T(code.Type("BossgroupWorker").GetMethod("CanResolve", Any)!, "BossgroupCanResolveColony");
        T(code.Type("Command_CallBossgroup").GetMethod("IsDisabled", Any)!, "BossgroupIsDisabledColony");
        T(code.Type("CompUseEffect_CallBossgroup").GetProperty("ShouldSendSpawnLetter")!.GetGetMethod()!, "BossgroupLetterColony");
        T(code.Type("DebugToolsMisc").GetMethod("ResetBossgroupCooldown", Any)!, "BossgroupDebugResetColony");
        P(manager.GetMethod("Notify_BossgroupCalled")!, "BossgroupNotifyCalledColony");
        P(manager.GetMethod("NumTimesCalledBossgroup")!, "BossgroupTimesColony");
        P(manager.GetMethod("ResetProgress")!, "BossgroupResetProgressColony");
        return harmony;
    }

    private static object Faction(AnomalyStubCode code, int id)
    {
        var faction = Activator.CreateInstance(code.Type("Faction"))!;
        code.Type("Faction").GetField("loadID")!.SetValue(faction, id);
        return faction;
    }

    private static void Colony(AnomalyStubCode code, int? id)
    {
        var faction = id == null ? null : Faction(code, id.Value);
        code.Set("ColonyContext", "actor", faction);
        code.Set("ColonyContext", "current", faction);
    }

    // The writer's colony and the reader's differ: a pawn of colony `actor` acts where colony `current` is the one in force for readers.
    private static void Split(AnomalyStubCode code, int? actor, int? current)
    {
        code.Set("ColonyContext", "actor", actor == null ? null : Faction(code, actor.Value));
        code.Set("ColonyContext", "current", current == null ? null : Faction(code, current.Value));
    }

    private static void Clocks(AnomalyStubCode code, int map, int world)
    {
        var tm = code.Get<object>("Find", "TickManager");
        tm.GetType().GetField("ticks")!.SetValue(tm, map);
        code.Set("ClockStamps", "world", world);
    }

    private static object Manager(AnomalyStubCode code) => code.Get<object>("Find", "BossgroupManager");

    private static object Def(AnomalyStubCode code, string name)
    {
        var def = Activator.CreateInstance(code.Type("BossgroupDef"))!;
        code.Type("BossgroupDef").GetField("defName")!.SetValue(def, name);
        return def;
    }

    private static StubTable Table(AnomalyStubCode code) => new(code.Get<object>("ColonyStamps", "Table"));

    private static string CanResolve(AnomalyStubCode code) =>
        (string)code.Type("BossgroupWorker").GetMethod("CanResolve")!.Invoke(Activator.CreateInstance(code.Type("BossgroupWorker")), [null])!;

    private static (bool disabled, string? reason) IsDisabled(AnomalyStubCode code)
    {
        var args = new object?[] { null };
        var disabled = (bool)code.Type("Command_CallBossgroup").GetMethod("IsDisabled", Any)!
            .Invoke(Activator.CreateInstance(code.Type("Command_CallBossgroup")), args)!;
        return (disabled, (string?)args[0]);
    }

    private static bool Letter(AnomalyStubCode code) =>
        (bool)code.Type("CompUseEffect_CallBossgroup").GetProperty("ShouldSendSpawnLetter")!
            .GetValue(Activator.CreateInstance(code.Type("CompUseEffect_CallBossgroup")))!;

    private static int Times(AnomalyStubCode code, object def) =>
        (int)Manager(code).GetType().GetMethod("NumTimesCalledBossgroup")!.Invoke(Manager(code), [def])!;

    private static void Call(AnomalyStubCode code, object def) =>
        Manager(code).GetType().GetMethod("Notify_BossgroupCalled")!.Invoke(Manager(code), [def]);

    private static int VanillaStamp(AnomalyStubCode code) => (int)Manager(code).GetType().GetField("lastBossgroupCalled")!.GetValue(Manager(code))!;

    private static int VanillaEntries(AnomalyStubCode code) =>
        ((System.Collections.IDictionary)Manager(code).GetType().GetField("timesCalledBossgroups")!.GetValue(Manager(code))!).Count;

    // ---- behaviour ----

    [Test]
    public void AColonysCall_BlocksItsOwnSummon_AndLeavesAnotherColonyReadyAtWaveZero()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            var diabolus = Def(code, "Diabolus");
            Clocks(code, map: 900, world: 5000);
            Colony(code, 7);

            Times(code, diabolus).Should().Be(0);
            Call(code, diabolus);

            Table(code).Get(7, "boss:called").Should().Be(5000);
            Table(code).Get(7, "boss:times:Diabolus").Should().Be(1);
            CanResolve(code).Should().Be("avail:120000");
            IsDisabled(code).Should().Be((true, "avail:120000"));
            Letter(code).Should().BeFalse("colony 7 called, so its first call letter is over");
            Times(code, diabolus).Should().Be(1);

            Colony(code, 8);
            CanResolve(code).Should().Be("ok");
            IsDisabled(code).Should().Be((false, null));
            Letter(code).Should().BeTrue("colony 8 never called, so its first call letter is still to come");
            Times(code, diabolus).Should().Be(0);
            Table(code).Get(8, "boss:called").Should().BeNull();

            VanillaStamp(code).Should().Be(-9999999, "the game's own field is not written");
            VanillaEntries(code).Should().Be(0, "the tier getter adds no zero entry");
            code.Get<List<string>>("Log", "errors").Should().BeEmpty();
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheCall_IsWrittenForTheActor_NotForTheColonyInForce()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            var diabolus = Def(code, "Diabolus");
            Clocks(code, map: 900, world: 5000);
            Split(code, actor: 7, current: 8);

            Call(code, diabolus);

            Table(code).Get(7, "boss:called").Should().Be(5000);
            Table(code).Get(7, "boss:times:Diabolus").Should().Be(1);
            Table(code).Get(8, "boss:called").Should().BeNull("the colony in force is not the actor");
            Table(code).Get(8, "boss:times:Diabolus").Should().BeNull();
            VanillaStamp(code).Should().Be(-9999999);
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void WithNoActor_TheCallRunsTheOriginal_AndNoColonysRowIsWritten()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            Clocks(code, map: 900, world: 5000);
            Split(code, actor: null, current: 8);

            Call(code, Def(code, "Diabolus"));

            Table(code).Count.Should().Be(0);
            VanillaStamp(code).Should().Be(900, "the original wrote the game's field");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheWait_IsTheSameTwoDays_OnClocksAYearApart()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            var diabolus = Def(code, "Diabolus");
            Colony(code, 7);
            Clocks(code, map: 900, world: Year); // the map is a year behind the world
            Call(code, diabolus);

            Clocks(code, map: 900 + 119999, world: Year + 119999);
            CanResolve(code).Should().Be("avail:1");
            Clocks(code, map: 900 + 120000, world: Year + 120000);
            CanResolve(code).Should().Be("ok");

            // the same call stamped, and read, with the map a year ahead of the world: the map's clock plays no part
            Clocks(code, map: 2 * Year, world: Year + 100);
            CanResolve(code).Should().Be("avail:" + (120000 - 100));
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheWaveTier_CountsPerColony_AndAResetClearsTheActingColonysCountsOnly()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            var diabolus = Def(code, "Diabolus");
            Clocks(code, 0, 5000);
            Colony(code, 7);
            Call(code, diabolus);
            Call(code, diabolus);
            Colony(code, 8);
            Call(code, diabolus);

            Table(code).Get(7, "boss:times:Diabolus").Should().Be(2);
            Table(code).Get(8, "boss:times:Diabolus").Should().Be(1);

            Colony(code, 7);
            Manager(code).GetType().GetMethod("ResetProgress")!.Invoke(Manager(code), null);

            Table(code).Get(7, "boss:times:Diabolus").Should().BeNull();
            Table(code).Get(8, "boss:times:Diabolus").Should().Be(1);
            Table(code).Get(7, "boss:called").Should().Be(5000, "a reset of the tiers keeps the summon stamp");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void TheDevReset_SetsTheActingColonysStampTwoDaysBack_OnTheWorldClock()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            Clocks(code, map: 900, world: 300000);
            Colony(code, 7);

            code.Type("DebugToolsMisc").GetMethod("ResetBossgroupCooldown", Any)!.Invoke(null, null);

            Table(code).Get(7, "boss:called").Should().Be(300000 - 120000);
            VanillaStamp(code).Should().Be(-9999999);
            CanResolve(code).Should().Be("ok", "a stamp two days back is no wait");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    // ---- fail cases ----

    [Test]
    public void ABodyWithOtherCounts_LogsOneErrorNamingThePatch_AndLeavesTheWholeRuleOff()
    {
        // CanResolve with a second read of the stamp (a game update): its transpiler changes nothing, so Active is false and every
        // other patch runs the game's own way.
        const string line = "int num = Find.TickManager.TicksGame - lastBossgroupCalled;";
        var first = Stubs.IndexOf(line, StringComparison.Ordinal); // the CanResolve body comes first
        var code = Code(Stubs[..first] +
            "int num = Find.TickManager.TicksGame - Find.BossgroupManager.lastBossgroupCalled + (lastBossgroupCalled - lastBossgroupCalled);" +
            Stubs[(first + line.Length)..]);
        var harmony = PatchAll(code);
        try
        {
            code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should()
                .Contain("BossgroupColony (BossgroupWorker.CanResolve)").And.Contain("expected 1 reads");

            var diabolus = Def(code, "Diabolus");
            Clocks(code, map: 900, world: 5000);
            Colony(code, 7);
            Call(code, diabolus);

            Table(code).Count.Should().Be(0, "the writer ran the original");
            VanillaStamp(code).Should().Be(900, "on the game's own clock");
            IsDisabled(code).Should().Be((true, "avail:120000"), "the readers that did apply read the game's field and clock");
            Colony(code, 8);
            IsDisabled(code).Should().Be((true, "avail:120000"), "shared again, exactly as in 0.1.2");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void AFirstCallLetterBodyWithOtherCounts_LeavesTheWholeRuleOff_SoTheWriterRunsTheOriginal()
    {
        // The letter reader is one of the set: with its transpiler unapplied the writer and the readers must all run the game's way, or the
        // letter would read the game's field while a colony's call went into the table.
        var code = Code(Stubs.Replace("if (Find.BossgroupManager.lastBossgroupCalled > 0) { return false; }",
            "if (Find.BossgroupManager.lastBossgroupCalled > 0 || Find.BossgroupManager.lastBossgroupCalled > 1) { return false; }"));
        var harmony = PatchAll(code);
        try
        {
            code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("CompUseEffect_CallBossgroup");
            code.Get<bool>("BossgroupColony", "LetterApplied").Should().BeFalse();

            Clocks(code, map: 900, world: 5000);
            Colony(code, 7);
            Call(code, Def(code, "Diabolus"));

            Table(code).Count.Should().Be(0, "the writer ran the original");
            VanillaStamp(code).Should().Be(900);
            CanResolve(code).Should().Be("avail:120000", "the other readers read the game's field");
            Colony(code, 8);
            CanResolve(code).Should().Be("avail:120000", "shared again, exactly as in 0.1.2");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    [Test]
    public void AMissingReaderTarget_LogsOneError_AndTheOthersStayConsistent()
    {
        var code = Code(Stubs.Replace("private bool IsDisabled(out string reason)", "private bool IsDisabledRenamed(out string reason)"));
        code.Call("BossgroupIsDisabledColony", "Prepare").Should().Be(false);
        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("BossgroupColony (Command_CallBossgroup.IsDisabled)");
        code.Get<bool>("BossgroupColony", "IsDisabledApplied").Should().BeFalse("so Active stays false");
    }

    [Test]
    public void AMissingPrefixTarget_TurnsThePrefixesOff_WithOneError()
    {
        var code = Code(Stubs.Replace("public void ResetProgress() { timesCalledBossgroups.Clear(); }", ""));

        code.Call("BossgroupNotifyCalledColony", "Prepare").Should().Be(false);
        code.Call("BossgroupTimesColony", "Prepare").Should().Be(false);
        code.Call("BossgroupResetProgressColony", "Prepare").Should().Be(false);

        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("ResetProgress");
    }

    [Test]
    public void WithoutAClient_TheOriginalsRun()
    {
        var code = Code();
        var harmony = PatchAll(code);
        try
        {
            code.Set("Multiplayer", "Client", null);
            Clocks(code, 900, 5000);
            Colony(code, 7);
            Call(code, Def(code, "Diabolus"));

            Table(code).Count.Should().Be(0);
            VanillaStamp(code).Should().Be(900);
            CanResolve(code).Should().Be("avail:120000");
        }
        finally { harmony.UnpatchAll(harmony.Id); }
    }

    // ---- wiring ----

    [Test]
    public void OnlyTheDevStoreHelperAssignsTheGamesField_AndNoPatchReadsTheViewerAsTheActor()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));
        var squashed = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

        System.Text.RegularExpressions.Regex.Matches(squashed, @"manager\.lastBossgroupCalled=").Count.Should().Be(1);
        squashed.Should().Contain("ColonyContext.Actor()");
        squashed.Should().NotContain("RealPlayerFaction").And.NotContain("Faction.OfPlayer");
    }
}
