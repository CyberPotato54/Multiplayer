using System;
using System.Globalization;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.Accounts.Client;

/// <summary>
/// The salted password a saved login keeps for one server's verifier: <c>scram1$iterations$salt$key</c> (base64
/// parts). It proves the password for that salt and count only and reveals nothing reusable elsewhere.
/// </summary>
public sealed record SavedKey(int Iterations, byte[] Salt, byte[] SaltedPassword)
{
    public const string Prefix = "scram1";

    /// <summary>A saved key's text is about 100 characters; anything much longer is not one.</summary>
    public const int MaxTextLength = 160;

    public string Format() =>
        Prefix + "$" + Iterations.ToString(CultureInfo.InvariantCulture) + "$" + Convert.ToBase64String(Salt) + "$"
        + Convert.ToBase64String(SaltedPassword);

    public static bool TryParse(string? text, out SavedKey? key)
    {
        key = null;
        if (text == null || text.Length > MaxTextLength) return false;

        var parts = text.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix) return false;
        if (!PasswordHash.TryParseCount(parts[1], out var count)) return false;
        if (!PasswordHash.TryDecodeBase64(parts[2], out var salt) || !PasswordHash.TryDecodeBase64(parts[3], out var sp))
            return false;
        if (salt.Length != PasswordHash.SaltBytes || sp.Length != Scram.KeyBytes) return false;

        key = new SavedKey(count, salt, sp);
        return true;
    }

    /// <summary>True when this key was derived for the set's salt and count, so it proves without a derivation.</summary>
    public bool Fits(LoginParams set) =>
        set.InBounds && set.iterations == Iterations && Salt is { Length: PasswordHash.SaltBytes }
        && PasswordHash.FixedTimeEquals(set.salt, Salt) && SaltedPassword is { Length: Scram.KeyBytes };

    public override string ToString() =>
        "SavedKey { Iterations = " + Iterations.ToString(CultureInfo.InvariantCulture) + ", key = <redacted> }";
}
