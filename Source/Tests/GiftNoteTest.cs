using Multiplayer.Common.Exchange;

namespace Tests;

/// <summary>S9: the note rule and the texts of the gift letter.</summary>
[TestFixture]
public class GiftNoteTest
{
    [Test]
    public void NullAndEmptyGiveNothing()
    {
        Assert.That(GiftNoteRule.Clean(null), Is.EqualTo(""));
        Assert.That(GiftNoteRule.Clean(""), Is.EqualTo(""));
        Assert.That(GiftNoteRule.Clean("   \t\n"), Is.EqualTo(""));
    }

    [Test]
    public void TabsAndLineBreaksBecomeOneSpace() =>
        Assert.That(GiftNoteRule.Clean("a\t\tb\r\nc\n\n d"), Is.EqualTo("a b c d"));

    [Test]
    public void LeadingAndTrailingSpacesAreTrimmed() =>
        Assert.That(GiftNoteRule.Clean("   thanks  "), Is.EqualTo("thanks"));

    [Test]
    public void AControlCharacterBecomesASpace() =>
        Assert.That(GiftNoteRule.Clean("a\u0001b\u0007c"), Is.EqualTo("a b c"));

    [Test]
    public void LongTextIsCutTo120()
    {
        var cleaned = GiftNoteRule.Clean(new string('x', 200));
        Assert.That(cleaned.Length, Is.EqualTo(120));
        Assert.That(GiftNoteRule.MaxLength, Is.EqualTo(120));
    }

    [Test]
    public void ASurrogatePairAtTheCutIsNotSplit()
    {
        var text = new string('x', 119) + "\U0001F600" + "tail";
        var cleaned = GiftNoteRule.Clean(text);

        Assert.That(cleaned.Length, Is.EqualTo(119));
        Assert.That(char.IsHighSurrogate(cleaned[^1]), Is.False);
    }

    [Test]
    public void ASurrogatePairThatFitsIsKept()
    {
        var text = new string('x', 118) + "\U0001F600" + "tail";
        Assert.That(GiftNoteRule.Clean(text), Is.EqualTo(new string('x', 118) + "\U0001F600"));
    }

    [Test]
    public void CleaningTwiceChangesNothing()
    {
        foreach (var raw in new[] { "  a\tb  ", new string('y', 300), "x \n y", new string('x', 119) + "\U0001F600z", "" })
            Assert.That(GiftNoteRule.Clean(GiftNoteRule.Clean(raw)), Is.EqualTo(GiftNoteRule.Clean(raw)));
    }

    private static readonly string[] Markup =
    {
        "<color=red>hi</color>", "<size=999>big", "</b>x", "a < b", "<color=#00000000>hidden", "x>y", "<<>>",
    };

    [Test]
    public void ANoteHasNoTag()
    {
        foreach (var raw in Markup)
        {
            var cleaned = GiftNoteRule.Clean(raw);
            Assert.That(cleaned, Does.Not.Contain("<").And.Not.Contain(">"), raw);
            Assert.That(cleaned, Is.Not.Empty, raw);
        }

        Assert.That(GiftNoteRule.Clean("<size=999>big"), Is.EqualTo("‹size=999›big"));
        Assert.That(GiftNoteRule.Clean("a < b"), Is.EqualTo("a ‹ b"));
    }

    [Test]
    public void TheLengthCapCountsAfterCleaning()
    {
        var cleaned = GiftNoteRule.Clean(new string('<', 200));

        Assert.That(cleaned.Length, Is.EqualTo(120));
        Assert.That(cleaned, Is.EqualTo(new string('‹', 120)));
        Assert.That(GiftNoteRule.Clean(GiftNoteRule.Clean("<color=red>" + new string('x', 200))),
            Is.EqualTo(GiftNoteRule.Clean("<color=red>" + new string('x', 200))));
    }

    // RimWorld's ColoredText.Resolve parses (*Name) and (*Name=arg) up to (/Name).
    [Test]
    public void ARimWorldTagCannotBeFormed()
    {
        foreach (var raw in new[] { "(*Color=#FF0000)hi(/Color)", "(*Name)", "(/", "x(*Bold)y", "(/Color)" })
        {
            foreach (var cleaned in new[] { GiftNoteRule.Clean(raw), GiftNoteRule.CleanName(raw) })
            {
                Assert.That(cleaned, Does.Not.Contain("(*"), raw);
                Assert.That(cleaned, Does.Not.Contain("(/"), raw);
            }
        }

        Assert.That(GiftNoteRule.Clean("(*Color=#FF0000)hi(/Color)"), Is.EqualTo("（*Color=#FF0000)hi（/Color)"));
        Assert.That(GiftNoteRule.Clean("(/"), Is.EqualTo("（/"));
    }

