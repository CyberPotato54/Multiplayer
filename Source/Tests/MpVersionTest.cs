using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class MpVersionTest
{
    [Test]
    public void GitHash_ComesFromMpGitHash_WhenSet()
    {
        var expected = Environment.GetEnvironmentVariable("MP_GIT_HASH");
        if (string.IsNullOrEmpty(expected))
            Assert.Ignore("MP_GIT_HASH is not set for this run.");

        Assert.That(MpVersion.GitHash, Is.EqualTo(expected));
    }

    [Test]
    public void GitHash_IgnoresLegacyGitHashVariable()
    {
        var legacy = Environment.GetEnvironmentVariable("GIT_HASH");
        if (string.IsNullOrEmpty(legacy) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MP_GIT_HASH")))
            Assert.Ignore("Manual check: needs GIT_HASH set and MP_GIT_HASH unset; skipped in CI and default runs.");

        Assert.That(MpVersion.GitHash, Is.Not.EqualTo(legacy));
    }
}
