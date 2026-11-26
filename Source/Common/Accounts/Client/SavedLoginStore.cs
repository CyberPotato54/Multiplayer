using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Multiplayer.Common.Accounts.Client;

/// <summary>
/// Password may be empty (Remember off, or forgotten). Key is null until one is made. Accounts marks an account
/// server.
/// </summary>
public sealed record SavedLogin(string Server, string User, string Password, string Saved, string? Key = null,
    bool Accounts = false)
{
    // The generated ToString would print the password and the device key.
    public override string ToString() => $"SavedLogin {{ Server = {Server}, User = {User}, Password = <redacted>, Key = <redacted> }}";
}

/// <summary>
/// The client's remembered logins, kept in MpSavedLogins.xml. The file never leaves the computer. Passwords and device
/// keys are stored through <see cref="SavedSecret"/>: encrypted when a protector is given, tagged plain text otherwise.
/// </summary>
public sealed class SavedLoginStore
{
    public const string FileName = "MpSavedLogins.xml";
    public const string BadSuffix = ".bad";
    public const int MaxEntries = 64;

    /// <summary>Version 1 stored passwords and keys as they are. Version 2 stores them as tagged values.</summary>
    public const string FileVersion = "2";

    /// <summary>What writeFailed receives when a password or key could not be encrypted and was left out.</summary>
    public const string NotProtectedReport = "SecretNotEncrypted";

    private readonly string path;
    private readonly Func<DateTime> utcNow;
    private readonly Action<string>? writeFailed;
    private readonly ISecretProtector? protector;
    private readonly Action<string>? restrictToOwner;
    private List<SavedLogin> entries = new();

    /// <summary>
    /// Reads the file. An unreadable file is moved to path.bad and the store starts empty. A version 1 file that holds
    /// a password or a key is written again at once in the current form. writeFailed receives the exception's type
    /// name when a write fails, and <see cref="NotProtectedReport"/> when a write left out a value the protector
    /// could not encrypt. protector encrypts the passwords and keys; with none they are stored as tagged plain
    /// text. restrictToOwner runs on the new file before its first byte (mode 600 on Linux and macOS).
    /// </summary>
    public SavedLoginStore(string path, Func<DateTime>? utcNow = null, Action<string>? writeFailed = null,
        ISecretProtector? protector = null, Action<string>? restrictToOwner = null)
    {
        this.path = path;
        this.writeFailed = writeFailed;
        this.protector = protector;
        this.restrictToOwner = restrictToOwner;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        if (Load())
            Commit(entries);
    }

    public int Count => entries.Count;
    public int PasswordCount => entries.Count(e => e.Password.Length > 0);
    public IReadOnlyList<SavedLogin> Entries => entries.ToArray();

    public SavedLogin? Find(string server, string user)
    {
        server = server.ToLowerInvariant();
        user = user.ToLowerInvariant();
        return entries.FirstOrDefault(e => e.Server == server && e.User == user);
    }

