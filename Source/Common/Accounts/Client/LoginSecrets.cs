namespace Multiplayer.Common.Accounts.Client;

/// <summary>
/// What the game may prove a login with. Password is the typed own password (or the server password on a server
/// without accounts), Saved the key of a saved login, ServerPassword the typed server password of a set-up,
/// NewPassword the password a set-up or change makes, DeviceKey this device's key for the server. None of them is sent.
/// </summary>
public sealed record LoginSecrets(
    string? Password = null,
    SavedKey? Saved = null,
    string? ServerPassword = null,
    string? NewPassword = null,
    string? DeviceKey = null)
{
    public override string ToString() =>
        "LoginSecrets { Password = " + Shown(Password) + ", Saved = " + Shown(Saved) + ", ServerPassword = "
        + Shown(ServerPassword) + ", NewPassword = " + Shown(NewPassword) + ", DeviceKey = " + Shown(DeviceKey) + " }";

    private static string Shown(object? value) => value == null ? "null" : "<redacted>";
}
