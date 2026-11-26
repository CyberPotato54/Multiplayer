using Multiplayer.Common;

namespace Tests;

// A190 lane A196, rig row VL19. The server lets DebugTools commands through by its own settings.toml debugMode; the
// world keeps the debugMode it was saved with (SettingsReloader's WorldKeys). The rig's seed world says false and its
// server says true, so the Destroy Map lister that a DebugTools command opened was left alone: it opened on every
// client, the issuer's pick removed the map on the issuer only, and B kept ticking map 2 ("Wrong random state on map
// 2"). A running DebugTools command passed the server's dev mode check, so its windows are taken over whatever the
// world says.
[TestFixture]
public class DebugWindowPolicyTest
{
    [Test]
    public void ADebugToolsCommandIsTakenOverInAWorldSavedWithoutDebugMode() =>
        Assert.That(DebugWindowPolicy.Wraps(false, CommandType.DebugTools), Is.True);

    [Test]
    public void ADebugToolsCommandIsTakenOverInADebugWorld() =>
        Assert.That(DebugWindowPolicy.Wraps(true, CommandType.DebugTools), Is.True);

    [TestCase(CommandType.Sync)]
    [TestCase(CommandType.Designator)]
    [TestCase(CommandType.MapTimeSpeed)]
    public void AnotherCommandIsTakenOverOnlyInADebugWorld(CommandType type)
    {
        Assert.That(DebugWindowPolicy.Wraps(true, type), Is.True);
        Assert.That(DebugWindowPolicy.Wraps(false, type), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NothingIsTakenOverOutsideACommand(bool worldDebugMode) =>
        Assert.That(DebugWindowPolicy.Wraps(worldDebugMode, null), Is.False);
}
