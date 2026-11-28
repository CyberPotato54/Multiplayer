using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class LoginExchangeTest
{
    private const int Count = 50000;
    private const string Name = "alice";
    private const string Own = "made-up own phrase one";
    private const string ServerPw = "made-up server phrase two";
    private const string NewPw = "made-up new phrase three";
    private const string Device = "madeUpDeviceKey0000001";

    private static byte[] Filled(int length, byte start) =>
        Enumerable.Range(0, length).Select(i => (byte)(start + i)).ToArray();

    private static readonly byte[] AccountSalt = Filled(16, 1);
    private static readonly byte[] ServerSalt = Filled(16, 100);
    private static readonly byte[] OwnSp = Scram.SaltedPassword(Own, AccountSalt, Count);
    private static readonly byte[] ServerSp = Scram.SaltedPassword(ServerPw, ServerSalt, Count);
    private static readonly ScramVerifier AccountV = ScramVerifier.FromSaltedPassword(Count, AccountSalt, OwnSp);
    private static readonly ScramVerifier ServerV = ScramVerifier.FromSaltedPassword(Count, ServerSalt, ServerSp);

    private sealed class CountingHasher : ICredentialHasher
    {
        public int Derivations;

        public string Create(string password) => throw new NotSupportedException();
        public bool Verify(string password, string hash) => throw new NotSupportedException();
        public void Spend(int iterations) => throw new NotSupportedException();

        public byte[] SaltedPassword(string password, byte[] salt, int iterations)
        {
            Derivations++;
            return Pbkdf2Hasher.Instance.SaltedPassword(password, salt, iterations);
        }
    }

    private CountingHasher hasher = null!;

    [SetUp]
    public void SetUp() => hasher = new CountingHasher();

    private ClientLoginExchange Exchange(LoginIntent intent, LoginMode mode, LoginSecrets secrets,
        int protocol = MpVersion.Protocol) =>
        new(Name, intent, mode, secrets, hasher, protocol, newIterations: Count);

    private static (ClientLoginProofPacket? Proof, LoginRound Round) Run(ClientLoginExchange ex, ScramVerifier? account,
        ScramVerifier? server)
    {
        var round = LoginRound.Begin(ex.Start.username, ex.Start.intent, ex.Start.clientNonce, account, server,
            newIterations: Count);
        return (ex.Answer(round.Challenge), round);
    }

    private static bool AccountOk(LoginRound round, ClientLoginProofPacket proof) => round.CheckAccountProof(proof, out _);
    private static bool ServerOk(LoginRound round, ClientLoginProofPacket proof) => round.CheckServerProof(proof, out _);

    [Test]
    public void Login_Accounts_OwnPassword()
    {
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own)),
            AccountV, ServerV);

        Assert.That(proof, Is.Not.Null);
        Assert.That(AccountOk(round, proof!.Value), Is.True);
        Assert.That(ServerOk(round, proof.Value), Is.False);
        Assert.That(hasher.Derivations, Is.EqualTo(2), "typed, with a server set present");
    }

    [Test]
    public void Login_Accounts_OwnPassword_WithoutAServerSet_DerivesOnce()
    {
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own)),
            AccountV, null);

        Assert.That(AccountOk(round, proof!.Value), Is.True);
        Assert.That(proof.Value.serverProof, Is.Empty);
        Assert.That(hasher.Derivations, Is.EqualTo(1));
    }

    [Test]
    public void Login_Accounts_ServerPassword()
    {
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: ServerPw)),
            AccountV, ServerV);

        Assert.That(AccountOk(round, proof!.Value), Is.False);
        Assert.That(ServerOk(round, proof.Value), Is.True);
    }

    [Test]
    public void Login_SavedKey_SendsTheAccountProofOnly()
    {
        var saved = new SavedKey(Count, AccountSalt, OwnSp);
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Saved: saved)),
            AccountV, ServerV);

        Assert.That(hasher.Derivations, Is.EqualTo(0));
        Assert.That(AccountOk(round, proof!.Value), Is.True);
        Assert.That(proof.Value.serverProof, Is.Empty);
    }

    [Test]
    public void Login_SavedKeyOfTheServerSet_SendsTheServerProof()
    {
        var saved = new SavedKey(Count, ServerSalt, ServerSp);
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Saved: saved)),
            AccountV, ServerV);

        Assert.That(hasher.Derivations, Is.EqualTo(0));
        Assert.That(proof!.Value.accountProof, Is.Empty);
        Assert.That(ServerOk(round, proof.Value), Is.True);
    }

    [Test]
    public void Login_SavedKeyThatFitsNoSet_SendsNoProof()
    {
        var saved = new SavedKey(Count, Filled(16, 200), OwnSp);
        var (proof, _) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Saved: saved)),
            AccountV, ServerV);

        Assert.That(proof, Is.Not.Null);
        Assert.That(proof!.Value.accountProof, Is.Empty);
        Assert.That(proof.Value.serverProof, Is.Empty);
        Assert.That(hasher.Derivations, Is.EqualTo(0));
    }

    [Test]
    public void Login_Shared_SendsTheServerProofOnly()
    {
        var (proof, round) = Run(
            Exchange(LoginIntent.Login, LoginMode.SharedPassword, new LoginSecrets(Password: ServerPw)), null, ServerV);

        Assert.That(ServerOk(round, proof!.Value), Is.True);
        Assert.That(proof.Value.accountProof, Is.Empty);
        Assert.That(hasher.Derivations, Is.EqualTo(1));
    }

    [Test]
    public void Login_Hosted_HasNoDeviceSeal()
    {
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Unspecified,
            new LoginSecrets(Password: ServerPw, DeviceKey: Device)), null, ServerV);

        Assert.That(ServerOk(round, proof!.Value), Is.True);
        Assert.That(proof.Value.sealedDevice, Is.Empty);
    }

    [Test]
    public void Login_WithoutADeviceKey_HasNoDeviceSeal()
    {
        var (proof, _) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own)),
            AccountV, ServerV);

        Assert.That(proof!.Value.sealedDevice, Is.Empty);
        Assert.That(proof.Value.newVerifier, Is.Empty);
        Assert.That(proof.Value.newServerProof, Is.Empty);
    }

    [Test]
    public void SetPassword_ProvesTheServerPassword_AndCarriesTheNewVerifier()
    {
        var (proof, round) = Run(Exchange(LoginIntent.SetPassword, LoginMode.Accounts,
            new LoginSecrets(ServerPassword: ServerPw, NewPassword: NewPw)), AccountV, ServerV);

        Assert.That(round.CheckServerProof(proof!.Value, out var serverKey), Is.True);
        Assert.That(AccountOk(round, proof.Value), Is.False);
        Assert.That(round.NewVerifierSealed, Is.True);
        Assert.That(proof.Value.newVerifier, Has.Length.EqualTo(Scram.SealedVerifierBytes));
        var verifier = round.OpenNewVerifier(proof.Value, serverKey);
        Assert.That(verifier, Is.Not.Null);
        Assert.That(verifier!.Iterations, Is.EqualTo(Count));
        Assert.That(verifier.Matches(Scram.SaltedPassword(NewPw, verifier.Salt, Count)), Is.True);
        Assert.That(verifier.Matches(Scram.SaltedPassword(ServerPw, verifier.Salt, Count)), Is.False);
        Assert.That(hasher.Derivations, Is.EqualTo(2));
    }

    [Test]
    public void ChangePassword_NewServerProof_VerifiesOnlyForTheServerPassword()
    {
        var (proof, round) = Run(Exchange(LoginIntent.ChangePassword, LoginMode.Accounts,
            new LoginSecrets(Password: Own, NewPassword: NewPw)), AccountV, ServerV);

        Assert.That(round.CheckAccountProof(proof!.Value, out var accountKey), Is.True);
        Assert.That(round.CheckNewServerProof(proof.Value), Is.False);
        Assert.That(proof.Value.newVerifier, Has.Length.EqualTo(Scram.SealedVerifierBytes));
        var verifier = round.OpenNewVerifier(proof.Value, accountKey);
        Assert.That(verifier!.Matches(Scram.SaltedPassword(NewPw, verifier.Salt, Count)), Is.True);
        Assert.That(hasher.Derivations, Is.EqualTo(3));

        var (toServer, round2) = Run(Exchange(LoginIntent.ChangePassword, LoginMode.Accounts,
            new LoginSecrets(Password: Own, NewPassword: ServerPw)), AccountV, ServerV);

        Assert.That(AccountOk(round2, toServer!.Value), Is.True);
        Assert.That(round2.CheckNewServerProof(toServer.Value), Is.True);
    }

    [Test]
    public void ChangePassword_WithoutAServerSet_HasNoNewServerProof()
    {
        var (proof, round) = Run(Exchange(LoginIntent.ChangePassword, LoginMode.Accounts,
            new LoginSecrets(Password: Own, NewPassword: NewPw)), AccountV, null);

        Assert.That(AccountOk(round, proof!.Value), Is.True);
        Assert.That(proof.Value.newServerProof, Is.Empty);
        Assert.That(round.CheckNewServerProof(proof.Value), Is.False);
        Assert.That(hasher.Derivations, Is.EqualTo(2));
    }

    [Test]
    public void ChangePassword_ASavedKey_DoesNotStandInForTheCurrentPassword()
    {
        var (proof, round) = Run(Exchange(LoginIntent.ChangePassword, LoginMode.Accounts,
            new LoginSecrets(Password: "made-up wrong phrase", Saved: new SavedKey(Count, AccountSalt, OwnSp),
                NewPassword: NewPw)), AccountV, null);

        Assert.That(proof!.Value.accountProof, Has.Length.EqualTo(32));
        Assert.That(AccountOk(round, proof.Value), Is.False);
    }

    [Test]
    public void DeviceSeal_OpensForThePrimarySet()
    {
        var (proof, round) = Run(Exchange(LoginIntent.Login, LoginMode.Accounts,
            new LoginSecrets(Password: Own, DeviceKey: Device)), AccountV, ServerV);

        Assert.That(round.CheckAccountProof(proof!.Value, out var accountKey), Is.True);
        Assert.That(round.OpenDevice(proof.Value, accountKey), Is.EqualTo(DeviceKey.Hash(Device)));

        var otherKey = Scram.ClientKey(Scram.SaltedPassword(Own, ServerSalt, Count));
        Assert.That(round.OpenDevice(proof.Value, otherKey), Is.Null);

        var (shared, sharedRound) = Run(Exchange(LoginIntent.Login, LoginMode.SharedPassword,
            new LoginSecrets(Password: ServerPw, DeviceKey: Device)), null, ServerV);

        Assert.That(sharedRound.CheckServerProof(shared!.Value, out var serverKey), Is.True);
        Assert.That(sharedRound.OpenDevice(shared.Value, serverKey), Is.EqualTo(DeviceKey.Hash(Device)));
    }

    [Test]
    public void CheckResult_Login_SignedWithThePrimaryVerifier()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own));
        var (proof, round) = Run(ex, AccountV, ServerV);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(AccountV, proof!.Value))), Is.True);
        Assert.That(ex.Proved, Is.True);
        Assert.That(ex.KeyToSave!.Fits(round.Challenge.accountSet!.Value), Is.True);
        Assert.That(ex.KeyToSave.SaltedPassword, Is.EqualTo(OwnSp));
    }

    [Test]
    public void CheckResult_Shared_SignedWithTheServerVerifier()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.SharedPassword, new LoginSecrets(Password: ServerPw));
        var (proof, round) = Run(ex, null, ServerV);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(ServerV, proof!.Value))), Is.True);
        Assert.That(ex.KeyToSave!.Fits(round.Challenge.serverSet!.Value), Is.True);
    }

    [Test]
    public void CheckResult_AnotherVerifiersSignature_Fails()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own));
        var (proof, round) = Run(ex, AccountV, ServerV);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(ServerV, proof!.Value))), Is.False);
        Assert.That(ex.Proved, Is.False);
        Assert.That(ex.KeyToSave, Is.Null);
    }

    [Test]
    public void CheckResult_31Bytes_Fails()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own));
        var (proof, round) = Run(ex, AccountV, ServerV);
        var signature = round.Signature(AccountV, proof!.Value);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(signature[..31])), Is.False);
        Assert.That(ex.CheckResult(new ServerLoginResultPacket(null!)), Is.False);
        Assert.That(ex.Proved, Is.False);
        Assert.That(ex.KeyToSave, Is.Null);
    }

    [Test]
    public void CheckResult_SetPassword_KeyToSaveIsTheNewVerifiers()
    {
        var ex = Exchange(LoginIntent.SetPassword, LoginMode.Accounts,
            new LoginSecrets(ServerPassword: ServerPw, NewPassword: NewPw));
        var (proof, round) = Run(ex, AccountV, ServerV);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(AccountV, proof!.Value))), Is.False);
        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(ServerV, proof.Value))), Is.True);

        round.CheckServerProof(proof.Value, out var serverKey);
        var verifier = round.OpenNewVerifier(proof.Value, serverKey);
        Assert.That(ex.KeyToSave!.Fits(new LoginParams(verifier!.Salt, verifier.Iterations)), Is.True);
        Assert.That(verifier.Matches(ex.KeyToSave.SaltedPassword), Is.True);
    }

    [Test]
    public void CheckResult_ChangePassword_KeyToSaveIsTheNewVerifiers()
    {
        var ex = Exchange(LoginIntent.ChangePassword, LoginMode.Accounts,
            new LoginSecrets(Password: Own, NewPassword: NewPw));
        var (proof, round) = Run(ex, AccountV, ServerV);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(AccountV, proof!.Value))), Is.True);

        round.CheckAccountProof(proof.Value, out var accountKey);
        var verifier = round.OpenNewVerifier(proof.Value, accountKey);
        Assert.That(ex.KeyToSave!.Fits(new LoginParams(verifier!.Salt, verifier.Iterations)), Is.True);
        Assert.That(ex.KeyToSave.Fits(round.Challenge.accountSet!.Value), Is.False);
        Assert.That(verifier.Matches(ex.KeyToSave.SaltedPassword), Is.True);
    }

    [Test]
    public void CheckResult_BeforeAnswer_Fails()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own));

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(Filled(32, 1))), Is.False);
        Assert.That(ex.Proved, Is.False);
    }

    [Test]
    public void CheckResult_WithoutThePrimaryProof_Fails()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts,
            new LoginSecrets(Saved: new SavedKey(Count, ServerSalt, ServerSp)));
        var (proof, round) = Run(ex, AccountV, ServerV);

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(AccountV, proof!.Value))), Is.False);
        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(ServerV, proof.Value))), Is.False);
        Assert.That(ex.Proved, Is.False);
    }

    [Test]
    public void Proved_IsFalseUntilAValidResult()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own));
        Assert.That(ex.Proved, Is.False, "after construction");
        Assert.That(ex.KeyToSave, Is.Null);

        var (proof, round) = Run(ex, AccountV, ServerV);
        Assert.That(ex.Proved, Is.False, "after Answer");
        Assert.That(ex.KeyToSave, Is.Null);

        ex.CheckResult(new ServerLoginResultPacket(Filled(32, 9)));
        Assert.That(ex.Proved, Is.False, "after a wrong result");

        Assert.That(ex.CheckResult(new ServerLoginResultPacket(round.Signature(AccountV, proof!.Value))), Is.True);
        Assert.That(ex.Proved, Is.True, "after a valid result");
    }

    [Test]
    public void Answer_ASecondChallenge_IsRefused()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own));
        var (proof, round) = Run(ex, AccountV, ServerV);
        Assert.That(proof, Is.Not.Null);

        Assert.That(ex.Answer(round.Challenge), Is.Null);
        Assert.That(hasher.Derivations, Is.EqualTo(2));
    }

    [Test]
    public void AProofFromAnotherRound_Fails()
    {
        // A proof answered for round A fails in round B begun with the same verifiers and client nonce.
        var ex = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own), protocol: 5710);
        var a = LoginRound.Begin(Name, LoginIntent.Login, ex.Start.clientNonce, AccountV, ServerV, protocol: 5710);
        var proof = ex.Answer(a.Challenge)!.Value;
        Assert.That(AccountOk(a, proof), Is.True);

        var b = LoginRound.Begin(Name, LoginIntent.Login, ex.Start.clientNonce, AccountV, ServerV, protocol: 5710);
        Assert.That(AccountOk(b, proof), Is.False);

        // A Login proof fails in a SetPassword round.
        var login = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: ServerPw), protocol: 5710);
        var set = LoginRound.Begin(Name, LoginIntent.SetPassword, login.Start.clientNonce, AccountV, ServerV,
            protocol: 5710);
        Assert.That(ServerOk(set, login.Answer(set.Challenge)!.Value), Is.False);

        // An exchange on protocol 5709 fails in a 5710 round.
        var old = Exchange(LoginIntent.Login, LoginMode.Accounts, new LoginSecrets(Password: Own), protocol: 5709);
        var current = LoginRound.Begin(Name, LoginIntent.Login, old.Start.clientNonce, AccountV, ServerV,
            protocol: 5710);
        Assert.That(AccountOk(current, old.Answer(current.Challenge)!.Value), Is.False);

        // A proof whose newVerifier was swapped after Answer fails.
        var setEx = Exchange(LoginIntent.SetPassword, LoginMode.Accounts,
            new LoginSecrets(ServerPassword: ServerPw, NewPassword: NewPw), protocol: 5710);
        var setRound = LoginRound.Begin(Name, LoginIntent.SetPassword, setEx.Start.clientNonce, AccountV, ServerV,
            protocol: 5710, newIterations: Count);
        var setProof = setEx.Answer(setRound.Challenge)!.Value;
        Assert.That(setRound.CheckServerProof(setProof, out var serverKey), Is.True);

        // A well-formed seal of another verifier under the same key opens, and the proof no longer checks.
        var other = ScramVerifier.FromSaltedPassword(Count, Filled(16, 77), Filled(32, 9));
        var baseMessage = Scram.AuthMessage(5710, Name, LoginIntent.SetPassword, setEx.Start.clientNonce,
            setRound.Challenge, []);
        var swapped = setProof with { newVerifier = Scram.SealVerifier(serverKey, baseMessage, other.ToBytes()) };
        Assert.That(setRound.OpenNewVerifier(swapped, serverKey)!.StoredKey, Is.EqualTo(other.StoredKey));
        Assert.That(ServerOk(setRound, swapped), Is.False);

        var flipped = setProof with { newVerifier = (byte[])setProof.newVerifier.Clone() };
        flipped.newVerifier[0] ^= 1;
        Assert.That(ServerOk(setRound, flipped), Is.False);
    }

    [TestCase("account set at 49999 iterations")]
    [TestCase("account set at 1000001 iterations")]
    [TestCase("account set with a 15-byte salt")]
    [TestCase("server set at 1000001 iterations")]
    [TestCase("a 23-byte server nonce")]
    [TestCase("no server nonce")]
    [TestCase("no account set on an accounts server")]
    [TestCase("no server set for SetPassword")]
    [TestCase("no server set on a shared-password server")]
    [TestCase("no account set for ChangePassword")]
    public void Answer_RefusesABadChallenge_WithoutDeriving(string bad)
    {
        var (intent, mode) = bad switch
        {
            "no server set for SetPassword" => (LoginIntent.SetPassword, LoginMode.Accounts),
            "no server set on a shared-password server" => (LoginIntent.Login, LoginMode.SharedPassword),
            "no account set for ChangePassword" => (LoginIntent.ChangePassword, LoginMode.Accounts),
            _ => (LoginIntent.Login, LoginMode.Accounts)
        };
        var ex = Exchange(intent, mode, new LoginSecrets(Password: Own, ServerPassword: ServerPw, NewPassword: NewPw));
        var round = LoginRound.Begin(Name, intent, ex.Start.clientNonce, AccountV, ServerV);

        var challenge = round.Challenge;
        switch (bad)
        {
            case "account set at 49999 iterations": challenge.accountSet = new LoginParams(AccountSalt, 49999); break;
            case "account set at 1000001 iterations": challenge.accountSet = new LoginParams(AccountSalt, 1000001); break;
            case "account set with a 15-byte salt": challenge.accountSet = new LoginParams(Filled(15, 1), Count); break;
            case "server set at 1000001 iterations": challenge.serverSet = new LoginParams(ServerSalt, 1000001); break;
            case "a 23-byte server nonce": challenge.serverNonce = Filled(23, 1); break;
            case "no server nonce": challenge.serverNonce = null!; break;
            case "no account set on an accounts server": challenge.accountSet = null; break;
            case "no server set for SetPassword": challenge.serverSet = null; break;
            case "no server set on a shared-password server": challenge.serverSet = null; break;
            case "no account set for ChangePassword": challenge.accountSet = null; break;
        }

        Assert.That(ex.Answer(challenge), Is.Null);
        Assert.That(hasher.Derivations, Is.EqualTo(0));
    }

    [TestCase(LoginIntent.Login)]
    [TestCase(LoginIntent.SetPassword)]
    [TestCase(LoginIntent.ChangePassword)]
    public void NoSecretOnTheWire(LoginIntent intent)
    {
        var secrets = intent switch
        {
            LoginIntent.Login => new LoginSecrets(Password: Own, DeviceKey: Device),
            LoginIntent.SetPassword => new LoginSecrets(ServerPassword: ServerPw, NewPassword: NewPw, DeviceKey: Device),
            _ => new LoginSecrets(Password: Own, NewPassword: NewPw, DeviceKey: Device)
        };
        var ex = Exchange(intent, LoginMode.Accounts, secrets);
        var (proof, round) = Run(ex, AccountV, ServerV);
        var result = new ServerLoginResultPacket(
            round.Signature(intent == LoginIntent.SetPassword ? ServerV : AccountV, proof!.Value));
        Assert.That(ex.CheckResult(result), Is.True);

        var wire = ex.Start.Serialize().data.Concat(round.Challenge.Serialize().data)
            .Concat(proof.Value.Serialize().data).Concat(result.Serialize().data).ToArray();

        var secretValues = new List<byte[]>
        {
            Encoding.UTF8.GetBytes(Own), Encoding.UTF8.GetBytes(ServerPw), Encoding.UTF8.GetBytes(NewPw),
            Encoding.UTF8.GetBytes(Device), SHA256.HashData(Encoding.UTF8.GetBytes(Device))
        };

        var saltedPasswords = new List<byte[]>
        {
            OwnSp, ServerSp, Scram.SaltedPassword(Own, ServerSalt, Count), Scram.SaltedPassword(NewPw, ServerSalt, Count)
        };
        foreach (var sp in saltedPasswords)
        {
            secretValues.Add(sp);
            secretValues.Add(Scram.ClientKey(sp));
        }

        if (intent != LoginIntent.Login)
        {
            // The new verifier's keys travel only sealed.
            var key = ex.KeyToSave!;
            var verifier = ScramVerifier.FromSaltedPassword(key.Iterations, key.Salt, key.SaltedPassword);
            secretValues.Add(key.SaltedPassword);
            secretValues.Add(Scram.ClientKey(key.SaltedPassword));
            secretValues.Add(verifier.StoredKey);
            secretValues.Add(verifier.ServerKey);
            secretValues.Add(verifier.ToBytes());
        }

        foreach (var value in secretValues)
        {
            Assert.That(Contains(wire, value), Is.False, "raw bytes on the wire");
            Assert.That(Contains(wire, Encoding.ASCII.GetBytes(Convert.ToBase64String(value))), Is.False,
                "base64 text on the wire");
        }
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return true;
        return false;
    }

    [Test]
    public void AuthMessage_FollowsTheLayout()
    {
        var challenge = new ServerLoginChallengePacket
        {
            serverNonce = Filled(24, 50),
            accountSet = null,
            serverSet = new LoginParams(Filled(16, 80), 0x01020304)
        };
        var message = Scram.AuthMessage(0x0A0B0C0D, "bob", LoginIntent.ChangePassword, Filled(24, 10), challenge,
            Encoding.UTF8.GetBytes("v1"));

        var expected = Encoding.ASCII.GetBytes("RWMP-SCRAM-1")
            .Concat(new byte[] { 0x0A, 0x0B, 0x0C, 0x0D, 2, 3 }).Concat(Encoding.UTF8.GetBytes("bob"))
            .Concat(Filled(24, 10)).Concat(Filled(24, 50))
            .Concat(new byte[] { 0, 1 }).Concat(Filled(16, 80)).Concat(new byte[] { 1, 2, 3, 4 })
            .Concat(new byte[] { 0, 2 }).Concat(Encoding.UTF8.GetBytes("v1")).ToArray();
        Assert.That(message, Is.EqualTo(expected));
    }

    [Test]
    public void SavedKey_FormatsAndParses()
    {
        var key = new SavedKey(Count, AccountSalt, OwnSp);
        var text = key.Format();
        Assert.That(text, Does.StartWith("scram1$50000$"));

        Assert.That(SavedKey.TryParse(text, out var back), Is.True);
        Assert.That(back!.Iterations, Is.EqualTo(Count));
        Assert.That(back.Salt, Is.EqualTo(AccountSalt));
        Assert.That(back.SaltedPassword, Is.EqualTo(OwnSp));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("scram1$50000$AAECAwQFBgcICQoLDA0ODw==")]
    [TestCase("scram2$50000$AAECAwQFBgcICQoLDA0ODw==$AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")]
    [TestCase("scram1$49999$AAECAwQFBgcICQoLDA0ODw==$AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")]
    [TestCase("scram1$50000$AAECAwQFBgcICQoLDA0O$AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")]
    [TestCase("scram1$50000$AAECAwQFBgcICQoLDA0ODw==$AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHg==")]
    [TestCase("scram1$50000$not base64$AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")]
    public void SavedKey_TryParse_RefusesABrokenText(string? text)
    {
        Assert.That(SavedKey.TryParse(text, out var key), Is.False);
        Assert.That(key, Is.Null);
    }

    [Test]
    public void SavedKey_Fits_OnlyItsOwnSaltAndCount()
    {
        var key = new SavedKey(Count, AccountSalt, OwnSp);
        Assert.That(key.Fits(new LoginParams(AccountSalt, Count)), Is.True);
        Assert.That(key.Fits(new LoginParams(AccountSalt, Count + 1)), Is.False);
        Assert.That(key.Fits(new LoginParams(ServerSalt, Count)), Is.False);
        Assert.That(key.Fits(new LoginParams(AccountSalt, 49999)), Is.False);
    }

    [Test]
    public void Exchange_SetOrChangeWithoutANewPassword_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Exchange(LoginIntent.SetPassword, LoginMode.Accounts, new LoginSecrets(ServerPassword: ServerPw)));
        Assert.Throws<ArgumentException>(() =>
            Exchange(LoginIntent.ChangePassword, LoginMode.Accounts, new LoginSecrets(Password: Own)));
        Assert.Throws<ArgumentException>(() =>
            Exchange(LoginIntent.SetPassword, LoginMode.Accounts, new LoginSecrets(NewPassword: NewPw)));
        Assert.Throws<ArgumentException>(() =>
            Exchange(LoginIntent.ChangePassword, LoginMode.Accounts, new LoginSecrets(NewPassword: NewPw)));
    }

    private (ClientLoginProofPacket Proof, LoginRound Round, byte[] ClientKey) SealedRun(LoginIntent intent)
    {
        var secrets = intent == LoginIntent.SetPassword
            ? new LoginSecrets(ServerPassword: ServerPw, NewPassword: NewPw)
            : new LoginSecrets(Password: Own, NewPassword: NewPw);
        var (proof, round) = Run(Exchange(intent, LoginMode.Accounts, secrets), AccountV, ServerV);
        byte[] key;
        var ok = intent == LoginIntent.SetPassword
            ? round.CheckServerProof(proof!.Value, out key)
            : round.CheckAccountProof(proof!.Value, out key);
        Assert.That(ok, Is.True);
        return (proof.Value, round, key);
    }

    [TestCase(LoginIntent.SetPassword)]
    [TestCase(LoginIntent.ChangePassword)]
    public void NewVerifier_OpensOnlyWhenUntouched(LoginIntent intent)
    {
        var (proof, round, key) = SealedRun(intent);
        Assert.That(round.OpenNewVerifier(proof, key), Is.Not.Null);

        var cipher = (byte[])proof.newVerifier.Clone();
        cipher[5] ^= 0x20;
        Assert.That(round.OpenNewVerifier(proof with { newVerifier = cipher }, key), Is.Null,
            "a flipped ciphertext byte");

        var tag = (byte[])proof.newVerifier.Clone();
        tag[Scram.VerifierBytes + 3] ^= 0x01;
        Assert.That(round.OpenNewVerifier(proof with { newVerifier = tag }, key), Is.Null, "a flipped tag byte");

        foreach (var length in new[]
                     { 0, Scram.VerifierBytes, Scram.SealedVerifierBytes - 1, Scram.SealedVerifierBytes + 1 })
        {
            var resized = new byte[length];
            Buffer.BlockCopy(proof.newVerifier, 0, resized, 0, Math.Min(length, proof.newVerifier.Length));
            var wrong = proof with { newVerifier = resized };
            Assert.That(round.HasNewVerifierLength(wrong), Is.False, "length " + length);
            Assert.That(round.OpenNewVerifier(wrong, key), Is.Null, "length " + length);
        }

        var otherKey = Scram.ClientKey(Scram.SaltedPassword("made-up other phrase", ServerSalt, Count));
        Assert.That(round.OpenNewVerifier(proof, otherKey), Is.Null, "another key");
        Assert.That(round.OpenNewVerifier(proof, null), Is.Null, "no key");
        Assert.That(round.OpenNewVerifier(proof, Filled(31, 1)), Is.Null, "a short key");
    }

    [Test]
    public void SetPassword_WithoutAServerPassword_CarriesThePlainVerifier()
    {
        // No server set: no shared secret to seal with, so the 80 bytes travel plain (a documented limit). The game
        // refuses such a challenge (Answer_RefusesABadChallenge_WithoutDeriving); this pins the server's side.
        var round = LoginRound.Begin(Name, LoginIntent.SetPassword, Filled(24, 1), AccountV, null,
            newIterations: Count);
        Assert.That(round.NewVerifierSealed, Is.False);
        Assert.That(round.NewVerifierLength, Is.EqualTo(Scram.VerifierBytes));

        var plain = new ClientLoginProofPacket { newVerifier = ServerV.ToBytes() };
        Assert.That(round.HasNewVerifierLength(plain), Is.True);
        var opened = round.OpenNewVerifier(plain, null);
        Assert.That(opened!.StoredKey, Is.EqualTo(ServerV.StoredKey));
        Assert.That(opened.ServerKey, Is.EqualTo(ServerV.ServerKey));
        Assert.That(opened.Salt, Is.EqualTo(ServerV.Salt));
        Assert.That(opened.Iterations, Is.EqualTo(Count));

        var sealedLength = new ClientLoginProofPacket { newVerifier = new byte[Scram.SealedVerifierBytes] };
        Assert.That(round.HasNewVerifierLength(sealedLength), Is.False);
        Assert.That(round.OpenNewVerifier(sealedLength, null), Is.Null);
    }

    [Test]
    public void NewVerifierLength_FollowsTheIntentAndTheSets()
    {
        var nonce = Filled(24, 1);
        Assert.That(LoginRound.Begin(Name, LoginIntent.Login, nonce, AccountV, ServerV).NewVerifierLength,
            Is.EqualTo(0));
        Assert.That(LoginRound.Begin(Name, LoginIntent.SetPassword, nonce, AccountV, ServerV).NewVerifierLength,
            Is.EqualTo(Scram.SealedVerifierBytes));
        Assert.That(LoginRound.Begin(Name, LoginIntent.ChangePassword, nonce, AccountV, null).NewVerifierLength,
            Is.EqualTo(Scram.SealedVerifierBytes));
        Assert.That(LoginRound.Begin(Name, LoginIntent.ChangePassword, nonce, null, ServerV).NewVerifierLength,
            Is.EqualTo(Scram.VerifierBytes));

        var login = LoginRound.Begin(Name, LoginIntent.Login, nonce, AccountV, ServerV);
        Assert.That(login.HasNewVerifierLength(new ClientLoginProofPacket()), Is.True);
        Assert.That(login.HasNewVerifierLength(new ClientLoginProofPacket { newVerifier = [1] }), Is.False);
        Assert.That(login.OpenNewVerifier(new ClientLoginProofPacket(), Filled(32, 1)), Is.Null);
    }

    [Test]
    public void ScramVerifier_Bytes_RoundTrip()
    {
        var bytes = AccountV.ToBytes();
        Assert.That(bytes, Has.Length.EqualTo(Scram.VerifierBytes));

        var back = ScramVerifier.FromBytes(bytes, Count)!;
        Assert.That(back.Salt, Is.EqualTo(AccountV.Salt));
        Assert.That(back.StoredKey, Is.EqualTo(AccountV.StoredKey));
        Assert.That(back.ServerKey, Is.EqualTo(AccountV.ServerKey));
        Assert.That(back.Iterations, Is.EqualTo(Count));

        Assert.That(ScramVerifier.FromBytes(bytes[..79], Count), Is.Null);
        Assert.That(ScramVerifier.FromBytes(null, Count), Is.Null);
        Assert.That(ScramVerifier.FromBytes(bytes, 49999), Is.Null);
        Assert.That(ScramVerifier.FromBytes(bytes, 1000001), Is.Null);
    }

    [Test]
    public void Begin_RefusesAClientNonceOfAnotherLength()
    {
        Assert.Throws<ArgumentException>(() =>
            LoginRound.Begin(Name, LoginIntent.Login, Filled(23, 1), AccountV, ServerV));
    }

    [Test]
    public void Begin_MakesAFreshServerNonce_AndTheSetsOfItsVerifiers()
    {
        var nonce = Filled(24, 1);
        var a = LoginRound.Begin(Name, LoginIntent.Login, nonce, AccountV, null);
        var b = LoginRound.Begin(Name, LoginIntent.Login, nonce, AccountV, null);

        Assert.That(a.Challenge.serverNonce, Has.Length.EqualTo(24));
        Assert.That(a.Challenge.serverNonce, Is.Not.EqualTo(b.Challenge.serverNonce));
        Assert.That(a.Challenge.accountSet!.Value.salt, Is.EqualTo(AccountSalt));
        Assert.That(a.Challenge.accountSet.Value.iterations, Is.EqualTo(Count));
        Assert.That(a.Challenge.serverSet, Is.Null);
        Assert.That(a.Name, Is.EqualTo(Name));
        Assert.That(a.Intent, Is.EqualTo(LoginIntent.Login));
        Assert.That(a.Account, Is.SameAs(AccountV));
        Assert.That(a.Server, Is.Null);
    }

    [Test]
    public void Checks_WithoutTheirVerifier_Fail()
    {
        var ex = Exchange(LoginIntent.Login, LoginMode.SharedPassword, new LoginSecrets(Password: ServerPw));
        var (proof, round) = Run(ex, null, ServerV);

        Assert.That(AccountOk(round, proof!.Value), Is.False);

        var noServer = LoginRound.Begin(Name, LoginIntent.Login, Filled(24, 1), AccountV, null);
        Assert.That(ServerOk(noServer, proof.Value), Is.False);
        Assert.That(noServer.CheckNewServerProof(proof.Value), Is.False);
    }
}
