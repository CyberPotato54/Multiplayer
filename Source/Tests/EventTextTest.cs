using Multiplayer.Common;

namespace Tests;

[TestFixture]
public class EventTextTest
{
    [Test]
    public void ControlCharactersAndLineBreaks_AreRemoved() =>
        Assert.That(EventText.Clean("a\u0000b\nc\r\td\u007fe\u0085f", 100), Is.EqualTo("abcdef"));

    [Test]
    public void UnicodeLineSeparators_AreRemoved() =>
        Assert.That(EventText.Clean("a\u2028b\u2029c", 100), Is.EqualTo("abc"));

    [Test]
    public void Text_IsCutAtTheLimit() => Assert.That(EventText.Clean("abcdef", 3), Is.EqualTo("abc"));

    [Test]
    public void Cut_NeverSplitsASurrogatePair() =>
        Assert.That(EventText.Clean("ab\U0001F600", 3), Is.EqualTo("ab"));

    [Test]
    public void Null_GivesEmpty() => Assert.That(EventText.Clean(null, 10), Is.EqualTo(""));

    [Test]
    public void LoneSurrogates_AreRemoved()
    {
        Assert.That(EventText.Clean("a\uD800b\uDC00c", 100), Is.EqualTo("abc"));
        Assert.That(EventText.Clean("x\U0001F600", 100), Is.EqualTo("x\U0001F600"));
    }

    [TestCase(0x202A)]
    [TestCase(0x202B)]
    [TestCase(0x202C)]
    [TestCase(0x202D)]
    [TestCase(0x202E)]
    [TestCase(0x2066)]
    [TestCase(0x2067)]
    [TestCase(0x2068)]
    [TestCase(0x2069)]
    [TestCase(0x061C)]
    [TestCase(0x200E)]
    [TestCase(0x200F)]
    public void BidiFormatCharacters_AreRemoved(int code) =>
        Assert.That(EventText.Clean("a" + (char)code + "b", 100), Is.EqualTo("ab"));

    [TestCase(0x2029, true)]
    [TestCase(0x2030, false)]
    [TestCase(0x2065, false)]
    [TestCase(0x206A, false)]
    [TestCase(0x2027, false)]
    [TestCase(0x061B, false)]
    [TestCase(0x061D, false)]
    [TestCase(0x200D, false)]
    [TestCase(0x2010, false)]
    public void CharactersNextToTheRanges(int code, bool removed) =>
        Assert.That(EventText.Clean("a" + (char)code + "b", 100), Is.EqualTo(removed ? "ab" : "a" + (char)code + "b"));

    // F-7 of the round 1 final review
    // (FinalReviewProbe.EventTextClean_KeepsThreeBidiMarks_ThatHistoryTextCleanReplaces): EventText.Clean kept U+061C,
    // U+200E and U+200F, which HistoryText.Clean replaces. Both now keep out the same set, EventText.Clean by removing
    // and HistoryText.Clean by replacing with a question mark.
    [Test]
    public void EventTextAndHistoryText_KeepOutTheSameCharacters()
    {
        for (var code = 0; code <= 0xFFFF; code++)
        {
            var c = (char)code;
            if (char.IsSurrogate(c)) continue;
            var text = "a" + c + "b";
            var removed = EventText.Clean(text, 100) == "ab";
            var replaced = HistoryText.Clean(text) == "a?b" && c != '?';
            Assert.That(removed, Is.EqualTo(replaced), $"U+{code:X4}");
        }
    }

    [TestCase(DateTimeKind.Utc)]
    [TestCase(DateTimeKind.Unspecified)]
    public void Utc_TreatsUtcAndUnspecifiedAsUtc(DateTimeKind kind) =>
        Assert.That(EventText.Utc(new DateTime(2026, 11, 20, 19, 3, 12, kind)), Is.EqualTo("2026-11-20T19:03:12Z"));

    [Test]
    public void Utc_Local_IsConverted()
    {
        var local = new DateTime(2026, 11, 20, 19, 3, 12, DateTimeKind.Utc).ToLocalTime();
        Assert.That(EventText.Utc(local), Is.EqualTo("2026-11-20T19:03:12Z"));
    }

    [Test]
    public void Utc_IsSecondsAndZ() =>
        Assert.That(EventText.Utc(new DateTime(2026, 11, 20, 19, 3, 12, 500, DateTimeKind.Utc)),
            Is.EqualTo("2026-11-20T19:03:12Z"));
}
