using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class RollbackPreviewTest
{
    private static readonly DateTime Target = new(2026, 11, 14, 20, 30, 0, DateTimeKind.Utc);

    private static PreviewInput Input(bool? async, IReadOnlyList<PreviewColony> colonies, IReadOnlyList<string>? joiners = null,
        bool mods = false, long target = 100_000, long now = 280_000) =>
        new(Target, Target.AddHours(7.5), target, now, async, colonies, joiners ?? [], mods);

    [Test]
    public void TheHeader_SaysGameTimeAndRealTime()
    {
        var lines = RollbackPreview.Build(Input(true, []));

        // 180,000 ticks: 3 game days and 0 hours.
        Assert.That(lines[0], Is.EqualTo(
            "Back to the save of 2026-11-14 20:30 UTC, 3 game days and 0 hours of play before now (7 hours of real time)."));
        Assert.That(lines.Last(), Is.EqualTo("Accounts, notes and mail are not rolled back."));
    }

    [Test]
    public void AForwardRollback_SaysForward()
    {
        var lines = RollbackPreview.Build(Input(true, [], target: 280_000, now: 100_000));
        Assert.That(lines[0], Does.StartWith("Forward to the save of 2026-11-14 20:30 UTC, 3 game days and 0 hours of play after now"));
    }

    [Test]
    public void TheColonyLines_LoseForwardNoChangeAndCannotBeRead()
    {
        var lines = RollbackPreview.Build(Input(true,
        [
            new PreviewColony("alice's colony", 200_000, 50_000),      // loses 150,000 = 2 days 12 hours
            new PreviewColony("bob's colony", 10_000, 12_500),         // forward 2,500 = 1 hour
            new PreviewColony("carol's colony", 7, 7),
            new PreviewColony("dan's colony", null, 7),
            new PreviewColony("erin's colony", 7, null),
        ]));

        Assert.That(lines.Skip(1).Take(5), Is.EqualTo(new[]
        {
            "alice's colony: loses 2 game days 12 hours.",
            "bob's colony: moves forward 0 game days 1 hours.",
            "carol's colony: no change.",
            "dan's colony: cannot be read.",
            "erin's colony: cannot be read.",
        }));
    }

    [Test]
    public void WithAsyncTimeOff_TheSharedClockLineReplacesTheColonies()
    {
        var lines = RollbackPreview.Build(Input(false, [new PreviewColony("alice's colony", 5, 1)]));
        Assert.That(lines[1], Is.EqualTo("All colonies share the world clock, so each loses the same time."));
        Assert.That(lines.Any(l => l.Contains("alice")), Is.False);
    }

    [Test]
    public void TheJoiners_AreCleaned_AndCutAtFour()
    {
        Assert.That(RollbackPreview.Build(Input(true, [], ["alice", "bo\nb"])).Single(l => l.StartsWith("Players who")),
            Is.EqualTo("Players who joined since that save: alice and bo?b."));

        var many = RollbackPreview.Build(Input(true, [], ["a", "b", "c", "d", "e", "f"])).Single(l => l.StartsWith("Players who"));
        Assert.That(many, Is.EqualTo("Players who joined since that save: a, b, c and d and 2 more."));

        Assert.That(RollbackPreview.Build(Input(true, [])).Any(l => l.StartsWith("Players who")), Is.False);
    }

    [Test]
    public void TheModsLine_KeepsItsWords()
    {
        Assert.That(RollbackPreview.Build(Input(true, [], mods: true)).Last(),
            Is.EqualTo("The mod reference has changed since this generation was written."));
        Assert.That(RollbackPreview.Build(Input(true, [])).Any(l => l.StartsWith("The mod reference")), Is.False);
    }

    [Test]
    public void AShortJournal_IsSaid()
    {
        var input = Input(true, [], ["alice"]) with { JoinersComplete = false };
        var lines = RollbackPreview.Build(input);
        Assert.That(lines, Does.Contain("The journal does not reach back to that save, so this list may be short."));
        Assert.That(RollbackPreview.Build(Input(true, [])).Any(l => l.StartsWith("The journal")), Is.False);
    }

    [Test]
    public void AForwardRollback_IsWordedAsForward_InChatEventAndStart()
    {
        Assert.That(OwnerSafetyTexts.RollbackChat("U", "dylan", -150_000),
            Is.EqualTo("[Server] rolling back to the save of U, asked by dylan. The world moves forward 2 game days 12 hours. The server restarts now."));
        Assert.That(OwnerSafetyTexts.RollbackRequested("U", "dylan", -150_000), Does.Contain("The world moves forward 2 game days 12 hours."));
        Assert.That(OwnerSafetyTexts.RollbackApplied("g", 90, -150_000),
            Is.EqualTo("Rollback: applied generation g. The world is at tick 90, 2 game days 12 hours after the state it replaced."));
        Assert.That(OwnerSafetyTexts.RollbackChat("U", "dylan", 200), Does.Contain("The world goes back 0 game days 0 hours."));
    }
}
