using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// BIO-4: toxic wastepacks that dissolve near another faction's settlement cost goodwill. The game files each dissolution
/// as a pending event and settles them in the world tick with <c>Faction.OfPlayer</c>, which there is the spectator. The
/// client file keeps the dumping colony with each event (the map's routing owner, else the holder's faction, else the
/// context's faction, each only when it is a real player faction) and settles each colony's events under a push of that
/// colony. While multifaction is active the settlement that takes the loss is never a colony's (a transpiler on the
/// game's pick). The rule tests call Common's rule. The wiring tests read the client file's syntax tree. The behaviour tests
/// compile it with stand-ins, patch the stand-ins with Harmony together with a copy of the world tick guard of
/// Determinism.cs, and call the game's methods.
/// </summary>
[TestFixture]
public class WastepackGoodwillOwnerTest
{
    private const string PatchSource = "Factions/WastepackGoodwillOwner.cs";
    private const string Wiring = "Wiring";

    private const int A = 1, B = 2, Spectator = 3, Npc = 5;
    private const int TileNearS = 40;

    // ---- The rule ----

    private static readonly int[] Real = [A, B];

    [TestCase(1, null, 3, ExpectedResult = 1)]
    [TestCase(null, 2, 3, ExpectedResult = 2)]
    [TestCase(null, null, 1, ExpectedResult = 1)]
    [TestCase(null, 5, 3, ExpectedResult = null)]
    [TestCase(3, null, null, ExpectedResult = null)]
    [TestCase(2, 1, 1, ExpectedResult = 2)]
    [TestCase(5, 1, 2, ExpectedResult = 1)]
    [TestCase(null, null, null, ExpectedResult = null)]
    public int? Rule(int? mapOwner, int? holder, int? context) =>
        WastepackOwnerRule.Owner(mapOwner, holder, context, Real);

    // ---- Wiring ----

    private static string FileText() => ClientSource.Root(PatchSource).ToFullString();

    private static ClassDeclarationSyntax Class(string name) =>
        ClientSource.Root(PatchSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name);

    [Test, Category(Wiring)]
    public void TheOwners_UseTheForksOwnerRules()
    {
        Assert.That(ClientSource.Calls(Class("WastepackGoodwillMapEvent")), Does.Contain("MapRouting.OwnerOf"));
        Assert.That(ClientSource.Calls(Class("WastepackGoodwillOwner")), Does.Contain("PlayerFactions.IsReal"));
        Assert.That(ClientSource.Calls(Class("WastepackGoodwillOwner")), Does.Contain("WastepackOwnerRule.Owner"));
        Assert.That(FileText(), Does.Not.Contain("spectatorFaction"));
    }

    [Test, Category(Wiring)]
    public void ThePush_IsPoppedInAFinally()
    {
        var settle = ClientSource.Method(PatchSource, "WastepackGoodwillOwner", "SettleByOwner");
        var tries = settle.DescendantNodes().OfType<TryStatementSyntax>()
            .Where(t => t.Finally != null && ClientSource.Calls(t.Finally).Contains("FactionExtensions.PopFaction"))
            .ToList();

        Assert.That(tries, Has.Count.EqualTo(1));
        Assert.That(ClientSource.Calls(tries[0].Block), Does.Contain("CompDissolutionEffect_Goodwill.WorldUpdate"));
        Assert.That(ClientSource.Calls(tries[0].Block), Does.Contain("WorldTickOwnerContext.TryPush"));
        Assert.That(ClientSource.Calls(settle).Count(c => c == "WorldTickOwnerContext.TryPush"), Is.EqualTo(1));
        Assert.That(ClientSource.Calls(settle).Count(c => c == "FactionExtensions.PopFaction"), Is.EqualTo(1));
    }

    [Test, Category(Wiring)]
    public void TheSettlementPick_UsesThePlayerFactionRule()
    {
        var skips = ClientSource.Method(PatchSource, "WastepackGoodwillSkipsPlayerSettlements", "Skips");

        Assert.That(ClientSource.Calls(skips), Does.Contain("PlayerFactions.IsReal"));
        Assert.That(skips.ToFullString(), Does.Contain("WastepackGoodwillOwner.Active"));
    }

