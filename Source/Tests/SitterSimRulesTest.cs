using FluentAssertions;
using Multiplayer.Common;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// D7 B6, the simulated side of the colony sitter, pure: the table every client replaces at the same point of the command
/// order, what a command's author is judged by, and the two saved lists. The client wiring is read in SitterGuardWiringTest.
/// </summary>
[TestFixture]
public class SitterSimRulesTest
{
    private static byte[] Payload(params (int Player, int Faction)[] pairs) => SittersPayload.Write(pairs);

    // ---- the command replaces the whole table ----

    [Test]
    public void ACommand_ReplacesTheTable_NotMergesIt()
    {
        var table = new Dictionary<int, int> { [1] = 10, [2] = 20 };

        var replaced = SitterSimRules.TryReplace(table, Payload((3, 30)));

        replaced.Should().BeTrue();
        table.Should().BeEquivalentTo(new Dictionary<int, int> { [3] = 30 });
    }

    [Test]
    public void TheSameCommandTwice_LeavesTheSameTable()
    {
        var table = new Dictionary<int, int>();
        var payload = Payload((5, 50), (6, 60));

        SitterSimRules.TryReplace(table, payload);
        var once = new Dictionary<int, int>(table);
        SitterSimRules.TryReplace(table, payload);

        table.Should().BeEquivalentTo(once);
    }

    [Test]
    public void AnEmptyTable_ClearsEveryEntry()
    {
        var table = new Dictionary<int, int> { [1] = 10 };

        SitterSimRules.TryReplace(table, Payload()).Should().BeTrue();

        table.Should().BeEmpty();
    }

    [Test]
    public void AMalformedPayload_LeavesTheTableAsItWas([Values("null", "short", "countTooBig", "lengthMismatch", "negativeId", "duplicate", "tooMany")] string kind)
    {
        var table = new Dictionary<int, int> { [1] = 10, [2] = 20 };
        var before = new Dictionary<int, int>(table);

        var data = kind switch
        {
            "null" => null,
            "short" => new byte[] { 1, 0 },
            "countTooBig" => ByteWriter.GetBytes(SittersPayload.MaxPairs + 1),
            "lengthMismatch" => ByteWriter.GetBytes(2, 7, 70),
            "negativeId" => ByteWriter.GetBytes(1, -1, 70),
            "duplicate" => ByteWriter.GetBytes(2, 7, 70, 7, 71),
            _ => ByteWriter.GetBytes(Enumerable.Range(0, SittersPayload.MaxPairs + 1)
                .SelectMany(i => new object[] { i, 1 }).Prepend(SittersPayload.MaxPairs + 1).ToArray())
        };

        SitterSimRules.TryReplace(table, data).Should().BeFalse(kind);
        table.Should().BeEquivalentTo(before, kind);
    }

    // ---- who the executing command belongs to ----

    [Test]
    public void ASitterWhoseSatColonyIsTheCommandsColony_IsRefused()
    {
        var table = new Dictionary<int, int> { [4] = 11 };

        SitterSimRules.IsSittingFor(table, 4, 11).Should().BeTrue();
    }

    [Test]
    public void AStaleEntry_NeverRefuses()
    {
        // The player's commands carry his own colony now (the move came before the table that drops him).
        var table = new Dictionary<int, int> { [4] = 11 };

        SitterSimRules.IsSittingFor(table, 4, 12).Should().BeFalse();
    }

    [Test]
    public void AListedPlayerActingUnderAnotherFaction_IsNotASitterForThatCommand()
    {
        // listed for colony 17, the command executes under faction 20 (he moved himself home): not refused
        var table = new Dictionary<int, int> { [4] = 17 };

        SitterSimRules.IsSittingFor(table, 4, 20).Should().BeFalse();
        SitterSimRules.IsSittingFor(table, 4, 17).Should().BeTrue();
    }

    [Test]
    public void AnotherPlayerOfTheSameColony_IsNotRefused()
    {
        var table = new Dictionary<int, int> { [4] = 11 };

        SitterSimRules.IsSittingFor(table, 5, 11).Should().BeFalse();
    }

    [Test]
    public void AnEmptyTable_RefusesNothing_WhateverTheIds()
    {
        SitterSimRules.IsSittingFor(new Dictionary<int, int>(), 4, 11).Should().BeFalse();
        SitterSimRules.IsSittingFor(null, 4, 11).Should().BeFalse();
    }

