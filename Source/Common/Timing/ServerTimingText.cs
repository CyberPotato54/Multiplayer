using System.Globalization;

namespace Multiplayer.Common;

/// <summary>Formats the server's join point timing lines (L503, L504, L510).</summary>
public static class ServerTimingText
{
    public const string Written = "written", Failed = "failed", NotStored = "not stored";

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static string JoinPoint(int tick, string cause, string issuer, long uploadMs, long worldBytes,
        long writeMs, string result) =>
        $"Timing: join point at tick {N(tick)} ({cause}, issuer {issuer}): upload after {N(uploadMs)} ms, " +
        $"world bytes {N(worldBytes)}, write {N(writeMs)} ms ({result}).";

    public static string CommandLog(string trigger, long ms, int commands) =>
        $"Timing: command log ({trigger}) written in {N(ms)} ms, command count {N(commands)}.";

    public static string WorldForJoiner(string name, long ms, int bytes) =>
        $"Timing: world for {name} built in {N(ms)} ms, bytes {N(bytes)}.";

    public static string JoinPointRetry(string trigger, long ms, bool written) =>
        $"Timing: join point written again ({trigger}) in {N(ms)} ms ({(written ? Written : Failed)}).";

    public static string JoinPointAborted(int startTick, string cause, string issuer, long waitMs) =>
        $"Timing: join point started at tick {N(startTick)} ({cause}, issuer {issuer}) aborted after {N(waitMs)} ms " +
        "without an upload.";
}
