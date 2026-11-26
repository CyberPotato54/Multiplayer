using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class LoginFieldTest
{
    private static readonly string Key = new('k', 22);

    [Test]
    public void Parse_Plain()
    {
        var f = LoginField.Parse("hunter two");
        Assert.That(f.Kind, Is.EqualTo(LoginFieldKind.Plain));
        Assert.That(f.Proof, Is.EqualTo("hunter two"));
        Assert.That(f.ServerProof, Is.EqualTo("hunter two"));
        foreach (var empty in new string?[] { "", null })
        {
            var e = LoginField.Parse(empty);
            Assert.That(e.Kind, Is.EqualTo(LoginFieldKind.Plain));
            Assert.That(e.Proof, Is.EqualTo(""));
        }
    }

    [Test]
    public void Parse_Set()
    {
        var f = LoginField.Parse("set\nsrv\nnew phrase here");
        Assert.That(f.Kind, Is.EqualTo(LoginFieldKind.Set));
        Assert.That(f.ServerProof, Is.EqualTo("srv"));
        Assert.That(f.NewPassword, Is.EqualTo("new phrase here"));
        Assert.That(f.DeviceKey, Is.Null);

        var k = LoginField.Parse("set\nsrv\nnew phrase here\n" + Key);
        Assert.That(k.Kind, Is.EqualTo(LoginFieldKind.Set));
        Assert.That(k.DeviceKey, Is.EqualTo(Key));
    }

    [Test]
    public void Parse_Change()
    {
        var f = LoginField.Parse("change\nold\nnew");
        Assert.That(f.Kind, Is.EqualTo(LoginFieldKind.Change));
        Assert.That(f.Proof, Is.EqualTo("old"));
        Assert.That(f.NewPassword, Is.EqualTo("new"));
        Assert.That(LoginField.Parse("change\nold\nnew\n" + Key).DeviceKey, Is.EqualTo(Key));
    }

    [Test]
    public void Parse_Change_CarriesNoServerProof()
    {
        var f = LoginField.Parse("change\nold\nnew");
        Assert.That(f.ServerProof, Is.EqualTo(""));
        Assert.That(f.Proof, Is.EqualTo("old"));
        var k = LoginField.Parse("change\nold\nnew\n" + Key);
        Assert.That(k.ServerProof, Is.EqualTo(""));
        Assert.That(k.Proof, Is.EqualTo("old"));
    }

    [Test]
    public void Parse_Key()
    {
        var f = LoginField.Parse("key\n" + Key + "\npassword");
        Assert.That(f.Kind, Is.EqualTo(LoginFieldKind.Key));
        Assert.That(f.Proof, Is.EqualTo("password"));
        Assert.That(f.ServerProof, Is.EqualTo("password"));
        Assert.That(f.DeviceKey, Is.EqualTo(Key));
    }

    [TestCase("a\nb")]
    [TestCase("set\na\nb\n" + "kkkkkkkkkkkkkkkkkkkkkk" + "\nextra")]
    [TestCase("reset\na\nb")]
    [TestCase("set\na\nb\nkkkkkkkkkkkkkkkkkkkkk")]
    [TestCase("key\nbad\npassword")]
    [TestCase("key\nkkkkkkkkkkkkkkkkkkkkkk\npassword\nextra")]
    public void Parse_NotUnderstood(string field)
    {
        var f = LoginField.Parse(field);
        Assert.That(f.Kind, Is.EqualTo(LoginFieldKind.NotUnderstood));
        Assert.That(f.Proof, Is.EqualTo(""));
        Assert.That(f.ServerProof, Is.EqualTo(""));
        Assert.That(f.NewPassword, Is.EqualTo(""));
        Assert.That(f.DeviceKey, Is.Null);
    }

    [Test]
    public void Parse_TwoLinesAndFiveLines_AreNotUnderstood()
    {
        Assert.That(LoginField.Parse("set\nsrv").Kind, Is.EqualTo(LoginFieldKind.NotUnderstood));
        Assert.That(LoginField.Parse("change\na\nb\n" + Key + "\nx").Kind, Is.EqualTo(LoginFieldKind.NotUnderstood));
    }

    [Test]
    public void PlainPasswordOf()
    {
        Assert.That(LoginField.PlainPasswordOf("plain"), Is.EqualTo("plain"));
        Assert.That(LoginField.PlainPasswordOf("key\n" + Key + "\npassword"), Is.EqualTo("password"));
        Assert.That(LoginField.PlainPasswordOf("set\nsrv\nnew"), Is.EqualTo("set\nsrv\nnew"));
    }

    [Test]
    public void Build_RoundTripsThroughParse()
    {
        Assert.That(LoginField.Parse(LoginField.BuildPlain("pw")).Kind, Is.EqualTo(LoginFieldKind.Plain));
        var key = LoginField.Parse(LoginField.BuildKey(Key, "pw"));
        Assert.That((key.Kind, key.Proof, key.DeviceKey), Is.EqualTo((LoginFieldKind.Key, "pw", Key)));
        var set = LoginField.Parse(LoginField.BuildSet("srv", "new", Key));
        Assert.That((set.Kind, set.ServerProof, set.NewPassword, set.DeviceKey),
            Is.EqualTo((LoginFieldKind.Set, "srv", "new", Key)));
        var change = LoginField.Parse(LoginField.BuildChange("old", "new", null));
        Assert.That((change.Kind, change.Proof, change.NewPassword, change.DeviceKey),
            Is.EqualTo((LoginFieldKind.Change, "old", "new", (string?)null)));
    }

    [Test]
    public void Build_LongestForms()
    {
        Assert.That(LoginField.BuildSet(new string('s', 127), new string('n', 128), Key), Has.Length.EqualTo(283));
        Assert.That(LoginField.BuildChange(new string('o', 128), new string('n', 128), Key), Has.Length.EqualTo(287));
    }
}
