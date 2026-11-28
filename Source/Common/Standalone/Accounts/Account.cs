using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Multiplayer.Common;

public sealed record Account(string Key, string Name, string? Hash = null, string? PasswordSet = null,
    bool Admin = false, bool Banned = false, string? BanReason = null, string? Created = null,
    IReadOnlyList<string>? DeviceHashes = null)
{
    public bool HasPassword => Hash != null;

    // The generated ToString would print the password hash and the device hashes.
    public override string ToString() => $"Account {{ Name = {Name}, Hash = <redacted> }}";
    public IReadOnlyList<string> Devices => DeviceHashes ?? Array.Empty<string>();

    public static string KeyOf(string name) => name.ToLowerInvariant();

    // The same pattern as MultiplayerServer.UsernamePattern. Both end in \z, since $ also accepts a final line feed.
    public static readonly Regex NamePattern = new(@"^[a-zA-Z0-9_]+\z");

    public static bool IsValidName(string name) =>
        name.Length >= MultiplayerServer.MinUsernameLength && name.Length <= MultiplayerServer.MaxUsernameLength
        && NamePattern.IsMatch(name);
}

public enum SetPasswordStatus { Stored, Stale, NotStored }

public interface IAccountTable
{
    Account? Find(string key);

    /// <summary>The iteration count of every stored hash, for the fake verifier of a name without one. Empty when none.</summary>
    IReadOnlyList<int> IterationCounts { get; }

    /// <summary>
    /// Stores newVerifier, a ScramVerifier text, as the account's hash (and deviceHash, a DeviceKey.Hash text, when
    /// given). Stale: the account's hash is no longer expectedHash (null for a first login). NotStored: refused or the
    /// write failed.
    /// </summary>
    SetPasswordStatus SetPassword(string key, string spelling, string newVerifier, string? expectedHash,
        string? deviceHash);

    /// <summary>
    /// Stores deviceHash, a DeviceKey.Hash text. False when the account holds it already, or the write failed, or (with
    /// expectedHash) the account's hash is no longer expectedHash after the write re-read the file. Nothing is stored
    /// and no L143 is logged then.
    /// </summary>
    bool AddDevice(string key, string deviceHash, string? expectedHash = null);
}
