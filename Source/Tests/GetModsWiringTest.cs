using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// The client cannot be referenced from this project. These tests read its source and pin how the Get the server's mods
// button, its window and the automatic Sync are wired to the flow in Common.
[TestFixture]
public class GetModsWiringTest
{
    private const string JoinWindow = "Windows/JoinDataWindow.cs";
    private const string SyncWindow = "Windows/ModSyncWindow.cs";
    private const string GetMods = "Windows/GetModsWindow.cs";
    private const string Joining = "Networking/State/ClientJoiningState.cs";

    private static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static string Text(string relativePath) => File.ReadAllText(ClientSource.File(relativePath));

    private static SwitchSectionSyntax Section(IEnumerable<SwitchSectionSyntax> sections, string label) =>
        sections.Single(s => s.Labels.Any(l => l.ToString().Contains(label)));

    [Test]
    public void TheJoinWindow_ChoosesTheModeFromTheVerifiedFlags()
    {
        Assert.That(Text(JoinWindow), Does.Contain("public ServerPlannedModListPacket? planned;")
            .And.Contain("var listMissingWithId = notInstalled.Count(m => m.CanSubscribe);")
            .And.Contain("GetModsOffer.ForJoinWindow(remote.listVerified, listMissingWithId, planned?.verified == true,")
            .And.Contain("plannedMissingWithId)"));

        var method = ClientSource.Method(JoinWindow, "JoinDataWindow", "DrawModList");
        var switches = method.DescendantNodes().OfType<SwitchStatementSyntax>()
            .Where(s => s.Sections.Any(x => x.Labels.Any(l => l.ToString().Contains("GetModsMode.")))).ToList();
        Assert.That(switches, Has.Count.EqualTo(1));
        var sections = switches[0].Sections;

        var today = Section(sections, "GetModsMode.TodaysSubscribe");
        Assert.That(today.ToString(), Does.Contain("SteamUGC.SubscribeItem(new PublishedFileId_t(m.steamId));"));
        Assert.That(today.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(o => o.Type.ToString() == "GetModsWindow"), Is.Empty);

        string SyncAfterOf(string label)
        {
            var created = Section(sections, label).DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Where(o => o.Type.ToString() == "GetModsWindow").ToList();
            Assert.That(created, Has.Count.EqualTo(1), label);
            return created[0].ArgumentList!.Arguments[1].ToString();
        }

        Assert.That(SyncAfterOf("GetModsMode.DownloadThenSync"), Is.EqualTo("true"));
        Assert.That(SyncAfterOf("GetModsMode.DownloadOnly"), Is.EqualTo("false"));

        // The verified list comes from the server's mod list, the planned list from the planned packet.
        var body = Squash(method.ToString());
        Assert.That(body, Does.Contain(Squash(
            "GetModsOffer.Missing(remote.remoteMods.Select(m => new GetModsItem(m.packageId, m.name, m.steamId)), JoinData.IsModInstalledCached)")));
        Assert.That(body, Does.Contain(Squash("GetModsOffer.ItemsOf(planned")));
        // The tab asks the shared rule, which is GetModsOffer.DisabledReason (pinned in MismatchCardTest).
        Assert.That(body, Does.Contain(Squash("MismatchCard.GetDisabledReason(SteamManager.Initialized,")));
    }

    [Test]
    public void ModSyncWindow_AutoStartsOnlyWhenItCanStart()
    {
        Assert.That(Text(SyncWindow), Does.Contain(
            "public ModSyncWindow(RemoteData remote, IConnector connector, Action onBack = null, bool autoStart = false)"));

        var postOpen = Squash(ClientSource.Method(SyncWindow, "ModSyncWindow", "PostOpen").ToString());
        Assert.That(postOpen, Does.Contain(Squash(
            "if (autoStart && ModSyncPlan.CanStart(plan, versionDiffers, remote.remoteMods.Count)) StartSync();")));

        var draw = ClientSource.Method(SyncWindow, "ModSyncWindow", "DoWindowContents");
        Assert.That(Squash(draw.ToString()), Does.Contain(Squash(
            "var canSync = ModSyncPlan.CanStart(plan, versionDiffers, remote.remoteMods.Count) && !Copying;")));
        Assert.That(ClientSource.Calls(draw), Does.Contain("StartSync"));

        var start = ClientSource.Calls(ClientSource.Method(SyncWindow, "ModSyncWindow", "StartSync"));
        Assert.That(start, Does.Contain("ModSyncClient.ClearLeftovers").And.Contain("ModSyncClient.ForgetEntries"));
    }

