namespace Multiplayer.Server.Modules;

public static class ServerFileMode
{
    /// <summary>Sets the mode of a file to 600 on Unix. On Windows it does nothing.</summary>
    public static void RestrictToOwner(string path)
    {
        if (OperatingSystem.IsWindows())
            return;

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
