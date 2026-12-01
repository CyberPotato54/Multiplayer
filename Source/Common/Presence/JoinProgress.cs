using System;

namespace Multiplayer.Common.Presence;

/// <summary>What the joining screen says at each step. Pure: the window passes the numbers it has.</summary>
public static class JoinProgress
{
    public const int ShowSecondsAfter = 5;
    public const int TakingAWhileAfter = 30;
    public const int StillWaitingAfter = 120;

    public static string WaitingText(int secondsWaited)
    {
        var text = JoinTexts.Waiting(secondsWaited);
        if (secondsWaited >= StillWaitingAfter) return text + "\n" + JoinTexts.StillWaiting;
        if (secondsWaited >= TakingAWhileAfter) return text + "\n" + JoinTexts.TakingAWhile;
        return text;
    }

    /// <summary>The download line. total 0 means the size is not known yet; bytesPerSecond 0 means no speed yet.</summary>
    public static string DownloadText(long got, long total, long bytesPerSecond)
    {
        if (got < 0) got = 0;
        if (total <= 0) return JoinTexts.DownloadingSoFar(got);

        var percent = (int)Math.Min(100L, got * 100L / total);
        var left = bytesPerSecond > 0 && total > got ? (int)Math.Min(int.MaxValue, (total - got) / bytesPerSecond) : 0;
        return JoinTexts.Downloading(got, total, percent, left);
    }

    public static string CatchUpText(int done, int total)
    {
        if (total < 1) total = 1;
        if (done < 0) done = 0;
        if (done > total) done = total;
        return JoinTexts.CatchingUp(done, total, (int)(done * 100L / total));
    }

    public static string Megabytes(long bytes) => JoinTexts.Megabytes(bytes);
}
