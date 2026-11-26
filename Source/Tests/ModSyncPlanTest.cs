using Multiplayer.Common;

namespace Tests;

// Item 3: the copy plan of Sync with server: which folders, in which order, never Ludeon or the fork.
[TestFixture]
public class ModSyncPlanTest
{
    private static Dictionary<string, int> Files(int hash) => new() { ["Assemblies/A.dll"] = hash };

    private static ModCopy Steam(string folder, int hash) => new(CopyKind.Steam, folder, Files(hash));
    private static ModCopy Local(string folder, int hash) => new(CopyKind.Local, folder, Files(hash));

    private static ModSyncEntry Entry(string id, int serverHash, params ModCopy[] copies) => new(id, Files(serverHash), copies);

    [Test]
    public void ASteamCopyThatMatchesAndNoLocalCopy_IsCopiedToTheSameFolderName()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 1, Steam("2009463077", 1))]);
        Assert.That(plan.Copies, Is.EqualTo(new[] { new ModCopyAction("brrainz.harmony", "2009463077", "2009463077", false) }));
        Assert.That(plan.AskOwner, Is.Empty);
        Assert.That(plan.NothingToCopy, Is.False);
    }

    [Test]
    public void AMatchingLocalCopy_IsLeftAlone()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 1, Steam("2009463077", 1), Local("2009463077", 1))]);
        Assert.That(plan.Copies, Is.Empty);
        Assert.That(plan.AlreadyLocal, Is.EqualTo(new[] { "brrainz.harmony" }));
        Assert.That(plan.NothingToCopy, Is.True);
    }

    [Test]
    public void AStaleFrozenCopy_IsReplacedByTheMatchingSteamCopy()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 2, Steam("2009463077", 2), Synced("2009463077", 1))]);
        Assert.That(plan.Copies, Is.EqualTo(new[] { new ModCopyAction("brrainz.harmony", "2009463077", "2009463077", true) }));
    }

    private static ModCopy Synced(string folder, int hash) => new(CopyKind.Local, folder, Files(hash), MadeBySync: true);

    // Final sweep L-7: a player's own folder with the Steam folder's name (hand-made, or converted to local by a mod
    // manager) has no sync marker. It is reported and kept, never replaced.
    [Test]
    public void AnOwnFolderWithTheSteamFoldersName_IsAConflict_AndIsNotReplaced()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 2, Steam("2009463077", 2), Local("2009463077", 1))]);
        Assert.That(plan.Copies, Is.Empty);
        Assert.That(plan.LocalConflicts, Is.EqualTo(new[] { "brrainz.harmony" }));
        Assert.That(plan.Describe(id => id).Single(), Is.EqualTo(
            "brrainz.harmony: your copy in the folder 2009463077 has another version and no MpSyncCopy.txt. If an " +
            "earlier Sync made it, delete the folder, then sync again. If you changed it, move it out of the Mods folder first"));
        Assert.That(plan.CanSync, Is.False);
    }

    // Review: a frozen copy made before the marker existed gets the line that says how to clear it. Other local
    // copies keep the usual conflict line.
    [Test]
    public void TheUnmarkedLine_IsOnlyForASingleCopyWithTheSteamFoldersName()
    {
        var plan = ModSyncPlan.Build(
        [
            Entry("a.mod", 2, Steam("10", 2), Local("10", 1)),
            Entry("b.mod", 2, Steam("20", 2), Local("20", 1), Local("b-own", 1)),
            Entry("c.mod", 2, Steam("30", 2), Local("c-own", 1)),
        ]);
        Assert.That(plan.UnmarkedSteamName, Is.EqualTo(new[] { "a.mod" }));
        var lines = plan.Describe(id => id);
        Assert.That(lines[0], Does.StartWith("a.mod: your copy in the folder 10 has another version and no MpSyncCopy.txt."));
        Assert.That(lines[1], Is.EqualTo("b.mod: your own copy in the folder 20, b-own has another version; remove it, then sync again"));
        Assert.That(lines[2], Is.EqualTo("c.mod: your own copy in the folder c-own has another version; remove it, then sync again"));
    }

    [Test]
    public void TheClient_MarksOnlyALocalCopyWithTheSyncMarker_AsMadeBySync()
    {
        var read = AnomalyStubCode.Squash(ClientSource.Method("Windows/ModSyncWindow.cs", "ModSyncClient", "ReadCopy").ToString());
        Assert.That(read, Does.Contain("!steam&&ModFolderSwap.IsMadeBySync(meta.RootDir.FullName)"));
    }

    [Test]
    public void ALocalCopyUnderAnotherFolderName_IsNotOverwritten_AndIsReported()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 2, Steam("2009463077", 2), Local("Harmony-own", 1))]);
        Assert.That(plan.Copies, Is.Empty);
        Assert.That(plan.LocalConflicts, Is.EqualTo(new[] { "brrainz.harmony" }));
    }

    [Test]
    public void AMatchingLocalCopyUnderAnotherName_NeedsNoCopyAndNoReport()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 1, Steam("2009463077", 2), Local("Harmony-own", 1))]);
        Assert.That(plan.Copies, Is.Empty);
        Assert.That(plan.AlreadyLocal, Is.EqualTo(new[] { "brrainz.harmony" }));
        Assert.That(plan.LocalConflicts, Is.Empty);
    }

    [Test]
    public void SteamNoLongerHasTheVersion_AsksTheOwner_AndChangesNothing()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 1, Steam("2009463077", 2))]);
        Assert.That(plan.Copies, Is.Empty);
        Assert.That(plan.AskOwner, Is.EqualTo(new[] { "brrainz.harmony" }));
    }

    [Test]
    public void ASteamCopyThatDiffersWithAMatchingLocalCopy_IsFine()
    {
        var plan = ModSyncPlan.Build([Entry("brrainz.harmony", 1, Steam("2009463077", 2), Local("2009463077", 1))]);
        Assert.That(plan.AskOwner, Is.Empty);
        Assert.That(plan.AlreadyLocal, Is.EqualTo(new[] { "brrainz.harmony" }));
    }

    [Test]
    public void AModWithNoCopy_IsMissing_ForSubscribe()
    {
        var plan = ModSyncPlan.Build([Entry("fluffy.colonymanager", 1)]);
        Assert.That(plan.Missing, Is.EqualTo(new[] { "fluffy.colonymanager" }));
        Assert.That(plan.Copies, Is.Empty);
    }

    [TestCase("ludeon.rimworld")]
    [TestCase("Ludeon.RimWorld.Royalty")]
    [TestCase("ludeon.rimworld.odyssey")]
    [TestCase("rwmt.multiplayer")]
    [TestCase("RWMT.Multiplayer")]
    [TestCase("lordrevan.multiplayer")]
    [TestCase("LordRevan.Multiplayer")]
    public void LudeonAndTheFork_AreNeverCopied(string id)
    {
        Assert.That(ModSyncPlan.NeverCopied(id), Is.True);
        var plan = ModSyncPlan.Build([Entry(id, 1, Steam("1234", 1))]);
        Assert.That(plan.Copies, Is.Empty);
        Assert.That(plan.AlreadyLocal, Is.Empty);
        Assert.That(plan.AskOwner, Is.Empty);
        Assert.That(plan.Missing, Is.Empty);
        Assert.That(plan.NotSyncable, Is.Empty);
    }

    [TestCase("ludeon.rimworld", 2, true)]
    [TestCase("lordrevan.multiplayer", 2, true)]
    [TestCase("lordrevan.multiplayer", 1, false)]
    public void LudeonAndTheFork_ThatDoNotMatch_AreReportedAsNotSyncable(string id, int serverHash, bool reported)
    {
        var plan = ModSyncPlan.Build([Entry(id, serverHash, new ModCopy(CopyKind.Local, "x", Files(1)))]);
        Assert.That(plan.NotSyncable, reported ? Is.EqualTo(new[] { id }) : Is.Empty);
        Assert.That(plan.Copies, Is.Empty);
    }

    [Test]
    public void TheUpstreamMod_GetsTheForksText() =>
        Assert.That(ModSyncPlan.NotSyncableText("rwmt.Multiplayer"), Is.EqualTo(ModSyncPlan.ForkNotSyncableText));

    [Test]
    public void AMissingFork_IsNotSyncable()
    {
        var plan = ModSyncPlan.Build([Entry("lordrevan.multiplayer", 1)]);
        Assert.That(plan.NotSyncable, Is.EqualTo(new[] { "lordrevan.multiplayer" }));
        Assert.That(plan.Missing, Is.Empty);
    }

    [Test]
    public void AnotherAuthorsMod_IsNotProtected() =>
        Assert.That(ModSyncPlan.NeverCopied("brrainz.harmony"), Is.False);

    [Test]
    public void CopiesComeInTheServersListOrder_AndMixedStatesLandInTheirOwnLists()
    {
        var plan = ModSyncPlan.Build(
        [
            Entry("ludeon.rimworld", 1, Steam("core", 1)),
            Entry("zeta.mod", 1, Steam("300", 1)),
            Entry("alpha.mod", 1, Steam("100", 1)),
            Entry("mid.mod", 1, Steam("200", 1), Local("200", 1)),
            Entry("old.mod", 1, Steam("400", 2)),
            Entry("gone.mod", 1),
            Entry("lordrevan.multiplayer", 1, Steam("500", 1)),
        ]);
        Assert.That(plan.Copies.Select(c => c.PackageId), Is.EqualTo(new[] { "zeta.mod", "alpha.mod" }));
        Assert.That(plan.AlreadyLocal, Is.EqualTo(new[] { "mid.mod" }));
        Assert.That(plan.AskOwner, Is.EqualTo(new[] { "old.mod" }));
        Assert.That(plan.Missing, Is.EqualTo(new[] { "gone.mod" }));
    }

    [Test]
    public void TwoMatchingSteamCopies_CopyOnlyTheFirst()
    {
        var plan = ModSyncPlan.Build([Entry("a.mod", 1, Steam("100", 1), Steam("101", 1))]);
        Assert.That(plan.Copies, Has.Count.EqualTo(1));
        Assert.That(plan.Copies[0].SourceFolder, Is.EqualTo("100"));
    }

    private static string Name(string id) => id.ToUpperInvariant();

    [Test]
    public void CanSync_IsFalseWhileAnythingIsLeftThatACopyCannotSettle()
    {
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 1, Steam("1", 1))]).CanSync, Is.True);
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 1, Steam("1", 1), Local("1", 1))]).CanSync, Is.True);
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 2, Steam("1", 2), Synced("1", 1))]).CanSync, Is.True);
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 1, Steam("1", 2))]).CanSync, Is.False);
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 1)]).CanSync, Is.False);
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 2, Steam("1", 2), Local("other", 1))]).CanSync, Is.False);
        Assert.That(ModSyncPlan.Build([Entry("lordrevan.multiplayer", 2, Local("x", 1))]).CanSync, Is.False);
    }

    [Test]
    public void Describe_NamesEachModAndWhatToDo()
    {
        var plan = ModSyncPlan.Build(
        [
            Entry("new.mod", 1, Steam("1", 1)),
            Entry("old.mod", 1, Steam("2", 2)),
            Entry("gone.mod", 1),
            Entry("own.mod", 2, Steam("3", 2), Local("mine", 1)),
            Entry("ludeon.rimworld", 2, new ModCopy(CopyKind.Local, "core", Files(1))),
        ]);
        Assert.That(plan.Describe(Name), Is.EqualTo(new[]
        {
            "NEW.MOD: copy from your Steam copy",
            "OLD.MOD: Ask the owner: Steam no longer has the version the server uses.",
            "GONE.MOD: Missing: press Get the server's mods or Subscribe to missing on the Mod list tab",
            "OWN.MOD: your own copy in the folder mine has another version; remove it, then sync again",
            "LUDEON.RIMWORLD: " + ModSyncPlan.LudeonNotSyncableText,
        }));
    }

    [Test]
    public void Describe_IsEmptyWhenEverythingIsAlreadyLocal() =>
        Assert.That(ModSyncPlan.Build([Entry("a.mod", 1, Local("1", 1))]).Describe(Name), Is.Empty);

    [Test]
    public void ShouldOfferFreeze_WhenAWorkshopCopyOfAnotherAuthorsModIsActive()
    {
        Assert.That(ModSyncPlan.ShouldOfferFreeze(true, [("ludeon.rimworld", false), ("brrainz.harmony", true)]), Is.True);
    }

    [Test]
    public void ShouldOfferFreeze_NotWhenEveryOtherModIsLocalAlready_OrOnlyLudeonAndTheForkComeFromSteam()
    {
        Assert.That(ModSyncPlan.ShouldOfferFreeze(true, [("brrainz.harmony", false)]), Is.False);
        Assert.That(ModSyncPlan.ShouldOfferFreeze(true, [("ludeon.rimworld.royalty", true), ("lordrevan.multiplayer", true)]), Is.False);
        Assert.That(ModSyncPlan.ShouldOfferFreeze(true, []), Is.False);
    }

    [Test]
    public void ShouldOfferFreeze_NotOffTheStandaloneServerOfThisBuild() =>
        Assert.That(ModSyncPlan.ShouldOfferFreeze(false, [("brrainz.harmony", true)]), Is.False);

    [Test]
    public void TheFreezeOffer_IsSkippedInBootstrap_AndAfterItWasShown()
    {
        Assert.That(ModSyncPlan.ShouldOfferFreeze(true, [("brrainz.harmony", true)], inBootstrap: true), Is.False);
        Assert.That(ModSyncPlan.ShouldOfferFreeze(true, [("brrainz.harmony", true)], alreadyShown: true), Is.False);
    }

    [Test]
    public void Describe_NamesTheConflictFolder_TheMissingModWithoutAWorkshopId_AndTheKindOfNotSyncable()
    {
        var plan = ModSyncPlan.Build(
        [
            new ModSyncEntry("own.mod", Files(2), [Steam("3", 2), Local("mine", 1)]),
            new ModSyncEntry("gone.mod", Files(1), [], false),
            new ModSyncEntry("ludeon.rimworld.ideology", Files(1), []),
            new ModSyncEntry("lordrevan.multiplayer", Files(1), []),
        ]);
        var lines = plan.Describe(id => id);
        Assert.That(lines, Does.Contain(
            "own.mod: your own copy in the folder mine has another version; remove it, then sync again"));
        Assert.That(lines, Does.Contain("gone.mod: Missing: this mod is not on the Workshop; ask the owner for it"));
        Assert.That(lines, Does.Contain("lordrevan.multiplayer: " + ModSyncPlan.ForkNotSyncableText));
        Assert.That(lines.Single(l => l.StartsWith("ludeon.")),
            Does.Contain("expansions").And.Not.Contain(ModSyncPlan.ForkNotSyncableText));
    }

    // Final sweep L-6: a list that names Core thousands of times read and hashed every installed copy once per line.
    [Test]
    public void Entries_ReadEachPackageIdOnce_HoweverOftenTheListNamesIt()
    {
        var listed = Enumerable.Repeat(("ludeon.rimworld", false), 5000)
            .Append(("brrainz.harmony", true))
            .Append(("Ludeon.RimWorld", true))
            .Append(("BRRAINZ.harmony", false))
            .ToList();
        var files = new List<string>();
        var copies = new List<string>();

        var entries = ModSyncPlan.Entries(listed,
            id => { files.Add(id); return Files(1); },
            id => { copies.Add(id); return [Steam("1", 1)]; });

        Assert.That(entries.Select(e => e.PackageId), Is.EqualTo(new[] { "ludeon.rimworld", "brrainz.harmony" }));
        Assert.That(entries.Select(e => e.HasWorkshopId), Is.EqualTo(new[] { false, true }), "the first line decides");
        Assert.That(files, Is.EqualTo(new[] { "ludeon.rimworld", "brrainz.harmony" }));
        Assert.That(copies, Is.EqualTo(new[] { "ludeon.rimworld", "brrainz.harmony" }));
    }

    [Test]
    public void TheClient_BuildsItsEntriesThroughEntries_AndHashesEachCopyOnce()
    {
        var build = AnomalyStubCode.Squash(
            ClientSource.Method("Windows/ModSyncWindow.cs", "ModSyncClient", "BuildEntries").ToString());
        Assert.That(build, Does.Contain("ModSyncPlan.Entries("));
        Assert.That(build, Does.Contain("read.TryGetValue(m,outvarcopy)?copy:read[m]=ReadCopy(m)"));
        Assert.That(build, Does.Not.Contain("foreach(varmodinremote.remoteMods)"));
    }

    [Test]
    public void CanStart_NeedsCanSync_TheSameVersion_AndSomethingToDo()
    {
        var empty = ModSyncPlan.Build([]);
        Assert.That(ModSyncPlan.CanStart(empty, false, 0), Is.False);
        Assert.That(ModSyncPlan.CanStart(empty, false, 3), Is.True);
        Assert.That(ModSyncPlan.CanStart(empty, true, 3), Is.False);
        var missing = new ModSyncPlan([], [], [], ["example.alpha"], [], []);
        Assert.That(ModSyncPlan.CanStart(missing, false, 3), Is.False);
        var copying = ModSyncPlan.Build([Entry("brrainz.harmony", 1, Steam("2009463077", 1))]);
        Assert.That(ModSyncPlan.CanStart(copying, false, 0), Is.True);
    }

    [Test]
    public void VersionDiffersText_NamesBothVersions()
    {
        var text = ModSyncPlan.VersionDiffersText("1.6.4633", "1.6.4600");
        Assert.That(text, Does.Contain("1.6.4633").And.Contain("1.6.4600").And.Contain("re-pin"));
    }
}
