using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AccountTextsTest
{
    [Test]
    public void ClientSignals_ArePinned()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AccountTexts.SetupRequired,
                Is.EqualTo("This name has no password yet. In the join window choose \"Set up my login\"."));
            Assert.That(AccountTexts.LoginReset,
                Is.EqualTo("Your password was reset by the server's owner. Join again and choose \"Set up my login\"."));
            Assert.That(AccountTexts.HasPassword,
                Is.EqualTo("This name already has a password. Log in with it, or ask an admin to reset it."));
            Assert.That(AccountTexts.PasswordNotAllowed,
                Is.EqualTo("That password is not allowed. Use 12 to 128 characters, no control characters, and not your name, the server password or a common password."));
            Assert.That(AccountTexts.NoPersonalPasswords,
                Is.EqualTo("This server has no personal passwords. Join again and type the server password the owner sent you."));
        });
    }

    [Test]
    public void IsLoginRefusal()
    {
        var all = new[]
        {
            AccountTexts.SetupRequired, AccountTexts.NotListed, AccountTexts.HasPassword, AccountTexts.Banned,
            AccountTexts.Locked, AccountTexts.OverBudget, AccountTexts.SaveFailed, AccountTexts.LoggedInElsewhere,
            AccountTexts.SetupAdminsOnly, AccountTexts.Removed, AccountTexts.LoginReset,
            AccountTexts.PasswordNotAllowed, AccountTexts.NoPersonalPasswords
        };
        Assert.That(all, Has.Length.EqualTo(13));
        Assert.Multiple(() =>
        {
            foreach (var text in all) Assert.That(AccountTexts.IsLoginRefusal(text), Is.True, text);
            Assert.That(AccountTexts.IsLoginRefusal(AccountTexts.BannedWithReason("x")), Is.True);
            Assert.That(AccountTexts.IsLoginRefusal(null), Is.False);
            Assert.That(AccountTexts.IsLoginRefusal("MpServerClosed"), Is.False);
            Assert.That(AccountTexts.IsLoginRefusal("FP round modes don't match"), Is.False);
        });
    }

    [Test]
    public void BannedWithReason_WithoutAReason_IsBanned()
    {
        Assert.That(AccountTexts.BannedWithReason(null), Is.EqualTo(AccountTexts.Banned));
        Assert.That(AccountTexts.BannedWithReason(""), Is.EqualTo(AccountTexts.Banned));
        Assert.That(AccountTexts.BannedWithReason("griefing"), Is.EqualTo("You are banned from this server: griefing"));
    }
}
