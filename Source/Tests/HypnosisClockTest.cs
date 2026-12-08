using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// ANO-9, A3 (v0.1.3 DLC clocks): a hypnosis is stamped with the victim's map clock (the attacker's job runs in the victim's
/// map tick) and GameComponent_Anomaly.UpdateHypnotized judged it on the world clock in the world tick. The prefix judges each
/// stamp on the clock of the map the victim is on. The rule is pure; the prefix is compiled from the client file next to
/// stand-ins and driven by reflection.
/// </summary>
[TestFixture]
public class HypnosisClockTest
{
    private const string File = "Patches/HypnosisClock.cs";

    // ---- HypnosisRule ----

    [Test]
    public void AClockAboveTheStamp_Expires() =>
        Assert.That(HypnosisRule.Expired(1000, 1001), Is.True);

    [Test]
    public void TheClockAtTheStamp_DoesNotExpire_AsVanillasGreaterThan() =>
        Assert.That(HypnosisRule.Expired(1000, 1000), Is.False);

    [Test]
    public void AClockBelowTheStamp_DoesNotExpire() =>
        Assert.That(HypnosisRule.Expired(1000, 400), Is.False);

    [Test]
    public void NoClock_Expires_BecauseAStampFromAMapThePawnLeftCannotBeReadOnAnother() =>
        Assert.That(HypnosisRule.Expired(1000, null), Is.True);

    // ---- the prefix ----

    private const string Stubs = """
        public class AsyncTimeComp { public int mapTicks; }
        public class Map { public AsyncTimeComp comp = new AsyncTimeComp(); public bool noTimeComp; public bool throws; }
        public static class MapExt { public static AsyncTimeComp AsyncTime(this Map map) { if (map.throws) { throw new Exception("boom"); } return map.noTimeComp ? null : map.comp; } }
        public class Pawn { public Map MapHeld; }
        public class GameComponent_Anomaly
        {
            public Dictionary<Pawn, int> hypnotisedPawns = new Dictionary<Pawn, int>();
            private void UpdateHypnotized() { }
        }
        public class MultiplayerGameComp { public bool asyncTime = true; }
        public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }
        public static class Multiplayer
        {
            public static object Client = new object();
            public static MultiplayerGame game = new MultiplayerGame();
        }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public static class MpUtil { public static List<string> kept = new List<string>(); public static void MarkNoInlining(MethodBase m) { kept.Add(m.Name); } }
        public static class Driver
        {
            public static Map MapAt(int clock) { var map = new Map(); map.comp.mapTicks = clock; return map; }
            public static Pawn On(Map map) { return new Pawn { MapHeld = map }; }
        }
        """;

    // The real rule, without its namespace line
    private static string RealRule() =>
        string.Join("\n", System.IO.File.ReadAllLines(ClientSource.CommonFile("Multifaction/HypnosisRule.cs"))
            .Where(l => !l.StartsWith("namespace ")));

    private static AnomalyStubCode Code(string stubs = Stubs) =>
        AnomalyStubCode.Classes(stubs + "\n" + RealRule(), File, "HypnosisClock");

    private static object NewAnomaly(AnomalyStubCode code) => Activator.CreateInstance(code.Type("GameComponent_Anomaly"))!;

    private static System.Collections.IDictionary Pawns(object anomaly) =>
        (System.Collections.IDictionary)anomaly.GetType().GetField("hypnotisedPawns")!.GetValue(anomaly)!;

    private static object On(AnomalyStubCode code, int mapClock) => code.Call("Driver", "On", code.Call("Driver", "MapAt", mapClock))!;

    private static bool RunsVanilla(AnomalyStubCode code, object anomaly) => (bool)code.Call("HypnosisClock", "Prefix", anomaly)!;

    private static void SetAsync(AnomalyStubCode code, bool on)
    {
        var game = code.Get<object>("Multiplayer", "game");
        var comp = game.GetType().GetField("gameComp")!.GetValue(game)!;
        comp.GetType().GetField("asyncTime")!.SetValue(comp, on);
    }

