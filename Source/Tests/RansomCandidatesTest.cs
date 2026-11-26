using System.Collections;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// RANSOM-1. IncidentWorker_RansomDemand.RandomKidnappedColonist leaves out the kidnapped pawns whose
// ChoiceLetter_RansomDemand is in Find.LetterStack.LettersListForReading (decompile
// RimWorld/IncidentWorker_RansomDemand.cs:64, one site). The fork drops other factions' letters from each PC's stack,
// and vanilla drops a timed-out letter in the frame update, so the candidates differed by PC. In a multifaction game
// the transpiler reads the open ransom letters of every colony's saved archive instead (W5 keeps an unanswered one there
// on every PC), and leaves out a timed-out letter so its pawn can be demanded again. Run against stand-ins; the
// transpiler is pinned by its source.
[TestFixture]
public class RansomCandidatesTest
{
    private const string Source = "Factions/RansomCandidates.cs";
    private const string PatchClass = "RansomCandidates";

    // The LetterAnswers stand-in mirrors LetterAnswers.HeldOpen (Client/Factions/LetterAnswers.cs) for this type:
    // multifaction, a held type, and not in the saved answered set.
    // TimeoutPassed mirrors vanilla's (decompile Verse/LetterWithTimeout.cs:11-20): the running context's TicksGame
    // against disappearAtTick. A map's AsyncTimeComp holds that map's own clock.
    private const string Stubs = """
        public class TickManager { public int TicksGame = 500; }
        public static class Find { public static TickManager TickManager = new TickManager(); }
        public class AsyncTimeComp { public int mapTicks; }
        public class Map { public AsyncTimeComp comp; }
        public static class StubExtensions
        {
            public static AsyncTimeComp AsyncTime(this Map map) => map == null ? null : map.comp;
        }
        public interface IArchivable { }
        public class Letter : IArchivable { public int ID; }
        public class LetterWithTimeout : Letter
        {
            public int disappearAtTick = -1;
            public bool TimeoutActive => disappearAtTick >= 0;
            public bool TimeoutPassed => TimeoutActive && Find.TickManager.TicksGame >= disappearAtTick;
        }
        public class ChoiceLetter : LetterWithTimeout { }
        public class ChoiceLetter_RansomDemand : ChoiceLetter { public Map map; }
        public class StandardLetter : ChoiceLetter { }
        public class LetterStack { public List<Letter> LettersListForReading = new List<Letter>(); }
        public class Archive { public List<IArchivable> ArchivablesListForReading = new List<IArchivable>(); }
        public class History { public Archive archive = new Archive(); }
        public class FactionWorldData { public History history = new History(); }
        public class MultiplayerWorldComp
        {
            public SortedDictionary<int, FactionWorldData> factionData = new SortedDictionary<int, FactionWorldData>();
        }
        public class MultiplayerGame { public MultiplayerWorldComp worldComp = new MultiplayerWorldComp(); }
        public static class Multiplayer { public static MultiplayerGame game = new MultiplayerGame(); }
        public static class LetterAnswers
        {
            public static bool Applies = true;
            public static HashSet<int> answered = new HashSet<int>();
            public static bool HeldOpen(Letter l) => Applies && l is ChoiceLetter_RansomDemand && !answered.Contains(l.ID);
        }
        """;

    private static ImplCompile.Compiled Code() => ImplCompile.Compile(Stubs,
        ClientSource.Method(Source, PatchClass, "OpenRansomLetters"),
        ClientSource.Method(Source, PatchClass, "IsOpen"));

    private static object Letter(ImplCompile.Compiled code, string type, int id, bool timedOut = false)
    {
        var letter = Activator.CreateInstance(code.Stub(type))!;
        code.Stub("Letter").GetField("ID")!.SetValue(letter, id);
        // The running context's clock is 500: a timeout at 0 has passed, one at 1000 has not
        code.Stub("LetterWithTimeout").GetField("disappearAtTick")!.SetValue(letter, timedOut ? 0 : 1000);
        return letter;
    }

