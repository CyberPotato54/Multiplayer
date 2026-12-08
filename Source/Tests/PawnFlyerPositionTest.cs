using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// PawnFlyer (v0.1.3): vanilla moves a flying PawnFlyer between cells only in RecomputePosition, which only the drawing code
/// calls, so the client that views the map moved it and a client that views another map did not (found in rig round 9, a
/// fleshbeast one cell apart). The postfixes call RecomputePosition in TickInterval and after a fresh SpawnSetup, so the
/// position is owned by the tick and a later draw call finds the game's own guard shut. The patch classes are compiled from
/// the client file next to a stand-in PawnFlyer that keeps the game's guard and the game's tick order.
/// </summary>
[TestFixture]
public class PawnFlyerPositionTest
{
    private const string File = "Patches/PawnFlyerPosition.cs";

    private const string Stubs = """
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public class Held { public int Count; }
        public class PawnFlyer
        {
            public bool Spawned = true;
            public Held held = new Held { Count = 1 };
            public int ticksFlying;
            public int positionLastComputedTick = -1;
            public int Position = -1000;
            public int writes;
            public int spawnedWrites;
            public Held GetDirectlyHeldThings() { return held; }
            // The game's guard and write, with the path reduced to a function of ticksFlying.
            private void RecomputePosition()
            {
                if (positionLastComputedTick != ticksFlying)
                {
                    positionLastComputedTick = ticksFlying;
                    Position = ticksFlying * 3;
                    writes++;
                    if (Spawned) spawnedWrites++;
                }
            }
            // What the drawing code does (DrawPos getter, DynamicDrawPhaseAt).
            public void Draw() { RecomputePosition(); }
            // The game's TickInterval: it never recomputes, it moves ticksFlying on. The spawned check is the landing tick.
            public void TickInterval(int delta) { ticksFlying += delta; }
            // The game's SpawnSetup: it registers the thing (Spawned) and resets the flight unless it is a load.
            public void SpawnSetup(bool load) { Spawned = true; if (!load) ticksFlying = 0; }
        }
        public static class Driver
        {
            public static PawnFlyer Make() { return new PawnFlyer(); }
            public static void Tick(PawnFlyer f, int delta = 1) { f.TickInterval(delta); PawnFlyerTickPosition_Run(f); }
            public static void PawnFlyerTickPosition_Run(PawnFlyer f) { typeof(PawnFlyerTickPosition).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { f }); }
            // GenSpawn.Spawn: the thing is not spawned until SpawnSetup runs; the patch's prefix and postfix wrap it.
            public static void Spawn(PawnFlyer f, bool load)
            {
                f.Spawned = false;
                typeof(PawnFlyerSpawnPosition).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { f, load });
                f.SpawnSetup(load);
                typeof(PawnFlyerSpawnPosition).GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { f, load });
            }
            public static void Draw(PawnFlyer f) { f.Draw(); }
            public static void Set(PawnFlyer f, string name, object value) { typeof(PawnFlyer).GetField(name).SetValue(f, value); }
            public static T Get<T>(PawnFlyer f, string name) { return (T)typeof(PawnFlyer).GetField(name).GetValue(f); }
        }
        """;

    private static AnomalyStubCode Code() =>
        AnomalyStubCode.Classes(Stubs, File, "PawnFlyerPosition", "PawnFlyerTickPosition", "PawnFlyerSpawnPosition");

    private static object Flyer(AnomalyStubCode code) => code.Call("Driver", "Make")!;
    private static void Tick(AnomalyStubCode code, object f, int delta = 1) => code.Call("Driver", "Tick", f, delta);
    private static void Spawn(AnomalyStubCode code, object f, bool load = false) => code.Call("Driver", "Spawn", f, load);
    private static void Draw(AnomalyStubCode code, object f) => code.Call("Driver", "Draw", f);
    private static int Position(AnomalyStubCode code, object f) => Get<int>(code, f, "Position");
    private static T Get<T>(AnomalyStubCode code, object f, string name) =>
        (T)code.Type("PawnFlyer").GetField(name)!.GetValue(f)!;
    private static void Set(AnomalyStubCode code, object f, string name, object value) =>
        code.Type("PawnFlyer").GetField(name)!.SetValue(f, value);

    private static void SetClient(AnomalyStubCode code, bool inGame) =>
        code.Set("Multiplayer", "Client", inGame ? new object() : null);

    [Test]
    public void TheTick_MovesThePosition_WithNoDrawCallAtAll()
    {
        var code = Code();
        var f = Flyer(code);
        Spawn(code, f);
        Tick(code, f);
        Tick(code, f);

        Assert.That(Position(code, f), Is.EqualTo(6));
    }