    [Test]
    public void AStampAheadOfTheVictimsMapClock_StaysAndTheOriginalIsSkipped()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);
        var pawn = On(code, 900);
        Pawns(anomaly)[pawn] = 900 + 2500;

        Assert.That(RunsVanilla(code, anomaly), Is.False);

        Assert.That(Pawns(anomaly).Contains(pawn), Is.True);
    }

    [Test]
    public void AStampTheMapsClockHasPassed_IsRemoved_OneTickAfterTheStamp()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);
        var held = code.Call("Driver", "MapAt", 3400)!;
        var pawn = code.Call("Driver", "On", held)!;
        Pawns(anomaly)[pawn] = 3400;

        RunsVanilla(code, anomaly);
        Assert.That(Pawns(anomaly).Contains(pawn), Is.True, "equal does not expire");

        held.GetType().GetField("comp")!.GetValue(held)!.GetType().GetField("mapTicks")!
            .SetValue(held.GetType().GetField("comp")!.GetValue(held), 3401);
        RunsVanilla(code, anomaly);
        Assert.That(Pawns(anomaly).Contains(pawn), Is.False);
    }

    [Test]
    public void EachPawnIsJudgedOnItsOwnMapsClock_AndNeverOnTheWorldsOrAnotherMaps()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);
        var behind = On(code, 900);
        var ahead = On(code, 3_600_900);
        Pawns(anomaly)[behind] = 900 + 2500;
        Pawns(anomaly)[ahead] = 3_600_900 + 2500;

        RunsVanilla(code, anomaly);

        Assert.That(Pawns(anomaly).Count, Is.EqualTo(2), "a map a year behind or ahead does not release its victim early or keep it");
    }

    [Test]
    public void AnExceptionInTheLoop_LeavesNoPawnInTheStaticList_ForTheNextWorldTick()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);
        var first = On(code, 5000);
        var bad = On(code, 900);
        Pawns(anomaly)[first] = 1000; // expired on its map's clock, so it goes into the list before the next entry throws
        Pawns(anomaly)[bad] = 5000;
        var badMap = bad.GetType().GetField("MapHeld")!.GetValue(bad)!;
        badMap.GetType().GetField("throws")!.SetValue(badMap, true);

        Assert.Throws<System.Reflection.TargetInvocationException>(() => RunsVanilla(code, anomaly));

        // the first pawn's map is now earlier than its stamp, and the second pawn's map reads fine
        var firstMap = first.GetType().GetField("MapHeld")!.GetValue(first)!;
        var firstComp = firstMap.GetType().GetField("comp")!.GetValue(firstMap)!;
        firstComp.GetType().GetField("mapTicks")!.SetValue(firstComp, 500);
        badMap.GetType().GetField("throws")!.SetValue(badMap, false);

        RunsVanilla(code, anomaly);

        Assert.That(Pawns(anomaly).Contains(first), Is.True, "a stale entry of the failed run must not release it");
    }

    [Test]
    public void APawnOnNoMap_IsReleasedAtOnce()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);
        var pawn = code.Call("Driver", "On", new object?[] { null })!;
        Pawns(anomaly)[pawn] = int.MaxValue;

        RunsVanilla(code, anomaly);

        Assert.That(Pawns(anomaly).Count, Is.EqualTo(0));
    }

    [Test]
    public void AMapWithNoTimeComp_ReleasesItsPawns()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);
        var map = code.Call("Driver", "MapAt", 900)!;
        map.GetType().GetField("noTimeComp")!.SetValue(map, true);
        var pawn = code.Call("Driver", "On", map)!;
        Pawns(anomaly)[pawn] = 5000;

        RunsVanilla(code, anomaly);

        Assert.That(Pawns(anomaly).Count, Is.EqualTo(0));
    }

    [Test]
    public void AnEmptyList_IsLeftAlone()
    {
        var code = Code();
        var anomaly = NewAnomaly(code);

        Assert.That(RunsVanilla(code, anomaly), Is.False);
        Assert.That(Pawns(anomaly).Count, Is.EqualTo(0));
    }

    [Test]
    public void WithoutAsyncTime_TheOriginalRuns_AndNothingIsTouched()
    {
        var code = Code();
        SetAsync(code, false);
        var anomaly = NewAnomaly(code);
        var pawn = On(code, 900);
        Pawns(anomaly)[pawn] = 5;

        Assert.That(RunsVanilla(code, anomaly), Is.True);
        Assert.That(Pawns(anomaly).Contains(pawn), Is.True);
    }

    [Test]
    public void WithoutAClient_TheOriginalRuns()
    {
        var code = Code();
        code.Set("Multiplayer", "Client", null);
        Assert.That(RunsVanilla(code, NewAnomaly(code)), Is.True);
    }

    [Test]
    public void BeforeTheGameExists_TheOriginalRuns_AndNothingThrows()
    {
        var code = Code();
        code.Set("Multiplayer", "game", null);
        Assert.That(RunsVanilla(code, NewAnomaly(code)), Is.True);
    }

    // ---- Prepare ----

    [Test]
    public void Prepare_WithTheTargetPresent_KeepsItOutOfInliningAndApplies()
    {
        var code = Code();

        Assert.That((bool)code.Call("HypnosisClock", "Prepare")!, Is.True);
        Assert.That(code.Get<List<string>>("MpUtil", "kept"), Is.EqualTo(new[] { "UpdateHypnotized" }));
    }

    [Test]
    public void Prepare_WithTheTargetMissing_LogsOneErrorAndDoesNotApply()
    {
        var code = Code(Stubs.Replace("private void UpdateHypnotized() { }", ""));

        Assert.That((bool)code.Call("HypnosisClock", "Prepare")!, Is.False);
        var errors = code.Get<List<string>>("Log", "errors");
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("HypnosisClock").And.Contain("UpdateHypnotized"));
    }

    // ---- what the file patches ----

    [Test]
    public void TheFile_PatchesUpdateHypnotizedOnly_AndNeverHypnotize()
    {
        var root = ClientSource.Root(File);
        var calls = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "AccessTools.Method")
            .Select(i => string.Concat(i.ArgumentList.Arguments[1].ToString().Where(c => !char.IsWhiteSpace(c))))
            .ToList();

        Assert.That(calls, Is.EqualTo(new[] { "\"UpdateHypnotized\"" }));
        var code = string.Concat(root.DescendantNodes().OfType<MemberDeclarationSyntax>().SelectMany(m => m.DescendantTokens())
            .Select(t => t.ToString()));
        Assert.That(code, Does.Not.Contain("\"Hypnotize\"").And.Not.Contain("nameof(GameComponent_Anomaly.Hypnotize)"));
    }

    [Test]
    public void ThePrefix_ReadsTheVictimsMapClock_AndNothingTheViewerHolds()
    {
        var text = string.Concat(ClientSource.Root(File).DescendantTokens().Select(t => t.ToString()));
        Assert.That(text, Does.Contain("MapHeld").And.Contain(".AsyncTime()").And.Contain("mapTicks").And.Contain("HypnosisRule.Expired("));
        Assert.That(text, Does.Not.Contain("Find.CurrentMap").And.Not.Contain("Faction.OfPlayer").And.Not.Contain("GenTicks.TicksGame")
            .And.Not.Contain("Find.TickManager"));
    }
}
