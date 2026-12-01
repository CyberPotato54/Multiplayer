using System;
using System.IO;
using System.Runtime.Versioning;
using Multiplayer.Common;

namespace Tests;

// The permission cases need a Unix file system and a user without permission overrides: as root (or with
// CAP_DAC_OVERRIDE) every path is readable and writable, so those cases are ignored there. On Windows they are
// ignored too, and only the cases without file modes run.
[UnsupportedOSPlatform("windows")]
public class ServerDataDirCheckTest
{
    private const string User = "uid 99, gid 100";
    private const UnixFileMode ReadOnlyDir = UnixFileMode.UserRead | UnixFileMode.UserExecute;
    private const UnixFileMode FullDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode NoAccess = UnixFileMode.None;

    private string root = null!;
    private string data = null!;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "mp-datadircheck-" + Guid.NewGuid().ToString("N"));
        data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
    }

    [TearDown]
    public void TearDown()
    {
        if (!OperatingSystem.IsWindows())
            RestoreModes(root);
        Directory.Delete(root, recursive: true);
    }

    // Top down, so that a directory is listable again before its entries are visited.
    private static void RestoreModes(string dir)
    {
        File.SetUnixFileMode(dir, FullDir);
        foreach (var file in Directory.GetFiles(dir))
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        foreach (var sub in Directory.GetDirectories(dir))
            RestoreModes(sub);
    }

    private void SeedSaved()
    {
        File.WriteAllText(Path.Combine(data, "settings.toml"), "gameName = \"T\"\n");
        Directory.CreateDirectory(Path.Combine(data, "Saved", "maps"));
        File.WriteAllBytes(Path.Combine(data, "Saved", "world.dat"), [1]);
        File.WriteAllBytes(Path.Combine(data, "Saved", "maps", "0.dat"), [1]);
    }

    // Skips the test when the current user can read a file with mode 000, which means it bypasses permissions.
    private void RequireEnforcedPermissions()
    {
        if (OperatingSystem.IsWindows())
            Assert.Ignore("Unix file modes only");
        var probe = Path.Combine(root, "probe");
        File.WriteAllBytes(probe, [1]);
        File.SetUnixFileMode(probe, NoAccess);
        try
        {
            File.OpenRead(probe).Dispose();
            Assert.Ignore("this user bypasses file permissions (root?)");
        }
        catch (UnauthorizedAccessException)
        {
        }
        finally
        {
            File.SetUnixFileMode(probe, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Delete(probe);
        }
    }

    private static string Expected(string what, string path) =>
        $"Data directory check failed: cannot {what} {path} (";

    [Test]
    public void UsableDirectory_PassesAndLeavesNoProbeFile()
    {
        SeedSaved();
        File.WriteAllBytes(Path.Combine(data, "save.zip"), [1]);

        Assert.That(ServerDataDirCheck.Check(data, User), Is.Null);
        Assert.That(Directory.GetFiles(data, ".mp-write-check*", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void EmptyDirectory_Passes() =>
        Assert.That(ServerDataDirCheck.Check(data, User), Is.Null);

    [Test]
    public void MissingDirectory_IsCreated()
    {
        var missing = Path.Combine(root, "new", "data");

        Assert.That(ServerDataDirCheck.Check(missing, User), Is.Null);
        Assert.That(Directory.Exists(missing), Is.True);
    }

    [Test]
    public void DirectoryThatCannotBeCreated_Fails()
    {
        RequireEnforcedPermissions();
        var parent = Path.Combine(root, "locked");
        Directory.CreateDirectory(parent);
        File.SetUnixFileMode(parent, ReadOnlyDir);
        var missing = Path.Combine(parent, "data");

        var result = ServerDataDirCheck.Check(missing, User);

        Assert.That(result, Does.StartWith(Expected("create", missing)));
        Assert.That(Directory.Exists(missing), Is.False);
    }

    [Test]
    public void ReadOnlyDataDirectory_Fails()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        File.SetUnixFileMode(data, ReadOnlyDir);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("write in", data)));
    }

    [Test]
    public void DataDirectoryWithoutAccess_Fails()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        File.SetUnixFileMode(data, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", data)));
    }

    [Test]
    public void UnreadableSettings_Fails()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        var settings = Path.Combine(data, "settings.toml");
        File.SetUnixFileMode(settings, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", settings)));
    }

    [Test]
    public void UnreadableSaveZip_Fails()
    {
        RequireEnforcedPermissions();
        var zip = Path.Combine(data, "save.zip");
        File.WriteAllBytes(zip, [1]);
        File.SetUnixFileMode(zip, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", zip)));
    }

    [Test]
    public void UnreadablePlayersToml_Fails()
    {
        RequireEnforcedPermissions();
        var players = Path.Combine(data, "players.toml");
        File.WriteAllBytes(players, [1]);
        File.SetUnixFileMode(players, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", players)));
    }

    [Test]
    public void ReadOnlySavedDirectory_Fails()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        var saved = Path.Combine(data, "Saved");
        File.SetUnixFileMode(saved, ReadOnlyDir);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("write in", saved)));
    }

    [Test]
    public void ReadOnlyMapsDirectory_Fails()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        var maps = Path.Combine(data, "Saved", "maps");
        File.SetUnixFileMode(maps, ReadOnlyDir);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("write in", maps)));
    }

    [Test]
    public void UnreadableSavedFile_Fails()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        var map = Path.Combine(data, "Saved", "maps", "0.dat");
        File.SetUnixFileMode(map, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", map)));
    }

    [Test]
    public void OtherDirectoriesInTheDataDirectory_AreNotChecked()
    {
        RequireEnforcedPermissions();
        SeedSaved();
        var old = Path.Combine(data, "old-20261114");
        Directory.CreateDirectory(old);
        File.SetUnixFileMode(old, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Is.Null);
    }

    [Test]
    public void Failure_NamesTheUserAndTheRunbook()
    {
        RequireEnforcedPermissions();
        File.SetUnixFileMode(data, ReadOnlyDir);

        var result = ServerDataDirCheck.Check(data, User);

        Assert.That(result, Is.EqualTo(
            $"Data directory check failed: cannot write in {data} (Permission denied). The server runs as uid 99, " +
            "gid 100. That user must own the data directory and everything in it, and the directory must not be " +
            "mounted read-only. " + ServerDataDirCheck.RunbookHint));
    }

    [Test]
    public void Failure_WithoutAKnownUser_SaysTheServersUser()
    {
        RequireEnforcedPermissions();
        File.SetUnixFileMode(data, ReadOnlyDir);

        var result = ServerDataDirCheck.Check(data, null);

        Assert.That(result, Does.EndWith(
            "(Permission denied). The user the server runs as must own the data directory and everything in it, and " +
            "the directory must not be mounted read-only. " + ServerDataDirCheck.RunbookHint));
    }

    // A denied access and a read-only mount are what a wrong owner or a wrong mount looks like, so the line says how
    // to fix those. The runtime raises EACCES and EPERM as an UnauthorizedAccessException and EROFS (30) as an
    // IOException whose HResult is the errno.
    [Test]
    public void Failure_ForADeniedAccess_NamesOwnershipAndTheMount() =>
        Assert.That(
            ServerDataDirCheck.Failure("read", "/data", new UnauthorizedAccessException(
                "Access to the path '/data' is denied.", new IOException("Permission denied", 13)), User),
            Is.EqualTo("Data directory check failed: cannot read /data (Permission denied). The server runs as uid 99, " +
                       "gid 100. That user must own the data directory and everything in it, and the directory must " +
                       "not be mounted read-only. " + ServerDataDirCheck.RunbookHint));

    [Test]
    public void Failure_ForAReadOnlyFileSystem_NamesOwnershipAndTheMount() =>
        Assert.That(
            ServerDataDirCheck.Failure("write in", "/data",
                new IOException("Read-only file system : '/data/.mp-write-check-1'", 30), User),
            Is.EqualTo("Data directory check failed: cannot write in /data (Read-only file system). The server runs " +
                       "as uid 99, gid 100. That user must own the data directory and everything in it, and the " +
                       "directory must not be mounted read-only. " + ServerDataDirCheck.RunbookHint));

    // Other errors (a full disk, an exhausted quota, an I/O error) have nothing to do with the owner, so the line
    // does not send the operator to the ownership commands.
    [TestCase("No space left on device", 28)]
    [TestCase("Disk quota exceeded", 122)]
    [TestCase("Input/output error", 5)]
    public void Failure_ForAnotherError_DoesNotBlameOwnership(string error, int errno) =>
        Assert.That(
            ServerDataDirCheck.Failure("write in", "/data",
                new IOException($"{error} : '/data/.mp-write-check-1'", errno), User),
            Is.EqualTo($"Data directory check failed: cannot write in /data ({error}). This error does not come from " +
                       "ownership or file modes. Fix it on the host, then start the server again. " +
                       ServerDataDirCheck.OtherErrorHint));

    // An IOException from a failed open carries the system error followed by the path, which the line already names.
    [Test]
    public void Reason_DropsTheRepeatedPath() =>
        Assert.That(ServerDataDirCheck.Reason(new IOException("Read-only file system : '/data/.mp-write-check-1'")),
            Is.EqualTo("Read-only file system"));

    [Test]
    public void Reason_UsesTheSystemErrorInsideAnAccessException() =>
        Assert.That(
            ServerDataDirCheck.Reason(new UnauthorizedAccessException("Access to the path '/data' is denied.",
                new IOException("Permission denied"))),
            Is.EqualTo("Permission denied"));

    [Test]
    public void Reason_KeepsAMessageWithoutAPath() =>
        Assert.That(ServerDataDirCheck.Reason(new IOException("Disk quota exceeded")), Is.EqualTo("Disk quota exceeded"));

    [Test]
    public void ParseProcStatus_UsesTheEffectiveIds() =>
        Assert.That(
            ServerDataDirCheck.ParseProcStatus("Name:\tdotnet\nUid:\t1000\t99\t99\t99\nGid:\t1000\t100\t100\t100\n"),
            Is.EqualTo("uid 99, gid 100"));

    [TestCase("")]
    [TestCase("Name:\tdotnet\n")]
    [TestCase("Uid:\t99\t99\t99\t99\n")]
    [TestCase("Uid:\tx\ty\nGid:\t1\t2\n")]
    public void ParseProcStatus_WithoutBothIds_IsNull(string status) =>
        Assert.That(ServerDataDirCheck.ParseProcStatus(status), Is.Null);

    [Test]
    public void UnreadableServerSecret_Fails()
    {
        RequireEnforcedPermissions();
        var secret = Path.Combine(data, "server-secret.bin");
        File.WriteAllBytes(secret, new byte[32]);
        File.SetUnixFileMode(secret, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", secret)));
    }

    [Test]
    public void UnreadableModPin_Fails()
    {
        RequireEnforcedPermissions();
        var pin = Path.Combine(data, "modpin.bin");
        File.WriteAllBytes(pin, [1]);
        File.SetUnixFileMode(pin, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", pin)));
    }

    [Test]
    public void UnreadableMailbox_Fails()
    {
        RequireEnforcedPermissions();
        var mailbox = Path.Combine(data, "mailbox.toml");
        File.WriteAllBytes(mailbox, [1]);
        File.SetUnixFileMode(mailbox, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", mailbox)));
    }

    [Test]
    public void UnreadableJournal_Fails()
    {
        RequireEnforcedPermissions();
        var journal = Path.Combine(data, "journal.toml");
        File.WriteAllBytes(journal, [1]);
        File.SetUnixFileMode(journal, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", journal)));
    }

    [Test]
    public void UnreadableRestoreRequest_Fails()
    {
        RequireEnforcedPermissions();
        var request = Path.Combine(data, "restore.request");
        File.WriteAllBytes(request, [1]);
        File.SetUnixFileMode(request, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", request)));
    }

    [Test]
    public void ReadOnlyHistoryDirectory_Fails()
    {
        RequireEnforcedPermissions();
        var history = Path.Combine(data, "history");
        Directory.CreateDirectory(history);
        File.SetUnixFileMode(history, ReadOnlyDir);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("write in", history)));
    }

    [Test]
    public void ReadOnlyGenerationDirectory_Fails()
    {
        RequireEnforcedPermissions();
        var generation = Path.Combine(data, "history", "20261114T203015Z-0001");
        Directory.CreateDirectory(generation);
        File.WriteAllBytes(Path.Combine(generation, "world.dat"), [1]);
        File.SetUnixFileMode(generation, ReadOnlyDir);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("write in", generation)));
    }

    [Test]
    public void UnreadableIncidentFile_Fails()
    {
        RequireEnforcedPermissions();
        var incident = Path.Combine(data, "desyncs", "incident-1");
        Directory.CreateDirectory(incident);
        var file = Path.Combine(incident, "report.toml");
        File.WriteAllBytes(file, [1]);
        File.SetUnixFileMode(file, NoAccess);

        Assert.That(ServerDataDirCheck.Check(data, User), Does.StartWith(Expected("read", file)));
    }

    [Test]
    public void UsableHistoryAndDesyncs_Pass_AndLeaveNoProbeFile()
    {
        var generation = Path.Combine(data, "history", "20261114T203015Z-0001");
        Directory.CreateDirectory(Path.Combine(generation, "maps"));
        File.WriteAllBytes(Path.Combine(generation, "world.dat"), [1]);
        Directory.CreateDirectory(Path.Combine(data, "desyncs", "incident-1"));
        File.WriteAllBytes(Path.Combine(data, "desyncs", "incident-1", "report.toml"), [1]);
        File.WriteAllBytes(Path.Combine(data, "modpin.bin"), [1]);
        File.WriteAllBytes(Path.Combine(data, "restore.request"), [1]);

        Assert.That(ServerDataDirCheck.Check(data, User), Is.Null);
        Assert.That(Directory.GetFiles(data, ".mp-write-check*", SearchOption.AllDirectories), Is.Empty);
    }
}
