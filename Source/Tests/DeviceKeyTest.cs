using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class DeviceKeyTest
{
    [Test]
    public void Create_GivesAValidKey_AndTwoDiffer()
    {
        var a = DeviceKey.Create();
        var b = DeviceKey.Create();
        Assert.That(a, Has.Length.EqualTo(22));
        Assert.That(DeviceKey.IsValid(a), Is.True);
        Assert.That(a, Is.Not.EqualTo(b));
    }

    [Test]
    public void IsValid_RefusesBadKeys()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DeviceKey.IsValid(new string('a', 21)), Is.False);
            Assert.That(DeviceKey.IsValid(new string('a', 23)), Is.False);
            Assert.That(DeviceKey.IsValid(new string('a', 21) + "+"), Is.False);
            Assert.That(DeviceKey.IsValid(null), Is.False);
            Assert.That(DeviceKey.IsValid(""), Is.False);
            Assert.That(DeviceKey.IsValid(new string('a', 21) + "-"), Is.True);
            Assert.That(DeviceKey.IsValid(new string('a', 21) + "_"), Is.True);
        });
    }

    [Test]
    public void Hash_Is44Characters_Deterministic_AndDiffers()
    {
        var a = DeviceKey.Create();
        var b = DeviceKey.Create();
        Assert.That(DeviceKey.Hash(a), Has.Length.EqualTo(44));
        Assert.That(DeviceKey.Hash(a), Is.EqualTo(DeviceKey.Hash(a)));
        Assert.That(DeviceKey.Hash(a), Is.Not.EqualTo(DeviceKey.Hash(b)));
    }
}
