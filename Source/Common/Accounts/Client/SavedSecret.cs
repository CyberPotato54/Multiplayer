using System;
using System.Text;

namespace Multiplayer.Common.Accounts.Client;

/// <summary>
/// Encrypts the saved passwords and device keys of MpSavedLogins.xml for this user on this computer. The client uses
/// Windows DPAPI; the tests use a stand-in.
/// </summary>
public interface ISecretProtector
{
    /// <summary>The tag of the stored value, such as "dpapi1". Letters and digits only.</summary>
    string Tag { get; }

    /// <summary>Null when the data cannot be protected.</summary>
    byte[]? Protect(byte[] data);

    /// <summary>Null when the data cannot be unprotected, for example when another user or another PC made it.</summary>
    byte[]? Unprotect(byte[] data);
}

/// <summary>
/// The stored form of one saved secret. Version 2 of the file stores each value as "tag:payload": "dpapi1:" and
/// base64 for an encrypted value, "plain1:" and the text where no protector exists (Linux and macOS). Version 1 files
/// stored the text as it is.
/// </summary>
public static class SavedSecret
{
    public const string PlainTag = "plain1";

    /// <summary>The stored form of value. An empty value stays empty. Null when the protector failed.</summary>
    public static string? Encode(string value, ISecretProtector? protector)
    {
        if (value.Length == 0) return "";
        if (protector == null) return PlainTag + ":" + value;

        try
        {
            var data = protector.Protect(Encoding.UTF8.GetBytes(value));
            return data == null ? null : protector.Tag + ":" + Convert.ToBase64String(data);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The text of a version 2 value. Null when it cannot be read: an unknown tag, a protected value with no matching
    /// protector, or one the protector cannot unprotect. It never throws.
    /// </summary>
    public static string? Decode(string? stored, ISecretProtector? protector)
    {
        if (string.IsNullOrEmpty(stored)) return "";

        var colon = stored!.IndexOf(':');
        if (colon <= 0) return null;
        var tag = stored.Substring(0, colon);
        var payload = stored.Substring(colon + 1);

        if (tag == PlainTag) return payload;
        if (protector == null || tag != protector.Tag) return null;

        try
        {
            var data = protector.Unprotect(Convert.FromBase64String(payload));
            return data == null ? null : Encoding.UTF8.GetString(data);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
