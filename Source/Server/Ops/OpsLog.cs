using System.Text;
using Multiplayer.Common;

namespace Multiplayer.Server.Ops;

/// <summary>The fault log of the operations code: rate limited lines that hold type names and frames only.</summary>
public sealed class OpsLog
{
    public static readonly TimeSpan FaultEvery = TimeSpan.FromMinutes(10);

    private readonly Func<DateTime> utcNow;
    private readonly object sync = new();
    private readonly Dictionary<string, DateTime> last = new();

    public OpsLog(Func<DateTime>? utcNow = null)
    {
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>"Type." then one line "  inner: Type" per inner exception, then the stack trace. No message text.</summary>
    public static string Describe(Exception e)
    {
        var sb = new StringBuilder();
        sb.Append(e.GetType().Name).Append('.');
        var inner = e.InnerException;
        var depth = 0;
        while (inner != null && depth++ < 16)
        {
            sb.Append('\n').Append("  inner: ").Append(inner.GetType().Name);
            inner = inner.InnerException;
        }

        if (e.StackTrace != null) sb.Append('\n').Append(e.StackTrace);
        return sb.ToString();
    }

    /// <summary>L326: the first of a name, then once per <see cref="FaultEvery"/>. Drops anything the sink throws.</summary>
    public void Fault(string name, Exception e)
    {
        try
        {
            if (Allow("fault:" + name, FaultEvery))
                ServerLog.Error($"Operations fault in {name}: {Describe(e)}");
        }
        catch
        {
            // A failing log sink must not end a thread or a handler.
        }
    }

    /// <summary>True the first time, then once per interval. A negative age (the clock moved back) counts as expired.</summary>
    public bool Allow(string key, TimeSpan every)
    {
        lock (sync)
        {
            var now = utcNow();
            if (last.TryGetValue(key, out var at))
            {
                var age = now - at;
                if (age >= TimeSpan.Zero && age < every) return false;
            }

            last[key] = now;
            return true;
        }
    }

    public Action Guard(string name, Action action) => () =>
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Fault(name, e);
        }
    };

    public Action<T> Guard<T>(string name, Action<T> action) => arg =>
    {
        try
        {
            action(arg);
        }
        catch (Exception e)
        {
            Fault(name, e);
        }
    };
}
