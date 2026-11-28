using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class SecretToStringTest
{
    private const string Secret = "hunter2-secret-value";

    [Test]
    public void Account_ToString_HidesTheHash()
    {
        var account = new Account("alice", "Alice", "hash-" + Secret, DeviceHashes: ["dev-" + Secret]);
        Assert.That(account.ToString(), Does.Not.Contain(Secret));
        Assert.That(account.ToString(), Does.Contain("Alice"));
    }

    [Test]
    public void LoginDecision_ToString_HidesTheAccountsHash()
    {
        var decision = new LoginDecision(new Account("alice", "Alice", "hash-" + Secret), null, null);
        Assert.That(decision.ToString(), Does.Not.Contain(Secret));
    }

    [Test]
    public void LoginDecision_ToString_HidesTheServerSignature()
    {
        var signature = Enumerable.Range(1, Scram.KeyBytes).Select(i => (byte)(i * 7)).ToArray();
        var account = new Account("alice", "Alice", "hash-" + Secret);
        foreach (var decision in new[]
                 {
                     new LoginDecision(account, null, null) { ServerSignature = signature },
                     new LoginDecision(null, null, AccountTexts.SetupAdminsOnly)
                         { ProvedInSetup = account, ServerSignature = signature }
                 })
        {
            var text = decision.ToString();
            Assert.That(text, Does.Not.Contain(Convert.ToBase64String(signature)));
            Assert.That(text, Does.Not.Contain(Convert.ToHexString(signature)).IgnoreCase);
            Assert.That(text, Does.Not.Contain("System.Byte[]"));
            Assert.That(text, Does.Not.Contain(Secret));
        }
    }

    [Test]
    public void SavedLogin_ToString_HidesThePasswordAndTheKey()
    {
        var saved = new SavedLogin("host", "alice", "pw-" + Secret, "2026-11-15", "key-" + Secret, true);
        Assert.That(saved.ToString(), Does.Not.Contain(Secret));
        Assert.That(saved.ToString(), Does.Contain("alice"));
    }

    [Test]
    public void SavedLogin_ToString_HidesTheLoginKey()
    {
        var loginKey = new SavedKey(50000, Salt, Key);
        var saved = new SavedLogin("host", "alice", "", "2026-11-15", "key-" + Secret, true, loginKey);
        AssertHides(saved, Salt, Key);
        Assert.That(saved.ToString(), Does.Not.Contain(loginKey.Format()));
        Assert.That(saved.ToString(), Does.Contain("alice"));
        Assert.That(saved.ToString(), Does.Contain("<redacted>"));
    }

    [Test]
    public void LoginStart_ToString_HidesTheSecrets()
    {
        var start = new LoginStart(LoginSend.Saved,
            new LoginSecrets("pw-" + Secret, new SavedKey(50000, Salt, Key), DeviceKey: "dk-" + Secret));
        AssertHides(start, Salt, Key);
        Assert.That(start.ToString(), Does.Contain("Saved"));
        Assert.That(start.ToString(), Does.Contain("<redacted>"));
    }

    // Made-up byte values; each printed form must hold none of them in base64, hex or as the verifier text.
    private static byte[] Bytes(int length, byte start) =>
        Enumerable.Range(0, length).Select(i => (byte)(start + i)).ToArray();

    private static readonly byte[] Nonce = Bytes(24, 11), Salt = Bytes(16, 41), Proof = Bytes(32, 61),
        Proof2 = Bytes(32, 101), Seal = Bytes(64, 141), Key = Bytes(32, 201);

    private static readonly string VerifierText =
        ScramVerifier.FromSaltedPassword(50000, Salt, Key).Format();

    private static readonly byte[] VerifierBytes = ScramVerifier.FromSaltedPassword(50000, Salt, Key).ToBytes();

    private static void AssertHides(object value, params byte[][] secrets)
    {
        var text = value.ToString()!;
        foreach (var secret in secrets)
        {
            Assert.That(text, Does.Not.Contain(Convert.ToBase64String(secret)), value.GetType().Name);
            Assert.That(text, Does.Not.Contain(BitConverter.ToString(secret)), value.GetType().Name);
            Assert.That(text, Does.Not.Contain(Convert.ToHexString(secret)), value.GetType().Name);
        }

        Assert.That(text, Does.Not.Contain(VerifierText), value.GetType().Name);
        Assert.That(text, Does.Not.Contain(Secret), value.GetType().Name);
        Assert.That(text, Does.Not.Contain("System.Byte[]"), value.GetType().Name);
    }

    [Test]
    public void LoginPackets_ToString_HideNoncesProofsVerifierAndSeal()
    {
        var start = new ClientLoginStartPacket("alice", Nonce, LoginIntent.SetPassword);
        AssertHides(start, Nonce);
        Assert.That(start.ToString(), Does.Contain("alice"));
        Assert.That(start.ToString(), Does.Contain("SetPassword"));

        AssertHides(new ServerLoginChallengePacket
        {
            serverNonce = Nonce, accountSet = new LoginParams(Salt, 50000), serverSet = new LoginParams(Salt, 60000)
        }, Nonce, Salt);

        var proof = new ClientLoginProofPacket
        {
            accountProof = Proof, serverProof = Proof2, newVerifier = VerifierBytes, newServerProof = Key,
            sealedDevice = Seal
        };
        AssertHides(proof, Proof, Proof2, Key, Seal, VerifierBytes);
        Assert.That(proof.ToString(), Does.Contain("<hidden>"));

        AssertHides(new ServerLoginResultPacket(Proof), Proof);
        AssertHides(new LoginParams(Salt, 50000), Salt);
    }

    [Test]
    public void LoginSecrets_ToString_HidesEverySecret()
    {
        var secrets = new LoginSecrets("pw-" + Secret, new SavedKey(50000, Salt, Key), "sp-" + Secret, "np-" + Secret,
            "dk-" + Secret);
        AssertHides(secrets, Salt, Key);
        Assert.That(secrets.ToString(), Does.Contain("<redacted>"));
    }

    [Test]
    public void SavedKey_ToString_HidesTheKey()
    {
        var key = new SavedKey(50000, Salt, Key);
        AssertHides(key, Salt, Key);
        Assert.That(key.ToString(), Does.Not.Contain(key.Format()));
    }

    [Test]
    public void LoginRound_And_ClientLoginExchange_ToString_HideTheirSecrets()
    {
        var verifier = ScramVerifier.FromSaltedPassword(50000, Salt, Key);
        var exchange = new ClientLoginExchange("alice", LoginIntent.Login, LoginMode.Accounts,
            new LoginSecrets(Saved: new SavedKey(50000, Salt, Key), DeviceKey: "dk-" + Secret),
            newIterations: 50000);

        var round = LoginRound.Begin("alice", LoginIntent.Login, exchange.Start.clientNonce, verifier, verifier);
        AssertHides(round, exchange.Start.clientNonce, Salt, Key, verifier.StoredKey, verifier.ServerKey,
            round.Challenge.serverNonce);
        Assert.That(round.ToString(), Does.Contain("alice"));

        var answer = exchange.Answer(round.Challenge);
        Assert.That(answer, Is.Not.Null);
        Assert.That(exchange.CheckResult(new ServerLoginResultPacket(round.Signature(verifier, answer!.Value))), Is.True);

        AssertHides(exchange, Salt, Key, exchange.Start.clientNonce, answer.Value.accountProof,
            answer.Value.sealedDevice, exchange.KeyToSave!.SaltedPassword);
    }
}
