using FluentAssertions;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// D7 B6, the client side of the colony sitter. The client cannot be referenced from this project, so the guard is read as
/// syntax (where it is wired) and the real SitterGuard.cs is compiled with stand-ins and run (what it decides).
/// </summary>
[TestFixture]
public class SitterGuardWiringTest
{
    private const string Guard = "Factions/SitterGuard.cs";
    private const string WorldComp = "AsyncTime/AsyncWorldTimeComp.cs";
    private const string GameCompFile = "Comp/Game/MultiplayerGameComp.cs";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    // ---- the command handler ----

    [Test]
    public void TheWorldCommandHandler_AppliesTheSittersCommand_FromTheCommandsOwnBytes()
    {
        var method = Squash(ClientSource.Method(WorldComp, "AsyncWorldTimeComp", "ExecuteCmd").ToString());

        method.Should().Contain("if(cmdType==CommandType.Sitters)");
        method.Should().Contain("SitterGuard.Apply(cmd)");
    }

    [Test]
    public void TheHandler_IsInsideTheTry_SoTheFinallyRestoresTheIds()
    {
        var method = ClientSource.Method(WorldComp, "AsyncWorldTimeComp", "ExecuteCmd");
        var tryBlock = method.Body!.Statements.OfType<TryStatementSyntax>().Single().Block;

        Squash(tryBlock.ToString()).Should().Contain("CommandType.Sitters");
    }

    [Test]
    public void BothExecuteCmds_PassTheCommandsPlayer_AndTheFinallyRestoresBothIds()
    {
        foreach (var (file, cls) in new[] { ("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp"), (WorldComp, "AsyncWorldTimeComp") })
        {
            var method = ClientSource.Method(file, cls, "ExecuteCmd");
            var tryStatement = method.Body!.Statements.OfType<TryStatementSyntax>().Single();
            var body = Squash(tryStatement.Block.ToString());
            body.Should().Contain("SessionIssuer.EnterCommand(cmd.factionId);", file);
            body.Should().Contain("SessionIssuer.EnterPlayer(cmd.playerId);", file);
            var fin = Squash(tryStatement.Finally!.ToString());
            fin.Should().Contain("SessionIssuer.LeaveCommand(previousIssuer);", file);
            fin.Should().Contain("SessionIssuer.LeavePlayer(previousIssuerPlayer);", file);
        }
    }

    [Test]
    public void TheSittersCommand_IsNeverRunByAMapTickable()
    {
        // It is a world command (global scope). The map comp's ExecuteCmd has no case for it.
        Squash(ClientSource.Method("AsyncTime/AsyncTimeComp.cs", "AsyncTimeComp", "ExecuteCmd").ToString())
            .Should().NotContain("CommandType.Sitters");
    }

    // ---- the saved table ----

    [Test]
    public void TheGameComp_HoldsTheTable_AndSavesItAsTwoSortedLists()
    {
        var text = File.ReadAllText(ClientSource.File(GameCompFile));
        text.Should().Contain("public Dictionary<int, int> sitters = new();");

        var expose = Squash(ClientSource.Method(GameCompFile, "MultiplayerGameComp", "ExposeData").ToString());
        expose.Should().Contain("SitterSimRules.ToLists(sitters,outplayers,outfactions)");
        expose.Should().Contain("Scribe_Collections.Look(refplayers,\"sitterPlayers\",LookMode.Value)");
        expose.Should().Contain("Scribe_Collections.Look(reffactions,\"sitterFactions\",LookMode.Value)");
        expose.Should().Contain("sitters=SitterSimRules.FromLists(players,factions)");
    }

    [Test]
    public void TheSave_WritesNothingForAnEmptyTable_SoASaveWithoutASitIsByteForByteAsBefore()
    {
        var expose = Squash(ClientSource.Method(GameCompFile, "MultiplayerGameComp", "ExposeData").ToString());

        expose.Should().Contain("Scribe.mode!=LoadSaveMode.Saving||sitters.Count>0");
    }