    [Test, Category(Wiring)]
    public void TheUpdate_RunsOnlyInTheWorldTick_AfterTheGuardOfDeterminism()
    {
        // The game's guard (Determinism.UpdateWorldStateWhenTickingOnly) has the default priority and still covers it
        var determinism = ClientSource.Root("Patches/Determinism.cs");
        var guard = determinism.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "UpdateWorldStateWhenTickingOnly");
        Assert.That(guard.ToFullString(), Does.Contain("nameof(CompDissolutionEffect_Goodwill.WorldUpdate)"));
        Assert.That(guard.ToFullString(), Does.Contain("AsyncWorldTimeComp.tickingWorld"));
        Assert.That(guard.AttributeLists.ToString(), Does.Not.Contain("HarmonyPriority"));

        // This prefix runs after it, so Harmony skips it outside the world tick; it has no world tick check of its own.
        // TheUpdate_RunsOnlyInTheWorldTick runs the two prefixes in Harmony.
        var update = Class("WastepackGoodwillWorldUpdate");
        Assert.That(update.AttributeLists.ToString(), Does.Contain("HarmonyPriority(Priority.Low)"));
        Assert.That(FileText(), Does.Not.Contain("tickingWorld"));
    }

    [Test, Category(Wiring)]
    public void TheOwners_AreForgottenWithTheGame()
    {
        var onDestroy = ClientSource.Method("MultiplayerGame.cs", "MultiplayerGame", "OnDestroy");

        Assert.That(ClientSource.Calls(onDestroy), Does.Contain("WastepackGoodwillOwner.Clear"));
    }

    // ---- Behaviour ----

    [SetUp]
    public void FreshWorld()
    {
        // The wiring and rule tests must not need the compiled file
        var categories = TestContext.CurrentContext.Test.Properties["Category"];
        if (categories.Contains(Wiring) || TestContext.CurrentContext.Test.MethodName == nameof(Rule)) return;
        Call("Reset");
        Call("SetSettlement", TileNearS, Npc);
    }

    [Test]
    public void AMapEvent_TakesTheMapsRoutingOwner()
    {
        var comp = Call("NewMapComp", (int?)B, TileNearS)!;

        Call("DissolveMap", comp, 2);

        Assert.That(Call("Owners"), Is.EqualTo("2"));
        Assert.That(Call("GamePending"), Is.EqualTo(0));
    }

    [Test]
    public void AMapEvent_OnAColonyMap_AddsNothing()
    {
        var comp = Call("NewMapComp", (int?)B, TileNearS)!;
        Call("SetPlayerHome", comp);

        Call("DissolveMap", comp, 2);

        Assert.That(Call("Owners"), Is.EqualTo(""));
        Assert.That(Call("GamePending"), Is.EqualTo(0));
    }

    [Test]
    public void AWorldEvent_TakesTheCaravansFaction()
    {
        var comp = Call("NewCaravanComp", B)!;

        Call("DissolveWorld", comp, 3, TileNearS);

        Assert.That(Call("Owners"), Is.EqualTo("2"));
        Assert.That(Call("Hint"), Is.Null);
    }

    [Test]
    public void AWorldEvent_PassesOverAPrisonerToTheCaravansColony()
    {
        var comp = Call("NewCaravanCompWithPawn", A, Npc)!;

        Call("DissolveWorld", comp, 3, TileNearS);

        Assert.That(Call("Owners"), Is.EqualTo("1"));
    }

    [Test]
    public void AWorldEvent_WithoutAHolder_TakesTheContextsFaction()
    {
        // For example a colony abandoned by a command: the map's pollution goes to the world under the commander
        Call("PushContext", A);

        Call("AddWorld", 3, TileNearS);

        Assert.That(Call("Owners"), Is.EqualTo("1"));
    }

    [Test]
    public void TheGoodwillLoss_GoesToTheDumpingColony()
    {
        var comp = Call("NewMapComp", (int?)A, TileNearS)!;
        Call("DissolveMap", comp, 3);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("1>5:-3"));
        Assert.That(Call("Runs"), Is.EqualTo("1"));
        Assert.That(Call("Depth"), Is.EqualTo(0));
        Assert.That(Call("Owners"), Is.EqualTo(""));
        Assert.That(Call("GamePending"), Is.EqualTo(0));
    }

    [Test]
    public void TwoColoniesAtOneTile_EachLoseTheirOwnGoodwill()
    {
        // Added in the order B, A: settled in ascending faction id
        Call("DissolveMap", Call("NewMapComp", (int?)B, TileNearS)!, 2);
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);
        Call("DissolveMap", Call("NewMapComp", (int?)B, TileNearS)!, 4);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("1>5:-3,2>5:-6"));
        Assert.That(Call("Runs"), Is.EqualTo("1,2"));
        Assert.That(Call("Depth"), Is.EqualTo(0));
    }

    [Test]
    public void AnEventWithoutAnOwner_RunsAsBefore()
    {
        Call("DissolveMap", Call("NewMapComp", (int?)null, TileNearS)!, 2);

        Assert.That(Call("Owners"), Is.EqualTo(""));
        Assert.That(Call("GamePending"), Is.EqualTo(1));

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("3>5:-2"));
        Assert.That(Call("Runs"), Is.EqualTo("3"));
    }

    [Test]
    public void EventsWithoutAnOwner_RunAfterTheColonies_UnderTheSpectator()
    {
        Call("AddGameEvent", 1, TileNearS); // added by a path the patches do not see
        Call("DissolveMap", Call("NewMapComp", (int?)B, TileNearS)!, 2);
        Call("DissolveMap", Call("NewMapComp", (int?)null, TileNearS)!, 4);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("2>5:-2,3>5:-5"));
        Assert.That(Call("Runs"), Is.EqualTo("2,3"));
        Assert.That(Call("GamePending"), Is.EqualTo(0));
    }

    [Test]
    public void AThrowingSettlement_PopsAndSettlesTheNextColony()
    {
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);
        Call("DissolveMap", Call("NewMapComp", (int?)B, TileNearS)!, 2);
        Call("ThrowFor", A);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("2>5:-2"));
        Assert.That(Call("Depth"), Is.EqualTo(0));
        Assert.That(Call("Errors"), Is.EqualTo(1));
        Assert.That(Call("GamePending"), Is.EqualTo(0));
    }

    [Test]
    public void TheUpdate_RunsOnlyInTheWorldTick()
    {
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);

        Update(tickingWorld: false);

        Assert.That(Call("Records"), Is.EqualTo(""));
        Assert.That(Call("Runs"), Is.EqualTo(""));
        Assert.That(Call("Owners"), Is.EqualTo("1"));

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("1>5:-3"));
    }

    [Test]
    public void WithoutMultifaction_TheGameRunsAlone()
    {
        Call("SetMultifaction", false);

        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);
        Call("DissolveWorld", Call("NewCaravanComp", B)!, 2, TileNearS);

        Assert.That(Call("Owners"), Is.EqualTo(""));
        Assert.That(Call("GamePending"), Is.EqualTo(2));

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("3>5:-5"));
        Assert.That(Call("Runs"), Is.EqualTo("3"));
    }

    // ---- Behaviour: the settlement that takes the loss ----

    // Colony B's settlement is the nearest to A's dump at TileNearS, the NPC's is 5 tiles away
    private static void ColonyBNearestThenNpc()
    {
        Call("ClearSettlements");
        Call("SetSettlement", TileNearS + 1, B);
        Call("SetSettlement", TileNearS + 5, Npc);
    }

    [Test]
    public void AnotherColonysSettlement_NeverTakesTheLoss_TheNpcDoes()
    {
        ColonyBNearestThenNpc();
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("1>5:-3"));
    }

    [Test]
    public void AnEventWithoutAnOwner_NeverChargesAColonysSettlement()
    {
        ColonyBNearestThenNpc();
        Call("DissolveMap", Call("NewMapComp", (int?)null, TileNearS)!, 2);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("3>5:-2"));
    }

    [Test]
    public void OnlyColonySettlementsNearby_NoOneLosesGoodwill()
    {
        Call("ClearSettlements");
        Call("SetSettlement", TileNearS + 1, B);
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo(""));
        Assert.That(Call("Runs"), Is.EqualTo("1"));
        Assert.That(Call("GamePending"), Is.EqualTo(0));
    }

    [Test]
    public void WithoutMultifaction_ThePickIsTheGames()
    {
        ColonyBNearestThenNpc();
        Call("SetMultifaction", false);
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);

        Update(tickingWorld: true);

        Assert.That(Call("Records"), Is.EqualTo("3>2:-3"));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(3)]
    public void TheTranspiler_WithoutExactlyTwoComparisons_LeavesTheMethodAndLogsOnce(int comparisons)
    {
        var ofPlayer = Asm.GetType("RimWorld.Faction")!.GetProperty("OfPlayer")!.GetGetMethod()!;
        var input = new List<CodeInstruction>();
        for (int i = 0; i < comparisons; i++)
        {
            input.Add(new(OpCodes.Ldnull));
            input.Add(new(OpCodes.Call, ofPlayer));
            input.Add(new(OpCodes.Beq_S, default(Label)));
        }
        input.Add(new(OpCodes.Ldc_I4_0));
        input.Add(new(OpCodes.Ret));
        var transpiler = Asm.GetType("Multiplayer.Client.Factions.WastepackGoodwillSkipsPlayerSettlements")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

        var output = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input.ToList()])!).ToList();

        Assert.That(output.Select(i => i.opcode), Is.EqualTo(input.Select(i => i.opcode)));
        Assert.That(Call("Errors"), Is.EqualTo(1));
        Assert.That(Call("LastError"), Does.Contain("WastepackGoodwillSkipsPlayerSettlements"));
    }

    [Test]
    public void TheTranspiler_PatchedBothComparisons()
    {
        Assert.That(patchErrors, Is.Empty);
    }

    private static List<CodeInstruction> TwoComparisonsAfter(CodeInstruction pushed)
    {
        var ofPlayer = Asm.GetType("RimWorld.Faction")!.GetProperty("OfPlayer")!.GetGetMethod()!;
        var input = new List<CodeInstruction>();
        for (int i = 0; i < 2; i++)
        {
            input.Add(new(pushed.opcode, pushed.operand));
            input.Add(new(OpCodes.Call, ofPlayer));
            input.Add(new(OpCodes.Beq_S, default(Label)));
        }
        input.Add(new(OpCodes.Ldc_I4_0));
        input.Add(new(OpCodes.Ret));
        return input;
    }

    private static List<CodeInstruction> RunTranspiler(List<CodeInstruction> input)
    {
        var transpiler = Asm.GetType("Multiplayer.Client.Factions.WastepackGoodwillSkipsPlayerSettlements")!
            .GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        return ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, [input.ToList()])!).ToList();
    }

    [Test]
    public void TheTranspiler_WhenTheOtherOperandIsAnInt_LeavesTheMethodAndLogsOnce()
    {
        var tile = Asm.GetType("RimWorld.Planet.WorldObject")!.GetField("Tile")!;
        var input = TwoComparisonsAfter(new CodeInstruction(OpCodes.Ldfld, tile));

        var output = RunTranspiler(input);

        Assert.That(output.Select(i => i.opcode), Is.EqualTo(input.Select(i => i.opcode)));
        Assert.That(Call("Errors"), Is.EqualTo(1));
        Assert.That(Call("LastError"), Does.Contain("not a Faction"));
    }

    [Test]
    public void TheTranspiler_WhenTheOtherOperandIsACallReturningAnInt_LeavesTheMethodAndLogsOnce()
    {
        // A method that returns something else: Object.GetHashCode returns int.
        var other = typeof(object).GetMethod(nameof(GetHashCode))!;
        var input = TwoComparisonsAfter(new CodeInstruction(OpCodes.Callvirt, other));

        var output = RunTranspiler(input);

        Assert.That(output.Select(i => i.opcode), Is.EqualTo(input.Select(i => i.opcode)));
        Assert.That(Call("Errors"), Is.EqualTo(1));
    }

    [Test]
    public void TheTranspiler_WhenTheOtherOperandIsAFactionCall_PatchesBothComparisons()
    {
        var getter = Asm.GetType("RimWorld.Planet.WorldObject")!.GetProperty("Faction")!.GetGetMethod()!;
        var input = TwoComparisonsAfter(new CodeInstruction(OpCodes.Callvirt, getter));

        var output = RunTranspiler(input);

        Assert.That(output, Has.Count.EqualTo(input.Count + 2), "one Skips call inserted per comparison");
        Assert.That(output.Count(i => i.opcode == OpCodes.Brtrue), Is.EqualTo(2));
        Assert.That(Call("Errors"), Is.EqualTo(0));
    }

    [Test]
    public void Clear_ForgetsTheOwners()
    {
        Call("DissolveMap", Call("NewMapComp", (int?)A, TileNearS)!, 3);

        Call("Clear");

        Assert.That(Call("Owners"), Is.EqualTo(""));
    }

    // ---- Driving the compiled code ----

    private static void Update(bool tickingWorld)
    {
        Call("SetTickingWorld", tickingWorld);
        Call("Update");
        Call("SetTickingWorld", false);
    }

    private static Assembly? compiled;
    private static List<string> patchErrors = [];

    // Compiled and patched once; Harmony patches the stand-ins' methods for the whole run. Common is net48, so its
    // signatures name mscorlib, which resolves through the facade. Release optimization gives the stand-in pick the
    // game's comparison shape (get_OfPlayer, then beq.s), which the transpiler looks for. Errors logged while patching
    // are kept for TheTranspiler_PatchedBothComparisons, since every behaviour test's Reset clears the log.
    private static Assembly Asm
    {
        get
        {
            if (compiled != null) return compiled;
            var asm = ClientCompile.Compile("WastepackGoodwillUnderTest", [PatchSource], StandIns,
                OptimizationLevel.Release,
                typeof(WastepackOwnerRule).Assembly.Location,
                Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.dll"),
                Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll"),
                Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Reflection.Primitives.dll"));
            new Harmony("tests.wastepack-goodwill").PatchAll(asm);
            var log = (List<string>)asm.GetType("Verse.Log")!.GetField("errors")!.GetValue(null)!;
            patchErrors = log.ToList();
            return compiled = asm;
        }
    }

    private static object? Call(string method, params object?[] args) =>
        Asm.GetType("Probe.Game")!.GetMethod(method, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

    // Stand-ins for the game and client types WastepackGoodwillOwner.cs reads. The comp keeps the game's shape (a static
    // list of pending events, the map check, the world call, the update that settles every event with
    // Faction.OfPlayer and clears the list, the two-pass settlement pick with the game's comparison). Faction.OfPlayer is the top of the push stack, else the spectator. The
    // guard is a copy of Determinism.UpdateWorldStateWhenTickingOnly at its default priority.
    private const string StandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Runtime.CompilerServices;
        using HarmonyLib;

        namespace Verse
        {
            public class Map
            {
                public bool IsPlayerHome;
                public int Tile;
            }

            public interface IThingHolder
            {
                IThingHolder ParentHolder { get; }
            }

            public class Thing
            {
                public IThingHolder holder;
                public IThingHolder ParentHolder => holder;
            }

            public class ThingWithComps : Thing
            {
                public bool Spawned;
                public Map Map;
            }

            public class ThingComp
            {
                public ThingWithComps parent;
            }

            public class Pawn : ThingWithComps, IThingHolder
            {
                public RimWorld.Faction Faction;
            }

            public class Pawn_InventoryTracker : IThingHolder
            {
                public Pawn pawn;
                public IThingHolder ParentHolder => pawn;
            }

            public static class Log
            {
                public static List<string> errors = new List<string>();
                public static void Error(string text) => errors.Add(text);
            }
        }

        namespace RimWorld.Planet
        {
            public class Caravan : Verse.IThingHolder
            {
                public RimWorld.Faction Faction;
                public Verse.IThingHolder ParentHolder => null;
            }

            public class WorldObject
            {
                public RimWorld.Faction Faction { get; set; }
                public int Tile;
            }

            public class Settlement : WorldObject { }
        }

        namespace RimWorld
        {
            using Verse;

            public class Faction
            {
                public int loadID;
                public bool IsPlayer;
                public bool Hidden;

                public static Faction OfPlayer =>
                    global::Multiplayer.Client.Factions.FactionExtensions.stack.Count > 0
                        ? global::Multiplayer.Client.Factions.FactionExtensions.stack.Peek()
                        : global::Multiplayer.Client.Factions.PlayerFactions.Spectator;

                public void TryAffectGoodwillWith(Faction other, int change) =>
                    Probe.Game.records.Add(loadID + ">" + other.loadID + ":" + change);
            }

            public class CompDissolutionEffect_Goodwill : ThingComp
            {
                public struct GoodwillPollutionEvent
                {
                    public int tile;
                    public int amount;
                }

                public static readonly List<GoodwillPollutionEvent> pendingGoodwillEvents = new List<GoodwillPollutionEvent>();

                [MethodImpl(MethodImplOptions.NoInlining)]
                public virtual void DoDissolutionEffectMap(int amount)
                {
                    if (parent.Spawned && !parent.Map.IsPlayerHome)
                        pendingGoodwillEvents.Add(new GoodwillPollutionEvent { tile = parent.Map.Tile, amount = amount });
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                public virtual void DoDissolutionEffectWorld(int amount, int tileId)
                {
                    AddWorldDissolutionEvent(amount, tileId);
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                public static void AddWorldDissolutionEvent(int amount, int tile)
                {
                    pendingGoodwillEvents.Add(new GoodwillPollutionEvent { tile = tile, amount = amount });
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                public static void WorldUpdate()
                {
                    if (pendingGoodwillEvents.Count <= 0) return;
                    Probe.Game.runs.Add(Faction.OfPlayer.loadID);
                    if (Probe.Game.throwFor == Faction.OfPlayer.loadID)
                        throw new InvalidOperationException("settlement");
                    foreach (var group in pendingGoodwillEvents.GroupBy(e => e.tile))
                        if (TryGetAffectedSettlement(group.Key, out var s, out _))
                            Faction.OfPlayer.TryAffectGoodwillWith(s.Faction, -group.Sum(e => e.amount));
                    pendingGoodwillEvents.Clear();
                }

                // The game's two passes with its comparison: the nearest settlement, then the nearest one within
                // 1.25 times that distance (the game picks among those by weight)
                [MethodImpl(MethodImplOptions.NoInlining)]
                public static bool TryGetAffectedSettlement(int tile, out RimWorld.Planet.Settlement result, out int distance)
                {
                    result = null;
                    distance = 0;
                    RimWorld.Planet.Settlement nearest = null;
                    int nearestDistance = 0;
                    foreach (RimWorld.Planet.WorldObject item in Probe.Game.settlements)
                    {
                        if (item.Faction != Faction.OfPlayer && !item.Faction.Hidden)
                        {
                            int d = Math.Abs(item.Tile - tile);
                            if (nearest == null || d < nearestDistance)
                            {
                                nearest = (RimWorld.Planet.Settlement)item;
                                nearestDistance = d;
                            }
                        }
                    }
                    if (nearest == null) return false;
                    int maxDistance = nearestDistance * 5 / 4;
                    foreach (RimWorld.Planet.WorldObject item2 in Probe.Game.settlements)
                    {
                        if (item2.Faction != Faction.OfPlayer && !item2.Faction.Hidden)
                        {
                            int d = Math.Abs(item2.Tile - tile);
                            if (d <= maxDistance && (result == null || d < distance))
                            {
                                result = (RimWorld.Planet.Settlement)item2;
                                distance = d;
                            }
                        }
                    }
                    return result != null;
                }
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
            }
        }

        namespace Multiplayer.Client.AsyncTime
        {
            public class AsyncWorldTimeComp
            {
                public static bool tickingWorld;
            }
        }

        namespace Multiplayer.Client.Patches
        {
            using RimWorld;
            using global::Multiplayer.Client.AsyncTime;

            // A copy of Determinism.UpdateWorldStateWhenTickingOnly for the goodwill update
            [HarmonyPatch(typeof(CompDissolutionEffect_Goodwill), nameof(CompDissolutionEffect_Goodwill.WorldUpdate))]
            static class UpdateWorldStateWhenTickingOnly
            {
                static bool Prefix() => Multiplayer.Client == null || AsyncWorldTimeComp.tickingWorld;
            }
        }

        namespace Multiplayer.Client.Factions
        {
            using RimWorld;
            using Verse;

            public static class WorldTickOwnerContext
            {
                public static bool multifaction = true;

                public static bool TryPush(Faction faction)
                {
                    if (faction == null) return false;
                    ((Map)null).PushFaction(faction, force: true);
                    return true;
                }

                public static bool Active => global::Multiplayer.Client.Multiplayer.Client != null && multifaction;
            }

            public static class PlayerFactions
            {
                public static Faction Spectator;
                public static bool IsReal(Faction f) => f != null && f.IsPlayer && f != Spectator;
            }

            public static class MapRouting
            {
                public static Dictionary<Map, Faction> owners = new Dictionary<Map, Faction>();
                public static Faction OwnerOf(Map m) => m != null && owners.TryGetValue(m, out var f) ? f : null;
            }

            public static class FactionExtensions
            {
                public static Stack<Faction> stack = new Stack<Faction>();

                public static void PushFaction(this Map map, Faction f, bool force = false) => stack.Push(f);

                public static Faction PopFaction() => stack.Pop();
            }
        }

        namespace Probe
        {
            using global::Multiplayer.Client.AsyncTime;
            using global::Multiplayer.Client.Factions;
            using RimWorld;
            using RimWorld.Planet;
            using Verse;

            public static class Game
            {
                public static List<string> records = new List<string>();
                public static List<int> runs = new List<int>();
                public static List<WorldObject> settlements = new List<WorldObject>();
                public static Dictionary<int, Faction> factions = new Dictionary<int, Faction>();
                public static int throwFor = -1;

                public static void Reset()
                {
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    WorldTickOwnerContext.multifaction = true;
                    AsyncWorldTimeComp.tickingWorld = false;
                    factions.Clear();
                    foreach (var (id, player) in new[] { (1, true), (2, true), (3, true), (5, false) })
                        factions[id] = new Faction { loadID = id, IsPlayer = player };
                    PlayerFactions.Spectator = factions[3];
                    MapRouting.owners.Clear();
                    FactionExtensions.stack.Clear();
                    CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Clear();
                    WastepackGoodwillOwner.Clear();
                    Log.errors.Clear();
                    records.Clear();
                    runs.Clear();
                    settlements.Clear();
                    throwFor = -1;
                }

                public static void SetMultifaction(bool value) => WorldTickOwnerContext.multifaction = value;
                public static void SetTickingWorld(bool value) => AsyncWorldTimeComp.tickingWorld = value;
                public static void SetSettlement(int tile, int id) =>
                    settlements.Add(new Settlement { Tile = tile, Faction = factions[id] });
                public static void ClearSettlements() => settlements.Clear();
                public static void PushContext(int id) => FactionExtensions.stack.Push(factions[id]);
                public static void ThrowFor(int id) => throwFor = id;

                public static CompDissolutionEffect_Goodwill NewMapComp(int? owner, int tile)
                {
                    var map = new Map { Tile = tile };
                    if (owner != null) MapRouting.owners[map] = factions[owner.Value];
                    var thing = new ThingWithComps { Spawned = true, Map = map };
                    return new CompDissolutionEffect_Goodwill { parent = thing };
                }

                public static void SetPlayerHome(CompDissolutionEffect_Goodwill comp) => comp.parent.Map.IsPlayerHome = true;

                // The pack is in the inventory of a pawn without a faction, in a caravan of the faction
                public static CompDissolutionEffect_Goodwill NewCaravanComp(int faction)
                {
                    var caravan = new Caravan { Faction = factions[faction] };
                    var pawn = new Pawn { holder = caravan };
                    var thing = new ThingWithComps { holder = new Pawn_InventoryTracker { pawn = pawn } };
                    return new CompDissolutionEffect_Goodwill { parent = thing };
                }

                // The pack is in the inventory of a pawn of pawnFaction (a prisoner), in a caravan of the faction
                public static CompDissolutionEffect_Goodwill NewCaravanCompWithPawn(int faction, int pawnFaction)
                {
                    var comp = NewCaravanComp(faction);
                    ((Pawn_InventoryTracker)comp.parent.holder).pawn.Faction = factions[pawnFaction];
                    return comp;
                }

                public static void DissolveMap(CompDissolutionEffect_Goodwill comp, int amount) =>
                    comp.DoDissolutionEffectMap(amount);

                public static void DissolveWorld(CompDissolutionEffect_Goodwill comp, int amount, int tile) =>
                    comp.DoDissolutionEffectWorld(amount, tile);

                public static void AddWorld(int amount, int tile) =>
                    CompDissolutionEffect_Goodwill.AddWorldDissolutionEvent(amount, tile);

                public static void AddGameEvent(int amount, int tile) =>
                    CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Add(
                        new CompDissolutionEffect_Goodwill.GoodwillPollutionEvent { tile = tile, amount = amount });

                public static void Update()
                {
                    try { CompDissolutionEffect_Goodwill.WorldUpdate(); }
                    catch (Exception e) { Log.Error(e.ToString()); } // the world tick's own catch
                }

                public static void Clear() => WastepackGoodwillOwner.Clear();

                public static string Owners() =>
                    string.Join(",", WastepackGoodwillOwner.owned.Select(e => e.owner.loadID));

                public static int GamePending() => CompDissolutionEffect_Goodwill.pendingGoodwillEvents.Count;
                public static object Hint() => WastepackGoodwillOwner.holderHint;
                public static string Records() => string.Join(",", records);
                public static string Runs() => string.Join(",", runs);
                public static int Depth() => FactionExtensions.stack.Count;
                public static int Errors() => Log.errors.Count;
                public static string LastError() => Log.errors.LastOrDefault();
            }
        }
        """;
}
