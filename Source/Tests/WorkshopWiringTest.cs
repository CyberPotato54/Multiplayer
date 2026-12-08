using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the fork runs under its
// own package id.
[TestFixture]
public class WorkshopWiringTest
{
    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    [Test]
    public void TheDependencyPatch_IsEarly_OnTheGetter_AndOnlyTurnsAFailIntoAPass()
    {
        var text = File.ReadAllText(ClientSource.File("Patches/ForkDependencyPatch.cs"));
        Assert.That(text, Does.Contain("[EarlyPatch]")
            .And.Contain("nameof(ModDependency.IsSatisfied), MethodType.Getter")
            .And.Contain("if (!__result && ForkIds.SatisfiesDependency(__instance.packageId))"));
    }

    [Test]
    public void TheLoader_StopsBeforeAnyForkCode_WhenUpstreamIsActive()
    {
        var ctor = CSharpSyntaxTree.ParseText(File.ReadAllText(ClientSource.LoaderFile("MultiplayerLoader.cs"))).GetRoot()
            .DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single(c => c.Identifier.Text == "Multiplayer");
        var s = ctor.Body!.Statements.Select(x => Squash(x.ToString())).ToList();
        Assert.That(s[0], Is.EqualTo("instance=this;"));
        // s[1] is the game line check (LineGateTest).
        Assert.That(s[2], Is.EqualTo("if(ForkGuard.UpstreamActive()){ForkGuard.ShowBothActive();return;}"));
        Assert.That(s[3], Is.EqualTo("LoadAssembliesCustom();"));
    }

    [Test]
    public void TheGuard_ReadsOnlyTheTwoConstantsOfCommon()
    {
        var text = File.ReadAllText(ClientSource.LoaderFile("ForkGuard.cs"));
        var used = Regex.Matches(text, @"\b(ForkIds|WorkshopTexts|MpVersion)\.(\w+)").Select(m => m.Value).ToHashSet();
        Assert.That(used, Is.EquivalentTo(new[] { "ForkIds.UpstreamPackageIdLower", "WorkshopTexts.BothActive" }));
    }

    [Test]
    public void InitMultiplayer_CarriesTheSettingsOverBeforeReadingThem_AndOffersTheOldCopysRemoval()
    {
        var s = ClientSource.Method("Multiplayer.cs", "Multiplayer", "InitMultiplayer").Body!.Statements
            .Select(x => Squash(x.ToString())).ToList();
        // T5-a: a failed copy logs a warning.
        var carry = s.FindIndex(x =>
            x.Contains("SettingsCarryOver.Apply(GenFilePaths.ConfigFolderPath,content.FolderName,w=>Log.Warning(w))"));
        var read = s.FindIndex(x => x.StartsWith("settings=MultiplayerLoader.Multiplayer.instance!.GetSettings<MpSettings>()"));
        Assert.That(carry, Is.GreaterThanOrEqualTo(0));
        Assert.That(read, Is.GreaterThan(carry));
        Assert.That(s, Does.Contain("LongEventHandler.ExecuteWhenFinished(OldForkCopy.OfferRemoval);"));
    }

    [Test]
    public void SavedLogins_StayInTheSaveDataFolder() =>
        Assert.That(File.ReadAllText(ClientSource.File("Networking/SavedLogins.cs")),
            Does.Contain("MpUtil.RwDataFile(SavedLoginStore.FileName)"));

