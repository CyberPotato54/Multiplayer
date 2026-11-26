using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ServerEventsTest
{
    private static readonly DateTime Fixed = new(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc);

    private MultiplayerServer server = null!;
    private List<string> errors = null!;

    [SetUp]
    public void SetUp()
    {
        errors = [];
        ServerLog.info = _ => { };
        ServerLog.error = errors.Add;
        server = TestServers.Standalone();
        server.UtcNow = () => Fixed;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static void ThrowingSubscriber(ServerEvent e) => throw new InvalidOperationException("secret-token");

    private static void ThrowingHandler() => throw new InvalidOperationException("secret-token");

    [Test]
    public void Raise_StampsTheEvent()
    {
        var recorder = new EventRecorder(server);
        var attachment = new object();
        server.gameTimer = 77;

        server.events.Raise("a.b", "Text.", "alice", new Dictionary<string, string> { ["k"] = "v" }, attachment);

        var e = recorder.Events.Single();
        Assert.That(e.Kind, Is.EqualTo("a.b"));
        Assert.That(e.Text, Is.EqualTo("Text."));
        Assert.That(e.Player, Is.EqualTo("alice"));
        Assert.That(e.Data["k"], Is.EqualTo("v"));
        Assert.That(e.Attachment, Is.SameAs(attachment));
        Assert.That(e.Utc, Is.EqualTo(Fixed));
        Assert.That(e.Tick, Is.EqualTo(77));
    }

    [Test]
    public void Raise_Defaults()
    {
        var recorder = new EventRecorder(server);

        server.events.Raise("a.b", "T.");

        var e = recorder.Events.Single();
        Assert.That(e.Player, Is.Null);
        Assert.That(e.Attachment, Is.Null);
        Assert.That(e.Data, Is.Not.Null);
        Assert.That(e.Data, Is.Empty);
    }

    [Test]
    public void Raise_WithNoSubscriber_IsFine()
    {
        Assert.DoesNotThrow(() => server.events.Raise("a.b", "T."));
    }

    [Test]
    public void Raise_CallsSubscribersInTheOrderTheyWereAdded()
    {
        var order = new List<string>();
        server.events.Raised += _ => order.Add("1");
        server.events.Raised += _ => order.Add("2");

        server.events.Raise("a.b", "T.");

        Assert.That(order, Is.EqualTo(new[] { "1", "2" }));
    }

    [Test]
    public void Raise_OneSubscriberThrowing_DoesNotSkipTheNextAndLogsNoMessage()
    {
        var ran = false;
        server.events.Raised += ThrowingSubscriber;
        server.events.Raised += _ => ran = true;

        server.events.Raise("a.b", "T.");

        Assert.That(ran, Is.True);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("System.InvalidOperationException").And.Contain("ThrowingSubscriber"));
        Assert.That(errors[0], Does.Not.Contain("secret-token"));
    }

    [Test]
    public void EventRecorder_KeepsEveryEventInOrder()
    {
        var recorder = new EventRecorder(server);

        server.events.Raise("one", "1.");
        server.events.Raise("two", "2.");
        server.events.Raise("three", "3.");

        Assert.That(recorder.Kinds, Is.EqualTo(new[] { "one", "two", "three" }));
    }

    [Test]
    public void RaiseEverySecond_CallsEachHandler_InOrder()
    {
        var order = new List<string>();
        server.EverySecond += () => order.Add("1");
        server.EverySecond += () => order.Add("2");

        server.RaiseEverySecond();

        Assert.That(order, Is.EqualTo(new[] { "1", "2" }));
    }

    [Test]
    public void RaiseEverySecond_OneHandlerThrowing_DoesNotSkipTheNext()
    {
        var ran = false;
        server.EverySecond += ThrowingHandler;
        server.EverySecond += () => ran = true;

        server.RaiseEverySecond();

        Assert.That(ran, Is.True);
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(errors[0], Does.Contain("System.InvalidOperationException").And.Contain("ThrowingHandler"));
        Assert.That(errors[0], Does.Not.Contain("secret-token"));
    }

    [Test]
    public void RaiseEverySecond_WithNoHandler_IsFine()
    {
        Assert.DoesNotThrow(() => server.RaiseEverySecond());
    }

    [Test]
    public void TickNet_RaisesEverySecondOncePerThirtyNetTicks()
    {
        var count = 0;
        server.EverySecond += () => count++;

        for (var i = 0; i < 29; i++) server.TickNet();
        Assert.That(count, Is.EqualTo(0));

        server.TickNet();
        Assert.That(count, Is.EqualTo(1));

        for (var i = 0; i < 30; i++) server.TickNet();
        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public void UtcNow_DefaultsToTheClock_AndIsSettable()
    {
        var fresh = new MultiplayerServer(new ServerSettings());

        Assert.That(fresh.UtcNow(), Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromSeconds(5)));
        Assert.That(fresh.UtcNow().Kind, Is.EqualTo(DateTimeKind.Utc));

        fresh.UtcNow = () => Fixed;
        Assert.That(fresh.UtcNow(), Is.EqualTo(Fixed));
    }

    [Test]
    public void Hosted_ServerHasTheSeamsAndRunsThem()
    {
        var logged = new List<string>();
        ServerLog.info = logged.Add;
        var hosted = TestServers.Hosted("host");

        Assert.That(hosted.events, Is.Not.Null);
        hosted.RaiseEverySecond();
        hosted.events.Raise("a.b", "T.");

        Assert.That(logged, Is.Empty);
        Assert.That(errors, Is.Empty);
    }
}
