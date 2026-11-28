using System;
using System.Globalization;

namespace Multiplayer.Common;

/// <summary>
/// What the server keeps to check a SCRAM proof: <c>scram-sha256$iterations$salt$StoredKey$ServerKey</c> (base64
/// parts). It holds no password and no salted password.
/// </summary>
public sealed class ScramVerifier
{
    public const int MaxTextLength = 160;

    public int Iterations { get; }
    public byte[] Salt { get; }
    public byte[] StoredKey { get; }
    public byte[] ServerKey { get; }

    public ScramVerifier(int iterations, byte[] salt, byte[] storedKey, byte[] serverKey)
    {
        Iterations = iterations;
        Salt = salt;
        StoredKey = storedKey;
        ServerKey = serverKey;
    }

    public static ScramVerifier FromSaltedPassword(int iterations, byte[] salt, byte[] saltedPassword) =>
        new(iterations, salt, Scram.StoredKey(Scram.ClientKey(saltedPassword)), Scram.ServerKey(saltedPassword));

    public static ScramVerifier Create(ICredentialHasher hasher, string password, byte[] salt, int iterations) =>
        FromSaltedPassword(iterations, salt, hasher.SaltedPassword(password, salt, iterations));

    public static byte[] NewSalt() => Scram.RandomBytes(PasswordHash.SaltBytes);

    public string Format() =>
        Scram.VerifierPrefix + "$" + Iterations.ToString(CultureInfo.InvariantCulture) + "$"
        + Convert.ToBase64String(Salt) + "$" + Convert.ToBase64String(StoredKey) + "$" + Convert.ToBase64String(ServerKey);

    public static bool TryParse(string? text, out ScramVerifier? verifier)
    {
        verifier = null;
        if (text == null || text.Length > MaxTextLength) return false;

        var parts = text.Split('$');
        if (parts.Length != 5 || parts[0] != Scram.VerifierPrefix) return false;
        if (!PasswordHash.TryParseCount(parts[1], out var count)) return false;
        if (!PasswordHash.TryDecodeBase64(parts[2], out var salt) || !PasswordHash.TryDecodeBase64(parts[3], out var storedKey)
            || !PasswordHash.TryDecodeBase64(parts[4], out var serverKey)) return false;

        if (salt.Length != PasswordHash.SaltBytes || storedKey.Length != Scram.KeyBytes
            || serverKey.Length != Scram.KeyBytes) return false;

        verifier = new ScramVerifier(count, salt, storedKey, serverKey);
        return true;
    }

    /// <summary>A verifier from the scram form, or from a <c>pbkdf2-sha256</c> hash, whose key is the salted password.</summary>
    public static bool TryFromStored(string? stored, out ScramVerifier? verifier)
    {
        if (TryParse(stored, out verifier)) return true;

        verifier = null;
        if (stored == null || !PasswordHash.TryParse(stored, out var iterations, out var salt, out var key)) return false;

        verifier = FromSaltedPassword(iterations, salt, key);
        return true;
    }

    /// <summary>The wire form of a new verifier: salt (16), StoredKey (32), ServerKey (32). The count is not in it.</summary>
    public byte[] ToBytes()
    {
        if (Salt is not { Length: PasswordHash.SaltBytes } || StoredKey is not { Length: Scram.KeyBytes }
            || ServerKey is not { Length: Scram.KeyBytes })
            throw new InvalidOperationException("The verifier does not have the sizes of the wire form.");

        var bytes = new byte[Scram.VerifierBytes];
        Buffer.BlockCopy(Salt, 0, bytes, 0, PasswordHash.SaltBytes);
        Buffer.BlockCopy(StoredKey, 0, bytes, PasswordHash.SaltBytes, Scram.KeyBytes);
        Buffer.BlockCopy(ServerKey, 0, bytes, PasswordHash.SaltBytes + Scram.KeyBytes, Scram.KeyBytes);
        return bytes;
    }

    /// <summary>
    /// The verifier of the 80 wire bytes at the given count, or null for another length or a count outside the
    /// PasswordHash bounds.
    /// </summary>
    public static ScramVerifier? FromBytes(byte[]? bytes, int iterations)
    {
        if (bytes is not { Length: Scram.VerifierBytes }) return null;
        if (iterations < PasswordHash.MinIterations || iterations > PasswordHash.MaxIterations) return null;

        var salt = new byte[PasswordHash.SaltBytes];
        var storedKey = new byte[Scram.KeyBytes];
        var serverKey = new byte[Scram.KeyBytes];
        Buffer.BlockCopy(bytes, 0, salt, 0, PasswordHash.SaltBytes);
        Buffer.BlockCopy(bytes, PasswordHash.SaltBytes, storedKey, 0, Scram.KeyBytes);
        Buffer.BlockCopy(bytes, PasswordHash.SaltBytes + Scram.KeyBytes, serverKey, 0, Scram.KeyBytes);
        return new ScramVerifier(iterations, salt, storedKey, serverKey);
    }

    /// <summary>True when the salted password gives this verifier's stored key.</summary>
    public bool Matches(byte[] saltedPassword) =>
        PasswordHash.FixedTimeEquals(Scram.StoredKey(Scram.ClientKey(saltedPassword)), StoredKey);

    public override string ToString() => "ScramVerifier(" + Iterations.ToString(CultureInfo.InvariantCulture) + ")";
}