    [Test]
    public void TheProtocolWindow_OffersUpdateNow_ForAWorkshopInstallBehindTheServer()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Session/SessionDisconnectInfo.cs")));
        Assert.That(text, Does.Contain(Squash("var serverBuild = WorkshopUpdate.ServerBuildOf(strVersion);"))
            .And.Contain(Squash(
                "if (WorkshopUpdate.OffersUpdate(WorkshopInstall.IsWorkshop, proto, MpVersion.Protocol) && !UpdateNow.SteamLacks.Contains(serverBuild))"))
            // L8: the text names both builds and both protocols.
            .And.Contain(Squash(
                "disconnectInfo.descTranslated = WorkshopUpdate.ProtocolBehindText(strVersion, proto, MpVersion.Version, MpVersion.Protocol);"))
            .And.Not.Contain(Squash("disconnectInfo.descTranslated = WorkshopTexts.Behind;"))
            .And.Contain(Squash("disconnectInfo.specialButtonTranslated = WorkshopTexts.UpdateNowButton;"))
            .And.Contain(Squash("UpdateNow.ActionFor(connect, serverBuild)")));
    }

    [Test]
    public void TheProtocolWindow_ShowsTheLineText_ForAServerOfAnotherLine()
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(ClientSource.File("Session/SessionDisconnectInfo.cs"))).GetRoot();
        var text = Squash(root.ToString());
        Assert.That(text, Does.Contain(Squash("var serverLine = GameLines.LineOf(proto);")));

        var cross = root.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => Squash(i.Condition.ToString()) == Squash("serverLine != null && serverLine != GameLine.Name"));
        var then = Squash(cross.Statement.ToString());
        Assert.That(then, Does.Contain(Squash(
                "disconnectInfo.descTranslated = GameLineTexts.ProtocolAcrossLines(serverLine, GameLine.Name, GameLineTexts.LineOfGameVersion(VersionControl.CurrentVersionString), strVersion, proto, MpVersion.Version, MpVersion.Protocol);")));
        Assert.That(then, Does.Not.Contain("WorkshopTexts.UpdateNowButton").And.Not.Contain("MpWrongVersionUpdateInfo"));

        var other = Squash(cross.Else!.Statement.ToString());
        Assert.That(other, Does.Contain("WorkshopTexts.UpdateNowButton").And.Contain("MpWrongVersionUpdateInfo\""));
        Assert.That(other, Does.Contain("MpWrongVersionUpdateInfoHost"));
    }

    [Test]
    public void TheJoinData_ChecksTheRimWorldLineFirst()
    {
        var handler = ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState", "HandleJoinData");
        var complete = handler.DescendantNodes().OfType<LocalFunctionStatementSyntax>().Single(f => f.Identifier.Text == "Complete");
        var statements = complete.Body!.Statements.ToList();
        Assert.That(Squash(statements[0].ToString()), Is.EqualTo(Squash(
            "var tripwire = GameLineTexts.Tripwire(remoteInfo.remoteRwVersion, VersionControl.CurrentVersionString);")));
        var check = (IfStatementSyntax)statements[1];
        Assert.That(Squash(check.Condition.ToString()), Is.EqualTo("tripwire!=null"));
        var block = Squash(check.Statement.ToString());
        Assert.That(block, Does.Contain("Multiplayer.StopMultiplayerAndClearAllWindows();")
            .And.Contain("Find.WindowStack.Add(newDialog_MessageBox(tripwire,")
            .And.Contain("GameLineTexts.TripwireTitle")
            .And.EndWith("return;}"));
    }

    // Ruling R5b: the join path computes the build order once and takes the Blocked text and Update now (Differs and
    // Blocked) from the one rule in WorkshopUpdate. It names no join text of its own.
    [Test]
    public void TheJoinDataWindow_TakesItsTextAndUpdateNow_FromTheBuildOrder()
    {
        var handler = ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState", "HandleJoinData");
        var statements = handler.Body!.Statements.Select(x => Squash(x.ToString())).ToList();
        Assert.That(statements, Does.Contain(Squash("var order = WorkshopUpdate.OrderOf(serverBuild, MpVersion.Version);"))
            .And.Contain(Squash("var steamLacks = UpdateNow.SteamLacks.Contains(serverBuild);"))
            .And.Contain(Squash(
                "var updateNow = WorkshopUpdate.OffersUpdate(WorkshopInstall.IsWorkshop, verdict, order, steamLacks) ? UpdateNow.ActionFor(connector?.GetConnectionString(), serverBuild) : null;")));

        var text = Squash(handler.ToString());
        Assert.That(text, Does.Contain(Squash(
            "connectAnywayDisabled = verdict == BuildVerdict.Blocked ? WorkshopUpdate.DifferenceText(WorkshopInstall.IsWorkshop, order, steamLacks, remoteInfo.remoteMpVersion, MpVersion.Version) :")));
        Assert.That(text, Does.Not.Contain("WorkshopTexts."));

        var calls = handler.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
        Assert.That(calls.Count(i => i.Expression.ToString() == "WorkshopUpdate.OrderOf"), Is.EqualTo(1));
        var offers = calls.Where(i => i.Expression.ToString() == "WorkshopUpdate.OffersUpdate").ToList();
        Assert.That(offers, Has.Count.EqualTo(1));
        Assert.That(offers[0].ArgumentList.Arguments, Has.Count.EqualTo(4));
        Assert.That(typeof(WorkshopUpdate).GetMethod(nameof(WorkshopUpdate.OffersUpdate),
            new[] { typeof(bool), typeof(BuildVerdict) }), Is.Null, "the old two-argument rule is deleted");
    }

    // The server controls its build text. The join path hands Update now the cleaned text only, and Start cleans
    // whatever it gets, so no caller can put markup or a line break into a window or the pending file.
    [Test]
    public void UpdateNow_GetsTheServerBuildCleaned_AtTheJoinAndInStart()
    {
        var handler = ClientSource.Method("Networking/State/ClientJoiningState.cs", "ClientJoiningState", "HandleJoinData");
        var statements = handler.Body!.Statements.Select(x => Squash(x.ToString())).ToList();
        Assert.That(statements, Does.Contain("varserverBuild=BuildCheck.Clean(remoteInfo.remoteMpVersion);"));
        var actionFor = handler.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "UpdateNow.ActionFor").ToList();
        Assert.That(actionFor, Has.Count.EqualTo(1));
        Assert.That(actionFor[0].ArgumentList.Arguments[1].ToString(), Is.EqualTo("serverBuild"));

        var start = ClientSource.Method("Util/UpdateNow.cs", "UpdateNow", "Start").Body!.Statements;
        Assert.That(Squash(start[0].ToString()), Is.EqualTo("serverBuild=BuildCheck.Clean(serverBuild);"));
        Assert.That(string.Concat(start.Select(x => Squash(x.ToString()))), Does.Contain(
            Squash("new PendingJoin(connect, serverBuild, MpVersion.Version, DateTime.UtcNow)")));
    }

    // T7-c: a failed Steam call logs the whole exception, with its type and stack.
    [Test]
    public void UpdateNow_LogsTheWholeException_WhenSteamThrows()
    {
        var start = ClientSource.Method("Util/UpdateNow.cs", "UpdateNow", "Start").Body!.Statements;
        var steam = start.OfType<TryStatementSyntax>().First();
        Assert.That(ClientSource.Calls(steam.Block), Does.Contain("SteamUGC.DownloadItem"));
        Assert.That(Squash(steam.Catches.Single().Block.ToString()), Is.EqualTo(
            Squash("{ Log.Warning($\"Multiplayer: could not ask Steam to update the mod: {e}\"); }")));

        var idle = (TryStatementSyntax)ClientSource.Method("Util/UpdateNow.cs", "UpdateNow", "SteamIdle").Body!.Statements[0];
        Assert.That(Squash(idle.Catches.Single().Block.ToString()), Does.Contain(
            Squash("Log.Warning($\"Multiplayer: could not read the Workshop item state from Steam: {e}\");")));
    }

    // T8-c: the server controls its build text, so the build row of the join window draws it cleaned.
    [Test]
    public void TheJoinDataWindow_DrawsTheServersBuildCleaned()
    {
        var text = Squash(File.ReadAllText(ClientSource.File("Windows/JoinDataWindow.cs")));
        Assert.That(text, Does.Contain(Squash(
            "Widgets.Label(serverColumn.Down(2 * rowHeight), BuildCheck.Clean(remote.remoteMpVersion));")));
        Assert.That(text, Does.Not.Contain(Squash("Widgets.Label(serverColumn.Down(2 * rowHeight), remote.remoteMpVersion);")));
    }

    [Test]
    public void TheJoinDataWindow_DrawsUpdateNowFirst_OnlyWhenOffered()
    {
        var text = File.ReadAllText(ClientSource.File("Windows/JoinDataWindow.cs"));
        Assert.That(text, Does.Contain("public Action updateNow;")
            .And.Contain("updateNow != null && Widgets.ButtonText(btnUpdate, WorkshopTexts.UpdateNowButton)"));
    }

    [Test]
    public void UpdateNow_AsksSteam_WritesThePendingFile_AndClosesTheGame()
    {
        var calls = ClientSource.Calls(ClientSource.Method("Util/UpdateNow.cs", "UpdateNow", "Start"));
        Assert.That(calls, Does.Contain("SteamUGC.DownloadItem").And.Contain("WorkshopUpdate.WritePending")
            .And.Contain("Find.WindowStack.Add"));
        Assert.That(File.ReadAllText(ClientSource.File("Util/UpdateNow.cs")), Does.Contain("Root.Shutdown"));
    }

    [Test]
    public void TheStart_ReadsThePendingFileOnce_ThenJoinsOrSaysSteamIsNotDone()
    {
        var s = ClientSource.Method("Util/AutoJoinHandler.cs", "AutoJoinHandler", "JoinIfApplicable").Body!.Statements
            .Select(x => Squash(x.ToString())).ToList();
        Assert.That(s[0], Is.EqualTo(Squash(
            "var pending = WorkshopUpdate.TakePending(MpUtil.RwDataFile(WorkshopUpdate.PendingFileName), DateTime.UtcNow);")));
        var body = string.Concat(s);
        // Fix round 1 (ruling R8): the build check moved into WorkshopUpdate.StartAction.
        Assert.That(body, Does.Contain(Squash("WorkshopUpdate.StartAction(pending, MpVersion.Version, UpdateNow.SteamIdle)")));
        Assert.That(body, Does.Contain(Squash("connString = pending.Connect;")));
        Assert.That(File.ReadAllText(ClientSource.File("Util/AutoJoinHandler.cs")), Does.Contain(
            "WorkshopTexts.StillOld(pending.ServerBuild, MpVersion.Version)"));
    }

    // Mod sync's restart keeps its environment variable, and -connect (the arbiter's) comes next. The pending file is
    // read only in the last branch, and a start without one returns there.
    [Test]
    public void TheStart_LetsTheEnvThenTheCommandLineWin_OverThePendingFile()
    {
        var method = ClientSource.Method("Util/AutoJoinHandler.cs", "AutoJoinHandler", "JoinIfApplicable");
        var statements = method.Body!.Statements;
        var chain = statements.OfType<IfStatementSyntax>().First();
        Assert.That(statements.IndexOf(chain), Is.EqualTo(2));
        Assert.That(Squash(chain.Condition.ToString()), Is.EqualTo("GetConnectionStringFromEnv(outvarconnString)"));
        var commandLine = chain.Else?.Statement as IfStatementSyntax;
        Assert.That(commandLine, Is.Not.Null);
        Assert.That(Squash(commandLine!.Condition.ToString()), Is.EqualTo("GetConnectionStringFromCmdLine(outconnString)"));
        var last = commandLine.Else?.Statement as BlockSyntax;
        Assert.That(last, Is.Not.Null);
        var inner = last!.Statements.Select(x => Squash(x.ToString())).ToList();
        Assert.That(inner[0], Is.EqualTo("if(pending==null)return;"));
        Assert.That(inner, Does.Contain("connString=pending.Connect;"));

        var outside = method.Body.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(n => n.Identifier.Text == "pending")
            .Where(n => !statements[0].Span.Contains(n.Span) && !last.Span.Contains(n.Span));
        Assert.That(outside, Is.Empty, "the pending file is read only after the env and the command line");
    }

    // Steam left the build alone and has nothing newer: the start says so once and stops offering Update now for that
    // server build in this session.
    [Test]
    public void TheStart_SaysTheBuildsDiffer_OnceSteamIsIdle_AndStopsOfferingUpdateNow()
    {
        var body = Squash(ClientSource.Method("Util/AutoJoinHandler.cs", "AutoJoinHandler", "JoinIfApplicable").Body!
            .ToString());
        Assert.That(body, Does.Contain(Squash(
            "if (step == StartStep.StillOld) { ShowStillOld(pending); return; }")));
        Assert.That(body, Does.Contain(Squash(
            "if (step == StartStep.Differs) { ShowDiffers(pending); return; }")));

        var differs = ClientSource.Method("Util/AutoJoinHandler.cs", "AutoJoinHandler", "ShowDiffers");
        var text = Squash(differs.ToString());
        Assert.That(text, Does.Contain(Squash("UpdateNow.SteamLacks.Add(pending.ServerBuild);"))
            .And.Contain(Squash("new Dialog_MessageBox(WorkshopTexts.Differs, \"OK\".Translate())"))
            .And.Not.Contain("UpdateNow.Start")
            .And.Not.Contain("UpdateNowButton"));

        var idle = ClientSource.Method("Util/UpdateNow.cs", "UpdateNow", "SteamIdle").Body!.Statements;
        Assert.That(idle, Has.Count.EqualTo(1));
        var guard = idle[0] as TryStatementSyntax;
        Assert.That(guard, Is.Not.Null, "every Steam call sits in one try");
        Assert.That(guard!.Catches.Select(c => c.Declaration?.Type.ToString()), Is.EqualTo(new[] { "Exception" }));
        Assert.That(ClientSource.Calls(guard.Block), Does.Contain("SteamUGC.GetItemState")
            .And.Contain("WorkshopUpdate.ItemIdle"));
        Assert.That(Squash(guard.Catches[0].Block.ToString()), Does.Contain("returnfalse;"));
    }

    [Test]
    public void PrepatcherPrefix_PassesThrough_WhenNoSyncMethodIsRegistered()
    {
        var method = CSharpSyntaxTree.ParseText(File.ReadAllText(ClientSource.LoaderFile("SyncRituals.cs"))).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "PrepatcherPrefix");
        Assert.That(Squash(method.Body!.Statements[0].ToString()), Is.EqualTo(
            "if(index>=syncMethodsWithPrepatches.Count||syncMethodsWithPrepatches[index]isnot{}method)returntrue;"));
    }
}
