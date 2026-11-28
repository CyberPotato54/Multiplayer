using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

/// <summary>
/// The joining state's login record (P10, Review Focus 2). The game's ClientJoiningState cannot be built without the
/// game, so its three join handlers ask ClientLoginSteps.MayGoOn and these tests pin what that answers.
/// </summary>
[TestFixture]
public class ClientLoginStepsTest
{
    private const int Count = 50000;

    private static byte[] Filled(int length, byte start) =>
        Enumerable.Range(0, length).Select(i => (byte)(start + i)).ToArray();

    // Made-up salts and salted passwords, so no test derives.
    private static readonly SavedKey AccountKey = new(Count, Filled(16, 1), Filled(32, 50));
    private static readonly SavedKey ServerKey = new(Count, Filled(16, 100), Filled(32, 150));
    private static readonly ScramVerifier AccountV = ScramVerifier.FromSaltedPassword(Count, AccountKey.Salt, AccountKey.SaltedPassword);
    private static readonly ScramVerifier ServerV = ScramVerifier.FromSaltedPassword(Count, ServerKey.Salt, ServerKey.SaltedPassword);

    private static ClientLoginExchange Exchange(string name = "alice") =>
        new(name, LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Saved: AccountKey), newIterations: Count);

    private static LoginRound RoundFor(ClientLoginExchange exchange) =>
        LoginRound.Begin(exchange.Start.username, exchange.Start.intent, exchange.Start.clientNonce, AccountV, ServerV,
            newIterations: Count);

    /// <summary>Runs the steps up to a sent proof and gives the round the server would sign.</summary>
    private static (LoginRound Round, ClientLoginProofPacket Proof) ProofSent(ClientLoginSteps steps,
        ClientLoginExchange exchange)
    {
        Assert.That(steps.Begin(exchange), Is.Not.Null);
        var round = RoundFor(exchange);
        var taken = steps.TakeChallenge();
        Assert.That(taken, Is.SameAs(exchange));
        var proof = ClientLoginSteps.Answer(taken!, round.Challenge);
        Assert.That(proof, Is.Not.Null);
        Assert.That(steps.OnAnswered(exchange), Is.True);
        return (round, proof!.Value);
    }

    [Test]
    public void NoPasswordServer_GoesOnWithoutAnExchange()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: false);
        Assert.That(steps.MayGoOn, Is.True);
        Assert.That(steps.TakeKeyToSave(), Is.Null);
    }

    [Test]
    public void APasswordServer_DoesNotGoOn_UntilAProvedResult()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        Assert.That(steps.MayGoOn, Is.False, "before any start: the window is still open");

        var exchange = Exchange();
        var start = steps.Begin(exchange);
        Assert.That(start, Is.EqualTo(exchange.Start));
        Assert.That(steps.MayGoOn, Is.False, "after the start");

        var round = RoundFor(exchange);
        var taken = steps.TakeChallenge()!;
        Assert.That(steps.MayGoOn, Is.False, "while the proof is computed");
        var proof = ClientLoginSteps.Answer(taken, round.Challenge)!.Value;
        steps.OnAnswered(exchange);
        Assert.That(steps.MayGoOn, Is.False, "after the proof");

        Assert.That(steps.OnResult(new ServerLoginResultPacket(round.Signature(AccountV, proof))), Is.True);
        Assert.That(steps.MayGoOn, Is.True);
    }

    [Test]
    public void AServerThatSkipsTheResult_DoesNotGoOn_AndNoKeyIsSaved()
    {
        // Review Focus 2: Server_UsernameOk, Server_InitDataRequest or Server_PlannedModList straight after the proof.
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        ProofSent(steps, Exchange());

        Assert.That(steps.MayGoOn, Is.False);
        Assert.That(steps.TakeKeyToSave(), Is.Null);
        Assert.That(steps.MayGoOn, Is.False, "taking the key does not prove anything");
    }

    [Test]
    public void AWrongSignature_IsRefused_AndTheJoinDoesNotGoOn()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        var (round, proof) = ProofSent(steps, Exchange());

        Assert.That(steps.OnResult(new ServerLoginResultPacket(Filled(32, 9))), Is.False);
        Assert.That(steps.OnResult(new ServerLoginResultPacket(round.Signature(ServerV, proof))), Is.False,
            "a signature of the other set");
        Assert.That(steps.MayGoOn, Is.False);
        Assert.That(steps.TakeKeyToSave(), Is.Null);
    }

    [Test]
    public void AResultBeforeTheProof_IsRefused()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        Assert.That(steps.OnResult(new ServerLoginResultPacket(Filled(32, 9))), Is.False, "no exchange");

        var exchange = Exchange();
        steps.Begin(exchange);
        Assert.That(steps.OnResult(new ServerLoginResultPacket(Filled(32, 9))), Is.False, "before the challenge");

        var round = RoundFor(exchange);
        var taken = steps.TakeChallenge()!;
        var proof = ClientLoginSteps.Answer(taken, round.Challenge)!.Value;
        // The worker computed the proof. The main thread has not sent it yet.
        Assert.That(steps.OnResult(new ServerLoginResultPacket(round.Signature(AccountV, proof))), Is.False,
            "while the proof is on the worker");
        Assert.That(steps.MayGoOn, Is.False);
    }

    [Test]
    public void AProvedLogin_GivesTheKeyOnce_AndDropsTheExchange()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        var exchange = Exchange();
        var (round, proof) = ProofSent(steps, exchange);
        Assert.That(steps.OnResult(new ServerLoginResultPacket(round.Signature(AccountV, proof))), Is.True);

        var key = steps.TakeKeyToSave();
        Assert.That(key, Is.Not.Null);
        Assert.That(key!.Format(), Is.EqualTo(AccountKey.Format()));
        Assert.That(steps.Exchange, Is.Null, "the exchange and its secrets are dropped");
        Assert.That(steps.TakeKeyToSave(), Is.Null, "a second acceptance saves nothing");
        Assert.That(steps.MayGoOn, Is.True, "the later join packets still go on");
    }

    [Test]
    public void OneLoginPerConnection()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        var first = Exchange();
        Assert.That(steps.Begin(first), Is.Not.Null);
        Assert.That(steps.Begin(Exchange()), Is.Null, "a second start is not sent");
        Assert.That(steps.Exchange, Is.SameAs(first));

        Assert.That(steps.TakeChallenge(), Is.SameAs(first));
        Assert.That(steps.TakeChallenge(), Is.Null, "a second challenge gets no exchange");
    }

    [Test]
    public void AChallengeWithoutAStart_GetsNoExchange()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        Assert.That(steps.TakeChallenge(), Is.Null);
    }

    [Test]
    public void AStaleAnswer_IsDropped()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        var exchange = Exchange();
        steps.Begin(exchange);
        steps.TakeChallenge();

        Assert.That(steps.OnAnswered(Exchange()), Is.False, "another exchange");
        steps.Abandon();
        Assert.That(steps.OnAnswered(exchange), Is.False, "the leave dropped the exchange");
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void ASecondProtocolOk_IsRefused_AndDoesNotReopenTheLogin(bool first, bool second)
    {
        var steps = new ClientLoginSteps();
        Assert.That(steps.OnProtocolOk(first), Is.True);
        var exchange = Exchange();
        if (first) steps.Begin(exchange);
        var before = steps.MayGoOn;

        Assert.That(steps.OnProtocolOk(second), Is.False);
        Assert.That(steps.MayGoOn, Is.EqualTo(before), "a refused ProtocolOk changes nothing");
        if (first)
        {
            Assert.That(steps.Begin(Exchange()), Is.Null, "no second start");
            Assert.That(steps.Exchange, Is.SameAs(exchange));
        }
    }

    [Test]
    public void Abandon_KeepsTheLoginClosed()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        var exchange = Exchange();
        var (round, proof) = ProofSent(steps, exchange);
        Assert.That(steps.OnResult(new ServerLoginResultPacket(round.Signature(AccountV, proof))), Is.True);
        Assert.That(steps.MayGoOn, Is.True);

        steps.Abandon();
        Assert.That(steps.Abandoned, Is.True);
        Assert.That(steps.MayGoOn, Is.False, "a proved login that was left stops the join");
        Assert.That(steps.Exchange, Is.Null);
        Assert.That(steps.TakeKeyToSave(), Is.Null);
        Assert.That(steps.Begin(Exchange()), Is.Null);
        Assert.That(steps.TakeChallenge(), Is.Null);
        Assert.That(steps.OnResult(new ServerLoginResultPacket(round.Signature(AccountV, proof))), Is.False);
        Assert.That(steps.OnProtocolOk(hasPassword: false), Is.False);
        Assert.That(steps.MayGoOn, Is.False);

        var fresh = new ClientLoginSteps();
        fresh.OnProtocolOk(hasPassword: false);
        Assert.That(fresh.MayGoOn, Is.True);
        fresh.Abandon();
        Assert.That(fresh.MayGoOn, Is.False, "also on a server without a password");
    }

    // ---- The one place the joining state's packets pass: Filter ----

    private static readonly Packets[] Before =
    [
        Packets.Server_Disconnect, Packets.Server_ProtocolOk, Packets.Server_Bootstrap, Packets.Server_LoginChallenge,
        Packets.Server_LoginResult
    ];

    [Test]
    public void TheAllowList_IsTheFivePacketsThatComeBeforeTheProof()
    {
        var allowed = Enum.GetValues<Packets>().Where(p => p != Packets.Count && ClientLoginSteps.ArrivesBeforeProof(p));
        Assert.That(allowed, Is.EquivalentTo(Before));
    }

    private sealed class Recorder
    {
        public int Ran, Left;
        public PacketHandlerInfo Handler(bool fragment = false) =>
            new((_, data) => { Ran++; data.Seek(data.Length); }, fragment,
                fragment ? (_, _) => { Ran++; return null; } : null);
    }

    [Test]
    public void Filter_BeforeTheProof_TurnsEveryOtherPacketIntoALeave()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        steps.Begin(Exchange());

        foreach (var id in Enum.GetValues<Packets>().Where(p => p != Packets.Count))
        {
            var recorder = new Recorder();
            var original = recorder.Handler();
            var filtered = steps.Filter(id, original, () => recorder.Left++);
            if (Before.Contains(id))
            {
                Assert.That(filtered, Is.SameAs(original), id.ToString());
                continue;
            }

            Assert.That(filtered, Is.Not.SameAs(original), id.ToString());
            var data = new ByteReader(new byte[] { 1, 2, 3 });
            filtered!.Method(new object(), data);
            Assert.That((recorder.Ran, recorder.Left), Is.EqualTo((0, 1)), id.ToString());
            Assert.That(data.Left, Is.EqualTo(0), "the packet counts as read");
        }

        Assert.That(steps.Filter(Packets.Server_JoinData, null, () => { }), Is.Null, "no handler stays no handler");
    }

    [Test]
    public void Filter_AFragmentedPacketLeavesAtItsFirstPart()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: true);
        var recorder = new Recorder();
        var filtered = steps.Filter(Packets.Server_PlannedModList, recorder.Handler(fragment: true), () => recorder.Left++)!;
        Assert.That(filtered.Fragment, Is.True, "the connection still takes the parts");
        filtered.FragmentHandler!.Invoke(new object(), new object?[] { null });
        Assert.That((recorder.Ran, recorder.Left), Is.EqualTo((0, 1)));
    }

    [Test]
    public void Filter_AfterTheProof_OrWithoutAPassword_KeepsEveryHandler()
    {
        var proved = new ClientLoginSteps();
        proved.OnProtocolOk(hasPassword: true);
        var exchange = Exchange();
        var (round, proof) = ProofSent(proved, exchange);
        proved.OnResult(new ServerLoginResultPacket(round.Signature(AccountV, proof)));

        var bare = new ClientLoginSteps();
        bare.OnProtocolOk(hasPassword: false);

        foreach (var steps in new[] { proved, bare })
        {
            var original = new Recorder().Handler();
            Assert.That(steps.Filter(Packets.Server_JoinData, original, () => { }), Is.SameAs(original));
            Assert.That(steps.Filter(Packets.Server_UsernameOk, original, () => { }), Is.SameAs(original));
        }
    }

    [Test]
    public void BeforeAnyProtocolOk_TheJoinDoesNotGoOn_AndTheFilterLeaves()
    {
        // Fail closed: a server that sends a join packet before Server_ProtocolOk makes the game leave.
        var steps = new ClientLoginSteps();
        Assert.That(steps.MayGoOn, Is.False);

        foreach (var id in new[] { Packets.Server_JoinData, Packets.Server_UsernameOk, Packets.Server_InitDataRequest,
                     Packets.Server_PlannedModList })
        {
            var recorder = new Recorder();
            var original = recorder.Handler();
            var filtered = steps.Filter(id, original, () => recorder.Left++);
            Assert.That(filtered, Is.Not.SameAs(original), id.ToString());
            filtered!.Method(new object(), new ByteReader(new byte[] { 1 }));
            Assert.That((recorder.Ran, recorder.Left), Is.EqualTo((0, 1)), id.ToString());
        }

        foreach (var id in Before)
        {
            var original = new Recorder().Handler();
            Assert.That(steps.Filter(id, original, () => { }), Is.SameAs(original), id.ToString());
        }

        // An honest server without a password: once its Server_ProtocolOk ran, the join packets pass.
        Assert.That(steps.OnProtocolOk(hasPassword: false), Is.True);
        Assert.That(steps.MayGoOn, Is.True);
        var join = new Recorder().Handler();
        Assert.That(steps.Filter(Packets.Server_JoinData, join, () => { }), Is.SameAs(join));
        Assert.That(steps.Filter(Packets.Server_UsernameOk, join, () => { }), Is.SameAs(join));
    }

    [Test]
    public void Filter_AfterAbandon_TurnsTheJoinPacketsIntoALeaveAgain()
    {
        var steps = new ClientLoginSteps();
        steps.OnProtocolOk(hasPassword: false);
        steps.Abandon();
        var original = new Recorder().Handler();
        Assert.That(steps.Filter(Packets.Server_JoinData, original, () => { }), Is.Not.SameAs(original));
    }

    [Test]
    public void Answer_MapsAnExceptionToNull()
    {
        // A name over 255 UTF-8 bytes makes the AuthMessage throw.
        var exchange = Exchange(new string('a', 300));
        var round = RoundFor(Exchange());
        Assert.Catch(() => exchange.Answer(round.Challenge));

        var again = Exchange(new string('a', 300));
        Assert.That(ClientLoginSteps.Answer(again, round.Challenge), Is.Null);
    }

    [Test]
    public void Answer_RefusesABadChallenge()
    {
        var exchange = Exchange();
        var bad = RoundFor(exchange).Challenge with { serverNonce = Filled(23, 1) };
        Assert.That(ClientLoginSteps.Answer(exchange, bad), Is.Null);
    }

    [Test]
    public void NewExchange_MapsAConstructorThrowToNull()
    {
        Assert.That(ClientLoginSteps.NewExchange("alice", LoginIntent.SetPassword, LoginMode.Accounts,
            new LoginSecrets(NewPassword: "made-up new phrase")), Is.Null, "a set-up without the server password");
        Assert.That(ClientLoginSteps.NewExchange("alice", LoginIntent.ChangePassword, LoginMode.Accounts,
            new LoginSecrets(NewPassword: "made-up new phrase")), Is.Null, "a change without the current password");
        Assert.That(ClientLoginSteps.NewExchange("alice", LoginIntent.Login, LoginMode.Accounts,
            new LoginSecrets(Password: "made-up phrase")), Is.Not.Null);
    }
}
