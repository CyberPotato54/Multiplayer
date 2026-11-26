using Multiplayer.Common;

namespace Tests;

/// Captures ServerLog.Detail lines: enables them and redirects the console, and restores both on Dispose.
public sealed class DetailCapture : IDisposable
{
    private readonly StringWriter writer = new();
    private readonly TextWriter previousOut;
    private readonly bool previousDetail;

    public DetailCapture()
    {
        previousOut = Console.Out;
        previousDetail = ServerLog.detailEnabled;
        Console.SetOut(writer);
        ServerLog.detailEnabled = true;
    }

    public IReadOnlyList<string> Lines =>
        writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();

    public void Dispose()
    {
        ServerLog.detailEnabled = previousDetail;
        Console.SetOut(previousOut);
    }
}
