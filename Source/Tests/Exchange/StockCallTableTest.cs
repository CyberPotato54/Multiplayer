namespace Tests.Exchange;

[TestFixture]
public class StockCallTableTest
{
    private static IlUse Use(IlUseKind kind, string member) => new(kind, member, "X::M");

    [Test]
    public void Unlisted_ReportsAMemberThatIsNotInTheTable()
    {
        var uses = new[]
        {
            Use(IlUseKind.Call, "Verse.Thing::get_Position"),
            Use(IlUseKind.Call, "System.Math::Abs"),
            Use(IlUseKind.Call, "Multiplayer.Client.Exchange.StockView::Refresh"),
            Use(IlUseKind.Load, "Verse.Thing::def"),
        };

        Assert.That(StockCallTable.Unlisted(uses, []), Is.EqualTo(new[] { "Call Verse.Thing::get_Position in X::M" }));
        Assert.That(StockCallTable.Unlisted(uses, ["Verse.Thing::get_Position"]), Is.Empty);
        Assert.That(StockCallTable.Unlisted(uses, ["Verse.Thing::*"]), Is.Empty);
    }

    [Test]
    public void ForeignStores_ReportsAStoreOutsideTheOwnTypes()
    {
        var uses = new[]
        {
            Use(IlUseKind.Store, "Verse.Thing::stackCount"),
            Use(IlUseKind.Store, "Multiplayer.Client.Exchange.StockView::snapshot"),
        };

        var foreign = StockCallTable.ForeignStores(uses, StockCallTable.OwnPrefixes);

        Assert.That(foreign, Has.Count.EqualTo(1));
        Assert.That(foreign[0], Does.Contain("Verse.Thing::stackCount"));
    }

    [Test]
    public void Denials_MatchExactWildcardAndPrefix()
    {
        string[] hit =
        [
            "Verse.Rand::get_Value", "HarmonyLib.Harmony::Patch", "RimWorld.ResourceCounter::GetCount",
            "RimWorld.ResourceCounter::get_AllCountedAmounts", "RimWorld.ResourceCounter::UpdateResourceCounts",
            "System.Reflection.MethodBase::Invoke", "RimWorld.UniqueIDsManager::GetNextThingID",
            "Multiplayer.Common.ConnectionBase::Send",
        ];
        foreach (var member in hit)
            Assert.That(StockCallTable.Denials([Use(IlUseKind.Call, member)], StockCallTable.Denied),
                Has.Count.EqualTo(1), member);

        string[] clear = ["RimWorld.SlotGroup::get_CellsList", "Multiplayer.Client.Multiplayer::get_Client"];
        foreach (var member in clear)
            Assert.That(StockCallTable.Denials([Use(IlUseKind.Call, member)], StockCallTable.Denied),
                Is.Empty, member);

        string[] windowHit =
        [
            "RimWorld.Building_OrbitalTradeBeacon::TradeableCellsAround",
            "Multiplayer.Client.Exchange.BeaconStock::Collect", "RimWorld.ResourceCounter::get_AllCountedAmounts",
        ];
        foreach (var member in windowHit)
            Assert.That(StockCallTable.Denials([Use(IlUseKind.Call, member)], StockCallTable.WindowDenied),
                Has.Count.EqualTo(1), member);
        Assert.That(StockCallTable.Denials([Use(IlUseKind.Call, "Multiplayer.Client.Exchange.StockView::Refresh")],
            StockCallTable.WindowDenied), Is.Empty);
    }

    [Test]
    public void GameFields_ReportsGameTypesOutsideTheOwnNamespaces()
    {
        var fields = new (string, string)[]
        {
            ("a", "Verse.Map"),
            ("b", "System.Collections.Generic.List<RimWorld.Faction>"),
            ("f", "Verse.IntVec3[]"),
            ("c", "Multiplayer.Common.Exchange.StockSnapshot"),
            ("d", "UnityEngine.Vector2"),
            ("e", "System.Int32"),
            ("g", "System.Nullable<System.Single>"),
        };

        Assert.That(StockCallTable.GameFields(fields), Is.EqualTo(new[]
        {
            "a Verse.Map",
            "b System.Collections.Generic.List<RimWorld.Faction>",
            "f Verse.IntVec3[]",
        }));
    }

