using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Multiplayer.Harness;

public interface IChildProcess : IDisposable
{
    int Id { get; }
    string ImagePath { get; }
    DateTime StartTimeUtc { get; }
    bool HasExited { get; }
    int? ExitCode { get; }

    /// (text, isError); raised on reader threads.
    event Action<string, bool>? OutputLine;

    /// Writes one line to stdin.
    void WriteLine(string line);

    /// Sets the priority class by name; an affinity of 0 leaves the affinity alone.
    void Apply(string priority, long affinity);

    bool WaitForExit(TimeSpan timeout);

    /// Ends the whole tree of this handle's process.
    void Kill();
}

public interface IProcessRunner
{
    IChildProcess Start(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> env,
        string? workingDir);
}

public sealed class ProcessRunner : IProcessRunner
{
    private readonly Func<Process, string?> readImage;

    public ProcessRunner() : this(ReadImage)
    {
    }

    /// readImage answers the image path the OS reports for a process, or null while it reports none. A test passes
    /// its own to play a child whose image is not readable yet.
    public ProcessRunner(Func<Process, string?> readImage) => this.readImage = readImage;

    /// The image path the OS reports for the process now, or null while it reports none. On Linux a Process object
    /// keeps the module list of its first read, an empty list too, so each call first drops what the object holds.
    public static string? ReadImage(Process process)
    {
        process.Refresh();
        return ProcessImage.Read(process);
    }

    /// D8: the names removed from the child's inherited environment, chosen by the exe kind. A file name that ends
    /// Server.exe or Server is a server; any other is the game.
    public static IReadOnlyList<string> RemoveList(string exe)
    {
        var name = Path.GetFileName(exe);
        var isServer = name.EndsWith("Server.exe", StringComparison.OrdinalIgnoreCase)
                       || name.EndsWith("Server", StringComparison.OrdinalIgnoreCase);
        return isServer ? new[] { "MP_RESTORE", "MP_CTL_SOCKET" } : new[] { "MultiplayerRestartConnect" };
    }

    public IChildProcess Start(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> env,
        string? workingDir)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        if (workingDir != null) info.WorkingDirectory = workingDir;
        foreach (var name in RemoveList(exe)) info.Environment.Remove(name);
        foreach (var pair in env) info.Environment[pair.Key] = pair.Value;

        var process = Process.Start(info) ?? throw new InvalidOperationException($"could not start {exe}");
        return new SystemChild(process, exe, readImage);
    }

    private sealed class SystemChild : IChildProcess
    {
        private const int PendingCap = 1000;

        private readonly Process process;
        private readonly object gate = new();
        private Action<string, bool>? handlers;
        private List<(string Text, bool IsError)>? pending = new();

        public SystemChild(Process process, string startedPath, Func<Process, string?> readImage)
        {
            this.process = process;
            Id = process.Id;
            StartTimeUtc = ProcessImage.StartUtc(process) ?? DateTime.UtcNow;
            process.StandardInput.AutoFlush = true;
            process.OutputDataReceived += (_, e) => { if (e.Data != null) Raise(e.Data, false); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) Raise(e.Data, true); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            // Last, so the start time is taken at the start and the child's output is read while the image is awaited.
            ImagePath = StartedImage.Wait(() => readImage(process), () => HasExited, new SystemClock(),
                StartedImage.Timeout, StartedImage.Poll) ?? startedPath;
        }

        public int Id { get; }
        public string ImagePath { get; }
        public DateTime StartTimeUtc { get; }

        public bool HasExited
        {
            get
            {
                try { return process.HasExited; }
                catch (InvalidOperationException) { return true; }
            }
        }

        public int? ExitCode => HasExited ? process.ExitCode : null;

        /// Lines that arrive before the first subscriber are held (up to a cap) and given to it on subscription, so
        /// a role that discards its output never fills the pipe and a server loses none of its first lines.
        public event Action<string, bool>? OutputLine
        {
            add
            {
                List<(string Text, bool IsError)>? flush;
                lock (gate)
                {
                    handlers += value;
                    flush = pending;
                    pending = null;
                }

                if (flush != null && value != null)
                    foreach (var (text, isError) in flush)
                        value(text, isError);
            }
            remove
            {
                lock (gate) handlers -= value;
            }
        }

        private void Raise(string text, bool isError)
        {
            Action<string, bool>? target;
            lock (gate)
            {
                if (pending != null)
                {
                    if (pending.Count < PendingCap) pending.Add((text, isError));
                    return;
                }

                target = handlers;
            }

            target?.Invoke(text, isError);
        }

        public void WriteLine(string line) => process.StandardInput.WriteLine(line);

        public void Apply(string priority, long affinity)
        {
            var priorityClass = Enum.Parse<ProcessPriorityClass>(priority, true);
            try
            {
                process.PriorityClass = priorityClass;
                if (affinity != 0) process.ProcessorAffinity = (IntPtr)affinity;
            }
            catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException
                                          or Win32Exception)
            {
                // The process ended already, or the platform refuses the change; the run goes on unpinned.
            }
        }

        public bool WaitForExit(TimeSpan timeout) => process.WaitForExit(timeout);

        public void Kill()
        {
            try { process.Kill(true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }

        public void Dispose() => process.Dispose();
    }
}

