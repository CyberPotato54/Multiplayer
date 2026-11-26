using System.Globalization;
using Multiplayer.Common.Multifaction;

namespace Tests;

[TestFixture]
public class NameRulesTest
{
    [TestCase("A", "A")]
    [TestCase("New Hope", "New Hope")]
    [TestCase("  Rivendell  ", "Rivendell")]
    [TestCase("Über Stadt", "Über Stadt")]
    [TestCase("Новая Колония", "Новая Колония")]
    [TestCase("東京コロニー", "東京コロニー")]
    [TestCase("Colony #2 (west) & co.", "Colony #2 (west) & co.")]
    public void Accepts(string input, string expected)
    {
        Assert.That(NameRules.Check(input, out var trimmed), Is.True);
        Assert.That(trimmed, Is.EqualTo(expected));
    }

    [Test]
    public void Accepts40Characters_AfterTrimming()
    {
        var forty = new string('a', 40);
        Assert.That(NameRules.Check(forty, out _), Is.True);
        Assert.That(NameRules.Check("   " + forty + "\t", out var trimmed), Is.True);
        Assert.That(trimmed, Is.EqualTo(forty));
    }

    [Test]
    public void Refuses41Characters() => Assert.That(NameRules.Check(new string('a', 41), out _), Is.False);

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("a\u0001b")]
    [TestCase("a\tb")]
    [TestCase("a\nb")]
    [TestCase("a\u007Fb")]
    public void Refuses(string? input) => Assert.That(NameRules.Check(input, out _), Is.False);

    [Test]
    public void Refused_StillGivesTheTrimmedName()
    {
        Assert.That(NameRules.Check("  a:b  ", out var t), Is.False);
        Assert.That(t, Is.EqualTo("a:b"));
        Assert.That(NameRules.Check(null, out var u), Is.False);
        Assert.That(u, Is.EqualTo(""));
    }

    [Test]
    public void RefusesEachForbiddenCharacter()
    {
        foreach (var c in "<>:\"/\\|?*[]{}")
            Assert.That(NameRules.Check($"a{c}b", out _), Is.False, $"character {c}");
    }

    [Test]
    public void SameAnswerUnderTwoCultures()
    {
        string?[] inputs = ["Istanbul", "ıi İI", "  Ärger  ", "a:b", new string('ß', 40), new string('ß', 41), "\u00A0x\u00A0"];
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            var english = inputs.Select(i => (NameRules.Check(i, out var t), t)).ToList();
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            var turkish = inputs.Select(i => (NameRules.Check(i, out var t), t)).ToList();
            Assert.That(turkish, Is.EqualTo(english));
        }
        catch (CultureNotFoundException)
        {
            Assert.Ignore("This runtime has no tr-TR culture.");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
