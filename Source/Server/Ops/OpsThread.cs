namespace Multiplayer.Server.Ops;

/// <summary>Starts the background threads of the operations code, each inside a fault guard.</summary>
public static class OpsThread
{
    /// <summary>
    /// Background thread "ops-name". Calls step until stop is cancelled. A throw logs a fault and waits wait(n) on the
    /// stop handle (n counts the faults in a row, from 1); a normal return sets n back to 0. A throw after stop was
    /// cancelled ends the loop without a log line.
    /// </summary>
    public static Thread Start(string name, Action<CancellationToken> step, CancellationToken stop, OpsLog log,
        Func<int, TimeSpan>? wait = null)
    {
        wait ??= DefaultWait;
        var thread = new Thread(() =>
        {
            var faults = 0;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    step(stop);
                    faults = 0;
                }
                catch (Exception e)
                {
                    if (stop.IsCancellationRequested) return;
                    log.Fault(name, e);
                    faults++;
                    TimeSpan delay;
                    try
                    {
                        delay = wait(faults);
                    }
                    catch
                    {
                        delay = DefaultWait(faults);
                    }

                    if (delay > TimeSpan.Zero)
                    {
                        try
                        {
                            if (stop.WaitHandle.WaitOne(delay)) return;
                        }
                        catch (ObjectDisposedException)
                        {
                            return;
                        }
                    }
                }
            }
        })
        {
            IsBackground = true,
            Name = "ops-" + name
        };
        thread.Start();
        return thread;
    }

    /// <summary>5, 10, 20, 40, then 60 seconds.</summary>
    public static TimeSpan DefaultWait(int faultsInARow) => TimeSpan.FromSeconds(faultsInARow switch
    {
        <= 1 => 5,
        2 => 10,
        3 => 20,
        4 => 40,
        _ => 60
    });
}
