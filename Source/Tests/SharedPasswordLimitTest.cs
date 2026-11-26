using Multiplayer.Common;
using static Tests.LimitFixtures;

namespace Tests;

/// Final sweep L-12 and L-13: the limits on the logins themselves.
[TestFixture]
[NonParallelizable]
public class SharedPasswordLimitTest
{
    private const string Pw = "shared-pw-5708";
    private List<string> lines = new();

    [SetUp]
    public void SetUp()
    {
        lines = new List<string>();
        ServerLog.info = lines.Add;
        ServerLog.error = lines.Add;
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    private static bool LoggedIn(ServerPlayer p) =>
        p.conn.username != null && p.conn.State == ConnectionStateEnum.ServerJoining;

    [Test]
    public void GuessesUnderAFriendsName_DoNotKeepThatFriendOut()
    {
        // Behind the tunnel the guesser and the friend share the address, so only the password tells them apart.
        var server = Started(password: Pw);
        for (var i = 0; i < 6; i++)
            Login(server, "alice", "guess" + i);
        Assert.That(lines, Has.Some.Contains("alice"));

        Seconds(server, 30);

        Assert.That(LoggedIn(Login(server, "alice", Pw)), Is.True);
    }

    [Test]
    public void GuessesUnderAKnownFriendsName_DoNotKeepThatFriendOut()
    {
        var server = Started(password: Pw);
        Login(server, "carol", Pw).Disconnect(MpDisconnectReason.ClientLeft);
        for (var i = 0; i < 10; i++)
            Login(server, "carol", "guess" + i);

        Seconds(server, 10);

        Assert.That(LoggedIn(Login(server, "carol", Pw)), Is.True);
    }

    [Test]
    public void GuessesUnderOneName_DoNotKeepTheOtherFriendsOut()
    {
        var server = Started(password: Pw);
        for (var i = 0; i < 6; i++)
            Login(server, "mallory", "guess" + i);

        Seconds(server, 5);

        Assert.That(LoggedIn(Login(server, "bob", Pw)), Is.True);
    }

    [Test]
    public void GuessingForFiveMinutes_ChecksAboutOnePasswordInTenSecondsFromOneAddress()
    {
        // The finding: one guess a second for all tunnelled players together is about 86,000 a day.
        var server = Started(password: Pw, maxPlayers: 100);
        var checkedGuesses = 0;
        for (var s = 0; s < 300; s++)
        {
            if (Conn(Login(server, "guesser" + s, "guess" + s)).CloseReason == MpDisconnectReason.BadGamePassword)
                checkedGuesses++;
            Seconds(server, 1);
        }

        // One address: its share of 12, then one every 10 seconds.
        Assert.That(checkedGuesses, Is.InRange(35, 50));
    }

    [Test]
    public void FullServerOfFriends_ReconnectsTogetherAfterARestart()
    {
        // After a restart no device is known, and every friend comes through the one tunnel address.
        var server = Started(password: Pw, maxPlayers: 100);

        for (var i = 0; i < SharedPasswordGate.SourceBurst; i++)
            Assert.That(LoggedIn(Login(server, "friend" + i, Pw)), Is.True, $"friend {i}");

        Seconds(server, SharedPasswordGate.SourceRefillSeconds);
        Assert.That(LoggedIn(Login(server, "late", Pw)), Is.True, "one more after the address's refill");
    }

    [Test]
    public void GuessingUnderManyNames_IsSlowedDown()
    {
        var server = Started(password: Pw, maxPlayers: 100);
        for (var i = 0; i < 40; i++)
            Login(server, "guesser" + i, "guess" + i);

        Assert.That(LoggedIn(Login(server, "dave", Pw)), Is.False, "a new name waits while the server is flooded");
        Assert.That(lines, Has.Some.Contains("over budget"));
    }

    [Test]
    public void FriendWhoLoggedInBefore_StillGetsInDuringAFlood()
    {
        var server = Started(password: Pw, maxPlayers: 100);
        var field = LoginField.BuildKey(DeviceKey.Create(), Pw);
        var carol = Login(server, "carol", field);
        Assert.That(LoggedIn(carol), Is.True);
        carol.Disconnect(MpDisconnectReason.ClientLeft);

        for (var i = 0; i < 40; i++)
            Login(server, "guesser" + i, "guess" + i);

        Assert.That(LoggedIn(Login(server, "carol", field)), Is.True);
    }

    [Test]
    public void FriendWithoutADeviceKey_WaitsOutTheFlood()
    {
        // A plain password carries nothing a stranger lacks, so it draws on the shared budget.
        var server = Started(password: Pw, maxPlayers: 100);
        Login(server, "carol", Pw).Disconnect(MpDisconnectReason.ClientLeft);
        for (var i = 0; i < 40; i++)
            Login(server, "guesser" + i, "guess" + i);
        Assert.That(LoggedIn(Login(server, "carol", Pw)), Is.False);

        Seconds(server, SharedPasswordGate.SourceRefillSeconds);

        Assert.That(LoggedIn(Login(server, "carol", Pw)), Is.True);
    }

    [Test]
    public void WrongGuessUnderAKnownFriendsName_LeavesThatFriendsDeviceItsReserve()
    {
        // Behind the tunnel the guesser shares the friend's address; only the friend's device key is theirs.
        var server = Started(password: Pw, maxPlayers: 100);
        var carolKey = DeviceKey.Create();
        Login(server, "carol", LoginField.BuildKey(carolKey, Pw)).Disconnect(MpDisconnectReason.ClientLeft);

        Login(server, "carol", "guess");
        for (var i = 0; i < 40; i++)
            Login(server, "guesser" + i, "guess" + i);

        Assert.That(LoggedIn(Login(server, "carol", LoginField.BuildKey(carolKey, Pw))), Is.True);
    }

    [Test]
    public void GuessesUnderAKnownName_DrawOnlyOnTheSharedBudget()
    {
        var server = Started(password: Pw, maxPlayers: 100);
        Login(server, "carol", LoginField.BuildKey(DeviceKey.Create(), Pw)).Disconnect(MpDisconnectReason.ClientLeft);
        for (var i = 0; i < 40; i++)
            Login(server, "guesser" + i, "guess" + i);

        var checkedGuesses = Enumerable.Range(0, 10)
            .Count(i => Conn(Login(server, "carol", "guess" + i)).CloseReason == MpDisconnectReason.BadGamePassword);

        Assert.That(checkedGuesses, Is.Zero);
    }

    [Test]
    public void StrangerOnAnotherAddress_CannotSpendTheTunnelFriendsBudget()
    {
        var server = Started(password: Pw, maxPlayers: 100);
        for (var i = 0; i < 100; i++)
            Login(server, "guesser" + i, "guess" + i, address: "198.51.100.9");

        Assert.That(LoggedIn(Login(server, "dave", Pw)), Is.True);
    }

    [Test]
    public void AddressWithKnownDevices_GetsAWiderShare()
    {
        // The tunnel carries every friend, so its share grows with the devices that logged in through it.
        var server = Started(password: Pw, maxPlayers: 100);
        var fields = Enumerable.Range(0, 4).Select(_ => LoginField.BuildKey(DeviceKey.Create(), Pw)).ToList();
        foreach (var field in fields)
            Assert.That(LoggedIn(Login(server, "friend" + fields.IndexOf(field), field)), Is.True);
        Seconds(server, 600);

        var plain = Enumerable.Range(0, 30).Count(i => LoggedIn(Login(server, "new" + i, Pw)));

        Assert.That(plain, Is.EqualTo(SharedPasswordGate.SourceBurst + 4 * SharedPasswordGate.SourceExtraPerKnownDevice));
    }

    [Test]
    public void SetForms_AreNoGuesses()
    {
        // A set form can never be the server password, so its refusal tells nothing and spends no budget.
        var server = Started(password: Pw, maxPlayers: 100);
        for (var i = 0; i < 20; i++)
            Login(server, "carol" + i, LoginField.BuildSet("wrong", "a brand new phrase", null));

        Assert.That(LoggedIn(Login(server, "zed", Pw)), Is.True);
    }

    [Test]
    public void OneSource_CannotDrainTheLoginBudget()
    {
        var limiter = new LoginLimiter();
        for (var i = 0; i < 10; i++)
            limiter.TryTakeDerivation(source: "203.0.113.9");

        Assert.That(limiter.TryTakeDerivation(source: "198.51.100.4"), Is.True);
    }
}
