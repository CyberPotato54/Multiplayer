using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common.Multifaction;
using Tests.Exchange;

namespace Tests;

/// <summary>
/// Every PC must file each item in the same archive from synced state alone (spec 3 anti-goals, 7). The router and the
/// rule never read the local player, the viewed map, the camera, the selection, the window stack, the live messages, the
/// letter stack or a preference, never draw Rand and never take an id from UniqueIDsManager. Only the two letter patches
/// read the local faction. The scan reads the built client and Common assemblies' IL.
/// </summary>
[TestFixture]
public class ArchiveRoutingCallScanTest
{
    private static readonly string[] Denied =
    {
        "Verse.Rand::", "RimWorld.UniqueIDsManager::",
        "Multiplayer.Client.Multiplayer::get_RealPlayerFaction", "Multiplayer.Client.MultiplayerGame::get_RealPlayerFaction",
        "Multiplayer.Client.MultiplayerGame::myFaction",
        "Verse.Find::get_CurrentMap", "Verse.Find::get_LetterStack", "Verse.Find::get_Selector",
        "Verse.Find::get_WorldSelector", "Verse.Find::get_CameraDriver", "Verse.Find::get_WorldCameraDriver",
        "Verse.Find::get_WindowStack", "Verse.Messages::IsLive", "Verse.LetterStack::",
        "RimWorld.Planet.WorldRendererUtility::", "RimWorld.Planet.WorldObjectSelectionUtility::",
        "Verse.Prefs::",
    };

    private static readonly string[] LocalFaction =
    {
        "Multiplayer.Client.Multiplayer::get_RealPlayerFaction", "Multiplayer.Client.MultiplayerGame::get_RealPlayerFaction",
        "Multiplayer.Client.MultiplayerGame::myFaction",
    };

    private static readonly string[] LetterPatches =
    {
        "Multiplayer.Client.Patches.LetterStackReceiveOnlyMyFaction",
        "Multiplayer.Client.Patches.LetterStackReceiveSoundOnlyMyFaction",
    };

    [TestCase("Multiplayer.Client.Factions.ArchiveRouting")]
    [TestCase("Multiplayer.Client.Factions.FactionAddContext")]
    [TestCase("Multiplayer.Client.Patches.WorldObjectMethodPatches")]
    [TestCase("Multiplayer.Client.Factions.QuestOwners")]
    [TestCase("Multiplayer.Client.Factions.SpectatorRelationMarkerPatch")]
    [TestCase("Multiplayer.Client.Factions.LetterAnswers")]
    [TestCase("Multiplayer.Client.Factions.UnansweredChoiceLetterStaysArchived")]
    [TestCase("Multiplayer.Client.Factions.HistoryTabWorldNewsPatch")]
    public void ClientType_CallsNothingDenied(string type)
    {
        var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [type]);

        Assert.That(uses, Is.Not.Empty, $"{type} has no IL uses");
        Assert.That(Matching(uses, Denied), Is.Empty);
    }

    [Test]
    public void TheRule_CallsNothingDenied()
    {
        var uses = IlCallScanner.Scan(typeof(ArchiveRouteRule).Assembly.Location, [typeof(ArchiveRouteRule).FullName!]);

        Assert.That(uses, Is.Not.Empty);
        Assert.That(Matching(uses, Denied), Is.Empty);
    }

    [Test]
    public void OnlyTheLetterPatchesReadTheLocalFaction()
    {
        var routerTypes = new[] { "Multiplayer.Client.Factions.ArchiveRouting", "Multiplayer.Client.Factions.FactionAddContext" }
            .Concat(PatchClasses("Factions/ArchiveRoutingPatches.cs"))
            .Append("Multiplayer.Client.Patches.WorldObjectMethodPatches")
            .ToList();

        Assert.That(routerTypes, Does.Contain("Multiplayer.Client.Factions.LetterRoutePatch"));
        Assert.That(routerTypes, Does.Contain("Multiplayer.Client.Factions.QuestMarkerPatch"));
        Assert.That(routerTypes, Does.Contain("Multiplayer.Client.Factions.MapRemovedEverywherePatch"));
        Assert.That(routerTypes, Does.Contain("Multiplayer.Client.Factions.SpectatorRelationMarkerPatch"));
        Assert.That(Matching(IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), routerTypes), LocalFaction), Is.Empty);

        foreach (var patch in LetterPatches)
        {
            var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [patch]);
            Assert.That(uses.Any(u => u.Kind == IlUseKind.Call && u.Member == "Multiplayer.Client.Multiplayer::get_RealPlayerFaction"),
                Is.True, $"{patch} reads Multiplayer.RealPlayerFaction");
        }
    }

    // W5's History view (spec 6.8) is the third allowed reader of the local faction: it reads the viewer to choose the
    // spectator's entries it lists. It reads nothing else denied.
    [Test]
    public void TheHistoryView_ReadsTheLocalFactionAndNothingElseDenied()
    {
        var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [HistoryView]);

        Assert.That(uses.Any(u => u.Kind == IlUseKind.Call && u.Member == "Multiplayer.Client.Multiplayer::get_RealPlayerFaction"),
            Is.True, $"{HistoryView} reads Multiplayer.RealPlayerFaction");
        Assert.That(Matching(uses, Denied.Except(LocalFaction).ToArray()), Is.Empty);
    }

    // The display route (spec 6.8 third bullet) is taken in the interface and reads the item alone: not
    // Faction.OfPlayer, the markers, the held letters or the ticking map. RouteOf passes those to the shared rule-2 step
    // as arguments.
    [Test]
    public void TheDisplayRoute_ReadsNoContextMarkerOrTickingMap()
    {
        var uses = new[] { "DisplayRouteOf", "RuleTwoRoute", "ExistingTargets" }
            .SelectMany(m => IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), ["Multiplayer.Client.Factions.ArchiveRouting"], m))
            .ToList();

        Assert.That(uses.Select(u => u.Method.Split("::")[1]).Distinct(),
            Is.SupersetOf(new[] { "DisplayRouteOf", "RuleTwoRoute", "ExistingTargets" }));
        Assert.That(Matching(uses, DisplayRouteDenied), Is.Empty);
    }

    private const string HistoryView = "Multiplayer.Client.Factions.WorldNewsView";

    private static readonly string[] DisplayRouteDenied =
    {
        "RimWorld.Faction::get_OfPlayer", "Multiplayer.Client.AsyncTimeComp::tickingMap",
        "Multiplayer.Client.Factions.ArchiveRouting::quests", "Multiplayer.Client.Factions.ArchiveRouting::worldObjects",
        "Multiplayer.Client.Factions.ArchiveRouting::relations", "Multiplayer.Client.Factions.ArchiveRouting::held",
        "Multiplayer.Client.Factions.FactionAddContext::",
    };

    private static List<string> Matching(IReadOnlyList<IlUse> uses, string[] prefixes) =>
        uses.Where(u => prefixes.Any(p => u.Member.StartsWith(p, StringComparison.Ordinal)))
            .Select(u => $"{u.Method} uses {u.Member}")
            .ToList();

    // The top-level classes of a client source file, named by its file-scoped namespace.
    private static IEnumerable<string> PatchClasses(string file)
    {
        var root = ClientSource.Root(file);
        var ns = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().Single().Name.ToString();
        return root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Parent is BaseNamespaceDeclarationSyntax)
            .Select(c => ns + "." + c.Identifier.Text)
            .ToList();
    }
}