    // A ransom letter of the map whose clock reads mapTicks, timing out at disappearAtTick.
    private static object LetterOnMap(ImplCompile.Compiled code, int id, int mapTicks, int disappearAtTick)
    {
        var letter = Letter(code, "ChoiceLetter_RansomDemand", id);
        code.Stub("LetterWithTimeout").GetField("disappearAtTick")!.SetValue(letter, disappearAtTick);
        var comp = Activator.CreateInstance(code.Stub("AsyncTimeComp"))!;
        code.Stub("AsyncTimeComp").GetField("mapTicks")!.SetValue(comp, mapTicks);
        var map = Activator.CreateInstance(code.Stub("Map"))!;
        code.Stub("Map").GetField("comp")!.SetValue(map, comp);
        code.Stub("ChoiceLetter_RansomDemand").GetField("map")!.SetValue(letter, map);
        return letter;
    }

    private static void SetContextTicks(ImplCompile.Compiled code, int ticks)
    {
        var manager = code.Field<object>("Find", "TickManager");
        code.Stub("TickManager").GetField("TicksGame")!.SetValue(manager, ticks);
    }

    [Test]
    public void ATimeout_IsReadOnTheLettersOwnMapClock()
    {
        // With async time a colony's maps keep their own clocks. The letter's timeout started on its map's clock, and
        // the incident may run in the tick of another map of the colony, whose clock can be far ahead or behind.
        var code = Code();
        SetContextTicks(code, 500);
        var expiredOnItsMap = LetterOnMap(code, 20, mapTicks: 70000, disappearAtTick: 60000);
        var openOnItsMap = LetterOnMap(code, 21, mapTicks: 100, disappearAtTick: 300);
        Archive(code, 3, expiredOnItsMap, openOnItsMap);

        Assert.That(Open(code, Stack(code)), Is.EqualTo(new[] { openOnItsMap }));

        SetContextTicks(code, 70000);
        Assert.That(Open(code, Stack(code)), Is.EqualTo(new[] { openOnItsMap }), "the running clock is not read");
    }

    [Test]
    public void ALetterWhoseMapHasNoClock_ReadsTheRunningClock()
    {
        var code = Code();
        var letter = LetterOnMap(code, 20, mapTicks: 0, disappearAtTick: 1000);
        code.Stub("ChoiceLetter_RansomDemand").GetField("map")!.SetValue(letter, null);
        Archive(code, 3, letter);

        SetContextTicks(code, 999);
        Assert.That(Open(code, Stack(code)), Is.EqualTo(new[] { letter }));
        SetContextTicks(code, 1000);
        Assert.That(Open(code, Stack(code)), Is.Empty);
    }

    // Puts the letters into the archive of the colony with the faction id, making its data on first use.
    private static void Archive(ImplCompile.Compiled code, int factionId, params object[] letters)
    {
        var game = code.Field<object>("Multiplayer", "game");
        var worldComp = code.Stub("MultiplayerGame").GetField("worldComp")!.GetValue(game)!;
        var factionData = (IDictionary)code.Stub("MultiplayerWorldComp").GetField("factionData")!.GetValue(worldComp)!;
        if (!factionData.Contains(factionId))
            factionData[factionId] = Activator.CreateInstance(code.Stub("FactionWorldData"));
        var history = code.Stub("FactionWorldData").GetField("history")!.GetValue(factionData[factionId])!;
        var archive = code.Stub("History").GetField("archive")!.GetValue(history)!;
        var list = (IList)code.Stub("Archive").GetField("ArchivablesListForReading")!.GetValue(archive)!;
        foreach (var letter in letters) list.Add(letter);
    }

    private static object Stack(ImplCompile.Compiled code, params object[] letters)
    {
        var stack = Activator.CreateInstance(code.Stub("LetterStack"))!;
        var list = (IList)code.Stub("LetterStack").GetField("LettersListForReading")!.GetValue(stack)!;
        foreach (var letter in letters) list.Add(letter);
        return stack;
    }

    private static List<object> Open(ImplCompile.Compiled code, object stack) =>
        ((IEnumerable)code.Call("OpenRansomLetters", stack)!).Cast<object>().ToList();

