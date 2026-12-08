using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Multiplayer.Common;

namespace Tests;

/// <summary>
/// The guardrails table (design 7.3) and the guard classes in Source/Client/Guardrails stay in step: every entry names
/// its findings, a guide line and its patch classes; every guard class is listed and holds its entry's id; every guard
/// postfix returns first when the game is not in the interface of a multiplayer game. The cancel classes are not guards:
/// those in UnsafeActionCancels.cs, and the launch ritual's two in Client/Persistent (CancelDialogBeginRitual and
/// RitualSession). UnsafeActionCancelTest covers them.
/// </summary>
[TestFixture]
public class GuardrailTableTest
{
    private static readonly string[] Forbidden =
        ["TryTakeOrderedJob", "SyncMethod", "SyncDelegate", "SyncField", "Rand", "TickManager", "ExecuteCmd"];

    [Test]
    public void EveryEntry_NamesItsFindingsAGuideLineAndAPatchClass()
    {
        Assert.That(UnsafeActionTable.All, Is.Not.Empty);
        foreach (var entry in UnsafeActionTable.All)
        {
            Assert.That(entry.Id, Does.Match(@"^[A-Z]+(-[A-Z0-9]+)+$"), entry.Id);
            Assert.That(entry.Findings, Is.Not.Null.And.Not.Empty, entry.Id);
            Assert.That(entry.GuideLine, Is.Not.Null.And.Not.Empty, entry.Id);
            Assert.That(entry.PatchClasses, Is.Not.Empty, entry.Id);
            Assert.That(entry.PatchClasses, Has.All.Not.Empty, entry.Id);
        }

        var ids = UnsafeActionTable.All.Select(e => e.Id).ToList();
        Assert.That(ids, Is.Unique);
    }

    [Test]
    public void TheTooltip_NamesTheFindings()
    {
        Assert.That(UnsafeActionTable.TooltipOf("GRAV-RITUAL"),
            Is.EqualTo("Not safe in multiplayer yet (gravships). The server owner can allow it for testing."));
        Assert.That(UnsafeActionTable.Get("GRAV-PILOT").GuideLine, Is.EqualTo("Gravships and orbit"));
        Assert.That(UnsafeActionTable.TooltipOf("MONO-AWAKEN"),
            Is.EqualTo("Not safe in multiplayer yet (void awakening). The server owner can allow it for testing."));
        Assert.That(UnsafeActionTable.Get("MONO-AWAKEN").GuideLine, Is.EqualTo("The void monolith"));
        Assert.That(UnsafeActionTable.TooltipOf("ARCHON-MOVE"),
            Is.EqualTo("Not safe in multiplayer yet (the Archonexus colony move). The server owner can allow it for testing."));
        Assert.That(UnsafeActionTable.Get("ARCHON-MOVE").GuideLine, Is.EqualTo("The Archonexus colony move"));
        Assert.That(UnsafeActionTable.TooltipOf("ORBIT-TRAVEL"),
            Is.EqualTo("Not safe in multiplayer yet (orbit travel). The server owner can allow it for testing."));
        Assert.That(UnsafeActionTable.Get("ORBIT-TRAVEL").GuideLine, Is.EqualTo("Gravships and orbit"));
        Assert.Throws<KeyNotFoundException>(() => UnsafeActionTable.Get("NOPE"));
    }

    [Test]
    public void EveryGuardClass_IsListed_AndEveryListedClassExists()
    {
        var inFolder = GuardClasses().Select(c => c.Identifier.Text).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var listed = UnsafeActionTable.All.SelectMany(e => e.PatchClasses).OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        Assert.That(listed, Is.Unique);
        Assert.That(inFolder, Is.EqualTo(listed));
    }

    [Test]
    public void EveryGuardPostfix_StartsWithTheInterfaceReturn()
    {
        var classes = GuardClasses();
        Assert.That(classes, Is.Not.Empty);
        foreach (var guard in classes)
        {
            var methods = guard.Members.OfType<MethodDeclarationSyntax>().ToList();
            var postfixes = methods.Where(m => m.Identifier.Text == "Postfix").ToList();
            Assert.That(postfixes, Has.Count.EqualTo(1), guard.Identifier.Text);
            // A guard of a pair (UnsafeActionPairs) also has a Prepare that answers the pair's one verdict.
            Assert.That(methods.Select(m => m.Identifier.Text).Where(n => n != "Prepare"), Is.EquivalentTo(new[] { "Postfix" }),
                $"{guard.Identifier.Text} has only its Postfix");
            var body = postfixes[0].Body;
            Assert.That(body, Is.Not.Null, $"{guard.Identifier.Text}.Postfix has a block body");
            Assert.That(body!.Statements[0].ToString(), Is.EqualTo("if (!Multiplayer.InInterface) return;"),
                guard.Identifier.Text);
        }
    }

    [Test]
    public void EveryGuardClass_HoldsItsTableId()
    {
        var classes = GuardClasses().ToDictionary(c => c.Identifier.Text);
        foreach (var entry in UnsafeActionTable.All)
        foreach (var name in entry.PatchClasses)
        {
            Assert.That(classes, Does.ContainKey(name));
            var ids = classes[name].Members.OfType<FieldDeclarationSyntax>()
                .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)) &&
                            f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword)))
                .SelectMany(f => f.Declaration.Variables)
                .Where(v => v.Identifier.Text == "Id")
                .Select(v => v.Initializer?.Value.ToString())
                .ToList();
            Assert.That(ids, Is.EqualTo(new[] { "\"" + entry.Id + "\"" }), name);
        }
    }

    [Test]
    public void NoGuardCallsASyncedOrSimulationMethod()
    {
        foreach (var file in GuardFiles())
        {
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            var calls = ClientSource.Calls(root);
            var names = root.DescendantNodes().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text).ToList();
            foreach (var word in Forbidden)
            {
                Assert.That(calls, Has.None.Contains(word), $"{Path.GetFileName(file)} calls {word}");
                Assert.That(names, Has.None.EqualTo(word), $"{Path.GetFileName(file)} names {word}");
            }
        }
    }

    // The cancels in UnsafeActionCancels.cs run inside the simulation by design and patch the ordered-job methods; the
    // table lists them as CancelClasses and UnsafeActionCancelTest checks them. The launch ritual's cancels are outside
    // this folder, so no guard check reads them.
    private const string CancelFile = "UnsafeActionCancels.cs";

    private static IEnumerable<string> GuardFiles()
    {
        var folder = Path.GetDirectoryName(ClientSource.File("Guardrails/UnsafeActions.cs"))!;
        return Directory.GetFiles(folder, "*.cs").Where(f => Path.GetFileName(f) != CancelFile)
            .OrderBy(f => f, StringComparer.Ordinal);
    }

    private static List<ClassDeclarationSyntax> GuardClasses() =>
        GuardFiles()
            .SelectMany(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot().DescendantNodes()
                .OfType<ClassDeclarationSyntax>())
            .Where(c => c.AttributeLists.SelectMany(l => l.Attributes)
                .Any(a => Regex.IsMatch(a.Name.ToString(), @"^(HarmonyLib\.)?HarmonyPatch(Attribute)?$")))
            .ToList();
}