    [Test]
    public void ShapeOffenders_ReportsBasesInterfacesAndAttributes()
    {
        string[] none = [];
        var shapes = new[]
        {
            new TypeShape("X.A", "Verse.MapComponent", none, none, none),
            new TypeShape("X.B", "System.Object", ["Multiplayer.API.ISyncSimple"], none, none),
            new TypeShape("X.C", "System.Object", none, ["HarmonyLib.HarmonyPatch"], none),
            new TypeShape("X.D", "System.Object", none, none, ["Multiplayer.API.SyncMethodAttribute"]),
            new TypeShape("X.E", "System.Object", none, none, ["Multiplayer.Client.MpPrefix"]),
            new TypeShape("X.F", "", none, none, none),
            new TypeShape("X.G", "System.Object", ["System.IEquatable<X.G>"],
                ["System.Runtime.CompilerServices.NullableContextAttribute"],
                ["System.Runtime.CompilerServices.CompilerGeneratedAttribute"]),
        };

        var offenders = StockCallTable.ShapeOffenders(shapes, ["System.Object", "System.ValueType", "System.Enum"]);

        Assert.That(offenders, Is.EqualTo(new[]
        {
            "X.A base Verse.MapComponent",
            "X.B interface Multiplayer.API.ISyncSimple",
            "X.C attribute HarmonyLib.HarmonyPatch",
            "X.D member attribute Multiplayer.API.SyncMethodAttribute",
            "X.E member attribute Multiplayer.Client.MpPrefix",
            "X.F base (none)",
        }));
    }

    [Test]
    public void Allowed_HoldsEveryRowOfThePlanTable()
    {
        Assert.That(StockCallTable.Allowed, Has.Count.EqualTo(41));
        Assert.That(StockCallTable.Allowed.Distinct().Count(), Is.EqualTo(41));
    }

    private static string[] Failures(IEnumerable<string> lines) => lines.ToArray();

    [TestCase("Multiplayer.Client.Exchange.ExchangeFactions")]
    [TestCase("Multiplayer.Client.Exchange.BeaconStock")]
    [TestCase("Multiplayer.Client.Exchange.StockView")]
    public void StockTypes_CallOnlyTheCallTable(string type)
    {
        var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [type]);

