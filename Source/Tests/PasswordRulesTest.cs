using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class PasswordRulesTest
{
    private const string Name = "Bobsledrider";
    private const string ServerPassword = "invite-password-123";

    [TestCase("elevenchars", PasswordCheck.TooShort)]
    [TestCase("twelve chars", PasswordCheck.Ok)]
    [TestCase("abcdefghijk\u0001xy", PasswordCheck.ControlCharacter)]
    [TestCase("aaaaaaaaaaaa", PasswordCheck.Common)]
    public void CheckServerPassword_AppliesTheRulesInOrder(string password, PasswordCheck expected) =>
        Assert.That(PasswordRules.CheckServerPassword(password), Is.EqualTo(expected));

    [Test]
    public void CheckServerPassword_AllowsAtMost127Characters()
    {
        var at127 = new string('k', 120) + "abcdefg";
        Assert.That(at127, Has.Length.EqualTo(127));
        Assert.That(PasswordRules.CheckServerPassword(at127), Is.EqualTo(PasswordCheck.Ok));
        Assert.That(PasswordRules.CheckServerPassword(at127 + "h"), Is.EqualTo(PasswordCheck.TooLong));
    }

    [Test]
    public void CheckServerPassword_RefusesNull() =>
        Assert.That(PasswordRules.CheckServerPassword(null), Is.EqualTo(PasswordCheck.TooShort));

    [Test]
    public void Check_AcceptsGoodPasswords()
    {
        var long128 = new string('é', 64) + new string(' ', 63) + "x";
        Assert.That(long128, Has.Length.EqualTo(128));
        Assert.Multiple(() =>
        {
            Assert.That(PasswordRules.Check("a fine phrase here", Name, ServerPassword), Is.EqualTo(PasswordCheck.Ok));
            Assert.That(PasswordRules.Check("zq9!kd8#mw2p", Name, ServerPassword), Is.EqualTo(PasswordCheck.Ok));
            Assert.That(PasswordRules.Check(long128, Name, ServerPassword), Is.EqualTo(PasswordCheck.Ok));
        });
    }

    [Test]
    public void Check_RefusesEachRule()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasswordRules.Check("elevenchars", Name, null), Is.EqualTo(PasswordCheck.TooShort));
            Assert.That(PasswordRules.Check(null, Name, null), Is.EqualTo(PasswordCheck.TooShort));
            Assert.That(PasswordRules.Check(new string('x', 129), Name, null), Is.EqualTo(PasswordCheck.TooLong));
            Assert.That(PasswordRules.Check("tab\tin the middle", Name, null), Is.EqualTo(PasswordCheck.ControlCharacter));
            Assert.That(PasswordRules.Check("line\nfeed in it", Name, null), Is.EqualTo(PasswordCheck.ControlCharacter));
            Assert.That(PasswordRules.Check("bobsledrider", Name, null), Is.EqualTo(PasswordCheck.SameAsName));
            Assert.That(PasswordRules.Check(ServerPassword, Name, ServerPassword), Is.EqualTo(PasswordCheck.SameAsServerPassword));
            Assert.That(PasswordRules.Check(ServerPassword, Name, null), Is.EqualTo(PasswordCheck.Ok));
        });
    }

    [Test]
    public void Check_Precedence()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PasswordRules.Check("bobby", "Bobby", null), Is.EqualTo(PasswordCheck.TooShort));
            Assert.That(PasswordRules.Check("password1234", Name, "password1234"),
                Is.EqualTo(PasswordCheck.SameAsServerPassword));
        });
    }

    [Test]
    public void CommonPassword_IsRefused()
    {
        Assert.Multiple(() =>
        {
            foreach (var p in new[] { "password1234", "qwertyuiop12", "123456789012", "PassWord1234", "aaaaaaaaaaaa" })
                Assert.That(PasswordRules.Check(p, Name, null), Is.EqualTo(PasswordCheck.Common), p);
            Assert.That(PasswordRules.Check("a fine phrase here", Name, null), Is.EqualTo(PasswordCheck.Ok));
        });
    }

    [Test]
    public void CommonList_HoldsAFewThousandEntries()
    {
        var entries = CommonPasswords.Entries.ToList();
        Assert.That(entries.Count, Is.GreaterThanOrEqualTo(2000));
        Assert.That(entries, Has.All.Matches<string>(e =>
            e.Length is >= 12 and <= 128 && e == e.ToLowerInvariant() && !e.StartsWith('#')));
    }
}
