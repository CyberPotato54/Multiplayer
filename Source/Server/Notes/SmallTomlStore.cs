using System.Text;
using Multiplayer.Common;
using Tomlyn;
using Tomlyn.Model;

namespace Multiplayer.Server.Notes;

/// <summary>
/// The file handling of a small private toml file in the data directory (discord.toml, social.toml,
/// status-message.toml), in a form that the social stores share. The owner of the store builds the table to write
/// and applies a parsed table; this class does the rest: the size caps, the countdown, the atomic write at mode 600,
/// and the set-aside of a damaged file. A missing or damaged file never stops the server: the store starts empty.
/// The log lines name the file and never its content.
/// </summary>
public sealed class SmallTomlStore
{
    public const int WriteSeconds = 10;

    private readonly string path;
    private readonly string fileName;
    private readonly string logPrefix;
    private readonly Func<TomlTable> build;
    private readonly Action<TomlTable> apply;
    private readonly Func<bool>? shrink;
    private readonly Action? reset;
    private bool tooLargeLogged;
    private int writeCountdown;
    private bool dirty;
    private bool writesBlocked;

    /// <param name="path">The file.</param>
    /// <param name="maxBytes">The largest file the store writes; it reads up to twice that.</param>
    /// <param name="version">The value of the "version" key; another value on load sets the file aside.</param>
    /// <param name="build">The table to write, without the version key.</param>
    /// <param name="apply">Takes the parsed table (version included); throws FormatException for a bad value.</param>
    /// <param name="shrink">
    /// Drops the oldest item and returns true, or returns false when there is nothing left to drop. Called while the
    /// text is over maxBytes.
    /// </param>
    /// <param name="reset">
    /// Empties the owner's memory. Called when a file is set aside, so a table that was applied only in part leaves
    /// nothing behind.
    /// </param>
    public SmallTomlStore(string path, int maxBytes, int version, Func<TomlTable> build, Action<TomlTable> apply,
        Func<bool>? shrink = null, Action? reset = null, string logPrefix = "Social")
    {
        this.path = path;
        fileName = Path.GetFileName(path);
        MaxBytes = maxBytes;
        Version = version;
        this.build = build;
        this.apply = apply;
        this.shrink = shrink;
        this.reset = reset;
        this.logPrefix = logPrefix;
    }

    public int MaxBytes { get; }
    public int Version { get; }

    /// <summary>The largest file Load reads: twice the size the server writes, as slack.</summary>
    public int MaxLoadBytes => 2 * MaxBytes;

    public bool WriteFailing { get; private set; }
    public bool Dirty => dirty;

    /// <summary>How Load reads the file. A test replaces it to make the read fail.</summary>
    public Func<string, string> ReadText { get; set; } = p => File.ReadAllText(p, Encoding.UTF8);

    /// <summary>How Load sets a damaged file aside. A test replaces it to make that fail.</summary>
    public Action<string, string> SetAside { get; set; } = (from, to) =>
    {
        File.Copy(from, to, true);
        File.Delete(from);
    };

    public void MarkDirty(int seconds = WriteSeconds)
    {
        if (!dirty || seconds < writeCountdown) writeCountdown = seconds;
        dirty = true;
    }

    public void OnSecond()
    {
        if (dirty && writeCountdown > 0 && --writeCountdown == 0) WriteNow();
    }

    public void Flush()
    {
        if (dirty) WriteNow();
    }

    private void WriteNow()
    {
        if (writesBlocked)
        {
            dirty = false;
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var text = Serialize();
            if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
            {
                // Nothing left to drop: the file is never written over the cap. The memory keeps the change.
                if (!tooLargeLogged)
                    ServerLog.Error($"{logPrefix}: {fileName} is over its size limit and was not written.");
                tooLargeLogged = true;
                dirty = false;
                writeCountdown = 0;
                return;
            }

            tooLargeLogged = false;
            AtomicFile.WriteText(path, text, durable: true, secret: true);
            dirty = false;
            writeCountdown = 0;
            if (WriteFailing)
            {
                WriteFailing = false;
                ServerLog.Log($"{logPrefix}: {fileName} was saved again.");
            }
        }
        catch (Exception e)
        {
            var reason = e is IOException or UnauthorizedAccessException ? e.Message : e.GetType().Name;
            if (!WriteFailing)
                ServerLog.Error($"{logPrefix}: could not save {fileName}: {reason}. The change is kept in memory " +
                                "and written at the next change or at stop.");
            WriteFailing = true;
            dirty = true;
            writeCountdown = WriteSeconds;
        }
    }

    /// <summary>The file's text. While it is over the cap, shrink drops the oldest item first.</summary>
    public string Serialize()
    {
        var text = Build();
        while (Encoding.UTF8.GetByteCount(text) > MaxBytes && shrink != null && shrink())
            text = Build();
        return text;
    }

    private string Build()
    {
        var root = new TomlTable { ["version"] = (long)Version };
        foreach (var pair in build()) root[pair.Key] = pair.Value;
        return $"# {fileName}: written by the server and private to it. Do not share this file.\n" +
               Toml.FromModel(root);
    }

    /// <summary>
    /// Reads the file. A missing file is an empty store. A file that does not parse, is too large or cannot be read is
    /// set aside as name.bad and the store starts empty, with one log line that names the file only. When it cannot
    /// be set aside either, nothing is written until the next start, so the file is never replaced.
    /// </summary>
    public void Load()
    {
        if (!File.Exists(path)) return;

        string? problem;
        try
        {
            // The size is checked before the file is read, so a huge file never enters memory.
            problem = new FileInfo(path).Length > MaxLoadBytes ? "it is too large" : TryParse(ReadText(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = "the file could not be read";
        }

        if (problem == null) return;

        reset?.Invoke();
        ServerLog.Error($"{logPrefix}: {fileName} could not be read ({problem}). It is kept as {fileName}.bad.");
        try
        {
            SetAside(path, path + ".bad");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            writesBlocked = true;
            ServerLog.Error($"{logPrefix}: could not set {fileName} aside. Nothing is written until the next start.");
        }
    }

    private string? TryParse(string text)
    {
        TomlTable root;
        try
        {
            root = Toml.ToModel(text);
        }
        catch (TomlException)
        {
            return "it does not parse";
        }

        if (!root.TryGetValue("version", out var version) || version is not long v || v != Version)
            return "unknown version";

        try
        {
            apply(root);
            return null;
        }
        catch (FormatException)
        {
            // The message is not logged: it could hold a part of a value.
            return "a value is not valid";
        }
    }
}
