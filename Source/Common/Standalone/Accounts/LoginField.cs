namespace Multiplayer.Common;

public enum LoginFieldKind { Plain, Set, Change, Key, NotUnderstood }

/// <summary>
/// The password field of the login packet. A field without a line feed is a plain password. A field with line feeds
/// is a form: set (server password, new password, optional device key), change (current password, new password,
/// optional device key) or key (device key, password). Per kind, <c>Plain</c>: <c>Proof</c> and <c>ServerProof</c>
/// both hold the text. <c>Key</c>: both hold the password. <c>Set</c>: both hold the server password and
/// <c>NewPassword</c> the new one. <c>Change</c>: <c>Proof</c> holds the current password, <c>ServerProof</c> is empty
/// (a change form is never a guess at the server password) and <c>NewPassword</c> the new one.
/// </summary>
public readonly record struct LoginField(LoginFieldKind Kind, string Proof, string ServerProof, string NewPassword,
    string? DeviceKey)
{
    // The generated ToString would print the password, the proof and the device key.
    public override string ToString() => $"LoginField {{ Kind = {Kind}, Proof = <redacted> }}";

    private static LoginField NotUnderstood => new(LoginFieldKind.NotUnderstood, "", "", "", null);

    public static LoginField Parse(string? field)
    {
        if (field == null) return new LoginField(LoginFieldKind.Plain, "", "", "", null);
        if (field.IndexOf('\n') < 0) return new LoginField(LoginFieldKind.Plain, field, field, "", null);

        var lines = field.Split('\n');
        switch (lines[0])
        {
            case "set":
                if (lines.Length != 3 && lines.Length != 4) return NotUnderstood;
                if (lines.Length == 4 && !Multiplayer.Common.DeviceKey.IsValid(lines[3])) return NotUnderstood;
                return new LoginField(LoginFieldKind.Set, lines[1], lines[1], lines[2],
                    lines.Length == 4 ? lines[3] : null);
            case "change":
                if (lines.Length != 3 && lines.Length != 4) return NotUnderstood;
                if (lines.Length == 4 && !Multiplayer.Common.DeviceKey.IsValid(lines[3])) return NotUnderstood;
                return new LoginField(LoginFieldKind.Change, lines[1], "", lines[2],
                    lines.Length == 4 ? lines[3] : null);
            case "key":
                if (lines.Length != 3 || !Multiplayer.Common.DeviceKey.IsValid(lines[1])) return NotUnderstood;
                return new LoginField(LoginFieldKind.Key, lines[2], lines[2], "", lines[1]);
            default:
                return NotUnderstood;
        }
    }

    /// <summary>What a server without accounts compares: a key form's third line, any other field unchanged.</summary>
    public static string PlainPasswordOf(string? field)
    {
        if (field == null) return "";
        var parsed = Parse(field);
        return parsed.Kind == LoginFieldKind.Key ? parsed.Proof : field;
    }

    public static string BuildPlain(string password) => password;

    public static string BuildKey(string deviceKey, string password) => "key\n" + deviceKey + "\n" + password;

    public static string BuildSet(string serverPassword, string newPassword, string? deviceKey) =>
        "set\n" + serverPassword + "\n" + newPassword + (deviceKey != null ? "\n" + deviceKey : "");

    public static string BuildChange(string current, string newPassword, string? deviceKey) =>
        "change\n" + current + "\n" + newPassword + (deviceKey != null ? "\n" + deviceKey : "");
}