    [Test]
    public void ADrawCallAfterTheTick_FindsTheGuardShut_AndChangesNothing()
    {
        var code = Code();
        var f = Flyer(code);
        Spawn(code, f);
        Tick(code, f);
        var writes = Get<int>(code, f, "writes");

        Draw(code, f);
        Draw(code, f);

        Assert.That(Position(code, f), Is.EqualTo(3));
        Assert.That(Get<int>(code, f, "writes"), Is.EqualTo(writes), "the draw wrote no state");
    }

    [Test]
    public void AClientThatDrawsAndAClientThatDoesNot_AgreeAtEveryTick()
    {
        var code = Code();
        var viewing = Flyer(code);
        var other = Flyer(code);
        Spawn(code, viewing);
        Spawn(code, other);
        Draw(code, viewing); // the first frame after the spawn, before any tick

        for (var tick = 0; tick < 40; tick++)
        {
            Tick(code, viewing);
            Tick(code, other);
            if (tick % 3 != 0) Draw(code, viewing); // frames between ticks
            Assert.That(Position(code, viewing), Is.EqualTo(Position(code, other)), $"tick {tick}");
        }
    }

    [Test]
    public void AFreshSpawn_IsAtItsStartBeforeTheFirstTick()
    {
        var code = Code();
        var f = Flyer(code);
        Set(code, f, "Position", 77); // where the thing was put on the map

        Spawn(code, f);

        Assert.That(Position(code, f), Is.EqualTo(0));
        Assert.That(Get<int>(code, f, "positionLastComputedTick"), Is.EqualTo(0));
    }

    [Test]
    public void ALoadedFlyerWithADrawnSavedCell_IsAtTheRecomputedCellBeforeAnyTick_AndADrawWritesNothing()
    {
        var code = Code();
        var f = Flyer(code);
        Set(code, f, "ticksFlying", 10);
        Set(code, f, "Position", 31); // a 0.1.2 save: the cell the host's drawing had moved it to

        Spawn(code, f, load: true);

        Assert.That(Position(code, f), Is.EqualTo(30), "recomputed for ticksFlying 10 before the first tick");
        Assert.That(Get<int>(code, f, "ticksFlying"), Is.EqualTo(10), "a load keeps the flight");
        Assert.That(Get<int>(code, f, "spawnedWrites"), Is.EqualTo(0), "written before the thing was spawned: no grid work");

        var writes = Get<int>(code, f, "writes");
        Draw(code, f);
        Assert.That(Get<int>(code, f, "writes"), Is.EqualTo(writes), "the first draw writes nothing");
        Assert.That(Position(code, f), Is.EqualTo(30));
    }

    [Test]
    public void TwoClientsLoadingTheSameDrawnSave_AgreeWhileTheMapIsPaused_WhateverTheViewerDraws()
    {
        var code = Code();
        var viewing = Flyer(code);
        var other = Flyer(code);
        foreach (var f in new[] { viewing, other })
        {
            Set(code, f, "ticksFlying", 10);
            Set(code, f, "Position", 31);
            Spawn(code, f, load: true);
        }

        Draw(code, viewing);
        Draw(code, viewing);

        Assert.That(Position(code, viewing), Is.EqualTo(Position(code, other)));
    }

    [Test]
    public void ALoadedFlyer_IsStillRecomputedAtItsFirstTick()
    {
        var code = Code();
        var f = Flyer(code);
        Set(code, f, "ticksFlying", 10);
        Spawn(code, f, load: true);

        Tick(code, f);

        Assert.That(Position(code, f), Is.EqualTo(33));
    }

    [Test]
    public void ALoadWithNothingHeld_IsLeftAtItsSavedCell()
    {
        var code = Code();
        var f = Flyer(code);
        Set(code, f, "ticksFlying", 10);
        Set(code, f, "Position", 31);
        Set(code, f, "held", Activator.CreateInstance(code.Type("Held"))!);

        Spawn(code, f, load: true);

        Assert.That(Position(code, f), Is.EqualTo(31));
    }

    [Test]
    public void AFlyerThatIsNotSpawnedButHoldsSomething_IsNotRecomputedByATick()
    {
        // A flyer in transit on a gravship, or the tick that landed it: unspawned while its held thing is still inside.
        var code = Code();
        var f = Flyer(code);
        Spawn(code, f);
        Set(code, f, "Spawned", false);

        Tick(code, f);

        Assert.That(Get<int>(code, f, "writes"), Is.EqualTo(1), "only the spawn wrote");
        Assert.That(Position(code, f), Is.EqualTo(0));
    }

    private const string StubsWithoutRecompute = """
        public static class Multiplayer { public static object Client = new object(); }
        public static class Log { public static List<string> errors = new List<string>(); public static void Error(string text) { errors.Add(text); } }
        public class Held { public int Count = 1; }
        public class PawnFlyer { public bool Spawned = true; public Held GetDirectlyHeldThings() { return new Held(); } }
        """;