    // ---- the guard reads synced state only ----

    [Test]
    public void TheDecision_ReadsTheTableAndTheExecutingIds_AndNoLocalState()
    {
        foreach (var name in new[] { "Refuses", "IsSitter" })
        {
            var text = Squash(ClientSource.Method(Guard, "SitterGuard", name).ToString());
            text.Should().NotContain("Multiplayer.username", name);
            text.Should().NotContain("Multiplayer.session", name);
            text.Should().NotContain("Find.CurrentMap", name);
            text.Should().NotContain("Faction.OfPlayer", name);
            text.Should().NotContain("Rand.", name);
            text.Should().NotContain("DateTime", name);
        }

        Squash(ClientSource.Method(Guard, "SitterGuard", "Refuses").ToString())
            .Should().Contain("SessionIssuer.executingPlayerId").And.Contain("SessionIssuer.executingFactionId");
    }

    [Test]
    public void Refuses_ReturnsOnAnEmptyTable_BeforeReadingAnythingElse()
    {
        var statements = ClientSource.Method(Guard, "SitterGuard", "Refuses").Body!.Statements;
        var first = string.Concat(statements.Take(2).Select(s => Squash(s.ToString())));

        first.Should().Contain("Count==0").And.Contain("returnfalse");
        first.Should().NotContain("SessionIssuer");
    }

    [Test]
    public void OnlyTheLocalQuestionReadsTheLocalPlayer()
    {
        var local = Squash(ClientSource.Method(Guard, "SitterGuard", "LocalIsSitterOf").ToString());
        local.Should().Contain("Multiplayer.session");
    }

    [Test]
    public void TheMessage_IsShownOnTheActingClientOnly_NeverInACatchUp()
    {
        var text = Squash(ClientSource.Method(Guard, "SitterGuard", "Show").ToString());

        text.Should().Contain("TickPatch.currentExecutingCmdIssuedBySelf");
        text.Should().Contain("TickPatch.Simulating");
        text.Should().Contain("SitterTexts.Refused(");
    }

    // ---- what the real guard decides ----

    private Assembly asm = null!;

    private const string StandIns = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Multiplayer.API { public abstract class Session { public int SessionId; } }

        namespace Multiplayer.Common
        {
            public class ScheduledCommand { public const int NoFaction = -1, NoPlayer = -1; public byte[] data; public int playerId, factionId; }

            // The format strings of the real SitterTexts, compared with it in the tests below
            public static class SitterTexts
            {
                public static string Refused(string ownerName) =>
                    "A colony sitter cannot do this. " + (string.IsNullOrEmpty(ownerName) ? "the owner" : ownerName) + " can when they are back.";
                public static string RefusedLog(string what, int factionId) => "Sitter: refused " + what + " for a sitter in faction " + factionId + ".";
            }

            // The reading rules of the real SittersPayload that the guard's tests need: a short payload is malformed
            public static class SittersPayload
            {
                public const int MaxPairs = 64;
                public static IReadOnlyList<(int PlayerId, int FactionId)> TryRead(byte[] data)
                {
                    if (data == null || data.Length < 4) return null;
                    var count = BitConverter.ToInt32(data, 0);
                    if (count < 0 || count > MaxPairs || data.Length != 4 + 8 * count) return null;
                    var pairs = new List<(int, int)>();
                    for (var i = 0; i < count; i++)
                        pairs.Add((BitConverter.ToInt32(data, 4 + 8 * i), BitConverter.ToInt32(data, 8 + 8 * i)));
                    return pairs;
                }
            }
        }

        namespace Verse
        {
            public static class Find { public static RimWorld.FactionManager FactionManager = new RimWorld.FactionManager(); }

            public static class Log
            {
                public static List<string> warnings = new List<string>();
                public static void Warning(string text) => warnings.Add(text);
            }

            public static class Messages
            {
                public static List<string> shown = new List<string>();
                public static void Message(string text, RimWorld.MessageTypeDef def, bool historical) => shown.Add(text);
            }
        }

