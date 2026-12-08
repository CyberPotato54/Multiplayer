using Microsoft.CodeAnalysis;
using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;
using Multiplayer.Harness.Shared;

namespace Tests;

/// <summary>
/// The guard on the Settle command (v0.1.3): vanilla's Settle runs on every client for a caravan on a tile that another
/// colony just settled (two caravans settling the same tile, or a confirm dialog open while another colony settles there):
/// AddNewHome adds a settlement without a map, GetOrGenerateMap returns the other colony's map and the second long event
/// enters a null map, which sends every player to the main menu. The cancel refuses the command from the synced world
/// state alone. The registration is read as syntax and the rule is run against stand-ins of the game types.
/// </summary>
[TestFixture]
public class SettleGuardTest
{
    private const string SyncMethodsFile = "Syncing/Game/SyncMethods.cs";
    private const string GuardFile = "Syncing/Game/SettleGuard.cs";

    private const string Stubs = """
        using System.Linq;
        using System.Reflection;
        public struct PlanetTile { public int tileId; public PlanetTile(int id) { tileId = id; } }
        public class Caravan { public PlanetTile Tile; public Caravan(int tile) { Tile = new PlanetTile(tile); } }
        public class CampClosure { public int other; public Caravan caravan; }
        public class Map { }
        public static class TileFinder
        {
            public static HashSet<int> Valid = new HashSet<int>();
            public static bool IsValidTileForNewSettlement(PlanetTile tile, System.Text.StringBuilder reason = null, bool forGravship = false) => Valid.Contains(tile.tileId);
        }
        public class Game { public HashSet<int> Maps = new HashSet<int>(); public Map FindMap(PlanetTile tile) => Maps.Contains(tile.tileId) ? new Map() : null; }
        public static class Current { public static Game Game = new Game(); }
        public class WorldObjectsHolder { public HashSet<int> Parents = new HashSet<int>(); public bool AnyMapParentAt(PlanetTile tile) => Parents.Contains(tile.tileId); }
        public static class Find { public static WorldObjectsHolder WorldObjects = new WorldObjectsHolder(); }
        public static class SettleInEmptyTileUtility
        {
            public static HashSet<int> CanCreate = new HashSet<int>();
            public static bool CanCreateMapAt(PlanetTile tile, bool forGravship = false) => CanCreate.Contains(tile.tileId);
        }
        public static class TickPatch { public static bool currentExecutingCmdIssuedBySelf; public static bool Simulating; }
        public static class MessageTypeDefOf { public static object RejectInput = new object(); }
        public static class Messages
        {
            public static List<string> Lines = new List<string>();
            public static void Message(string text, object def, bool historical = true) { Lines.Add(text + "|" + historical); }
        }
        public static class Log { public static List<string> Lines = new List<string>(); public static void Warning(string text) { Lines.Add(text); } }
        public static class SettleTexts
        {
            public const string RefusedMessage = "settle message";
            public const string CampRefusedMessage = "camp message";
            public static string RefusedLog(int tile, bool hasMap) => "refused " + tile + " " + hasMap;
            public static string CampRefusedLog(int tile) => "camp refused " + tile;
            public static string ColonyTileRefusedLog(int tile) => "colony refused " + tile;
        }
        """;

    private static string Squash(Microsoft.CodeAnalysis.SyntaxNode node) => string.Concat(node.ToString().Where(c => !char.IsWhiteSpace(c)));

    private static ImplCompile.Compiled Code(IEnumerable<int> valid, IEnumerable<int> maps, IEnumerable<int>? canCreate = null,
        IEnumerable<int>? parents = null)
    {
        var code = ImplCompile.Compile(Stubs,
            ClientSource.Method(GuardFile, "SettleGuard", "RefusesOccupiedTile"),
            ClientSource.Method(GuardFile, "SettleGuard", "RefusesOccupiedCampTile"),
            ClientSource.Method(GuardFile, "SettleGuard", "CaravanOfClosure"),
            ClientSource.Method(GuardFile, "SettleGuard", "RefusesColonyTile"),
            ClientSource.Method(GuardFile, "SettleGuard", "TellTheIssuer"));
        code.Field<HashSet<int>>("TileFinder", "Valid").UnionWith(valid);
        ((HashSet<int>)code.Stub("Game").GetField("Maps")!.GetValue(code.Field<object>("Current", "Game"))!).UnionWith(maps);
        code.Field<HashSet<int>>("SettleInEmptyTileUtility", "CanCreate").UnionWith(canCreate ?? []);
        ((HashSet<int>)code.Stub("WorldObjectsHolder").GetField("Parents")!.GetValue(code.Field<object>("Find", "WorldObjects"))!).UnionWith(parents ?? []);
        return code;
    }

