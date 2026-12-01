using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;

namespace Tests;

/// <summary>
/// W3 (spec 6.4, 6.6): each quest records its colony. The table maps a quest id to a faction id and saves its pairs in
/// quest id order; the rules pick the owner at generation and at the accept command. Factions: A 16, the spectator 17,
/// B 18. The wiring tests read the client's patches and the world comp through their syntax.
/// </summary>
[TestFixture]
public class QuestOwnersTest
{
    private const string OwnersFile = "Factions/QuestOwners.cs";
    private const string WorldCompFile = "Comp/World/MultiplayerWorldComp.cs";
    private const string RoutingFile = "Factions/ArchiveRouting.cs";

    private static readonly int[] Real = [16, 18];

    // ---- The table ----

    [Test]
    public void Table_SetGetRemove()
    {
        var table = new QuestOwnerTable();
        table.Set(9, 16);
        table.Set(9, 18);
        table.Set(3, 16);

        Assert.That(table.Count, Is.EqualTo(2));
        Assert.That(table.OwnerOf(9), Is.EqualTo(18));
        Assert.That(table.OwnerOf(4), Is.Null);
        Assert.That(table.Remove(9), Is.True);
        Assert.That(table.Remove(9), Is.False);
        Assert.That(table.OwnerOf(9), Is.Null);
        Assert.That(table.Count, Is.EqualTo(1));
    }

    [Test]
    public void Table_SavesPairsInQuestIdOrder()
    {
        var table = new QuestOwnerTable();
        table.Set(9, 16);
        table.Set(3, 18);

        Assert.That(table.ToSaved(), Is.EqualTo(new[] { 3, 18, 9, 16 }));

        var loaded = QuestOwnerTable.FromSaved(table.ToSaved());
        Assert.That(loaded.Count, Is.EqualTo(2));
        Assert.That(loaded.OwnerOf(3), Is.EqualTo(18));
        Assert.That(loaded.OwnerOf(9), Is.EqualTo(16));
    }

    [Test]
    public void Table_ASaveWithoutTheNodeIsEmpty()
    {
        Assert.That(QuestOwnerTable.FromSaved(null).Count, Is.EqualTo(0));
        Assert.That(QuestOwnerTable.FromSaved(new List<int>()).Count, Is.EqualTo(0));
    }

    [Test]
    public void Table_AnOddTailIsIgnored()
    {
        var table = QuestOwnerTable.FromSaved(new List<int> { 3, 18, 9 });

        Assert.That(table.Count, Is.EqualTo(1));
        Assert.That(table.OwnerOf(3), Is.EqualTo(18));
        Assert.That(table.OwnerOf(9), Is.Null);
    }

    [Test]
    public void Table_DropWhere()
    {
        var table = new QuestOwnerTable();
        table.Set(1, 16);
        table.Set(2, 18);
        table.Set(3, 16);

        table.DropWhere(id => id != 2);

        Assert.That(table.ToSaved(), Is.EqualTo(new[] { 2, 18 }));
    }

    // ---- The rules ----

    [Test]
    public void AtGeneration_TheRealContextWins()
    {
        Assert.That(QuestOwnerRule.AtGeneration(16, new int?[] { 18 }, Real), Is.EqualTo(16));
    }

    [Test]
    public void AtGeneration_TheSpectatorContextTakesTheFirstMapParentOwner()
    {
        Assert.That(QuestOwnerRule.AtGeneration(17, new int?[] { null, 18, 16 }, Real), Is.EqualTo(18));
    }

    [Test]
    public void AtGeneration_NothingIsPublic()
    {
        Assert.That(QuestOwnerRule.AtGeneration(17, new int?[] { null }, Real), Is.Null);
        Assert.That(QuestOwnerRule.AtGeneration(null, new int?[0], Real), Is.Null);
    }

    [Test]
    public void AtGeneration_AnOwnerOutsideTheRealSetCountsForNothing()
    {
        Assert.That(QuestOwnerRule.AtGeneration(17, new int?[] { 17, 30, 16 }, Real), Is.EqualTo(16));
    }

    [Test]
    public void AtAccept_APublicQuestBecomesTheAcceptersColony()
    {
        Assert.That(QuestOwnerRule.AtAccept(null, 16, Real), Is.EqualTo(16));
    }

    [Test]
    public void AtAccept_AnOwnedQuestKeepsItsOwner()
    {
        Assert.That(QuestOwnerRule.AtAccept(18, 16, Real), Is.Null);
    }

