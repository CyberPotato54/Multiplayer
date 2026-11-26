using FluentAssertions;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class AdminLineTest
{
    [Test]
    public void IsAdminLine_ExactAndTrimmed()
    {
        JoinGreeting.IsAdminLine("You are an admin on this server.").Should().BeTrue();
        JoinGreeting.IsAdminLine("You are an admin on this server.\n").Should().BeTrue();
        JoinGreeting.IsAdminLine("You are an admin on this server").Should().BeFalse();
        JoinGreeting.IsAdminLine("hello").Should().BeFalse();
        JoinGreeting.IsAdminLine("").Should().BeFalse();
        JoinGreeting.IsAdminLine(null!).Should().BeFalse();
    }
}
