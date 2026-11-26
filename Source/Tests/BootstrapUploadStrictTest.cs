using System.IO.Compression;
using System.Text;
using Multiplayer.Common;

namespace Tests;

// The server's check of an uploaded world must read the same rules a game loads from it. The game looks each value up
// by name and takes the first child with that name (Scribe_Values.Look reads Scribe.loader.curXmlParent[label], the
// XmlNode indexer), honours an IsNull attribute, and turns a value it cannot parse into the type's default. A save that
// writes a rule twice, with an attribute, or in a form the game's writer never produces could pass a looser check with
// one value and load in a game with another. Every such save is refused.
[TestFixture]
public class BootstrapUploadStrictTest
{
    private static readonly BootstrapWorldRules Live = new(true, true, TimeControl.EveryoneControls);
    private static readonly BootstrapWorldRules LowestWins = new(true, true, TimeControl.LowestWins);

    private const string Good = "<asyncTime>True</asyncTime><multifaction>True</multifaction>";

    private static string Twice(string element) =>
        $"The upload's world save holds {element} more than once, so the server cannot tell which one a game would load.";

    private static string Missing(string element) =>
        $"The upload's world save has no {element} in its multiplayer settings. The game always writes it.";

    private static string Attribute(string element) =>
        $"The upload's world save has an attribute on {element}. The game writes none there, and an attribute can " +
        "change what a game loads.";

    private const string BoolValues = "True or False";
    private const string TimeControlValues = "EveryoneControls, LowestWins or HostOnly";

    private static string BadValue(string element, string allowed) =>
        $"The upload's world save has a value for {element} that the game does not write. The game writes {allowed}.";

    private const string NotUtf8 = "The upload's world save is not UTF-8 text.";

    private static string World(string gameChildren, string rootChildren = "") =>
        $"<savegame><meta><gameVersion>1.6.4871 rev591</gameVersion></meta><game><currentMapIndex>0</currentMapIndex>" +
        $"{gameChildren}<world><info><name>Test</name></info></world><maps /></game>{rootChildren}</savegame>";

    // The info file says async time and multifaction on, unless infoOn says otherwise.
    private static string? Check(string world, BootstrapWorldRules? server = null, (bool, bool)? infoOn = null) =>
        BootstrapUploadCheck.Refusal(
            BootstrapSaves.Zip(BootstrapSaves.Info(infoOn?.Item1 ?? true, infoOn?.Item2 ?? true), world), server ?? Live);

    private static string? CheckComp(string compChildren, BootstrapWorldRules? server = null, (bool, bool)? infoOn = null) =>
        Check(World($"<mpGameComp>{compChildren}</mpGameComp>"), server, infoOn);

    [Test]
    public void TheShapeTheGameWrites_IsTaken()
    {
        Assert.That(CheckComp(Good), Is.Null);
        Assert.That(CheckComp(Good + "<logDesyncTraces>True</logDesyncTraces><pauseOnLetter>AnyThreat</pauseOnLetter>"), Is.Null);
        Assert.That(CheckComp(Good + "<timeControl>LowestWins</timeControl><visitLink>True</visitLink>", LowestWins), Is.Null);
        Assert.That(CheckComp(Good + "<timeControl>EveryoneControls</timeControl>"), Is.Null);
    }

    // A game loads the first asyncTime. The check must not judge the last one.
    [Test]
    public void ARuleWrittenTwice_FirstDiffers_IsRefused()
    {
        Assert.That(CheckComp("<asyncTime>False</asyncTime><multifaction>True</multifaction><asyncTime>True</asyncTime>"),
            Is.EqualTo(Twice("asyncTime")));
        Assert.That(CheckComp("<asyncTime>True</asyncTime><multifaction>False</multifaction><multifaction>True</multifaction>"),
            Is.EqualTo(Twice("multifaction")));
        Assert.That(CheckComp(Good + "<timeControl>LowestWins</timeControl><timeControl>EveryoneControls</timeControl>"),
            Is.EqualTo(Twice("timeControl")));
    }

    [Test]
    public void ARuleWrittenTwice_LastDiffers_IsRefused()
    {
        Assert.That(CheckComp("<asyncTime>True</asyncTime><multifaction>True</multifaction><asyncTime>False</asyncTime>"),
            Is.EqualTo(Twice("asyncTime")));
        Assert.That(CheckComp("<asyncTime>True</asyncTime><multifaction>True</multifaction><multifaction>False</multifaction>"),
            Is.EqualTo(Twice("multifaction")));
        Assert.That(CheckComp(Good + "<timeControl>EveryoneControls</timeControl><timeControl>LowestWins</timeControl>"),
            Is.EqualTo(Twice("timeControl")));
    }