    [Test]
    public void AtAccept_TheSpectatorAcceptsNothing()
    {
        Assert.That(QuestOwnerRule.AtAccept(null, 17, Real), Is.Null);
        Assert.That(QuestOwnerRule.AtAccept(null, null, Real), Is.Null);
    }

    // ---- Wiring (syntax) ----

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static ClassDeclarationSyntax PatchClass(string name) =>
        ClientSource.Root(OwnersFile).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == name);

    private static List<string> Attributes(ClassDeclarationSyntax type) =>
        type.AttributeLists.SelectMany(l => l.Attributes).Select(a => Squash(a.ToString())).ToList();

    private static List<string> Conditions(SyntaxNode node) =>
        node.DescendantNodes().OfType<IfStatementSyntax>().Select(i => Squash(i.Condition.ToString())).ToList();

    [Test]
    public void GenerationStamp_RunsOnlyInTicksAndCommands()
    {
        Assert.That(Attributes(PatchClass("StampQuestOwnerOnGeneration")),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(QuestGen),nameof(QuestGen.Generate))" }));
        var postfix = ClientSource.Method(OwnersFile, "StampQuestOwnerOnGeneration", "Postfix");
        Assert.That(postfix.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "Quest __result" }));
        Assert.That(ClientSource.Calls(postfix), Is.EqualTo(new[] { "QuestOwners.StampAtGeneration" }));

        var stamp = ClientSource.Method(OwnersFile, "QuestOwners", "StampAtGeneration");
        var guard = (IfStatementSyntax)stamp.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()), Does.Contain("Multiplayer.Client==null"));
        Assert.That(Squash(guard.Condition.ToString()), Does.Contain("!Multifaction"));
        Assert.That(Squash(guard.Condition.ToString()), Does.Contain("!FactionAddContext.InTickOrCommand"));
        Assert.That(guard.Statement, Is.InstanceOf<ReturnStatementSyntax>());

        var rule = ClientSource.Calls(stamp).Select(Squash).ToList();
        Assert.That(rule, Does.Contain("QuestOwnerRule.AtGeneration"));
        Assert.That(rule, Does.Contain("table.Set"));
        Assert.That(stamp.ToString(), Does.Not.Contain("IsPlayerHome"));

        // A map parent's owner: its faction when real, else the routing owner of its map.
        var parentOwner = ClientSource.Method(OwnersFile, "QuestOwners", "OwnerOfMapParent");
        Assert.That(ClientSource.Calls(parentOwner), Is.EqualTo(new[] { "PlayerFactions.IsReal", "MapRouting.OwnerOf" }));
        Assert.That(parentOwner.ToString(), Does.Not.Contain("IsPlayerHome"));
        var parts = ClientSource.Method(OwnersFile, "QuestOwners", "MapParentOwnersOf");
        Assert.That(Squash(parts.ToString()), Does.Contain("MultiplayerAsyncQuest.questPartsToCheck.Contains(part.GetType())"));
        Assert.That(Squash(parts.ToString()), Does.Contain("GetField(\"mapParent\")"));
    }

    [Test]
    public void AcceptStamp_SkipsTheClickAndNeedsACommand()
    {
        var prefix = ClientSource.Method(OwnersFile, "StampQuestOwnerOnAccept", "Prefix");
        Assert.That(prefix.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "Quest __instance" }));
        // G5: the prefix first asks whether a handed offer is refused to this colony, then stamps.
        Assert.That(ClientSource.Calls(prefix),
            Is.EqualTo(new[] { "QuestHandOff.RefusesAccept", "QuestOwners.StampAtAccept" }));

        var stamp = ClientSource.Method(OwnersFile, "QuestOwners", "StampAtAccept");
        var statements = stamp.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements[0], Is.EqualTo("if(Multiplayer.Client==null)return;"));
        Assert.That(statements[1], Is.EqualTo("if(Multiplayer.ShouldSync)return;"));

        var guard = Squash(((IfStatementSyntax)stamp.Body.Statements[2]).Condition.ToString());
        Assert.That(guard, Does.Contain("!Multifaction"));
        Assert.That(guard, Does.Contain("!Multiplayer.ExecutingCmds"));
        Assert.That(guard, Does.Contain("quest.State!=QuestState.NotYetAccepted"));

        var calls = ClientSource.Calls(stamp).Select(Squash).ToList();
        Assert.That(calls, Does.Contain("QuestOwnerRule.AtAccept"));
        Assert.That(calls.IndexOf("table.Set"), Is.GreaterThan(calls.IndexOf("QuestOwnerRule.AtAccept")));
    }

    // SetContextForAccept's prefix pushes the cached map's faction (AsyncTimeComp.PreContext), which replaces the
    // command's faction in Faction.OfPlayer. The stamp reads the accepter's faction, so it runs first.
    [Test]
    public void AcceptStamp_RunsBeforeTheQuestsMapContext()
    {
        Assert.That(Attributes(PatchClass("StampQuestOwnerOnAccept")),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(Quest),nameof(Quest.Accept))", "HarmonyPriority(Priority.First)" }));

        var context = ClientSource.Root("AsyncTime/MultiplayerAsyncQuest.cs").DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "SetContextForAccept");
        Assert.That(Attributes(context), Is.EqualTo(new[] { "HarmonyPatch(typeof(Quest),nameof(Quest.Accept))" }),
            "SetContextForAccept keeps the default priority");
    }

    [Test]
    public void RemoveAndLoad_DropEntries()
    {
        Assert.That(Attributes(PatchClass("DropQuestOwnerOnRemove")),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(QuestManager),nameof(QuestManager.Remove))" }));
        var remove = ClientSource.Method(OwnersFile, "DropQuestOwnerOnRemove", "Postfix");
        Assert.That(remove.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "Quest quest" }));
        Assert.That(ClientSource.Calls(remove), Is.EqualTo(new[] { "QuestOwners.Drop" }));
        Assert.That(ClientSource.Calls(ClientSource.Method(OwnersFile, "QuestOwners", "Drop")).Select(Squash),
            Does.Contain("table.Remove"));

        Assert.That(Attributes(PatchClass("DropOrphanQuestOwnersOnLoad")),
            Is.EqualTo(new[] { "HarmonyPatch(typeof(Game),nameof(Game.FinalizeInit))" }));
        var load = ClientSource.Method(OwnersFile, "DropOrphanQuestOwnersOnLoad", "Postfix");
        Assert.That(ClientSource.Calls(load), Is.EqualTo(new[] { "QuestOwners.DropOrphans" }));
        var drop = ClientSource.Method(OwnersFile, "QuestOwners", "DropOrphans");
        Assert.That(ClientSource.Calls(drop).Select(Squash), Does.Contain("table.DropWhere"));
        Assert.That(Squash(drop.ToString()), Does.Contain("Find.QuestManager.QuestsListForReading"));

        foreach (var method in new[] { "Drop", "DropOrphans" })
            Assert.That(Conditions(ClientSource.Method(OwnersFile, "QuestOwners", method)),
                Has.Some.Contains("Multiplayer.Client==null"), method);
    }

    [Test]
    public void WorldComp_SavesTheTableBesideTheVisitLinks()
    {
        var fields = ClientSource.Root(WorldCompFile).DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "questOwners")).ToList();
        Assert.That(fields, Has.Count.EqualTo(1));
        Assert.That(fields[0].Declaration.Type.ToString(), Is.EqualTo("QuestOwnerComp"));
        Assert.That(fields[0].Declaration.Variables.Single().Initializer, Is.Not.Null, "a new world has the comp");

        var calls = ClientSource.Calls(ClientSource.Method(WorldCompFile, "MultiplayerWorldComp", "ExposeData"))
            .Select(Squash).ToList();
        Assert.That(calls.Count(c => c == "questOwners.Expose"), Is.EqualTo(1));
        Assert.That(calls.IndexOf("questOwners.Expose"), Is.EqualTo(calls.IndexOf("visitLinks.Expose") + 1));

        // The comp saves one value list under "questOwners" in Saving and reads it in LoadingVars only.
        var expose = ClientSource.Method(OwnersFile, "QuestOwnerComp", "Expose");
        var guard = (IfStatementSyntax)expose.Body!.Statements.First();
        Assert.That(Squash(guard.Condition.ToString()),
            Is.EqualTo("Scribe.mode!=LoadSaveMode.Saving&&Scribe.mode!=LoadSaveMode.LoadingVars"));
        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Collections.Look").ToList();
        Assert.That(looks, Has.Count.EqualTo(1));
        Assert.That(looks[0].ArgumentList.Arguments.Select(a => Squash(a.ToString())),
            Is.EqualTo(new[] { "refsaved", "\"questOwners\"", "LookMode.Value" }));
        Assert.That(Conditions(expose), Does.Contain("Scribe.mode==LoadSaveMode.Saving"));
        Assert.That(Conditions(expose), Does.Contain("Scribe.mode==LoadSaveMode.LoadingVars"));
        Assert.That(Squash(expose.ToString()), Does.Contain("Table=QuestOwnerTable.FromSaved(saved)"));
        Assert.That(Squash(expose.ToString()), Does.Contain("saved=Table.ToSaved()"));
    }

    [Test]
    public void QuestFacts_ReadTheOwnerRecord()
    {
        var facts = ClientSource.Method(RoutingFile, "ArchiveRouting", "QuestFactsOf");
        var creation = facts.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Single(o => o.Type.ToString() == "QuestFacts");

        Assert.That(Squash(creation.ArgumentList!.Arguments[2].ToString()), Is.EqualTo("QuestOwners.OwnerOf(quest)"));
    }

    [Test]
    public void QuestPartsToCheck_IsInternal()
    {
        var field = ClientSource.Root("AsyncTime/MultiplayerAsyncQuest.cs").DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "questPartsToCheck"));

        Assert.That(field.Modifiers.Select(m => m.Text), Is.EqualTo(new[] { "internal", "static", "readonly" }));
    }

    // ---- OD2-QUEST-1: the colony of a quest for the important quest gate ----

    // The gate runs inside the storyteller tick, where QuestPartsListForReadingPatch drops other maps' threat generator
    // parts from PartsListForReading. A quest's colony must not depend on which map's storyteller asks.
    [Test]
    public void ColonyOf_ReadsThePartsFieldNotTheFilteredList()
    {
        var colonyOf = ClientSource.Method(OwnersFile, "QuestOwners", "ColonyOf");

        Assert.That(Squash(colonyOf.ToString()), Does.Contain("quest.parts"));
        Assert.That(colonyOf.ToString(), Does.Not.Contain("PartsListForReading"));

        var calls = ClientSource.Calls(colonyOf);
        Assert.That(calls, Does.Contain("QuestGatingRule.ColonyOf"));
        Assert.That(calls, Does.Contain("OwnerOf"));
        Assert.That(calls, Does.Contain("MapParentOwnersOf"));
        Assert.That(calls, Does.Contain("SpawnPawnFactions"));
        Assert.That(calls, Does.Contain("RealIds"));
    }

    [Test]
    public void ColonyOf_IsNullWithoutAMultifactionClient()
    {
        var colonyOf = ClientSource.Method(OwnersFile, "QuestOwners", "ColonyOf");
        var first = colonyOf.Body!.Statements.First() as IfStatementSyntax;

        Assert.That(first, Is.Not.Null);
        Assert.That(Squash(first!.Condition.ToString()), Is.EqualTo("quest==null||Multiplayer.Client==null||!Multifaction"));
        Assert.That(Squash(first.Statement.ToString()), Is.EqualTo("returnnull;"));
    }

    [Test]
    public void TheStamp_StillReadsTheListedParts()
    {
        var stamp = ClientSource.Method(OwnersFile, "QuestOwners", "StampAtGeneration");

        Assert.That(Squash(stamp.ToString()), Does.Contain("MapParentOwnersOf(quest.PartsListForReading)"));
    }

    [Test]
    public void SpawnPawnFactions_ReadTheSpawnPartsPawnInPartOrder()
    {
        var spawn = Squash(ClientSource.Method(OwnersFile, "QuestOwners", "SpawnPawnFactions").ToString());

        Assert.That(spawn, Does.Contain("isQuestPart_SpawnThing"));
        Assert.That(spawn, Does.Contain("mapParentOfPawn?.Faction?.loadID"));
    }

    // HELD-d: the W3 stamp reads the same part list as the cache, through the mapParent field, so the three new types
    // reach the owner record too.
    [Test]
    public void TheStamp_ReadsTheHeldDParts()
    {
        var parts = Squash(ClientSource.Method(OwnersFile, "QuestOwners", "MapParentOwnersOf").ToString());

        Assert.That(parts, Does.Contain("MultiplayerAsyncQuest.questPartsToCheck.Contains(part.GetType())"));
        Assert.That(parts, Does.Contain("GetField(\"mapParent\")"));
        Assert.That(parts, Does.Not.Contain("PartMapParent"));
    }
}
