using Multiplayer.Common;

namespace Tests;

public class ServerRequireSettingsTest
{
    [TestCase("1")]
    [TestCase("true")]
    [TestCase("TRUE")]
    [TestCase(" 1 ")]
    [TestCase("yes")]
    [TestCase("on")]
    [TestCase("2")]
    public void Enabled(string value) =>
        Assert.That(ServerRequireSettings.IsEnabled(value), Is.True);

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    [TestCase("0")]
    [TestCase("false")]
    [TestCase(" FALSE ")]
    public void Disabled(string? value) =>
        Assert.That(ServerRequireSettings.IsEnabled(value), Is.False);
}
