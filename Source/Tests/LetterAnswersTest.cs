using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;
using Tests.Exchange;

namespace Tests;

/// <summary>
/// W5 safety (lead ruling 2a): in a multifaction game a letter's synced choice runs once on every PC. The answered set
/// is saved world state, written only by the choice command itself, and the command is cancelled on every PC when its
/// letter is already answered. The fixture compiles the client's LetterAnswers.cs with stand-ins for the game and client
/// types it reads; the probe runs a choice command in the order SyncMethod.Handle runs it (the cancel, the pre-invoke,
/// the body). The wiring tests read the client's source through its syntax. Lead ruling 2b: in a multifaction game a
/// letter whose choice is synced stays in every archive while it is unanswered, whether or not it is in the PC's stack;
/// once answered, and for every other letter and game, the cull follows today's rule. The probe asks the cull patch's
/// prefix first and the stand-in's vanilla getter (which reads the local stack) only when the prefix passes through.
/// </summary>
[TestFixture]
public class LetterAnswersTest
{
    private const string AnswersSource = "Factions/LetterAnswers.cs";
    private const string AnswersType = "Multiplayer.Client.Factions.LetterAnswers";
    private const string SyncMethodFile = "Syncing/Handler/SyncMethod.cs";
    private const string SyncDelegatesFile = "Syncing/Game/SyncDelegates.cs";
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";

    private Assembly asm = null!;

