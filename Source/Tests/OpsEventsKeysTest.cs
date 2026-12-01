using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class OpsEventsKeysTest
{
    private static readonly string[] Defaults =
    {
        "server.*", "player.joined", "player.left", "joinpoint.failed", "desync.*", "shutdown.*", "rollback.requested", "rollback.applied", "rollback.refused",
        "note.posted", "commandlog.failed", "commandlog.recovered", "joinpoint.stuck", "world.size", "mods.planned",
        "knock.sent", "plan.*"
    };

    [TearDown]
    public void TearDown() => MultiplayerServer.instance = null;

    private static OpsSettings Ok(string toml)
    {
        var (ops, _, problems) = OpsToml.Read(toml);
        Assert.That(problems, Is.Empty);
        return ops!;
    }

    private static string OneProblem(string toml)
    {
        var (ops, _, problems) = OpsToml.Read(toml);
        Assert.That(ops, Is.Null);
        Assert.That(problems, Has.Count.EqualTo(1));
        return problems[0];
    }

    [Test]
    public void EventsAdd_AppendsToTheDefaultList()
    {
        var ops = Ok("[webhook]\neventsAdd = [\"map.*\", \"lag.*\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(Defaults.Concat(new[] { "map.*", "lag.*" })));
        Assert.That(ops.WantsEvent("map.disputed"), Is.True);
    }

    [Test]
    public void EventsAdd_SkipsAKindThatIsAlreadyThere()
    {
        var ops = Ok("[webhook]\neventsAdd = [\"player.left\", \"map.*\", \"map.*\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(Defaults.Concat(new[] { "map.*" })));
    }

    [Test]
    public void EventsRemove_DropsWholeEntriesOfTheDefaultList()
    {
        var ops = Ok("[webhook]\neventsRemove = [\"player.left\", \"note.posted\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(Defaults.Where(k => k != "player.left" && k != "note.posted")));
        Assert.That(ops.WantsEvent("player.left"), Is.False);
    }

    [Test]
    public void EventsRemove_OfAWildcardEntry_DoesNotRemoveOneKindFromIt()
    {
        var ops = Ok("[webhook]\neventsRemove = [\"server.started\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(Defaults));
        Assert.That(ops.WantsEvent("server.started"), Is.True);
    }

    [Test]
    public void BothKeys_ApplyOnTopOfAnExplicitEventsList()
    {
        var ops = Ok("[webhook]\nevents = [\"player.joined\", \"player.left\"]\neventsAdd = [\"map.*\"]\neventsRemove = [\"player.left\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(new[] { "player.joined", "map.*" }));
    }

    [Test]
    public void ARemovedEntry_WinsOverTheSameEntryInEventsAdd()
    {
        var ops = Ok("[webhook]\neventsAdd = [\"map.*\"]\neventsRemove = [\"map.*\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(Defaults));
    }

    [Test]
    public void WithNeitherKey_TheListIsTheSameObjectAsBefore()
    {
        Assert.That(Ok("[webhook]\nurl = \"\"\n").WebhookEvents, Is.SameAs(OpsSettings.DefaultWebhookEvents));
        Assert.That(Ok("").WebhookEvents, Is.SameAs(OpsSettings.DefaultWebhookEvents));
    }

    [TestCase("eventsAdd")]
    [TestCase("eventsRemove")]
    public void ABadPattern_IsOneProblemOnThatKey(string key)
    {
        Assert.That(OneProblem($"[webhook]\n{key} = [\"Bad Entry\"]\n"),
            Does.Contain("webhook." + key).And.Contain("value not allowed"));
    }

    [TestCase("eventsAdd")]
    [TestCase("eventsRemove")]
    public void ANonStringEntry_IsAWrongTypeProblem(string key)
    {
        Assert.That(OneProblem($"[webhook]\n{key} = [1]\n"), Does.Contain("webhook." + key).And.Contain("wrong type"));
    }

    [Test]
    public void AResultOverThirtyTwoEntries_IsATooManyEntriesProblemOnEventsAdd()
    {
        var add = string.Join(", ", Enumerable.Range(1, 20).Select(i => $"\"x.k{i}\""));

        Assert.That(OneProblem($"[webhook]\neventsAdd = [{add}]\n"),
            Does.Contain("webhook.eventsAdd").And.Contain("too many entries"));
    }

    [Test]
    public void AnOldFile_WithOnlyEvents_ReadsAsBefore()
    {
        var ops = Ok("[webhook]\nevents = [\"server.*\", \"map.*\"]\n");

        Assert.That(ops.WebhookEvents, Is.EqualTo(new[] { "server.*", "map.*" }));
    }
}