/// The image of a process the harness has just started. For a moment after a start the OS reports no image. On Linux
/// Process.Start returns once the child is past exec, and /proc/<pid>/maps lists the new binary a little later; until
/// then Process.MainModule is null (A204, CI run 225). A pid row written in that moment held the started path in
/// place of the resolved one, and a live read in that moment had no image, so Cleaner.Clean answered "image differs"
/// for the run's own child. Off Windows Start waits here, so the row and every later read see the resolved image.
/// Cleaner.Clean names a process with no readable image "image unreadable".
public static class StartedImage
{
    /// The longest Start waits for the image on this OS. A child that never shows one keeps the path it was started by.
    public static TimeSpan Timeout => TimeoutOn(OperatingSystem.IsWindows());

    /// On Windows Start reads the image once, as it did before A204. There the runtime retries the read itself and a
    /// Process object keeps no list, and a pid row written later would leave a starting game unlisted for another
    /// run's foreign game look (Guard.ForeignOf), which takes an unlisted game with no readable image as foreign.
    public static TimeSpan TimeoutOn(bool windows) => windows ? TimeSpan.Zero : TimeSpan.FromSeconds(5);

    /// The sleep between two reads of the image.
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(1);

    /// Reads until read answers an image. Gives up with null when the process has exited or timeout has passed
    /// since the first read. Sleeps poll between two reads.
    public static string? Wait(Func<string?> read, Func<bool> hasExited, IClock clock, TimeSpan timeout,
        TimeSpan poll)
    {
        var deadline = clock.UtcNow + timeout;
        while (true)
        {
            var image = read();
            if (image != null) return image;
            if (hasExited() || clock.UtcNow >= deadline) return null;
            clock.Sleep(poll);
        }
    }
}

internal static class ProcessImage
{
    /// The path the OS resolved for the process (on Ubuntu /bin/sleep reads /usr/bin/sleep), or null.
    public static string? Read(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            return null;
        }
    }

    public static DateTime? StartUtc(Process process)
    {
        try { return process.StartTime.ToUniversalTime(); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            return null;
        }
    }
}

public sealed record ProcessInfo(int Id, string Name, string? ImagePath, DateTime? StartTimeUtc);

/// The one rule for comparing a process name: ignores case and a trailing ".exe" on either side, so the configured
/// "artemis.exe" and the listed "artemis" are the same name and "RimWorldWin64x" is not "RimWorldWin64".
public static class ProcessNames
{
    public static bool Same(string asked, string actual) =>
        string.Equals(Strip(asked), Strip(actual), StringComparison.OrdinalIgnoreCase);

    private static string Strip(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
}

/// Reads of the live process table. No call reads every process image: a check names the processes it wants (A68,
/// where reading all 335 images took 3,238 ms and reading the game's took 5 ms).
public interface IProcessTable
{
    /// The live processes whose name equals name (ignoring case and a trailing ".exe" on the argument), each with its
    /// image path and start time when readable.
    IReadOnlyList<ProcessInfo> Named(string name);

    /// The live process with this id, with its image path and start time when readable; null when none runs.
    ProcessInfo? ById(int id);

    bool Kill(int id);
}

public sealed class SystemProcessTable : IProcessTable
{
    public IReadOnlyList<ProcessInfo> Named(string name)
    {
        // The name comes from the system process list; the image and start time are opened only for a match.
        return Collect(Process.GetProcesses(), process => ProcessNames.Same(name, process.ProcessName)
            ? new ProcessInfo(process.Id, process.ProcessName, ProcessImage.Read(process), ProcessImage.StartUtc(process))
            : null);
    }

    /// Disposes each process and keeps what read returns for it. A process that ends while read runs
    /// (InvalidOperationException) is skipped, and read returns null for one to leave out.
    public static IReadOnlyList<ProcessInfo> Collect(IEnumerable<Process> processes, Func<Process, ProcessInfo?> read)
    {
        var list = new List<ProcessInfo>();
        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    var info = read(process);
                    if (info != null) list.Add(info);
                }
                catch (InvalidOperationException)
                {
                    // Ended while it was read.
                }
            }
        }

        return list;
    }

    public ProcessInfo? ById(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return new ProcessInfo(process.Id, process.ProcessName, ProcessImage.Read(process),
                ProcessImage.StartUtc(process));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public bool Kill(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            process.Kill(true);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}
