using FluentAssertions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// A storyteller comp's unsaved state is the same on a client that changed the storyteller def by command and on one that loads
/// the save later. The only such state in the game is <c>StorytellerComp_RefiringUniqueQuest.generateSkipped</c>: <c>Initialize</c>
/// sets it from the clock at the moment it runs, which is the command tick on a running client and the load tick on a joiner.
/// The patch sets it to the same value on every path in a multiplayer game. Read as syntax; the game type is not available here.
/// </summary>
[TestFixture]
public class StorytellerCompStateTest
{
    private const string File_ = "Factions/StorytellerCompStatePatch.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void ThePatchIsAPostfixOfTheCompsInitialize()
    {
        var type = ClientSource.Root(File_).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "RefiringQuestStatePatch");
        var attributes = Squash(string.Concat(type.AttributeLists.Select(a => a.ToString())));
        attributes.Should().Contain("HarmonyPatch(typeof(StorytellerComp_RefiringUniqueQuest),nameof(StorytellerComp_RefiringUniqueQuest.Initialize))");
        ClientSource.Method(File_, "RefiringQuestStatePatch", "Postfix").Should().NotBeNull();
    }

    [Test]
    public void ThePostfixDoesNothingOutsideAMultifactionGameAndOtherwiseSetsTheFieldToTrue()
    {
        var body = ClientSource.Method(File_, "RefiringQuestStatePatch", "Postfix").Body!;
        body.Statements.Should().HaveCount(2);
        Squash(body.Statements[0].ToString()).Should().Be("if(Multiplayer.Client==null||!ColonyDifficulty.MultifactionOn())return;");
        Squash(body.Statements[1].ToString()).Should().Be("__instance.generateSkipped=true;");
    }

    [Test]
    public void ThePostfixReadsNoClockAndNoLocalState()
    {
        var text = File.ReadAllText(ClientSource.File(File_));
        text.Should().NotContain("TicksGame").And.NotContain("Rand.").And.NotContain("DateTime")
            .And.NotContain("Faction.OfPlayer").And.NotContain("Find.");
    }
}
