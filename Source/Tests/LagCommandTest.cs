using Multiplayer.Common;
using Multiplayer.Common.ChatCommands;

namespace Tests;

[TestFixture]
public class LagCommandTest
{
    private List<string> info = null!;
    private MultiplayerServer server = null!;
    private LagPolicy policy = null!;
    private PrivateRecordingChatSource console = null!;
    private ServerPlayer alice = null!;
    private ServerPlayer anna = null!;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        ServerLog.error = info.Add;
        server = TestServers.Standalone();
        policy = LagFixtures.Attach(server);
        console = new PrivateRecordingChatSource();
        alice = AccountTestPlayers.AddPlaying(server, "alice");
        anna = AccountTestPlayers.AddPlaying(server, "anna", admin: true);
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private void Run(IChatSource source, string line) => server.HandleChatCommand(source, line);

    [Test]
    public void Lag_PrintsLimitsAndOneLinePerPlayer()
    {
        var carol = AccountTestPlayers.AddPlaying(server, "carol");
        carol.status = PlayerStatus.Simulating;
        policy.Skip(alice, "the wait rule", false);
        policy.Skip(anna, "anna", true);
        policy.EverySecond();

        Run(console, "lag");
        Assert.That(console.Messages[0],
            Is.EqualTo("Lag: pause at 90 ticks, wait 0 s, slowdown up to 200%, frame time up to 400%."));
        Assert.That(console.Messages, Does.Contain("alice: 0 ticks behind, 0.0 ms frames, skipped for 1 s"));
        Assert.That(console.Messages, Does.Contain("anna: 0 ticks behind, 0.0 ms frames, skipped by anna"));
        Assert.That(console.Messages, Does.Contain("carol: 0 ticks behind, 0.0 ms frames, loading"));

        policy.WaitFor(alice, "x");
        console.Messages.Clear();
        Run(console, "lag");
        Assert.That(console.Messages, Does.Contain("alice: 0 ticks behind, 0.0 ms frames, waited for"));
    }

    [Test]
    public void LagSkip_FromAnAdmin_SkipsAndNamesTheAdmin()
    {
        var reply = AccountTestPlayers.Conn(anna);
        Run(anna, "lag skip alice");
        Assert.That(reply.ChatMessages, Does.Contain(LagTexts.R6("alice")));
        Assert.That(info.Any(l => l.StartsWith("Lag: no longer waiting for alice") && l.EndsWith("(anna).")), Is.True);
        Assert.That(policy.StateOf(alice).Kind, Is.EqualTo(LagStateKind.SkippedByAdmin));

        Run(anna, "lag wait alice");
        Assert.That(reply.ChatMessages, Does.Contain(LagTexts.R7("alice")));
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void LagSkip_FromTheConsole_NamesTheConsole()
    {
        Run(console, "lag skip alice");
        Assert.That(info.Any(l => l.StartsWith("Lag: no longer waiting for alice") && l.EndsWith("(console).")),
            Is.True);
    }

    [Test]
    public void LagSkip_FromAPlayer_IsRefused()
    {
        var bob = AccountTestPlayers.AddPlaying(server, "bob");
        Run(bob, "lag skip alice");
        Assert.That(AccountTestPlayers.Conn(bob).ChatMessages, Does.Contain("No permission"));
        Assert.That(policy.IsWaitedFor(alice), Is.True);
    }

    [Test]
    public void LagWait_ALoadingPlayer_GetsR8_MarkedFailed()
    {
        alice.status = PlayerStatus.Simulating;
        Run(console, "lag wait alice");
        Assert.That(console.Failures, Is.EqualTo(new[] { LagTexts.R8("alice") }));
    }

    [Test]
    public void BadSyntax_GivesTheUsageLine()
    {
        Run(console, "lag skip");
        Run(console, "lag fly x");
        Assert.That(console.Failures, Is.EqualTo(new[] { LagTexts.Usage, LagTexts.Usage }));
    }

    [Test]
    public void NoPolicy_GetsNotLoaded()
    {
        server.lagPolicy = null;
        Run(console, "lag");
        Assert.That(console.Failures, Is.EqualTo(new[] { LagTexts.NotLoaded }));
    }

    [Test]
    public void Hosted_CanUseIsFalse()
    {
        var hosted = TestServers.Hosted("h");
        var host = TestServers.AddPlayingPlayer(hosted, "h");
        Assert.That(hosted.chatCmdManager.TryGetCommandInfo("lag", out var found), Is.True);
        Assert.That(found.CanUse(host), Is.False);
        Assert.That(found.CanUse(new PrivateRecordingChatSource()), Is.False);
    }

    [Test]
    public void LagSkip_WithALoginInProgress_MatchesWithoutThrowing()
    {
        TestServers.AddUnauthenticated(server);
        Assert.DoesNotThrow(() => Run(console, "lag skip ali"));
        Assert.That(policy.IsWaitedFor(alice), Is.False);

        Run(console, "lag skip zed");
        Assert.That(console.Failures, Does.Contain("Couldn't find the player."));
    }

    [Test]
    public void PlayerLookup_ExactNameWinsOverASubstring()
    {
        var bob = AccountTestPlayers.AddPlaying(server, "bob");
        var bobby = AccountTestPlayers.AddPlaying(server, "bobby");
        Assert.That(PlayerLookup.Find(server, "bob", out _), Is.SameAs(bob));
        Assert.That(PlayerLookup.Find(server, "BOBB", out _), Is.SameAs(bobby));
        Assert.That(PlayerLookup.Find(server, "bo", out var error), Is.Null);
        Assert.That(error, Does.StartWith("Player name 'bo' is ambiguous"));
    }
}
