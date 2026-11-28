using Multiplayer.Common;
using Multiplayer.Server.Accounts;
using Multiplayer.Server.Ops;

namespace Multiplayer.Server.Modules;

/// <summary>The operations module. The phases forward to one <see cref="OpsRuntime"/>; BeforeLoad stays empty.</summary>
public static class OpsModule
{
    public static void BeforeLoad(ServerHost host) { }

    private static OpsRuntime? runtime;
    private static bool started;

    public static void AfterLoad(ServerHost host)
    {
        host.Server.timings = new ServerTimings();
        runtime = new OpsRuntime(host.Server, host.DataDir,
            ControlListener.ResolvePath(host.DataDir, Environment.GetEnvironmentVariable(ControlListener.EnvVar)));
        started = false;
        runtime.AfterLoad();
    }

    /// <summary>Acts only for a running server. F0's module test servers leave running false.</summary>
    public static void Started(ServerHost host)
    {
        if (runtime == null || !host.Server.running) return;
        started = true;
        runtime.Started();
    }

    /// <summary>Acts only when Started acted, then clears the runtime.</summary>
    public static void Stopped(ServerHost host)
    {
        var current = runtime;
        var didStart = started;
        runtime = null;
        started = false;
        if (current != null && didStart) current.Stopped();
    }

    /// <summary>Runs a command line client mode (for example a control or health call) and returns true when it did.</summary>
    public static bool TryRunClient(string[] args)
    {
        if (ServerPasswordCommand.Handles(args))
        {
            Environment.ExitCode = ServerPasswordCommand.Run(args,
                Console.IsInputRedirected ? Console.In : new TerminalLineReader(Console.Error), Console.Out,
                Console.Error, NativePbkdf2Hasher.Instance);
            return true;
        }

        if (!ControlClient.Handles(args)) return false;
        Environment.ExitCode = ControlClient.Run(args,
            ControlListener.ResolvePath(ServerDataDir.Value, Environment.GetEnvironmentVariable(ControlListener.EnvVar)),
            Console.Out, Console.Error);
        return true;
    }
}