    [Test]
    public void AnOpenLetterInAnyColonysArchive_IsListed()
    {
        var code = Code();
        var inB = Letter(code, "ChoiceLetter_RansomDemand", 20);
        var inA = Letter(code, "ChoiceLetter_RansomDemand", 30);
        // Colony B's data is made first; the list still follows the faction ids
        Archive(code, 9, inB);
        Archive(code, 3, inA);

        Assert.That(Open(code, Stack(code)), Is.EqualTo(new[] { inA, inB }));
    }

    [Test]
    public void AnAnsweredLetter_IsNotListed()
    {
        var code = Code();
        var answered = Letter(code, "ChoiceLetter_RansomDemand", 20);
        var open = Letter(code, "ChoiceLetter_RansomDemand", 21);
        Archive(code, 3, answered, open);
        code.Field<HashSet<int>>("LetterAnswers", "answered").Add(20);

        Assert.That(Open(code, Stack(code, answered, open)), Is.EqualTo(new[] { open }));
    }

    [Test]
    public void ATimedOutLetter_DoesNotHoldItsPawn()
    {
        // W5 keeps an unanswered ransom letter archived after it times out. Without the timeout test its pawn would never
        // be demanded again.
        var code = Code();
        var timedOut = Letter(code, "ChoiceLetter_RansomDemand", 20, timedOut: true);
        var open = Letter(code, "ChoiceLetter_RansomDemand", 21);
        Archive(code, 3, timedOut, open);

        Assert.That(Open(code, Stack(code)), Is.EqualTo(new[] { open }));
        Assert.That(code.Call("IsOpen", timedOut), Is.False);
        Assert.That(code.Call("IsOpen", open), Is.True);
    }

    [Test]
    public void OtherLetterTypes_AreNotListed()
    {
        var code = Code();
        var standard = Letter(code, "StandardLetter", 20);
        var choice = Letter(code, "ChoiceLetter", 21);
        var ransom = Letter(code, "ChoiceLetter_RansomDemand", 22);
        Archive(code, 3, standard, choice, ransom);

        Assert.That(Open(code, Stack(code)), Is.EqualTo(new[] { ransom }));
    }

    [Test]
    public void NotMultifaction_IsTheStacksList()
    {
        var code = Code();
        code.Set("LetterAnswers", "Applies", false);
        Archive(code, 3, Letter(code, "ChoiceLetter_RansomDemand", 20));
        var stack = Stack(code, Letter(code, "ChoiceLetter_RansomDemand", 21));

        Assert.That(code.Call("OpenRansomLetters", stack),
            Is.SameAs(code.Stub("LetterStack").GetField("LettersListForReading")!.GetValue(stack)));
    }

    [Test]
    public void TheLocalStack_IsNotRead_InMultifaction()
    {
        var code = Code();
        var onlyInTheStack = Letter(code, "ChoiceLetter_RansomDemand", 20);

        Assert.That(Open(code, Stack(code, onlyInTheStack)), Is.Empty);
    }

    [Test]
    public void WithoutAGame_NoLetterIsListed()
    {
        var code = Code();
        code.Set("Multiplayer", "game", null);

        Assert.That(Open(code, Stack(code, Letter(code, "ChoiceLetter_RansomDemand", 20))), Is.Empty);
    }

    [Test]
    public void TheTranspiler_ReplacesTheStackReadOnce_AndLogsWhenTheCountDiffers()
    {
        var patch = ClientSource.Root(Source).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == PatchClass);
        Assert.That(Squash(patch.AttributeLists.Single().ToString()), Is.EqualTo(
            "[HarmonyPatch(typeof(IncidentWorker_RansomDemand),nameof(IncidentWorker_RansomDemand.RandomKidnappedColonist))]"));

        var transpiler = ClientSource.Method(Source, PatchClass, "Transpiler");
        var text = transpiler.ToString();
        Assert.That(text, Does.Contain("nameof(LetterStack.LettersListForReading)"));
        Assert.That(text, Does.Contain("nameof(OpenRansomLetters)"));
        Assert.That(text, Does.Contain("const int expectedPatches = 1;"));
        Assert.That(text, Does.Not.Contain("throw "));

        var check = transpiler.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == "patched!=expectedPatches");
        Assert.That(ClientSource.Calls(check.Statement), Is.EqualTo(new[] { "Log.Error" }));
    }

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