        namespace RimWorld
        {
            public class Faction { public int loadID; public bool IsPlayer => true; }
            public class FactionManager { public List<Faction> AllFactionsListForReading = new List<Faction>(); }
            public class MessageTypeDef { }
            public static class MessageTypeDefOf { public static MessageTypeDef RejectInput = new MessageTypeDef(); }
        }

        namespace Verse { public class Map { public RimWorld.Faction owner; } }

        namespace Multiplayer.Client.AsyncTime { public static class AsyncTimeComp { public static Verse.Map executingCmdMap; } }

        namespace Multiplayer.Client.Factions
        {
            public static class MapRouting { public static RimWorld.Faction OwnerOf(Verse.Map map) => map?.owner; }
        }

        namespace Multiplayer.Client
        {
            public static class TickPatch
            {
                public static bool currentExecutingCmdIssuedBySelf;
                public static bool Simulating;
            }

            public class PlayerInfo { public int id; public string username; public int factionId; }
            public class MultiplayerSession { public int playerId; public List<PlayerInfo> players = new List<PlayerInfo>(); }

            public class MultiplayerGameComp { public bool multifaction; public Dictionary<int, int> sitters = new Dictionary<int, int>(); }
            public class MultiplayerGame { public MultiplayerGameComp gameComp = new MultiplayerGameComp(); }

