using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class TomlTablesTest
{
    private enum Mode { Off, Owned }

    [Test]
    public void Reads_EachType()
    {
        var t = TomlTables.Create("[t]\nb = true\ni = 5\ns = \"x\"\ne = \"owned\"\nl = [\"a\", \"b\"]\n");
        var r = t.Table("t");
        Assert.Multiple(() =>
        {
            Assert.That(r.Bool("b", false), Is.True);
            Assert.That(r.Int("i", 0, 0, 10), Is.EqualTo(5));
            Assert.That(r.String("s", ""), Is.EqualTo("x"));
            Assert.That(r.Enum("e", Mode.Off), Is.EqualTo(Mode.Owned));
            Assert.That(r.Strings("l", 5, 10), Is.EqualTo(new[] { "a", "b" }));
            Assert.That(t.Finish(), Is.Null);
        });
    }

    [Test]
    public void HasTable_SaysWhetherTheTableExists_AndClaimsNothing()
    {
        var nl = Environment.NewLine;
        var t = TomlTables.Create("[a]" + nl + "x = 1" + nl + "[c.d]" + nl + "y = 2" + nl + "b = 3" + nl);

        Assert.Multiple(() =>
        {
            Assert.That(t.HasTable("a"), Is.True);
            Assert.That(t.HasTable("c"), Is.True);
            Assert.That(t.HasTable("missing"), Is.False);
            Assert.That(t.HasTable("b"), Is.False);
            Assert.That(t.Finish()?.Kind, Is.EqualTo(SettingsProblemKind.UnknownTable));
        });
    }

    [Test]
    public void Has_IsTrueForAPresentKey_AndFalseForAnAbsentOne_AndMarksNothingRead()
    {
        var t = TomlTables.Create("[t]\nx = 1\n");
        var r = t.Table("t");

        Assert.Multiple(() =>
        {
            Assert.That(r.Has("x"), Is.True);
            Assert.That(r.Has("y"), Is.False);
            Assert.That(t.Finish()?.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
        });
    }

    [Test]
    public void MissingKeysAndMissingTable_GiveDefaults()
    {
        var t = TomlTables.Create("");
        var r = t.Table("t");
        Assert.Multiple(() =>
        {
            Assert.That(r.Bool("b", true), Is.True);
            Assert.That(r.Int("i", 4, 0, 10), Is.EqualTo(4));
            Assert.That(r.String("s", "d"), Is.EqualTo("d"));
            Assert.That(r.Enum("e", Mode.Owned), Is.EqualTo(Mode.Owned));
            Assert.That(r.Strings("l", 5, 10), Is.Empty);
            Assert.That(t.Finish(), Is.Null);
        });
    }

    [Test]
    public void Enum_IsCaseInsensitive()
    {
        var t = TomlTables.Create("[t]\ne = \"OWNED\"\n");
        Assert.That(t.Table("t").Enum("e", Mode.Off), Is.EqualTo(Mode.Owned));
    }

    [TestCase(0)]
    [TestCase(11)]
    public void IntOutOfRange_IsAProblemWithTableAndKey(int value)
    {
        var t = TomlTables.Create($"[t]\ni = {value}\n");
        Assert.That(t.Table("t").Int("i", 5, 1, 10), Is.EqualTo(5));
        Assert.Multiple(() =>
        {
            Assert.That(t.Problem!.Kind, Is.EqualTo(SettingsProblemKind.OutOfRange));
            Assert.That(t.Problem.Table, Is.EqualTo("t"));
            Assert.That(t.Problem.Key, Is.EqualTo("i"));
            Assert.That(t.Problem.Line, Is.Null);
        });
    }

    [TestCase("i = \"x\"")]
    [TestCase("b = 1")]
    public void WrongType_IsAProblem(string line)
    {
        var t = TomlTables.Create("[t]\n" + line + "\n");
        var r = t.Table("t");
        if (line.StartsWith("i")) r.Int("i", 0, 0, 10);
        else r.Bool("b", false);
        Assert.That(t.Problem!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
    }

    [TestCase("Mine")]
    [TestCase("1")]
    [TestCase("Off,Owned")]
    public void BadEnumName_IsValueNotAllowed(string text)
    {
        var t = TomlTables.Create($"[t]\ne = \"{text}\"\n");
        t.Table("t").Enum("e", Mode.Off);
        Assert.Multiple(() =>
        {
            Assert.That(t.Problem!.Kind, Is.EqualTo(SettingsProblemKind.ValueNotAllowed));
            Assert.That(t.Problem.Render(), Does.Not.Contain(text));
        });
    }

    [Test]
    public void Strings_Limits()
    {
        var many = TomlTables.Create("[t]\nl = [\"a\", \"b\", \"c\"]\n");
        many.Table("t").Strings("l", 2, 10);
        Assert.That(many.Problem!.Kind, Is.EqualTo(SettingsProblemKind.TooManyEntries));

        var longOne = TomlTables.Create("[t]\nl = [\"12345678901\"]\n");
        longOne.Table("t").Strings("l", 2, 10);
        Assert.That(longOne.Problem!.Kind, Is.EqualTo(SettingsProblemKind.TooLong));

        var wrong = TomlTables.Create("[t]\nl = [1]\n");
        wrong.Table("t").Strings("l", 2, 10);
        Assert.That(wrong.Problem!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
    }

    [Test]
    public void FirstProblemWins()
    {
        var t = TomlTables.Create("[t]\na = 50\nb = 60\n");
        var r = t.Table("t");
        r.Int("a", 0, 0, 10);
        r.Int("b", 0, 0, 10);
        Assert.That(t.Problem!.Key, Is.EqualTo("a"));
    }

    [Test]
    public void ProblemMethod_Records()
    {
        var t = TomlTables.Create("");
        t.Table("t").Problem("k", SettingsProblemKind.TooLong);
        Assert.That(t.Problem,
            Is.EqualTo(new SettingsProblem("settings.toml", null, "t", "k", SettingsProblemKind.TooLong)));
    }

    [Test]
    public void UnknownKey_IsReportedByLine_WithoutItsName()
    {
        var t = TomlTables.Create("[t]\nb = true\ncolour = 1\n");
        t.Table("t").Bool("b", false);
        var p = t.Finish()!;
        Assert.Multiple(() =>
        {
            Assert.That(p.Kind, Is.EqualTo(SettingsProblemKind.UnknownKey));
            Assert.That(p.Table, Is.EqualTo("t"));
            Assert.That(p.Key, Is.Null);
            Assert.That(p.Line, Is.EqualTo(3));
            Assert.That(p.Render(), Is.EqualTo("settings.toml, line 3, t: unknown key"));
        });
    }

    [Test]
    public void UnknownTable_IsReportedByLine_WithoutItsName()
    {
        var t = TomlTables.Create("a = 1\n\n[extras]\nx = 1\n");
        var p = t.Finish()!;
        Assert.Multiple(() =>
        {
            Assert.That(p.Kind, Is.EqualTo(SettingsProblemKind.UnknownTable));
            Assert.That(p.Line, Is.EqualTo(3));
            Assert.That(p.Render(), Is.EqualTo("settings.toml, line 3: unknown table"));
        });
    }

    [Test]
    public void ClaimedEmptyTable_IsNoProblem()
    {
        var t = TomlTables.Create("[t]\n");
        t.Table("t");
        Assert.That(t.Finish(), Is.Null);
    }

    [Test]
    public void SyntaxError_HasItsLineAndNoParserText()
    {
        var t = TomlTables.Create("a = 1\nb = = 2\n");
        Assert.Multiple(() =>
        {
            Assert.That(t.Problem!.Kind, Is.EqualTo(SettingsProblemKind.SyntaxError));
            Assert.That(t.Problem.Line, Is.EqualTo(2));
            Assert.That(t.Problem.Render(), Is.EqualTo("settings.toml, line 2: syntax error"));
            Assert.That(t.Table("t"), Is.Not.Null);
        });
    }

    [Test]
    public void FileName_IsRendered()
    {
        var t = TomlTables.Create("[t]\nx = 1\n", "players.toml");
        t.Table("t");
        Assert.That(t.Finish()!.Render(), Does.StartWith("players.toml, "));
    }

    [Test]
    public void Render_NeverHoldsTheValue()
    {
        var t = TomlTables.Create("[webhook]\nurl = \"https://secret.example/x\"\n");
        t.Table("webhook").Int("url", 0, 0, 5);
        Assert.Multiple(() =>
        {
            Assert.That(t.Problem!.Kind, Is.EqualTo(SettingsProblemKind.WrongType));
            Assert.That(t.Problem.Render(), Does.Not.Contain("secret.example"));
        });
    }

    [TestCase("[foo.bar]\nx = 1\n", 1)]
    [TestCase("a = 1\nwebhook.url = \"x\"\n", 2)]
    [TestCase("a = 1\nx = { y = 1 }\n", 2)]
    public void UnknownTable_WithNoHeaderOfItsOwn_HasItsLine(string text, int line)
    {
        var problem = TomlTables.Create(text).Finish();

        Assert.Multiple(() =>
        {
            Assert.That(problem!.Kind, Is.EqualTo(SettingsProblemKind.UnknownTable));
            Assert.That(problem.Line, Is.EqualTo(line));
        });
    }
}