    [OneTimeSetUp]
    public void CompileTheAnswers()
    {
        var mscorlib = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "mscorlib.dll");
        asm = ClientCompile.Compile("LetterAnswersUnderTest", [AnswersSource], GameStandIns,
            typeof(AnsweredLetters).Assembly.Location, mscorlib);
    }

    // A multifaction game with a client; PC "1" holds the letter in its stack.
    [SetUp]
    public void MultifactionGame() => Probe("Reset");

    // ---- The answered set ----

    [Test]
    public void Answered_AddsOnceAndSavesInIdOrder()
    {
        var answered = new AnsweredLetters();
        answered.Add(7);
        answered.Add(3);
        answered.Add(7);

        Assert.That(answered.Contains(7), Is.True);
        Assert.That(answered.Contains(3), Is.True);
        Assert.That(answered.Contains(5), Is.False);
        Assert.That(answered.ToSaved(), Is.EqualTo(new[] { 3, 7 }));
    }

    [Test]
    public void Answered_RoundTripsThroughItsSaveForm()
    {
        var answered = new AnsweredLetters();
        foreach (var id in new[] { 40, 2, 900, 13 })
            answered.Add(id);

        var loaded = AnsweredLetters.FromSaved(answered.ToSaved());

        Assert.That(loaded.ToSaved(), Is.EqualTo(new[] { 2, 13, 40, 900 }));
        Assert.That(loaded.Contains(900), Is.True);
        Assert.That(loaded.Contains(41), Is.False);
        Assert.That(AnsweredLetters.FromSaved(new List<int> { 5, 5, 1 }).ToSaved(), Is.EqualTo(new[] { 1, 5 }));
    }

    [Test]
    public void Answered_ASaveWithoutTheNodeIsEmpty()
    {
        Assert.That(AnsweredLetters.FromSaved(null).ToSaved(), Is.Empty);
        Assert.That(AnsweredLetters.FromSaved(new List<int>()).ToSaved(), Is.Empty);
        Assert.That(AnsweredLetters.FromSaved(null).Contains(1), Is.False);
    }

    // An answered id never drops: a dropped id would open an answered letter again, which a PC may have culled already.
    [Test]
    public void Answered_HasNoCap()
    {
        var answered = new AnsweredLetters();
        for (var id = 0; id < 5000; id++)
            answered.Add(id);

        Assert.That(answered.ToSaved(), Has.Count.EqualTo(5000));
        Assert.That(answered.Contains(0), Is.True);
    }

    // ---- 2a: the second answer is a no-op ----

    [Test]
    public void ASecondAnswer_IsANoOp_TheEffectRunsOnce()
    {
        var letter = Probe("NewLetter", "AcceptJoiner");

        RunAnswer(letter);
        RunAnswer(letter);

        Assert.That(Effects(), Is.EqualTo(1));
        Assert.That(IsAnswered(letter), Is.True);
    }

    // Accept and reject both answer the letter: two players, one latency window, one effect.
    [Test]
    public void AcceptThenReject_OnlyTheFirstRuns()
    {
        var letter = Probe("NewLetter", "AcceptVisitors");

        RunAnswer(letter); // accept
        RunAnswer(letter); // reject
        RunAnswer(letter); // accept again

        Assert.That(Effects(), Is.EqualTo(1));
    }

    [Test]
    public void EachLetter_IsAnsweredOnItsOwn()
    {
        var first = Probe("NewLetter", "RansomDemand");
        var second = Probe("NewLetter", "RansomDemand");

        RunAnswer(first);
        RunAnswer(second);

        Assert.That(Effects(), Is.EqualTo(2));
        Assert.That(IsAnswered(first), Is.True);
        Assert.That(IsAnswered(second), Is.True);
    }

    // The mark comes from the command itself. PC 1 holds the letter in its stack; PC 2 dismissed it locally. Both run the
    // same command and both hold the same answered set.
    [Test]
    public void TheMark_IsSetWhetherOrNotTheLetterIsInTheLocalStack()
    {
        var inStack = Probe("NewLetter", "AcceptJoiner");
        Probe("AddToStack", inStack);
        RunAnswer(inStack);
        var savedWithStack = Saved();

        Probe("Reset");
        var dismissed = Probe("NewLetter", "AcceptJoiner");
        RunAnswer(dismissed);
        var savedWithout = Saved();

        Assert.That(savedWithStack, Is.EqualTo(new[] { 1 }));
        Assert.That(savedWithout, Is.EqualTo(savedWithStack));
        Assert.That(IsAnswered(dismissed), Is.True);
    }

    // The choose-pawn option is a closure; its letter is the closure's "<>4__this".
    [Test]
    public void AChoosePawnClosure_ResolvesItsLetter()
    {
        var letter = Probe("NewLetter", "ChoosePawn");
        var closure = Probe("ChoosePawnClosure", letter);

        Assert.That(Answers("LetterOf", closure), Is.SameAs(letter));

        RunAnswer(closure);
        RunAnswer(Probe("ChoosePawnClosure", letter));

        Assert.That(Effects(), Is.EqualTo(1));
        Assert.That(IsAnswered(letter), Is.True);
    }

    [Test]
    public void ATargetWithoutALetter_PassesThrough()
    {
        Assert.That(Answers("LetterOf", new object()), Is.Null);
        Assert.That(Answers("LetterOf", new object?[] { null }), Is.Null);
        Assert.That(IsAnswered(new object()), Is.False);
        Assert.DoesNotThrow(() => Answers("MarkAnswered", new object(), null));
        Assert.That(Saved(), Is.Empty);
    }

    // The creep joiner's capture leaves the letter open (vanilla keeps it in the stack); accept and reject answer it only
    // while the pawn is spawned, which is when their action runs.
    [Test]
    public void CreepJoinerCapture_LeavesTheLetterOpen()
    {
        var letter = Probe("NewCreepLetter", true);

        Probe("RunCapture", letter);
        Probe("RunCapture", letter);

        Assert.That(Effects(), Is.EqualTo(2));
        Assert.That(IsAnswered(letter), Is.False);

        Probe("RunCreepAnswer", letter);
        Probe("RunCapture", letter);
        Probe("RunCreepAnswer", letter);

        Assert.That(Effects(), Is.EqualTo(3));
        Assert.That(IsAnswered(letter), Is.True);
    }

    [Test]
    public void CreepJoinerAccept_AnswersOnlyWhileThePawnIsSpawned()
    {
        var letter = Probe("NewCreepLetter", false);

        Probe("RunCreepAnswer", letter);
        Assert.That(IsAnswered(letter), Is.False);

        Probe("SetSpawned", letter, true);
        Probe("RunCreepAnswer", letter);
        Probe("RunCreepAnswer", letter);

        Assert.That(IsAnswered(letter), Is.True);
        Assert.That(Effects(), Is.EqualTo(2));
    }

    // ---- 2a: outside a multifaction game the guard passes through ----

    [Test]
    public void NotMultifaction_TheGuardPassesThrough()
    {
        Probe("SetMultifaction", false);
        var letter = Probe("NewLetter", "AcceptJoiner");

        RunAnswer(letter);
        RunAnswer(letter);

        Assert.That(Effects(), Is.EqualTo(2));
        Assert.That(IsAnswered(letter), Is.False);
        Assert.That(Saved(), Is.Empty);
    }

    [Test]
    public void WithoutAClient_TheGuardPassesThrough()
    {
        Probe("RemoveClient");
        var letter = Probe("NewLetter", "AcceptJoiner");

        RunAnswer(letter);
        RunAnswer(letter);

        Assert.That(Effects(), Is.EqualTo(2));
        Assert.That(Saved(), Is.Empty);
    }

    [Test]
    public void WithoutAGameOrWorldComp_NothingThrows()
    {
        var letter = Probe("NewLetter", "AcceptJoiner");
        Probe("RemoveWorldComp");
        Assert.DoesNotThrow(() => RunAnswer(letter));
        Assert.That(IsAnswered(letter), Is.False);

        Probe("RemoveGame");
        Assert.DoesNotThrow(() => RunAnswer(letter));
        Assert.That(IsAnswered(letter), Is.False);
        Assert.That(Effects(), Is.EqualTo(2));
    }

    // ---- 2b: an unanswered choice letter stays in every archive ----

    private static readonly string[] SyncedChoiceKinds =
        { "AcceptJoiner", "AcceptVisitors", "RansomDemand", "BabyToChild", "GrowthMoment", "ChoosePawn", "CreepJoiner" };

    private static readonly string[] OtherKinds = { "Standard", "BabyBirth" };

    private object NewOfKind(string kind) => kind == "CreepJoiner" ? Probe("NewCreepLetter", true)! : Probe("NewLetter", kind)!;

    [Test]
    public void AnUnansweredChoiceLetter_IsNotCullable_InOrOutOfTheStack()
    {
        foreach (var kind in SyncedChoiceKinds)
        {
            var letter = NewOfKind(kind);
            Assert.That(CanCull(letter, out var ranVanilla), Is.False, kind + " out of the stack");
            Assert.That(ranVanilla, Is.False, kind);

            Probe("AddToStack", letter);
            Assert.That(CanCull(letter, out ranVanilla), Is.False, kind + " in the stack");
            Assert.That(ranVanilla, Is.False, kind);
        }
    }

    [Test]
    public void OnceAnswered_TodaysRuleApplies()
    {
        foreach (var kind in SyncedChoiceKinds)
        {
            var letter = NewOfKind(kind);
            Probe("AddToStack", letter);
            RunAnswer(letter);
            Assert.That(IsAnswered(letter), Is.True, kind);

            Assert.That(CanCull(letter, out var ranVanilla), Is.False, kind + " in the stack");
            Assert.That(ranVanilla, Is.True, kind);

            Probe("RemoveFromStack", letter);
            Assert.That(CanCull(letter, out ranVanilla), Is.True, kind + " out of the stack");
            Assert.That(ranVanilla, Is.True, kind);
        }
    }

    // A letter without a synced choice (a standard letter, the baby's birth) keeps today's rule even in a multifaction
    // game: no command resolves it, so its cull cannot make a choice run on one PC only.
    [Test]
    public void OtherLetters_KeepTodaysRule()
    {
        foreach (var kind in OtherKinds)
        {
            var letter = NewOfKind(kind);
            Assert.That(CanCull(letter, out var ranVanilla), Is.True, kind);
            Assert.That(ranVanilla, Is.True, kind);

            Probe("AddToStack", letter);
            Assert.That(CanCull(letter, out ranVanilla), Is.False, kind);
            Assert.That(ranVanilla, Is.True, kind);
        }
    }

    // The capture leaves the creep joiner's letter open, so it stays held.
    [Test]
    public void ACreepJoinerCapture_KeepsTheLetterHeld()
    {
        var letter = Probe("NewCreepLetter", true);
        Probe("RunCapture", letter);

        Assert.That(CanCull(letter, out _), Is.False);
    }

    [Test]
    public void NotMultifaction_KeepsTodaysRuleExactly()
    {
        Probe("SetMultifaction", false);
        AssertTodaysRuleForAll();
    }

    [Test]
    public void WithoutAClient_KeepsTodaysRule()
    {
        Probe("RemoveClient");
        AssertTodaysRuleForAll();
    }

    [Test]
    public void WithoutAGame_KeepsTodaysRule()
    {
        Probe("RemoveGame");
        AssertTodaysRuleForAll();
    }

    // A multifaction game without its world comp (a transient load state) holds the letter: the cull reads no local state.
    [Test]
    public void WithoutAWorldComp_TheLetterIsHeld()
    {
        var letter = Probe("NewLetter", "AcceptJoiner");
        Probe("RemoveWorldComp");

        Assert.That(CanCull(letter, out var ranVanilla), Is.False);
        Assert.That(ranVanilla, Is.False);
    }

    // The cancel covers the cull: a synced-choice letter that some PC may cull (in or out of its stack) is cancelled on
    // every PC that still resolves it, so a command for it is a no-op everywhere.
    [Test]
    public void TheCancelCoversTheCull()
    {
        foreach (var kind in SyncedChoiceKinds)
        foreach (var answered in new[] { false, true })
        {
            var letter = NewOfKind(kind);
            if (answered) RunAnswer(letter);

            var cullableOutOfStack = CanCull(letter, out _);
            Probe("AddToStack", letter);
            var cullableInStack = CanCull(letter, out _);

            if (cullableOutOfStack || cullableInStack)
                Assert.That(IsAnswered(letter), Is.True, $"{kind} answered={answered}");
            else
                Assert.That(answered, Is.False, kind);
        }
    }

    [Test]
    public void TheCullPatch_TargetsTheExplicitGetter()
    {
        var target = (MethodBase)Call(CullPatchType, "TargetMethod", [])!;

        Assert.That(target, Is.Not.Null);
        Assert.That(target.Name, Is.EqualTo("RimWorld.IArchivable.get_CanCullArchivedNow"));
        Assert.That(target.DeclaringType!.FullName, Is.EqualTo("Verse.Letter"));

        var prefix = asm.GetType(CullPatchType)!.GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.That(prefix.ReturnType, Is.EqualTo(typeof(bool)));
        Assert.That(prefix.GetParameters().Select(p => p.Name), Is.EqualTo(new[] { "__instance", "__result" }));
        Assert.That(prefix.GetParameters()[1].ParameterType.IsByRef, Is.True);

        var patch = ClientSource.Root(AnswersSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "UnansweredChoiceLetterStaysArchived");
        Assert.That(patch.AttributeLists.SelectMany(l => l.Attributes).Select(a => a.ToString()), Is.EqualTo(new[] { "HarmonyPatch" }));
    }

    // The held types are the letter types InitChoiceLetters registers a choice on. ChoiceLetter itself (the generic
    // reject) is left out: StandardLetter is a ChoiceLetter, and the generic reject changes no simulation state.
    [Test]
    public void TheHeldTypes_AreTheRegisteredLetterTypes()
    {
        var init = ClientSource.Method(SyncDelegatesFile, "SyncDelegates", "InitChoiceLetters");
        var registered = init.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() is "SyncMethod.Register" or "SyncMethod.LambdaInGetter" or "SyncDelegate.Lambda")
            .Select(i => i.ArgumentList.Arguments[0].ToString())
            .Where(t => t != "typeof(ChoiceLetter)")
            .Select(t => t.Substring("typeof(".Length).TrimEnd(')'))
            .Distinct().OrderBy(t => t).ToList();

        var held = ((Type[])asm.GetType(AnswersType)!.GetField("HeldTypes", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!).Select(t => t.Name).OrderBy(t => t).ToList();

        Assert.That(registered, Has.Count.EqualTo(7));
        Assert.That(held, Is.EqualTo(registered));
    }

    private const string CullPatchType = "Multiplayer.Client.Factions.UnansweredChoiceLetterStaysArchived";

    // Archive.CheckCullArchivables reads the getter: the patch's prefix runs first, the vanilla getter only when it passes.
    private bool CanCull(object? letter, out bool ranVanilla)
    {
        var args = new object?[] { letter, false };
        ranVanilla = (bool)Call(CullPatchType, "Prefix", args)!;
        return ranVanilla ? (bool)Probe("VanillaCanCull", letter)! : (bool)args[1]!;
    }

    private void AssertTodaysRuleForAll()
    {
        foreach (var kind in SyncedChoiceKinds.Concat(OtherKinds))
        {
            var letter = NewOfKind(kind);
            Assert.That(CanCull(letter, out var ranVanilla), Is.True, kind);
            Assert.That(ranVanilla, Is.True, kind);

            Probe("AddToStack", letter);
            Assert.That(CanCull(letter, out ranVanilla), Is.False, kind);
            Assert.That(ranVanilla, Is.True, kind);
        }
    }

    // ---- Fix round 1: only a guarded letter type is marked ----

    // A choice on a letter type the cull guard does not hold (a standard letter, the baby's birth, a mod's letter through
    // the generic reject) keeps the per-PC cull, so it writes nothing to the saved set: the set stays equal on every PC.
    // Its command is not cancelled either, as on dev.
    [Test]
    public void AChoiceOnAnUnguardedLetter_LeavesTheAnsweredSetUnchanged()
    {
        var held = Probe("NewLetter", "AcceptJoiner");
        RunAnswer(held);
        var before = Saved();

        foreach (var kind in UnguardedKinds)
        {
            var letter = NewOfKind(kind);
            RunAnswer(letter);
            RunAnswer(letter);

            Assert.That(IsAnswered(letter), Is.False, kind);
            Assert.That(Saved(), Is.EqualTo(before), kind);
        }

        Assert.That(before, Is.EqualTo(new[] { 1 }));
        Assert.That(Effects(), Is.EqualTo(1 + 2 * UnguardedKinds.Length));
    }

    private static readonly string[] UnguardedKinds = { "Standard", "BabyBirth", "Mod" };

    // ---- Fix round 1: each archive holds at most MaxHeldPerArchive unanswered guarded letters ----

    private const string CapPatchType = "Multiplayer.Client.Factions.HeldLettersStayUnderTheCap";

    private int Cap => (int)asm.GetType(AnswersType)!.GetField("MaxHeldPerArchive")!.GetRawConstantValue()!;

    [Test]
    public void TheCap_IsOneNamedConstantOfOneThousand()
    {
        var field = asm.GetType(AnswersType)!.GetField("MaxHeldPerArchive", BindingFlags.Static | BindingFlags.Public);
        Assert.That(field, Is.Not.Null);
        Assert.That(field!.IsLiteral, Is.True);
        Assert.That(field.GetRawConstantValue(), Is.EqualTo(1000));
    }

    private List<object> NewHeldLetters(int count) =>
        Enumerable.Range(0, count).Select(i => NewOfKind(SyncedChoiceKinds[i % SyncedChoiceKinds.Length])).ToList();

    // Archive.Add with the cap patch's postfix after it, as Harmony runs them.
    private void AddToArchive(object archive, object item)
    {
        var added = (bool)Probe("ArchiveAdd", archive, item)!;
        Call(CapPatchType, "Postfix", [archive, item, added]);
    }

    private List<int> LetterIds(object archive) => (List<int>)Probe("LetterIds", archive)!;

    private static int IdOf(object letter) => (int)letter.GetType().GetField("ID")!.GetValue(letter)!;

    // 1,001 unanswered guarded letters: the oldest (lowest id) goes, wherever it sits in the list and whichever letter
    // came in last. The stand-in archive keeps the order of the adds, and the oldest comes in after a quarter of the
    // others, so a cull in list order would drop another letter.
    [Test]
    public void AnArchivePastTheCap_DropsExactlyTheOldestHeldLetter()
    {
        var archive = Probe("NewArchive")!;
        var letters = NewHeldLetters(Cap + 1);
        var oldest = letters[0];
        var last = letters[Cap / 2];
        var order = letters.Where(l => l != last && l != oldest).ToList();
        order.Insert(order.Count / 4, oldest);

        foreach (var letter in order)
            AddToArchive(archive, letter);
        Assert.That(((System.Collections.IList)Probe("Entries", archive)!).IndexOf(oldest), Is.GreaterThan(0));
        Assert.That(LetterIds(archive), Has.Count.EqualTo(Cap));

        AddToArchive(archive, last);

        var expected = letters.Skip(1).Select(IdOf).OrderBy(id => id).ToList();
        Assert.That(LetterIds(archive), Is.EqualTo(expected));
        Assert.That(LetterIds(archive), Does.Not.Contain(IdOf(letters[0])));
        Assert.That(LetterIds(archive), Does.Contain(IdOf(last)));
    }

    [Test]
    public void AnArchiveAtOrUnderTheCap_KeepsEveryHeldLetter()
    {
        var archive = Probe("NewArchive")!;
        var letters = NewHeldLetters(Cap);

        foreach (var letter in letters)
            AddToArchive(archive, letter);

        Assert.That(LetterIds(archive), Is.EqualTo(letters.Select(IdOf).ToList()));
    }

    // Answered letters, letters of other types and messages keep the vanilla cull; only the unanswered guarded letters
    // count toward the cap. The answered set keeps its entries.
    [Test]
    public void TheCap_CountsOnlyUnansweredGuardedLetters()
    {
        var archive = Probe("NewArchive")!;
        var answered = NewHeldLetters(30);
        foreach (var letter in answered)
        {
            RunAnswer(letter);
            AddToArchive(archive, letter);
        }

        foreach (var kind in UnguardedKinds)
            AddToArchive(archive, NewOfKind(kind));
        AddToArchive(archive, Probe("NewMessage", false)!);

        var held = NewHeldLetters(Cap);
        foreach (var letter in held)
            AddToArchive(archive, letter);

        Assert.That(LetterIds(archive), Has.Count.EqualTo(30 + UnguardedKinds.Length + Cap));
        Assert.That(Saved(), Is.EqualTo(answered.Select(IdOf).ToList()));

        var next = NewOfKind("RansomDemand");
        AddToArchive(archive, next);

        Assert.That(LetterIds(archive), Does.Not.Contain(IdOf(held[0])));
        Assert.That(LetterIds(archive), Is.SupersetOf(answered.Select(IdOf)));
        Assert.That(LetterIds(archive), Does.Contain(IdOf(next)));
        Assert.That(Saved(), Is.EqualTo(answered.Select(IdOf).ToList()));
    }

    // Two PCs hold the same guarded letters in an archive. PC 1 also holds the oldest in its stack and pinned, plus a
    // live message and a standard letter that PC 2 has culled. Both drop the same letter.
    [Test]
    public void TheCap_ReadsNoStackPinOrPerPCEntry()
    {
        var pc1 = Probe("NewArchive")!;
        var letters1 = NewHeldLetters(Cap + 1);
        Probe("AddToStack", letters1[0]);
        AddToArchive(pc1, Probe("NewMessage", true)!);
        AddToArchive(pc1, NewOfKind("Standard"));
        foreach (var letter in letters1.Take(Cap))
            AddToArchive(pc1, letter);
        Probe("Pin", pc1, letters1[0]);
        AddToArchive(pc1, letters1[Cap]);
        var kept1 = LetterIds(pc1).Where(id => letters1.Select(IdOf).Contains(id)).ToList();

        Probe("Reset");
        var pc2 = Probe("NewArchive")!;
        var letters2 = NewHeldLetters(Cap + 1);
        foreach (var letter in letters2)
            AddToArchive(pc2, letter);

        Assert.That(letters2.Select(IdOf), Is.EqualTo(letters1.Select(IdOf)));
        Assert.That(LetterIds(pc2), Is.EqualTo(kept1));
        Assert.That(kept1, Does.Not.Contain(IdOf(letters1[0])));
    }

    [Test]
    public void OutsideAMultifactionGame_TheCapCullsNothing()
    {
        foreach (var setup in new[] { "SetMultifaction", "RemoveClient", "RemoveGame" })
        {
            Probe("Reset");
            if (setup == "SetMultifaction") Probe(setup, false);
            else Probe(setup);

            var archive = Probe("NewArchive")!;
            foreach (var letter in NewHeldLetters(Cap + 1))
                AddToArchive(archive, letter);

            Assert.That(LetterIds(archive), Has.Count.EqualTo(Cap + 1), setup);
        }
    }

    // The postfix acts only after a letter entered this archive: a message, a refused add, or a letter the add sent to
    // another archive (ArchiveAddPatch's redirect) leaves it alone.
    [Test]
    public void TheCapPatch_ActsAfterALetterEntersThisArchive()
    {
        var archive = Probe("NewArchive")!;
        var letters = NewHeldLetters(Cap + 1);
        foreach (var letter in letters)
            Probe("ArchiveAdd", archive, letter);

        var message = Probe("NewMessage", false)!;
        Probe("ArchiveAdd", archive, message);
        Call(CapPatchType, "Postfix", [archive, message, true]);
        Call(CapPatchType, "Postfix", [archive, letters[Cap], false]);
        Call(CapPatchType, "Postfix", [archive, NewOfKind("AcceptJoiner"), true]);
        Assert.That(LetterIds(archive), Has.Count.EqualTo(Cap + 1));

        Call(CapPatchType, "Postfix", [archive, letters[Cap], true]);
        Assert.That(LetterIds(archive), Has.Count.EqualTo(Cap));
        Assert.That(LetterIds(archive), Does.Not.Contain(IdOf(letters[0])));

        var postfix = asm.GetType(CapPatchType)!.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.That(postfix.GetParameters().Select(p => p.Name), Is.EqualTo(new[] { "__instance", "archivable", "__result" }));
        var patch = ClientSource.Root(AnswersSource).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "HeldLettersStayUnderTheCap");
        Assert.That(patch.AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(Archive),nameof(Archive.Add))" }));
    }

    // Outside a multifaction game the postfix returns before it scans the archive (Archive.Contains is O(n)).
    [Test]
    public void OutsideAMultifactionGame_TheCapPatchScansNothing()
    {
        foreach (var setup in new[] { "SetMultifaction", "RemoveClient", "RemoveGame" })
        {
            Probe("Reset");
            if (setup == "SetMultifaction") Probe(setup, false);
            else Probe(setup);

            var archive = Probe("NewArchive")!;
            var letter = NewOfKind("AcceptJoiner");
            Probe("ArchiveAdd", archive, letter);
            var before = (int)Probe("ContainsCalls", archive)!;

            Call(CapPatchType, "Postfix", [archive, letter, true]);

            Assert.That((int)Probe("ContainsCalls", archive)!, Is.EqualTo(before), setup);
        }
    }

    // The cap reads only synced state: no stack, pin, live message, clock, Rand or local faction. The scan is one call
    // deep, so it lists the Letter getters that read the stack or a clock (ArchivedOnly reads Find.LetterStack,
    // decompile Verse/Letter.cs:37) and scans every member of LetterAnswers the cap calls.
    private static readonly string[] CapDenied =
    {
        "Verse.Rand::", "RimWorld.UniqueIDsManager::", "Multiplayer.Client.Multiplayer::get_RealPlayerFaction",
        "Multiplayer.Client.MultiplayerGame::get_RealPlayerFaction", "Multiplayer.Client.MultiplayerGame::myFaction",
        "Verse.Find::get_LetterStack", "Verse.LetterStack::", "Verse.Find::get_CurrentMap", "Verse.Messages::",
        "Verse.Prefs::", "Verse.Find::get_TickManager", "Verse.TickManager::", "Verse.GenTicks::", "Verse.RealTime::",
        "RimWorld.Archive::IsPinned", "RimWorld.Archive::pinnedArchivables", "RimWorld.IArchivable::get_CanCullArchivedNow",
        "RimWorld.IArchivable::get_CreatedTicksGame", "Verse.Letter::get_ArchivedOnly",
        "Verse.Letter::get_CanShowInLetterStack", "Verse.LetterWithTimeout::get_TimeoutPassed",
    };

    private static readonly string[] CapMembers =
        { "CullHeldPastCap", "HeldOpen", "IsHeldType", "ById", "get_Applies", "SetOrNull" };

    [Test]
    public void TheCap_ReadsOnlySyncedState()
    {
        var client = StockCallTable.ClientAssemblyPath();
        var uses = IlCallScanner.Scan(client, [CapPatchType])
            .Concat(CapMembers.SelectMany(m => IlCallScanner.Scan(client, [AnswersType], m)))
            .ToList();

        Assert.That(uses.Select(u => u.Method.Split("::")[1]).Distinct(),
            Is.SupersetOf(new[] { "Postfix" }.Concat(CapMembers)));
        Assert.That(uses.Where(u => CapDenied.Any(p => u.Member.StartsWith(p, StringComparison.Ordinal)))
            .Select(u => $"{u.Method} uses {u.Member}"), Is.Empty);
    }

    // ---- Wiring (syntax) ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    // Handle checks the cancel after reading the target and the arguments, before the pre-invoke and the body.
    [Test]
    public void Handle_ChecksTheCancelBeforeThePreInvokeAndTheBody()
    {
        var handle = ClientSource.Method(SyncMethodFile, "SyncMethod", "Handle");
        var statements = handle.Body!.Statements.Select(s => Squash(s.ToString())).ToList();

        var cancel = statements.FindIndex(s => s == "if(cancelIf!=null&&cancelIf(target,args))return;");
        var argNull = statements.FindIndex(s => s.StartsWith("if(cancelIfAnyArgNull"));
        var before = statements.FindIndex(s => s == "beforeCall?.Invoke(target,args);");
        var body = statements.FindIndex(s => s == "methodDelegate.Invoke(target,args);");

        Assert.That(cancel, Is.GreaterThan(argNull), string.Join("\n", statements));
        Assert.That(argNull, Is.GreaterThanOrEqualTo(0));
        Assert.That(before, Is.GreaterThan(cancel));
        Assert.That(body, Is.GreaterThan(before));
    }

    // Every registration in InitChoiceLetters goes through LetterChoice, which sets the cancel and the mark. The creep
    // joiner's capture (ordinal 1) leaves the letter open; its accept and reject answer while the pawn is spawned.
    [Test]
    public void InitChoiceLetters_GuardsEveryRegistration()
    {
        var init = ClientSource.Method(SyncDelegatesFile, "SyncDelegates", "InitChoiceLetters");
        var registrations = init.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() is "SyncMethod.Register" or "SyncMethod.LambdaInGetter" or "SyncMethod.Lambda"
                or "SyncDelegate.Lambda" or "SyncDelegate.LambdaInGetter")
            .ToList();

        Assert.That(registrations, Has.Count.EqualTo(13));
        foreach (var registration in registrations)
        {
            var guard = registration.Parent?.Parent?.Parent as InvocationExpressionSyntax;
            Assert.That(guard?.Expression.ToString(), Is.EqualTo("LetterChoice"), registration.ToString());
            Assert.That(((ArgumentSyntax)registration.Parent!).Parent!.ChildNodes().First(), Is.SameAs(registration.Parent));

            var rest = guard!.ArgumentList.Arguments.Skip(1).Select(a => a.ToString()).ToList();
            var isCreep = registration.ArgumentList.Arguments[0].ToString() == "typeof(ChoiceLetter_AcceptCreepJoiner)";
            var isGrowth = registration.ArgumentList.Arguments[0].ToString() == "typeof(ChoiceLetter_GrowthMoment)";
            var isRansom = registration.ArgumentList.Arguments[0].ToString() == "typeof(ChoiceLetter_RansomDemand)";
            var ordinal = registration.ArgumentList.Arguments.Last().ToString();
            if (isGrowth)
                // v0.1.1: only the child's own faction makes the growth moment choices (GrowthMomentSessionTest)
                Assert.That(rest, Is.EqualTo(new[] { "refuse: GrowthMomentSession.RefusesLetterCommand" }),
                    registration.ToString());
            else if (isRansom)
                // D7: a colony sitter's payment of a ransom does nothing and leaves the letter open
                Assert.That(rest, Is.EqualTo(new[] { "refusedForSitters: true" }), registration.ToString());
            else if (!isCreep)
                Assert.That(rest, Is.Empty, registration.ToString());
            else
                Assert.That(rest, Is.EqualTo(new[] { ordinal == "1" ? "LetterAnswers.LeavesOpen" : "LetterAnswers.WhilePawnSpawned" }),
                    registration.ToString());
        }

        var letterChoice = ClientSource.Method(SyncDelegatesFile, "SyncDelegates", "LetterChoice");
        var body = Squash(letterChoice.ToString());
        Assert.That(body,
            Does.Contain("sync.CancelIf((target,_)=>LetterAnswers.IsAnswered(target)||refuse!=null&&refuse(target));"));
        Assert.That(body, Does.Contain("sync.SetPreInvoke((target,_)=>LetterAnswers.MarkAnswered(target,answers));"));
        Assert.That(body, Does.Contain("returnsync;"));
    }

    [Test]
    public void WorldComp_SavesTheAnsweredLetters()
    {
        var fields = ClientSource.Root(WorldCompFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "answeredLetters")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(fields[0].Declaration.Type.ToString(), Is.EqualTo("AnsweredLetters"));
        Assert.That(fields[0].Modifiers.Select(m => m.Text), Does.Contain("public"));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Not.Null, "a new world has no answers");

        // ExposeData saves the set right after the spectator-only marks.
        var calls = ClientSource.Calls(ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "ExposeAnsweredLetters"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("ExposeAnsweredLetters"), Is.EqualTo(calls.IndexOf("ExposeSpectatorOnlyNews") + 1));

        // One value list under "answeredLetters", written in Saving and read in LoadingVars only.
        var expose = ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeAnsweredLetters");
        var guard = (IfStatementSyntax)expose.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));
        Assert.That(guard.Statement, Is.InstanceOf<ReturnStatementSyntax>());
        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Collections.Look").ToList();
        Assert.That(looks, Has.Count.EqualTo(1));
        Assert.That(looks[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "refsavedAnsweredLetters", "\"answeredLetters\"", "LookMode.Value" }));
        var text = Squash(expose.ToString());
        Assert.That(text, Does.Contain("if(Scribe.mode==LoadSaveMode.Saving)savedAnsweredLetters=answeredLetters.ToSaved();"));
        Assert.That(text, Does.Contain("if(Scribe.mode==LoadSaveMode.LoadingVars)answeredLetters=AnsweredLetters.FromSaved(savedAnsweredLetters);"));
        Assert.That(text, Does.Contain("savedAnsweredLetters=null"));
    }

    // ---- Driving the compiled answers ----

    private object? Probe(string method, params object?[] args) => Call("Probe.World", method, args);

    private object? Answers(string method, params object?[] args) => Call(AnswersType, method, args);

    private object? Call(string type, string method, object?[] args) =>
        asm.GetType(type)!.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(null, args);

    private void RunAnswer(object? target) => Probe("RunAnswer", target);

    private bool IsAnswered(object? target) => (bool)Answers("IsAnswered", target)!;

    private int Effects() => (int)Probe("Effects")!;

    private List<int> Saved() => (List<int>)Probe("Saved")!;

    // Stand-ins for the game and client types LetterAnswers.cs reads, with the members it uses, and a probe. The letter
    // types carry an ID; the creep joiner's pawn has a settable Spawned. Find.LetterStack is the local stack of the PC.
    private const string GameStandIns =
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace RimWorld
        {
            public interface IArchivable
            {
                bool CanCullArchivedNow { get; }
            }

            public class ChoiceLetter_AcceptJoiner : Verse.ChoiceLetter { }
            public class ChoiceLetter_AcceptVisitors : Verse.ChoiceLetter { }
            public class ChoiceLetter_RansomDemand : Verse.ChoiceLetter { }
            public class ChoiceLetter_BabyToChild : Verse.ChoiceLetter { }
            public class ChoiceLetter_BabyBirth : Verse.ChoiceLetter { }
            public class ChoiceLetter_GrowthMoment : Verse.LetterWithTimeout { }

            public class ChoiceLetter_AcceptCreepJoiner : Verse.ChoiceLetter
            {
                public Verse.Pawn pawn;
            }

            public class ChoiceLetter_ChoosePawn : Verse.ChoiceLetter
            {
                public Verse.Pawn chosen;

                // The game's Option_ChoosePawn lambda captures the letter and the pawn, so its target is a closure.
                public Action Option_ChoosePawn(Verse.Pawn p) => () => chosen = p;
            }

            // The game's archive without its sort and its 200-entry cull (decompile RimWorld/Archive.cs). Pins are the
            // PC's own.
            public class Archive
            {
                private List<IArchivable> archivables = new List<IArchivable>();
                private HashSet<IArchivable> pinnedArchivables = new HashSet<IArchivable>();

                public List<IArchivable> ArchivablesListForReading => archivables;

                public bool Add(IArchivable archivable)
                {
                    if (archivable == null || Contains(archivable)) return false;
                    archivables.Add(archivable);
                    return true;
                }

                public bool Remove(IArchivable archivable)
                {
                    if (!Contains(archivable)) return false;
                    archivables.Remove(archivable);
                    pinnedArchivables.Remove(archivable);
                    return true;
                }

                // Counts the scans, so a test can see the postfix skip them outside a multifaction game.
                public int containsCalls;

                public bool Contains(IArchivable archivable)
                {
                    containsCalls++;
                    return archivables.Contains(archivable);
                }

                public void Pin(IArchivable archivable) => pinnedArchivables.Add(archivable);
                public bool IsPinned(IArchivable archivable) => pinnedArchivables.Contains(archivable);
            }
        }

        namespace SomeMod
        {
            // A mod's choice letter: the generic reject (registered on ChoiceLetter) can answer it.
            public class ModChoiceLetter : Verse.ChoiceLetter { }
        }

        namespace Verse
        {
            public abstract class Letter : RimWorld.IArchivable
            {
                public int ID;
                bool RimWorld.IArchivable.CanCullArchivedNow => !Find.LetterStack.letters.Contains(this);
            }

            public abstract class LetterWithTimeout : Letter { }
            public abstract class ChoiceLetter : LetterWithTimeout { }
            public class StandardLetter : ChoiceLetter { }

            // A message is cullable once it is no longer live, which the PC decides by its own clock.
            public class Message : RimWorld.IArchivable
            {
                public int ID;
                public bool live;
                bool RimWorld.IArchivable.CanCullArchivedNow => !live;
            }

            public class Pawn
            {
                public bool spawned;
                public bool Spawned => spawned;
            }

            public class LetterStack
            {
                public List<Letter> letters = new List<Letter>();
            }

            public static class Find
            {
                public static LetterStack LetterStack = new LetterStack();
            }
        }

        namespace Multiplayer.Client
        {
            public static class Multiplayer
            {
                public static object Client;
                public static MultiplayerGame game;
            }

            public class MultiplayerGame
            {
                public Comp.MultiplayerGameComp gameComp;
                public MultiplayerWorldComp worldComp;
            }

            public class MultiplayerWorldComp
            {
                public global::Multiplayer.Common.Multifaction.AnsweredLetters answeredLetters =
                    new global::Multiplayer.Common.Multifaction.AnsweredLetters();
            }
        }

        namespace Multiplayer.Client.Comp
        {
            public class MultiplayerGameComp
            {
                public bool multifaction;
            }
        }

        namespace Probe
        {
            using global::Multiplayer.Client;
            using global::Multiplayer.Client.Factions;
            using RimWorld;
            using Verse;

            public static class World
            {
                public static int effects;
                private static int nextId;

                public static void Reset()
                {
                    effects = 0;
                    nextId = 0;
                    Find.LetterStack = new LetterStack();
                    global::Multiplayer.Client.Multiplayer.Client = new object();
                    global::Multiplayer.Client.Multiplayer.game = new MultiplayerGame
                    {
                        gameComp = new global::Multiplayer.Client.Comp.MultiplayerGameComp { multifaction = true },
                        worldComp = new MultiplayerWorldComp(),
                    };
                }

                public static Letter NewLetter(string kind)
                {
                    Letter letter = kind switch
                    {
                        "AcceptJoiner" => new ChoiceLetter_AcceptJoiner(),
                        "AcceptVisitors" => new ChoiceLetter_AcceptVisitors(),
                        "RansomDemand" => new ChoiceLetter_RansomDemand(),
                        "BabyToChild" => new ChoiceLetter_BabyToChild(),
                        "BabyBirth" => new ChoiceLetter_BabyBirth(),
                        "GrowthMoment" => new ChoiceLetter_GrowthMoment(),
                        "ChoosePawn" => new ChoiceLetter_ChoosePawn(),
                        "Standard" => new StandardLetter(),
                        "Mod" => new global::SomeMod.ModChoiceLetter(),
                        _ => throw new ArgumentException(kind),
                    };
                    letter.ID = ++nextId;
                    return letter;
                }

                public static Letter NewCreepLetter(bool spawned) =>
                    new ChoiceLetter_AcceptCreepJoiner { ID = ++nextId, pawn = new Pawn { spawned = spawned } };

                public static void SetSpawned(ChoiceLetter_AcceptCreepJoiner letter, bool spawned) => letter.pawn.spawned = spawned;

                public static object ChoosePawnClosure(ChoiceLetter_ChoosePawn letter) => letter.Option_ChoosePawn(new Pawn()).Target;

                // The game's getter: !Find.LetterStack.LettersListForReading.Contains(this).
                public static bool VanillaCanCull(Letter letter) => ((IArchivable)letter).CanCullArchivedNow;

                public static Archive NewArchive() => new Archive();
                public static bool ArchiveAdd(Archive archive, IArchivable item) => archive.Add(item);
                public static void Pin(Archive archive, IArchivable item) => archive.Pin(item);
                public static Message NewMessage(bool live) => new Message { ID = 100000 + ++nextId, live = live };

                public static List<IArchivable> Entries(Archive archive) => archive.ArchivablesListForReading;
                public static int ContainsCalls(Archive archive) => archive.containsCalls;

                public static List<int> LetterIds(Archive archive) =>
                    archive.ArchivablesListForReading.OfType<Letter>().Select(l => l.ID).OrderBy(id => id).ToList();

                public static void AddToStack(Letter letter) => Find.LetterStack.letters.Add(letter);
                public static void RemoveFromStack(Letter letter) => Find.LetterStack.letters.Remove(letter);

                // One synced choice command, in the order SyncMethod.Handle runs it once the target is read: the cancel
                // (CancelIf), the mark (SetPreInvoke), the body.
                private static void Run(object target, Func<Letter, bool> answers)
                {
                    if (LetterAnswers.IsAnswered(target)) return;
                    LetterAnswers.MarkAnswered(target, answers);
                    effects++;
                }

                public static void RunAnswer(object target) => Run(target, null);
                public static void RunCapture(object target) => Run(target, LetterAnswers.LeavesOpen);
                public static void RunCreepAnswer(object target) => Run(target, LetterAnswers.WhilePawnSpawned);

                public static int Effects() => effects;

                public static List<int> Saved() =>
                    global::Multiplayer.Client.Multiplayer.game?.worldComp?.answeredLetters.ToSaved() ?? new List<int>();

                public static void SetMultifaction(bool value) =>
                    global::Multiplayer.Client.Multiplayer.game.gameComp.multifaction = value;
                public static void RemoveClient() => global::Multiplayer.Client.Multiplayer.Client = null;
                public static void RemoveWorldComp() => global::Multiplayer.Client.Multiplayer.game.worldComp = null;
                public static void RemoveGame() => global::Multiplayer.Client.Multiplayer.game = null;
            }
        }
        """;
}