    [Test]
    public void Prepare_IsFalseWhenTheGameHasNoRecomputePosition_AndOneErrorIsLogged()
    {
        var code = AnomalyStubCode.Classes(StubsWithoutRecompute, File,
            "PawnFlyerPosition", "PawnFlyerTickPosition", "PawnFlyerSpawnPosition");

        Assert.That(code.Call("PawnFlyerTickPosition", "Prepare"), Is.EqualTo(false));
        Assert.That(code.Call("PawnFlyerSpawnPosition", "Prepare"), Is.EqualTo(false));
        Assert.That(code.Get<List<string>>("Log", "errors"), Has.Count.EqualTo(1));
        Assert.That(code.Get<List<string>>("Log", "errors")[0], Does.Contain("RecomputePosition"));
    }

    [Test]
    public void AFlyerHoldingNothing_IsNotRecomputed_ItsDestinationReadsTheHeldThing()
    {
        var code = Code();
        var f = Flyer(code);
        Set(code, f, "held", Activator.CreateInstance(code.Type("Held"))!);

        Spawn(code, f);
        Tick(code, f);

        Assert.That(Get<int>(code, f, "writes"), Is.EqualTo(0));
    }

    [Test]
    public void InSinglePlayer_TheGameRunsAsItWrote()
    {
        var code = Code();
        SetClient(code, false);
        var f = Flyer(code);

        Spawn(code, f);
        Tick(code, f);

        Assert.That(Get<int>(code, f, "writes"), Is.EqualTo(0));
    }

    [Test]
    public void ABigTickDelta_IsRecomputedOnceForTheNewTicksFlying()
    {
        var code = Code();
        var f = Flyer(code);
        Spawn(code, f);

        Tick(code, f, 4);

        Assert.That(Position(code, f), Is.EqualTo(12));
    }

    [Test]
    public void Prepare_IsTrueWhenTheGameHasRecomputePosition()
    {
        var code = Code();

        Assert.That(code.Call("PawnFlyerTickPosition", "Prepare"), Is.EqualTo(true));
        Assert.That(code.Call("PawnFlyerSpawnPosition", "Prepare"), Is.EqualTo(true));
    }

    private static string Squash(Microsoft.CodeAnalysis.SyntaxNode node) =>
        node.ToString().Replace(" ", "").Replace("\r", "").Replace("\n", "");

    private static string Attribute(string type) =>
        Squash(ClientSource.Root(File).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == type).AttributeLists.SelectMany(l => l.Attributes)
            .Single(a => a.Name.ToString() == "HarmonyPatch"));

    [Test]
    public void TheTickPatch_IsAPostfixOnPawnFlyerTickInterval()
    {
        Assert.That(Attribute("PawnFlyerTickPosition"), Is.EqualTo("HarmonyPatch(typeof(PawnFlyer),\"TickInterval\")"));
        Assert.That(ClientSource.Method(File, "PawnFlyerTickPosition", "Postfix"), Is.Not.Null);
    }

    [Test]
    public void TheSpawnPatch_IsAPostfixOnPawnFlyerSpawnSetup_ThatSkipsTheLoad()
    {
        Assert.That(Attribute("PawnFlyerSpawnPosition"), Is.EqualTo("HarmonyPatch(typeof(PawnFlyer),nameof(PawnFlyer.SpawnSetup))"));
        var postfix = ClientSource.Method(File, "PawnFlyerSpawnPosition", "Postfix");
        Assert.That(Squash(postfix.ParameterList), Is.EqualTo("(PawnFlyer__instance,boolrespawningAfterLoad)"));
        Assert.That(Squash(postfix.Body!.Statements.First()), Is.EqualTo("if(respawningAfterLoad)return;"));
    }

    [Test]
    public void TheSpawnPatch_HasAPrefixThatActsOnlyOnTheLoad_AndNeverSkipsTheOriginal()
    {
        var prefix = ClientSource.Method(File, "PawnFlyerSpawnPosition", "Prefix");

        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("void"));
        Assert.That(Squash(prefix.ParameterList), Is.EqualTo("(PawnFlyer__instance,boolrespawningAfterLoad)"));
        Assert.That(Squash(prefix.Body!.Statements.First()), Is.EqualTo("if(!respawningAfterLoad)return;"));
    }

    [Test]
    public void ThePatchesAreAGuard_NoOtherPawnFlyerMethodIsPatched()
    {
        var targets = ClientSource.Root(File).DescendantNodes().OfType<AttributeSyntax>()
            .Where(a => a.Name.ToString() == "HarmonyPatch").Select(Squash).OrderBy(s => s).ToList();

        Assert.That(targets, Is.EqualTo(new[]
        {
            "HarmonyPatch(typeof(PawnFlyer),\"TickInterval\")",
            "HarmonyPatch(typeof(PawnFlyer),nameof(PawnFlyer.SpawnSetup))",
        }));
    }
}