            public static class Multiplayer
            {
                public static object Client = new object();
                public static MultiplayerGame game = new MultiplayerGame();
                public static MultiplayerSession session = new MultiplayerSession();
            }
        }
        """;

    private const string Helper = "Multiplayer.Client.Persistent.SessionIssuer";

    [OneTimeSetUp]
    public void CompileTheGuard() =>
        asm = ClientCompile.CompileText("SitterGuardUnderTest",
            new[] { ClientSource.File("Persistent/SessionIssuer.cs"), ClientSource.File(Guard),
                    ClientSource.CommonFile("Multifaction/SitterSimRules.cs") }.Select(File.ReadAllText), StandIns);

    private T Get<T>(string type, string field) =>
        (T)asm.GetType(type)!.GetField(field, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    private void Set(string type, string field, object? value) =>
        asm.GetType(type)!.GetField(field, BindingFlags.Public | BindingFlags.Static)!.SetValue(null, value);

    private object GameComp
    {
        get
        {
            var game = Get<object>("Multiplayer.Client.Multiplayer", "game");
            return game.GetType().GetField("gameComp")!.GetValue(game)!;
        }
    }

    private Dictionary<int, int> Table => (Dictionary<int, int>)GameComp.GetType().GetField("sitters")!.GetValue(GameComp)!;

    private List<string> Warnings => Get<List<string>>("Verse.Log", "warnings");
    private List<string> Shown => Get<List<string>>("Verse.Messages", "shown");

    [SetUp]
    public void Fresh()
    {
        Set("Multiplayer.Client.Multiplayer", "Client", new object());
        var game = Activator.CreateInstance(asm.GetType("Multiplayer.Client.MultiplayerGame")!)!;
        Set("Multiplayer.Client.Multiplayer", "game", game);
        Set("Multiplayer.Client.Multiplayer", "session", Activator.CreateInstance(asm.GetType("Multiplayer.Client.MultiplayerSession")!));
        asm.GetType("Multiplayer.Client.MultiplayerGameComp")!.GetField("multifaction")!.SetValue(GameComp, true);
        Set(Helper, "executingFactionId", null);
        Set(Helper, "executingPlayerId", null);
        Set("Multiplayer.Client.TickPatch", "currentExecutingCmdIssuedBySelf", false);
        Set("Multiplayer.Client.TickPatch", "Simulating", false);
        Warnings.Clear();
        Shown.Clear();
    }

    private bool Refuses(string what) =>
        (bool)asm.GetType("Multiplayer.Client.Factions.SitterGuard")!.GetMethod("Refuses")!.Invoke(null, [what])!;

    private void Executing(int? player, int? faction)
    {
        Set(Helper, "executingPlayerId", player);
        Set(Helper, "executingFactionId", faction);
    }

    [Test]
    public void AnEmptyTable_RefusesNothing_AndWritesNothing()
    {
        Executing(4, 11);

        Refuses("Banish").Should().BeFalse();
        Warnings.Should().BeEmpty();
        Shown.Should().BeEmpty();
    }

    [Test]
    public void ASitterInTheColonyHeSits_IsRefused_LogsOnceAndShowsTheTextOnTheActingClient()
    {
        Table[4] = 11;
        Executing(4, 11);
        Set("Multiplayer.Client.TickPatch", "currentExecutingCmdIssuedBySelf", true);

        Refuses("Banish").Should().BeTrue();

        Warnings.Should().Equal(SitterTexts.RefusedLog("Banish", 11));
        Shown.Should().Equal(SitterTexts.Refused(null));
    }

    [Test]
    public void TheOtherClients_RefuseTheSameCommand_AndLogTheSameLine_ButShowNothing()
    {
        Table[4] = 11;
        Executing(4, 11);

        Refuses("Banish").Should().BeTrue();

        Warnings.Should().Equal(SitterTexts.RefusedLog("Banish", 11));
        Shown.Should().BeEmpty();
    }

    [Test]
    public void ACatchUp_RefusesAndLogsButShowsNoMessage()
    {
        Table[4] = 11;
        Executing(4, 11);
        Set("Multiplayer.Client.TickPatch", "currentExecutingCmdIssuedBySelf", true);
        Set("Multiplayer.Client.TickPatch", "Simulating", true);

        Refuses("Banish").Should().BeTrue();

        Shown.Should().BeEmpty();
    }

    [Test]
    public void TheOwnersConnectedMember_IsNamedInTheText_NotTheSitter()
    {
        Table[4] = 11;
        Executing(4, 11);
        Set("Multiplayer.Client.TickPatch", "currentExecutingCmdIssuedBySelf", true);
        var session = Get<object>("Multiplayer.Client.Multiplayer", "session");
        var players = (System.Collections.IList)session.GetType().GetField("players")!.GetValue(session)!;
        foreach (var (id, name) in new[] { (4, "Sam"), (9, "Robin") })
        {
            var info = Activator.CreateInstance(asm.GetType("Multiplayer.Client.PlayerInfo")!)!;
            info.GetType().GetField("id")!.SetValue(info, id);
            info.GetType().GetField("username")!.SetValue(info, name);
            info.GetType().GetField("factionId")!.SetValue(info, 11);
            players.Add(info);
        }

        Refuses("Banish").Should().BeTrue();

        Shown.Should().Equal(SitterTexts.Refused("Robin"));
    }

    [Test]
    public void AStaleEntry_NeverRefuses()
    {
        Table[4] = 11;
        Executing(4, 12);

        Refuses("Banish").Should().BeFalse();
        Warnings.Should().BeEmpty();
    }

    [Test]
    public void AListedPlayerUnderAnotherFaction_IsNotRefused_ByTheCommandsOwnIds()
    {
        Table[4] = 17;
        Executing(4, 20);

        Refuses("Banish").Should().BeFalse();
        Warnings.Should().BeEmpty();
    }

    [Test]
    public void AnotherPlayerOfTheColony_IsNotRefused()
    {
        Table[4] = 11;
        Executing(5, 11);

        Refuses("Banish").Should().BeFalse();
    }

    [Test]
    public void WhileNoCommandExecutes_NothingIsRefused()
    {
        Table[4] = 11;
        Executing(null, null);

        Refuses("Banish").Should().BeFalse();
    }

    [Test]
    public void WithoutMultifaction_ATableThatSomehowFilled_RefusesNothing()
    {
        Table[4] = 11;
        Executing(4, 11);
        asm.GetType("Multiplayer.Client.MultiplayerGameComp")!.GetField("multifaction")!.SetValue(GameComp, false);

        Refuses("Banish").Should().BeFalse();
    }

    [Test]
    public void WithoutAClient_NothingIsRefused()
    {
        Table[4] = 11;
        Executing(4, 11);
        Set("Multiplayer.Client.Multiplayer", "Client", null);

        Refuses("Banish").Should().BeFalse();
    }

    [Test]
    public void TheSnapshot_ReplacesTheTable_AndAMalformedOneLeavesItAsItWas()
    {
        var apply = asm.GetType("Multiplayer.Client.Factions.SitterGuard")!.GetMethod("ApplyPayload")!;
        Table[1] = 10;

        apply.Invoke(null, [SittersPayload.Write([(4, 11), (5, 12)]), -1, -1]);
        Table.Should().BeEquivalentTo(new Dictionary<int, int> { [4] = 11, [5] = 12 });

        apply.Invoke(null, [new byte[] { 1, 2 }, -1, -1]);
        Table.Should().BeEquivalentTo(new Dictionary<int, int> { [4] = 11, [5] = 12 });
        Warnings.Should().ContainSingle().Which.Should().Contain("Sitters");

        apply.Invoke(null, [SittersPayload.Write([]), -1, -1]);
        Table.Should().BeEmpty();
    }

    [Test]
    public void TheSnapshot_FromAPlayer_IsIgnored()
    {
        var apply = asm.GetType("Multiplayer.Client.Factions.SitterGuard")!.GetMethod("ApplyPayload")!;
        Table[1] = 10;
        var accepted = (bool)apply.Invoke(null, [SittersPayload.Write([(4, 11)]), 3, 20])!;

        accepted.Should().BeFalse();
        Table.Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 10 });
    }

    // ---- IsOnAnotherColonysMap: the predicate of the permit and gear refusals, run with a stand-in command map and owner ----

    // Colonies 11 and 12 exist; the command runs for colony 11 on a map owned by colony ownerId (null: no colony owns it),
    // or on no map at all (noMap)
    private bool OnAnotherColonysMap(int? ownerId, bool noMap = false)
    {
        var manager = Get<object>("Verse.Find", "FactionManager");
        var list = (System.Collections.IList)manager.GetType().GetField("AllFactionsListForReading")!.GetValue(manager)!;
        list.Clear();
        foreach (var id in new[] { 11, 12 })
        {
            var faction = Activator.CreateInstance(asm.GetType("RimWorld.Faction")!)!;
            faction.GetType().GetField("loadID")!.SetValue(faction, id);
            list.Add(faction);
        }

        object? map = null;
        if (!noMap)
        {
            map = Activator.CreateInstance(asm.GetType("Verse.Map")!)!;
            if (ownerId != null)
                map.GetType().GetField("owner")!.SetValue(map, list.Cast<object>().Single(f => (int)f.GetType().GetField("loadID")!.GetValue(f)! == ownerId));
        }

        Set("Multiplayer.Client.AsyncTime.AsyncTimeComp", "executingCmdMap", map);
        Executing(4, 11);
        return (bool)asm.GetType("Multiplayer.Client.Factions.SitterGuard")!.GetMethod("IsOnAnotherColonysMap")!.Invoke(null, null)!;
    }

    [Test]
    public void ACommandOnAMapOfAnotherColony_IsOnAnotherColonysMap()
    {
        OnAnotherColonysMap(12).Should().BeTrue();
    }

    [Test]
    public void ACommandOnTheMapOfItsOwnColony_IsNotOnAnotherColonysMap()
    {
        OnAnotherColonysMap(11).Should().BeFalse();
    }

    [Test]
    public void AMapNoColonyOwns_AndACommandWithNoMap_AreNotOnAnotherColonysMap()
    {
        OnAnotherColonysMap(null).Should().BeFalse("a map no colony owns is nobody's");
        OnAnotherColonysMap(null, noMap: true).Should().BeFalse("a command with no map of its own");
    }
}
