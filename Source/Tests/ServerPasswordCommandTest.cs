using System.Text.RegularExpressions;
using Multiplayer.Common;
using Multiplayer.Server.Ops;

namespace Tests;

[TestFixture]
public class ServerPasswordCommandTest
{
    private const int Iterations = 50000;
    private const string Hint = "Replace the password line in settings.toml with this line, then run mpctl reload.";

    private static readonly Regex LinePattern = new(@"^passwordVerifier = ""scram-sha256\$50000\$[A-Za-z0-9+/]{22}==\$[A-Za-z0-9+/]{43}=\$[A-Za-z0-9+/]{43}=""$");

    private static int Run(string[] args, string input, out string stdout, out string stderr)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = ServerPasswordCommand.Run(args, new StringReader(input), o, e, Pbkdf2Hasher.Instance, Iterations);
        stdout = o.ToString();
        stderr = e.ToString();
        return code;
    }

    private static ScramVerifier ParseLine(string stdout)
    {
        var text = stdout.TrimEnd('\r', '\n');
        const string prefix = "passwordVerifier = \"";
        Assert.That(ScramVerifier.TryParse(text.Substring(prefix.Length, text.Length - prefix.Length - 1), out var v), Is.True);
        return v!;
    }

    [Test]
    public void Handles_TheTwoSpellings()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ServerPasswordCommand.Handles(["--server-password"]), Is.True);
            Assert.That(ServerPasswordCommand.Handles(["--ctl", "server-password"]), Is.True);
            Assert.That(ServerPasswordCommand.Handles(["--ctl", "status"]), Is.False);
            Assert.That(ServerPasswordCommand.Handles([]), Is.False);
        });
    }

    [Test]
    public void Run_PrintsTheVerifierLine()
    {
        const string password = "correct horse battery";

        var code = Run(["--server-password"], password + "\n", out var stdout, out var stderr);

        Assert.That(code, Is.EqualTo(ServerPasswordCommand.ExitOk));
        Assert.That(stdout.TrimEnd('\r', '\n').Contains('\n'), Is.False);
        Assert.That(LinePattern.IsMatch(stdout.TrimEnd('\r', '\n')), Is.True);
        var verifier = ParseLine(stdout);
        Assert.That(verifier.Matches(Scram.SaltedPassword(password, verifier.Salt, Iterations)), Is.True);
        Assert.That(stderr.TrimEnd('\r', '\n'), Is.EqualTo(Hint));
        Assert.That(stdout, Does.Not.Contain(password));
        Assert.That(stderr, Does.Not.Contain(password));
    }

    [Test]
    public void Run_RemovesOnlyTheLineEnding()
    {
        var code = Run(["--server-password"], "pässwörd phrase ü \r\n", out var stdout, out _);

        Assert.That(code, Is.EqualTo(ServerPasswordCommand.ExitOk));
        var verifier = ParseLine(stdout);
        Assert.That(verifier.Matches(Scram.SaltedPassword("pässwörd phrase ü ", verifier.Salt, Iterations)), Is.True);
        Assert.That(verifier.Matches(Scram.SaltedPassword("pässwörd phrase ü", verifier.Salt, Iterations)), Is.False);
    }

    [TestCase("short\n", "The server password needs at least 12 characters.")]
    [TestCase("SET_ON_THE_SERVER\n", ServerPasswordSetting.PlaceholderLine)]
    [TestCase("", "No password was read from standard input.")]
    [TestCase("\n", "No password was read from standard input.")]
    public void Run_Refuses(string input, string line)
    {
        var code = Run(["--server-password"], input, out var stdout, out var stderr);

        Assert.That(code, Is.EqualTo(ServerPasswordCommand.ExitRefused));
        Assert.That(stderr.TrimEnd('\r', '\n'), Is.EqualTo(line));
        Assert.That(stdout, Is.Empty);
    }

    [Test]
    public void Run_RefusesMoreThan127Characters()
    {
        var code = Run(["--server-password"], new string('k', 127) + "x1\n", out var stdout, out var stderr);

        Assert.That(code, Is.EqualTo(ServerPasswordCommand.ExitRefused));
        Assert.That(stderr.TrimEnd('\r', '\n'), Is.EqualTo("The server password may have at most 127 characters."));
        Assert.That(stdout, Is.Empty);
    }

    [Test]
    public void Run_ExtraWords_IsUsage()
    {
        var code = Run(["--server-password", "x"], "correct horse battery\n", out var stdout, out var stderr);

        Assert.That(code, Is.EqualTo(ServerPasswordCommand.ExitUsage));
        Assert.That(stdout, Is.Empty);
        Assert.That(stderr, Does.Not.Contain("x\n"));
    }

    [Test]
    public void Run_TwiceGivesTwoSalts()
    {
        Run(["--server-password"], "correct horse battery\n", out var first, out _);
        Run(["--server-password"], "correct horse battery\n", out var second, out _);

        Assert.That(ParseLine(first).Salt, Is.Not.EqualTo(ParseLine(second).Salt));
    }
}
