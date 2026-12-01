using Multiplayer.Common.Social;

namespace Tests;

// A colony name is typed by a player and drawn on other players' screens: in the Who is on rows, the chat tooltip, the Away
// cards, the Factions window and the sidebar. The cleaner is a pure, culture-invariant function (GiftNoteRule.CleanName): it is
// applied when the name is stored, in the synced colony creation command, so every client stores the same name, and again
// wherever the name is drawn, which also covers worlds that already hold a name with markup.
[TestFixture]
public class ColonyNameCleaningTest
{
    private static readonly string[] Hostile =
    [
        "<size=300>Big",
        "(*Color=red)Red",
        "(​*Color=red)Hidden",
        "<color=#ff0000>Red</color> colony",
        "a​b‮c\nd",
    ];

    private static void AssertPlain(string name)
    {
        Assert.That(name, Does.Not.Contain("<").And.Not.Contain(">").And.Not.Contain("(*").And.Not.Contain("(/"), name);
        Assert.That(name.Any(c => char.IsControl(c) || c is >= '​' and <= '‏' or >= '‪' and <= '‮'), Is.False, name);
    }

    [Test]
    public void ANewColonyName_IsCleaned_ForEveryHostileForm()
    {
        foreach (var typed in Hostile)
        {
            var name = PlayerText.NewColonyName(typed);
            AssertPlain(name);
            Assert.That(name, Is.Not.Empty);
            Assert.That(PlayerText.NewColonyName(name), Is.EqualTo(name), "idempotent: a stored name is not changed again");
            Assert.That(PlayerText.Show(name), Is.EqualTo(name), "and drawing it changes nothing");
        }
    }

    [Test]
    public void TheCleanedName_KeepsTheWordsAPlayerTyped()
    {
        Assert.That(PlayerText.NewColonyName("Ben's  colony"), Is.EqualTo("Ben's colony"));
        Assert.That(PlayerText.NewColonyName("  Red  Dawn "), Is.EqualTo("Red Dawn"));
        Assert.That(PlayerText.NewColonyName("<size=300>Big"), Does.Contain("size=300").And.Contain("Big"));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("​​")]
    [TestCase(null)]
    public void ANameWithNothingLeft_BecomesColony_NotEmpty(string? typed) =>
        Assert.That(PlayerText.NewColonyName(typed), Is.EqualTo("Colony"));

    [Test]
    public void ANameIsCutAtSixtyCharacters_NeverInsideAPair()
    {
        var name = PlayerText.NewColonyName(new string('a', 59) + "\U0001F600\U0001F600");
        Assert.That(name.Length, Is.LessThanOrEqualTo(60));
        Assert.That(char.IsHighSurrogate(name[^1]), Is.False);
    }

    [TestCase("tr-TR")]
    [TestCase("ar-SA")]
    [TestCase("de-DE")]
    [TestCase("ja-JP")]
    public void TheSameTypedName_GivesTheSameStoredName_InEveryCulture(string culture)
    {
        var expected = Hostile.Select(PlayerText.NewColonyName).ToList();
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(culture);
            Assert.That(Hostile.Select(PlayerText.NewColonyName), Is.EqualTo(expected));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = old;
        }
    }

    // ---- where the client reads and stores it ----

    private static string Source(string path) => File.ReadAllText(ClientSource.File(path));

    [TestCase("UI/PresenceReader.cs", "PlayerText.Show(faction.Name)")]
    [TestCase("UI/ColonySnapshotReader.cs", "PlayerText.Show(faction.Name)")]
    [TestCase("Factions/FactionsWindow.cs", "PlayerText.Show(faction.Name)")]
    [TestCase("Factions/FactionSidebar.cs", "PlayerText.Show(playerFaction.Name)")]
    [TestCase("Exchange/StockViewWindow.cs", "PlayerText.Show(snapshot.FactionName)")]
    [TestCase("Factions/FactionsWindow.Exchange.cs", "PlayerText.Show(ExchangeFactions.NameOf(faction))")]
    [TestCase("Factions/MultifactionPatches.cs", "PlayerText.Show(playerFaction.Name)")]
    [TestCase("AsyncTime/VisitLinkPanel.cs", "PlayerText.Show(faction.Name)")]
    [TestCase("AsyncTime/SpeedFactsReader.cs", "PlayerText.Show(slowest.ParentFaction?.Name)")]
    [TestCase("Factions/HeldLockUi.cs", "PlayerText.Show(map.ParentFaction?.Name)")]
    [TestCase("Factions/FactionsWindow.Sessions.cs", "PlayerText.Show(owner.Name)")]
    [TestCase("Persistent/SessionCancel.cs", "PlayerText.Show(owner?.Name)")]
    public void EveryPlaceThatDrawsAColonyName_CleansIt(string file, string expected) =>
        Assert.That(Source(file), Does.Contain(expected));

    [Test]
    public void TheReaders_NeverHandOutTheRawName()
    {
        Assert.That(Source("UI/PresenceReader.cs"), Does.Not.Contain("=> faction.Name;"));
        Assert.That(Source("UI/ColonySnapshotReader.cs"), Does.Not.Contain("faction.loadID, faction.Name,"));
        Assert.That(Source("Factions/FactionsWindow.cs"), Does.Not.Contain("Layouter.Label(faction.Name)"));
    }

    [Test]
    public void TheCreationCommand_StoresTheCleanedName_AndTheSidebarSendsAndComparesTheCleanedName()
    {
        Assert.That(Source("Factions/FactionCreator.cs"), Does.Contain("PlayerText.NewColonyName(creationData.factionName)"));
        var sidebar = Source("Factions/FactionSidebar.cs");
        Assert.That(sidebar, Does.Contain("factionCreationDto.factionName = PlayerText.NewColonyName(factionNameTextField)"));
        Assert.That(sidebar, Does.Contain("PlayerText.Show(f.Name) == PlayerText.NewColonyName(factionNameTextField)"),
            "uniqueness compares the cleaned names");
    }

    [Test]
    public void TheCleanerInTheSyncedCommand_IsPure_NoCultureNoClockNoRandom()
    {
        var text = File.ReadAllText(ClientSource.CommonFile("Social/PlayerText.cs")) +
                   File.ReadAllText(ClientSource.CommonFile("Exchange/GiftNote.cs"));
        Assert.That(text, Does.Not.Contain("ToLower(").And.Not.Contain("ToUpper(").And.Not.Contain("CultureInfo.CurrentCulture"));
        Assert.That(text, Does.Not.Contain("DateTime").And.Not.Contain("Random").And.Not.Contain("Stopwatch"));
    }
}
