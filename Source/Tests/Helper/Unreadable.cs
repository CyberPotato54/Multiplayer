namespace Tests;

/// <summary>
/// Makes a file this process cannot read, until the result is disposed. "mode000" sets file mode 000, the case of a file
/// another user wrote by hand; where that leaves the file readable (Windows, or a process run as root) it falls back to
/// "locked": a handle that shares nothing is held open, so every other open of the file fails. Dispose restores the
/// mode or closes the handle.
/// </summary>
public static class Unreadable
{
    public static IDisposable Make(string path, string how)
    {
        if (how == "mode000" && !OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, UnixFileMode.None);
            if (!CanRead(path)) return new ModeBack(path, mode);
            File.SetUnixFileMode(path, mode);
        }

        var handle = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (CanRead(path))
        {
            handle.Dispose();
            throw new InvalidOperationException($"{path} stays readable under a handle that shares nothing");
        }
        return handle;
    }

    private static bool CanRead(string path)
    {
        try
        {
            File.ReadAllBytes(path);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private sealed class ModeBack(string path, UnixFileMode mode) : IDisposable
    {
        public void Dispose()
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, mode);
        }
    }
}
