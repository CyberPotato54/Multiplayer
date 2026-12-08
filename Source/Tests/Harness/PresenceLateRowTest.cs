using FluentAssertions;
using Multiplayer.Harness;
using Multiplayer.Harness.Shared;

namespace Tests.Harness;

/// <summary>
/// R-PRES2 and R-PRES3 run with faction memory on, so a returning B gets its colony at the join. R-PRES4 `presence-late` is the
/// memory-off variant: B returns to the server as a spectator and joins its colony by hand, and the view comes back (the one-shot
/// retry of the restore in ViewRecallClient).
/// </summary>
[TestFixture]
public class PresenceLateRowTest
{
    private static readonly SeedInfo Mf = new("mf", true, true, 11, new[] { 0, 1 });

    private static ScenarioPlan Build(string name) =>
        Scenarios.Build(new ScenarioOptions(name, Mf, Path.GetTempPath(), Ticks: 18000));

    private static string Line(PlanStep s) => $"{s.Condition} {s.Verb} {string.Join(" ", s.Args)}".TrimEnd();

    [TestCase("presence-rejoin")]
    [TestCase("presence-restart")]
    public void TheRowsWithAColonyAtTheJoin_RunWithFactionMemoryOn(string row)
    {
        var toml = ServerSettingsWriter.Toml(Build(row).Settings);
        toml.Should().Contain("[identity]").And.Contain("factions = \"Remember\"");
    }

    [Test]
    public void ThePresenceLateRow_RunsWithFactionMemoryOff_AndThePlainPresenceRowToo()
    {
        foreach (var row in new[] { "presence-late", "presence" })
            ServerSettingsWriter.Toml(Build(row).Settings).Should().NotContain("[identity]").And.NotContain("factions");
    }

    [Test]
    public void ThePresenceLateRow_ReconnectsB_ThenJoinsItsColonyByHand_AndExpectsTheViewBack()
    {
        var p = Build("presence-late");
        p.ViewRestores.Should().Be(1);
        p.Actions.Should().ContainItemsAssignableTo<RestartServerAfterMark>();
        var b = p.PlanB.Steps.Select(Line).ToList();
        var connect = b.FindIndex(l => l.Contains(" connect "));
        var join = b.FindLastIndex(l => l.EndsWith("join-faction 11"));
        connect.Should().BeGreaterThan(-1);
        join.Should().BeGreaterThan(connect, "B picks its colony only after it is back on the server");
        b.Should().Contain(l => l.Contains("select-thing $viewer"));
        PresenceRows.ModeRefusal("presence-late", LaunchMode.Batch, LaunchMode.Batch).Should().NotBeNull();
        PresenceRows.ModeRefusal("presence-late", LaunchMode.Windowed, LaunchMode.Windowed).Should().BeNull();
    }

    [Test]
    public void TheDocs_HaveTheRowAndTheMemorySettingOfTheOthers()
    {
        var docs = File.ReadAllText(Path.Combine(DriverRulesTest.FindRepositoryRoot(), "docs", "harness.md")).Replace("\r\n", "\n");
        var row = docs.Split('\n').Single(l => l.StartsWith("| R-PRES4 |", StringComparison.Ordinal));
        row.Should().Contain("run presence-late --seed mf --windowed").And.Contain("NotMine").And.Contain("spectator");
        docs.Should().Contain("`[identity] factions = \"Remember\"`");
    }
}
