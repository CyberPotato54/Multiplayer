using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using FluentAssertions;
using DoubleLine = Multiplayer.Harness.Shared.DoubleLine;

namespace Tests.Harness;

/// <summary>Rules 2 and 3 of spec section 3.1, checked on the built driver assembly.</summary>
[TestFixture]
public class DriverRulesTest
{
    private static readonly string[] GameNamespaces =
        { "Verse", "RimWorld", "Multiplayer.Client", "Multiplayer.Common", "Multiplayer.API" };

    internal static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Source", "Multiplayer.sln")))
            dir = dir.Parent;
        if (dir == null)
            throw new InvalidOperationException("no folder above the test directory holds Source/Multiplayer.sln");
        return dir.FullName;
    }

    private static string DriverPath() =>
        Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "bin", "MultiplayerHarness.dll");

    private static bool InGameNamespace(string ns) =>
        GameNamespaces.Any(g => ns == g || ns.StartsWith(g + ".", StringComparison.Ordinal));

    private static string TypeRefName(MetadataReader reader, TypeReference tr) =>
        reader.GetString(tr.Namespace) + "." + reader.GetString(tr.Name);

    [Test]
    public void DriverAssembly_DefinesNoGameTypes()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var problems = new List<string>();

        foreach (var handle in reader.TypeDefinitions)
        {
            var def = reader.GetTypeDefinition(handle);
            var name = reader.GetString(def.Name);

            if (def.BaseType.Kind == HandleKind.TypeReference)
            {
                var tr = reader.GetTypeReference((TypeReferenceHandle)def.BaseType);
                if (InGameNamespace(reader.GetString(tr.Namespace)))
                    problems.Add($"{name} has the base type {TypeRefName(reader, tr)}");
            }

            foreach (var implHandle in def.GetInterfaceImplementations())
            {
                var impl = reader.GetInterfaceImplementation(implHandle);
                if (impl.Interface.Kind != HandleKind.TypeReference)
                    continue;
                var tr = reader.GetTypeReference((TypeReferenceHandle)impl.Interface);
                if (TypeRefName(reader, tr) == "Verse.IExposable")
                    problems.Add($"{name} implements Verse.IExposable");
            }
        }

        foreach (var handle in reader.CustomAttributes)
        {
            var attr = reader.GetCustomAttribute(handle);
            string? ns = null;
            if (attr.Constructor.Kind == HandleKind.MemberReference)
            {
                var member = reader.GetMemberReference((MemberReferenceHandle)attr.Constructor);
                if (member.Parent.Kind == HandleKind.TypeReference)
                    ns = reader.GetString(reader.GetTypeReference((TypeReferenceHandle)member.Parent).Namespace);
            }
            if (ns != null && (ns == "Multiplayer.API" || ns.StartsWith("Multiplayer.API.", StringComparison.Ordinal)))
                problems.Add("a custom attribute of " + ns);
        }

        problems.Should().BeEmpty();
    }

    [Test]
    public void DriverAssembly_NeverCallsRandOrUniqueIds()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var calls = new List<string>();

        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference)
                continue;
            var type = TypeRefName(reader, reader.GetTypeReference((TypeReferenceHandle)member.Parent));
            var name = reader.GetString(member.Name);
            if (type == "Verse.Rand")
                calls.Add(type + "::" + name);
            else if (type == "RimWorld.UniqueIDsManager" &&
                     (member.GetKind() != MemberReferenceKind.Field || (name != "nextThingID" && name != "nextJobID")))
                calls.Add(type + "::" + name);
        }

        calls.Should().BeEmpty();
    }

    [Test]
    public void DriverAssembly_ReadsTheTwoIdCountersOnly()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var fields = new List<string>();

        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference || member.GetKind() != MemberReferenceKind.Field)
                continue;
            var type = TypeRefName(reader, reader.GetTypeReference((TypeReferenceHandle)member.Parent));
            if (type == "RimWorld.UniqueIDsManager")
                fields.Add(reader.GetString(member.Name));
        }

        fields.Should().BeEquivalentTo("nextThingID", "nextJobID");
    }

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    private static readonly OpCode[] FieldTakingOpCodes =
        { OpCodes.Stfld, OpCodes.Stsfld, OpCodes.Ldflda, OpCodes.Ldsflda };

    private static int OperandSize(OpCode op, byte[] il, int at)
    {
        switch (op.OperandType)
        {
            case OperandType.InlineNone:
                return 0;
            case OperandType.ShortInlineBrTarget:
            case OperandType.ShortInlineI:
            case OperandType.ShortInlineVar:
                return 1;
            case OperandType.InlineVar:
                return 2;
            case OperandType.InlineI8:
            case OperandType.InlineR:
                return 8;
            case OperandType.InlineSwitch:
                return 4 + 4 * BitConverter.ToInt32(il, at);
            default:
                return 4;
        }
    }

    /// <summary>Every stfld, stsfld, ldflda and ldsflda in the assembly's method bodies that names one of the two id
    /// counters of RimWorld.UniqueIDsManager: a store, or an address a store could go through (rule 3).</summary>
    private static List<string> IdCounterStores(PEReader pe)
    {
        var reader = pe.GetMetadataReader();
        var found = new List<string>();
        foreach (var handle in reader.MethodDefinitions)
        {
            var def = reader.GetMethodDefinition(handle);
            if (def.RelativeVirtualAddress == 0)
                continue;
            var il = pe.GetMethodBody(def.RelativeVirtualAddress).GetILBytes()!;
            var i = 0;
            while (i < il.Length)
            {
                var first = il[i++];
                var op = OpCodesByValue[first == 0xFE ? (short)(0xFE00 | il[i++]) : first];
                if (FieldTakingOpCodes.Contains(op) &&
                    MetadataTokens.EntityHandle(BitConverter.ToInt32(il, i)) is
                        { Kind: HandleKind.MemberReference } token)
                {
                    var member = reader.GetMemberReference((MemberReferenceHandle)token);
                    var name = reader.GetString(member.Name);
                    if (member.Parent.Kind == HandleKind.TypeReference &&
                        TypeRefName(reader, reader.GetTypeReference((TypeReferenceHandle)member.Parent)) ==
                        "RimWorld.UniqueIDsManager" && (name == "nextThingID" || name == "nextJobID"))
                        found.Add(op.Name + " " + name + " in " +
                            reader.GetString(reader.GetMethodDefinition(handle).Name));
                }
                i += OperandSize(op, il, i);
            }
        }
        return found;
    }

    private static MemoryStream EmitFieldUse(OpCode op, string fieldName)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("IdUse"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("IdUse").DefineType("IdUse.Use", TypeAttributes.Public);
        var method = type.DefineMethod("Go", MethodAttributes.Public | MethodAttributes.Static, typeof(void),
            new[] { typeof(RimWorld.UniqueIDsManager) });
        var field = typeof(RimWorld.UniqueIDsManager).GetField(fieldName)!;
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        if (op == OpCodes.Stfld)
        {
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(op, field);
        }
        else
        {
            il.Emit(op, field);
            il.Emit(OpCodes.Pop);
        }
        il.Emit(OpCodes.Ret);
        type.CreateType();
        var stream = new MemoryStream();
        assembly.Save(stream);
        stream.Position = 0;
        return stream;
    }

    [TestCase("stfld", "nextThingID")]
    [TestCase("stfld", "nextJobID")]
    [TestCase("ldflda", "nextThingID")]
    [TestCase("ldflda", "nextJobID")]
    public void IdCounterScan_FindsAStoreOrAnAddressLoad(string opName, string field)
    {
        var op = opName == "stfld" ? OpCodes.Stfld : OpCodes.Ldflda;
        using var stream = EmitFieldUse(op, field);
        using var pe = new PEReader(stream);

        IdCounterStores(pe).Should().Equal(opName + " " + field + " in Go");
    }

    [Test]
    public void IdCounterScan_LeavesAReadAlone()
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("IdRead"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("IdRead").DefineType("IdRead.Read", TypeAttributes.Public);
        var method = type.DefineMethod("Go", MethodAttributes.Public | MethodAttributes.Static, typeof(int),
            new[] { typeof(RimWorld.UniqueIDsManager) });
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, typeof(RimWorld.UniqueIDsManager).GetField("nextThingID")!);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        using var stream = new MemoryStream();
        assembly.Save(stream);
        stream.Position = 0;
        using var pe = new PEReader(stream);

        IdCounterStores(pe).Should().BeEmpty();
    }

    [Test]
    public void DriverAssembly_NeverStoresToOrTakesTheAddressOfAnIdCounter()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);

        IdCounterStores(pe).Should().BeEmpty();
    }

    [Test]
    public void CanonicalSave_BuildsTheDumpAfterOfHasDroppedTheLocalFields()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "CanonicalSave.cs"));

        var of = source.IndexOf("SaveElements.Of(", StringComparison.Ordinal);
        var dump = source.IndexOf(".OuterXml", StringComparison.Ordinal);

        of.Should().BeGreaterThan(-1);
        dump.Should().BeGreaterThan(of);
    }

    // I-2: expect-quest counts a quest for its colony the way the important quest gate does (QuestOwners.ColonyOf, L3),
    // so a quest from before 5707 without a W3 record still counts for the colony its parts name.
    [Test]
    public void ExpectQuest_CountsByTheQuestsColony()
    {
        var driver = Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver");
        var mp = File.ReadAllText(Path.Combine(driver, "Mp.cs"));
        var verbs = File.ReadAllText(Path.Combine(driver, "DevActionVerbs.cs"));

        mp.Should().Contain("public static int? QuestColonyOf(Quest quest) => QuestOwners.ColonyOf(quest);");
        mp.Should().NotContain("QuestOwners.OwnerOf(");
        verbs.Should().Contain("Mp.QuestColonyOf(quest)").And.NotContain("Mp.QuestOwnerOf(");
    }

    // Plan U Task 6. The rows dlc-unsafe-forged and dlc-unsafe-reload count the client's cancel line with the read key
    // `cancels`, so the harness's text must be the client's. The client logs it with Log.Message, a LogType.Log line,
    // which the error watch never counts: expect-no-error therefore holds with the cancel lines and needs no exclusion.
    [Test]
    public void TheCancelLine_IsTheClientsInfoLine_WhichTheErrorWatchDoesNotCount()
    {
        var root = FindRepositoryRoot();
        var client = File.ReadAllText(Path.Combine(root, "Source", "Client", "Guardrails", "UnsafeActions.cs"));
        client.Should().Contain("Log.Message($\"" + Multiplayer.Harness.Shared.DlcChecks.CancelLine("{id}") + "\");");

        var watches = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "Watches.cs")).Replace("\r\n", "\n");
        watches.Should().Contain("if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)\n" +
                                 "                queue.Enqueue(condition ?? \"\");");
    }

    // The forge verbs send the order through the synced TryTakeOrderedJob from the interface, as a modified client
    // could. Building_VoidMonolith.OrderActivation is no sync method: called from the driver it would run on one PC.
    [Test]
    public void TheForgeVerbs_OrderThroughTheJobSync_NeverThroughOrderActivation()
    {
        var verbs = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "DevActionVerbs.cs"));
        verbs.Should().NotContain("OrderActivation(").And.NotContain("OrderForceTarget(");
        verbs.Should().Contain("Forge.Order(runner, \"forge-pilot\", args, JobDefOf.PilotConsole")
            .And.Contain("Forge.Order(runner, \"forge-activate\", args, JobDefOf.ActivateMonolith")
            .And.Contain("pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(def, target), JobTag.Misc)");
    }

    // The read key history-letters counts the letters of the History view through Mp.HistoryView, the enumeration
    // expect-news view reads, and walks the archive no other way.
    [Test]
    public void HistoryLetters_CountsTheHistoryViewsLetters()
    {
        var root = FindRepositoryRoot();
        var verbs = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "DevActionVerbs.cs")).Replace("\r\n", "\n");
        var news = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "WorldNewsVerbs.cs"));
        var start = verbs.IndexOf("case \"history-letters\":", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        // The case runs to the next case of the read switch.
        var end = verbs.IndexOf("                case \"", start + 1, StringComparison.Ordinal);
        var body = verbs.Substring(start, end - start);
        body.Should().Contain("Mp.HistoryView()").And.Contain("WorldNewsDigest.NewsFactsOf(")
            .And.NotContain("ArchivablesListForReading").And.NotContain("Find.Archive");
        news.Should().Contain("foreach (var item in Mp.HistoryView())");
    }

    // The read key growth-option (R-BIO2) asks the child's session for the colonist bar's window option, the call
    // BIO-2 gates, for an entry on the session's map.
    [Test]
    public void GrowthOption_AsksTheSessionForTheColonistBarsWindowOption()
    {
        var root = FindRepositoryRoot();
        var mp = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "Mp.cs")).Replace("\r\n", "\n");
        var verbs = File.ReadAllText(Path.Combine(root, "Source", "HarnessDriver", "DevActionVerbs.cs"));
        verbs.Should().Contain("return Mp.GrowthWindowOption(FindAnyThing(Int(subject)) as Pawn);");
        mp.Should().Contain("growth.GetBlockingWindowOptions(new ColonistBar.Entry(pawn, growth.Map, 0)) == null");
    }

    // The read key archive-letters (R-MONO2) counts a letter def in one faction's archive as this PC holds it,
    // through Mp.FactionArchive, the archive expect-archive reads, so B can read A's reveal letter.
    [Test]
    public void ArchiveLetters_CountsTheFactionArchivesLetters()
    {
        var verbs = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "DevActionVerbs.cs"))
            .Replace("\r\n", "\n");
        var start = verbs.IndexOf("case \"archive-letters\":", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var end = verbs.IndexOf("                case \"", start + 1, StringComparison.Ordinal);
        var body = verbs.Substring(start, end - start);
        body.Should().Contain("DlcChecks.ParseIdDef(key, subject)").And.Contain("Mp.FactionArchive(factionId)")
            .And.Contain("ArchiveKind.Letter").And.Contain("facts.LetterDef == letterDef")
            .And.NotContain("Mp.HistoryView()");
    }

    // R-MONO3: thing-count reads the map by its uniqueID and counts the def's spawned things in the map's lister, so
    // the gate counts once it emerged and the spawner before it (another def) never counts.
    [Test]
    public void ThingCount_CountsTheDefsSpawnedThingsOnTheMap()
    {
        var verbs = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "DevActionVerbs.cs"))
            .Replace("\r\n", "\n");
        var start = verbs.IndexOf("case \"thing-count\":", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        // thing-count is the last case of the read switch: its body ends at the default.
        var end = verbs.IndexOf("                default:", start + 1, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        var body = verbs.Substring(start, end - start);
        body.Should().Contain("DlcChecks.ParseIdDef(key, subject)").And.Contain("m.uniqueID == mapId")
            .And.Contain("map.listerThings.ThingsOfDef(def)").And.Contain("thing.Spawned")
            .And.Contain("return \"none\";");
    }

    // I-4: save-menu (Mp.SaveFromMenu) binds SaveGameWindow.Accept by name with reflection: Accept(bool) first, else
    // the parameterless Accept. After L5 the window has one Accept without parameters, which calls
    // Autosaving.SaveFromEscapeMenu, so the bind reaches the snapshot save. A rename or a new overload would break the
    // rig's R-SAVE2 at run time only; this test breaks first.
    [Test]
    public void SaveMenu_BindsTheWindowsOnlyAccept()
    {
        var mp = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "Mp.cs"));
        mp.Should().Contain("typeof(SaveGameWindow).GetMethod(\"Accept\", flags, null, Type.EmptyTypes, null)");

        var accepts = ClientSource.Root("Windows/SaveGameWindow.cs").DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == "Accept").ToList();
        accepts.Should().ContainSingle();
        accepts[0].ParameterList.Parameters.Should().BeEmpty();
        ClientSource.Calls(accepts[0]).Should().Contain("Autosaving.SaveFromEscapeMenu");
    }

    [Test]
    public void DriverAssembly_RegistersEveryPlanVerb()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var literals = new HashSet<string>();
        var handle = reader.GetNextHandle(MetadataTokens.UserStringHandle(0));
        while (!handle.IsNil)
        {
            literals.Add(reader.GetUserString(handle));
            handle = reader.GetNextHandle(handle);
        }

        var missing = Multiplayer.Harness.Shared.PlanVerbs.ArgCounts.Keys.Where(v => !literals.Contains(v)).ToList();
        missing.Should().BeEmpty();
    }

    [Test]
    public void DriverAssembly_BuildsSaveFileNamesOnlyThroughSaveFiles()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var literals = new List<string>();
        var handle = reader.GetNextHandle(MetadataTokens.UserStringHandle(0));
        while (!handle.IsNil)
        {
            literals.Add(reader.GetUserString(handle));
            handle = reader.GetNextHandle(handle);
        }

        literals.Where(l => l == "save-" || l == ".sha" || l == ".xml.gz").Should().BeEmpty();
    }

    [Test]
    public void DriverAssembly_WritesSaveFilesThroughWriteWhole()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var calls = new List<string>();
        var fileWrites = new List<string>();

        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference || member.GetKind() != MemberReferenceKind.Method)
                continue;
            var type = TypeRefName(reader, reader.GetTypeReference((TypeReferenceHandle)member.Parent));
            if (type == "Multiplayer.Harness.Shared.SaveFiles")
                calls.Add(reader.GetString(member.Name));
            if (type == "System.IO.File" && reader.GetString(member.Name).StartsWith("WriteAll", StringComparison.Ordinal))
                fileWrites.Add(reader.GetString(member.Name));
        }

        calls.Should().Contain("WriteWhole");
        // A second write that went back to File.WriteAll* would leave a torn file after a kill.
        fileWrites.Should().BeEmpty();
    }

    /// <summary>The methods one method body of the driver calls, as "Type::Method" (a call, callvirt or newobj).</summary>
    private static List<string> CalledBy(PEReader pe, string typeName, string methodName)
    {
        var reader = pe.GetMetadataReader();
        var found = new List<string>();
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(typeHandle);
            if (reader.GetString(type.Name) != typeName)
                continue;
            foreach (var methodHandle in type.GetMethods())
            {
                var def = reader.GetMethodDefinition(methodHandle);
                if (reader.GetString(def.Name) != methodName || def.RelativeVirtualAddress == 0)
                    continue;
                var il = pe.GetMethodBody(def.RelativeVirtualAddress).GetILBytes()!;
                var i = 0;
                while (i < il.Length)
                {
                    var first = il[i++];
                    var op = OpCodesByValue[first == 0xFE ? (short)(0xFE00 | il[i++]) : first];
                    if (op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj)
                    {
                        var token = MetadataTokens.EntityHandle(BitConverter.ToInt32(il, i));
                        if (token.Kind == HandleKind.MethodDefinition)
                        {
                            var callee = reader.GetMethodDefinition((MethodDefinitionHandle)token);
                            found.Add(reader.GetString(reader.GetTypeDefinition(callee.GetDeclaringType()).Name) +
                                      "::" + reader.GetString(callee.Name));
                        }
                        else if (token.Kind == HandleKind.MemberReference)
                        {
                            var member = reader.GetMemberReference((MemberReferenceHandle)token);
                            if (member.Parent.Kind == HandleKind.TypeReference)
                                found.Add(reader.GetString(reader.GetTypeReference((TypeReferenceHandle)member.Parent).Name) +
                                          "::" + reader.GetString(member.Name));
                        }
                    }
                    i += OperandSize(op, il, i);
                }
            }
        }
        return found;
    }

    [Test]
    public void ExpectStockVerb_BeginOnlyPreparesAndPollMakesTheOneRefreshAndTheOneCheck()
    {
        using var stream = File.OpenRead(DriverPath());
        using var pe = new PEReader(stream);

        // The runner polls in the frame of Begin, so a Begin that judged would write each check twice.
        var begin = CalledBy(pe, "ExpectStockVerb", "Begin");
        begin.Should().Contain("Mp::NewStockView");
        begin.Should().NotContain(new[] { "ExpectStockVerb::Judge", "Mp::RefreshStock", "Checks::Write" });
        CalledBy(pe, "ExpectStockVerb", "Poll").Should().Contain("ExpectStockVerb::Judge");
    }

    [Test]
    public void VerbTable_RegistersExactlyThePlanVerbs()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "Verbs.cs"));
        var keys = System.Text.RegularExpressions.Regex.Matches(source, @"\[""([a-z0-9-]+)""\]\s*=")
            .Select(m => m.Groups[1].Value).ToList();

        keys.Should().BeEquivalentTo(Multiplayer.Harness.Shared.PlanVerbs.ArgCounts.Keys);
    }

    [Test]
    public void VerbRegistries_HaveNoDuplicateKey()
    {
        var root = FindRepositoryRoot();
        var files = new[]
        {
            Path.Combine(root, "Source", "HarnessShared", "Plan.cs"),
            Path.Combine(root, "Source", "HarnessDriver", "Verbs.cs")
        };
        foreach (var file in files)
        {
            var keys = System.Text.RegularExpressions.Regex
                .Matches(File.ReadAllText(file), @"\[""([a-z0-9-]+)""\]\s*=")
                .Select(m => m.Groups[1].Value).ToList();
            var duplicates = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            duplicates.Should().BeEmpty($"{Path.GetFileName(file)} must name each verb once");
        }
    }

    [Test]
    public void Level0_HasTheVisitLinkFieldAfterTheIds()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Source", "HarnessDriver", "Digest.cs"));
        var body = System.Text.RegularExpressions.Regex
            .Match(source, @"Level0 = new List<Action<DigestFields>>\s*\{([^}]*)\}").Groups[1].Value;
        var entries = body.Split(',').Select(e => e.Trim()).Where(e => e.Length > 0).ToList();

        entries.Should().Equal("WorldLine", "MapLines", "IdLine", "VisitLinkLine");
        var visit = System.Text.RegularExpressions.Regex
            .Match(source, @"static void VisitLinkLine\(DigestFields fields\)\s*\{([^}]*)\}").Groups[1].Value;
        visit.Should().Contain("fields.Add(\"visitlink\"").And.Contain("Mp.VisitLinkDigest()");
    }

    [Test]
    public void Double_FinishesAtTheTimeoutWithSameZero()
    {
        // Both stamps present: written at once, same follows equality.
        var both = DoubleLine.Resolve("speed", 5400, 5400, 0)!.ToDictionary(f => f.Key, f => f.Value);
        both["same"].Should().Be("1");

        // One stamp: the verb waits until 300 timer ticks have passed, then finishes with same=0 and a dash.
        DoubleLine.Resolve("speed", 5400, null, 299).Should().BeNull();
        var late = DoubleLine.Resolve("speed", 5400, null, DoubleLine.TimeoutTicks)!
            .ToDictionary(f => f.Key, f => f.Value);
        late["timerA"].Should().Be("5400");
        late["timerB"].Should().Be("-");
        late["same"].Should().Be("0");

        var none = DoubleLine.Resolve("vote", null, null, 300)!.ToDictionary(f => f.Key, f => f.Value);
        none["timerA"].Should().Be("-");
        none["same"].Should().Be("0");
    }
}
