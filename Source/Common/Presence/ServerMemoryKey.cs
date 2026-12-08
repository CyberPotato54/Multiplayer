using System.Security.Cryptography;
using System.Text;

namespace Multiplayer.Common.Presence;

/// <summary>The file name of one server and account in the player's cache: a hash, so neither input is readable from it.</summary>
public static class ServerMemoryKey
{
    /// <summary>
    /// The connect text is taken in its canonical form first, so an IPv6 server has one key whether its text has brackets
    /// or not (an IPv6 player's memory file restarts fresh once after 0.1.2). Every other text keeps its key.
    /// </summary>
    public static string Of(string connect, string username)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(ConnectionText.Canonical(connect) + "\n" + username));
        var sb = new StringBuilder(12);
        for (var i = 0; i < 6; i++) sb.Append(hash[i].ToString("x2"));
        return sb.ToString();
    }
}
