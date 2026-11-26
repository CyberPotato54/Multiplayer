using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;
using Multiplayer.Server.Accounts;

namespace Tests;

[TestFixture]
public class NativeHasherTest
{
    [TestCase(1)]
    [TestCase(100000)]
    public void NativeHasher_MatchesTheReferenceDerive(int iterations)
    {
        var salt = Enumerable.Range(1, PasswordHash.SaltBytes).Select(i => (byte)i).ToArray();
        var reference = PasswordHash.Derive(Encoding.UTF8.GetBytes("a password"), salt, iterations);
        var hash = PasswordHash.Format(iterations, salt, reference);

        // A hash below the parser's minimum count does not parse, so only the larger count goes through Verify.
        if (iterations >= PasswordHash.MinIterations)
        {
            Assert.That(NativePbkdf2Hasher.Instance.Verify("a password", hash), Is.True);
            Assert.That(NativePbkdf2Hasher.Instance.Verify("another password", hash), Is.False);
        }
        else
        {
            Assert.That(NativePbkdf2Hasher.Instance.Verify("a password", hash), Is.False);
        }
        var native = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes("a password"), salt, iterations,
            HashAlgorithmName.SHA256, 32);
        Assert.That(native, Is.EqualTo(reference));
    }

    [Test]
    public void Create_ThenVerify_AtTheDefaultCount()
    {
        var hash = NativePbkdf2Hasher.Instance.Create("a long enough phrase");

        Assert.That(hash, Does.StartWith("pbkdf2-sha256$300000$"));
        Assert.That(NativePbkdf2Hasher.Instance.Verify("a long enough phrase", hash), Is.True);
        Assert.That(NativePbkdf2Hasher.Instance.Verify("a long enough phrasf", hash), Is.False);
    }

    [Test]
    public void Verify_AcceptsAHashFromTheManagedHasher_AndTheOtherWayRound()
    {
        var managed = PasswordHash.Create("managed phrase", 50000);
        var native = NativePbkdf2Hasher.Instance.Create("native phrase");

        Assert.That(NativePbkdf2Hasher.Instance.Verify("managed phrase", managed), Is.True);
        Assert.That(Pbkdf2Hasher.Instance.Verify("native phrase", native), Is.True);
    }

    [Test]
    public void Verify_AtTheDefaultCount_IsFast()
    {
        var hash = NativePbkdf2Hasher.Instance.Create("a long enough phrase");
        NativePbkdf2Hasher.Instance.Verify("a long enough phrase", hash);

        var best = long.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            NativePbkdf2Hasher.Instance.Verify("a long enough phrase", hash);
            best = Math.Min(best, watch.ElapsedMilliseconds);
        }

        Assert.That(best, Is.LessThan(250));
    }

    [Test]
    public void Verify_OfAHashThatDoesNotParse_IsFalse()
    {
        Assert.That(NativePbkdf2Hasher.Instance.Verify("x", "not a hash"), Is.False);
    }

    [Test]
    public void Spend_Runs_AndIgnoresZero()
    {
        Assert.DoesNotThrow(() => NativePbkdf2Hasher.Instance.Spend(0));
        Assert.DoesNotThrow(() => NativePbkdf2Hasher.Instance.Spend(-5));
        Assert.DoesNotThrow(() => NativePbkdf2Hasher.Instance.Spend(1000));
    }
}
