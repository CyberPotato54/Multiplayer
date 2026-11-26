using Multiplayer.Common;

namespace Tests;

// Final sweep L-8: deploy/settings.example.toml ships a fixed placeholder password, and anyone who has read the example
// knows it. A server with that password refuses to start, and a reload to it changes nothing.
[TestFixture]
public class PlaceholderPasswordTest
{
    private static string RepoFile(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "deploy", "settings.example.toml")))
            dir = Path.GetDirectoryName(dir);
        Assert.That(dir, Is.Not.Null);
        return Path.Combine(new[] { dir! }.Concat(parts).ToArray());
    }

    [Test]
    public void TheExampleSettings_AreRefused()
    {
        var read = SettingsFile.Read(File.ReadAllText(RepoFile("deploy", "settings.example.toml")));
        Assert.That(read.Problem, Is.Null);

        Assert.That(PlaceholderPassword.IsUsedBy(read.Flat), Is.True);
    }

    [Test]
    public void AnOwnPassword_OrNoPassword_Passes()
    {
        Assert.That(PlaceholderPassword.IsUsedBy(new ServerSettings { hasPassword = true, password = "a-real-one" }),
            Is.False);
        Assert.That(PlaceholderPassword.IsUsedBy(new ServerSettings { hasPassword = false, password = PlaceholderPassword.Value }),
            Is.False);
    }

    [Test]
    public void TheStartLine_SaysWhatToChange() =>
        Assert.That(PlaceholderPassword.StartRefusal, Is.EqualTo(
            "settings.toml still has the example's placeholder password SET_ON_THE_SERVER. Set password in " +
            "settings.toml to a password of your own, then start the server again."));

    [Test]
    public void TheReloadProblem_NamesTheKey() =>
        Assert.That(PlaceholderPassword.Problem.Render(),
            Is.EqualTo("settings.toml, password: still the example's placeholder"));

    [Test]
    public void TheServerChecksIt_BeforeItStarts()
    {
        var source = File.ReadAllText(RepoFile("Source", "Server", "Server.cs")).Replace("\r\n", "\n");

        Assert.That(source, Does.Contain(
            "if (PlaceholderPassword.IsUsedBy(settings))\n        throw new ServerStartException(PlaceholderPassword.StartRefusal);"));
        Assert.That(source.IndexOf("PlaceholderPassword.IsUsedBy", StringComparison.Ordinal),
            Is.LessThan(source.IndexOf("new MultiplayerServer(settings)", StringComparison.Ordinal)));
    }
}
