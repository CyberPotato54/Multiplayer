using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Tests;

// IDEO-2. FoodUtility.ideoIngestThoughtsCache (decompile RimWorld/FoodUtility.cs:45, filled :1082-1085) keeps each
// ideoligion's food precepts under the Ideo object and is cleared nowhere in the game. The synced reform
// IdeoDevelopmentUtility.ApplyChangesToIdeo copies the new ideoligion into the same object (decompile :153), so a PC
// that filled the cache before the reform kept the old precepts' thoughts. The postfix drops the reformed ideoligion's
// entry on every PC. It is run against stand-ins; its target is pinned by its source.
[TestFixture]
public class IdeoReformCacheTest
{
    private const string Source = "Patches/IdeoReformCache.cs";
    private const string PatchClass = "IdeoReformClearsFoodThoughts";

    private const string Stubs = """
        public class Ideo { }
        public static class FoodUtility
        {
            public static Dictionary<Ideo, object> ideoIngestThoughtsCache = new Dictionary<Ideo, object>();
        }
        public static class Multiplayer { public static object Client; }
        """;

    private static (ImplCompile.Compiled code, object reformed, object other, System.Collections.IDictionary cache) TwoCached()
    {
        var code = ImplCompile.Compile(Stubs, ClientSource.Method(Source, PatchClass, "Postfix"));
        var reformed = Activator.CreateInstance(code.Stub("Ideo"))!;
        var other = Activator.CreateInstance(code.Stub("Ideo"))!;
        var cache = code.Field<System.Collections.IDictionary>("FoodUtility", "ideoIngestThoughtsCache");
        cache[reformed] = "old precepts";
        cache[other] = "other precepts";
        return (code, reformed, other, cache);
    }

    [Test]
    public void AReform_DropsTheIdeosEntryOnly()
    {
        var (code, reformed, other, cache) = TwoCached();
        code.Set("Multiplayer", "Client", new object());

        code.Call("Postfix", reformed);

        Assert.That(cache.Contains(reformed), Is.False, "the reformed ideoligion refills from its new precepts");
        Assert.That(cache.Contains(other), Is.True);
    }

    [Test]
    public void WithoutAClient_LeavesTheCache()
    {
        var (code, reformed, other, cache) = TwoCached();

        code.Call("Postfix", reformed);

        Assert.That(cache.Contains(reformed), Is.True);
        Assert.That(cache.Contains(other), Is.True);
    }

    [Test]
    public void ThePostfix_TargetsTheSyncedReform()
    {
        var patch = ClientSource.Root(Source).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == PatchClass);
        var attribute = string.Concat(patch.AttributeLists.Single().ToString().Where(c => !char.IsWhiteSpace(c)));

        Assert.That(attribute, Is.EqualTo(
            "[HarmonyPatch(typeof(IdeoDevelopmentUtility),nameof(IdeoDevelopmentUtility.ApplyChangesToIdeo))]"));

        // Harmony binds the postfix's parameter by name to the reform's first parameter, the ideoligion it changes
        var postfix = ClientSource.Method(Source, PatchClass, "Postfix");
        Assert.That(postfix.ParameterList.Parameters.Select(p => p.ToString()), Is.EqualTo(new[] { "Ideo ideo" }));
    }
}
