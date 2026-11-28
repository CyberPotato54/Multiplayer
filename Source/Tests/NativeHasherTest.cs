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

        Assert.That(NativePbkdf2Hasher.Instance.SaltedPassword("a password", salt, iterations), Is.EqualTo(reference));
        Assert.That(NativePbkdf2Hasher.Instance.SaltedPassword("another password", salt, iterations),
            Is.Not.EqualTo(reference));
        var native = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes("a password"), salt, iterations,
            HashAlgorithmName.SHA256, 32);
        Assert.That(native, Is.EqualTo(reference));
    }

    [Test]
    public void SaltedPassword_EqualsTheManagedDerivation()
    {
        var salt = Convert.FromBase64String("W22ZaJ0SNY7soEsUEjb6gQ==");

        Assert.That(NativePbkdf2Hasher.Instance.SaltedPassword("pencil", salt, 4096),
            Is.EqualTo(Scram.SaltedPassword("pencil", salt, 4096)));
        Assert.That(Pbkdf2Hasher.Instance.SaltedPassword("pencil", salt, 4096),
            Is.EqualTo(Scram.SaltedPassword("pencil", salt, 4096)));
    }

    [Test]
    public void SaltedPassword_AtTheDefaultCount_IsFast()
    {
        var salt = new byte[PasswordHash.SaltBytes];
        NativePbkdf2Hasher.Instance.SaltedPassword("a long enough phrase", salt, PasswordHash.Iterations);

        var best = long.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            NativePbkdf2Hasher.Instance.SaltedPassword("a long enough phrase", salt, PasswordHash.Iterations);
            best = Math.Min(best, watch.ElapsedMilliseconds);
        }

        Assert.That(best, Is.LessThan(250));
    }
}