    [Test]
    public void OtherParenthesesStayAsTheyAre()
    {
        Assert.That(GiftNoteRule.Clean("thanks (see you)"), Is.EqualTo("thanks (see you)"));
        Assert.That(GiftNoteRule.CleanName("Alpha (north)"), Is.EqualTo("Alpha (north)"));
        Assert.That(GiftNoteRule.Clean("(a)*b/(c"), Is.EqualTo("(a)*b/(c"));
        Assert.That(GiftNoteRule.Clean("trailing ("), Is.EqualTo("trailing ("));
    }

    [Test]
    public void TheCapStillCountsAfterTheTagFix() =>
        Assert.That(GiftNoteRule.Clean(string.Concat(Enumerable.Repeat("(*", 100))).Length, Is.EqualTo(120));

    [Test]
    public void TheLetterTextCarriesNoRimWorldTagFromTheNameOrTheNote()
    {
        var text = GiftTexts.Text("(*Color=red)Alpha", "5 steel", "(/Color) hi");

        Assert.That(text, Does.Not.Contain("(*").And.Not.Contain("(/"));
        Assert.That(GiftTexts.Label("(*Bold)A"), Does.Not.Contain("(*"));
    }

    [Test]
    public void BidiControlsAndZeroWidthCharactersAreDropped()
    {
        var evil = "a​b‮c⁦d⁩e﻿f‏g‪h";

        Assert.That(GiftNoteRule.Clean(evil), Is.EqualTo("abcdefgh"));
        Assert.That(GiftNoteRule.CleanName(evil), Is.EqualTo("abcdefgh"));
        Assert.That(GiftNoteRule.ColonyName(evil), Is.EqualTo("abcdefgh"));
    }

    [Test]
    public void AColonyNameIsCappedAtSixty()
    {
        Assert.That(GiftNoteRule.MaxColonyNameLength, Is.EqualTo(60));
        Assert.That(GiftNoteRule.ColonyName(new string('n', 200)).Length, Is.EqualTo(60));
        Assert.That(GiftNoteRule.ColonyName("<b>Alpha"), Is.EqualTo("‹b›Alpha"));
        Assert.That(GiftNoteRule.ColonyName(null), Is.EqualTo(""));
        var cut = GiftNoteRule.ColonyName(new string('n', 59) + "😀tail");
        Assert.That(char.IsHighSurrogate(cut[^1]), Is.False);
    }

    [Test]
    public void TheLetterLabelCapsALongColonyName()
    {
        var label = GiftTexts.Label(new string('n', 500));

        Assert.That(label.Length, Is.EqualTo("A gift from ".Length + 60));
        Assert.That(GiftTexts.Text(new string('n', 500), "5 steel", "").Length, Is.LessThan(200));
    }

    private static readonly char[] Invisible =
        Enumerable.Range(0x200B, 5).Concat(Enumerable.Range(0x202A, 5)).Concat(Enumerable.Range(0x2066, 4))
            .Append(0xFEFF).Select(i => (char)i).ToArray();

    [Test]
    public void AnInvisibleCharacterInsideATagStartDoesNotHideIt()
    {
        foreach (var c in Invisible)
            foreach (var raw in new[]
                     {
                         "(" + c + "*Color=red)hi(" + c + "/Color)", "(" + c + c + "/", "<" + c + "color=red>x", "<" + c + "/b>",
                         "(" + c + "*Name)",
                     })
                foreach (var cleaned in new[]
                         {
                             GiftNoteRule.Clean(raw), GiftNoteRule.CleanName(raw), GiftNoteRule.ColonyName(raw),
                             GiftTexts.Label(raw), GiftTexts.Text(raw, "x", raw),
                         })
                {
                    var label = $"U+{(int)c:X4} in '{raw.Replace(c.ToString(), "<inv>")}'";
                    Assert.That(cleaned, Does.Not.Contain("(*"), label);
                    Assert.That(cleaned, Does.Not.Contain("(/"), label);
                    Assert.That(cleaned, Does.Not.Contain("<"), label);
                    Assert.That(cleaned, Does.Not.Contain(">"), label);
                }
    }

