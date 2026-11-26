using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// RIT-1 (DLC audit 1118, upstream 84fdc8a9): TryAssignAnyRole reads the static rolesGroupedTmp, which only a client
// that draws the ritual window fills. Two clicks reach it. The Spectators row's left click calls the synced
// TryAssignAnyRole directly. The Not participating row's left click is the synced DrawPawnListInternal lambda 2: it
// calls CannotAssignReason, then TryAssignAnyRole, else TryAssignSpectate, so its TryAssignAnyRole runs inside the
// command. So each of the four sync registrations (TryAssignAnyRole and lambda 2, for both widgets) refreshes that list
// from the widget's assignments before the call runs, and every client assigns the same role. The issuer's ritual proxy
// reuses the session's assignments, so its PostOpen must not run FillPawns on them again while the command runs. The
// loader needs the game's assemblies and this project cannot reference it, so these tests read the loader's and the
// client's source.
[TestFixture]
public class RitualRoleSyncWiringTest
{
    private const string Loader = "SyncRituals.cs";
    private const string Patches = "Persistent/RitualPatches.cs";
    private const string AnyRole = "TryAssignAnyRole";
    private const string NotParticipatingClick = "DrawPawnListInternal lambda 2";

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private static SyntaxNode LoaderRoot()
    {
        for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Source", "MultiplayerLoader", Loader);
            if (File.Exists(path)) return CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        }

        Assert.Fail($"Source/MultiplayerLoader/{Loader} not found above {TestContext.CurrentContext.TestDirectory}");
        return null!;
    }

    private static MethodDeclarationSyntax LoaderMethod(string name)
    {
        var methods = LoaderRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == name &&
                        m.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text == "SyncRituals")
            .ToList();
        Assert.That(methods, Has.Count.EqualTo(1), $"SyncRituals.{name} in {Loader}");
        return methods[0];
    }

    // The synced method a Register call names: nameof(...TryAssignAnyRole), or the Not participating row's left click,
    // the lambda of DrawPawnListInternal that MpMethodUtil.GetLambda finds by its ordinal 2.
    private static bool Names(ArgumentSyntax method, string target)
    {
        var text = Squash(method.ToString());
        return target switch
        {
            AnyRole => text.StartsWith("nameof(", StringComparison.Ordinal) &&
                       text.EndsWith("." + AnyRole + ")", StringComparison.Ordinal),
            NotParticipatingClick => text.StartsWith("MpMethodUtil.GetLambda(", StringComparison.Ordinal) &&
                              text.Contains(".DrawPawnListInternal),", StringComparison.Ordinal) &&
                              text.Contains("lambdaOrdinal:2)", StringComparison.Ordinal),
            _ => throw new ArgumentException(target)
        };
    }

    [TestCase(AnyRole, "PawnRitualRoleSelectionWidget", "RitualRole")]
    [TestCase(AnyRole, "PawnPsychicRitualRoleSelectionWidget", "PsychicRitualRoleDef")]
    [TestCase(NotParticipatingClick, "PawnRitualRoleSelectionWidget", "RitualRole")]
    [TestCase(NotParticipatingClick, "PawnPsychicRitualRoleSelectionWidget", "PsychicRitualRoleDef")]
    public void TheSyncedCallRefreshesTheWidgetsRoleGroupsFirst(string target, string widget, string role)
    {
        var registrations = LoaderMethod("ApplyPrepatches").DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == "Register")
            .Select(i => i.ArgumentList.Arguments)
            .Where(a => a.Count >= 3 && Names(a[1], target) && Squash(a[2].ToString()) == $"typeof({widget})")
            .ToList();

        Assert.That(registrations, Has.Count.EqualTo(1), $"{target} for {widget}");
        var args = registrations[0];
        Assert.That(args, Has.Count.EqualTo(4), $"{target} for {widget} has a post process");
        Assert.That(Squash(args[3].ToString()), Is.EqualTo($"m=>m.SetPreInvoke(RefreshRoleGroups<{role}>)"),
            $"{target} for {widget} refreshes the {role} groups before it runs");
    }

    // Register's second pass (module == null) creates each SyncMethod and must hand it to the registration's post
    // process. That call sets the four pre-invokes above and the TryAssign and TryAssignReplace argument transforms;
    // without it no pre-invoke is ever set and the checks above still pass.
    [Test]
    public void RegisterHandsThePostProcessToTheNewSyncMethod()
    {
        var registers = LoaderMethod("ApplyPrepatches").DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .Where(f => f.Identifier.Text == "Register")
            .ToList();
        Assert.That(registers, Has.Count.EqualTo(1), "the Register local function of SyncRituals.ApplyPrepatches");
        var register = registers[0];

        var postProcess = register.ParameterList.Parameters.Last();
        Assert.That($"{postProcess.Type} {postProcess.Identifier.Text}",
            Is.EqualTo("Action<ISyncMethodForPrepatcher> postProcess"));

        var passes = register.Body!.Statements.OfType<IfStatementSyntax>()
            .Where(s => Squash(s.Condition.ToString()) == "module!=null")
            .ToList();
        Assert.That(passes, Has.Count.EqualTo(1), "Register splits its two passes on module != null");
        Assert.That(passes[0].Else?.Statement, Is.InstanceOf<BlockSyntax>(), "Register's second pass");
        Assert.That(((BlockSyntax)passes[0].Else!.Statement).Statements.Select(s => Squash(s.ToString())),
            Is.EqualTo(new[]
            {
                "varnewSyncMethod=(ISyncMethodForPrepatcher)syncMethod.Invoke(null,[derivedType,method,null]);",
                "postProcess?.Invoke(newSyncMethod);",
                "syncMethodsWithPrepatches.Add(newSyncMethod);"
            }));
    }

    [Test]
    public void TheRefreshRebuildsTheListFromTheTargetsAssignments()
    {
        var refresh = LoaderMethod("RefreshRoleGroups");
        var role = refresh.TypeParameterList!.Parameters.Single().Identifier.Text;
        var target = refresh.ParameterList.Parameters[0].Identifier.Text;
        var list = $"PawnRoleSelectionWidgetBase<{role}>.rolesGroupedTmp";

        Assert.That(refresh.Body, Is.Not.Null);
        Assert.That(refresh.Body!.Statements.Select(s => Squash(s.ToString())), Is.EqualTo(new[]
        {
            $"{list}.Clear();",
            $"{list}.AddRange(((PawnRoleSelectionWidgetBase<{role}>){target}).assignments.RoleGroups());"
        }));
    }

    [Test]
    public void TheProxyNeverRunsPostOpenAgain()
    {
        var prefix = ClientSource.Method(Patches, "PreventRepeatedRitualPostOpenCalls", "Prefix");

        // Harmony passes the dialog by the parameter name __instance.
        Assert.That(prefix.ParameterList.Parameters.Select(p => $"{p.Type} {p.Identifier.Text}"),
            Is.EqualTo(new[] { "Dialog_BeginRitual __instance" }));
        Assert.That(prefix.ExpressionBody, Is.Not.Null);
        Assert.That(Squash(prefix.ExpressionBody!.Expression.ToString()),
            Is.EqualTo("Multiplayer.Client==null||(__instanceisnotRitualBeginProxy&&Multiplayer.ExecutingCmds)"));
    }
}
