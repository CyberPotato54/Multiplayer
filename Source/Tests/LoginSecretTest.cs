using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class LoginSecretTest
{
    private TempDataDir dir = null!;
    private List<string> info = null!;
    private Action<string>? oldRestrict;

    [SetUp]
    public void SetUp()
    {
        info = [];
        ServerLog.info = info.Add;
        oldRestrict = AtomicFile.RestrictToOwner;
        AtomicFile.RestrictToOwner = _ => { };
        dir = new TempDataDir();
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        AtomicFile.RestrictToOwner = oldRestrict;
        dir.Dispose();
    }

    private static byte[] Bytes(byte value) => Enumerable.Repeat(value, LoginSecret.Length).ToArray();

    [Test]
    public void LoadOrCreate_MakesA32ByteFile_AndReadsItBack()
    {
        var first = LoginSecret.LoadOrCreate(dir.Path);
        Assert.That(File.ReadAllBytes(dir.File(LoginSecret.FileName)), Has.Length.EqualTo(32));
        Assert.That(info, Does.Contain("Created server-secret.bin in the data directory."));

        var second = LoginSecret.LoadOrCreate(dir.Path);
        Assert.That(second.FakeSalt("carol"), Is.EqualTo(first.FakeSalt("carol")));
    }

    [Test]
    public void LoadOrCreate_RefusesAFileOfAnotherLength()
    {
        var path = dir.File(LoginSecret.FileName);
        File.WriteAllBytes(path, new byte[31]);

        var e = Assert.Throws<ServerStartException>(() => LoginSecret.LoadOrCreate(dir.Path))!;
        Assert.That(e.Message, Is.EqualTo(LoginSecret.DamagedLine));
        Assert.That(File.ReadAllBytes(path), Has.Length.EqualTo(31));
    }

    [Test]
    public void LoadOrCreate_TurnsAnIoFailureIntoAStartError()
    {
        // A directory at the file's path: the file does not exist, and the replace of it fails.
        Directory.CreateDirectory(dir.File(LoginSecret.FileName));

        var e = Assert.Throws<ServerStartException>(() => LoginSecret.LoadOrCreate(dir.Path))!;
        Assert.That(e.Message, Is.EqualTo(LoginSecret.UnwritableLine));

        // A missing data directory fails the same way.
        e = Assert.Throws<ServerStartException>(() => LoginSecret.LoadOrCreate(dir.File("missing")))!;
        Assert.That(e.Message, Is.EqualTo(LoginSecret.UnwritableLine));
    }

    [Test]
    public void LoadOrCreate_MakesTheFileAgainWhenDeleted()
    {
        LoginSecret.LoadOrCreate(dir.Path);
        File.Delete(dir.File(LoginSecret.FileName));

        LoginSecret.LoadOrCreate(dir.Path);
        Assert.That(File.ReadAllBytes(dir.File(LoginSecret.FileName)), Has.Length.EqualTo(32));
    }

    [Test]
    public void Constructor_RefusesAnotherLength()
    {
        Assert.Throws<ArgumentException>(() => new LoginSecret(new byte[31]));
        Assert.Throws<ArgumentException>(() => new LoginSecret(new byte[33]));
    }

    [Test]
    public void FakeSet_IsStablePerKey()
    {
        int[] counts = [300000];
        var a = new LoginSecret(Bytes(7));
        var b = new LoginSecret(Bytes(7));
        var other = new LoginSecret(Bytes(8));

        Assert.That(a.FakeVerifier("nobody", counts).Format(), Is.EqualTo(b.FakeVerifier("nobody", counts).Format()));
        Assert.That(a.FakeSalt("nobody"), Is.Not.EqualTo(a.FakeSalt("somebody")));
        Assert.That(a.FakeSalt("nobody"), Is.Not.EqualTo(other.FakeSalt("nobody")));
        Assert.That(a.FakeSalt("nobody"), Has.Length.EqualTo(16));
    }

    [Test]
    public void FakeIterations_FollowsTheRealCounts()
    {
        var secret = new LoginSecret(Bytes(7));
        int[] counts = [300000, 300000, 300000, 600000];

        var results = Enumerable.Range(0, 4000).Select(i => secret.FakeIterations("n" + i, counts)).ToList();
        Assert.That(results, Is.All.AnyOf(300000, 600000));
        var share = results.Count(r => r == 600000) / 4000.0;
        Assert.That(share, Is.InRange(0.20, 0.30));

        Assert.That(secret.FakeIterations("carol", Array.Empty<int>()), Is.EqualTo(300000));
    }

    [Test]
    public void FakeVerifier_HasTheShapeOfARealOne()
    {
        var secret = new LoginSecret(Bytes(7));
        int[] counts = [300000];

        var fake = secret.FakeVerifier("carol", counts).Format();
        Assert.That(ScramVerifier.TryParse(fake, out _), Is.True);
        var real = ScramVerifier.FromSaltedPassword(300000, new byte[16], new byte[32]).Format();
        Assert.That(fake.Length, Is.EqualTo(real.Length));
    }

    [Test]
    public void PlainPasswordSalt_IsStable_AndDiffersFromEveryFakeSalt()
    {
        var a = new LoginSecret(Bytes(7));
        var b = new LoginSecret(Bytes(7));

        Assert.That(a.PlainPasswordSalt(), Has.Length.EqualTo(16));
        Assert.That(a.PlainPasswordSalt(), Is.EqualTo(b.PlainPasswordSalt()));
        Assert.That(a.PlainPasswordSalt(), Is.Not.EqualTo(a.FakeSalt("")));
        Assert.That(a.PlainPasswordSalt(), Is.Not.EqualTo(a.FakeSalt("carol")));
    }

    [Test]
    public void ToString_HidesTheKey()
    {
        var text = new LoginSecret(Bytes(7)).ToString();
        Assert.That(text, Does.Not.Contain("07"));
        Assert.That(text, Does.Not.Contain(Convert.ToBase64String(Bytes(7))));
        Assert.That(text, Does.Not.Contain("System."));
    }
}