    [Test]
    public void GetModsWindow_AtDone_RefreshesTheModList_ThenOpensAutoSync()
    {
        var text = Text(GetMods);
        var order = new[]
        {
            "ModLister.RebuildModList();",
            "JoinData.ClearInstalledCache();",
            "ModSyncClient.ForgetEntries();",
            "new ModSyncWindow(remote, connector, null, autoStart: true)"
        };
        var at = order.Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.That(at, Has.All.GreaterThanOrEqualTo(0), string.Join(", ", at));
        Assert.That(at, Is.Ordered.Ascending);
    }

    [Test]
    public void GetModsWindow_ListensForDownloadResults_OfThisGameOnly()
    {
        Assert.That(Text(GetMods), Does.Contain("Callback<DownloadItemResult_t>.Create(")
            .And.Contain("SteamUtils.GetAppID()")
            .And.Contain("flow.OnSteamResult("));
        Assert.That(Squash(ClientSource.Method(GetMods, "GetModsWindow", "PostClose").ToString()),
            Does.Contain("downloadResult?.Dispose();"));
    }

    [Test]
    public void SteamWorkshopPort_AsksForHighPriorityDownloads() =>
        Assert.That(Text(GetMods), Does.Contain("SteamUGC.DownloadItem(new PublishedFileId_t(workshopId), true)")
            .And.Contain("internal sealed class SteamWorkshopPort : IWorkshopPort"));

    [Test]
    public void RemoteData_TakesListVerifiedFromThePacket()
    {
        Assert.That(Text("Networking/JoinData.cs"), Does.Contain("public bool listVerified;"));
        Assert.That(ClientSource.Method("Networking/JoinData.cs", "RemoteData", "FromNet").ToString(),
            Does.Contain("listVerified = packet.listVerified"));
    }

