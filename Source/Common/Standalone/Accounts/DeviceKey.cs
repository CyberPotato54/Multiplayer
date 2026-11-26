using System;
using System.Security.Cryptography;
using System.Text;

namespace Multiplayer.Common;

/// <summary>A random key that a client keeps per server. The server stores only its hash.</summary>
public static class DeviceKey
{
    public const int Length = 22;

    public static string Create()
    {
        var bytes = new byte[16];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public static bool IsValid(string? key)
    {
        if (key == null || key.Length != Length) return false;
        foreach (var c in key)
        {
            var ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
            if (!ok) return false;
        }

        return true;
    }

    public static string Hash(string key)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(key)));
    }
}
