using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// ANO-9, A4 (v0.1.3 DLC clocks): the wait between two new metalhorror implants is one value per colony on the world clock. The
/// rule is pure; the two prefixes are compiled from the client file next to stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class MetalhorrorCooldownTest
{
    private const string File = "Patches/MetalhorrorCooldownColony.cs";

    private static readonly string[] Classes = ["MetalhorrorCooldownColony", "MetalhorrorNotifyColony", "MetalhorrorCanOccurColony"];

    // ---- the rule ----

    [TestCase(0, MetalhorrorCooldown.Unset, true)]
    [TestCase(1799999, 0, false)]
    [TestCase(1800000, 0, true)]
    [TestCase(1800001, 0, true)]
    [TestCase(5000, 5000, false)]
    [TestCase(int.MaxValue, int.MinValue + 1, true)]
    public void Occurs_IsTheGamesThirtyDayWait(int now, int last, bool expected) =>
        MetalhorrorCooldown.Occurs(now, last).Should().Be(expected);

    [Test]
    public void Occurs_UsesLongArithmetic_SoAStampFarBelowNowNeverWrapsToANegativeGap() =>
        MetalhorrorCooldown.Occurs(2_000_000_000, -2_000_000_000).Should().BeTrue();

    // ---- the table: one colony's stamp is not another's ----

    [Test]
    public void AColonysStamp_LeavesAnotherColonyAtTheDefault()
    {
        var table = new ColonyStampTable();
        table.Set(7, ColonyStampKeys.AnomalyBiosignature, 5000);

        MetalhorrorCooldown.Occurs(100000, table.GetOr(7, ColonyStampKeys.AnomalyBiosignature, MetalhorrorCooldown.Unset))
            .Should().BeFalse("colony 7 implanted 95,000 ticks ago");
        MetalhorrorCooldown.Occurs(100000, table.GetOr(8, ColonyStampKeys.AnomalyBiosignature, MetalhorrorCooldown.Unset))
            .Should().BeTrue("colony 8 never was implanted");
    }

    // ---- the prefixes, driven on stand-ins ----

    private const string Stubs = """
        public class Faction { public int loadID; }
        public static class ColonyContext
        {
            public static Faction actor; public static Faction current;
            public static Faction Actor() { return actor; }
            public static Faction Current() { return current; }
        }
        public static class ColonyStamps { public static ColonyStampTable Table = new ColonyStampTable(); }
        public static class ClockStamps { public static int world; public static int WorldClock() { return world; } }
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class MpUtil { public static List<string> kept = new List<string>(); public static void MarkNoInlining(MethodBase m) { kept.Add(m.Name); } }
        public class GameComponent_Anomaly
        {
            public void Notify_NewMetalhorrorBiosignatureImplanted() { }
            public bool CanNewMetalhorrorBiosignatureImplantOccur { get { return true; } }
        }
        """;

    private static AnomalyStubCode Code(string stubs = Stubs) =>
        AnomalyStubCode.Classes(stubs + "\n" + CommonText.Of("Multifaction/ColonyStampTable.cs", "Multifaction/MetalhorrorCooldown.cs"),
            File, Classes);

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

    private static StubTable Table(AnomalyStubCode code) => new(code.Get<object>("ColonyStamps", "Table"));

    private static bool Notify(AnomalyStubCode code) => (bool)code.Call("MetalhorrorNotifyColony", "Prefix")!;

    private static (bool runsOriginal, bool occurs) CanOccur(AnomalyStubCode code)
    {
        var args = new object?[] { false };
        var runs = (bool)code.Call("MetalhorrorCanOccurColony", "Prefix", args)!;
        return (runs, (bool)args[0]!);
    }

    [Test]
    public void TheImplant_StampsTheActingColonyOnTheWorldClock_AndSkipsTheOriginal()
    {
        var code = Code();
        Colony(code, 7);
        code.Set("ClockStamps", "world", 5000);

        Notify(code).Should().BeFalse();

        Table(code).Get(7, ColonyStampKeys.AnomalyBiosignature).Should().Be(5000);
        Table(code).Get(8, ColonyStampKeys.AnomalyBiosignature).Should().BeNull();
    }

    [Test]
    public void TheWait_IsJudgedOnTheWorldClockForTheColonyThatAsks()
    {
        var code = Code();
        Table(code).Set(7, ColonyStampKeys.AnomalyBiosignature, 5000);

        Colony(code, 7);
        code.Set("ClockStamps", "world", 5000 + 1799999);
        CanOccur(code).Should().Be((false, false), "colony 7 waits one more tick; the original is skipped");
        code.Set("ClockStamps", "world", 5000 + 1800000);
        CanOccur(code).Should().Be((false, true));

        Colony(code, 8);
        code.Set("ClockStamps", "world", 6000);
        CanOccur(code).Should().Be((false, true), "colony 8 has no stamp, so the default lets it occur");
    }

    [Test]
    public void WithoutAClient_BothPrefixesRunTheOriginal_AndTheTableIsUntouched()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        Colony(code, 7);

        Notify(code).Should().BeTrue();
        CanOccur(code).runsOriginal.Should().BeTrue();
        Table(code).Count.Should().Be(0);
    }

    [Test]
    public void WithNoActingColony_BothPrefixesRunTheOriginal_SoTheyStayTogether()
    {
        var code = Code();
        Colony(code, null);

        Notify(code).Should().BeTrue();
        CanOccur(code).runsOriginal.Should().BeTrue();
        Table(code).Count.Should().Be(0);
    }

    [Test]
    public void AnImplantInTheInterface_ReadsNoViewerColony_BecauseTheWriterIsTheActorAndNotTheViewer()
    {
        var code = Code();
        code.Set("ColonyContext", "actor", null);
        code.Set("ColonyContext", "current", Faction(code, 9));

        Notify(code).Should().BeTrue("the actor is null in the interface");
        Table(code).Count.Should().Be(0);
    }

    // ---- fail cases ----

    [Test]
    public void Prepare_WithBothTargets_ApplyAndKeepThemOutOfInlining()
    {
        var code = Code();

        code.Call("MetalhorrorNotifyColony", "Prepare").Should().Be(true);
        code.Call("MetalhorrorCanOccurColony", "Prepare").Should().Be(true);

        code.Get<List<string>>("MpUtil", "kept").Distinct().Should().BeEquivalentTo(
            "Notify_NewMetalhorrorBiosignatureImplanted", "get_CanNewMetalhorrorBiosignatureImplantOccur");
        code.Get<List<string>>("Log", "errors").Should().BeEmpty();
    }

    [Test]
    public void Prepare_WhenOneTargetIsMissing_TurnsBothOff_AndLogsOneError()
    {
        var code = Code(Stubs.Replace(
            "public bool CanNewMetalhorrorBiosignatureImplantOccur { get { return true; } }", ""));

        code.Call("MetalhorrorNotifyColony", "Prepare").Should().Be(false);
        code.Call("MetalhorrorCanOccurColony", "Prepare").Should().Be(false);

        code.Get<List<string>>("Log", "errors").Should().ContainSingle().Which.Should().Contain("MetalhorrorCooldownColony");
    }

    // ---- wiring ----

    [Test]
    public void TheWriter_ReadsTheActor_NeverTheViewersColonyOrTheRealPlayerFaction()
    {
        var text = System.IO.File.ReadAllText(ClientSource.File(File));

        text.Should().Contain("ColonyContext.Actor()");
        text.Should().NotContain("RealPlayerFaction");
        text.Should().NotContain("Faction.OfPlayer");
    }

    [Test]
    public void TheTwoPatches_TargetTheNotifyAndTheGetter()
    {
        var root = ClientSource.Root(File);
        var text = string.Concat(root.ToString().Where(c => !char.IsWhiteSpace(c)));

        text.Should().Contain("\"Notify_NewMetalhorrorBiosignatureImplanted\"");
        text.Should().Contain("\"CanNewMetalhorrorBiosignatureImplantOccur\"");
        root.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text)
            .Should().Contain(["MetalhorrorNotifyColony", "MetalhorrorCanOccurColony"]);
    }
}
