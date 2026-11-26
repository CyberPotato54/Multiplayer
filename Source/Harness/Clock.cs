namespace Multiplayer.Harness;

/// The only way the rig waits (G33). Tests drive a fake that advances on every sleep.
public interface IClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    void Sleep(TimeSpan duration);
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => DateTime.Now;
    public void Sleep(TimeSpan duration) => Thread.Sleep(duration);
}
