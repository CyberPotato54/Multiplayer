using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class HistoryLimitsTest
{
    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [Test]
    public void LargestSet_FitsTheFileLimit()
    {
        // 4 world files and cut.bin, 2 per uploaded map, the unsaved map logs, the other files (spec 3.3).
        var largest = 4 + 1 + 2 * HistoryLimits.MaxUploadMaps + HistoryLimits.MaxUnsavedMapLogs + HistoryLimits.MaxOtherFiles;
        Assert.That(largest, Is.EqualTo(213));
        Assert.That(largest + 1, Is.LessThanOrEqualTo(HistoryLimits.MaxGenerationFiles)); // plus generation.toml: 214
    }

    [Test]
    public void ModsHash_DefaultsToEmpty() =>
        Assert.That(new ServerInitData([], false, "1.6", [], [], default, []).ModsHash, Is.EqualTo(""));

    [TestCase("a\u0007b", "a?b")]
    [TestCase(null, "")]
    public void Clean_ReplacesControlCharacters(string? input, string expected) =>
        Assert.That(HistoryText.Clean(input), Is.EqualTo(expected));

    // N4 of review-final.md: the line and paragraph separators and the bidi format characters (embeddings, overrides
    // and isolates) are replaced as control characters are. r1-m9 of track-a-verify-code-r1.md: so are the three
    // directional marks (U+061C, U+200E, U+200F), the rest of the Unicode Bidi_Control set. The characters next to each
    // range stay.
    [Test]
    public void Clean_ReplacesSeparatorsAndBidiFormatCharacters()
    {
        foreach (var code in new[] { 0x061C, 0x200E, 0x200F, 0x2028, 0x2029, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2066, 0x2067, 0x2068, 0x2069 })
            Assert.That(HistoryText.Clean("a" + (char)code + "b"), Is.EqualTo("a?b"), $"U+{code:X4}");
        foreach (var code in new[] { 0x061B, 0x061D, 0x200D, 0x2010, 0x2027, 0x202F, 0x2065, 0x206A, 0x2070 })
            Assert.That(HistoryText.Clean("a" + (char)code + "b"), Is.EqualTo("a" + (char)code + "b"), $"U+{code:X4}");
    }

    [Test]
    public void Clean_CutsTo32Characters() =>
        Assert.That(HistoryText.Clean(new string('x', 40)).Length, Is.EqualTo(32));

    [Test]
    public void Texts_FormatTimesAndSizes()
    {
        Assert.That(HistoryText.Utc(new DateTime(2026, 11, 14, 20, 30, 15, DateTimeKind.Utc)), Is.EqualTo("2026-11-14 20:30 UTC"));
        Assert.That(HistoryText.MiB1(8472543), Is.EqualTo("8.1"));
        Assert.That(HistoryText.MiBUp(HistoryLimits.MiB + 1), Is.EqualTo(2));
        Assert.That(HistoryText.MiBRound(HistoryLimits.MiB + HistoryLimits.MiB / 2 + 1), Is.EqualTo(2));
        Assert.That(HistoryText.Sha256Hex([1, 2, 3]), Is.EqualTo("039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81"));
    }
}
