using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// G5: the client side of the quest hand-off, read as syntax. A window and a command cannot be run by a test, so the
/// wiring is pinned here: what the facts read, what the command calls and in which order, and what is saved.
/// </summary>
[TestFixture]
public class QuestHandOffWiringTest
{
    private const string FactsFile = "Factions/QuestHandOffFacts.cs";

    private static string Squash(string text) => Regex.Replace(text, @"\s+", "");

    // The file without comments, so a word in a comment never counts as code.
    private static string Code(string relativePath)
    {
        var text = File.ReadAllText(ClientSource.File(relativePath));
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(text, @"//[^\n]*", "");
    }

    // ---- Task 4: the facts ----

    [Test]
    public void TheFactsReaderDependsOnNoViewerAndNoRandomNumber()
    {
        var code = Code(FactsFile);

        foreach (var token in new[]
                 {
                     "Rand.", "Find.CurrentMap", "Multiplayer.MapContext", "Faction.OfPlayer", "DateTime", "Time.",
                     "Find.Selector", "Find.CameraDriver", "Multiplayer.RealPlayerFaction",
                 })
            Assert.That(code, Does.Not.Contain(token), token);
    }

    [Test]
    public void TheFactsReaderAsksTheKindTableAndTheOwnerRecord()
    {
        var read = ClientSource.Method(FactsFile, "QuestHandOffFactsReader", "Read");
        var squashed = Squash(read.ToString());

        Assert.That(squashed, Does.Contain("QuestOwners.OwnerOf(quest)"));
        Assert.That(squashed, Does.Contain("handOffs.Contains(quest.id)"));
        Assert.That(squashed, Does.Contain("PlayerFactions.IsReal(recipient)"));
        Assert.That(squashed, Does.Contain("ExchangeFactions.CanExchange(giver,recipient)"));
        Assert.That(squashed, Does.Contain("quest.TicksUntilExpiry==0"));
        Assert.That(squashed, Does.Contain("quest.State==QuestState.NotYetAccepted"));
        Assert.That(squashed, Does.Contain("q.parent==quest"));

        var all = Squash(File.ReadAllText(ClientSource.File(FactsFile)));
        Assert.That(all, Does.Contain("QuestPartKinds.KindOf("));
        Assert.That(all, Does.Contain("GetField(\"mapParent\")"));
        Assert.That(all, Does.Contain("MapRouting.OwnerOf(mapParent.Map)==giver"));
    }

