using System.Reflection;
using Multiplayer.Common;
using Multiplayer.Common.Accounts.Client;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

[TestFixture]
public class ClientLoginPolicyTest
{
    private const string Host = "lnl:tunnel.example.invalid:30502";
    private const string Phrase = "a long phrase here";
    private const string NewPhrase = "another long phrase";

    private TempDataDir dir = null!;
    private Action<string>? oldRestrict;
    private SavedLoginStore store = null!;
    private ClientLoginPolicy policy = null!;

    [SetUp]
    public void SetUp()
    {
        dir = new TempDataDir();
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        store = new SavedLoginStore(dir.File(SavedLoginStore.FileName));
        policy = new ClientLoginPolicy(store);
    }

    [TearDown]
    public void TearDown()
    {
        AtomicFile.RestrictToOwner = oldRestrict;
        dir.Dispose();
    }

    // Made-up salt and key bytes; start tells two keys apart.
    private static SavedKey MadeUpKey(byte start = 7) => new(50000,
        Enumerable.Range(0, 16).Select(i => (byte)(start + i)).ToArray(),
        Enumerable.Range(0, 32).Select(i => (byte)(start * 3 + i)).ToArray());

    private LoginStart Connect(bool hasPassword = true, bool standalone = true, bool shift = false) =>
        policy.OnProtocolOk(Host, "Bob", hasPassword, standalone, shift);

    private LoginStart ConnectIn(LoginMode mode, bool shift = false) =>
        policy.OnProtocolOk(Host, "Bob", true, true, shift, mode);

    /// <summary>A saved login as this version keeps it: the login key and no text.</summary>
    private SavedKey SaveEntry(string? key = null, bool accounts = false, SavedKey? loginKey = null)
    {
        loginKey ??= MadeUpKey();
        store.Save(new SavedLogin(Host, "bob", "", "", key, accounts, loginKey));
        return loginKey;
    }

    /// <summary>A saved login as v0.1.0 kept it: the password text.</summary>
    private void SaveLegacy(string password = Phrase, string? key = null, bool accounts = false) =>
        store.Save(new SavedLogin(Host, "bob", password, "", key, accounts));

    private SavedLogin Entry => store.Find(Host, "bob")!;

    private void Refuse(string text) => policy.OnRefused(MpDisconnectReason.GenericKeyed, text);

    [Test]
    public void NoPasswordWanted_SendsTheBareName()
    {
        var start = Connect(hasPassword: false);
        Assert.That(start.Send, Is.EqualTo(LoginSend.Bare));
        Assert.That(start.Secrets, Is.Null);
        policy.OnAccepted(null);
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void HostedGame_OpensTheWindow_AndSavesNothing()
    {
        Assert.That(Connect(standalone: false).Send, Is.EqualTo(LoginSend.Window));
        policy.OnSent(LoginForm.Plain, "x", true);
        policy.OnAccepted(MadeUpKey());
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void OnProtocolOk_Saved_GivesTheSavedKey()
    {
        var device = DeviceKey.Create();
        var loginKey = SaveEntry(device, accounts: true);

        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));
        Assert.That(start.Secrets, Is.Not.Null);
        Assert.That(start.Secrets!.Saved, Is.SameAs(loginKey));
        Assert.That(start.Secrets.Password, Is.Null);
        Assert.That(start.Secrets.DeviceKey, Is.EqualTo(device));
        Assert.That(start.Secrets.ServerPassword, Is.Null);
        Assert.That(start.Secrets.NewPassword, Is.Null);
    }

