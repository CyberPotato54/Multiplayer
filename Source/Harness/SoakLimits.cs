using System.Globalization;

namespace Multiplayer.Harness;

/// <summary>The soak's stop rule for disk (solo sessions plan, section 9.2): a run folder over 20 GB, or less than
/// 50 GB free on the drive of the run folder, ends the run as stopped. The rig looks once a minute, and only in a run that
/// needs the owner window.</summary>
public static class SoakLimits
{
    private const long Gb = 1L << 30;

    public const long RunFolderMaxBytes = 20 * Gb;
    public const long FreeMinBytes = 50 * Gb;

    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

    private static string Gigabytes(long bytes) => ((double)bytes / Gb).ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>A text for the first limit the sizes break, else null.</summary>
    public static string? DiskStop(long runFolderBytes, long freeBytes, string drive)
    {
        if (runFolderBytes > RunFolderMaxBytes)
            return $"the run folder holds {Gigabytes(runFolderBytes)} GB (limit {RunFolderMaxBytes / Gb} GB)";
        if (freeBytes < FreeMinBytes)
            return $"{Gigabytes(freeBytes)} GB free on {drive} (limit {FreeMinBytes / Gb} GB)";
        return null;
    }
}
