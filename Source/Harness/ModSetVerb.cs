namespace Multiplayer.Harness;

/// The modset verb (A146): `modset import <name>` copies the mods of modsets\<name>\modset.txt into the harness root
/// and records their manifests; `modset check <name>` verifies the copies against the manifests. A run reads the copies
/// and never the Workshop folder.
public static class ModSetVerb
{
    public const string Usage = "modset import <name> [--workshop <dir>] | modset check <name>";

    public static int Execute(HarnessArgs args, TextWriter output)
    {
        var unknown = args.UnknownFlags(Array.Empty<string>());
        if (unknown.Count > 0) return UsageError(output, $"unknown flag: --{unknown[0]}");
        if (args.Positional.Count != 2 || args.Positional[0] is not ("import" or "check"))
            return UsageError(output, "modset needs import or check and one name");

        var action = args.Positional[0];
        var name = args.Positional[1];
        if (action == "check" && args.Option("workshop") != null)
            return UsageError(output, "--workshop belongs to import");
        var layout = new RunLayout(args.Root);
        try
        {
            if (action == "check")
            {
                var set = ModSetStore.Load(layout, name);
                output.WriteLine($"modset {name}: {set.Mods.Count} mods match their manifests, hash {set.Hash}");
                return ExitCodes.Pass;
            }

            // The copies are what a run reads, so no run may hold the root while they change.
            using var runLock = RunLock.TryAcquire(layout.LockPath);
            if (runLock == null)
            {
                output.WriteLine($"refused: {layout.LockPath} is held by a running harness");
                return ExitCodes.Refused;
            }

            var workshop = args.Option("workshop") ?? DefaultWorkshop(layout);
            foreach (var line in ModSetStore.Import(layout, name, workshop))
                output.WriteLine(line);
            return ExitCodes.Pass;
        }
        catch (HarnessConfigException e)
        {
            output.WriteLine($"harness.toml: {e.Message}");
            return ExitCodes.Error;
        }
        catch (ModSetException e)
        {
            output.WriteLine($"refused: {e.Message}");
            return ExitCodes.Refused;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"modset {name}: {e.Message}");
            return ExitCodes.Error;
        }
    }

    /// The Workshop folder of the library that holds harness.toml's steamGame (its default when the file is missing).
    public static string DefaultWorkshop(RunLayout layout) =>
        ModSetStore.WorkshopFor((HarnessConfig.Load(layout.ConfigPath) ?? HarnessConfig.Parse("")).SteamGame);

    private static int UsageError(TextWriter output, string message)
    {
        output.WriteLine($"usage: mp-harness {Usage} [--root <dir>]");
        output.WriteLine(message);
        return ExitCodes.Error;
    }
}
