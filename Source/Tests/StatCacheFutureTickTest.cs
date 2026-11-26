namespace Tests;

// The JobGiver_GetJoy desync of the 5707 control run dlc-day6 (tick 189420). A queued incident for map 1 fired in map
// 0's tick, so the joining pawn was generated on map 0's clock, 179,568 ticks ahead of map 1's. PawnApparelGenerator
// read the pawn's ComfyTemperatureMin/Max before the apparel was worn (decompile RimWorld/PawnApparelGenerator.cs:197,
// GenTemperature.ComfortableTemperatureRange(pawn, apparel), cacheStaleAfterTicks 1) and StatWorker.GetValue stored
// them with map 0's tick (decompile RimWorld/StatWorker.cs:47-66). Map 1's simulation compared
// "ticksGame - gameTick < 1", which holds for a tick in the future, so it kept the naked range. The owner's interface
// (Alert_NeedWarmClothes, stale -1) replaced the entry on one PC only, so only that PC's simulation recomputed it.
// HasValueInCache now refuses an entry stamped after the simulation's own tick.
[TestFixture]
public class StatCacheFutureTickTest
{
    private const string Source = "Patches/Determinism.cs";
    private const string PatchClass = "StatWorkerGetValuePatch";

    private const string Stubs = """
        public class Thing { }
        public struct StatCacheEntry { public float statValue; public int gameTick; }
        public class StatWorker { public Dictionary<Thing, StatCacheEntry> temporaryStatCache = new Dictionary<Thing, StatCacheEntry>(); }
        public class TickManager { public int TicksGame; }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public static class Multiplayer { public static bool InInterface; }
        """;

    private static bool HasValue(int entryTick, int ticksGame, bool inInterface)
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "HasValueInCache"));
        code.Set("Multiplayer", "InInterface", inInterface);
        var tickManager = code.Field<object>("Find", "TickManager");
        tickManager.GetType().GetField("TicksGame")!.SetValue(tickManager, ticksGame);

        var worker = Activator.CreateInstance(code.Stub("StatWorker"))!;
        var thing = Activator.CreateInstance(code.Stub("Thing"))!;
        var entry = Activator.CreateInstance(code.Stub("StatCacheEntry"))!;
        entry.GetType().GetField("gameTick")!.SetValue(entry, entryTick);
        var cache = worker.GetType().GetField("temporaryStatCache")!.GetValue(worker)!;
        cache.GetType().GetMethod("Add")!.Invoke(cache, [thing, entry]);

        return (bool)code.Call("HasValueInCache", true, worker, thing)!;
    }

    [Test]
    public void TheSimulation_RefusesAnEntryStampedAfterItsOwnTick()
    {
        // The dlc-day6 numbers: stored on map 0's clock, read on map 1's
        Assert.That(HasValue(entryTick: 1469597, ticksGame: 1300075, inInterface: false), Is.False,
            "an entry from another map's later clock is recomputed, as it is on every PC");
    }

    [Test]
    public void TheSimulation_KeepsAnEntryFromItsOwnTick()
    {
        Assert.That(HasValue(entryTick: 1300075, ticksGame: 1300075, inInterface: false), Is.True);
    }

    [Test]
    public void TheSimulation_KeepsAnEarlierEntry_TheStaleCheckDecides()
    {
        Assert.That(HasValue(entryTick: 1300070, ticksGame: 1300075, inInterface: false), Is.True);
    }

    [Test]
    public void TheSimulation_StillRefusesAnInterfaceEntry()
    {
        Assert.That(HasValue(entryTick: -1300075, ticksGame: 1300075, inInterface: false), Is.False);
    }

    // ---- Prefix and Finalizer: an interface read leaves a simulation entry as it found it ----

    // Runs Prefix, then the vanilla store as an interface read does it (value and negative tick), then Finalizer.
    // Returns the entry the simulation finds afterwards, or null.
    private static (float value, int tick)? InterfaceReadOver((float value, int tick)? before, bool inInterface)
    {
        var code = ImplCompile.Compile(Stubs,
            ClientSource.Method(Source, PatchClass, "Prefix"), ClientSource.Method(Source, PatchClass, "Finalizer"));
        code.Set("Multiplayer", "InInterface", inInterface);

        var worker = Activator.CreateInstance(code.Stub("StatWorker"))!;
        var thing = Activator.CreateInstance(code.Stub("Thing"))!;
        var entryType = code.Stub("StatCacheEntry");
        var cache = (System.Collections.IDictionary)worker.GetType().GetField("temporaryStatCache")!.GetValue(worker)!;
        object Entry(float value, int tick)
        {
            var e = Activator.CreateInstance(entryType)!;
            entryType.GetField("statValue")!.SetValue(e, value);
            entryType.GetField("gameTick")!.SetValue(e, tick);
            return e;
        }
        if (before is { } b) cache[thing] = Entry(b.value, b.tick);

        object?[] prefixArgs = [worker, thing, null];
        code.Call("Prefix", prefixArgs);
        cache[thing] = Entry(9f, inInterface ? -1300080 : 1300080);
        code.Call("Finalizer", worker, thing, prefixArgs[2]);

        var after = cache[thing]!;
        return ((float)entryType.GetField("statValue")!.GetValue(after)!, (int)entryType.GetField("gameTick")!.GetValue(after)!);
    }

    [Test]
    public void AnInterfaceRead_LeavesTheSimulationsEntry()
    {
        Assert.That(InterfaceReadOver((16f, 1300075), inInterface: true), Is.EqualTo(((float, int)?)(16f, 1300075)),
            "the other PCs keep this entry, so this PC keeps it too");
    }

    [Test]
    public void AnInterfaceRead_ReplacesAnInterfaceEntry()
    {
        Assert.That(InterfaceReadOver((16f, -1300070), inInterface: true), Is.EqualTo(((float, int)?)(9f, -1300080)));
    }

    [Test]
    public void AnInterfaceRead_StoresANewEntryWithANegativeTick()
    {
        Assert.That(InterfaceReadOver(null, inInterface: true), Is.EqualTo(((float, int)?)(9f, -1300080)));
    }

    [Test]
    public void ASimulationRead_StoresAsVanilla()
    {
        Assert.That(InterfaceReadOver((16f, 1300075), inInterface: false), Is.EqualTo(((float, int)?)(9f, 1300080)));
    }

    [Test]
    public void TheInterface_ReadsAnyEntry()
    {
        // Interface reads change nothing the simulation sees; the freshness check after the lookup stays vanilla
        Assert.That(HasValue(entryTick: 1469597, ticksGame: 1300075, inInterface: true), Is.True);
        Assert.That(HasValue(entryTick: -1300075, ticksGame: 1300075, inInterface: true), Is.True);
    }
}
