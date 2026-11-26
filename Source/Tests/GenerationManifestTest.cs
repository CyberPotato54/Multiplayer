using System.Text;
using Multiplayer.Common;
using Tomlyn;

namespace Tests;

[TestFixture]
public class GenerationManifestTest
{
    private const string Id = "000137-20261114T203015Z";

    private static GenerationManifest Example() => new(1, Id, 137, "joinpoint", false,
        new DateTime(2026, 11, 14, 20, 30, 15, DateTimeKind.Utc), 1234567, "dylan", "ok", "0.11.5+f1e2b37",
        "1b91a83337f652ad5275efacd7bb2bf149435dee9c29f719c5ffd544caa1e867", "", 8472543,
        [
            new("world.dat", 5120331, "dc8947df69367aff8d5a3c105d3e9aa6c85cb12299554cd65eec1b32a7cbca7a"),
            new("session.dat", 18204, "5f587ad6c2ce009d619c3bfdb0eab06e157bf4460d18b9bf722fbf9c06a4c055"),
            new("world_cmds.dat", 412, "f22d76319b047cdcef5b926c924ec166303c249f03a8fc61f3aa623f32244e6a"),
            new("state.bin", 4, "3e7917f43a31080c66b7e36f7686a65e57c23e04694f24d7e80e2e11215104a0"),
            new("maps/0.dat", 1733905, "bef039244d200e1a2bb13c3eb6976ed5c7d503343f559749d3092627074c0190"),
            new("maps/0_cmds.dat", 96, "07f8f12e6e18cbcfec51f25008e9a66b25315e023ef776ce70d4e26cfb0909ee"),
            new("maps/3.dat", 1598112, "5215a510157adf6e37786ce82d0332166d02dbdfa12929b5376c4e56e89abdba"),
            new("maps/3_cmds.dat", 4, "193e9155dd546baf616d95f1302e69ae5b62fe06f48c1fdb1251085dea8f09d0"),
            new("info.xml", 1311, "d101cf00308ff638ad84cfd569ecd1d0cbdeeadac6de9d5d21b0c45db1601787"),
            new("factions.toml", 164, "f21ae80bb2da312f6fc11ce889dcaf4505b05c3052c6e08e7de20cccca5803e7"),
        ]);