    [Test]
    public void ARuleWrittenTwice_WithEqualValues_IsRefused()
    {
        Assert.That(CheckComp(Good + "<asyncTime>True</asyncTime>"), Is.EqualTo(Twice("asyncTime")));
    }

    // Enum.Parse, which the game uses, also takes numbers and comma lists. The game's writer produces neither.
    [TestCase("1")]
    [TestCase("0")]
    [TestCase("EveryoneControls, LowestWins")]
    [TestCase("LowestWins,LowestWins")]
    [TestCase("lowestwins")]
    [TestCase(" LowestWins")]
    [TestCase("LowestWins\n")]
    [TestCase("")]
    [TestCase("Nobody")]
    public void ATimeControlThatIsNoExactName_IsRefused(string value)
    {
        Assert.That(CheckComp(Good + $"<timeControl>{value}</timeControl>", LowestWins),
            Is.EqualTo(BadValue("timeControl", TimeControlValues)));
        Assert.That(CheckComp(Good + $"<timeControl>{value}</timeControl>"),
            Is.EqualTo(BadValue("timeControl", TimeControlValues)));
    }

    // bool.Parse, which the game uses, ignores case and outer white space. The game's writer produces True and False.
    [TestCase("true")]
    [TestCase("TRUE")]
    [TestCase(" True")]
    [TestCase("True ")]
    [TestCase("1")]
    [TestCase("")]
    [TestCase("yes")]
    public void ABoolThatIsNotTrueOrFalse_IsRefused(string value)
    {
        Assert.That(CheckComp($"<asyncTime>{value}</asyncTime><multifaction>True</multifaction>"),
            Is.EqualTo(BadValue("asyncTime", BoolValues)));
        Assert.That(CheckComp($"<asyncTime>True</asyncTime><multifaction>{value}</multifaction>"),
            Is.EqualTo(BadValue("multifaction", BoolValues)));
    }

    // The game writes asyncTime and multifaction into every save (forceSave), so a save without one is not the game's.
    // It writes timeControl only when it is not the first mode, and loads a missing one as the first mode.
    [Test]
    public void AMissingRule()
    {
        Assert.That(CheckComp("<multifaction>True</multifaction>"), Is.EqualTo(Missing("asyncTime")));
        Assert.That(CheckComp("<asyncTime>True</asyncTime>"), Is.EqualTo(Missing("multifaction")));
        Assert.That(CheckComp(""), Is.EqualTo(Missing("asyncTime")));
        Assert.That(Check(World("<mpGameComp />")), Is.EqualTo(Missing("asyncTime")));
        Assert.That(CheckComp(Good, LowestWins), Is.EqualTo(
            "The world has time control \"Everyone controls\" and this server's settings say \"Lowest wins\"."));
    }

    // ScribeExtractor.ValueFromNode returns the type's default for a node with IsNull="True", whatever its text says.
    [TestCase("<asyncTime IsNull=\"True\">True</asyncTime><multifaction>True</multifaction>", "asyncTime")]
    [TestCase("<asyncTime IsNull=\"true\">True</asyncTime><multifaction>True</multifaction>", "asyncTime")]
    [TestCase("<asyncTime>True</asyncTime><multifaction IsNull=\"True\">True</multifaction>", "multifaction")]
    [TestCase("<asyncTime>True</asyncTime><multifaction>True</multifaction><timeControl IsNull=\"True\">LowestWins</timeControl>",
        "timeControl")]
    [TestCase("<asyncTime other=\"x\">True</asyncTime><multifaction>True</multifaction>", "asyncTime")]
    [TestCase("<asyncTime xmlns=\"urn:x\">True</asyncTime><multifaction>True</multifaction>", "asyncTime")]
    public void ARuleWithAnAttribute_IsRefused(string compChildren, string element)
    {
        Assert.That(CheckComp(compChildren, LowestWins), Is.EqualTo(Attribute(element)));
        Assert.That(CheckComp(compChildren), Is.EqualTo(Attribute(element)));
    }