    private static bool Refuses(ImplCompile.Compiled code, int tile)
    {
        var caravan = Activator.CreateInstance(code.Stub("Caravan"), tile);
        return (bool)code.Call("RefusesOccupiedTile", null, new object?[] { caravan })!;
    }

    private static bool RefusesCamp(ImplCompile.Compiled code, int tile)
    {
        var closure = Activator.CreateInstance(code.Stub("CampClosure"))!;
        code.Stub("CampClosure").GetField("caravan")!.SetValue(closure, Activator.CreateInstance(code.Stub("Caravan"), tile));
        return (bool)code.Call("RefusesOccupiedCampTile", closure, Array.Empty<object>())!;
    }

    private static void Issuer(ImplCompile.Compiled code, bool self, bool simulating = false)
    {
        code.Set("TickPatch", "currentExecutingCmdIssuedBySelf", self);
        code.Set("TickPatch", "Simulating", simulating);
    }

    [Test]
    public void SettleIsRegisteredWithTheCancelAfterTheOwnerAndSitterGuards()
    {
        var line = ClientSource.Method(SyncMethodsFile, "SyncMethods", "Init").Body!.Statements.Select(Squash)
            .Single(s => s.Contains("typeof(SettleInEmptyTileUtility)"));
        line.Should().Be("SyncMethod.Register(typeof(SettleInEmptyTileUtility),nameof(SettleInEmptyTileUtility.Settle))" +
                         ".OwnedBy(CommandOwners.OfCaravan).RefusedForSitters().CancelIf(SettleGuard.RefusesOccupiedTile).CancelIfAnyArgNull();");
    }

    [Test]
    public void TheHandlerRunsTheCancelAfterTheOwnerCheckAndTheSitterGuard()
    {
        var text = Squash(ClientSource.Method("Syncing/Handler/SyncMethod.cs", "SyncMethod", "Handle"));
        var owner = text.IndexOf("SessionIssuer.Allows(", StringComparison.Ordinal);
        var sitter = text.IndexOf("SitterGuard.Refuses(", StringComparison.Ordinal);
        var cancel = text.IndexOf("cancelIf(target,args)", StringComparison.Ordinal);
        owner.Should().BePositive();
        sitter.Should().BeGreaterThan(owner);
        cancel.Should().BeGreaterThan(sitter);
    }

    [Test]
    public void ARuleReadsOnlyTheCaravansTileAndTheWorld()
    {
        var text = Squash(ClientSource.Method(GuardFile, "SettleGuard", "RefusesOccupiedTile"));
        text.Should().Contain("TileFinder.IsValidTileForNewSettlement(").And.Contain("Current.Game.FindMap(");
        text.Should().NotContain("Faction.OfPlayer").And.NotContain("Find.CurrentMap").And.NotContain("Random");
    }

    [Test]
    public void AValidEmptyTile_IsNotRefused_AndWritesNoLine()
    {
        var code = Code([5], []);
        Refuses(code, 5).Should().BeFalse();
        code.Field<List<string>>("Log", "Lines").Should().BeEmpty();
    }

    [Test]
    public void ATileTheGameRejects_IsRefused_WithOneLine()
    {
        // another colony's settlement, a tile next to one, ocean, impassable mountains: IsValidTileForNewSettlement says no
        var code = Code([5], []);
        Refuses(code, 17).Should().BeTrue();
        code.Field<List<string>>("Log", "Lines").Should().Equal("refused 17 False");
    }

    [Test]
    public void ATileThatHasAMap_IsRefused_EvenWhenTheGameCallsItValid()
    {
        // a Camp on the tile makes IsValidTileForNewSettlement true (TileFinder.cs 126-128) while its map exists
        var code = Code([5, 9], [9]);
        Refuses(code, 9).Should().BeTrue();
        Refuses(code, 5).Should().BeFalse();
        code.Field<List<string>>("Log", "Lines").Should().Equal("refused 9 True");
    }

    [Test]
    public void ACommandWithoutACaravan_IsLeftToTheNullCheck()
    {
        var code = Code([], []);
        ((bool)code.Call("RefusesOccupiedTile", null, new object?[] { null })!).Should().BeFalse();
        ((bool)code.Call("RefusesOccupiedTile", null, Array.Empty<object>())!).Should().BeFalse();
    }

