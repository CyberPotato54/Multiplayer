using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Multiplayer.Common;

/// <summary>
/// The stored form of a password: <c>pbkdf2-sha256$iterations$salt$key</c> (PBKDF2 with HMAC-SHA256, base64 parts).
/// The managed derivation here is the reference and the fallback; the server hashes with its native hasher.
/// </summary>
public static class PasswordHash
{
    public const string Prefix = "pbkdf2-sha256";
    public const int Iterations = 300000, MinIterations = 50000, MaxIterations = 1000000, SaltBytes = 16, KeyBytes = 32;

    public static string Create(string password, int iterations = Iterations)
    {
        var salt = new byte[SaltBytes];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
        return Format(iterations, salt, Derive(Encoding.UTF8.GetBytes(password), salt, iterations));
    }

    public static bool TryParse(string? text, out int iterations, out byte[] salt, out byte[] key)
    {
        iterations = 0;
        salt = Array.Empty<byte>();
        key = Array.Empty<byte>();
        if (text == null) return false;

        var parts = text.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix) return false;
        if (parts[1].Length == 0 || parts[1].Length > 7) return false;
        foreach (var c in parts[1])
            if (c < '0' || c > '9') return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count < MinIterations || count > MaxIterations) return false;

        byte[] s, k;
        try
        {
            s = Convert.FromBase64String(parts[2]);
            k = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (s.Length != SaltBytes || k.Length != KeyBytes) return false;
        iterations = count;
        salt = s;
        key = k;
        return true;
    }

    /// <summary>The iteration count of a hash, or 0 when it does not parse.</summary>
    public static int IterationsOf(string hash) => TryParse(hash, out var n, out _, out _) ? n : 0;

    public static bool Verify(string password, string hash)
    {
        if (!TryParse(hash, out var n, out var salt, out var key)) return false;
        return FixedTimeEquals(Derive(Encoding.UTF8.GetBytes(password), salt, n), key);
    }

    /// <summary>A hash with a zero salt and a zero key: it parses with the given count and matches nothing.</summary>
    public static string DummyHash(int iterations) =>
        Format(iterations, new byte[SaltBytes], new byte[KeyBytes]);

    public static string Format(int iterations, byte[] salt, byte[] key) =>
        Prefix + "$" + iterations.ToString(CultureInfo.InvariantCulture) + "$"
        + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(key);

    public static bool FixedTimeEquals(byte[] a, byte[] b)
    {
        var diff = a.Length ^ b.Length;
        var length = Math.Max(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            diff |= x ^ y;
        }

        return diff == 0;
    }

    public static bool FixedTimeEquals(string a, string b) =>
        FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    internal static byte[] Derive(byte[] password, byte[] salt, int iterations)
    {
        using var hmac = new HMACSHA256(password);
        var first = new byte[salt.Length + 4];
        Buffer.BlockCopy(salt, 0, first, 0, salt.Length);
        first[first.Length - 1] = 1; // block index 1, big-endian
        var u = hmac.ComputeHash(first);
        var result = (byte[])u.Clone();
        for (var i = 1; i < iterations; i++)
        {
            u = hmac.ComputeHash(u);
            for (var j = 0; j < result.Length; j++) result[j] ^= u[j];
        }

        return result;
    }
}

/// <summary>The seam through which the server hashes passwords. The server passes its native implementation.</summary>
public interface ICredentialHasher
{
    /// <summary>A new hash at <see cref="PasswordHash.Iterations"/>.</summary>
    string Create(string password);

    /// <summary>One derivation at the hash's own count.</summary>
    bool Verify(string password, string hash);

    /// <summary>A throwaway derivation of that many iterations, with no result.</summary>
    void Spend(int iterations);
}

/// <summary>The managed hasher that Common's own tests use.</summary>
public sealed class Pbkdf2Hasher : ICredentialHasher
{
    public static readonly Pbkdf2Hasher Instance = new();

    public string Create(string password) => PasswordHash.Create(password);

    public bool Verify(string password, string hash) => PasswordHash.Verify(password, hash);

    public void Spend(int iterations) =>
        PasswordHash.Derive(new byte[] { 1 }, new byte[PasswordHash.SaltBytes], iterations);
}
