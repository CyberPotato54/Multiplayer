using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class PasswordHashTest
{
    [Test]
    public void Create_ThenVerify_Succeeds()
    {
        var hash = PasswordHash.Create("a phrase", 50000);
        Assert.That(PasswordHash.Verify("a phrase", hash), Is.True);
    }

    [Test]
    public void Verify_WrongPassword_Fails()
    {
        var hash = PasswordHash.Create("a phrase", 50000);
        Assert.That(PasswordHash.Verify("another phrase", hash), Is.False);
    }

    [Test]
    public void TwoHashesOfOnePassword_Differ()
    {
        Assert.That(PasswordHash.Create("a phrase", 50000), Is.Not.EqualTo(PasswordHash.Create("a phrase", 50000)));
    }

    [Test]
    public void Create_ParsesBack()
    {
        var hash = PasswordHash.Create("a phrase");
        Assert.That(hash, Does.StartWith("pbkdf2-sha256$300000$"));
        Assert.That(PasswordHash.TryParse(hash, out var iterations, out var salt, out var key), Is.True);
        Assert.That(iterations, Is.EqualTo(300000));
        Assert.That(salt, Has.Length.EqualTo(16));
        Assert.That(key, Has.Length.EqualTo(32));
    }

    private static string Good(int iterations = 300000) =>
        PasswordHash.Format(iterations, new byte[16], new byte[32]);

    [Test]
    public void TryParse_Rejects()
    {
        var salt16 = Convert.ToBase64String(new byte[16]);
        var key32 = Convert.ToBase64String(new byte[32]);
        var cases = new[]
        {
            "pbkdf2-sha256$49999$" + salt16 + "$" + key32,
            "pbkdf2-sha256$1000001$" + salt16 + "$" + key32,
            "pbkdf2-sha256$300000$" + Convert.ToBase64String(new byte[8]) + "$" + key32,
            "pbkdf2-sha256$300000$" + salt16,
            "pbkdf2-sha1$300000$" + salt16 + "$" + key32,
        };
        foreach (var text in cases)
            Assert.That(PasswordHash.TryParse(text, out _, out _, out _), Is.False, text);
        Assert.That(PasswordHash.TryParse(null, out _, out _, out _), Is.False);
        Assert.That(PasswordHash.TryParse(Good(), out _, out _, out _), Is.True);
    }

    [Test]
    public void IterationRange_HoldsTheDefault()
    {
        Assert.That(PasswordHash.Iterations, Is.EqualTo(300000));
        Assert.That(PasswordHash.Iterations, Is.InRange(PasswordHash.MinIterations, PasswordHash.MaxIterations));
        Assert.That(PasswordHash.TryParse(Good(1000000), out var n, out _, out _), Is.True);
        Assert.That(n, Is.EqualTo(1000000));
    }

    [TestCase(1)]
    [TestCase(20000)]
    public void Derive_MatchesDotNetPbkdf2(int iterations)
    {
        var pw = Encoding.UTF8.GetBytes("passwd");
        var salt = Encoding.UTF8.GetBytes("salt");
        var expected = Rfc2898DeriveBytes.Pbkdf2(pw, salt, iterations, HashAlgorithmName.SHA256, 32);
        Assert.That(PasswordHash.Derive(pw, salt, iterations), Is.EqualTo(expected));
    }

    [Test]
    public void FixedTimeEquals_EqualDifferentAndDifferentLength()
    {
        Assert.That(PasswordHash.FixedTimeEquals(new byte[] { 1, 2 }, new byte[] { 1, 2 }), Is.True);
        Assert.That(PasswordHash.FixedTimeEquals(new byte[] { 1, 2 }, new byte[] { 1, 3 }), Is.False);
        Assert.That(PasswordHash.FixedTimeEquals(new byte[] { 1, 2 }, new byte[] { 1, 2, 0 }), Is.False);
        Assert.That(PasswordHash.FixedTimeEquals("abc", "abc"), Is.True);
        Assert.That(PasswordHash.FixedTimeEquals("abc", "abd"), Is.False);
        Assert.That(PasswordHash.FixedTimeEquals("abc", "abcd"), Is.False);
        Assert.That(PasswordHash.FixedTimeEquals("", ""), Is.True);
    }

    [Test]
    public void Pbkdf2Hasher_GivesTheSaltedPassword()
    {
        var salt = new byte[PasswordHash.SaltBytes];
        var hash = PasswordHash.Format(50000, salt, Pbkdf2Hasher.Instance.SaltedPassword("a phrase", salt, 50000));
        Assert.That(PasswordHash.Verify("a phrase", hash), Is.True);
        Assert.That(PasswordHash.Verify("other", hash), Is.False);
    }
}