    // Lead ruling for Task 11: the refusal window and the clean-join offer open the window with syncAfter false and no
    // connection, so only syncAfter true needs the remote data and the connector.
    [Test]
    public void GetModsWindow_NeedsTheConnection_OnlyWithSyncAfter()
    {
        Assert.That(Text(GetMods), Does.Contain(
                "public GetModsWindow(IReadOnlyList<GetModsItem> missing, bool syncAfter, RemoteData remote, IConnector connector)")
            .And.Contain("public static void RequestDownloads(IEnumerable<GetModsItem> items)"));

        var ctor = ClientSource.Root(GetMods).DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "GetModsWindow");
        var statements = ctor.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements, Does.Contain(Squash(
            "if (syncAfter && remote == null) throw new ArgumentNullException(nameof(remote));")));
        Assert.That(statements, Does.Contain(Squash(
            "if (syncAfter && connector == null) throw new ArgumentNullException(nameof(connector));")));

        // No other check of remote or connector in the constructor.
        var throws = ctor.Body.DescendantNodes().OfType<IfStatementSyntax>()
            .Where(i => i.Condition.ToString().Contains("remote") || i.Condition.ToString().Contains("connector"));
        Assert.That(throws.Select(i => Squash(i.Condition.ToString())),
            Is.EquivalentTo(new[] { "syncAfter&&remote==null", "syncAfter&&connector==null" }));
    }

    // Anti-goal guard: the window runs Sync only at Done and only for the verified list, from one place.
    [Test]
    public void GetModsWindow_OpensSync_OnlyAtDone_WithSyncAfter()
    {
        var update = ClientSource.Method(GetMods, "GetModsWindow", "WindowUpdate");
        Assert.That(update.Body!.Statements.Select(s => Squash(s.ToString())), Does.Contain(Squash(
            "if (flow.Phase == GetModsPhase.Done && flow.SyncAfter) OpenSync();")));

        var calls = ClientSource.Root(GetMods).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "OpenSync").ToList();
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(calls[0].Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.Text,
            Is.EqualTo("WindowUpdate"));
    }

    [Test]
    public void GetModsWindow_DropsOtherGamesResults_First_AndShowsFriendlyReasons()
    {
        var handler = ClientSource.Method(GetMods, "GetModsWindow", "OnDownloadResult");
        Assert.That(Squash(handler.Body!.Statements[0].ToString()), Is.EqualTo(Squash(
            "if (result.m_unAppID != SteamUtils.GetAppID()) return;")));
        Assert.That(Squash(handler.ToString()), Does.Contain(Squash(
            "GetModsTexts.SteamResult(result.m_eResult.ToString())")));
    }

    // A failed refresh stops the flow with a text instead of closing the window, and nothing syncs.
    [Test]
    public void GetModsWindow_ARefreshThatThrows_StopsWithAText()
    {
        var open = ClientSource.Method(GetMods, "GetModsWindow", "OpenSync");
        var statements = open.Body!.Statements;
        Assert.That(statements, Has.Count.EqualTo(1));
        var guard = statements[0] as TryStatementSyntax;
        Assert.That(guard, Is.Not.Null, "every refresh call sits in one try");
        Assert.That(ClientSource.Calls(guard!.Block), Does.Contain("WorkshopItems.RebuildItemsList")
            .And.Contain("ModLister.RebuildModList").And.Contain("JoinData.ClearInstalledCache")
            .And.Contain("ModSyncClient.ForgetEntries").And.Contain("Close").And.Contain("Find.WindowStack.Add"));
        Assert.That(guard.Catches.Select(c => c.Declaration?.Type.ToString()), Is.EqualTo(new[] { "Exception" }));
        var onThrow = ClientSource.Calls(guard.Catches[0].Block);
        Assert.That(onThrow, Does.Contain("Log.Error").And.Contain("flow.RefreshFailed"));
        Assert.That(onThrow, Does.Not.Contain("Close").And.Not.Contain("Find.WindowStack.Add"));
    }

    // A Steam call that throws reads as busy with no percent, and warns once per item.
    [Test]
    public void SteamWorkshopPort_Reads_SurviveAThrow_AndWarnOncePerItem()
    {
        foreach (var name in new[] { "ItemState", "Percent" })
        {
            var method = ClientSource.Method(GetMods, "SteamWorkshopPort", name);
            var body = method.Body!.Statements;
            Assert.That(body, Has.Count.EqualTo(1), name);
            var guard = body[0] as TryStatementSyntax;
            Assert.That(guard, Is.Not.Null, name);
            Assert.That(guard!.Catches.Select(c => c.Declaration?.Type.ToString()), Is.EqualTo(new[] { "Exception" }));
            var onThrow = Squash(guard.Catches[0].Block.ToString());
            Assert.That(onThrow, Does.Contain("if(warned.Add(workshopId))Log.Warning("), name);
            Assert.That(onThrow, Does.Contain(name == "ItemState" ? "return0;" : "returnnull;"), name);
        }
    }

    // The server waits for an answer to every planned list before it decides the join, so the joining state answers
    // each one, with no copies unless the server asked. The server alone decides who may supply ids. A list that comes
    // before the server proved the password makes the game leave (LoginWiringTest).
    [Test]
    public void ThePlannedList_IsAnsweredEveryTime_WithCopiesOnlyWhenAsked()
    {
        var handler = ClientSource.Method(Joining, "ClientJoiningState", "HandlePlannedModList");
        Assert.That(handler.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString()),
            Does.Contain("TypedPacketHandler"));
        Assert.That(handler.Modifiers.ToString(), Is.EqualTo("public"));
        Assert.That(Squash(handler.ParameterList.ToString()), Is.EqualTo("(ServerPlannedModListPacketpacket)"));

        // After the login check, two top-level statements, so the answer goes out on every path that goes on.
        Assert.That(handler.Body!.Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[]
        {
            Squash("if (!login.MayGoOn) { LeaveNotProved(); return; }"),
            Squash("planned = packet;"),
            Squash("connection.SendFragmented(new ClientPlannedModIdsPacket { copies = packet.askIds ? PlannedModReport.Copies(packet.mods, InstalledCopies()) : [] }.Serialize());")
        }));

        // The packet arrives while the client is in ClientJoining, whose handler table is ClientJoiningState's own.
        Assert.That(Text("MultiplayerStatic.cs"), Does.Contain(
            "MpConnectionState.SetImplementation(ConnectionStateEnum.ClientJoining, typeof(ClientJoiningState));"));
        Assert.That(Text(Joining), Does.Contain("public ServerPlannedModListPacket? planned;"));

        // A mod with no Workshop id reports 0, which the report leaves out.
        var installed = ClientSource.Method(Joining, "ClientJoiningState", "InstalledCopies");
        Assert.That(Squash(installed.Modifiers.ToString() + " " + installed.ReturnType), Is.EqualTo(
            Squash("internal static IEnumerable<InstalledModCopy>")));
        var body = Squash(installed.ToString());
        Assert.That(body, Does.Contain("ModLister.AllInstalledMods")
            .And.Contain(Squash("id == PublishedFileId_t.Invalid ? 0 : id.m_PublishedFileId"))
            .And.Contain("mod.PackageIdNonUnique").And.Contain("mod.Name").And.Contain("mod.Active"));
    }

    [Test]
    public void TheRefusal_OffersGetMods_AfterTheLoginButtons()
    {
        var disconnected = ClientSource.Method("Networking/NetworkingLiteNet.cs", "NetListener", "OnPeerDisconnected");
        var joining = disconnected.DescendantNodes().OfType<IfStatementSyntax>()
            .Single(i => i.Condition.ToString() == "conn.StateObj is ClientJoiningState joining");
        var block = joining.Statement as BlockSyntax;
        Assert.That(block, Is.Not.Null);
        Assert.That(block!.Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[]
        {
            Squash("joining.OnLoginRefused(bytes, ref info);"),
            Squash("joining.OfferGetMods(ref info);"),
            Squash("joining.OfferKeepTrying(ref info);")
        }));
        var statements = disconnected.Body!.Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements.Last(), Is.EqualTo(Squash("conn.OnDisconnect(info);")));

        var offer = ClientSource.Method(Joining, "ClientJoiningState", "OfferGetMods");
        Assert.That(Squash(offer.Modifiers + " void OfferGetMods" + offer.ParameterList), Is.EqualTo(
            Squash("public void OfferGetMods(ref SessionDisconnectInfo info)")));

        // A button the login refusal set (a password retry, Set up) stays, and with no planned list nothing changes.
        var first = offer.Body!.Statements[0] as IfStatementSyntax;
        Assert.That(first, Is.Not.Null);
        Assert.That(Squash(first!.ToString()), Is.EqualTo(Squash(
            "if (info.specialButtonTranslated != null || planned is not { } list) return;")));

        var text = Squash(offer.ToString());
        Assert.That(text, Does.Contain(Squash(
                "var items = GetModsOffer.MissingRechecked(GetModsOffer.ItemsOf(list.mods), JoinData.IsModInstalledCached, () => SteamManager.Initialized && list.verified && JoinData.RefreshInstalledMods());"))
            .And.Contain(Squash(
                "if (GetModsOffer.ForRefusal(SteamManager.Initialized, list.verified, GetModsOffer.WithWorkshopId(items)) != GetModsMode.DownloadOnly) return;"))
            .And.Contain(Squash("AppendLine(ref info, GetModsTexts.RefusalLine);"))
            .And.Contain(Squash("info.specialButtonTranslated = GetModsTexts.Button;"))
            .And.Contain(Squash(
                "info.specialButtonAction = () => Find.WindowStack.Add(new GetModsWindow(items, syncAfter: false, remote: null, connector: null));")));

        // Player texts come from GetModsTexts only.
        Assert.That(offer.DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(l => l.Token.Value is string), Is.Empty);
        Assert.That(offer.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>(), Is.Empty);
    }

    [Test]
    public void TheCleanJoin_OffersThePlannedListOnce_AndTheMergedBoxHoldsTheFreezeOffer()
    {
        var handler = ClientSource.Method(Joining, "ClientJoiningState", "HandleJoinData");
        var window = handler.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Single(o => o.Type.ToString() == "JoinDataWindow");
        Assert.That(window.Initializer!.Expressions.Select(e => Squash(e.ToString())), Does.Contain("planned=planned"));

        // Once per game: a friend who said Not now is not asked again on a reconnect.
        Assert.That(Text(Joining), Does.Contain("private static bool offered;"));

        var complete = handler.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Single(f => f.Identifier.Text == "Complete");
        var clean = complete.Body!.Statements.OfType<IfStatementSyntax>()
            .First(i => i.Condition.ToString().Contains("JoinData.CompareToLocal"));
        var branch = Squash(clean.Statement.ToString());
        Assert.That(branch, Does.Contain(Squash(
                "var plannedItems = GetModsOffer.Missing(GetModsOffer.ItemsOf(planned?.mods ?? Array.Empty<PlannedModData>()), JoinData.IsModInstalledCached);"))
            .And.Contain(Squash("var plannedWithId = GetModsOffer.WithWorkshopId(plannedItems);"))
            .And.Contain(Squash(
                "if (GetModsOffer.ForCleanJoin(SteamManager.Initialized, planned?.verified == true, plannedWithId, offered))"))
            .And.Contain("offered=true;"));

        // The freeze offer and the join itself sit behind OfferFreezeOrJoin, which the clean branch reaches only
        // through the planned-list offer or its else.
        var direct = ClientSource.Calls(clean.Statement);
        Assert.That(direct, Does.Not.Contain("ModSyncOffer.ShouldOffer").And.Not.Contain("ModSyncOffer.Show")
            .And.Not.Contain("StartDownloading"));
        var freeze = complete.Body.Statements.OfType<LocalFunctionStatementSyntax>()
            .Single(f => f.Identifier.Text == "OfferFreezeOrJoin");
        Assert.That(Squash(freeze.Body!.ToString()), Is.EqualTo(Squash(
            "{ if (ModSyncOffer.ShouldOffer(remoteInfo, ProvedBootstrap is { Enabled: true })) ModSyncOffer.Show(remoteInfo, connector, StartDownloading); else StartDownloading(); }")));

        var offer = (IfStatementSyntax)((BlockSyntax)clean.Statement).Statements
            .Single(s => s is IfStatementSyntax i && i.Condition.ToString().Contains("GetModsOffer.ForCleanJoin"));
        Assert.That(Squash(offer.Else!.Statement.ToString()), Is.EqualTo("OfferFreezeOrJoin();"));

        var box = offer.Statement.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Single(o => o.Type.ToString() == "Dialog_MessageBox");
        var args = box.ArgumentList!.Arguments.Select(a => a.Expression).ToList();
        Assert.That(args[0].ToString(), Is.EqualTo("GetModsTexts.CleanJoinOffer(plannedWithId)"));
        Assert.That(args[1].ToString(), Is.EqualTo("GetModsTexts.CleanJoinDownload"));
        Assert.That(args[3].ToString(), Is.EqualTo("GetModsTexts.CleanJoinNotNow"));
        Assert.That(args[4].ToString(), Is.EqualTo("OfferFreezeOrJoin"));

        var download = (ParenthesizedLambdaExpressionSyntax)args[2];
        Assert.That(((BlockSyntax)download.Body).Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[]
        {
            Squash("GetModsWindow.RequestDownloads(plannedItems);"),
            Squash("Messages.Message(GetModsTexts.CleanJoinStarted(plannedWithId), MessageTypeDefOf.PositiveEvent, false);"),
            Squash("OfferFreezeOrJoin();")
        }));

        // The flag is set before the box opens, so the box shows once.
        var statements = ((BlockSyntax)offer.Statement).Statements.Select(s => Squash(s.ToString())).ToList();
        Assert.That(statements[0], Is.EqualTo("offered=true;"));

        // Both offers in one box: the single box is the fallback when the merged box does not show (P3).
        var merged = ((BlockSyntax)offer.Statement).Statements.OfType<IfStatementSyntax>().First();
        Assert.That(Squash(merged.Condition.ToString()), Is.EqualTo(Squash(
            "!CleanJoinOffer.ShowMerged(remoteInfo, connector, plannedItems, plannedWithId, ProvedBootstrap is { Enabled: true }, StartDownloading)")));
        Assert.That(merged.Statement.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Count(o => o.Type.ToString() == "Dialog_MessageBox"), Is.EqualTo(1));
        Assert.That(statements[1], Does.StartWith("if(!CleanJoinOffer.ShowMerged("));

        Assert.That(offer.DescendantNodes().OfType<LiteralExpressionSyntax>()
            .Where(l => l.Token.Value is string), Is.Empty);
    }
}