    // ScribeExtractor.SaveableFromNode loads nothing for IsNull="True" and another class for a Class attribute. With no
    // mpGameComp loaded the mod makes a new one, which has async time off.
    [TestCase("IsNull=\"True\"")]
    [TestCase("Class=\"Multiplayer.Client.Comp.MultiplayerGameComp\"")]
    [TestCase("xmlns=\"urn:x\"")]
    public void AGameCompWithAnAttribute_IsRefused(string attribute)
    {
        Assert.That(Check(World($"<mpGameComp {attribute}>{Good}</mpGameComp>")), Is.EqualTo(Attribute("mpGameComp")));
    }

    // A game loads the first mpGameComp under game.
    [Test]
    public void TwoGameComps_AreRefused()
    {
        var good = $"<mpGameComp>{Good}</mpGameComp>";
        var other = "<mpGameComp><asyncTime>False</asyncTime><multifaction>False</multifaction></mpGameComp>";

        Assert.That(Check(World(good + other)), Is.EqualTo(Twice("mpGameComp")));
        Assert.That(Check(World(other + good)), Is.EqualTo(Twice("mpGameComp")));
        Assert.That(Check(World(good + good)), Is.EqualTo(Twice("mpGameComp")));
        // Far apart: the second one stands after the world.
        Assert.That(Check($"<savegame><game>{good}<world><x>1</x></world>{other}</game></savegame>"),
            Is.EqualTo(Twice("mpGameComp")));
    }

    // A game enters the first game element under the root.
    [Test]
    public void TwoGameElements_AreRefused()
    {
        var good = $"<game><mpGameComp>{Good}</mpGameComp></game>";
        var other = "<game><mpGameComp><asyncTime>False</asyncTime><multifaction>False</multifaction></mpGameComp></game>";

        Assert.That(Check($"<savegame>{good}{other}</savegame>"), Is.EqualTo(Twice("game")));
        Assert.That(Check($"<savegame>{other}{good}</savegame>"), Is.EqualTo(Twice("game")));
        Assert.That(Check($"<savegame><game />{good}</savegame>"), Is.EqualTo(Twice("game")));
    }

    // Only a child of savegame/game named mpGameComp and only its own children count, as in the game.
    [Test]
    public void ElementsOfTheSameNameAtAnotherDepth_AreNotRead()
    {
        var decoyComp = "<mpGameComp><asyncTime>True</asyncTime><multifaction>True</multifaction></mpGameComp>";
        var off = "<mpGameComp><asyncTime>False</asyncTime><multifaction>False</multifaction></mpGameComp>";
        const string offReason = "The world has async time off and this server's settings say on. " +
                                 "The world has multifaction off and this server's settings say on.";

        // A matching mpGameComp beside game, inside the world, and inside the real one.
        Assert.That(Check(World(off, rootChildren: decoyComp), infoOn: (false, false)), Is.EqualTo(offReason));
        Assert.That(Check($"<savegame>{decoyComp}<game>{off}</game></savegame>", infoOn: (false, false)), Is.EqualTo(offReason));
        Assert.That(Check($"<savegame><game><world>{decoyComp}</world>{off}</game></savegame>", infoOn: (false, false)),
            Is.EqualTo(offReason));
        Assert.That(CheckComp("<asyncTime>False</asyncTime><multifaction>False</multifaction>" +
                              "<playerData><asyncTime>True</asyncTime><multifaction>True</multifaction></playerData>",
                infoOn: (false, false)),
            Is.EqualTo(offReason));
        Assert.That(CheckComp("<x><asyncTime>True</asyncTime></x><asyncTime>False</asyncTime><multifaction>True</multifaction>",
                infoOn: (false, true)),
            Is.EqualTo("The world has async time off and this server's settings say on."));

        // A rule that wraps another element is not a value the game writes.
        Assert.That(CheckComp("<asyncTime><asyncTime>True</asyncTime></asyncTime><multifaction>True</multifaction>"),
            Is.EqualTo(BadValue("asyncTime", BoolValues)));
    }

    // The server reads the world save as UTF-8. Another encoding could be read differently by another parser.
    [Test]
    public void AWorldThatIsNotUtf8_IsRefused()
    {
        var world = World($"<mpGameComp>{Good}</mpGameComp>");

        foreach (var encoding in new Encoding[] { Encoding.Unicode, Encoding.BigEndianUnicode })
        {
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(world)).ToArray();
            Assert.That(CheckBytes(bytes), Is.EqualTo(NotUtf8), encoding.EncodingName);
        }

