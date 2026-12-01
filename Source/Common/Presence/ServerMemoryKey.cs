using System.Security.Cryptography;
using System.Text;

namespace Multiplayer.Common.Presence;

/// <summary>The file name of one server and account in the player's cache: a hash, so neither input is readable from it.</summary>
public static class ServerMemoryKey
{
    public static string Of(string connect, string username)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(connect + "\n" + username));
        var sb = new StringBuilder(12);
        for (var i = 0; i < 6; i++) sb.Append(hash[i].ToString("x2"));
        return sb.ToString();
    }
}
