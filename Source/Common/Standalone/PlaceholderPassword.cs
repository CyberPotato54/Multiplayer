namespace Multiplayer.Common;

/// <summary>
/// deploy/settings.example.toml ships a fixed placeholder password, and anyone who has read the example knows it. A
/// server with that password refuses to start, and a reload to it changes nothing.
/// </summary>
public static class PlaceholderPassword
{
    public const string Value = "SET_ON_THE_SERVER";

    public const string StartRefusal =
        "settings.toml still has the example's placeholder password " + Value + ". Set password in settings.toml to a " +
        "password of your own, then start the server again.";

    public static SettingsProblem Problem =>
        new("settings.toml", null, null, "password", SettingsProblemKind.PlaceholderPassword);

    public static bool IsUsedBy(ServerSettings settings) => settings.hasPassword && settings.password == Value;
}