    [Test]
    public void TheLogLineIsNoSitterOrOwnerRefusalOfTheRigsCounts()
    {
        var line = Multiplayer.Common.Multifaction.SettleTexts.RefusedLog(17, false);
        line.Should().Contain("17");
        SitterRows.IsSitterRefusal(line).Should().BeFalse();
        SitterRows.IsOwnerRefusal(line).Should().BeFalse();
        Multiplayer.Common.Multifaction.SettleTexts.RefusedLog(17, true).Should().NotBe(line);
    }

    // ---- the message of the player who pressed the button ----

    [Test]
    public void TheMessage_GoesToTheIssuerOnly_NeverWhileACatchUpSimulates_AndIsOutOfTheArchive()
    {
        var code = Code([5], []);
        Issuer(code, self: true);
        Refuses(code, 17).Should().BeTrue();
        code.Field<List<string>>("Messages", "Lines").Should().Equal("settle message|False");
        code.Field<List<string>>("Log", "Lines").Should().HaveCount(1, "the log line is written on every client");

        var other = Code([5], []);
        Issuer(other, self: false);
        Refuses(other, 17).Should().BeTrue();
        other.Field<List<string>>("Messages", "Lines").Should().BeEmpty("a client that did not press the button reads nothing");
        other.Field<List<string>>("Log", "Lines").Should().HaveCount(1);

        var replay = Code([5], []);
        Issuer(replay, self: true, simulating: true);
        Refuses(replay, 17).Should().BeTrue();
        replay.Field<List<string>>("Messages", "Lines").Should().BeEmpty("a catch-up shows no message");

        var fine = Code([5], []);
        Issuer(fine, self: true);
        Refuses(fine, 5).Should().BeFalse();
        fine.Field<List<string>>("Messages", "Lines").Should().BeEmpty();
    }

    [Test]
    public void TheTextsAreShortAndPlain_AndNoRefusalCountOfTheRigReadsThem()
    {
        var lines = new[]
        {
            SettleTexts.RefusedLog(17, false), SettleTexts.RefusedLog(17, true), SettleTexts.CampRefusedLog(17),
            SettleTexts.ColonyTileRefusedLog(17), SettleTexts.RefusedMessage, SettleTexts.CampRefusedMessage,
            SettleTexts.ColonyTileRefusedMessage,
        };
        foreach (var line in lines)
        {
            // no sitter or owner refusal count of the rig reads any of them
            SitterRows.IsSitterRefusal(line).Should().BeFalse(line);
            SitterRows.IsOwnerRefusal(line).Should().BeFalse(line);
            line.Should().NotContain("â");
        }


        SettleTexts.RefusedMessage.Should().Be("This tile can no longer be settled.");
        SettleTexts.CampRefusedLog(17).Should().Contain("17");
        SettleTexts.ColonyTileRefusedLog(17).Should().Contain("17");
    }

    // ---- Set up camp ----

    [Test]
    public void SetupCamp_IsRegisteredWithTheCancelAndTheOwnerCheck()
    {
        var statement = ClientSource.Root("Syncing/Game/SyncDelegates.cs").DescendantNodes().OfType<ExpressionStatementSyntax>()
            .Select(t => Squash(t.Expression.WithoutTrivia()) + ";").Single(t => t.Contains("nameof(SettleInEmptyTileUtility.SetupCamp)"));
        statement.Should().Be("SyncDelegate.Lambda(typeof(SettleInEmptyTileUtility),nameof(SettleInEmptyTileUtility.SetupCamp),0)" +
                              ".CancelIf(SettleGuard.RefusesOccupiedCampTile).OwnedBy(CommandOwners.CaravanOfClosure);");
    }

    [Test]
    public void TheCampCancel_MirrorsTheCampButton_AndReadsSyncedStateOnly()
    {
        var text = Squash(ClientSource.Method(GuardFile, "SettleGuard", "RefusesOccupiedCampTile"));
        // vanilla's gizmo (SettleInEmptyTileUtility.SetupCamp): disabled when !CanCreateMapAt(tile) || AnyMapParentAt(tile)
        text.Should().Contain("SettleInEmptyTileUtility.CanCreateMapAt(tile)&&!Find.WorldObjects.AnyMapParentAt(tile)");
        text.Should().NotContain("Faction.OfPlayer").And.NotContain("Find.CurrentMap").And.NotContain("Random");
    }

    [Test]
    public void ACampOnAFreeTile_IsNotRefused()
    {
        var code = Code([], [], canCreate: [5]);
        Issuer(code, self: true);
        RefusesCamp(code, 5).Should().BeFalse();
        code.Field<List<string>>("Log", "Lines").Should().BeEmpty();
        code.Field<List<string>>("Messages", "Lines").Should().BeEmpty();
    }

