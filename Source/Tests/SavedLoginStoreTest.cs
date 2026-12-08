using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;

namespace Tests;

[TestFixture]
public class SavedLoginStoreTest
{
    private const string Host = "lnl:tunnel.example.invalid:30502";

    private TempDataDir dir = null!;
    private Action<string>? oldRestrict;
    private List<string> restricted = null!;
    private CultureInfo oldCulture = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        oldRestrict = AtomicFile.RestrictToOwner;
        restricted = new List<string>();
        AtomicFile.RestrictToOwner = restricted.Add;
        oldCulture = CultureInfo.CurrentCulture;
    }

    [TearDown]
    public void TearDown()
    {
        AtomicFile.RestrictToOwner = oldRestrict;
        CultureInfo.CurrentCulture = oldCulture;
        dir.Dispose();
    }

    private string StorePath => dir.File(SavedLoginStore.FileName);

    private static SavedLogin Login(string server, string user, string password = "pw", string? key = null,
        bool accounts = false, SavedKey? loginKey = null) => new(server, user, password, "", key, accounts, loginKey);

    // Made-up salt and key bytes.
    private static SavedKey MadeUpKey(byte start = 7) => new(50000,
        Enumerable.Range(0, 16).Select(i => (byte)(start + i)).ToArray(),
        Enumerable.Range(0, 32).Select(i => (byte)(start * 3 + i)).ToArray());

    [Test]
    public void SaveFindForget()
    {
        var store = new SavedLoginStore(StorePath);
        Assert.That(store.Save(Login(Host, "Bob", "a long phrase here")), Is.True);
        Assert.That(store.Find(Host, "Bob")!.Password, Is.EqualTo("a long phrase here"));
        Assert.That(store.ForgetPassword(Host, "Bob"), Is.True);
        var entry = store.Find(Host, "Bob");
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry!.Password, Is.EqualTo(""));
        Assert.That(store.Count, Is.EqualTo(1));
    }

    [Test]
    public void KeysIgnoreLetterCase()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login("LNL:Host:1", "Bob"));
        Assert.That(store.Find("lnl:host:1", "bob"), Is.Not.Null);
        Assert.That(store.Count, Is.EqualTo(1));
    }

    // v0.1.3 (A585): 0.1.2 wrote an IPv6 server text without brackets. The store reads it under the bracketed key.
    private const string OldV6 = "lnl:2001:db8::1:5100";
    private const string NewV6 = "lnl:[2001:db8::1]:5100";

    [Test]
    public void ALoginSavedOn012UnderAnUnbracketedIPv6Text_IsFoundUnderBothForms()
    {
        File.WriteAllText(StorePath,
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<savedLogins version=\"3\">" +
            "<login server=\"" + OldV6 + "\" user=\"bob\" saved=\"2026-11-01\" password=\"plain1:pw\" />" +
            "</savedLogins>\n");
        var store = new SavedLoginStore(StorePath);

        Assert.That(store.Find(NewV6, "Bob"), Is.Not.Null);
        Assert.That(store.Find(OldV6, "Bob"), Is.Not.Null);
        Assert.That(store.Entries.Single().Server, Is.EqualTo(NewV6));
    }

    [Test]
    public void SavingAnIPv6Login_WritesTheBracketedKeyOnce_AndMergesBothForms()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(OldV6, "Bob", "one"));
        store.Save(Login(NewV6, "Bob", "two"));

        Assert.That(store.Count, Is.EqualTo(1));
        Assert.That(store.Find(OldV6, "bob")!.Password, Is.EqualTo("two"), "the newer wins");
        var text = File.ReadAllText(StorePath);
        Assert.That(text, Does.Contain("server=\"" + NewV6 + "\""));
        Assert.That(text, Does.Not.Contain("server=\"" + OldV6 + "\""));
    }

    [Test]
    public void ALoginSavedUnderTheBracketedKey_IsFoundByABracketedTextWithNoPort()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login("lnl:[2001:db8::1]:30502", "bob"));

        Assert.That(store.Find("lnl:[2001:db8::1]", "bob"), Is.Not.Null);
        Assert.That(store.Find("lnl:2001:db8::1", "bob"), Is.Not.Null);
    }

    [Test]
    public void TwoLoadedEntriesThatDifferOnlyByBrackets_MergeAndTheLaterLineWins()
    {
        File.WriteAllText(StorePath,
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<savedLogins version=\"3\">" +
            "<login server=\"" + OldV6 + "\" user=\"bob\" saved=\"2026-11-01\" password=\"plain1:old\" />" +
            "<login server=\"" + NewV6 + "\" user=\"bob\" saved=\"2026-11-02\" password=\"plain1:new\" />" +
            "</savedLogins>\n");
        var store = new SavedLoginStore(StorePath);

        Assert.That(store.Count, Is.EqualTo(1));
        Assert.That(store.Find(NewV6, "bob")!.Password, Is.EqualTo("new"));
    }

    [Test]
    public void IPv4AndHostEntries_AreNotChangedByTheBracketRule()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login("lnl:1.2.3.4:5100", "bob"));
        store.Save(Login("lnl:Host.Example:5100", "bob"));
        store.Save(Login("steam:123", "bob"));

        Assert.That(store.Entries.Select(e => e.Server),
            Is.EqualTo(new[] { "lnl:1.2.3.4:5100", "lnl:host.example:5100", "steam:123" }));
    }

    [Test]
    public void SecondSave_ReplacesTheEntry()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", "first"));
        store.Save(Login("lnl:other:1", "bob", "x"));
        store.Save(Login(Host, "BOB", "second"));
        Assert.That(store.Count, Is.EqualTo(2));
        Assert.That(store.Find(Host, "bob")!.Password, Is.EqualTo("second"));
        Assert.That(store.Entries[1].Server, Is.EqualTo(Host), "the replaced entry moves last");
    }

    [Test]
    public void SixtyFiveEntries_KeepTheNewest64()
    {
        var store = new SavedLoginStore(StorePath);
        for (var i = 0; i <= 64; i++)
            Assert.That(store.Save(Login("lnl:h" + i + ":1", "bob")), Is.True);
        Assert.That(store.Count, Is.EqualTo(64));
        Assert.That(store.Find("lnl:h0:1", "bob"), Is.Null);
        Assert.That(store.Find("lnl:h64:1", "bob"), Is.Not.Null);
        Assert.That(new SavedLoginStore(StorePath).Count, Is.EqualTo(64));
    }

    [Test]
    public void UnreadableFile_IsSetAsideAsBad()
    {
        File.WriteAllText(StorePath, "<savedLogins");
        var store = new SavedLoginStore(StorePath);
        Assert.That(store.Count, Is.EqualTo(0));
        Assert.That(File.Exists(StorePath + ".bad"), Is.True);
        Assert.That(File.Exists(StorePath), Is.False);
    }

    [Test]
    public void SavedFile_ReadsBack_AndLeavesNoTempFile()
    {
        var key = DeviceKey.Create();
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", "a long phrase here", key, true));
        store.Save(Login("lnl:other:1", "bob", "", key, true));
        store.Save(Login("lnl:plain:1", "bob", "x"));

        var again = new SavedLoginStore(StorePath);
        Assert.That(again.Count, Is.EqualTo(3));
        var first = again.Find(Host, "bob")!;
        Assert.That(first.Password, Is.EqualTo("a long phrase here"));
        Assert.That(first.Key, Is.EqualTo(key));
        Assert.That(first.Accounts, Is.True);
        var empty = again.Find("lnl:other:1", "bob")!;
        Assert.That(empty.Password, Is.EqualTo(""));
        Assert.That(empty.Key, Is.EqualTo(key));
        Assert.That(empty.Accounts, Is.True);
        var plain = again.Find("lnl:plain:1", "bob")!;
        Assert.That(plain.Key, Is.Null);
        Assert.That(plain.Accounts, Is.False);
        Assert.That(File.Exists(StorePath + ".tmp"), Is.False);
        Assert.That(restricted, Is.Not.Empty, "written with secret: true");
        Assert.That(restricted[0], Is.EqualTo(StorePath + ".tmp"));
    }

    [Test]
    public void SavedDate_IsInvariant()
    {
        CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
        var store = new SavedLoginStore(StorePath, () => new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc));
        store.Save(Login(Host, "bob"));
        Assert.That(File.ReadAllText(StorePath), Does.Contain("saved=\"2026-11-20\""));
    }

    [Test]
    public void ForgetAllPasswords_BlanksEveryPassword_AndKeepsKeysAndMarks()
    {
        var key = DeviceKey.Create();
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", "one", key, true));
        store.Save(Login("lnl:b:1", "bob", "two"));
        Assert.That(store.ForgetAllPasswords(), Is.True);
        Assert.That(store.Entries.All(e => e.Password == ""), Is.True);
        var kept = store.Find(Host, "bob")!;
        Assert.That(kept.Key, Is.EqualTo(key));
        Assert.That(kept.Accounts, Is.True);
        Assert.That(new SavedLoginStore(StorePath).PasswordCount, Is.EqualTo(0));
    }

    [Test]
    public void PasswordCount_CountsOnlyEntriesWithAPassword()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", "one"));
        store.Save(Login("lnl:b:1", "bob", ""));
        Assert.That(store.PasswordCount, Is.EqualTo(1));
        Assert.That(store.Count, Is.EqualTo(2));
    }

    [Test]
    public void WriteFailure_ReturnsFalse_AndKeepsTheOldState()
    {
        var parent = dir.File("notadir");
        File.WriteAllText(parent, "x");
        var store = new SavedLoginStore(Path.Combine(parent, SavedLoginStore.FileName));
        Assert.That(store.Save(Login(Host, "bob")), Is.False);
        Assert.That(store.Count, Is.EqualTo(0));
        Assert.That(store.Find(Host, "bob"), Is.Null);
    }

    [Test]
    public void AnInvalidKeyInTheFile_ReadsAsNoKey()
    {
        File.WriteAllText(StorePath,
            "<savedLogins version=\"1\"><login server=\"" + Host + "\" user=\"bob\" saved=\"\" password=\"pw\" key=\"short\" accounts=\"1\" /></savedLogins>");
        var store = new SavedLoginStore(StorePath);
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Key, Is.Null);
        Assert.That(entry.Accounts, Is.True);
    }

    [Test]
    public void TwoLinesForOnePair_KeepTheLast()
    {
        File.WriteAllText(StorePath,
            "<savedLogins version=\"1\"><login server=\"" + Host + "\" user=\"bob\" saved=\"\" password=\"first\" />"
            + "<login server=\"" + Host.ToUpperInvariant() + "\" user=\"BOB\" saved=\"\" password=\"second\" /></savedLogins>");
        var store = new SavedLoginStore(StorePath);
        Assert.That(store.Count, Is.EqualTo(1));
        Assert.That(store.Find(Host, "bob")!.Password, Is.EqualTo("second"));
    }

    [Test]
    public void Load_DropsDuplicatesBeforeTheSixtyFourEntryCut()
    {
        var sb = new System.Text.StringBuilder("<savedLogins version=\"1\">");
        for (var i = 0; i < 64; i++)
            sb.Append("<login server=\"" + Host + "\" user=\"u" + i.ToString("00") + "\" saved=\"\" password=\"first\" />");
        sb.Append("<login server=\"" + Host + "\" user=\"u32\" saved=\"\" password=\"second\" /></savedLogins>");
        File.WriteAllText(StorePath, sb.ToString());
        var store = new SavedLoginStore(StorePath);
        Assert.That(store.Count, Is.EqualTo(64));
        Assert.That(store.Find(Host, "u00"), Is.Not.Null);
        Assert.That(store.Find(Host, "u32")!.Password, Is.EqualTo("second"));
        Assert.That(store.Entries.Last().User, Is.EqualTo("u32"));
    }

    [Test]
    public void WriteFailure_ReportsTheExceptionTypeOnly()
    {
        var reports = new List<string>();
        var store = new SavedLoginStore(StorePath, writeFailed: reports.Add);
        AtomicFile.RestrictToOwner = _ => throw new IOException("MARKER");
        Assert.That(store.Save(Login(Host, "bob")), Is.False);
        Assert.That(reports, Is.EqualTo(new[] { "IOException" }));
    }

    [Test]
    public void WriteFailure_ASwallowedCallbackException_DoesNotEscape()
    {
        var store = new SavedLoginStore(StorePath, writeFailed: _ => throw new InvalidOperationException("callback"));
        AtomicFile.RestrictToOwner = _ => throw new IOException("MARKER");
        Assert.That(store.Save(Login(Host, "bob")), Is.False);
    }

    // ---- Final sweep L-5, SEC2 M4: the passwords and device keys are encrypted at rest ----

    private const string Secret = "a long phrase here";

    /// <summary>
    /// A stand-in for DPAPI: a value made by one instance (one Windows user on one PC) unprotects only with the same
    /// owner. Protect and Unprotect can be told to fail, or to throw.
    /// </summary>
    private sealed class FakeProtector(string owner = "me") : ISecretProtector
    {
        public bool FailProtect, FailUnprotect, Throw;
        public int Calls;
        public string Tag => "fake1";

        public byte[]? Protect(byte[] data)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("protect");
            if (FailProtect) return null;
            return System.Text.Encoding.UTF8.GetBytes(owner + "|").Concat(data.Select(b => (byte)(b ^ 0x5A))).ToArray();
        }

        public byte[]? Unprotect(byte[] data)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("unprotect");
            var prefix = System.Text.Encoding.UTF8.GetBytes(owner + "|");
            if (FailUnprotect || data.Length < prefix.Length || !data.Take(prefix.Length).SequenceEqual(prefix)) return null;
            return data.Skip(prefix.Length).Select(b => (byte)(b ^ 0x5A)).ToArray();
        }
    }

    private string FileText => File.ReadAllText(StorePath);

    private static string Legacy(string password, string? key) =>
        "<savedLogins version=\"1\"><login server=\"" + Host + "\" user=\"bob\" saved=\"2026-11-01\" password=\"" + password +
        "\"" + (key != null ? " key=\"" + key + "\"" : "") + " accounts=\"1\" /></savedLogins>";

    [Test]
    public void WithAProtector_TheFileHoldsNeitherThePasswordNorTheKey_AndReadsBack()
    {
        var key = DeviceKey.Create();
        var protector = new FakeProtector();
        var store = new SavedLoginStore(StorePath, protector: protector);
        Assert.That(store.Save(Login(Host, "bob", Secret, key, true)), Is.True);

        Assert.That(FileText, Does.Not.Contain(Secret).And.Not.Contain(key));
        Assert.That(FileText, Does.Contain("version=\"3\"").And.Contain("password=\"fake1:").And.Contain("key=\"fake1:"));

        var again = new SavedLoginStore(StorePath, protector: new FakeProtector()).Find(Host, "bob")!;
        Assert.That(again.Password, Is.EqualTo(Secret));
        Assert.That(again.Key, Is.EqualTo(key));
        Assert.That(again.Accounts, Is.True);
    }

    [Test]
    public void WithoutAProtector_TheValuesAreTaggedPlainText()
    {
        var key = DeviceKey.Create();
        new SavedLoginStore(StorePath).Save(Login(Host, "bob", Secret, key, true));

        Assert.That(FileText, Does.Contain("version=\"3\"").And.Contain("password=\"plain1:" + Secret + "\"")
            .And.Contain("key=\"plain1:" + key + "\""));
        var again = new SavedLoginStore(StorePath).Find(Host, "bob")!;
        Assert.That(again.Password, Is.EqualTo(Secret));
        Assert.That(again.Key, Is.EqualTo(key));
    }

    [Test]
    public void AnEmptyPassword_StaysEmpty_AndNoKeyWritesNoKey()
    {
        new SavedLoginStore(StorePath, protector: new FakeProtector()).Save(Login(Host, "bob", ""));
        Assert.That(FileText, Does.Contain("password=\"\"").And.Not.Contain("key="));
    }

    [Test]
    public void AVersionOneFile_IsReadAsBefore_AndWrittenAgainEncryptedAtOnce()
    {
        var key = DeviceKey.Create();
        File.WriteAllText(StorePath, Legacy(Secret, key));

        var store = new SavedLoginStore(StorePath, protector: new FakeProtector());
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(Secret));
        Assert.That(entry.Key, Is.EqualTo(key));
        Assert.That(entry.Accounts, Is.True);
        Assert.That(entry.Saved, Is.EqualTo("2026-11-01"), "the migration keeps the saved date");

        Assert.That(FileText, Does.Not.Contain(Secret).And.Not.Contain(key).And.Contain("version=\"3\""));
        Assert.That(new SavedLoginStore(StorePath, protector: new FakeProtector()).Find(Host, "bob")!.Password,
            Is.EqualTo(Secret));
    }

    [Test]
    public void AVersionOnePassword_ThatLooksTagged_StaysAsItIs()
    {
        File.WriteAllText(StorePath, Legacy("plain1:abc", null));
        Assert.That(new SavedLoginStore(StorePath).Find(Host, "bob")!.Password, Is.EqualTo("plain1:abc"));
    }

    [Test]
    public void AVersionOneFileWithoutSecrets_IsNotWrittenAgain()
    {
        var text = Legacy("", null);
        File.WriteAllText(StorePath, text);
        new SavedLoginStore(StorePath, protector: new FakeProtector());
        Assert.That(FileText, Is.EqualTo(text));
    }

    [Test]
    public void AValueOfAnotherUser_ReadsAsNoSavedPassword_AndTheEntryStays()
    {
        var key = DeviceKey.Create();
        new SavedLoginStore(StorePath, protector: new FakeProtector("me")).Save(Login(Host, "bob", Secret, key, true));

        SavedLoginStore? other = null;
        Assert.DoesNotThrow(() => other = new SavedLoginStore(StorePath, protector: new FakeProtector("someone else")));
        var entry = other!.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.Null, "a new key is made at the next login");
        Assert.That(entry.Accounts, Is.True);
        Assert.That(other.PasswordCount, Is.EqualTo(0));
        Assert.That(File.Exists(StorePath + SavedLoginStore.BadSuffix), Is.False, "the file is not set aside");
    }

    [Test]
    public void AnUnreadablePassword_LeavesTheDeviceKeyWorking()
    {
        var key = DeviceKey.Create();
        var protector = new FakeProtector();
        new SavedLoginStore(StorePath, protector: protector).Save(Login(Host, "bob", Secret, key, true));
        var text = FileText;
        var start = text.IndexOf("password=\"", StringComparison.Ordinal) + "password=\"".Length;
        var end = text.IndexOf('"', start);
        File.WriteAllText(StorePath, text[..start] + "fake1:not-base64!" + text[end..]);

        var entry = new SavedLoginStore(StorePath, protector: new FakeProtector()).Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.EqualTo(key));
    }

    [TestCase("dpapi1:AAAA")]
    [TestCase("fake1:")]
    [TestCase("unknown:abc")]
    [TestCase("no-tag-at-all")]
    [TestCase(":abc")]
    public void AnyUnreadableVersionTwoValue_IsNoSavedPassword(string stored)
    {
        File.WriteAllText(StorePath,
            "<savedLogins version=\"2\"><login server=\"" + Host + "\" user=\"bob\" saved=\"\" password=\"" + stored + "\" /></savedLogins>");
        foreach (var protector in new[] { null, new FakeProtector(), new FakeProtector { Throw = true } })
        {
            SavedLoginStore? store = null;
            Assert.DoesNotThrow(() => store = new SavedLoginStore(StorePath, protector: protector));
            Assert.That(store!.Find(Host, "bob")!.Password, Is.EqualTo(""));
        }
    }

    [Test]
    public void AThrowingProtector_ReadsAsNoSavedPassword()
    {
        new SavedLoginStore(StorePath, protector: new FakeProtector()).Save(Login(Host, "bob", Secret, DeviceKey.Create()));
        var entry = new SavedLoginStore(StorePath, protector: new FakeProtector { Throw = true }).Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.Null);
    }

    [Test]
    public void AValueThatCannotBeEncrypted_IsNotStored_AndTheSaveSucceeds()
    {
        foreach (var protector in new[] { new FakeProtector { FailProtect = true }, new FakeProtector { Throw = true } })
        {
            var reports = new List<string>();
            var store = new SavedLoginStore(StorePath, writeFailed: reports.Add, protector: protector);
            Assert.That(store.Save(Login(Host, "bob", Secret, DeviceKey.Create(), true)), Is.True);
            Assert.That(FileText, Does.Not.Contain(Secret).And.Contain("password=\"\"").And.Not.Contain("key="));
            Assert.That(store.Find(Host, "bob")!.Password, Is.EqualTo(Secret), "this session keeps it");
            Assert.That(reports, Is.EqualTo(new[] { SavedLoginStore.NotProtectedReport }), "reported, with no value");
        }
    }

    [Test]
    public void AnEncryptedSave_ReportsNothing()
    {
        var reports = new List<string>();
        new SavedLoginStore(StorePath, writeFailed: reports.Add, protector: new FakeProtector())
            .Save(Login(Host, "bob", Secret, DeviceKey.Create(), true));
        new SavedLoginStore(StorePath, writeFailed: reports.Add, protector: new FakeProtector())
            .Save(Login(Host, "amy", ""));
        Assert.That(reports, Is.Empty);
    }

    [Test]
    public void TheStoresOwnRestriction_RunsOnTheTempFile_InsteadOfTheGlobalOne()
    {
        var own = new List<string>();
        var store = new SavedLoginStore(StorePath, restrictToOwner: own.Add);
        store.Save(Login(Host, "bob"));
        Assert.That(own, Is.EqualTo(new[] { StorePath + ".tmp" }));
        Assert.That(restricted, Is.Empty);
    }

    [Test]
    public void ForgetAllPasswords_AlsoDeletesTheSetAsideFile()
    {
        File.WriteAllText(StorePath, "<savedLogins");
        new SavedLoginStore(StorePath);
        Assert.That(File.Exists(StorePath + SavedLoginStore.BadSuffix), Is.True);

        var store = new SavedLoginStore(StorePath);
        Assert.That(store.ForgetAllPasswords(), Is.True);
        Assert.That(File.Exists(StorePath + SavedLoginStore.BadSuffix), Is.False);
    }

    [Test]
    public void SavedSecret_RoundTrips_AndNeverThrows()
    {
        var protector = new FakeProtector();
        var stored = SavedSecret.Encode(Secret, protector)!;
        Assert.That(stored, Does.StartWith("fake1:"));
        Assert.That(SavedSecret.Decode(stored, protector), Is.EqualTo(Secret));
        Assert.That(SavedSecret.Decode(stored, null), Is.Null);
        Assert.That(SavedSecret.Encode("", protector), Is.EqualTo(""));
        Assert.That(SavedSecret.Decode("", protector), Is.EqualTo(""));
        Assert.That(SavedSecret.Decode(null, protector), Is.EqualTo(""));
        Assert.That(SavedSecret.Encode("x:y", null), Is.EqualTo("plain1:x:y"));
        Assert.That(SavedSecret.Decode("plain1:x:y", protector), Is.EqualTo("x:y"));
    }

    // ---- Version 3: the login key ----

    private static string Version2(string storedPassword, string? storedKey = null) =>
        "<savedLogins version=\"2\"><login server=\"" + Host + "\" user=\"bob\" saved=\"2026-11-01\" password=\"" +
        storedPassword + "\"" + (storedKey != null ? " key=\"" + storedKey + "\"" : "") +
        " accounts=\"1\" /></savedLogins>";

    [Test]
    public void V3_RoundTrip_KeepsTheLoginKey()
    {
        var device = DeviceKey.Create();
        var loginKey = MadeUpKey();
        var store = new SavedLoginStore(StorePath, protector: new FakeProtector());
        Assert.That(store.Save(Login(Host, "bob", "", device, true, loginKey)), Is.True);

        Assert.That(FileText, Does.Contain("version=\"3\"").And.Contain("loginKey=\"fake1:"));
        Assert.That(FileText, Does.Not.Contain(loginKey.Format())
            .And.Not.Contain(Convert.ToBase64String(loginKey.SaltedPassword))
            .And.Not.Contain(Convert.ToBase64String(loginKey.Salt)));

        var again = new SavedLoginStore(StorePath, protector: new FakeProtector()).Find(Host, "bob")!;
        Assert.That(again.LoginKey, Is.Not.Null);
        Assert.That(again.LoginKey!.Format(), Is.EqualTo(loginKey.Format()));
        Assert.That(again.Password, Is.EqualTo(""));
        Assert.That(again.Key, Is.EqualTo(device));
        Assert.That(again.Accounts, Is.True);
    }

    [Test]
    public void V3_WithoutAProtector_TheLoginKeyIsTaggedPlainText()
    {
        var loginKey = MadeUpKey();
        new SavedLoginStore(StorePath).Save(Login(Host, "bob", "", loginKey: loginKey));
        Assert.That(FileText, Does.Contain("loginKey=\"plain1:" + loginKey.Format() + "\""));
        Assert.That(new SavedLoginStore(StorePath).Find(Host, "bob")!.LoginKey!.Format(), Is.EqualTo(loginKey.Format()));
    }

    [Test]
    public void NoLoginKey_WritesNoLoginKeyAttribute()
    {
        new SavedLoginStore(StorePath, protector: new FakeProtector()).Save(Login(Host, "bob", ""));
        Assert.That(FileText, Does.Not.Contain("loginKey="));
    }

    [TestCase("plain1:not a key")]
    [TestCase("plain1:scram1$49999$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [TestCase("fake1:")]
    [TestCase("unknown:abc")]
    public void AnUnreadableLoginKey_ReadsAsNoKey_AndTheEntryStays(string stored)
    {
        File.WriteAllText(StorePath,
            "<savedLogins version=\"3\"><login server=\"" + Host + "\" user=\"bob\" saved=\"\" password=\"\" loginKey=\"" +
            stored + "\" accounts=\"1\" /></savedLogins>");
        SavedLoginStore? store = null;
        Assert.DoesNotThrow(() => store = new SavedLoginStore(StorePath, protector: new FakeProtector()));
        var entry = store!.Find(Host, "bob")!;
        Assert.That(entry.LoginKey, Is.Null);
        Assert.That(entry.Accounts, Is.True);
        Assert.That(File.Exists(StorePath + SavedLoginStore.BadSuffix), Is.False);
    }

    [Test]
    public void V2File_LoadsItsPasswordsAsLegacyText()
    {
        // A file v0.1.0 wrote: the password is the text, encrypted (fake1) or tagged (plain1).
        var device = DeviceKey.Create();
        var protector = new FakeProtector();
        File.WriteAllText(StorePath, Version2(SavedSecret.Encode(Secret, protector)!, SavedSecret.Encode(device, protector)));
        var text = FileText;

        var store = new SavedLoginStore(StorePath, protector: new FakeProtector());
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(Secret));
        Assert.That(entry.LoginKey, Is.Null);
        Assert.That(entry.Key, Is.EqualTo(device));
        Assert.That(entry.Accounts, Is.True);
        Assert.That(store.PasswordCount, Is.EqualTo(1));
        Assert.That(FileText, Is.EqualTo(text), "a version 2 file is not written again at load");

        File.WriteAllText(StorePath, Version2("plain1:" + Secret));
        Assert.That(new SavedLoginStore(StorePath).Find(Host, "bob")!.Password, Is.EqualTo(Secret));
    }

    [Test]
    public void V2LegacyText_SurvivesTheNextWrite_UntilItIsReplaced()
    {
        File.WriteAllText(StorePath, Version2("plain1:" + Secret));
        var store = new SavedLoginStore(StorePath);
        store.Save(Login("lnl:other:1", "bob", "", loginKey: MadeUpKey()));

        Assert.That(FileText, Does.Contain("version=\"3\""));
        Assert.That(new SavedLoginStore(StorePath).Find(Host, "bob")!.Password, Is.EqualTo(Secret));
    }

    [Test]
    public void ForgetPassword_BlanksKeyAndText()
    {
        var device = DeviceKey.Create();
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", Secret, device, true, MadeUpKey()));
        store.Save(Login("lnl:other:1", "bob", "", loginKey: MadeUpKey(9)));

        Assert.That(store.ForgetPassword(Host, "bob"), Is.True);
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.LoginKey, Is.Null);
        Assert.That(entry.Key, Is.EqualTo(device), "the device key stays");
        Assert.That(entry.Accounts, Is.True);
        Assert.That(store.Find("lnl:other:1", "bob")!.LoginKey, Is.Not.Null, "the other entry keeps its key");

        var again = new SavedLoginStore(StorePath).Find(Host, "bob")!;
        Assert.That(again.LoginKey, Is.Null);
        Assert.That(again.Password, Is.EqualTo(""));
    }

    [Test]
    public void ForgetAllPasswords_BlanksKeyAndText()
    {
        var device = DeviceKey.Create();
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", "", device, true, MadeUpKey()));
        store.Save(Login("lnl:b:1", "bob", "legacy text"));

        Assert.That(store.ForgetAllPasswords(), Is.True);
        Assert.That(store.Entries.All(e => e.Password == "" && e.LoginKey == null), Is.True);
        Assert.That(store.Find(Host, "bob")!.Key, Is.EqualTo(device));
        Assert.That(store.PasswordCount, Is.EqualTo(0));
        Assert.That(FileText, Does.Not.Contain("loginKey="));
        Assert.That(new SavedLoginStore(StorePath).PasswordCount, Is.EqualTo(0));
    }

    [Test]
    public void PasswordCount_CountsKeysAndLegacyTexts()
    {
        var store = new SavedLoginStore(StorePath);
        store.Save(Login(Host, "bob", "", loginKey: MadeUpKey()));
        store.Save(Login("lnl:b:1", "bob", "legacy text"));
        store.Save(Login("lnl:c:1", "bob", "legacy text", loginKey: MadeUpKey(9)));
        store.Save(Login("lnl:d:1", "bob", "", DeviceKey.Create(), true));

        Assert.That(store.PasswordCount, Is.EqualTo(3));
        Assert.That(store.Count, Is.EqualTo(4));
    }

    [Test]
    public void ALoginKeyTheProtectorCannotEncrypt_IsLeftOut()
    {
        var loginKey = MadeUpKey();
        foreach (var protector in new[] { new FakeProtector { FailProtect = true }, new FakeProtector { Throw = true } })
        {
            var reports = new List<string>();
            var store = new SavedLoginStore(StorePath, writeFailed: reports.Add, protector: protector);
            Assert.That(store.Save(Login(Host, "bob", "", loginKey: loginKey)), Is.True);
            Assert.That(FileText, Does.Not.Contain("loginKey=").And.Not.Contain(loginKey.Format()));
            Assert.That(store.Find(Host, "bob")!.LoginKey, Is.SameAs(loginKey), "this session keeps it");
            Assert.That(reports, Is.EqualTo(new[] { SavedLoginStore.NotProtectedReport }), "reported, with no value");
        }
    }
}