    /// <summary>
    /// Replaces the entry of the same server and user and moves it last, keeps the newest 64 and writes the file.
    /// False, with no change, when the write fails.
    /// </summary>
    public bool Save(SavedLogin login)
    {
        var entry = login with
        {
            Server = login.Server.ToLowerInvariant(),
            User = login.User.ToLowerInvariant(),
            Saved = utcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
        var next = entries.Where(e => !(e.Server == entry.Server && e.User == entry.User)).ToList();
        next.Add(entry);
        while (next.Count > MaxEntries) next.RemoveAt(0);
        return Commit(next);
    }

    /// <summary>Blanks the password and keeps the key and the mark.</summary>
    public bool ForgetPassword(string server, string user)
    {
        var entry = Find(server, user);
        if (entry == null) return false;
        var next = entries.Select(e => e == entry ? e with { Password = "" } : e).ToList();
        return Commit(next);
    }

    /// <summary>Blanks every password and deletes the file an unreadable store was moved to.</summary>
    public bool ForgetAllPasswords()
    {
        try
        {
            var bad = path + BadSuffix;
            if (File.Exists(bad)) File.Delete(bad);
        }
        catch (Exception)
        {
            // The passwords in the file itself are still blanked below.
        }

        return Commit(entries.Select(e => e with { Password = "" }).ToList());
    }

    private bool Commit(List<SavedLogin> next)
    {
        var notProtected = false;
        try
        {
            var root = new XElement("savedLogins", new XAttribute("version", FileVersion));
            foreach (var e in next)
            {
                // A value the protector cannot encrypt is not stored: it reads back as no saved password or no key.
                var password = SavedSecret.Encode(e.Password, protector);
                var key = e.Key == null ? null : SavedSecret.Encode(e.Key, protector);
                if (password == null || (e.Key != null && key == null)) notProtected = true;
                var el = new XElement("login",
                    new XAttribute("server", e.Server),
                    new XAttribute("user", e.User),
                    new XAttribute("saved", e.Saved),
                    new XAttribute("password", password ?? ""));
                if (!string.IsNullOrEmpty(key)) el.Add(new XAttribute("key", key));
                if (e.Accounts) el.Add(new XAttribute("accounts", "1"));
                root.Add(el);
            }

            var text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + root.ToString() + "\n";
            AtomicFile.WriteText(path, text, durable: true, secret: true, restrictToOwner: restrictToOwner);
        }
        catch (Exception e)
        {
            // Only the type name leaves this class. The old state stays.
            try { writeFailed?.Invoke(e.GetType().Name); }
            catch (Exception) { /* a failing report changes nothing */ }
            return false;
        }

        // The file was written without the values that could not be encrypted. The report names no value.
        if (notProtected)
        {
            try { writeFailed?.Invoke(NotProtectedReport); }
            catch (Exception) { /* a failing report changes nothing */ }
        }

        entries = next;
        return true;
    }

    /// <summary>True when the file is a version 1 file that holds a password or a key, so it is written again.</summary>
    private bool Load()
    {
        if (!File.Exists(path)) return false;

        try
        {
            var doc = XDocument.Load(path);
            var root = doc.Root;
            if (root == null || root.Name != "savedLogins") throw new FormatException();
            var version = (string?)root.Attribute("version");
            var legacy = version == null || version == "1";
            var holdsSecret = false;

            // A version 1 value is the text itself. A version 2 value that cannot be read (another user, another PC)
            // is no saved password, or no key.
            string? Read(XElement el, string name)
            {
                var stored = (string?)el.Attribute(name);
                if (legacy)
                {
                    if (!string.IsNullOrEmpty(stored)) holdsSecret = true;
                    return stored;
                }

                return SavedSecret.Decode(stored, protector);
            }

            var list = new List<SavedLogin>();
            foreach (var el in root.Elements("login"))
            {
                var server = (string?)el.Attribute("server");
                var user = (string?)el.Attribute("user");
                if (string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user)) continue;
                var password = Read(el, "password") ?? "";
                var key = el.Attribute("key") == null ? null : Read(el, "key");
                server = server!.ToLowerInvariant();
                user = user!.ToLowerInvariant();
                // A later line for the same pair replaces the earlier one and counts as the newest.
                list.RemoveAll(e => e.Server == server && e.User == user);
                list.Add(new SavedLogin(server, user, password, (string?)el.Attribute("saved") ?? "",
                    DeviceKey.IsValid(key) ? key : null, (string?)el.Attribute("accounts") == "1"));
            }

            while (list.Count > MaxEntries) list.RemoveAt(0);
            entries = list;
            return legacy && holdsSecret;
        }
        catch (Exception)
        {
            entries = new List<SavedLogin>();
            try
            {
                var bad = path + BadSuffix;
                if (File.Exists(bad)) File.Delete(bad);
                File.Move(path, bad);
            }
            catch (Exception)
            {
                // Nothing more to do: the store starts empty and the next save replaces the file.
            }

            return false;
        }
    }
}
