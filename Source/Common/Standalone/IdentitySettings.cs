using System;
using System.Collections.Generic;

namespace Multiplayer.Common;

public enum FactionMemoryMode { Off, Remember, Owned }

/// <summary>The [identity] and [join] tables of settings.toml.</summary>
public sealed class IdentitySettings
{
    public const int DefaultMaxAccounts = 32, MinMaxAccounts = 1, MaxMaxAccounts = 256;
    public const int MaxJoinMessageLines = 5, MaxJoinMessageLineLength = 200;
    public const int MaxServerPasswordWithAccounts = 127;

    public static readonly IdentitySettings Default = new();

    public bool Accounts { get; init; }

    /// <summary>The [identity] table exists in the file.</summary>
    public bool TablePresent { get; init; }

    public int MaxAccounts { get; init; } = DefaultMaxAccounts;
    public FactionMemoryMode Factions { get; init; } = FactionMemoryMode.Off;
    public IReadOnlyList<string> JoinMessage { get; init; } = Array.Empty<string>();

    /// <summary>L142's condition.</summary>
    public bool OwnedWithoutAccounts => !Accounts && Factions == FactionMemoryMode.Owned;

    public static IdentitySettings Read(TomlTables t)
    {
        if (!t.HasTable("identity") && !t.HasTable("join")) return Default;

        var identity = t.Table("identity");
        var join = t.Table("join");
        return new IdentitySettings
        {
            TablePresent = t.HasTable("identity"),
            Accounts = identity.Bool("accounts", false),
            MaxAccounts = identity.Int("maxAccounts", DefaultMaxAccounts, MinMaxAccounts, MaxMaxAccounts),
            Factions = identity.Enum("factions", FactionMemoryMode.Off),
            JoinMessage = join.Strings("message", MaxJoinMessageLines, MaxJoinMessageLineLength),
        };
    }

    /// <summary>The rule that spans the flat keys: with accounts on, the server password must fit the login field.</summary>
    public SettingsProblem? CheckAgainst(ServerSettings flat) =>
        Accounts && flat.hasPassword && flat.password.Length > MaxServerPasswordWithAccounts
            ? new SettingsProblem("settings.toml", null, null, "password",
                SettingsProblemKind.ServerPasswordTooLongForAccounts)
            : null;
}
