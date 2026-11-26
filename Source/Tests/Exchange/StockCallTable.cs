namespace Tests.Exchange;

/// <summary>
/// The call table of the stock view (spec 3.1.4 as allow-list entries) with the deny lists and the checks that apply them
/// to the uses that <see cref="IlCallScanner"/> reads from the built client. An entry is "type::name" or "type::*"; a
/// deny entry ending in "." is a prefix.
/// </summary>
public static class StockCallTable
{
    public static readonly IReadOnlyList<string> Allowed =
    [
        "Verse.Find::get_WorldObjects", // settlements
        "RimWorld.Planet.WorldObjectsHolder::get_Settlements", // settlements
        "RimWorld.Planet.WorldObject::get_Faction", // settlements
        "RimWorld.Planet.MapParent::get_HasMap", // settlements
        "RimWorld.Planet.MapParent::get_Map", // settlements
        "RimWorld.Planet.Settlement::get_Name", // added
        "RimWorld.Faction::get_Name", // faction
        "RimWorld.Faction::get_IsPlayer", // faction
        "RimWorld.Faction::RelationWith", // added (replaces FactionUtility.HostileTo, deviation 3)
        "RimWorld.FactionUtility::HostileTo", // faction, kept for later stages
        "Verse.Find::get_FactionManager", // added
        "Multiplayer.Client.Extensions::GetById", // added
        "Multiplayer.Client.Factions.PlayerFactions::IsReal", // added (the stand-in of 3.0.2)
        "Multiplayer.Client.Multiplayer::get_InInterface", // added
        "Verse.RegionAndRoomUpdater::get_AnythingToRebuild", // regions
        "Verse.ListerBuildings::AllBuildingsColonistOfClass", // beacons
        "Verse.Thing::get_Faction", // beacons
        "Verse.Thing::get_Position", // added
        "Verse.ThingWithComps::GetComp", // beacons
        "RimWorld.CompPowerTrader::get_PowerOn", // beacons
        "RimWorld.Building_OrbitalTradeBeacon::TradeableCellsAround", // cells
        "Verse.ThingGrid::ThingsListAtFast", // cells
        "Verse.Thing::get_Stuff", // fields
        "Verse.Thing::get_HitPoints", // fields
        "Verse.Thing::get_MaxHitPoints", // MaxHitPoints
        "RimWorld.MinifiedThing::get_InnerThing", // added
        "RimWorld.TradeUtility::PlayerSellableNow", // sellability
        "RimWorld.QualityUtility::TryGetQuality", // quality
        "RimWorld.ForbidUtility::IsForbidden", // forbidden
        "Multiplayer.Client.Extensions::MpComp", // readout
        "RimWorld.HaulDestinationManager::get_AllGroupsListForReading", // readout, the colony's own slot groups
        // readout, a memo of a pure function on a shelf. Adaptive Storage Framework 1.6 (Workshop 3033901359) was read:
        // its AdaptiveStorage.ThingClass extends Building_Storage and does not override AllSlotCellsList, no Harmony
        // patch targets AllSlotCellsList or SlotGroup.CellsList, its ThingGrid patches are RegisterInCell and
        // DeregisterInCell (the window never calls them) and stored items stay on the thing grid. So the window's call
        // is the vanilla footprint memo. Unverified on list B until the list-B rig run covers an open stock window.
        "RimWorld.SlotGroup::get_CellsList",
        "Verse.ThingDef::EverStorable", // readout, the filter of SlotGroup.HeldThings
        "Verse.ThingDef::get_CountAsResource", // readout
        "RimWorld.RottableUtility::IsNotFresh", // readout
        "Verse.FogGrid::IsFogged", // readout
        "RimWorld.GenLabel::ThingLabel", // labels
        "Verse.Def::get_LabelCap", // labels
        "RimWorld.QualityUtility::GetLabel", // labels
        "Verse.TaggedString::*", // added
        "Verse.Log::ErrorOnce", // added
    ];

    public static readonly IReadOnlyList<string> Denied =
    [
        "Verse.Rand::*",
        "RimWorld.UniqueIDsManager::*",
        "UnityEngine.Random::*",
        "Multiplayer.Client.FactionContext::*",
        "Multiplayer.Client.Factions.FactionExtensions::*",
        "RimWorld.TradeUtility::AllLaunchableThingsForTrade",
        "RimWorld.WealthWatcher::*",
        "RimWorld.ResourceCounter::*",
        "Verse.Messages::*",
        "Verse.LetterStack::*",
        "Multiplayer.Client.Sync::*",
        "Multiplayer.Client.SyncUtil::*",
        "Multiplayer.Client.Extensions::SendCommand",
        "Multiplayer.Common.ConnectionBase::*",
        "HarmonyLib.",
        "System.Reflection.",
    ];

    public static readonly IReadOnlyList<string> WindowDenied =
    [
        "Multiplayer.Client.Exchange.BeaconStock::*",
        "RimWorld.Building_OrbitalTradeBeacon::*",
        "Verse.ThingGrid::*",
        "Verse.RegionAndRoomUpdater::*",
        "Verse.RegionGrid::*",
        "Verse.RegionTraverser::*",
        "Verse.RegionAndRoomQuery::*",
        "Verse.GridsUtility::GetRegion",
        "RimWorld.ResourceCounter::*",
    ];