    [Test]
    public void TheFactsReaderReadsTheStateOfAnActivablePartAndTheTargetsItHolds()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(FactsFile)));

        Assert.That(all, Does.Contain("QuestPartActivable"));
        Assert.That(all, Does.Contain("State!=QuestPartState.NeverEnabled"));
        Assert.That(all, Does.Contain("EnableTick!=-1"));
        Assert.That(all, Does.Contain("Started:"));
        Assert.That(all, Does.Contain("TargetsFree:"));
        Assert.That(all, Does.Contain("WorldObjectFree("));
        Assert.That(all, Does.Contain("Find.WorldPawns.Contains("));
    }

    [Test]
    public void ARefusedAcceptWithAnUnknownExecutingFactionIsRefused()
    {
        var refuses = Squash(ClientSource.Method("Factions/QuestHandOff.cs", "QuestHandOff", "RefusesAccept").ToString());

        Assert.That(refuses, Does.Contain("SessionIssuer.ExecutingFaction==null"));
    }

    [Test]
    public void TheFactsReaderChecksThePawnsOfAJoinerAndTheMapPawnOfTheRequirement()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(FactsFile)));

        Assert.That(all, Does.Contain("PartKind.MapParentOnly"));
        Assert.That(all, Does.Contain("PawnsFreeOf("));
        Assert.That(all, Does.Contain("\"mapPawn\""));

        var give = Squash(File.ReadAllText(ClientSource.File("Factions/QuestHandOff.cs")));
        Assert.That(give, Does.Contain("PartKind.MapParentOnly"));
    }

    [Test]
    public void TheFactsReaderAsksTheQuestWhetherTheRecipientMapIsSuitable()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(FactsFile)));

        Assert.That(all, Does.Contain("quest.IsParentSuitableForQuest("));
        Assert.That(all, Does.Contain("RecipientSuitable:"));
        // The free check runs at give, not at accept: the code says so.
        Assert.That(File.ReadAllText(ClientSource.File(FactsFile)), Does.Contain("at give, not at accept"));
    }

    [Test]
    public void EveryColonyNameShownToAnotherPlayerGoesThroughTheCleaner()
    {
        var facts = Code("Factions/QuestHandOffFacts.cs");
        Assert.That(facts, Does.Contain("RecipientName: GiftNoteRule.ColonyName(recipient.Name)"));

        var handOff = Code("Factions/QuestHandOff.cs");
        Assert.That(handOff, Does.Contain("GiftNoteRule.ColonyName(giver.Name)"));
        Assert.That(handOff, Does.Not.Contain("giver.Name,"));
        Assert.That(handOff, Does.Not.Contain("?.Name ??"));

        var ui = Code("Factions/QuestHandOffUI.cs");
        Assert.That(Regex.Matches(ui, @"GiftNoteRule\.ColonyName\(").Count, Is.GreaterThanOrEqualTo(3));
        Assert.That(Regex.Matches(ui, @"(?<!ColonyName\()faction\.Name").Count, Is.EqualTo(0));
        Assert.That(ui, Does.Not.Contain("Name ?? factionId"));
    }

    [Test]
    public void TheFactsReaderWalksTheChoicesOfAChoicePart()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(FactsFile)));

        Assert.That(all, Does.Contain("QuestPart_Choice"));
        Assert.That(all, Does.Contain("choice.choices"));
        Assert.That(all, Does.Contain("option.questParts"));
    }

    [Test]
    public void TheRecipientMapIsTheFirstColonyMapOfTheRecipientInMapOrder()
    {
        var method = ClientSource.Method(FactsFile, "QuestHandOffFactsReader", "RecipientMap");
        var squashed = Squash(method.ToString());

        Assert.That(squashed, Does.Contain("foreach(varmapinFind.Maps)"));
        Assert.That(squashed, Does.Contain("MapRouting.IsColonyMap(map)&&MapRouting.OwnerOf(map)==recipient"));
        Assert.That(squashed, Does.Contain("returnmap;"));
    }

    // ---- Task 5: the give command, the accept refusal, the saved table ----

    private const string HandOffFile = "Factions/QuestHandOff.cs";
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";
    private const string OwnersFile = "Factions/QuestOwners.cs";
    private const string AsyncQuestFile = "AsyncTime/MultiplayerAsyncQuest.cs";

    private static int IndexAfter(string text, string token, int from)
    {
        var at = text.IndexOf(token, from, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), $"{token} after position {from}");
        return at;
    }

    [Test]
    public void SyncMethodsRegistersGiveAndCancelsANullArgument()
    {
        var init = Squash(ClientSource.Method("Syncing/Game/SyncMethods.cs", "SyncMethods", "Init").ToString());

        Assert.That(init, Does.Contain(
            "SyncMethod.Register(typeof(QuestHandOff),nameof(QuestHandOff.Give)).RefusedForSitters().CancelIfAnyArgNull();"));
    }

    [Test]
    public void GiveChecksTheIssuerThenTheRuleThenChangesStateInTheDesignedOrder()
    {
        var give = Squash(ClientSource.Method(HandOffFile, "QuestHandOff", "Give").ToString());

        var at = IndexAfter(give, "SessionIssuer.Allows(", 0);
        at = IndexAfter(give, "QuestHandOffRule.Check(", at);
        at = IndexAfter(give, "QuestHandOffFactsReader.RecipientMap(", at);
        at = IndexAfter(give, "MultiplayerAsyncQuest.TryGetCachedQuestMap(", at); // the old clock, before any change
        at = IndexAfter(give, "Retarget(part,map.Parent)", at); // the map parent of each retargetable part
        at = IndexAfter(give, "owners.Set(quest.id,to.loadID)", at); // the owner record
        at = IndexAfter(give, "handOffs.Set(quest.id,giver.loadID)", at);
        at = IndexAfter(give, "MultiplayerAsyncQuest.RebaseStamps(", at);
        at = IndexAfter(give, "MultiplayerAsyncQuest.RecacheInManagerOrder(", at);
        IndexAfter(give, "SendLetter(quest,giver,to)", at);

        // The retarget sets the map parent and clears the cell, and the letter is made under the recipient's context.
        var retarget = Squash(ClientSource.Method(HandOffFile, "QuestHandOff", "Retarget").ToString());
        Assert.That(retarget, Does.Contain("GetField(\"mapParent\")?.SetValue(part,mapParent)"));
        var send = Squash(ClientSource.Method(HandOffFile, "QuestHandOff", "SendLetter").ToString());
        IndexAfter(send, "ReceiveLetter(", IndexAfter(send, "FactionContext.Push(to,force:true)", 0));
    }

    [Test]
    public void GivePopsTheLetterFactionInAFinally()
    {
        var method = ClientSource.Method(HandOffFile, "QuestHandOff", "SendLetter");
        var tries = method.DescendantNodes().OfType<TryStatementSyntax>().ToList();

        var letterTry = tries.Single(t => Squash(t.Block.ToString()).Contains("ReceiveLetter("));
        Assert.That(letterTry.Finally, Is.Not.Null);
        Assert.That(Squash(letterTry.Finally!.ToString()), Does.Contain("FactionContext.Pop()"));
    }

    [Test]
    public void GiveActsAsTheExecutingCommandsFactionAndReadsNothingLocal()
    {
        var code = Code(HandOffFile);

        foreach (var token in new[]
                 {
                     "Rand.", "Find.CurrentMap", "Multiplayer.MapContext", "Faction.OfPlayer", "DateTime", "Time.time",
                     "Time.realtime", "Find.Selector", "Find.CameraDriver", "Multiplayer.RealPlayerFaction",
                     "Multiplayer.username",
                 })
            Assert.That(code, Does.Not.Contain(token), token);

        var give = Squash(ClientSource.Method(HandOffFile, "QuestHandOff", "Give").ToString());
        Assert.That(give, Does.Contain("SessionIssuer.ExecutingFaction"));
        Assert.That(give, Does.Contain("Multiplayer.ExecutingCmds"));
    }

    [Test]
    public void GiveClearsTheCellThatAimsAtTheOldMap()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(HandOffFile)));

        Assert.That(all, Does.Contain("\"dropSpot\""));
        Assert.That(all, Does.Contain("\"spawnNear\""));
        Assert.That(all, Does.Contain("IntVec3.Invalid"));
    }

    [Test]
    public void TheWorldCompSavesTheHandOffTableAfterTheAnsweredLetters()
    {
        var fields = ClientSource.Root(WorldCompFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "questHandOffs")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(fields[0].Declaration.Type.ToString(), Is.EqualTo("QuestHandOffComp"));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Not.Null, "a new world has the comp");

        var calls = ClientSource.Calls(ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "questHandOffs.Expose"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("questHandOffs.Expose"), Is.GreaterThan(calls.IndexOf("ExposeAnsweredLetters")));

        // One value list under "questHandOffs", written in Saving and read in LoadingVars only, as QuestOwnerComp does.
        var expose = ClientSource.Method(HandOffFile, "QuestHandOffComp", "Expose");
        var guard = (IfStatementSyntax)expose.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));
        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Collections.Look").ToList();
        Assert.That(looks, Has.Count.EqualTo(1));
        Assert.That(looks[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "refsaved", "\"questHandOffs\"", "LookMode.Value" }));
        Assert.That(Squash(expose.ToString()), Does.Contain("Table=QuestHandOffTable.FromSaved(saved)"));
        Assert.That(Squash(expose.ToString()), Does.Contain("saved=Table.ToSaved()"));
    }

    [Test]
    public void TheTableLosesAQuestThatLeavesTheManagerAndOrphansAtLoad()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(HandOffFile)));

        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(QuestManager),nameof(QuestManager.Remove))]"));
        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(Game),nameof(Game.FinalizeInit))]"));

        var drop = ClientSource.Method(HandOffFile, "QuestHandOff", "DropOrphans");
        Assert.That(ClientSource.Calls(drop).Select(Squash), Does.Contain("table.DropWhere"));
        Assert.That(Squash(drop.ToString()), Does.Contain("Find.QuestManager.QuestsListForReading"));
    }

    [Test]
    public void TheAcceptPrefixReturnsABoolAndRefusesInTheCommandPathOnly()
    {
        var prefix = ClientSource.Method(OwnersFile, "StampQuestOwnerOnAccept", "Prefix");
        Assert.That(prefix.ReturnType.ToString(), Is.EqualTo("bool"));
        Assert.That(Squash(prefix.ToString()), Does.Contain("QuestHandOff.RefusesAccept(__instance)"));
        Assert.That(Squash(prefix.ToString()), Does.Contain("QuestOwners.StampAtAccept(__instance)"));

        var refuses = Squash(ClientSource.Method(HandOffFile, "QuestHandOff", "RefusesAccept").ToString());
        Assert.That(refuses, Does.Contain("Multiplayer.ShouldSync"));
        Assert.That(refuses, Does.Contain("Multiplayer.ExecutingCmds"));
        Assert.That(refuses, Does.Contain("table.Contains(quest.id)"));
        Assert.That(refuses, Does.Contain("SessionIssuer.executingFactionId"));
        Assert.That(refuses, Does.Contain("QuestHandOffTexts.AcceptRefusal"));
    }

    // ---- Task 6: the button and the window in the Quests tab (interface only) ----

    private const string UiFile = "Factions/QuestHandOffUI.cs";

    [Test]
    public void TheUiFileIsInterfaceOnly() => InterfaceOnly.AssertClean(UiFile);

    [Test]
    public void TheUiFileCallsTheSyncedGiveOnceAndTheSameRuleAsTheCommand()
    {
        var code = Code(UiFile);

        Assert.That(Regex.Matches(code, @"QuestHandOff\.Give\(").Count, Is.EqualTo(1));
        Assert.That(code, Does.Contain("QuestHandOffFactsReader.Read("));
        Assert.That(code, Does.Contain("QuestHandOffRule.Check("));
        Assert.That(code, Does.Contain("QuestHandOff.TableOrNull()"));
    }

    [Test]
    public void TheUiFileUsesOnlyTheHandOffTexts()
    {
        var code = Code(UiFile);

        Assert.That(code, Does.Not.Contain(".Translate("));
        Assert.That(Regex.Matches(code, "\"[^\"]+\"").Select(m => m.Value), Is.Empty,
            "a string literal in the UI file; player texts belong in QuestHandOffTexts");

        foreach (var text in new[]
                 {
                     "Button", "WindowTitle", "GiveButton", "ButtonTooltip", "RowTooltip", "AcceptRefusal",
                 })
            Assert.That(code, Does.Contain("QuestHandOffTexts." + text), text);
    }

    [Test]
    public void TheUiFilePatchesTheQuestsTabAtTheRowTheAcceptButtonAndTheAcceptClick()
    {
        var all = Squash(File.ReadAllText(ClientSource.File(UiFile)));

        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(MainTabWindow_Quests),nameof(MainTabWindow_Quests.DoAcceptButton))]"));
        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(MainTabWindow_Quests),nameof(MainTabWindow_Quests.DoRow))]"));
        Assert.That(all, Does.Contain("[HarmonyPatch(typeof(MainTabWindow_Quests),nameof(MainTabWindow_Quests.AcceptQuestByInterface))]"));
    }

    [Test]
    public void TheButtonShowsOnlyForTheOwnerOfAnOpenOfferInAMultifactionGame()
    {
        var show = Squash(ClientSource.Method(UiFile, "QuestHandOffUI", "CanOffer").ToString());

        Assert.That(show, Does.Contain("QuestOwners.OwnerOf(quest)"));
        Assert.That(show, Does.Contain("Multiplayer.RealPlayerFaction.loadID"));
        Assert.That(show, Does.Contain("QuestState.NotYetAccepted"));
        Assert.That(show, Does.Contain("Multiplayer.Client"));
    }

    [Test]
    public void TheWindowTellsThatASiteStaysWhereItWasPlaced()
    {
        var code = Code(UiFile);

        Assert.That(code, Does.Contain("QuestHandOffTexts.SiteNote"));
        Assert.That(code, Does.Contain("QuestHandOffFactsReader.HasSite("));
        Assert.That(Squash(File.ReadAllText(ClientSource.File(FactsFile))), Does.Contain("PartKind.FreeTargets"));
    }

    [Test]
    public void TheWindowListsTheOtherRealColoniesAndGivesThroughTheSyncedEntry()
    {
        var window = Squash(File.ReadAllText(ClientSource.File(UiFile)));

        Assert.That(window, Does.Contain("PlayerFactions.AllReal()"));
        Assert.That(window, Does.Contain("faction!=local"));
        Assert.That(window, Does.Contain("QuestHandOff.Give(quest,faction)"));
    }

    [Test]
    public void TheAcceptClickOfAHandedOfferIsRefusedForANonOwnerOnTheInterface()
    {
        var refused = Squash(ClientSource.Method(UiFile, "QuestHandOffUI", "AcceptRefusedFor").ToString());

        Assert.That(refused, Does.Contain("table.GiverOf(quest.id)"));
        Assert.That(refused, Does.Contain("QuestOwners.OwnerOf(quest)"));
        Assert.That(refused, Does.Contain("Multiplayer.RealPlayerFaction.loadID"));
        Assert.That(refused, Does.Contain("QuestHandOffTexts.AcceptRefusal"));
    }

    [Test]
    public void TheCacheIsPutBackInManagerOrderAfterAHandOff()
    {
        var recache = Squash(ClientSource.Method(AsyncQuestFile, "MultiplayerAsyncQuest", "RecacheInManagerOrder").ToString());

        Assert.That(recache, Does.Contain("TryRemoveCachedQuest(quest)"));
        Assert.That(recache, Does.Contain("CacheQuest(quest)"));
        Assert.That(recache, Does.Contain("QuestCacheOrder.Sorted("));
        Assert.That(recache, Does.Contain("Find.QuestManager.QuestsListForReading"));
        Assert.That(recache.IndexOf("CacheQuest(quest)", StringComparison.Ordinal),
            Is.LessThan(recache.IndexOf("QuestCacheOrder.Sorted(", StringComparison.Ordinal)));
    }
}
