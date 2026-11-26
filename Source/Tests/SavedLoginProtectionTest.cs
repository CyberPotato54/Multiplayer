using System.Reflection;
using Multiplayer.Common.Accounts.Client;

namespace Tests;

/// <summary>
/// Final sweep L-5, SEC2 M4: the client's protection of MpSavedLogins.xml. The suite runs on Linux, so the DPAPI
/// protector is checked for its failure path (no crypt32.dll) and the wiring is read from the source.
/// </summary>
[TestFixture]
public class SavedLoginProtectionTest
{
    private const string File = "Util/SavedLoginProtection.cs";

    private static Assembly? asm;

    private static Assembly Compiled()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        return asm ??= ClientCompile.Compile("SavedLoginProtectionUnderTest", [File], "",
            typeof(SavedSecret).Assembly.Location, mscorlib);
    }

    private static ISecretProtector Dpapi() =>
        (ISecretProtector)Activator.CreateInstance(Compiled().GetType("Multiplayer.Client.Util.DpapiProtector")!)!;

    [Test]
    public void TheDpapiProtector_IsTaggedDpapi1()
    {
        Assert.That(Dpapi().Tag, Is.EqualTo("dpapi1"));
    }

    // On Windows it round-trips. Elsewhere crypt32.dll is missing: it returns null and never throws.
    [Test]
    public void TheDpapiProtector_RoundTripsOnWindows_AndFailsQuietlyElsewhere()
    {
        var dpapi = Dpapi();
        if (OperatingSystem.IsWindows())
        {
            var stored = SavedSecret.Encode("a long phrase here", dpapi)!;
            Assert.That(stored, Does.StartWith("dpapi1:").And.Not.Contain("a long phrase here"));
            Assert.That(SavedSecret.Decode(stored, dpapi), Is.EqualTo("a long phrase here"));
            Assert.That(dpapi.Unprotect([1, 2, 3]), Is.Null, "a damaged value");
            return;
        }

        Assert.That(dpapi.Protect([1, 2, 3]), Is.Null);
        Assert.That(dpapi.Unprotect([1, 2, 3]), Is.Null);
        Assert.That(SavedSecret.Decode("dpapi1:AAAA", dpapi), Is.Null);
    }

    [Test]
    public void UnixOwnerOnly_SetsMode600()
    {
        Assume.That(!OperatingSystem.IsWindows());
        using var dir = new TempDataDir();
        var path = dir.File("MpSavedLogins.xml.tmp");
        System.IO.File.WriteAllText(path, "x");
        System.IO.File.SetUnixFileMode(path, (UnixFileMode)Convert.ToInt32("644", 8));

        var owner = Compiled().GetType("Multiplayer.Client.Util.UnixOwnerOnly")!;
        owner.GetMethod("Restrict")!.Invoke(null, [path]);

        Assert.That(System.IO.File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void UnixOwnerOnly_AFailure_IsReportedOnce_AndDoesNotThrow()
    {
        var owner = Compiled().GetType("Multiplayer.Client.Util.UnixOwnerOnly")!;
        var failed = owner.GetField("failed")!;
        var reports = 0;
        failed.SetValue(null, (Action)(() => reports++));
        var missing = Path.Combine(Path.GetTempPath(), "mp-missing-" + Guid.NewGuid().ToString("N"), "x");

        Assert.DoesNotThrow(() => owner.GetMethod("Restrict")!.Invoke(null, [missing]));
        Assert.DoesNotThrow(() => owner.GetMethod("Restrict")!.Invoke(null, [missing]));
        Assert.That(reports, Is.EqualTo(1));
    }

    // The client builds its store with the platform's protection, and the protection needs no System.Security.dll.
    [Test]
    public void TheClientsStore_UsesThePlatformsProtection()
    {
        var create = AnomalyStubCode.Squash(ClientSource.Method("Networking/SavedLogins.cs", "SavedLogins", "CreateStore").ToString());
        Assert.That(create, Does.Contain("protector:SavedLoginProtection.Protector"));
        Assert.That(create, Does.Contain("restrictToOwner:SavedLoginProtection.RestrictToOwner"));

        var source = System.IO.File.ReadAllText(ClientSource.File(File));
        Assert.That(source, Does.Contain("[DllImport(\"crypt32.dll\""));
        Assert.That(source, Does.Not.Contain("ProtectedData").And.Not.Contain("System.Security.Cryptography"));
    }
}
