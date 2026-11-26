using System;
using System.Collections.Generic;
using System.IO;

namespace Multiplayer.Common;

public static class CommonPasswords
{
    private static readonly Lazy<HashSet<string>> List = new(Load);

    internal static int Count => List.Value.Count;

    internal static IEnumerable<string> Entries => List.Value;

    public static bool IsCommon(string password)
    {
        if (password.Length >= 2)
        {
            var repeated = true;
            for (var i = 1; i < password.Length && repeated; i++) repeated = password[i] == password[0];
            if (repeated) return true;
        }

        return List.Value.Contains(password.ToLowerInvariant());
    }

    private static HashSet<string> Load()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        using var stream = typeof(CommonPasswords).Assembly.GetManifestResourceStream("common-passwords.txt");
        if (stream == null) return set;
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            set.Add(line);
        }

        return set;
    }
}
