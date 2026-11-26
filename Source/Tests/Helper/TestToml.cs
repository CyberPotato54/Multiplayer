using System.Text;

namespace Tests;

public static class TestToml
{
    /// Writes dir/settings.toml (UTF-8 without BOM, LF) and returns its path.
    public static string Write(string dir, string text)
    {
        var path = Path.Combine(dir, "settings.toml");
        File.WriteAllText(path, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
        return path;
    }
}