    [Test]
    public void OnProtocolOk_SavedLegacyText_GivesTheText()
    {
        SaveLegacy();
        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));
        Assert.That(start.Secrets!.Password, Is.EqualTo(Phrase));
        Assert.That(start.Secrets.Saved, Is.Null);
        Assert.That(start.Secrets.DeviceKey, Is.Null, "a server that is neither an accounts server nor shared");

        var device = DeviceKey.Create();
        SaveLegacy(key: device, accounts: true);
        start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));
        Assert.That(start.Secrets!.Password, Is.EqualTo(Phrase));
        Assert.That(start.Secrets.DeviceKey, Is.EqualTo(device));
    }

    [Test]
    public void NoEntry_OpensTheWindowInLogInMode()
    {
        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(start.Secrets, Is.Null);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
    }

    [Test]
    public void EntryWithoutKeyOrText_OpensTheWindow()
    {
        store.Save(new SavedLogin(Host, "bob", "", "", DeviceKey.Create(), true));
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
    }

    [Test]
    public void EnterPassword_OpensTheWindowOnce()
    {
        SaveEntry();
        policy.RequestWindow(LoginWindowMode.LogIn);
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowRequested, Is.False);
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void ManualLogin_OpensTheWindowDespiteASavedEntry()
    {
        SaveEntry();
        var start = Connect(shift: true);
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(start.Secrets, Is.Null);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void ChangeFromTheSettingsPage_OpensTheChangeWindowForThatServerOnly()
    {
        SaveEntry();
        store.Save(new SavedLogin("lnl:other:1", "bob", "", "", LoginKey: MadeUpKey(9)));
        policy.RequestWindowFor(Host, "bob", LoginWindowMode.Change);

        Assert.That(policy.OnProtocolOk("lnl:other:1", "bob", true, true, false).Send, Is.EqualTo(LoginSend.Saved));
        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.Change));
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void ForgetOne_KeepsTheOthers()
    {
        SaveEntry();
        var other = MadeUpKey(9);
        store.Save(new SavedLogin("lnl:other:1", "bob", "", "", LoginKey: other));
        store.ForgetPassword(Host, "bob");
        Assert.That(Entry.LoginKey, Is.Null);
        Assert.That(store.Find("lnl:other:1", "bob")!.LoginKey, Is.SameAs(other));
        Assert.That(store.PasswordCount, Is.EqualTo(1));
    }

    [Test]
    public void Builders_CarryTheTextsAndTheDeviceKey()
    {
        var key = DeviceKey.Create();
        store.Save(new SavedLogin(Host, "bob", "", "", key, true));
        Connect();

        var plain = policy.BuildPlain("x");
        Assert.That((plain.Password, plain.Saved, plain.ServerPassword, plain.NewPassword, plain.DeviceKey),
            Is.EqualTo(("x", (SavedKey?)null, (string?)null, (string?)null, key)));

        var set = policy.BuildSet("srv", "new phrase here");
        Assert.That((set.Password, set.Saved, set.ServerPassword, set.NewPassword, set.DeviceKey),
            Is.EqualTo(((string?)null, (SavedKey?)null, "srv", "new phrase here", key)));

        var change = policy.BuildChange("old", "new");
        Assert.That((change.Password, change.Saved, change.ServerPassword, change.NewPassword, change.DeviceKey),
            Is.EqualTo(("old", (SavedKey?)null, (string?)null, "new", key)));

        store.Save(new SavedLogin(Host, "bob", "", ""));
        Connect();
        Assert.That(policy.BuildPlain("x").DeviceKey, Is.Null, "a plain server gets no device key");
        Assert.That(policy.BuildSet("srv", "new phrase here").DeviceKey, Is.Not.Null, "a set-up always carries one");

        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", null, "long\nphrase here", "long\nphrase here"),
            Is.EqualTo(NewPasswordCheck.ControlCharacter));
    }

    [Test]
    public void IntentOf_MapsEachForm()
    {
        Assert.That(ClientLoginPolicy.IntentOf(LoginForm.Plain), Is.EqualTo(LoginIntent.Login));
        Assert.That(ClientLoginPolicy.IntentOf(LoginForm.Set), Is.EqualTo(LoginIntent.SetPassword));
        Assert.That(ClientLoginPolicy.IntentOf(LoginForm.Change), Is.EqualTo(LoginIntent.ChangePassword));
    }

    [Test]
    public void TheBuiltSecrets_MakeAnExchangeOfTheFormsIntent()
    {
        Connect();
        Assert.DoesNotThrow(() => new ClientLoginExchange("bob", ClientLoginPolicy.IntentOf(LoginForm.Plain),
            LoginMode.Accounts, policy.BuildPlain(Phrase)));
        Assert.DoesNotThrow(() => new ClientLoginExchange("bob", ClientLoginPolicy.IntentOf(LoginForm.Set),
            LoginMode.Accounts, policy.BuildSet(Phrase, NewPhrase)));
        Assert.DoesNotThrow(() => new ClientLoginExchange("bob", ClientLoginPolicy.IntentOf(LoginForm.Change),
            LoginMode.Accounts, policy.BuildChange(Phrase, NewPhrase)));
    }

    [Test]
    public void CheckNewPassword()
    {
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", "srv", "short phrase", "short phrase"),
            Is.EqualTo(NewPasswordCheck.Ok));
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", "srv", "eleven char", "eleven char"),
            Is.EqualTo(NewPasswordCheck.TooShort));
        var long129 = new string('a', 129);
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", "srv", long129, long129),
            Is.EqualTo(NewPasswordCheck.TooLong));
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", "srv", "abc\tdef ghi jkl", "abc\tdef ghi jkl"),
            Is.EqualTo(NewPasswordCheck.ControlCharacter));
        Assert.That(ClientLoginPolicy.CheckNewPassword("Bobbybobbyboo", null, "bobbyBOBBYboo", "bobbyBOBBYboo"),
            Is.EqualTo(NewPasswordCheck.SameAsName));
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", "the server phrase", "the server phrase",
            "the server phrase"), Is.EqualTo(NewPasswordCheck.SameAsServerPassword));
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", null, "password1234", "password1234"),
            Is.EqualTo(NewPasswordCheck.Common));
        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", "srv", "short phrase", "short phrasf"),
            Is.EqualTo(NewPasswordCheck.Mismatch));
    }

    [Test]
    public void OnAccepted_SavesTheKeyAndNoText()
    {
        Connect();
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        var loginKey = MadeUpKey();
        policy.OnAccepted(loginKey);

        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.Accounts, Is.False);
        Assert.That(Entry.Key, Is.Null);
        Assert.That(File.ReadAllText(dir.File(SavedLoginStore.FileName)), Does.Not.Contain(Phrase));
    }

    [Test]
    public void AcceptedSet_SavesTheNewKey_TheDeviceKeyAndTheMark()
    {
        Connect();
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        var loginKey = MadeUpKey();
        policy.OnAccepted(loginKey);

        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.Accounts, Is.True);
        Assert.That(Entry.Key, Is.EqualTo(set.DeviceKey));
        Assert.That(DeviceKey.IsValid(Entry.Key), Is.True);
    }

    [Test]
    public void AcceptedChange_ReplacesTheKey()
    {
        var device = DeviceKey.Create();
        SaveEntry(device, accounts: true);
        Connect(shift: true);
        var change = policy.BuildChange(Phrase, NewPhrase);
        Assert.That(change.DeviceKey, Is.EqualTo(device));
        policy.OnSent(LoginForm.Change, NewPhrase, true);
        var newKey = MadeUpKey(50);
        policy.OnAccepted(newKey);

        Assert.That(Entry.LoginKey, Is.SameAs(newKey));
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.Key, Is.EqualTo(device));
        Assert.That(Entry.Accounts, Is.True);
        Assert.That(store.Count, Is.EqualTo(1));
    }

    [Test]
    public void OnAccepted_RememberOff_SavesNoKey()
    {
        var device = DeviceKey.Create();
        SaveEntry(device, accounts: true);
        Connect(shift: true);
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, false);
        policy.OnAccepted(MadeUpKey(50));

        Assert.That(Entry.LoginKey, Is.Null, "the earlier key goes too");
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.Key, Is.EqualTo(device));
        Assert.That(Entry.Accounts, Is.True);
        Assert.That(store.PasswordCount, Is.EqualTo(0));
    }

    [Test]
    public void AcceptedWithRememberOff_AndNothingToKeep_SavesNoEntry()
    {
        Connect();
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, false);
        policy.OnAccepted(MadeUpKey());
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void OnAccepted_SavedLegacy_ReplacesTheTextWithTheKey()
    {
        // Review Focus 5: a password saved by v0.1.0 logs in once more and is then replaced by the key.
        var device = DeviceKey.Create();
        SaveLegacy(key: device, accounts: true);
        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));
        Assert.That(start.Secrets!.Password, Is.EqualTo(Phrase));

        var loginKey = MadeUpKey();
        policy.OnAccepted(loginKey);

        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
        Assert.That(Entry.Key, Is.EqualTo(device));
        Assert.That(Entry.Accounts, Is.True);
        Assert.That(File.ReadAllText(dir.File(SavedLoginStore.FileName)), Does.Not.Contain(Phrase));

        var next = Connect();
        Assert.That(next.Secrets!.Saved!.Format(), Is.EqualTo(loginKey.Format()));
        Assert.That(next.Secrets.Password, Is.Null);
    }

    [Test]
    public void AcceptedSavedKey_WithTheSameKey_WritesNothing()
    {
        var loginKey = SaveEntry(DeviceKey.Create(), accounts: true);
        var file = dir.File(SavedLoginStore.FileName);
        var before = File.ReadAllBytes(file);
        var entries = store.Entries.ToArray();

        Connect();
        policy.OnAccepted(new SavedKey(loginKey.Iterations, (byte[])loginKey.Salt.Clone(),
            (byte[])loginKey.SaltedPassword.Clone()));

        Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
        Assert.That(store.Entries, Is.EqualTo(entries));
    }

    [Test]
    public void AcceptedSaved_WithAnotherKey_SavesIt()
    {
        SaveEntry(DeviceKey.Create(), accounts: true);
        Connect();
        var other = MadeUpKey(50);
        policy.OnAccepted(other);
        Assert.That(Entry.LoginKey, Is.SameAs(other));
    }

    [Test]
    public void AcceptedSavedLegacy_WithoutAKey_KeepsTheText()
    {
        SaveLegacy();
        Connect();
        policy.OnAccepted(null);
        Assert.That(Entry.Password, Is.EqualTo(Phrase));
        Assert.That(Entry.LoginKey, Is.Null);
    }

    [Test]
    public void AcceptedSavedLegacy_SavesADeviceKeyMadeForThisSend()
    {
        SaveLegacy(accounts: true);
        var start = Connect();
        Assert.That(DeviceKey.IsValid(start.Secrets!.DeviceKey), Is.True);
        policy.OnAccepted(MadeUpKey());
        Assert.That(Entry.Key, Is.EqualTo(start.Secrets.DeviceKey));
        Assert.That(Entry.Password, Is.EqualTo(""));
    }

    [Test]
    public void DeviceKey_IsSentOnlyToAnAccountServer_AndKeptWithRememberOff()
    {
        Connect();
        Assert.That(policy.BuildPlain("typed phrase").DeviceKey, Is.Null);
        policy.OnSent(LoginForm.Plain, "typed phrase", true);
        policy.OnAccepted(MadeUpKey());
        Assert.That(Entry.Accounts, Is.False);

        Connect(shift: true);
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, false);
        policy.OnAccepted(MadeUpKey(50));
        var entry = Entry;
        Assert.That(entry.Accounts, Is.True);
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.LoginKey, Is.Null);
        Assert.That(entry.Key, Is.EqualTo(set.DeviceKey));

        Connect();
        Assert.That(policy.BuildPlain("typed phrase").DeviceKey, Is.EqualTo(entry.Key));
    }

    [Test]
    public void SetupRequired_AfterATypedSend_FillsTheTypedText()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, "the server phrase", true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferSetUp));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(Entry.Accounts, Is.True);

        var start = Connect();
        Assert.That(Entry.Password, Is.Empty);
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
        Assert.That(policy.WindowRequested, Is.False);
    }

    [Test]
    public void SetupRequired_AfterASavedSend_OpensSetUpWithNoFill()
    {
        // A saved login holds a key, so the set-up window has no text to fill. A text from v0.1.0 is not filled either.
        foreach (var legacy in new[] { false, true })
        {
            if (legacy) SaveLegacy("the server phrase");
            else SaveEntry();

            Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved), legacy ? "legacy" : "key");
            var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired);
            Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferSetUp));
            Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
            Assert.That(policy.ServerPasswordFill, Is.Null);
            Assert.That(Entry.Accounts, Is.True);

            var start = Connect();
            Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
            Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
            Assert.That(policy.ServerPasswordFill, Is.Null);
        }
    }

    [Test]
    public void T12_OffersSetUpWithoutAServerPassword()
    {
        SaveEntry(accounts: true);
        Connect();
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.LoginReset);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferSetUp));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.Null);
        Assert.That(policy.WindowRequested, Is.True);
    }

    [Test]
    public void T12WhileJoined_AfterAnAcceptedLogin_OffersSetUpAndForgetsKeyAndText()
    {
        SaveEntry(key: "AAAAAAAAAAAAAAAAAAAAAA", accounts: true);
        Connect();
        policy.OnAccepted(null);
        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.LoginReset),
            Is.EqualTo(RefusalOutcome.ShowAsUsual));

        policy.OnResetWhileJoined(Host, "Bob");
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.Null);
        var entry = Entry;
        Assert.That(entry.Password, Is.Empty);
        Assert.That(entry.LoginKey, Is.Null);
        Assert.That(entry.Key, Is.EqualTo("AAAAAAAAAAAAAAAAAAAAAA"));
        Assert.That(entry.Accounts, Is.True);

        // The next connect to the same server and name opens the set-up window.
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
    }

    [Test]
    public void T12WhileJoined_MarksAnUnmarkedEntry_AndAConnectToAnotherServerDropsTheRequest()
    {
        SaveEntry(key: "AAAAAAAAAAAAAAAAAAAAAA");
        policy.OnResetWhileJoined(Host, "bob");
        Assert.That(Entry.Accounts, Is.True);

        var other = policy.OnProtocolOk("lnl:other.example:30502", "bob", true, true, false);
        Assert.That(other.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(policy.WindowRequested, Is.False);
    }

    [Test]
    public void T3AfterAnotherSend_OffersEnterPassword()
    {
        SaveEntry();
        Connect();
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.HasPassword);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferEnterPassword));
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(Entry.Accounts, Is.True);
    }

    [Test]
    public void T3AfterASetSend_OffersLogInWithTheNewPassword()
    {
        Connect();
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.HasPassword);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferLogIn));

        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Retry));
        Assert.That(start.Secrets!.Password, Is.EqualTo(NewPhrase));
        Assert.That(start.Secrets.Saved, Is.Null);
        Assert.That(start.Secrets.DeviceKey, Is.EqualTo(set.DeviceKey));
        var loginKey = MadeUpKey();
        policy.OnAccepted(loginKey);
        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.Accounts, Is.True);

        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void T3Retry_IsNotSentToAnotherServer()
    {
        Connect();
        policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.HasPassword);

        var other = policy.OnProtocolOk("lnl:other:1", "Bob", true, true, false);
        Assert.That(other.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(other.Secrets, Is.Null);
        policy.OnRefused(MpDisconnectReason.ServerFull, null);

        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
    }

    [Test]
    public void T1Fill_IsNotOfferedOnAnotherServer()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, "the server phrase", true);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired);

        var other = policy.OnProtocolOk("lnl:other:1", "Bob", true, true, false);
        Assert.That(other.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowRequested, Is.False);
        Assert.That(policy.ServerPasswordFill, Is.Null);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
    }

    [Test]
    public void T3Retry_WithRememberOff_SavesNoKey()
    {
        Connect();
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, false);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.HasPassword);

        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Retry));
        policy.OnAccepted(MadeUpKey());
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.LoginKey, Is.Null);
        Assert.That(Entry.Key, Is.EqualTo(set.DeviceKey));
        Assert.That(Entry.Accounts, Is.True);
    }

    [Test]
    public void T13_ShowsAsUsualAndMarksTheServer()
    {
        Connect();
        policy.BuildSet("srv", "short");
        policy.OnSent(LoginForm.Set, "short", true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.PasswordNotAllowed);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.ShowAsUsual));
        Assert.That(Entry.Accounts, Is.True);
    }

    [Test]
    public void BadGamePassword_AfterASavedSend_ForgetsKeyAndText()
    {
        var device = DeviceKey.Create();
        store.Save(new SavedLogin(Host, "bob", Phrase, "", device, true, MadeUpKey()));
        Connect();
        var outcome = policy.OnRefused(MpDisconnectReason.BadGamePassword, null);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.SavedForgotten));
        var entry = Entry;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.LoginKey, Is.Null);
        Assert.That(entry.Key, Is.EqualTo(device));
        Assert.That(entry.Accounts, Is.True);
    }

    [Test]
    public void BadPassword_AfterTypedText_OffersEnterPassword_AndKeepsTheSavedKey()
    {
        var loginKey = SaveEntry();
        Connect(shift: true);
        policy.OnSent(LoginForm.Plain, "wrong phrase here", true);
        var outcome = policy.OnRefused(MpDisconnectReason.BadGamePassword, null);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferEnterPassword));
        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
    }

    [Test]
    public void T5AndOtherRefusals_ChangeNoEntry()
    {
        SaveEntry();
        var before = store.Entries.ToArray();
        foreach (var (reason, text) in new (MpDisconnectReason, string?)[]
                 {
                     (MpDisconnectReason.ServerFull, null),
                     (MpDisconnectReason.GenericKeyed, AccountTexts.Banned),
                     (MpDisconnectReason.GenericKeyed, AccountTexts.Locked),
                     (MpDisconnectReason.GenericKeyed, "other"),
                 })
        {
            Connect();
            Assert.That(policy.OnRefused(reason, text), Is.EqualTo(RefusalOutcome.ShowAsUsual));
        }

        Assert.That(store.Entries, Is.EqualTo(before));
        Assert.That(policy.WindowRequested, Is.False);
    }

    // Fix wave item 1: a server with hasPassword on and no key refuses every login with its own text. A saved login
    // that meets it is kept, in both login modes, and no window is requested.
    [TestCase(LoginMode.SharedPassword)]
    [TestCase(LoginMode.Accounts)]
    public void NoPasswordSetRefusal_KeepsTheSavedLogin(LoginMode mode)
    {
        var loginKey = SaveEntry(accounts: mode == LoginMode.Accounts);
        Assert.That(ConnectIn(mode).Send, Is.EqualTo(LoginSend.Saved));

        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, ServerPasswordSetting.NoPasswordSetRefusal);

        Assert.That(outcome, Is.EqualTo(RefusalOutcome.ShowAsUsual));
        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
        Assert.That(policy.WindowRequested, Is.False);
    }

    [Test]
    public void HostedServer_NeverSaves()
    {
        Connect(standalone: false);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired),
            Is.EqualTo(RefusalOutcome.ShowAsUsual));
        Connect(standalone: false);
        Assert.That(policy.OnRefused(MpDisconnectReason.BadGamePassword, null), Is.EqualTo(RefusalOutcome.ShowAsUsual));
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void ARequestForThisServer_KeepsItsModeAcrossAConnectElsewhere()
    {
        policy.RequestWindowFor(Host, "bob", LoginWindowMode.Change);
        policy.OnProtocolOk("lnl:other:1", "bob", true, true, false);
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.Change));
    }

    [Test]
    public void AShiftConnectElsewhere_LeavesARequestForThisServer()
    {
        SaveEntry();
        policy.RequestWindowFor(Host, "bob", LoginWindowMode.Change);
        policy.OnProtocolOk("lnl:other:1", "bob", true, true, true);
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.Change));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void T3AfterASetSend_OnAnEntryWithoutAKey_KeepsTheSentKey(bool accounts)
    {
        SaveLegacy(Phrase, key: null, accounts: accounts);
        Connect();
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        Refuse(AccountTexts.HasPassword);
        Assert.That(Entry.Key, Is.EqualTo(set.DeviceKey));

        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Retry));
        Assert.That(start.Secrets!.Password, Is.EqualTo(NewPhrase));
        Assert.That(start.Secrets.DeviceKey, Is.EqualTo(set.DeviceKey));
    }

    [Test]
    public void ARefusalsRetryAndRequest_AreDroppedForAnotherNameOnTheSameServer()
    {
        Connect();
        policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        Refuse(AccountTexts.HasPassword);
        var carol = policy.OnProtocolOk(Host, "Carol", true, true, false);
        Assert.That(carol.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(carol.Secrets, Is.Null);
        policy.OnRefused(MpDisconnectReason.ServerFull, null);
        Assert.That(Connect().Send, Is.Not.EqualTo(LoginSend.Retry));

        policy.OnSent(LoginForm.Plain, "the server phrase", true);
        Refuse(AccountTexts.SetupRequired);
        // The refusal itself made the request and the fill, so the assertions below can fail.
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
        policy.OnProtocolOk(Host, "Carol", true, true, false);
        Assert.That(policy.WindowRequested, Is.False);
        Assert.That(policy.ServerPasswordFill, Is.Null);
    }

    [Test]
    public void ShiftDropsAPendingRetry()
    {
        Connect();
        policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        Refuse(AccountTexts.HasPassword);
        Assert.That(Connect(shift: true).Send, Is.EqualTo(LoginSend.Window));
        Assert.That(Connect().Send, Is.Not.EqualTo(LoginSend.Retry));
    }

    [Test]
    public void BadPasswordAfterAWindowSend_MakesNoRequest()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, "wrong phrase here", true);
        Assert.That(policy.OnRefused(MpDisconnectReason.BadGamePassword, null),
            Is.EqualTo(RefusalOutcome.OfferEnterPassword));
        Assert.That(policy.WindowRequested, Is.False);
    }

    [Test]
    public void ReadRefusal()
    {
        static byte[] Bytes(MpDisconnectReason reason, byte[]? data = null) =>
            new ServerDisconnectPacket { reason = reason, data = data ?? [] }.Serialize().data;

        var t1 = ClientLoginPolicy.ReadRefusal(Bytes(MpDisconnectReason.GenericKeyed,
            ByteWriter.GetBytes(AccountTexts.SetupRequired)));
        Assert.That(t1, Is.EqualTo((MpDisconnectReason.GenericKeyed, (string?)AccountTexts.SetupRequired)));
        var t12 = ClientLoginPolicy.ReadRefusal(Bytes(MpDisconnectReason.GenericKeyed,
            ByteWriter.GetBytes(AccountTexts.LoginReset)));
        Assert.That(t12!.Value.Text, Is.EqualTo(AccountTexts.LoginReset));
        var other = ClientLoginPolicy.ReadRefusal(Bytes(MpDisconnectReason.GenericKeyed, ByteWriter.GetBytes("other")));
        Assert.That(other!.Value.Text, Is.EqualTo("other"));
        var bad = ClientLoginPolicy.ReadRefusal(Bytes(MpDisconnectReason.BadGamePassword));
        Assert.That(bad!.Value.Reason, Is.EqualTo(MpDisconnectReason.BadGamePassword));
        Assert.That(bad.Value.Text, Is.Null);

        Assert.That(ClientLoginPolicy.ReadRefusal(null), Is.Null);
        var whole = Bytes(MpDisconnectReason.GenericKeyed, ByteWriter.GetBytes(AccountTexts.SetupRequired));
        Assert.That(ClientLoginPolicy.ReadRefusal(whole.Take(whole.Length - 10).ToArray()), Is.Null);
    }

    [Test]
    public void ServerMode_StartsUnspecified_AndFollowsEachProtocolOk()
    {
        Assert.That(policy.ServerMode, Is.EqualTo(LoginMode.Unspecified));
        ConnectIn(LoginMode.Accounts);
        Assert.That(policy.ServerMode, Is.EqualTo(LoginMode.Accounts));
        ConnectIn(LoginMode.SharedPassword);
        Assert.That(policy.ServerMode, Is.EqualTo(LoginMode.SharedPassword));
        Connect();
        Assert.That(policy.ServerMode, Is.EqualTo(LoginMode.Unspecified), "a call without a mode is an older server");
    }

    [Test]
    public void ServerMode_SurvivesRefusalsAndAcceptance()
    {
        foreach (var mode in new[] { LoginMode.SharedPassword, LoginMode.Accounts })
        {
            ConnectIn(mode);
            policy.OnSent(LoginForm.Plain, "x", true);
            policy.OnRefused(MpDisconnectReason.BadGamePassword, null);
            Assert.That(policy.ServerMode, Is.EqualTo(mode));

            ConnectIn(mode);
            policy.OnSent(LoginForm.Plain, "x", true);
            policy.OnAccepted(MadeUpKey());
            Assert.That(policy.ServerMode, Is.EqualTo(mode));
        }
    }

    [Test]
    public void SharedPassword_TurnsAChangeRequestIntoLogIn()
    {
        policy.RequestWindowFor(Host, "bob", LoginWindowMode.Change);
        var start = ConnectIn(LoginMode.SharedPassword);

        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(policy.ServerPasswordFill, Is.Null);
    }

    [Test]
    public void SharedPassword_TurnsAT1SetUpRequestIntoLogIn_WithNoFill()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, "the server phrase", true);
        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired),
            Is.EqualTo(RefusalOutcome.OfferSetUp));

        var start = ConnectIn(LoginMode.SharedPassword);

        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(policy.ServerPasswordFill, Is.Null);
    }

    [Test]
    public void SharedPassword_TurnsASetUpRequestWithNoNameIntoLogIn()
    {
        policy.RequestWindow(LoginWindowMode.SetUp);
        ConnectIn(LoginMode.SharedPassword);

        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(policy.ServerPasswordFill, Is.Null);
    }

    [TestCase(LoginMode.Accounts)]
    [TestCase(LoginMode.Unspecified)]
    public void AccountsAndUnspecified_KeepTheRequestedMode(LoginMode mode)
    {
        policy.RequestWindowFor(Host, "bob", LoginWindowMode.Change);
        ConnectIn(mode);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.Change));

        Connect();
        policy.OnSent(LoginForm.Plain, "the server phrase", true);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired);
        ConnectIn(mode);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
    }

    [Test]
    public void SharedPassword_StillSendsASavedLogin()
    {
        SaveEntry();
        Assert.That(ConnectIn(LoginMode.SharedPassword).Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void SharedPassword_SendsTheSavedLoginWithTheDeviceKey()
    {
        // The server keeps a reserve for devices that logged in before, which a guesser cannot claim.
        foreach (var legacy in new[] { true, false })
        {
            store.ForgetAllPasswords();
            if (legacy) SaveLegacy();
            else SaveEntry();

            var start = ConnectIn(LoginMode.SharedPassword);
            Assert.That(DeviceKey.IsValid(start.Secrets!.DeviceKey), Is.True, legacy ? "legacy" : "key");
            policy.OnAccepted(MadeUpKey());
            Assert.That(Entry.Key, Is.EqualTo(start.Secrets.DeviceKey));
            Assert.That(Entry.Accounts, Is.False);
        }
    }

    [Test]
    public void SharedPassword_TypedPasswordCarriesTheDeviceKey_AndTheKeyIsKept()
    {
        ConnectIn(LoginMode.SharedPassword);
        var secrets = policy.BuildPlain(Phrase);
        Assert.That(DeviceKey.IsValid(secrets.DeviceKey), Is.True);
        policy.OnSent(LoginForm.Plain, Phrase, remember: false);
        policy.OnAccepted(MadeUpKey());

        ConnectIn(LoginMode.SharedPassword);
        var again = policy.BuildPlain(Phrase);

        Assert.That(again.DeviceKey, Is.EqualTo(secrets.DeviceKey));
        Assert.That(Entry.Password, Is.Empty);
        Assert.That(Entry.LoginKey, Is.Null);
        Assert.That(Entry.Accounts, Is.False);
    }

    [Test]
    public void OlderOrHostedServer_GetsNoDeviceKey()
    {
        SaveLegacy();
        var start = Connect();
        Assert.That(start.Secrets!.Password, Is.EqualTo(Phrase));
        Assert.That(start.Secrets.DeviceKey, Is.Null);
    }

    [Test]
    public void LayoutFor_EachMode()
    {
        var shared = ClientLoginPolicy.LayoutFor(LoginMode.SharedPassword);
        Assert.That(shared.ShowLinks, Is.False);
        Assert.That(shared.PasswordLabel, Is.EqualTo("Server password"));
        Assert.That(shared.Title, Is.EqualTo("Enter the server password"));
        Assert.That(shared.HintLine,
            Is.EqualTo("This server has one shared password. Type the server password the owner sent you."));

        var accounts = ClientLoginPolicy.LayoutFor(LoginMode.Accounts);
        Assert.That(accounts.ShowLinks, Is.True);
        Assert.That(accounts.PasswordLabel, Is.EqualTo("Password"));
        Assert.That(accounts.Title, Is.EqualTo("Log in"));
        Assert.That(accounts.HintLine, Is.EqualTo(
            "Type your own password. First time here? Choose \"Set up my login\" below and have the server password the owner sent you ready."));

        foreach (var mode in new[] { LoginMode.Unspecified, LoginMode.None })
        {
            var today = ClientLoginPolicy.LayoutFor(mode);
            Assert.That(today.ShowLinks, Is.True, mode.ToString());
            Assert.That(today.PasswordLabel, Is.EqualTo("Password"), mode.ToString());
            Assert.That(today.HintLine, Is.Null, mode.ToString());
            Assert.That(today.Title, Is.EqualTo("Log in"), mode.ToString());
        }
    }

    [Test]
    public void WrongPasswordLine_PerMode()
    {
        Assert.That(ClientLoginPolicy.WrongPasswordLine(LoginMode.SharedPassword),
            Is.EqualTo("Wrong server password. Check it with the owner and try again."));
        Assert.That(ClientLoginPolicy.WrongPasswordLine(LoginMode.Accounts), Is.EqualTo(ClientLoginPolicy.WrongLoginLine));
        Assert.That(ClientLoginPolicy.WrongPasswordLine(LoginMode.Unspecified), Is.EqualTo(ClientLoginPolicy.WrongLoginLine));
        Assert.That(ClientLoginPolicy.WrongPasswordLine(LoginMode.None), Is.EqualTo(ClientLoginPolicy.WrongLoginLine));
    }

    [Test]
    public void PasswordAdviceLine_SaysNothingAboutPlainText()
    {
        Assert.That(ClientLoginPolicy.PasswordAdviceLine, Does.Not.Contain("not encrypted"));
        Assert.That(ClientLoginPolicy.PasswordAdviceLine, Is.EqualTo(
            "Use 12 to 128 characters. A phrase of several words works well. Use a password that you use nowhere else."));
    }

    [Test]
    public void ServerNotProvedLine_IsTheLeadsText()
    {
        Assert.That(ClientLoginPolicy.ServerNotProvedLine, Is.EqualTo(
            "The server did not prove that it holds this password. The game left without logging in."));
    }

    [Test]
    public void T14_AfterASetSend_OffersEnterPassword_AndLeavesTheStoreFileIdentical()
    {
        SaveLegacy(accounts: false);
        var file = dir.File(SavedLoginStore.FileName);
        var before = File.ReadAllBytes(file);
        var entries = store.Entries.ToArray();

        ConnectIn(LoginMode.Unspecified, shift: true);
        policy.OnSent(LoginForm.Set, "new phrase here", true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.NoPersonalPasswords);

        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferEnterPassword));
        Assert.That(store.Entries, Is.EqualTo(entries));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
        Assert.That(Entry.Accounts, Is.False);
        Assert.That(policy.WindowRequested, Is.False);
    }

    [Test]
    public void T14_AfterEveryKindOfAttempt_OffersEnterPassword_AndWritesNoStoreFile()
    {
        var file = dir.File(SavedLoginStore.FileName);
        foreach (var form in new[] { LoginForm.Plain, LoginForm.Set, LoginForm.Change })
        {
            Connect();
            policy.OnSent(form, "some phrase here", true);
            Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.NoPersonalPasswords),
                Is.EqualTo(RefusalOutcome.OfferEnterPassword), form.ToString());
        }

        Assert.That(store.Count, Is.EqualTo(0));
        Assert.That(File.Exists(file), Is.False);

        SaveEntry();
        var saved = store.Entries.ToArray();
        Connect();
        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.NoPersonalPasswords),
            Is.EqualTo(RefusalOutcome.OfferEnterPassword), "a saved login");
        Assert.That(store.Entries, Is.EqualTo(saved));
    }

    [Test]
    public void T14_OnAHostedGame_ShowsAsUsual()
    {
        Connect(standalone: false);
        policy.OnSent(LoginForm.Plain, "x", true);
        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.NoPersonalPasswords),
            Is.EqualTo(RefusalOutcome.ShowAsUsual));
    }

    // ---- P10: the typed password is kept in memory only until the first accepted login ----

    /// <summary>Every string the policy holds, in its own fields and in the fields of its private attempt.</summary>
    private static List<string> TextsHeldBy(object target, int depth = 0)
    {
        var texts = new List<string>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(flags | BindingFlags.DeclaredOnly))
            {
                var value = field.GetValue(target);
                if (value is string text) texts.Add(text);
                else if (depth == 0 && value != null && field.FieldType.IsNested &&
                         field.FieldType.DeclaringType == typeof(ClientLoginPolicy))
                    texts.AddRange(TextsHeldBy(value, depth + 1));
            }
        }

        return texts;
    }

    [Test]
    public void OnAccepted_DropsTheTypedTexts()
    {
        foreach (var form in new[] { LoginForm.Plain, LoginForm.Set, LoginForm.Change })
        {
            Connect(shift: true);
            var typed = form == LoginForm.Plain ? Phrase : NewPhrase;
            policy.OnSent(form, typed, true);
            Assert.That(TextsHeldBy(policy), Does.Contain(typed), "the check can see the attempt");

            policy.OnAccepted(MadeUpKey());
            Assert.That(TextsHeldBy(policy), Does.Not.Contain(typed), form.ToString());
            Assert.That(TextsHeldBy(policy), Does.Not.Contain(Phrase), form.ToString());
        }
    }

    [Test]
    public void OnAccepted_AfterARetry_DropsTheRetriedText()
    {
        Connect();
        policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        Refuse(AccountTexts.HasPassword);
        Assert.That(TextsHeldBy(policy), Does.Contain(NewPhrase));

        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Retry));
        policy.OnAccepted(MadeUpKey());
        Assert.That(TextsHeldBy(policy), Does.Not.Contain(NewPhrase));
    }

    [Test]
    public void OnNotProved_DropsTheAttempt_AndChangesNoEntry()
    {
        var loginKey = SaveEntry(DeviceKey.Create(), accounts: true);
        var file = dir.File(SavedLoginStore.FileName);
        var before = File.ReadAllBytes(file);

        Connect(shift: true);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        policy.OnNotProved();

        Assert.That(TextsHeldBy(policy), Does.Not.Contain(Phrase));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
        Assert.That(Entry.LoginKey, Is.SameAs(loginKey));
        Assert.That(policy.OnRefused(MpDisconnectReason.BadGamePassword, null), Is.EqualTo(RefusalOutcome.ShowAsUsual),
            "no attempt is left to refuse");
    }

    // ---- Keep trying: whether the game can log in by itself, and the key of a proved login the pin refused ----

    [Test]
    public void LogsInUnattended_NoPassword_IsTrue()
    {
        Assert.That(policy.LogsInUnattended(Host, "Bob", false), Is.True);
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void LogsInUnattended_ASavedLoginKey_IsTrue()
    {
        SaveEntry();
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.True);
    }

    [Test]
    public void LogsInUnattended_ATextVersion010Saved_IsTrue()
    {
        SaveLegacy();
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.True);
    }

    [Test]
    public void LogsInUnattended_AnEntryWithoutASavedLogin_IsFalse()
    {
        store.Save(new SavedLogin(Host, "bob", "", "", DeviceKey.Create(), true));
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.False);
    }

    [Test]
    public void LogsInUnattended_NoEntry_IsFalse()
    {
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.False);
    }

    [Test]
    public void LogsInUnattended_AWindowRequestForThePair_IsFalse_AndChangesNothing()
    {
        SaveEntry();
        store.Save(new SavedLogin("lnl:other:1", "bob", "", "", null, false, MadeUpKey(9)));
        store.Save(new SavedLogin(Host, "carol", "", "", null, false, MadeUpKey(11)));
        policy.RequestWindowFor(Host, "Bob", LoginWindowMode.LogIn);

        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.False, "the window opens for this pair");
        Assert.That(policy.LogsInUnattended("lnl:other:1", "Bob", true), Is.True, "another server");
        Assert.That(policy.LogsInUnattended(Host, "Carol", true), Is.True, "same server, other user");
        Assert.That(policy.WindowRequested, Is.True);

        // The request still opens the window at the next connect.
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Window));
    }

    [Test]
    public void LogsInUnattended_AWindowRequestForNoServer_IsFalseEverywhere()
    {
        SaveEntry();
        policy.RequestWindow(LoginWindowMode.LogIn);
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.False);
        Assert.That(policy.LogsInUnattended(Host, "Bob", false), Is.True, "no password asks for no window");
    }

    [TestCase(ModPin.NoReferenceText)]
    [TestCase(ModPin.NewBuildText)]
    public void APinRefusalAfterAProvedTypedLogin_WithRemember_SavesTheKey(string text)
    {
        Connect();
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        var key = MadeUpKey(40);

        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, text, key), Is.EqualTo(RefusalOutcome.ShowAsUsual));
        Assert.That(Entry.LoginKey!.Format(), Is.EqualTo(key.Format()));
        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.True, "the next attempt logs in with the key");
        Assert.That(TextsHeldBy(policy), Does.Not.Contain(Phrase));
    }

    [Test]
    public void APinRefusalAfterAProvedSavedLogin_ReplacesAVersion010TextWithTheKey()
    {
        SaveLegacy();
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved));
        var key = MadeUpKey(40);

        policy.OnRefused(MpDisconnectReason.GenericKeyed, ModPin.NoReferenceText, key);

        Assert.That(Entry.Password, Is.EqualTo(""));
        Assert.That(Entry.LoginKey!.Format(), Is.EqualTo(key.Format()));
    }

    [Test]
    public void APinRefusalWithoutAProof_SavesNothing()
    {
        Connect();
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, ModPin.NoReferenceText);
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void APinRefusalAfterAProvedLogin_WithRememberOff_SavesNoKey()
    {
        Connect();
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, false);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, ModPin.NewBuildText, MadeUpKey(40));
        Assert.That(store.Count, Is.EqualTo(0));
        Assert.That(policy.LogsInUnattended(Host, "Bob", true), Is.False);
    }

    [TestCase(MpDisconnectReason.GenericKeyed, ModPin.WaitsForAdminText)]
    [TestCase(MpDisconnectReason.GenericKeyed, ModPin.NewBuildText + " ")]
    [TestCase(MpDisconnectReason.GenericKeyed, "other")]
    [TestCase(MpDisconnectReason.GenericKeyed, AccountTexts.Banned)]
    [TestCase(MpDisconnectReason.ServerFull, null)]
    [TestCase(MpDisconnectReason.Generic, ModPin.NoReferenceText)]
    public void AnyOtherRefusalAfterAProvedLogin_SavesNoKey(MpDisconnectReason reason, string? text)
    {
        Connect();
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        policy.OnRefused(reason, text, MadeUpKey(40));
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void APinRefusalOnAHostedGame_SavesNothing()
    {
        Connect(standalone: false);
        policy.OnSent(LoginForm.Plain, Phrase, true);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, ModPin.NoReferenceText, MadeUpKey(40));
        Assert.That(store.Count, Is.EqualTo(0));
    }
}
