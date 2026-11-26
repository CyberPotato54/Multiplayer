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

    private static string KeyOf(string field)
    {
        var lines = field.Split('\n');
        return lines[0] == "key" ? lines[1] : lines[^1];
    }

    private LoginStart Connect(bool hasPassword = true, bool standalone = true, bool shift = false) =>
        policy.OnProtocolOk(Host, "Bob", hasPassword, standalone, shift);

    private void SaveEntry(string password = Phrase, string? key = null, bool accounts = false) =>
        store.Save(new SavedLogin(Host, "bob", password, "", key, accounts));

    private void Refuse(string text) => policy.OnRefused(MpDisconnectReason.GenericKeyed, text);

    [Test]
    public void NoPasswordWanted_SendsTheBareName()
    {
        Assert.That(Connect(hasPassword: false).Send, Is.EqualTo(LoginSend.Bare));
        policy.OnAccepted();
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void HostedGame_OpensTheWindow_AndSavesNothing()
    {
        Assert.That(Connect(standalone: false).Send, Is.EqualTo(LoginSend.Window));
        policy.OnSent(LoginForm.Plain, "x", true);
        policy.OnAccepted();
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void SavedEntry_SendsTheSavedText_AndOpensNoWindow()
    {
        SaveEntry();
        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));
        Assert.That(start.Field, Is.EqualTo(Phrase));

        var key = DeviceKey.Create();
        SaveEntry(key: key, accounts: true);
        start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Saved));
        Assert.That(start.Field, Is.EqualTo("key\n" + key + "\n" + Phrase));
    }

    [Test]
    public void NoEntry_OpensTheWindowInLogInMode()
    {
        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
    }

    [Test]
    public void EntryWithAnEmptyPassword_OpensTheWindow()
    {
        SaveEntry(password: "", key: DeviceKey.Create(), accounts: true);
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
        Assert.That(Connect(shift: true).Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.LogIn));
        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void ChangeFromTheSettingsPage_OpensTheChangeWindowForThatServerOnly()
    {
        SaveEntry();
        store.Save(new SavedLogin("lnl:other:1", "bob", Phrase, ""));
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
        store.Save(new SavedLogin("lnl:other:1", "bob", Phrase, ""));
        store.ForgetPassword(Host, "bob");
        Assert.That(store.Find(Host, "bob")!.Password, Is.EqualTo(""));
        Assert.That(store.Find("lnl:other:1", "bob")!.Password, Is.EqualTo(Phrase));
        Assert.That(store.PasswordCount, Is.EqualTo(1));
    }

    [Test]
    public void Forms_AreBuiltAsTheSpecReadsThem()
    {
        var key = DeviceKey.Create();
        SaveEntry(password: "", key: key, accounts: true);
        Connect();
        Assert.That(policy.BuildPlain("x"), Is.EqualTo("key\n" + key + "\nx"));
        Assert.That(policy.BuildSet("srv", "new phrase here"), Is.EqualTo("set\nsrv\nnew phrase here\n" + key));
        Assert.That(policy.BuildChange("old", "new"), Is.EqualTo("change\nold\nnew\n" + key));

        store.Save(new SavedLogin(Host, "bob", "", ""));
        Connect();
        Assert.That(policy.BuildPlain("x"), Is.EqualTo("x"));

        Assert.That(ClientLoginPolicy.CheckNewPassword("bob", null, "long\nphrase here", "long\nphrase here"),
            Is.EqualTo(NewPasswordCheck.ControlCharacter));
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
    public void AcceptedPlain_WithRemember_SavesThePassword()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, Phrase, true);
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(Phrase));
        Assert.That(entry.Accounts, Is.False);
        Assert.That(entry.Key, Is.Null);
    }

    [Test]
    public void AcceptedSet_SavesTheNewPassword_TheKeyAndTheMark()
    {
        Connect();
        var field = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(NewPhrase));
        Assert.That(entry.Accounts, Is.True);
        Assert.That(entry.Key, Is.EqualTo(KeyOf(field)));
        Assert.That(DeviceKey.IsValid(entry.Key), Is.True);
    }

    [Test]
    public void AcceptedChange_ReplacesTheEntry()
    {
        var key = DeviceKey.Create();
        SaveEntry(key: key, accounts: true);
        Connect(shift: true);
        var field = policy.BuildChange(Phrase, NewPhrase);
        Assert.That(KeyOf(field), Is.EqualTo(key));
        policy.OnSent(LoginForm.Change, NewPhrase, true);
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(NewPhrase));
        Assert.That(entry.Key, Is.EqualTo(key));
        Assert.That(entry.Accounts, Is.True);
        Assert.That(store.Count, Is.EqualTo(1));
    }

    [Test]
    public void AcceptedWithRememberOff_BlanksThePassword_AndKeepsKeyAndMark()
    {
        var key = DeviceKey.Create();
        SaveEntry(key: key, accounts: true);
        Connect(shift: true);
        policy.BuildPlain(Phrase);
        policy.OnSent(LoginForm.Plain, Phrase, false);
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.EqualTo(key));
        Assert.That(entry.Accounts, Is.True);
    }

    [Test]
    public void AcceptedWithRememberOff_AndNothingToKeep_SavesNoEntry()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, Phrase, false);
        policy.OnAccepted();
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void AcceptedSavedText_ChangesNothing()
    {
        SaveEntry();
        Connect();
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(Phrase));
        Assert.That(entry.Key, Is.Null);
        Assert.That(entry.Accounts, Is.False);
    }

    [Test]
    public void AcceptedSavedText_SavesAKeyMadeForThisSend()
    {
        SaveEntry(accounts: true);
        var start = Connect();
        Assert.That(start.Field, Does.StartWith("key\n"));
        policy.OnAccepted();
        Assert.That(store.Find(Host, "bob")!.Key, Is.EqualTo(KeyOf(start.Field!)));
        Assert.That(store.Find(Host, "bob")!.Password, Is.EqualTo(Phrase));
    }

    [Test]
    public void DeviceKey_IsSentOnlyToAnAccountServer_AndKeptWithRememberOff()
    {
        Connect();
        Assert.That(policy.BuildPlain("typed phrase"), Is.EqualTo("typed phrase"));
        policy.OnSent(LoginForm.Plain, "typed phrase", true);
        policy.OnAccepted();
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.False);

        Connect(shift: true);
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, false);
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Accounts, Is.True);
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.EqualTo(KeyOf(set)));

        Connect();
        Assert.That(policy.BuildPlain("typed phrase"), Is.EqualTo("key\n" + entry.Key + "\ntyped phrase"));
    }

    [Test]
    public void T1AfterAPlainPassword_OffersSetUpWithThatPasswordAsServerPassword()
    {
        Connect();
        policy.OnSent(LoginForm.Plain, "the server phrase", true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferSetUp));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.True);

        var start = Connect();
        Assert.That(store.Find(Host, "bob")!.Password, Is.Empty);
        Assert.That(start.Send, Is.EqualTo(LoginSend.Window));
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
        Assert.That(policy.WindowRequested, Is.False);
    }

    [Test]
    public void T1AfterASavedText_OffersSetUpWithTheSavedTextAsServerPassword()
    {
        SaveEntry("the server phrase");
        Connect();
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.SetupRequired);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferSetUp));
        Assert.That(policy.ServerPasswordFill, Is.EqualTo("the server phrase"));
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo("the server phrase"));
        Assert.That(entry.Accounts, Is.True);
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
    public void T12WhileJoined_AfterAnAcceptedLogin_OffersSetUpAndForgetsThePassword()
    {
        SaveEntry(key: "AAAAAAAAAAAAAAAAAAAAAA", accounts: true);
        Connect();
        policy.OnAccepted();
        Assert.That(policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.LoginReset),
            Is.EqualTo(RefusalOutcome.ShowAsUsual));

        policy.OnResetWhileJoined(Host, "Bob");
        Assert.That(policy.WindowRequested, Is.True);
        Assert.That(policy.WindowMode, Is.EqualTo(LoginWindowMode.SetUp));
        Assert.That(policy.ServerPasswordFill, Is.Null);
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.Empty);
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
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.True);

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
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.True);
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
        Assert.That(start.Field, Is.EqualTo("key\n" + KeyOf(set) + "\n" + NewPhrase));
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(NewPhrase));
        Assert.That(entry.Accounts, Is.True);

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
        Assert.That(other.Field, Is.Null);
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
    public void T3Retry_WithRememberOff_SavesNoPassword()
    {
        Connect();
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, false);
        policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.HasPassword);

        Assert.That(Connect().Send, Is.EqualTo(LoginSend.Retry));
        policy.OnAccepted();
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.EqualTo(KeyOf(set)));
        Assert.That(entry.Accounts, Is.True);
    }

    [Test]
    public void T13_ShowsAsUsualAndMarksTheServer()
    {
        Connect();
        policy.BuildSet("srv", "short");
        policy.OnSent(LoginForm.Set, "short", true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.PasswordNotAllowed);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.ShowAsUsual));
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.True);
    }

    [Test]
    public void BadPassword_AfterASavedText_ForgetsIt()
    {
        var key = DeviceKey.Create();
        SaveEntry(key: key, accounts: true);
        Connect();
        var outcome = policy.OnRefused(MpDisconnectReason.BadGamePassword, null);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.SavedForgotten));
        var entry = store.Find(Host, "bob")!;
        Assert.That(entry.Password, Is.EqualTo(""));
        Assert.That(entry.Key, Is.EqualTo(key));
        Assert.That(entry.Accounts, Is.True);
    }

    [Test]
    public void BadPassword_AfterTypedText_OffersEnterPassword()
    {
        SaveEntry();
        Connect(shift: true);
        policy.OnSent(LoginForm.Plain, "wrong phrase here", true);
        var outcome = policy.OnRefused(MpDisconnectReason.BadGamePassword, null);
        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferEnterPassword));
        Assert.That(store.Find(Host, "bob")!.Password, Is.EqualTo(Phrase));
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
        SaveEntry(Phrase, key: null, accounts: accounts);
        Connect();
        var set = policy.BuildSet("srv", NewPhrase);
        policy.OnSent(LoginForm.Set, NewPhrase, true);
        Refuse(AccountTexts.HasPassword);
        Assert.That(store.Find(Host, "bob")!.Key, Is.EqualTo(KeyOf(set)));

        var start = Connect();
        Assert.That(start.Send, Is.EqualTo(LoginSend.Retry));
        Assert.That(start.Field, Is.EqualTo("key\n" + KeyOf(set) + "\n" + NewPhrase));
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
        Assert.That(carol.Field, Is.Null);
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

    private LoginStart ConnectIn(LoginMode mode, bool shift = false) =>
        policy.OnProtocolOk(Host, "Bob", true, true, shift, mode);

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
            policy.OnAccepted();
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
    public void SharedPassword_StillSendsASavedText()
    {
        SaveEntry();
        Assert.That(ConnectIn(LoginMode.SharedPassword).Send, Is.EqualTo(LoginSend.Saved));
    }

    [Test]
    public void SharedPassword_SendsTheSavedPasswordWithTheDeviceKey()
    {
        // The server keeps a reserve for devices that logged in before, which a guesser cannot claim.
        SaveEntry();
        var field = LoginField.Parse(ConnectIn(LoginMode.SharedPassword).Field);

        Assert.That(field.Kind, Is.EqualTo(LoginFieldKind.Key));
        Assert.That(field.Proof, Is.EqualTo(Phrase));
        policy.OnAccepted();
        Assert.That(store.Find(Host, "bob")!.Key, Is.EqualTo(field.DeviceKey));
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.False);
    }

    [Test]
    public void SharedPassword_TypedPasswordCarriesTheDeviceKey_AndTheKeyIsKept()
    {
        ConnectIn(LoginMode.SharedPassword);
        var field = LoginField.Parse(policy.BuildPlain(Phrase));
        Assert.That(field.Kind, Is.EqualTo(LoginFieldKind.Key));
        policy.OnSent(LoginForm.Plain, Phrase, remember: false);
        policy.OnAccepted();

        ConnectIn(LoginMode.SharedPassword);
        var again = LoginField.Parse(policy.BuildPlain(Phrase));

        Assert.That(again.DeviceKey, Is.EqualTo(field.DeviceKey));
        Assert.That(store.Find(Host, "bob")!.Password, Is.Empty);
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.False);
    }

    [Test]
    public void OlderOrHostedServer_StillGetsThePlainPassword()
    {
        SaveEntry();
        Assert.That(Connect().Field, Is.EqualTo(Phrase));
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
    public void T14_AfterASetSend_OffersEnterPassword_AndLeavesTheStoreFileIdentical()
    {
        SaveEntry(accounts: false);
        var file = dir.File(SavedLoginStore.FileName);
        var before = File.ReadAllBytes(file);
        var entries = store.Entries.ToArray();

        ConnectIn(LoginMode.Unspecified, shift: true);
        policy.OnSent(LoginForm.Set, "new phrase here", true);
        var outcome = policy.OnRefused(MpDisconnectReason.GenericKeyed, AccountTexts.NoPersonalPasswords);

        Assert.That(outcome, Is.EqualTo(RefusalOutcome.OfferEnterPassword));
        Assert.That(store.Entries, Is.EqualTo(entries));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
        Assert.That(store.Find(Host, "bob")!.Accounts, Is.False);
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
            Is.EqualTo(RefusalOutcome.OfferEnterPassword), "a saved text");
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
}
