using System.Security.Cryptography;
using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Accounts;

/// <summary>
/// The server's password hasher: PBKDF2 with HMAC-SHA256 through the runtime's native implementation. The server
/// derives only when it makes the server password's verifier; no login derives.
/// </summary>
public sealed class NativePbkdf2Hasher : ICredentialHasher
{
    public static readonly NativePbkdf2Hasher Instance = new();

    public byte[] SaltedPassword(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256,
            Scram.KeyBytes);
}