        Assert.That(uses, Is.Not.Empty);
        Assert.That(Failures(StockCallTable.Unlisted(uses, StockCallTable.Allowed)), Is.Empty,
            "unlisted members: " + string.Join(", ", StockCallTable.Unlisted(uses, StockCallTable.Allowed)));
        Assert.That(Failures(StockCallTable.ForeignStores(uses, StockCallTable.OwnPrefixes)), Is.Empty,
            "foreign stores: " + string.Join(", ", StockCallTable.ForeignStores(uses, StockCallTable.OwnPrefixes)));
    }

    [TestCase("Multiplayer.Client.Exchange.ExchangeFactions")]
    [TestCase("Multiplayer.Client.Exchange.BeaconStock")]
    [TestCase("Multiplayer.Client.Exchange.StockView")]
    public void StockTypes_CallNothingDenied(string type)
    {
        var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(), [type]);

        Assert.That(uses, Is.Not.Empty);
        Assert.That(Failures(StockCallTable.Denials(uses, StockCallTable.Denied)), Is.Empty,
            "denied members: " + string.Join(", ", StockCallTable.Denials(uses, StockCallTable.Denied)));
    }

    [Test]
    public void BeaconStock_Collect_ReadsTheInterfaceFlagAndTheGuard()
    {
        var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(),
            ["Multiplayer.Client.Exchange.BeaconStock"], "Collect");

        Assert.That(uses.Any(u => u.Kind == IlUseKind.Call && u.Member == "Multiplayer.Client.Multiplayer::get_InInterface"),
            Is.True);
        Assert.That(uses.Any(u => u.Kind == IlUseKind.Call && u.Member == "Verse.RegionAndRoomUpdater::get_AnythingToRebuild"),
            Is.True);
    }

    [Test]
    public void StockView_HoldsNoGameObjectInItsFields()
    {
        var fields = IlCallScanner.FieldTypes(StockCallTable.ClientAssemblyPath(),
            "Multiplayer.Client.Exchange.StockView");

        Assert.That(StockCallTable.GameFields(fields), Is.Empty);
        Assert.That(fields.Count(f => f.Item2 == "Multiplayer.Common.Exchange.StockSnapshot"), Is.EqualTo(1));
    }

    [Test]
    public void StockView_Refresh_ReadsTheInterfaceFlag()
    {
        var uses = IlCallScanner.Scan(StockCallTable.ClientAssemblyPath(),
            ["Multiplayer.Client.Exchange.StockView"], "Refresh");

        Assert.That(uses.Any(u => u.Kind == IlUseKind.Call && u.Member == "Multiplayer.Client.Multiplayer::get_InInterface"),
            Is.True);
    }

    [Test]
    public void ExchangeTypes_HoldNoGameObjectInStaticFields()
    {
        var client = StockCallTable.ClientAssemblyPath();
        var shapes = IlCallScanner.TypeShapes(client, "Multiplayer.Client.Exchange");
        var names = shapes.Select(s => s.Name).ToList();
        Assert.That(names, Does.Contain("Multiplayer.Client.Exchange.BeaconStock"));
        Assert.That(names, Does.Contain("Multiplayer.Client.Exchange.ExchangeFactions"));

        var offenders = new List<string>();
        foreach (var name in names.Where(n => !n.Contains('<')))
            offenders.AddRange(StockCallTable.GameFields(IlCallScanner.FieldTypes(client, name, staticOnly: true))
                .Select(f => $"{name} {f}"));
        Assert.That(offenders, Is.Empty, string.Join(", ", offenders));
    }

    [Test]
    public void StockTypes_WindowAndSection_CallNothingDenied()
    {
        var client = StockCallTable.ClientAssemblyPath();
        var window = IlCallScanner.Scan(client, ["Multiplayer.Client.Exchange.StockViewWindow"]);
        var section = IlCallScanner.Scan(client, ["Multiplayer.Client.Factions.FactionsWindow"], "DoExchangeSection");

        Assert.That(section, Is.Not.Empty);
        string[] stores =
        [
            .. StockCallTable.OwnPrefixes, "Verse.Window::", "Multiplayer.Client.Factions.FactionsWindow::",
            "Multiplayer.Client.Factions.FactionsWindow/",
        ];
        foreach (var uses in new[] { window, section })
        {
            Assert.That(StockCallTable.Denials(uses, StockCallTable.Denied), Is.Empty);
            Assert.That(StockCallTable.Denials(uses, StockCallTable.WindowDenied), Is.Empty);
            Assert.That(StockCallTable.ForeignStores(uses, stores), Is.Empty);
        }
    }

    [Test]
    public void StockViewWindow_HoldsNoGameObjectInItsFields()
    {
        var fields = IlCallScanner.FieldTypes(StockCallTable.ClientAssemblyPath(),
            "Multiplayer.Client.Exchange.StockViewWindow");

        Assert.That(StockCallTable.GameFields(fields), Is.Empty);
        Assert.That(fields.Count(f => f.Item2 == "Multiplayer.Client.Exchange.StockView"), Is.EqualTo(1));
    }

    [Test]
    public void ExchangeTypes_AddNothingTheJoinCheckCounts()
    {
        var shapes = IlCallScanner.TypeShapes(StockCallTable.ClientAssemblyPath(), "Multiplayer.Client.Exchange");
        var names = shapes.Select(s => s.Name).ToList();
        foreach (var n in new[] { "StockViewWindow", "StockView", "BeaconStock", "ExchangeFactions" })
            Assert.That(names, Does.Contain("Multiplayer.Client.Exchange." + n));

        Assert.That(StockCallTable.ShapeOffenders(shapes,
            ["System.Object", "System.ValueType", "System.Enum", "Verse.Window"]), Is.Empty);
    }

    [Test]
    public void SourcesNewerThan_ListsOnlyNewerSourcesOutsideBinAndObj()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stale-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var d in new[] { "Sub", "bin", "obj" })
                Directory.CreateDirectory(System.IO.Path.Combine(root, d));
            var dllTime = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
            void Write(string rel, DateTime time)
            {
                var path = System.IO.Path.Combine(root, rel);
                File.WriteAllText(path, "//");
                File.SetLastWriteTimeUtc(path, time);
            }

            Write("Old.cs", dllTime.AddMinutes(-5));
            Write("Sub/New.cs", dllTime.AddMinutes(5));
            Write("bin/Gen.cs", dllTime.AddMinutes(5));
            Write("obj/Gen.cs", dllTime.AddMinutes(5));
            Write("Sub/Data.txt", dllTime.AddMinutes(5));

            Assert.That(StockCallTable.SourcesNewerThan(root, dllTime), Is.EqualTo(new[] { "Sub/New.cs" }));
            Assert.That(StockCallTable.SourcesNewerThan(root, dllTime.AddMinutes(10)), Is.Empty);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