    [Test]
    public void ACampOnATileAnotherColonySettled_IsRefused_WithALineAndTheMessageForTheIssuer()
    {
        // the settlement's map parent is there and no map can be made
        var code = Code([], [], canCreate: [5, 9], parents: [9]);
        Issuer(code, self: true);
        RefusesCamp(code, 9).Should().BeTrue();
        RefusesCamp(code, 11).Should().BeTrue("the tile cannot take a map at all");
        code.Field<List<string>>("Log", "Lines").Should().Equal("camp refused 9", "camp refused 11");
        code.Field<List<string>>("Messages", "Lines").Should().Equal("camp message|False", "camp message|False");
    }

    [Test]
    public void ACampCommandWithoutACaravanInItsClosure_IsLeftToTheOwnerCheck()
    {
        var code = Code([], []);
        ((bool)code.Call("RefusesOccupiedCampTile", new object(), Array.Empty<object>())!).Should().BeFalse();
        ((bool)code.Call("RefusesOccupiedCampTile", null, Array.Empty<object>())!).Should().BeFalse();
    }

    // ---- Create colony ----

    [Test]
    public void TheColonyCreation_RefusesATileThatIsNotFreeAnyMore_BeforeAnythingIsMade()
    {
        var statements = ClientSource.Method("Factions/FactionCreator.cs", "FactionCreator", "CreateFaction").Body!.Statements.ToList();
        var refusal = statements.FindIndex(t => Squash(t).Contains("SettleGuard.RefusesColonyTile("));
        var longEvent = statements.FindIndex(t => Squash(t).Contains("LongEventHandler.QueueLongEvent"));
        refusal.Should().BeGreaterThanOrEqualTo(0);
        longEvent.Should().BeGreaterThan(refusal);

        var text = Squash(statements[refusal]);
        text.Should().StartWith("if(creationData.generateMap&&SettleGuard.RefusesColonyTile(creationData.startingTile))");
        text.Should().Contain("pawnStore.Remove(playerId);").And.Contain("SettleGuard.TellTheIssuer(SettleTexts.ColonyTileRefusedMessage);")
            .And.Contain("return;");
        // the verdict reads the tile only, the same on every PC
        text.Should().NotContain("executingOnlyOnIssuer").And.NotContain("Find.CurrentMap");
    }

    [Test]
    public void TheColonyTileCancel_RefusesAnInvalidTile_AndWritesOneLine()
    {
        var code = Code([5], []);
        var valid = code.Call("RefusesColonyTile", Activator.CreateInstance(code.Stub("PlanetTile"), 5));
        valid.Should().Be(false);
        code.Field<List<string>>("Log", "Lines").Should().BeEmpty();
        var taken = code.Call("RefusesColonyTile", Activator.CreateInstance(code.Stub("PlanetTile"), 17));
        taken.Should().Be(true);
        code.Field<List<string>>("Log", "Lines").Should().Equal("colony refused 17");
    }

    [Test]
    public void TheColonyTileCancel_RefusesAValidTileThatHasAMap_ACampsTileWhileItsMapIsUp()
    {
        // IsValidTileForNewSettlement says yes for a Camp; the map of the camp is still there
        var code = Code([5, 9], [9]);
        code.Call("RefusesColonyTile", Activator.CreateInstance(code.Stub("PlanetTile"), 5)).Should().Be(false);
        code.Call("RefusesColonyTile", Activator.CreateInstance(code.Stub("PlanetTile"), 9)).Should().Be(true);
        code.Field<List<string>>("Log", "Lines").Should().Equal("colony refused 9");
    }

    [Test]
    public void TheCreateColonyButton_GivesAReasonForATileThatHasAMap()
    {
        var text = Squash(ClientSource.Method("Factions/FactionSidebar.cs", "FactionSidebar", "FactionCreationCanBeStarted"));
        text.Should().Contain("elseif(Current.Game.FindMap(Find.WorldInterface.SelectedTile)!=null)");
        text.Should().Contain("ShowRejectInputMessage(SettleTexts.ColonyTileHasMapReason);");
        // after the game's own tile test, before the success
        text.IndexOf("IsValidTileForNewSettlement", StringComparison.Ordinal).Should().BeLessThan(text.IndexOf("FindMap(", StringComparison.Ordinal));
        SettleTexts.ColonyTileHasMapReason.Should().Be("A map is already open on this tile.");
    }
}
