using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Accounts;

/// <summary>
/// The server's password hasher: PBKDF2 with HMAC-SHA256 through the runtime's native implementation, in the same
/// stored form as <see cref="PasswordHash"/>.
/// </summary>
public sealed class NativePbkdf2Hasher : ICredentialHasher
{
    public static readonly NativePbkdf2Hasher Instance = new();

    private static readonly byte[] SpendPassword = [1];
    private static readonly byte[] SpendSalt = new byte[PasswordHash.SaltBytes];

    public string Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(PasswordHash.SaltBytes);
        var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, PasswordHash.Iterations,
            HashAlgorithmName.SHA256, PasswordHash.KeyBytes);
        return PasswordHash.Format(PasswordHash.Iterations, salt, key);
    }

    public bool Verify(string password, string hash)
    {
        if (!PasswordHash.TryParse(hash, out var iterations, out var salt, out var key)) return false;
        var derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations,
            HashAlgorithmName.SHA256, key.Length);
        return PasswordHash.FixedTimeEquals(derived, key);
    }

    public void Spend(int iterations)
    {
        if (iterations <= 0) return;
        Rfc2898DeriveBytes.Pbkdf2(SpendPassword, SpendSalt, iterations, HashAlgorithmName.SHA256, PasswordHash.KeyBytes);
    }
}
