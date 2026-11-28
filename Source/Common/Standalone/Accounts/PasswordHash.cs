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
        if (!TryParseCount(parts[1], out var count)) return false;
        if (!TryDecodeBase64(parts[2], out var s) || !TryDecodeBase64(parts[3], out var k)) return false;

        if (s.Length != SaltBytes || k.Length != KeyBytes) return false;
        iterations = count;
        salt = s;
        key = k;
        return true;
    }

    /// <summary>An iteration count in digits only, within the minimum and maximum. Both stored formats use this.</summary>
    internal static bool TryParseCount(string text, out int count)
    {
        count = 0;
        if (text.Length == 0 || text.Length > 7) return false;
        foreach (var c in text)
            if (c < '0' || c > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count)
               && count >= MinIterations && count <= MaxIterations;
    }

    internal static bool TryDecodeBase64(string text, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromBase64String(text);
            return true;
        }
        catch (FormatException)
        {
            bytes = Array.Empty<byte>();
            return false;
        }
    }

    public static bool Verify(string password, string hash)
    {
        if (!TryParse(hash, out var n, out var salt, out var key)) return false;
        return FixedTimeEquals(Derive(Encoding.UTF8.GetBytes(password), salt, n), key);
    }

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

/// <summary>The seam through which a password is derived. The server passes its native implementation.</summary>
public interface ICredentialHasher
{
    /// <summary>PBKDF2 with HMAC-SHA256 over the UTF-8 bytes of the password: the 32-byte salted password of SCRAM.</summary>
    byte[] SaltedPassword(string password, byte[] salt, int iterations);
}

/// <summary>The managed hasher: the game's, and the one Common's own tests use.</summary>
public sealed class Pbkdf2Hasher : ICredentialHasher
{
    public static readonly Pbkdf2Hasher Instance = new();

    public byte[] SaltedPassword(string password, byte[] salt, int iterations) =>
        Scram.SaltedPassword(password, salt, iterations);
}
