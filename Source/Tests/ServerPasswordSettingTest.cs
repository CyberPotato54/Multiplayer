using Multiplayer.Common;
using Multiplayer.Common.Util;

namespace Tests;

[TestFixture]
public class ServerPasswordSettingTest
{
    private const int Iterations = 50000;
    private const string Strong = "correct horse battery";

    private static readonly LoginSecret Secret = new(Enumerable.Repeat((byte)7, 32).ToArray());

    private static string VerifierText(string password) =>
        ScramVerifier.Create(Pbkdf2Hasher.Instance, password, ScramVerifier.NewSalt(), Iterations).Format();

    private static ServerSettings Flat(bool hasPassword, string password = "", string verifier = "") =>
        new() { hasPassword = hasPassword, password = password, passwordVerifier = verifier };

    [TestCase(true)]
    [TestCase(false)]
    public void Check_RefusesBothKeys(bool hasPassword)
    {
        var problem = ServerPasswordSetting.Check(Flat(hasPassword, Strong, VerifierText(Strong)));

        Assert.That(problem, Is.Not.Null);
        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.PasswordAndVerifier));
        Assert.That(problem.Key, Is.EqualTo("passwordVerifier"));
        Assert.That(problem.Render(),
            Is.EqualTo("settings.toml, passwordVerifier: password and passwordVerifier are both set"));
    }

    [Test]
    public void Check_RefusesABrokenVerifier()
    {
        var problem = ServerPasswordSetting.Check(Flat(true, verifier: "scram-sha256$nonsense"));

        Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.VerifierDoesNotParse));
        Assert.That(problem.Render(), Is.EqualTo("settings.toml, passwordVerifier: verifier does not parse"));
    }

    [Test]
    public void Check_AcceptsEitherKeyAlone()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerPasswordSetting.Check(Flat(true, Strong)), Is.Null);
            Assert.That(ServerPasswordSetting.Check(Flat(true, verifier: VerifierText(Strong))), Is.Null);
            Assert.That(ServerPasswordSetting.Check(Flat(false)), Is.Null);
        });
    }

    [Test]
    public void Resolve_IsNullWithoutAPassword()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerPasswordSetting.Resolve(Flat(false, Strong), Secret, Pbkdf2Hasher.Instance, Iterations), Is.Null);
            Assert.That(ServerPasswordSetting.Resolve(Flat(false, verifier: VerifierText(Strong)), Secret, Pbkdf2Hasher.Instance, Iterations), Is.Null);
            Assert.That(ServerPasswordSetting.Resolve(Flat(true), Secret, Pbkdf2Hasher.Instance, Iterations), Is.Null);
        });
    }

    [Test]
    public void Resolve_ParsesTheVerifier()
    {
        var text = VerifierText(Strong);

        var resolved = ServerPasswordSetting.Resolve(Flat(true, verifier: text), Secret, Pbkdf2Hasher.Instance, Iterations);

        Assert.That(resolved!.Format(), Is.EqualTo(text));
    }

    [Test]
    public void Resolve_DerivesThePlainPasswordWithTheSecretsSalt()
    {
        var flat = Flat(true, Strong);

        var first = ServerPasswordSetting.Resolve(flat, Secret, Pbkdf2Hasher.Instance, Iterations)!;
        var second = ServerPasswordSetting.Resolve(flat, Secret, Pbkdf2Hasher.Instance, Iterations)!;

        Assert.That(first.Salt, Is.EqualTo(Secret.PlainPasswordSalt()));
        Assert.That(first.Iterations, Is.EqualTo(Iterations));
        Assert.That(first.Matches(Scram.SaltedPassword(Strong, first.Salt, Iterations)), Is.True);
        Assert.That(first.Matches(Scram.SaltedPassword("another phrase here", first.Salt, Iterations)), Is.False);
        Assert.That(second.Format(), Is.EqualTo(first.Format()));
    }

    [Test]
    public void StartLines_FollowTheKeys()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerPasswordSetting.StartLines(Flat(true, Strong)),
                Is.EqualTo(new[] { ServerPasswordSetting.PlainTextLine }));
            Assert.That(ServerPasswordSetting.StartLines(Flat(true, "short-pw")),
                Is.EqualTo(new[] { ServerPasswordSetting.PlainTextLine, ServerPasswordSetting.WeakLine }));
            Assert.That(ServerPasswordSetting.StartLines(Flat(true, "aaaaaaaaaaaaaaa")),
                Is.EqualTo(new[] { ServerPasswordSetting.PlainTextLine, ServerPasswordSetting.WeakLine }));
            Assert.That(ServerPasswordSetting.StartLines(Flat(true, verifier: VerifierText(Strong))), Is.Empty);
            Assert.That(ServerPasswordSetting.StartLines(Flat(false, "short-pw")), Is.Empty);
        });
    }

    [Test]
    public void CheckNew_NamesTheFirstProblem()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerPasswordSetting.CheckNew(PlaceholderPassword.Value), Is.EqualTo(ServerPasswordSetting.PlaceholderLine));
            Assert.That(ServerPasswordSetting.CheckNew("short"),
                Is.EqualTo(ServerPasswordSetting.RuleLine(PasswordCheck.TooShort)));
            Assert.That(ServerPasswordSetting.CheckNew(Strong), Is.Null);
        });
    }

    [Test]
    public void UploadCopy_RefusesAWeakPassword()
    {
        var settings = Flat(true, "short-pw");

        var copy = ServerPasswordSetting.UploadCopy(settings, Pbkdf2Hasher.Instance, out var refusal, Iterations);

        Assert.That(copy, Is.Null);
        Assert.That(refusal, Is.EqualTo(ServerPasswordSetting.RuleLine(PasswordCheck.TooShort)));
        Assert.That(settings.password, Is.EqualTo("short-pw"));
        Assert.That(settings.passwordVerifier, Is.Empty);
    }

    [Test]
    public void UploadCopy_RefusesThePlaceholder()
    {
        var copy = ServerPasswordSetting.UploadCopy(Flat(true, PlaceholderPassword.Value), Pbkdf2Hasher.Instance,
            out var refusal, Iterations);

        Assert.That(copy, Is.Null);
        Assert.That(refusal, Is.EqualTo(ServerPasswordSetting.PlaceholderLine));
    }

    [Test]
    public void UploadCopy_MakesAVerifierAndLeavesTheInputAlone()
    {
        var settings = Flat(true, Strong);
        settings.gameName = "Made-up game";

        var copy = ServerPasswordSetting.UploadCopy(settings, Pbkdf2Hasher.Instance, out var refusal, Iterations);
        var again = ServerPasswordSetting.UploadCopy(settings, Pbkdf2Hasher.Instance, out _, Iterations);

        Assert.That(refusal, Is.Null);
        Assert.That(copy, Is.Not.Null.And.Not.SameAs(settings));
        Assert.That(copy!.password, Is.Empty);
        Assert.That(copy.hasPassword, Is.True);
        Assert.That(copy.gameName, Is.EqualTo("Made-up game"));
        Assert.That(ScramVerifier.TryParse(copy.passwordVerifier, out var verifier), Is.True);
        Assert.That(verifier!.Iterations, Is.EqualTo(Iterations));
        Assert.That(verifier.Matches(Scram.SaltedPassword(Strong, verifier.Salt, Iterations)), Is.True);
        Assert.That(verifier.Matches(Scram.SaltedPassword("another phrase here", verifier.Salt, Iterations)), Is.False);
        // A random salt for each upload, not the one a server secret would give.
        Assert.That(again!.passwordVerifier, Is.Not.EqualTo(copy.passwordVerifier));
        Assert.That(settings.password, Is.EqualTo(Strong));
        Assert.That(settings.passwordVerifier, Is.Empty);
    }

    [Test]
    public void UploadCopy_WithoutAPassword_ChangesNothing()
    {
        var settings = Flat(false);
        settings.gameName = "Made-up game";
        var hasher = new CountingHasher();

        var copy = ServerPasswordSetting.UploadCopy(settings, hasher, out var refusal, Iterations);

        Assert.That(refusal, Is.Null);
        Assert.That(copy, Is.Not.Null.And.Not.SameAs(settings));
        Assert.That(TomlSettings.Serialize(copy!), Is.EqualTo(TomlSettings.Serialize(settings)));
        Assert.That(hasher.Calls, Is.Zero);
    }

    [Test]
    public void ResolveForHostedGame_GivesTheServerANewSecret_AndDerivesOnAWorker()
    {
        var first = TestServers.Hosted("host");
        first.settings.hasPassword = true;
        first.settings.password = Strong;
        var hasher = new CountingHasher();

        var verifier = ServerPasswordSetting.ResolveForHostedGame(first, hasher, Iterations).Result;

        Assert.That(first.loginSecret, Is.Not.Null);
        Assert.That(verifier!.Salt, Is.EqualTo(first.loginSecret!.PlainPasswordSalt()));
        Assert.That(verifier.Matches(Scram.SaltedPassword(Strong, verifier.Salt, Iterations)), Is.True);
        Assert.That(hasher.Calls, Is.EqualTo(1));
        Assert.That(hasher.Thread, Is.Not.EqualTo(Environment.CurrentManagedThreadId));

        var second = TestServers.Hosted("host");
        second.settings.hasPassword = true;
        second.settings.password = Strong;
        var other = ServerPasswordSetting.ResolveForHostedGame(second, hasher, Iterations).Result;
        Assert.That(other!.Salt, Is.Not.EqualTo(verifier.Salt));

        var open = TestServers.Hosted("host");
        Assert.That(ServerPasswordSetting.ResolveForHostedGame(open, hasher, Iterations).Result, Is.Null);
        Assert.That(open.loginSecret, Is.Not.Null);
        Assert.That(hasher.Calls, Is.EqualTo(2));
        MultiplayerServer.instance = null;
    }

    private sealed class CountingHasher : ICredentialHasher
    {
        public int Calls;
        public int Thread;

        public byte[] SaltedPassword(string password, byte[] salt, int iterations)
        {
            Interlocked.Increment(ref Calls);
            Thread = Environment.CurrentManagedThreadId;
            return Scram.SaltedPassword(password, salt, iterations);
        }
    }

    [Test]
    public void RuleLine_HasTheTexts()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerPasswordSetting.RuleLine(PasswordCheck.TooShort), Is.EqualTo("The server password needs at least 12 characters."));
            Assert.That(ServerPasswordSetting.RuleLine(PasswordCheck.TooLong), Is.EqualTo("The server password may have at most 127 characters."));
            Assert.That(ServerPasswordSetting.RuleLine(PasswordCheck.ControlCharacter), Is.EqualTo("The server password may not contain control characters."));
            Assert.That(ServerPasswordSetting.RuleLine(PasswordCheck.Common), Is.EqualTo("The server password is too common. Choose another one."));
        });
    }
}
