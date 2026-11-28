using System.Text;
using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class ScramTest
{
    private static readonly byte[] RfcSalt = Convert.FromBase64String("W22ZaJ0SNY7soEsUEjb6gQ==");
    private const string RfcAuth = "n=user,r=rOprNGfwEbeRWgbNEkqO,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0," +
        "s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096,c=biws,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0";
    private const string DeviceKeyText = "AAAAAAAAAAAAAAAAAAAAAA";
    private static byte[] Auth => Encoding.ASCII.GetBytes(RfcAuth);
    private static byte[] Sp => Scram.SaltedPassword("pencil", RfcSalt, 4096);

    [Test] public void Rfc7677_SaltedPassword() => Assert.That(Convert.ToHexString(Sp).ToLowerInvariant(),
        Is.EqualTo("c4a49510323ab4f952cac1fa99441939e78ea74d6be81ddf7096e87513dc615d"));

    [Test]
    public void Rfc7677_StoredKeyAndServerKey()
    {
        Assert.That(Convert.ToBase64String(Scram.StoredKey(Scram.ClientKey(Sp))), Is.EqualTo("WG5d8oPm3OtcPnkdi4Uo7BkeZkBFzpcXkuLmtbsT4qY="));
        Assert.That(Convert.ToBase64String(Scram.ServerKey(Sp)), Is.EqualTo("wfPLwcE6nTWhTAmQ7tl2KeoiWGPlZqQxSrmfPwDl2dU="));
    }

    [Test]
    public void Rfc7677_ClientProofAndServerSignature()
    {
        Assert.That(Convert.ToBase64String(Scram.ClientProof(Sp, Auth)), Is.EqualTo("dHzbZapWIk4jUhN+Ute9ytag9zjfMHgsqmmiz7AndVQ="));
        Assert.That(Convert.ToBase64String(Scram.ServerSignature(Scram.ServerKey(Sp), Auth)), Is.EqualTo("6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4="));
    }

    [Test]
    public void CheckClientProof_AcceptsTheRfcProof_AndGivesTheClientKey()
    {
        var stored = Scram.StoredKey(Scram.ClientKey(Sp));
        var proof = Scram.ClientProof(Sp, Auth);

        Assert.That(Scram.CheckClientProof(stored, Auth, proof, out var clientKey), Is.True);
        Assert.That(clientKey, Is.EqualTo(Scram.ClientKey(Sp)));
    }

    [TestCase("flip")]
    [TestCase("null")]
    [TestCase("short")]
    [TestCase("otherAuth")]
    public void CheckClientProof_Refuses(string kind)
    {
        var stored = Scram.StoredKey(Scram.ClientKey(Sp));
        var proof = Scram.ClientProof(Sp, Auth);
        var auth = Auth;
        byte[]? given = proof;
        switch (kind)
        {
            case "flip": given = (byte[])proof.Clone(); given[5] ^= 0x01; break;
            case "null": given = null; break;
            case "short": given = proof.Take(31).ToArray(); break;
            case "otherAuth": auth = Encoding.ASCII.GetBytes(RfcAuth + "x"); break;
        }

        Assert.That(Scram.CheckClientProof(stored, auth, given, out _), Is.False);
    }

    [Test]
    public void SealDevice_OpensToTheDeviceHash()
    {
        var clientKey = Scram.ClientKey(Sp);
        var sealedDevice = Scram.SealDevice(clientKey, Auth, DeviceKeyText);

        Assert.That(sealedDevice, Has.Length.EqualTo(64));
        Assert.That(Scram.OpenDevice(clientKey, Auth, sealedDevice), Is.EqualTo(DeviceKey.Hash(DeviceKeyText)));
    }

    [Test]
    public void OpenDevice_RefusesOtherKeyOtherAuthATamperedSealAndAShortSeal()
    {
        var clientKey = Scram.ClientKey(Sp);
        var sealedDevice = Scram.SealDevice(clientKey, Auth, DeviceKeyText);
        var otherKey = Scram.ClientKey(Scram.SaltedPassword("other", RfcSalt, 4096));
        var tampered = (byte[])sealedDevice.Clone();
        tampered[3] ^= 0x01;
        var tamperedTag = (byte[])sealedDevice.Clone();
        tamperedTag[63] ^= 0x01;

        Assert.That(Scram.OpenDevice(otherKey, Auth, sealedDevice), Is.Null);
        Assert.That(Scram.OpenDevice(clientKey, Encoding.ASCII.GetBytes("other"), sealedDevice), Is.Null);
        Assert.That(Scram.OpenDevice(clientKey, Auth, tampered), Is.Null);
        Assert.That(Scram.OpenDevice(clientKey, Auth, tamperedTag), Is.Null);
        Assert.That(Scram.OpenDevice(clientKey, Auth, sealedDevice.Take(63).ToArray()), Is.Null);
        Assert.That(Scram.OpenDevice(clientKey, Auth, null), Is.Null);
    }

    [Test]
    public void SealDevice_DiffersPerAuthMessage()
    {
        var clientKey = Scram.ClientKey(Sp);

        Assert.That(Scram.SealDevice(clientKey, Auth, DeviceKeyText),
            Is.Not.EqualTo(Scram.SealDevice(clientKey, Encoding.ASCII.GetBytes("another"), DeviceKeyText)));
    }

    [Test]
    public void RandomBytes_HasTheLength_AndVaries()
    {
        Assert.That(Scram.RandomBytes(24), Has.Length.EqualTo(Scram.NonceBytes));
        Assert.That(Scram.RandomBytes(24), Is.Not.EqualTo(Scram.RandomBytes(24)));
    }
}
