using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ScramVerifierTest
{
    private static string Text(int count, int saltBytes = 16, int storedBytes = 32, int serverBytes = 32) =>
        $"scram-sha256${count}${Convert.ToBase64String(new byte[saltBytes])}" +
        $"${Convert.ToBase64String(new byte[storedBytes])}${Convert.ToBase64String(new byte[serverBytes])}";

    [Test]
    public void Format_ParsesBack()
    {
        var verifier = ScramVerifier.Create(Pbkdf2Hasher.Instance, "made-up phrase", ScramVerifier.NewSalt(), 50000);
        var text = verifier.Format();

        Assert.That(text, Does.StartWith("scram-sha256$50000$"));
        Assert.That(ScramVerifier.TryParse(text, out var back), Is.True);
        Assert.That(back!.Format(), Is.EqualTo(text));
    }

    [Test]
    public void NewSalt_Is16RandomBytes()
    {
        Assert.That(ScramVerifier.NewSalt(), Has.Length.EqualTo(16));
        Assert.That(ScramVerifier.NewSalt(), Is.Not.EqualTo(ScramVerifier.NewSalt()));
    }

    [TestCase(49999, false)]
    [TestCase(1000001, false)]
    [TestCase(50000, true)]
    [TestCase(1000000, true)]
    public void TryParse_Count(int count, bool ok) =>
        Assert.That(ScramVerifier.TryParse(Text(count), out _), Is.EqualTo(ok));

    [Test]
    public void TryParse_Refuses()
    {
        Assert.That(ScramVerifier.TryParse(Text(50000, saltBytes: 15), out _), Is.False);
        Assert.That(ScramVerifier.TryParse(Text(50000, storedBytes: 31), out _), Is.False);
        Assert.That(ScramVerifier.TryParse(Text(50000, serverBytes: 31), out _), Is.False);
        Assert.That(ScramVerifier.TryParse(Text(50000) + "$AAAA", out _), Is.False);
        Assert.That(ScramVerifier.TryParse(Text(50000).Replace("scram-sha256", "pbkdf2-sha256"), out _), Is.False);
        Assert.That(ScramVerifier.TryParse(null, out _), Is.False);
        Assert.That(ScramVerifier.TryParse("", out _), Is.False);
    }

    [Test]
    public void TryFromStored_ConvertsAPbkdf2Hash()
    {
        var stored = PasswordHash.Create("made-up phrase", 50000);

        Assert.That(ScramVerifier.TryFromStored(stored, out var verifier), Is.True);
        Assert.That(verifier!.Iterations, Is.EqualTo(50000));
        Assert.That(verifier.Matches(Scram.SaltedPassword("made-up phrase", verifier.Salt, 50000)), Is.True);
        Assert.That(verifier.Matches(Scram.SaltedPassword("another phrase", verifier.Salt, 50000)), Is.False);
    }

    [Test]
    public void TryFromStored_AcceptsTheScramForm()
    {
        var text = ScramVerifier.Create(Pbkdf2Hasher.Instance, "made-up phrase", ScramVerifier.NewSalt(), 50000).Format();

        Assert.That(ScramVerifier.TryFromStored(text, out var verifier), Is.True);
        Assert.That(verifier!.Format(), Is.EqualTo(text));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not a hash")]
    [TestCase("pbkdf2-sha256$5$AAAA$AAAA")]
    [TestCase("scram-sha256$50000$AAAA")]
    public void TryFromStored_RefusesGarbage(string? text)
    {
        Assert.That(ScramVerifier.TryFromStored(text, out var verifier), Is.False);
        Assert.That(verifier, Is.Null);
    }

    [Test]
    public void ToString_HidesTheKeys()
    {
        var verifier = ScramVerifier.Create(Pbkdf2Hasher.Instance, "made-up phrase", ScramVerifier.NewSalt(), 50000);
        var text = verifier.ToString();

        Assert.That(text, Does.Not.Contain(Convert.ToBase64String(verifier.Salt)));
        Assert.That(text, Does.Not.Contain(Convert.ToBase64String(verifier.StoredKey)));
        Assert.That(text, Does.Not.Contain(Convert.ToBase64String(verifier.ServerKey)));
    }
}
