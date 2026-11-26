using System;
using System.IO;

namespace Multiplayer.Common;

// Where the standalone server keeps settings.toml, save.zip and Saved/.
public static class ServerDataDir
{
    public const string EnvVar = "MP_SERVER_DATA";

    public static string Value { get; } = Resolve(Environment.GetEnvironmentVariable(EnvVar));

    // The install directory unless MP_SERVER_DATA names another one (a mounted volume in a container).
    public static string Resolve(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? AppContext.BaseDirectory : Path.GetFullPath(configured);
}