    [TestCase(null, 11)]
    [TestCase(4, null)]
    [TestCase(null, null)]
    public void ACommandWithoutAPlayerOrAFaction_IsNeverASitters(int? player, int? faction)
    {
        var table = new Dictionary<int, int> { [4] = 11 };

        SitterSimRules.IsSittingFor(table, player, faction).Should().BeFalse();
    }

    // ---- law 2: what the save holds is the table ----

    [Test]
    public void TheSavedLists_AreSortedByPlayerId_SoEqualTablesSaveEqualBytes()
    {
        var a = new Dictionary<int, int> { [9] = 90, [2] = 20, [5] = 50 };
        var b = new Dictionary<int, int> { [5] = 50, [9] = 90, [2] = 20 };

        SitterSimRules.ToLists(a, out var aPlayers, out var aFactions);
        SitterSimRules.ToLists(b, out var bPlayers, out var bFactions);

        aPlayers.Should().Equal(2, 5, 9);
        aFactions.Should().Equal(20, 50, 90);
        bPlayers.Should().Equal(aPlayers);
        bFactions.Should().Equal(aFactions);
    }

    [Test]
    public void ALoadedTable_EqualsTheTableThatWasSaved()
    {
        var live = new Dictionary<int, int> { [9] = 90, [2] = 20, [5] = 50 };

        SitterSimRules.ToLists(live, out var players, out var factions);
        var loaded = SitterSimRules.FromLists(players, factions);

        loaded.Should().BeEquivalentTo(live);
    }

    [Test]
    public void ASaveWithoutTheLists_LoadsAnEmptyTable()
    {
        SitterSimRules.FromLists(null, null).Should().BeEmpty();
        SitterSimRules.FromLists(new List<int>(), new List<int>()).Should().BeEmpty();
    }

    [Test]
    public void DamagedLists_LoadAnEmptyTable_NeverHalfOfIt()
    {
        SitterSimRules.FromLists(new[] { 1, 2 }, new[] { 10 }).Should().BeEmpty("different length");
        SitterSimRules.FromLists(new[] { 1 }, null).Should().BeEmpty("one list missing");
        SitterSimRules.FromLists(new[] { 1, 1 }, new[] { 10, 11 }).Should().BeEmpty("a player twice");
        SitterSimRules.FromLists(new[] { 1, -2 }, new[] { 10, 11 }).Should().BeEmpty("a negative player");
        SitterSimRules.FromLists(new[] { 1, 2 }, new[] { 10, -1 }).Should().BeEmpty("a negative faction");
        SitterSimRules.FromLists(Enumerable.Range(0, SittersPayload.MaxPairs + 1).ToList(),
            Enumerable.Range(0, SittersPayload.MaxPairs + 1).ToList()).Should().BeEmpty("more than the cap");
    }

    // A veteran that ran the commands and a joiner that loaded a join point and replayed the commands after it hold one table.
    [Test]
    public void AJoiner_HoldsTheVeteransTable_AtEveryPointOfTheCommandOrder()
    {
        var commands = new[]
        {
            Payload(),
            Payload((4, 11)),            // a take
            Payload((4, 11)),            // a join snapshot: the same value twice
            Payload((4, 11), (7, 12)),   // a second sit
            Payload((7, 12)),            // the first one ended
            Payload()                    // the second one ended
        };

        for (var joinPoint = 0; joinPoint < commands.Length; joinPoint++)
        {
            var veteran = new Dictionary<int, int>();
            Dictionary<int, int>? joiner = null;
            for (var i = 0; i < commands.Length; i++)
            {
                SitterSimRules.TryReplace(veteran, commands[i]);
                if (i == joinPoint)
                {
                    // the join point is a save of the veteran's table at that point, reloaded
                    SitterSimRules.ToLists(veteran, out var p, out var f);
                    joiner = SitterSimRules.FromLists(p, f);
                }
                else if (joiner != null)
                    SitterSimRules.TryReplace(joiner, commands[i]);

                if (joiner != null)
                    joiner.Should().BeEquivalentTo(veteran, $"join point {joinPoint}, after command {i}");
            }
        }
    }
}