    private const string ExampleToml = """
        format = 1
        id = "000137-20261114T203015Z"
        seq = 137
        kind = "joinpoint"
        staged = false
        createdUtc = "2026-11-14T20:30:15Z"
        tick = 1234567
        issuer = "dylan"
        issuerState = "ok"
        serverVersion = "0.11.5+f1e2b37"
        modsHash = "1b91a83337f652ad5275efacd7bb2bf149435dee9c29f719c5ffd544caa1e867"
        request = ""
        bytes = 8472543

        [[file]]
        path = "world.dat"
        bytes = 5120331
        sha256 = "dc8947df69367aff8d5a3c105d3e9aa6c85cb12299554cd65eec1b32a7cbca7a"

        [[file]]
        path = "session.dat"
        bytes = 18204
        sha256 = "5f587ad6c2ce009d619c3bfdb0eab06e157bf4460d18b9bf722fbf9c06a4c055"

        [[file]]
        path = "world_cmds.dat"
        bytes = 412
        sha256 = "f22d76319b047cdcef5b926c924ec166303c249f03a8fc61f3aa623f32244e6a"

        [[file]]
        path = "state.bin"
        bytes = 4
        sha256 = "3e7917f43a31080c66b7e36f7686a65e57c23e04694f24d7e80e2e11215104a0"

        [[file]]
        path = "maps/0.dat"
        bytes = 1733905
        sha256 = "bef039244d200e1a2bb13c3eb6976ed5c7d503343f559749d3092627074c0190"

        [[file]]
        path = "maps/0_cmds.dat"
        bytes = 96
        sha256 = "07f8f12e6e18cbcfec51f25008e9a66b25315e023ef776ce70d4e26cfb0909ee"

        [[file]]
        path = "maps/3.dat"
        bytes = 1598112
        sha256 = "5215a510157adf6e37786ce82d0332166d02dbdfa12929b5376c4e56e89abdba"

        [[file]]
        path = "maps/3_cmds.dat"
        bytes = 4
        sha256 = "193e9155dd546baf616d95f1302e69ae5b62fe06f48c1fdb1251085dea8f09d0"

        [[file]]
        path = "info.xml"
        bytes = 1311
        sha256 = "d101cf00308ff638ad84cfd569ecd1d0cbdeeadac6de9d5d21b0c45db1601787"

        [[file]]
        path = "factions.toml"
        bytes = 164
        sha256 = "f21ae80bb2da312f6fc11ce889dcaf4505b05c3052c6e08e7de20cccca5803e7"

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static string Replace(string text, string from, string to)
    {
        Assert.That(text, Does.Contain(from));
        return text.Replace(from, to);
    }

    [Test]
    public void Id_FormatsAndParses()
    {
        var utc = new DateTime(2026, 11, 14, 20, 30, 15, DateTimeKind.Utc);
        Assert.That(GenerationId.Format(137, utc), Is.EqualTo("000137-20261114T203015Z"));
        Assert.That(GenerationId.Format(1234567, utc), Is.EqualTo("1234567-20261114T203015Z"));
        Assert.That(GenerationId.TryParse("000137-20261114T203015Z", out var seq, out var back) && seq == 137 && back == utc, Is.True);
    }

    [TestCase("137-20261114T203015Z")]
    [TestCase("../x")]
    [TestCase("000137-20261114T203015Z.tmp")]
    [TestCase("0001370000-20261114T203015Z")]
    [TestCase("000137-20261114T203015Z\n")]
    public void Id_PatternRefuses(string id) => Assert.That(GenerationId.Pattern.IsMatch(id), Is.False);

    [TestCase("000137-20261399T203015Z")]
    [TestCase("x")]
    public void Id_TryParse_RefusesWhatIsNoId(string id) =>
        Assert.That(GenerationId.TryParse(id, out _, out _), Is.False);

    [Test]
    public void SeqOfEntry_ReadsTmpAndDelNames()
    {
        Assert.That(GenerationId.SeqOfEntry("000138-20261114T203015Z.tmp"), Is.EqualTo(138));
        Assert.That(GenerationId.SeqOfEntry("000101-20261114T203015Z.del"), Is.EqualTo(101));
        Assert.That(GenerationId.SeqOfEntry("000137-20261114T203015Z"), Is.EqualTo(137));
        Assert.That(GenerationId.SeqOfEntry("x"), Is.Null);
        Assert.That(GenerationId.SeqOfEntry("12"), Is.Null);
        Assert.That(GenerationId.SeqOfEntry("state.toml"), Is.Null);
    }

    [Test]
    public void Manifest_WritesTheSpecExample() =>
        Assert.That(Example().ToToml(), Is.EqualTo(Lf(ExampleToml)));

    [Test]
    public void Manifest_RoundTrips()
    {
        Assert.That(GenerationManifest.TryParse(Lf(ExampleToml), Id, out var parsed, out var reason), Is.True, reason);
        // Record equality compares the Files list by reference, so the scalars and the list are compared apart.
        var none = Array.Empty<ManifestFile>();
        Assert.That(parsed! with { Files = none }, Is.EqualTo(Example() with { Files = none }));
        Assert.That(parsed!.Files, Is.EqualTo(Example().Files));
    }

    [TestCase("../world.dat")]
    [TestCase("/world.dat")]
    [TestCase("a/b/c/d/e")]
    [TestCase("maps/./0.dat")]
    [TestCase("maps\\0.dat")]
    [TestCase("a b.txt")]
    [TestCase("")]
    [TestCase("maps//0.dat")]
    [TestCase("world.dat\n")]
    [TestCase("maps/0.dat\n")]
    [TestCase("..\n")]
    [TestCase("generation.toml")]
    [TestCase("Generation.toml")]
    public void CheckPath_Refuses(string path) =>
        Assert.That(GenerationManifest.CheckPath(path), Is.EqualTo($"path \"{path}\" breaks the path rule"));

    [Test]
    public void CheckPath_AcceptsFourSegments() =>
        Assert.That(GenerationManifest.CheckPath("a/b.c/d_e/f-1.toml"), Is.Null);

    private static string WithFiles(int count)
    {
        var text = Lf(ExampleToml);
        var sb = new StringBuilder(text.Substring(0, text.IndexOf("\n[[file]]", StringComparison.Ordinal)));
        for (var i = 0; i < count; i++)
            sb.Append($"\n[[file]]\npath = \"f{i}.txt\"\nbytes = 1\nsha256 = \"{new string('a', 64)}\"\n");
        return sb.ToString();
    }

    [Test]
    public void Manifest_With257Files_IsInvalid_256AreValid()
    {
        Assert.That(GenerationManifest.TryParse(WithFiles(256), Id, out _, out var ok), Is.True, ok);
        Assert.That(GenerationManifest.TryParse(WithFiles(257), Id, out var m, out var reason), Is.False);
        Assert.That(m, Is.Null);
        Assert.That(reason, Is.EqualTo("it lists 257 files, more than 256"));
    }

    [Test]
    public void Manifest_Over256KiB_IsInvalid()
    {
        var text = Lf(ExampleToml) + "# " + new string('x', 256 * 1024);
        Assert.That(GenerationManifest.TryParse(text, Id, out _, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("generation.toml is over 256 KiB"));
    }

    [Test]
    public void Manifest_DuplicatePath_IsInvalid()
    {
        var text = Replace(Lf(ExampleToml), "path = \"session.dat\"", "path = \"world.dat\"");
        Assert.That(GenerationManifest.TryParse(text, Id, out _, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("path \"world.dat\" is listed twice"));
    }

    [Test]
    public void Manifest_BadPath_IsInvalid()
    {
        var text = Replace(Lf(ExampleToml), "path = \"state.bin\"", "path = \"../state.bin\"");
        Assert.That(GenerationManifest.TryParse(text, Id, out _, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("path \"../state.bin\" breaks the path rule"));
    }

    [Test]
    public void Manifest_IdOtherThanTheDirectory_IsInvalid()
    {
        Assert.That(GenerationManifest.TryParse(Lf(ExampleToml), "000138-20261114T203015Z", out _, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("id 000137-20261114T203015Z differs from the directory name"));
    }

    [Test]
    public void Manifest_Format2_AndMissingKey_AreInvalid()
    {
        Assert.That(GenerationManifest.TryParse(Replace(Lf(ExampleToml), "format = 1", "format = 2"), Id, out _, out var r1), Is.False);
        Assert.That(r1, Is.EqualTo("format 2 is not 1"));
        Assert.That(GenerationManifest.TryParse(Replace(Lf(ExampleToml), "tick = 1234567\n", ""), Id, out _, out var r2), Is.False);
        Assert.That(r2, Is.EqualTo("tick is missing"));
    }

    [Test]
    public void Manifest_NotToml_DoesNotParse()
    {
        Assert.That(GenerationManifest.TryParse("format = = =", Id, out _, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("generation.toml does not parse"));
    }

    [Test]
    public void Manifest_UnknownKeys_AreIgnored()
    {
        var text = Replace(Lf(ExampleToml), "request = \"\"", "request = \"\"\nfuture = 5");
        Assert.That(GenerationManifest.TryParse(text, Id, out _, out var reason), Is.True, reason);
    }

    [Test]
    public void Manifest_QuotesStringValues_AndRoundTrips()
    {
        var m = Example() with { Issuer = "a\"b\\c\nd", Request = "2026-11-14T20:30:15Z 000136-20261114T203015Z" };
        Assert.That(GenerationManifest.TryParse(m.ToToml(), Id, out var parsed, out var reason), Is.True, reason);
        Assert.That(parsed!.Issuer, Is.EqualTo("a\"b\\c\nd"));
        Assert.That(parsed.Request, Is.EqualTo(m.Request));
    }

    [TestCase("a\nb", "\"a\\nb\"")]
    [TestCase("a\"b\\c", "\"a\\\"b\\\\c\"")]
    [TestCase("a\rb\tc", "\"a\\rb\\tc\"")]
    [TestCase("a\u0001b", "\"a\\u0001b\"")]
    public void TomlText_Quote_EscapesQuoteBackslashAndControlCharacters(string value, string expected) // D16
    {
        Assert.That(TomlText.Quote(value), Is.EqualTo(expected));
        var model = Toml.ToModel("k = " + TomlText.Quote(value));
        Assert.That(model["k"], Is.EqualTo(value));
    }

    [Test]
    public void Marker_EncodesAsTheSpecShows()
    {
        var bytes = GenerationMarker.Encode(MarkerWord.Applying, Id);
        Assert.That(bytes.Length, Is.EqualTo(64));
        Assert.That(Encoding.ASCII.GetString(bytes), Is.EqualTo("applying  000137-20261114T203015Z" + new string(' ', 30) + "\n"));
    }

    [TestCase(MarkerWord.Applying)]
    [TestCase(MarkerWord.Restoring)]
    [TestCase(MarkerWord.Applied)]
    public void Marker_RoundTrips(MarkerWord word) =>
        Assert.That(GenerationMarker.Decode(GenerationMarker.Encode(word, Id)), Is.EqualTo(new MarkerState(MarkerForm.Named, word, Id)));

    [Test]
    public void Marker_AppliedOverwrite_KeepsTheId()
    {
        var bytes = GenerationMarker.Encode(MarkerWord.Restoring, Id);
        GenerationMarker.WordBytes(MarkerWord.Applied).CopyTo(bytes, 0);
        Assert.That(GenerationMarker.WordBytes(MarkerWord.Applied).Length, Is.EqualTo(9));
        Assert.That(GenerationMarker.Decode(bytes), Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Applied, Id)));
    }

    // The design pass hist-sm: a rollback's marker carries its restore point, "-" when it kept none.
    [Test]
    public void Marker_WithARestorePoint_EncodesAsTheSpecShows_AndRoundTrips()
    {
        const string point = "000140-20261114T210000Z";
        var bytes = GenerationMarker.Encode(MarkerWord.Restoring, Id, point);
        Assert.That(Encoding.ASCII.GetString(bytes), Is.EqualTo("restoring " + Id + " " + point + new string(' ', 6) + "\n"));
        Assert.That(GenerationMarker.Decode(bytes), Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Restoring, Id, point)));

        var none = GenerationMarker.Encode(MarkerWord.Restoring, Id, "");
        Assert.That(Encoding.ASCII.GetString(none), Is.EqualTo("restoring " + Id + " -" + new string(' ', 28) + "\n"));
        Assert.That(GenerationMarker.Decode(none), Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Restoring, Id, "")));
    }

    [Test]
    public void Marker_TwoIdsOfTheLongestForm_FillBytes0To62()
    {
        const string longest = "123456789-20261114T203015Z";
        var bytes = GenerationMarker.Encode(MarkerWord.Restoring, longest, longest);
        Assert.That(bytes.Length, Is.EqualTo(64));
        Assert.That(bytes[62], Is.EqualTo((byte)'Z'));
        Assert.That(GenerationMarker.Decode(bytes),
            Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Restoring, longest, longest)));
    }

    [Test]
    public void Marker_AppliedOverwrite_KeepsTheRestorePoint()
    {
        const string point = "000140-20261114T210000Z";
        var bytes = GenerationMarker.Encode(MarkerWord.Restoring, Id, point);
        GenerationMarker.WordBytes(MarkerWord.Applied).CopyTo(bytes, 0);
        Assert.That(GenerationMarker.Decode(bytes), Is.EqualTo(new MarkerState(MarkerForm.Named, MarkerWord.Applied, Id, point)));
    }

    [TestCase("x")]
    [TestCase("--")]
    [TestCase("000140-2026")]
    [TestCase(" 000140-20261114T210000Z")]
    [TestCase("000140-20261114T210000Z x")]
    public void Marker_BadRestorePointField_IsUnreadable(string field)
    {
        var bytes = Encoding.ASCII.GetBytes(("restoring " + Id + " " + field).PadRight(63) + "\n");
        Assert.That(GenerationMarker.Decode(bytes).Form, Is.EqualTo(MarkerForm.Unreadable));
    }

    [Test]
    public void Marker_FourBytes_IsTheReliabilityForm() =>
        Assert.That(GenerationMarker.Decode(BitConverter.GetBytes(1234)).Form, Is.EqualTo(MarkerForm.Reliability));

    [TestCase(63)]
    [TestCase(65)]
    public void Marker_OtherLengths_AreUnreadable(int length) =>
        Assert.That(GenerationMarker.Decode(new byte[length]).Form, Is.EqualTo(MarkerForm.Unreadable));

    [Test]
    public void Marker_UnknownWordOrBadIdOrNoLineFeed_IsUnreadable()
    {
        var good = GenerationMarker.Encode(MarkerWord.Applying, Id);
        var badWord = (byte[])good.Clone();
        badWord[0] = (byte)'x';
        var badId = (byte[])good.Clone();
        badId[12] = (byte)'z';
        var noLf = (byte[])good.Clone();
        noLf[63] = (byte)' ';
        var junkPad = (byte[])good.Clone();
        junkPad[50] = (byte)'q';
        var lfInPad = (byte[])good.Clone();
        lfInPad[33] = (byte)'\n';
        foreach (var bytes in new[] { badWord, badId, noLf, junkPad, lfInPad })
            Assert.That(GenerationMarker.Decode(bytes).Form, Is.EqualTo(MarkerForm.Unreadable));
    }
}
