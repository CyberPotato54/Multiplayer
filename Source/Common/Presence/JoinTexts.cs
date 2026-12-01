using System.Globalization;

namespace Multiplayer.Common.Presence;

/// <summary>The words of the loading and joining screen.</summary>
public static class JoinTexts
{
    public const string TakingAWhile = "This is taking a while. A big world can take a minute or more.";

    public const string StillWaiting =
        "Still waiting. Cancel and try again, or tell the owner (Make a report is in the Escape menu).";

    /// <summary>The first line while the server prepares the world. Seconds under 5 are not shown.</summary>
    public static string Waiting(int seconds) => seconds >= 5
        ? $"Waiting for the server to prepare the world ({seconds} s)."
        : "Waiting for the server to prepare the world.";

    public static string Downloading(long got, long total, int percent, int secondsLeft) =>
        $"Downloading the world: {Megabytes(got)} of {Megabytes(total)} MB ({percent}%)" +
        (secondsLeft > 0 ? $", about {secondsLeft} s left." : ".");

    public static string DownloadingSoFar(long got) => $"Downloading the world: {Megabytes(got)} MB so far.";

    public static string LastJoin(int seconds) => $"Your last join to this server took {seconds} s.";

    public static string CatchingUp(int done, int total, int percent) =>
        $"Catching up with the server: {done} of {total} ticks ({percent}%).";

    /// <summary>Megabytes of 1,000,000 bytes with one decimal and a point, in any culture.</summary>
    public static string Megabytes(long bytes) =>
        (bytes / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture);
}