        // UTF-16 without a mark is valid UTF-8 full of NUL characters, which no XML document may hold.
        Assert.That(CheckBytes(new UnicodeEncoding(false, false).GetBytes(world)), Is.EqualTo(BootstrapUploadCheck.NotASave));

        var declared = "<?xml version=\"1.0\" encoding=\"utf-16\"?>" + world;
        Assert.That(CheckBytes(Encoding.UTF8.GetBytes(declared)), Is.EqualTo(NotUtf8));
        var latin = "<?xml version=\"1.0\" encoding=\"iso-8859-1\"?>" + world;
        Assert.That(CheckBytes(Encoding.UTF8.GetBytes(latin)), Is.EqualTo(NotUtf8));
        Assert.That(CheckBytes([.. Encoding.UTF8.GetBytes(world.Replace("Test", "Te")), 0xC3]), Is.Not.Null);
        Assert.That(CheckBytes(Encoding.UTF8.GetBytes(world.Replace("Test", "T")).Select(b => b == (byte)'T' ? (byte)0xFF : b).ToArray()),
            Is.EqualTo(NotUtf8));
    }

    // The game writes UTF-8 with a byte order mark and no XML declaration. A declared utf-8 reads the same.
    [Test]
    public void AUtf8World_WithOrWithoutMarkAndDeclaration_IsTaken()
    {
        var world = World($"<mpGameComp>{Good}</mpGameComp>");
        byte[] mark = [0xEF, 0xBB, 0xBF];

        Assert.That(CheckBytes(Encoding.UTF8.GetBytes(world)), Is.Null);
        Assert.That(CheckBytes([.. mark, .. Encoding.UTF8.GetBytes(world)]), Is.Null);
        Assert.That(CheckBytes(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + world)), Is.Null);
        Assert.That(CheckBytes([.. mark, .. Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + world)]), Is.Null);
        Assert.That(CheckBytes(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?>" + world)), Is.Null);
    }

    private static string? CheckBytes(byte[] world) =>
        BootstrapUploadCheck.Refusal(ZipOf(("info", BootstrapSaves.Info(true, true)), ("world/000_save", world)), Live);

    // The seeding reads one info file and one world save by name. A zip can hold a name twice.
    [Test]
    public void AZipThatHoldsAFileTwice_IsRefused()
    {
        var info = BootstrapSaves.Info(true, true);
        var good = Encoding.UTF8.GetBytes(World($"<mpGameComp>{Good}</mpGameComp>"));
        var other = Encoding.UTF8.GetBytes(World("<mpGameComp><asyncTime>False</asyncTime><multifaction>False</multifaction></mpGameComp>"));

        Assert.That(BootstrapUploadCheck.Refusal(ZipOf(("info", info), ("world/000_save", good), ("world/000_save", other)), Live),
            Is.EqualTo("The upload holds the file world/000_save more than once."));
        Assert.That(BootstrapUploadCheck.Refusal(ZipOf(("info", info), ("world/000_save", other), ("world/000_save", good)), Live),
            Is.EqualTo("The upload holds the file world/000_save more than once."));
        Assert.That(BootstrapUploadCheck.Refusal(
                ZipOf(("info", info), ("info", BootstrapSaves.Info(false, false)), ("world/000_save", good)), Live),
            Is.EqualTo("The upload holds the file info more than once."));
    }

    private static byte[] ZipOf(params (string Name, byte[] Data)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var (name, data) in entries)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(data, 0, data.Length);
            }
        }

        return stream.ToArray();
    }

    // The upload comes from outside, and the check runs on the server's thread. What it costs is bounded.

    // The serializer of the info file is built once. One built per call would load an assembly per upload that never
    // unloads.
    [Test]
    public void ManyChecks_LoadNoAssemblyEach()
    {
        var zip = BootstrapSaves.With(Live);
        Assert.That(BootstrapUploadCheck.Refusal(zip, Live), Is.Null);
        var before = AppDomain.CurrentDomain.GetAssemblies().Length;

        for (var i = 0; i < 20; i++)
            Assert.That(BootstrapUploadCheck.Refusal(zip, Live), Is.Null);

        Assert.That(AppDomain.CurrentDomain.GetAssemblies().Length, Is.EqualTo(before));
    }

    // The serializer returns null for a root marked nil.
    [Test]
    public void AnInfoFileWithANilRoot_IsRefused()
    {
        var info = Encoding.UTF8.GetBytes(
            "<ReplayInfo xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:nil=\"true\" />");
        var world = Encoding.UTF8.GetBytes(World($"<mpGameComp>{Good}</mpGameComp>"));

        Assert.That(BootstrapUploadCheck.Refusal(ZipOf(("info", info), ("world/000_save", world)), Live),
            Is.EqualTo(BootstrapUploadCheck.NotASave));
    }

    // A save of the game nests 15 elements deep at most (318 world and map saves of the rig's seeds). A parser keeps
    // state for every open element, so a small zip of very deep nesting would cost the server gigabytes.
    [TestCase(129, true)]
    [TestCase(2000, true)]
    [TestCase(100, false)]
    public void AWorldNestedDeeperThanAnySave_IsRefused(int depth, bool refused)
    {
        // depth counts the root and game: the deepest filler element stands at this depth.
        var filler = string.Concat(Enumerable.Repeat("<a>", depth - 2)) + string.Concat(Enumerable.Repeat("</a>", depth - 2));
        var world = World($"<mpGameComp>{Good}</mpGameComp>").Replace("<maps />", filler);

        Assert.That(Check(world), Is.EqualTo(refused
            ? "The upload's world save is nested deeper than a save the game writes."
            : null));
    }

    // The check refuses every node 128 or more levels below the root. Elements nest 128 deep at most, the root
    // counted, and the innermost element of 128 holds nothing.
    [TestCase(127, "x", false)]
    [TestCase(128, "", false)]
    [TestCase(128, "x", true)]
    [TestCase(128, "<!--x-->", true)]
    [TestCase(129, "", true)]
    public void TheDepthBound_CountsEveryNode(int depth, string innermost, bool refused)
    {
        var filler = string.Concat(Enumerable.Repeat("<a>", depth - 2)) + innermost +
                     string.Concat(Enumerable.Repeat("</a>", depth - 2));
        var world = World($"<mpGameComp>{Good}</mpGameComp>").Replace("<maps />", filler);

        Assert.That(Check(world), Is.EqualTo(refused
            ? "The upload's world save is nested deeper than a save the game writes."
            : null));
    }

    // The text is read in pieces, so a long one costs the server no more than a short one.
    [Test]
    public void ARuleWithVeryLongText_IsRefused()
    {
        Assert.That(CheckComp($"<asyncTime>{new string('T', 200_000)}</asyncTime><multifaction>True</multifaction>"),
            Is.EqualTo(BadValue("asyncTime", BoolValues)));
        Assert.That(CheckComp(Good + $"<timeControl>LowestWins{new string(' ', 200_000)}</timeControl>", LowestWins),
            Is.EqualTo(BadValue("timeControl", TimeControlValues)));

        var zip = BootstrapSaves.Zip(BootstrapSaves.Info(true, true),
            World($"<mpGameComp><asyncTime>{new string('T', 8 << 20)}</asyncTime><multifaction>True</multifaction></mpGameComp>"));
        var (refusal, allocated) = Measured(zip);
        Assert.That(refusal, Is.EqualTo(BadValue("asyncTime", BoolValues)));
        Assert.That(allocated, Is.LessThan(4 << 20), "bytes the check allocated for 8 MiB of rule text");
    }

    // A new colony's world save is one or two megabytes. The whole save is read in pieces: a world save at the limit
    // costs the server a few megabytes, and one past it is refused.
    [Test]
    public void TheLimitOfTheWorldSave_Is64MiB()
    {
        Assert.That(BootstrapUploadCheck.DefaultMaxWorldBytes, Is.EqualTo(64 << 20));

        var (zip, worldBytes) = StreamedWorld("<maps>", _ => "<li><a>1234567890</a><b>text text text</b></li>", "</maps>",
            BootstrapUploadCheck.DefaultMaxWorldBytes - 4096);
        Assert.That(worldBytes, Is.InRange(BootstrapUploadCheck.DefaultMaxWorldBytes - 4096, BootstrapUploadCheck.DefaultMaxWorldBytes));

        var (refusal, allocated) = Measured(zip);
        Assert.That(refusal, Is.Null);
        Assert.That(allocated, Is.LessThan(8 << 20), "bytes the check allocated for a world save at the limit");
        Assert.That(BootstrapUploadCheck.Refusal(zip, Live, maxWorldBytes: (int)worldBytes - 1),
            Is.EqualTo("The upload's world save is too large for the server to check."));
    }

    // The parser keeps every element and attribute name it has met, and all attributes of the element it stands on. A
    // save of the game has 862 different names at most, none longer than 45 characters, and one attribute on an element
    // at most (318 world and map saves of the rig's seeds). Before these bounds a zip of 318 KiB cost the server 1.9 GB.
    private const string TooManyNames = "The upload's world save holds more different names than a save the game writes.";
    private const string NameTooLong = "The upload's world save holds a name longer than any name the game writes.";
    private const string TooManyAttributes =
        "The upload's world save has an element with more attributes than a save the game writes.";

    private static string WorldWith(string mapsChildren) =>
        World($"<mpGameComp>{Good}</mpGameComp>").Replace("<maps />", $"<maps>{mapsChildren}</maps>");

    private static string Repeat(int count, Func<int, string> piece) => string.Concat(Enumerable.Range(0, count).Select(piece));

    [Test]
    public void AWorldWithMoreDifferentNamesThanAnySave_IsRefused()
    {
        Assert.That(Check(WorldWith(Repeat(5_000, i => $"<n{i} />"))), Is.Null);
        Assert.That(Check(WorldWith(Repeat(60_000, i => $"<n{i} />"))), Is.EqualTo(TooManyNames));
        Assert.That(Check(WorldWith(Repeat(60_000, i => $"<li a{i}=\"\" />"))), Is.EqualTo(TooManyNames));
    }

    [Test]
    public void ANameLongerThanAnySave_IsRefused()
    {
        Assert.That(Check(WorldWith($"<{new string('n', 256)} {new string('a', 256)}=\"\" />")), Is.Null);
        Assert.That(Check(WorldWith($"<{new string('n', 257)} />")), Is.EqualTo(NameTooLong));
        Assert.That(Check(WorldWith($"<li {new string('a', 257)}=\"\" />")), Is.EqualTo(NameTooLong));
    }

    [Test]
    public void AnElementWithMoreAttributesThanAnySave_IsRefused()
    {
        Assert.That(Check(WorldWith($"<li {Repeat(16, i => $"a{i}=\"\" ")}/>")), Is.Null);
        Assert.That(Check(WorldWith($"<li {Repeat(1_000, i => $"a{i}=\"\" ")}/>")), Is.EqualTo(TooManyAttributes));
        // One name a thousand times is no well-formed XML, and the parser finds that out only at the end of the tag.
        Assert.That(Check(WorldWith($"<li {Repeat(1_000, _ => "a=\"\" ")}/>")), Is.EqualTo(TooManyAttributes));
        Assert.That(Check(WorldWith($"<li {Repeat(1_000, i => $"p{i % 10}:x{i / 10}=\"\" ")}/>")), Is.EqualTo(TooManyAttributes));
    }

    [Test]
    public void AnInfoFileWithMoreDifferentNamesThanAnySave_IsRefused()
    {
        var info = Encoding.UTF8.GetString(BootstrapSaves.Info(true, true));
        var many = info.Replace("</ReplayInfo>", Repeat(60_000, i => $"<n{i} />") + "</ReplayInfo>");
        var world = Encoding.UTF8.GetBytes(World($"<mpGameComp>{Good}</mpGameComp>"));

        Assert.That(BootstrapUploadCheck.Refusal(ZipOf(("info", Encoding.UTF8.GetBytes(info)), ("world/000_save", world)), Live), Is.Null);
        Assert.That(BootstrapUploadCheck.Refusal(ZipOf(("info", Encoding.UTF8.GetBytes(many)), ("world/000_save", world)), Live),
            Is.EqualTo("The upload's info file holds more different names than a save the game writes."));
    }

    // Each shape fills 8 MiB of world save. Before the bounds the check allocated 90 to 240 MB for them, and the same
    // shapes at the 64 MiB limit cost 0.7 to 1.9 GB.
    [TestCase("different element names")]
    [TestCase("different attribute names")]
    [TestCase("one attribute name, repeated")]
    [TestCase("prefixed attribute names")]
    public void ManyNamesInALargeWorld_CostTheServerLittle(string shape)
    {
        var (head, piece, tail, expected) = shape switch
        {
            "different element names" => ("<maps>", (Func<long, string>)(i => $"<n{i} />"), "</maps>", TooManyNames),
            "different attribute names" => ("<maps>", i => $"<li a{i}=\"\" />", "</maps>", TooManyNames),
            "one attribute name, repeated" => ("<maps", _ => " a=\"\"", " />", TooManyAttributes),
            _ => ("<maps", i => $" p{i % 2000}:x{i / 2000}=\"\"", " />", TooManyAttributes)
        };
        var (zip, _) = StreamedWorld(head, piece, tail, 8 << 20);

        var (refusal, allocated) = Measured(zip);
        Assert.Multiple(() =>
        {
            Assert.That(refusal, Is.EqualTo(expected));
            Assert.That(allocated, Is.LessThan(32 << 20), "bytes the check allocated");
        });
    }

    // An OutOfMemoryException from the parser is a refusal too. The server keeps running in bootstrap.
    [Test]
    public void AnOutOfMemoryWhileReading_IsARefusal()
    {
        var refusal = BootstrapUploadCheck.Refusal(BootstrapSaves.With(Live), Live, BootstrapUploadCheck.DefaultMaxWorldBytes,
            _ => throw new OutOfMemoryException(), out var failure);

        Assert.That(refusal, Is.EqualTo("The server ran out of memory while it checked the upload."));
        Assert.That(failure, Is.EqualTo(typeof(OutOfMemoryException)));
    }

    // The server's log names the type of the exception behind "not a save". A refusal the check states itself has none.
    [Test]
    public void AFailureToRead_NamesTheExceptionType()
    {
        Assert.That(BootstrapUploadCheck.Refusal([9, 9, 9], Live, out var failure), Is.EqualTo(BootstrapUploadCheck.NotASave));
        Assert.That(failure, Is.EqualTo(typeof(InvalidDataException)));

        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.With(false, false), Live, out failure), Is.Not.Null);
        Assert.That(failure, Is.Null);
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.With(Live), Live, out failure), Is.Null);
        Assert.That(failure, Is.Null);
    }

    // The refusal and the bytes the check allocated on this thread. A check of a small save first builds what is built
    // once per process.
    private static (string? refusal, long allocated) Measured(byte[] zip)
    {
        Assert.That(BootstrapUploadCheck.Refusal(BootstrapSaves.With(Live), Live), Is.Null);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var refusal = BootstrapUploadCheck.Refusal(zip, Live);
        return (refusal, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // A zip whose world save has the good rules, then head, pieces until the save is about size bytes, and tail. It is
    // written in pieces, so the test holds the compressed zip only.
    private static (byte[] zip, long worldBytes) StreamedWorld(string head, Func<long, string> piece, string tail, long size)
    {
        var start = Encoding.UTF8.GetBytes($"<savegame><game><mpGameComp>{Good}</mpGameComp>{head}");
        var end = Encoding.UTF8.GetBytes($"{tail}</game></savegame>");
        long written = 0;

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            var info = BootstrapSaves.Info(true, true);
            using (var entry = zip.CreateEntry("info").Open())
                entry.Write(info, 0, info.Length);

            using var world = zip.CreateEntry("world/000_save").Open();
            void Write(byte[] bytes)
            {
                world.Write(bytes, 0, bytes.Length);
                written += bytes.Length;
            }

            // The pieces are ASCII: a character is a byte.
            Write(start);
            var chunk = new StringBuilder();
            for (long i = 0; written + chunk.Length + end.Length < size; i++)
            {
                chunk.Append(piece(i));
                if (chunk.Length < 1 << 16) continue;
                Write(Encoding.UTF8.GetBytes(chunk.ToString()));
                chunk.Clear();
            }

            Write(Encoding.UTF8.GetBytes(chunk.ToString()));
            Write(end);
        }

        return (stream.ToArray(), written);
    }

    // The whole world save is read, so that a second game or mpGameComp far down is seen. The read is bounded.
    [Test]
    public void AWorldLargerThanTheLimit_IsRefused()
    {
        var world = World($"<mpGameComp>{Good}</mpGameComp>").Replace("<maps />", $"<maps /><filler>{new string('x', 8000)}</filler>");
        var zip = BootstrapSaves.Zip(BootstrapSaves.Info(true, true), world);

        Assert.That(BootstrapUploadCheck.Refusal(zip, Live), Is.Null);
        Assert.That(BootstrapUploadCheck.Refusal(zip, Live, maxWorldBytes: 4096),
            Is.EqualTo("The upload's world save is too large for the server to check."));
    }
}
