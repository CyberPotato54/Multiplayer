namespace Tests;

[TestFixture]
public class RunbookTest
{
    private static string Runbook()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "docs", "hosting-unraid.md");
            if (File.Exists(path)) return File.ReadAllText(path);
        }

        Assert.Fail("docs/hosting-unraid.md not found");
        return null!;
    }

    private static string Subsection()
    {
        var text = Runbook();
        var lag = text.IndexOf("## Lag and colonies on their own clocks", StringComparison.Ordinal);
        var desync = text.IndexOf("\n## Desync checks", StringComparison.Ordinal);
        var start = text.IndexOf("### The visit link", StringComparison.Ordinal);
        Assert.That(lag, Is.GreaterThanOrEqualTo(0));
        Assert.That(start, Is.GreaterThan(lag), "### The visit link follows the lag section heading");
        Assert.That(start, Is.LessThan(desync), "### The visit link comes before ## Desync checks");
        var next = text.IndexOf("\n### ", start + 5, StringComparison.Ordinal);
        var end = next < 0 || next > desync ? desync : next;
        return text.Substring(start, end - start);
    }

    [Test]
    public void VisitLinkSubsection_ExistsInTheLagSection() => Subsection();

    [Test]
    public void VisitLinkSubsection_NamesTheHoldCondition()
    {
        var s = Subsection();
        Assert.That(s, Does.Contain("holdMaps = true"));
        Assert.That(s, Does.Contain("mapSpeed = \"Owners\""));
        Assert.That(s, Does.Contain("Keep"));
        Assert.That(s, Does.Contain("End"));
        Assert.That(s, Does.Contain("protocol number"));
        Assert.That(s, Does.Contain("ModPin"));
    }

    [Test]
    public void VisitLinkSubsection_HasNoEmDash() => Assert.That(Subsection(), Does.Not.Contain('—'));

    [Test]
    public void VisitLinkSubsection_DescribesTheSwitchAsTheCodeHasIt()
    {
        var s = Subsection();
        Assert.That(s, Does.Not.Contain("tooltip of the strip. An admin clicks"));
        Assert.That(s, Does.Contain("second click switches the links off"));
        Assert.That(s, Does.Contain("only the spectator faction sees"));
        Assert.That(s, Does.Contain("one click on it switches them on"));
    }

    [Test]
    public void VisitLinkSubsection_StatesTheDefaultsAndConditions()
    {
        var s = Subsection();
        Assert.That(s, Does.Contain("on in every new world"));
        Assert.That(s, Does.Contain("With `[mods] pin = \"On\"`"));
        Assert.That(s, Does.Not.Contain("5702"));
        Assert.That(s, Does.Contain("within a second"));
        Assert.That(s, Does.Contain("last vote counts"));
    }
}
