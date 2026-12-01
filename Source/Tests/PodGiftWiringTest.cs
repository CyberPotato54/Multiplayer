using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

/// <summary>
/// S9: the gift by pod, read as syntax. The arrival action that carries the sender and the note, the letter it makes,
/// the launch prefixes and the note window cannot be run by a test, so the wiring is pinned here.
/// </summary>
[TestFixture]
public class PodGiftWiringTest
{
    private const string ArrivalFile = "Persistent/PodGiftArrival.cs";
    private const string PatchFile = "Persistent/PodGiftPatches.cs";
    private const string WindowFile = "Persistent/Dialog_GiftNote.cs";

    private static string Squash(string text) => Regex.Replace(text, @"\s+", "");

    private static string Code(string relativePath)
    {
        var text = File.ReadAllText(ClientSource.File(relativePath));
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(text, @"//[^\n]*", "");
    }

    private static int IndexAfter(string text, string token, int from)
    {
        var at = text.IndexOf(token, from, StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThanOrEqualTo(0), $"{token} after position {from}");
        return at;
    }

    // ---- Task 9: the arrival action and the letter ----

    [Test]
    public void TheArrivalActionDerivesFromTheLandAction()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(ArrivalFile)));

        Assert.That(text, Does.Contain("classTransportersArrivalAction_LandWithNote:TransportersArrivalAction_LandInSpecificCell"));
        // Scribe_Deep builds it with no arguments.
        Assert.That(text, Does.Contain("publicTransportersArrivalAction_LandWithNote(){}"));
    }

    [Test]
    public void ExposeDataSavesTheSenderAndTheNoteAndCallsTheBase()
    {
        var expose = ClientSource.Method(ArrivalFile, "TransportersArrivalAction_LandWithNote", "ExposeData");
        var squashed = Squash(expose.ToString());

        Assert.That(squashed, Does.Contain("base.ExposeData();"));
        var looks = expose.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => Squash(i.Expression.ToString()) == "Scribe_Values.Look").ToList();
        Assert.That(looks.Select(l => Squash(l.ArgumentList.Arguments[1].ToString())),
            Is.EquivalentTo(new[] { "\"senderFactionId\"", "\"note\"" }));
    }

    [Test]
    public void ArrivedReadsTheContentsThenLandsThenSendsTheLetter()
    {
        var arrived = Squash(ClientSource.Method(ArrivalFile, "TransportersArrivalAction_LandWithNote", "Arrived").ToString());

        // The landing empties the pods, so the contents are read first; the landing itself is the base's, unchanged.
        var at = IndexAfter(arrived, "GiftLetter.Snapshot(", 0);
        at = IndexAfter(arrived, "base.Arrived(", at);
        IndexAfter(arrived, "GiftLetter.Send(", at);
    }

    [Test]
    public void TheLetterIsMadeUnderTheRecipientsFactionAndPoppedInAFinally()
    {
        var send = ClientSource.Method(ArrivalFile, "GiftLetter", "Send");
        var squashed = Squash(send.ToString());

        Assert.That(squashed, Does.Contain("FactionContext.Push(recipient,force:true)"));
        Assert.That(squashed, Does.Contain("MapRouting.OwnerOf("));
        Assert.That(squashed, Does.Contain("GiftNoteRule.Clean("));
        Assert.That(squashed, Does.Contain("LetterMaker.MakeLetter("));
        var letterTry = send.DescendantNodes().OfType<TryStatementSyntax>().Single();
        Assert.That(letterTry.Finally, Is.Not.Null);
        Assert.That(Squash(letterTry.Finally!.ToString()), Does.Contain("FactionContext.Pop()"));
        Assert.That(squashed.IndexOf("FactionContext.Push", StringComparison.Ordinal),
            Is.LessThan(squashed.IndexOf("ReceiveLetter(", StringComparison.Ordinal)));
    }

    [Test]
    public void TheLetterReturnsForNoOwnerTheSenderItselfAndAGoneSender()
    {
        var send = Squash(ClientSource.Method(ArrivalFile, "GiftLetter", "Send").ToString());

        Assert.That(send, Does.Contain("recipient==null"));
        Assert.That(send, Does.Contain("sender==null||sender==recipient"));
    }

    [Test]
    public void TheArrivalFileReadsNothingLocal()
    {
        var code = Code(ArrivalFile);

        foreach (var token in new[]
                 {
                     "Rand.", "Find.CurrentMap", "Multiplayer.MapContext", "Prefs", "Faction.OfPlayer", "DateTime",
                     "Multiplayer.username", "Multiplayer.RealPlayerFaction",
                 })
            Assert.That(code, Does.Not.Contain(token), token);
    }

    // ---- Task 10: the launch prefixes and the note window ----

    [Test]
    public void BothPrefixesPatchTryLaunchAtTheFirstPriority()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(PatchFile)));

        Assert.That(Regex.Matches(text, @"\[HarmonyPatch\(typeof\(CompLaunchable\),nameof\(CompLaunchable\.TryLaunch\)\)\]").Count,
            Is.EqualTo(2));
        Assert.That(Regex.Matches(text, @"\[HarmonyPriority\(Priority\.First\)\]").Count, Is.EqualTo(3));
    }

    [Test]
    public void TheCommandPrefixChecksTheOwnerThenStampsTheSenderFromTheCommand()
    {
        var prefix = Squash(ClientSource.Method(PatchFile, "GiftLaunchInCommand", "Prefix").ToString());

        // Only in the command path of a multifaction game: a launch in the simulation (a job) is not a command.
        Assert.That(prefix, Does.Contain("Multiplayer.ExecutingCmds"));
        Assert.That(prefix, Does.Contain("Multiplayer.ShouldSync"));
        Assert.That(prefix, Does.Contain("SessionIssuer.Applies"));

        var at = IndexAfter(prefix, "TransporterLoadingOpenRule.Allows(__instance.TransportersInGroup)", 0);
        at = IndexAfter(prefix, "GiftLaunchRule.ForTryLaunch(", at);
        at = IndexAfter(prefix, "SessionIssuer.executingFactionId", at);
        IndexAfter(prefix, "newTransportersArrivalAction_LandWithNote(", at);
        Assert.That(prefix, Does.Contain("ExchangeFactions.CanExchange("));
        Assert.That(prefix, Does.Contain("MapRouting.OwnerOf("));
    }

    [Test]
    public void TheSenderIsNeverTakenFromThePayload()
    {
        var code = Squash(Code(PatchFile));

        // The payload action may be the note subclass; only its note is read. A forged sender is dropped.
        Assert.That(code, Does.Not.Contain("forged.senderFactionId"));
        Assert.That(code, Does.Not.Contain("arrivalAction.senderFactionId"));
        Assert.That(code, Does.Contain("forged?.note"));
    }

    [Test]
    public void ALaunchThatIsNotEligibleBecomesAPlainLandingWithNoSender()
    {
        var prefix = Squash(ClientSource.Method(PatchFile, "GiftLaunchInCommand", "Prefix").ToString());

        // A forged note action aimed at an own map or a map with no colony owner is replaced by the vanilla action.
        Assert.That(prefix, Does.Contain("newTransportersArrivalAction_LandInSpecificCell("));
    }

    [Test]
    public void TheOwnerCheckIsTheSessionRuleWithItsCases()
    {
        var rule = Squash(File.ReadAllText(ClientSource.File("Persistent/TransporterLoadingOpenRule.cs")));

        // A pod of a faction: the sender's own only.
        Assert.That(rule, Does.Contain("SessionIssuer.Allows(parent.Faction,\"Transporterloading\")"));
        // A pod or shuttle with no faction (quest or permit shuttle): a colony that is on its map may load it.
        Assert.That(rule, Does.Contain("FactionOnMap.IsOn(sender,parent.Map)"));
        // No command executing (the simulation) and a single faction game pass.
        Assert.That(rule, Does.Contain("!SessionIssuer.Applies||SessionIssuer.executingFactionId==null"));
        Assert.That(rule, Does.Contain("Transporterloading:refusedasessionwithouttransporters."));
    }

    [Test]
    public void TheInterfacePrefixOpensTheWindowOncePerLaunchForAFriendsMap()
    {
        var prefix = Squash(ClientSource.Method(PatchFile, "GiftLaunchInInterface", "Prefix").ToString());

        Assert.That(prefix.IndexOf("Multiplayer.ShouldSync", StringComparison.Ordinal),
            Is.LessThan(prefix.IndexOf("Dialog_GiftNote.proceeding", StringComparison.Ordinal)));
        Assert.That(prefix, Does.Contain("GetType()!=typeof(TransportersArrivalAction_LandInSpecificCell)"));
        Assert.That(prefix, Does.Contain("owner==local"));
        Assert.That(prefix, Does.Contain("ExchangeFactions.CanExchange(local,owner)"));
        // Only the owner of the pods gets the window; another player meets the game's normal refusal.
        Assert.That(prefix, Does.Contain("TransporterLoadingOpenRule.DisabledReason("));
        Assert.That(prefix.IndexOf("TransporterLoadingOpenRule.DisabledReason(", StringComparison.Ordinal),
            Is.LessThan(prefix.IndexOf("Find.WindowStack.Add(", StringComparison.Ordinal)));
        Assert.That(prefix, Does.Contain("Find.WindowStack.Add(newDialog_GiftNote("));
        Assert.That(prefix, Does.Contain("returnfalse;"));
    }

    [Test]
    public void TheNoteWindowIsInterfaceOnlyAndUsesTheGiftTexts()
    {
        InterfaceOnly.AssertClean(WindowFile);
        var code = Code(WindowFile);

        Assert.That(code, Does.Contain("GiftNoteRule.Clean("));
        Assert.That(code, Does.Contain("GiftTexts.WindowTitle"));
        Assert.That(code, Does.Contain("GiftTexts.SendWithNote"));
        Assert.That(code, Does.Contain("GiftTexts.SendWithoutNote"));
        Assert.That(code, Does.Contain("GiftTexts.Cancel"));
        Assert.That(code, Does.Contain("GiftTexts.Hint"));
        Assert.That(code, Does.Not.Contain(".Translate("));
        Assert.That(Squash(code), Does.Contain("proceeding=true"));
        Assert.That(Squash(code), Does.Contain("finally{proceeding=false;}"));
    }

    [Test]
    public void NoNewSyncMethodIsRegisteredForTheGift()
    {
        Assert.That(File.ReadAllText(ClientSource.File(PatchFile)), Does.Not.Contain("SyncMethod"));
        var registrations = Regex.Matches(File.ReadAllText(ClientSource.File("Syncing/Game/SyncMethods.cs")),
            @"typeof\(CompLaunchable\), nameof\(CompLaunchable\.TryLaunch\)").Count;
        Assert.That(registrations, Is.EqualTo(1));
    }

    [Test]
    public void TheHarnessLaunchesThroughTheWindowsProceedingFlag()
    {
        var pods = File.ReadAllText(ClientSource.File("../HarnessDriver/PodVerbs.cs"));

        Assert.That(pods, Does.Contain("Mp.LaunchPods("));
        var mp = File.ReadAllText(ClientSource.File("../HarnessDriver/Mp.cs"));
        Assert.That(Squash(mp), Does.Contain("Dialog_GiftNote.proceeding=true"));
    }

    // ---- follow-up: the other synced launch paths ----

    [Test]
    public void TheOtherLaunchPathsStripANoteAndCheckTheOwnerInTheCommandPath()
    {
        var text = Squash(File.ReadAllText(ClientSource.File(PatchFile)));

        Assert.That(text, Does.Contain("typeof(CaravanShuttleUtility),nameof(CaravanShuttleUtility.LaunchShuttle)"));
        Assert.That(text, Does.Contain("typeof(ShipJob_Wait),\"Launch\""));
        Assert.That(text, Does.Contain("typeof(RoyalTitlePermitWorker_CallShuttle),nameof(RoyalTitlePermitWorker_CallShuttle.CallShuttleToCaravan)"));
        Assert.That(text, Does.Contain("localFunc:\"Launch\""));

        var prefix = Squash(ClientSource.Method(PatchFile, "GiftLaunchOnOtherPaths", "Prefix").ToString());
        Assert.That(prefix, Does.Contain("Multiplayer.ExecutingCmds"));
        Assert.That(prefix, Does.Contain("Multiplayer.ShouldSync"));
        Assert.That(prefix, Does.Contain("GiftLaunchRule.ForOtherLaunch("));
        var owner = Squash(ClientSource.Method(PatchFile, "GiftLaunchOnOtherPaths", "OwnerAllows").ToString());
        Assert.That(owner, Does.Contain("TransporterLoadingOpenRule.Allows("));
        Assert.That(owner, Does.Contain("SessionIssuer.Allows(caravan.Faction"));
        Assert.That(Regex.Matches(text, @"\[HarmonyPriority\(Priority\.First\)\]").Count, Is.EqualTo(3));
    }

    [Test]
    public void TheCommentOnSendLoadedShuttleIsRight()
    {
        var text = File.ReadAllText(ClientSource.File(PatchFile));

        Assert.That(text, Does.Contain("ForceJob(FlyAway)"));
        Assert.That(text, Does.Not.Contain("only opens the targeter"));
    }

    [Test]
    public void TheAcceptRefusalLogPrintsTheFactionIdWhenTheOwnerIsMissing() =>
        Assert.That(Squash(ClientSource.Method("Factions/QuestHandOff.cs", "QuestHandOff", "RefusesAccept").ToString()),
            Does.Contain("owner.ToString()"));

    [Test]
    public void TheTryLaunchPrefixUsesTheSameRule()
    {
        var prefix = Squash(ClientSource.Method(PatchFile, "GiftLaunchInCommand", "Prefix").ToString());

        Assert.That(prefix, Does.Contain("GiftLaunchRule.ForTryLaunch("));
        Assert.That(prefix, Does.Contain("SessionIssuer.executingFactionId"));
    }
}
