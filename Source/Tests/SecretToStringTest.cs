using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;

namespace Tests;

[TestFixture]
public class SecretToStringTest
{
    private const string Secret = "hunter2-secret-value";

    [Test]
    public void LoginField_ToString_HidesTheSecrets()
    {
        var field = LoginField.Parse($"set\n{Secret}\n{Secret}x");
        Assert.That(field.Kind, Is.EqualTo(LoginFieldKind.Set));
        Assert.That(field.ToString(), Does.Not.Contain(Secret));
        Assert.That(field.ToString(), Does.Contain("<redacted>"));
    }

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
    public void SavedLogin_ToString_HidesThePasswordAndTheKey()
    {
        var saved = new SavedLogin("host", "alice", "pw-" + Secret, "2026-11-15", "key-" + Secret, true);
        Assert.That(saved.ToString(), Does.Not.Contain(Secret));
        Assert.That(saved.ToString(), Does.Contain("alice"));
    }

    [Test]
    public void LoginStart_ToString_HidesTheField()
    {
        var start = new LoginStart(LoginSend.Saved, "key-" + Secret);
        Assert.That(start.ToString(), Does.Not.Contain(Secret));
        Assert.That(start.ToString(), Does.Contain("Saved"));
        Assert.That(start.ToString(), Does.Contain("<redacted>"));
    }
}
