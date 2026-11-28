using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Multiplayer.Common;

/// <summary>
/// The server password in settings.toml: either the plain <c>password</c> key or a <c>passwordVerifier</c>. This
/// class checks the pair, turns it into the verifier the login checks against, and words the start lines.
/// </summary>
public static class ServerPasswordSetting
{
    public const string PlainTextLine =
        "settings.toml holds the server password in plain text. Replace it with passwordVerifier (dotnet Server.dll --server-password).";

    public static readonly string WeakLine =
        "The server password is shorter than " + PasswordRules.MinLength +
        " characters or a common password. Choose a new one.";

    public const string PlaceholderLine =
        "The server password is still the example's placeholder. Choose a password of your own.";

    /// <summary>The start line and reload note for hasPassword on with neither key while accounts are off.</summary>
    public const string NoKeyLine =
        "settings.toml has hasPassword = true and no password or passwordVerifier. Every login is refused. " +
        "Set hasPassword = false or add passwordVerifier.";

    /// <summary>
    /// The refusal of every login on a server with hasPassword on, no key and accounts off. It is not a wrong
    /// password, so the game keeps its saved logins.
    /// </summary>
    public const string NoPasswordSetRefusal =
        "This server asks for a password but has none set, so it refuses every login. Tell the server's owner.";

    private const string SettingsName = "settings.toml";

    /// <summary>The refusal for both keys set or for a verifier that does not parse; null when the pair is usable.</summary>
    public static SettingsProblem? Check(ServerSettings flat)
    {
        if (flat.passwordVerifier.Length == 0) return null;

        if (flat.password.Length > 0)
            return new SettingsProblem(SettingsName, null, null, "passwordVerifier", SettingsProblemKind.PasswordAndVerifier);

        return ScramVerifier.TryParse(flat.passwordVerifier, out _)
            ? null
            : new SettingsProblem(SettingsName, null, null, "passwordVerifier", SettingsProblemKind.VerifierDoesNotParse);
    }

    /// <summary>
    /// The verifier the login checks against; null when the server has no password. A plain password is derived with the
    /// salt of the server secret, so the same password gives the same verifier at every start. Call <see cref="Check"/> first.
    /// </summary>
    public static ScramVerifier? Resolve(ServerSettings flat, LoginSecret secret, ICredentialHasher hasher,
        int iterations = PasswordHash.Iterations)
    {
        if (!flat.hasPassword) return null;

        if (flat.passwordVerifier.Length > 0)
            return ScramVerifier.TryParse(flat.passwordVerifier, out var parsed)
                ? parsed
                : throw new InvalidOperationException("passwordVerifier does not parse");

        if (flat.password.Length == 0) return null;

        return ScramVerifier.Create(hasher, flat.password, secret.PlainPasswordSalt(), iterations);
    }

    /// <summary>
    /// The login of a game hosted from the game. It gives the server a new secret for this session and derives the
    /// verifier of the host's password on a worker, because one derivation takes about 0.7 s on RimWorld's Mono. The
    /// task gives null for a game without a password. The server takes the verifier before its thread starts.
    /// </summary>
    public static Task<ScramVerifier?> ResolveForHostedGame(MultiplayerServer server, ICredentialHasher hasher,
        int iterations = PasswordHash.Iterations)
    {
        var secret = server.loginSecret = LoginSecret.CreateRandom();
        var settings = server.settings;
        return Task.Run(() => Resolve(settings, secret, hasher, iterations));
    }

    /// <summary>
    /// What the bootstrap configurator uploads: a copy of the settings whose server password is replaced by its
    /// verifier, with a random salt. Null, with the refusal, when the password breaks the rule. The input keeps its
    /// password. Without a password the copy is the settings as they are. The game calls this on a worker, since the
    /// derivation takes about 0.7 s on RimWorld's Mono.
    /// </summary>
    public static ServerSettings? UploadCopy(ServerSettings settings, ICredentialHasher hasher, out string? refusal,
        int iterations = PasswordHash.Iterations)
    {
        refusal = null;
        var copy = settings.Copy();
        if (!settings.hasPassword) return copy;

        refusal = CheckNew(settings.password);
        if (refusal != null) return null;

        copy.password = "";
        copy.passwordVerifier = ScramVerifier.Create(hasher, settings.password, ScramVerifier.NewSalt(), iterations).Format();
        return copy;
    }

    /// <summary>
    /// True when hasPassword is on and settings.toml holds neither password nor passwordVerifier. With accounts on this
    /// means no server password, as in v0.1.0; with accounts off every login is refused (<see cref="NoKeyLine"/>).
    /// </summary>
    public static bool HasNoKey(ServerSettings flat) =>
        flat.hasPassword && flat.password.Length == 0 && flat.passwordVerifier.Length == 0;

    /// <summary>The lines for the log at start and after a reload that changes the plain password.</summary>
    public static IReadOnlyList<string> StartLines(ServerSettings flat)
    {
        var lines = new List<string>();
        if (!flat.hasPassword || flat.password.Length == 0) return lines;

        lines.Add(PlainTextLine);
        if (PasswordRules.CheckServerPassword(flat.password) is PasswordCheck.TooShort or PasswordCheck.Common)
            lines.Add(WeakLine);
        return lines;
    }

    public static string RuleLine(PasswordCheck check) => check switch
    {
        PasswordCheck.TooShort => "The server password needs at least " + PasswordRules.MinLength + " characters.",
        PasswordCheck.TooLong => "The server password may have at most " + PasswordRules.ServerMaxLength + " characters.",
        PasswordCheck.ControlCharacter => "The server password may not contain control characters.",
        PasswordCheck.Common => "The server password is too common. Choose another one.",
        _ => throw new ArgumentOutOfRangeException(nameof(check))
    };

    /// <summary>Why a new server password may not be used; null when it may.</summary>
    public static string? CheckNew(string password)
    {
        if (password == PlaceholderPassword.Value) return PlaceholderLine;

        var check = PasswordRules.CheckServerPassword(password);
        return check == PasswordCheck.Ok ? null : RuleLine(check);
    }
}
