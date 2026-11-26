namespace Multiplayer.Harness;

public enum LaunchMode { Batch, Windowed }

/// One game instance to start: its data folder, name, optional server address and plan file.
public sealed record InstanceSpec(string Role, string DataDir, string Username, string? Connect, string PlanPath,
    LaunchMode Mode, IReadOnlyList<string>? ExtraArgs = null);

public sealed record LaunchProfile(string GameVersion, string Executable)
{
    /// G16, in this order: -batchmode -nographics (batch only), -savedatafolder, -logFile, -username, -connect (when
    /// the spec has an address), -mpharness, then the extra arguments.
    public IReadOnlyList<string> Arguments(InstanceSpec spec)
    {
        var args = new List<string>();
        if (spec.Mode == LaunchMode.Batch)
        {
            args.Add("-batchmode");
            args.Add("-nographics");
        }

        args.Add($"-savedatafolder={spec.DataDir}");
        args.Add("-logFile");
        args.Add(Path.Combine(spec.DataDir, "Player.log"));
        args.Add($"-username={spec.Username}");
        if (spec.Connect != null) args.Add($"-connect={spec.Connect}");
        args.Add($"-mpharness={spec.PlanPath}");
        if (spec.ExtraArgs != null) args.AddRange(spec.ExtraArgs);
        return args;
    }

    /// The game copy's executable: &lt;game dir&gt;\RimWorldWin64.exe.
    public static LaunchProfile For(RunLayout layout, string versionFolder, string versionLine) =>
        new(versionLine.Trim(), Path.Combine(layout.GameDir(versionFolder), "RimWorldWin64.exe"));
}