    [Test]
    public void TheCleanerIsIdempotentOnInvisibleCharacterInput()
    {
        foreach (var c in Invisible)
        {
            var raw = "a(" + c + "*Color=red) b<" + c + "i>(" + c + "/x)";
            Assert.That(GiftNoteRule.CleanName(GiftNoteRule.CleanName(raw)), Is.EqualTo(GiftNoteRule.CleanName(raw)));
            Assert.That(GiftNoteRule.Clean(GiftNoteRule.Clean(raw)), Is.EqualTo(GiftNoteRule.Clean(raw)));
            Assert.That(GiftNoteRule.ColonyName(GiftNoteRule.ColonyName(raw)), Is.EqualTo(GiftNoteRule.ColonyName(raw)));
        }
    }

    [Test]
    public void AColonyNameHasNoTag()
    {
        foreach (var raw in Markup)
            Assert.That(GiftNoteRule.CleanName(raw), Does.Not.Contain("<").And.Not.Contain(">"), raw);

        Assert.That(GiftNoteRule.CleanName("  <b>Alpha</b>\n"), Is.EqualTo("‹b›Alpha‹/b›"));
        Assert.That(GiftNoteRule.CleanName(null), Is.EqualTo(""));
        Assert.That(GiftNoteRule.CleanName(new string('n', 300)).Length, Is.EqualTo(300), "a name has no length cap");
    }

    [Test]
    public void TheLetterTextCarriesNoTagFromTheNameOrTheNote()
    {
        var label = GiftTexts.Label("<color=red>Alpha");
        var text = GiftTexts.Text("<size=999>Alpha</size>", "5 steel", "<color=#00000000>hidden</color>");

        Assert.That(label, Does.Not.Contain("<").And.Not.Contain(">"));
        Assert.That(text, Does.Not.Contain("<").And.Not.Contain(">"));
        Assert.That(label, Is.EqualTo("A gift from ‹color=red›Alpha"));
    }

    [Test]
    public void TheLetterTextWithAndWithoutANote()
    {
        Assert.That(GiftTexts.Label("Alpha"), Is.EqualTo("A gift from Alpha"));
        Assert.That(GiftTexts.Text("Alpha", "5 steel", ""),
            Is.EqualTo("Alpha sent you a gift by pod.\n\nContents: 5 steel."));
        Assert.That(GiftTexts.Text("Alpha", "5 steel", "thanks"),
            Is.EqualTo("Alpha sent you a gift by pod.\n\nContents: 5 steel.\n\nTheir note: \"thanks\""));
    }

    [Test]
    public void TheContentsListCutsAtSixKindsAndCountsTheRest()
    {
        var items = Enumerable.Range(1, 8).Select(i => ("Def" + i, "label" + i, i)).ToList();
        var text = GiftTexts.Contents(items, 0);

        Assert.That(text, Is.EqualTo("1 label1, 2 label2, 3 label3, 4 label4, 5 label5, 6 label6, and 2 more kinds"));
    }

    [Test]
    public void TheContentsListDoesNotDependOnTheOrderGiven()
    {
        var items = new[] { ("B", "bee", 2), ("A", "ant", 1), ("C", "cat", 3) };

        Assert.That(GiftTexts.Contents(items, 0), Is.EqualTo(GiftTexts.Contents(items.Reverse(), 0)));
        Assert.That(GiftTexts.Contents(items, 0), Is.EqualTo("1 ant, 2 bee, 3 cat"));
    }

    [Test]
    public void ColonistsComeFirstAndEmptyPodsSayNothing()
    {
        Assert.That(GiftTexts.Contents(new[] { ("Steel", "steel", 5) }, 2), Is.EqualTo("2 colonists, 5 steel"));
        Assert.That(GiftTexts.Contents(Array.Empty<(string, string, int)>(), 0), Is.EqualTo("nothing you can see"));
    }

    [Test]
    public void OneMoreKindIsSingular()
    {
        var items = Enumerable.Range(1, 7).Select(i => ("Def" + i, "l" + i, 1));
        Assert.That(GiftTexts.Contents(items, 0), Does.EndWith(", and 1 more kind"));
    }

    [Test]
    public void EveryTextFormatsAndHasNoEmDash()
    {
        foreach (var text in GiftTexts.All)
        {
            Assert.That(text, Does.Not.Contain("—"), text);
            Assert.DoesNotThrow(() => string.Format(text, "a"), text);
        }

        Assert.That(GiftTexts.WindowTitle, Is.EqualTo("Add a note to the gift?"));
        Assert.That(string.Format(GiftTexts.Hint, "Bravo"), Is.EqualTo("A few words for Bravo"));
    }
}