    public static readonly IReadOnlyList<string> OwnPrefixes =
        ["Multiplayer.Client.Exchange.", "Multiplayer.Common.Exchange."];

    public static readonly IReadOnlyList<string> FreePrefixes =
        ["System.", "Multiplayer.Client.Exchange.", "Multiplayer.Common.Exchange."];

    public static readonly IReadOnlyList<string> GameNamespaces = ["Verse.", "RimWorld.", "Multiplayer.Client."];

    private static bool Matches(string member, string entry)
    {
        if (entry.EndsWith("::*", StringComparison.Ordinal))
            return member.StartsWith(entry.Substring(0, entry.Length - 1), StringComparison.Ordinal);
        if (entry.EndsWith(".", StringComparison.Ordinal))
            return member.StartsWith(entry, StringComparison.Ordinal);
        return member == entry;
    }

    private static string Describe(IlUse use) => $"{use.Kind} {use.Member} in {use.Method}";

    private static IReadOnlyList<string> Sorted(IEnumerable<string> lines) =>
        lines.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();

    public static IReadOnlyList<string> Unlisted(IEnumerable<IlUse> uses, IReadOnlyCollection<string> allowed) =>
        Sorted(uses
            .Where(u => u.Kind is IlUseKind.Call or IlUseKind.NewObject or IlUseKind.Address)
            .Where(u => !FreePrefixes.Any(p => u.Member.StartsWith(p, StringComparison.Ordinal)))
            .Where(u => !allowed.Any(a => Matches(u.Member, a)))
            .Select(Describe));

    public static IReadOnlyList<string> ForeignStores(IEnumerable<IlUse> uses,
        IReadOnlyCollection<string> storePrefixes) =>
        Sorted(uses
            .Where(u => u.Kind == IlUseKind.Store)
            .Where(u => !storePrefixes.Any(p => u.Member.StartsWith(p, StringComparison.Ordinal)))
            .Select(Describe));

    public static IReadOnlyList<string> Denials(IEnumerable<IlUse> uses, IReadOnlyCollection<string> denied) =>
        Sorted(uses.Where(u => denied.Any(d => Matches(u.Member, d))).Select(Describe));

    public static IReadOnlyList<string> GameFields(IEnumerable<(string Field, string Type)> fields)
    {
        var separators = new[] { '<', '>', ',', '[', ']', '&', '*' };
        return Sorted(fields
            .Where(f => f.Type.Split(separators, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Any(t => GameNamespaces.Any(g => t.StartsWith(g, StringComparison.Ordinal))
                          && !OwnPrefixes.Any(o => t.StartsWith(o, StringComparison.Ordinal))))
            .Select(f => $"{f.Field} {f.Type}"));
    }

    public static IReadOnlyList<string> ShapeOffenders(IEnumerable<TypeShape> shapes,
        IReadOnlyCollection<string> allowedBases)
    {
        var lines = new List<string>();
        foreach (var shape in shapes)
        {
            if (shape.BaseType.Length == 0)
                lines.Add($"{shape.Name} base (none)");
            else if (!allowedBases.Contains(shape.BaseType))
                lines.Add($"{shape.Name} base {shape.BaseType}");

            lines.AddRange(shape.Interfaces
                .Where(i => !i.StartsWith("System.", StringComparison.Ordinal))
                .Select(i => $"{shape.Name} interface {i}"));
            lines.AddRange(shape.AttributeTypes
                .Where(a => !a.StartsWith("System.", StringComparison.Ordinal))
                .Select(a => $"{shape.Name} attribute {a}"));
            lines.AddRange(shape.MemberAttributeTypes
                .Where(a => !a.StartsWith("System.", StringComparison.Ordinal))
                .Select(a => $"{shape.Name} member attribute {a}"));
        }
        return Sorted(lines);
    }

    public static string ClientAssemblyPath()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(System.IO.Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        if (dir == null)
            Assert.Fail("Build the client first: the repository root was not found.");

        var path = System.IO.Path.Combine(dir!.FullName, "Source", "Client", "bin", "Multiplayer.dll");
        if (!File.Exists(path))
            Assert.Fail($"Build the client first: {path} is missing.");

        var stale = SourcesNewerThan(System.IO.Path.Combine(dir.FullName, "Source", "Client"), File.GetLastWriteTimeUtc(path));
        if (stale.Count > 0)
            Assert.Fail($"Rebuild the client: {path} is older than {stale.Count} source file(s), for example {stale[0]}.");
        return path;
    }

    // Client sources (*.cs outside bin/ and obj/) whose write time is later than the given dll time, sorted.
    public static List<string> SourcesNewerThan(string clientDir, DateTime dllWriteTimeUtc)
    {
        var result = new List<string>();
        foreach (var file in Directory.EnumerateFiles(clientDir, "*.cs", SearchOption.AllDirectories))
        {
            var rel = System.IO.Path.GetRelativePath(clientDir, file).Replace(System.IO.Path.DirectorySeparatorChar, '/');
            if (rel.StartsWith("bin/", StringComparison.Ordinal) || rel.StartsWith("obj/", StringComparison.Ordinal))
                continue;
            if (File.GetLastWriteTimeUtc(file) > dllWriteTimeUtc)
                result.Add(rel);
        }
        result.Sort(StringComparer.Ordinal);
        return result;
    }
}
