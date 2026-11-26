using System.Diagnostics;
using System.Text;
using Multiplayer.Common.Exchange;

namespace Tests.Exchange
{
    internal sealed class IlScanSample
    {
        public static int counter;
        public int field;
        public List<string> names = new();
        public static int Abs(List<int> list) { list.Add(1); return Math.Abs(-1); }
        public void Store() => field = 2;
        public object Make() => new StringBuilder();
        public Func<int> Lambda() => () => Math.Max(1, 2);
        public ref int Address() => ref field;
    }
}

namespace Tests.Exchange.Shapes
{
    [Obsolete]
    internal sealed class IlShapeSample : IDisposable
    {
        [DebuggerStepThrough]
        public void Dispose() { }
    }
}

namespace Tests.Exchange
{
    [TestFixture]
    public class IlCallScannerTest
    {
        private static string Path => typeof(IlScanSample).Assembly.Location;

        [Test]
        public void Scan_ReportsCallsNewObjectsStoresAndAddresses()
        {
            var uses = IlCallScanner.Scan(Path, ["Tests.Exchange.IlScanSample"]);

            Assert.That(uses, Does.Contain(new IlUse(IlUseKind.Call, "System.Collections.Generic.List::Add",
                "Tests.Exchange.IlScanSample::Abs")));
            Assert.That(uses, Does.Contain(new IlUse(IlUseKind.Call, "System.Math::Abs",
                "Tests.Exchange.IlScanSample::Abs")));
            Assert.That(uses, Does.Contain(new IlUse(IlUseKind.Store, "Tests.Exchange.IlScanSample::field",
                "Tests.Exchange.IlScanSample::Store")));
            Assert.That(uses, Does.Contain(new IlUse(IlUseKind.NewObject, "System.Text.StringBuilder::.ctor",
                "Tests.Exchange.IlScanSample::Make")));
            Assert.That(uses, Does.Contain(new IlUse(IlUseKind.Address, "Tests.Exchange.IlScanSample::field",
                "Tests.Exchange.IlScanSample::Address")));
            Assert.That(uses.Any(u => u is { Kind: IlUseKind.Call, Member: "System.Math::Max" }
                                      && u.Method.StartsWith("Tests.Exchange.IlScanSample/")), Is.True);
        }

        [Test]
        public void Scan_MethodFilter_KeepsTheMethodAndItsLambdas()
        {
            var uses = IlCallScanner.Scan(Path, ["Tests.Exchange.IlScanSample"], "Lambda");

            var outside = uses.Where(u => u.Kind == IlUseKind.Call && !u.Member.StartsWith("Tests.Exchange."))
                .Select(u => u.Member).Distinct().ToList();
            Assert.That(outside, Is.EqualTo(new[] { "System.Math::Max" }));
            Assert.That(uses.Any(u => u.Method.Contains("<Lambda>")), Is.True);
            Assert.That(uses.Any(u => u.Method.EndsWith("::Abs") || u.Method.EndsWith("::Store")
                                      || u.Method.EndsWith("::Make") || u.Method.EndsWith("::Address")), Is.False);
        }

        [Test]
        public void Scan_ThrowsForAMissingType()
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                IlCallScanner.Scan(Path, ["Tests.Exchange.NoSuchType"]));
            Assert.That(ex!.Message, Does.Contain("NoSuchType"));
        }

        [Test]
        public void FieldTypes_NamesGenericArguments()
        {
            var fields = IlCallScanner.FieldTypes(Path, "Tests.Exchange.IlScanSample");

            Assert.That(fields, Does.Contain(("names", "System.Collections.Generic.List<System.String>")));
            Assert.That(fields, Does.Contain(("field", "System.Int32")));
            Assert.That(fields, Does.Contain(("counter", "System.Int32")));
        }

        [Test]
        public void FieldTypes_StaticOnly_ListsTheStaticFields()
        {
            var fields = IlCallScanner.FieldTypes(Path, "Tests.Exchange.IlScanSample", staticOnly: true);

            Assert.That(fields, Is.EqualTo(new[] { ("counter", "System.Int32") }));
        }

        [Test]
        public void FieldTypes_ThrowsForAMissingType()
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                IlCallScanner.FieldTypes(Path, "Tests.Exchange.NoSuchType"));
            Assert.That(ex!.Message, Does.Contain("NoSuchType"));
        }

        [Test]
        public void TypeShapes_ListsBaseInterfacesAndAttributes()
        {
            var shapes = IlCallScanner.TypeShapes(Path, "Tests.Exchange.Shapes");

            Assert.That(shapes, Has.Count.EqualTo(1));
            var shape = shapes[0];
            Assert.That(shape.Name, Is.EqualTo("Tests.Exchange.Shapes.IlShapeSample"));
            Assert.That(shape.BaseType, Is.EqualTo("System.Object"));
            Assert.That(shape.Interfaces, Is.EqualTo(new[] { "System.IDisposable" }));
            Assert.That(shape.AttributeTypes, Does.Contain("System.ObsoleteAttribute"));
            Assert.That(shape.AttributeTypes, Does.Not.Contain("System.Diagnostics.DebuggerStepThroughAttribute"));
            Assert.That(shape.MemberAttributeTypes, Does.Contain("System.Diagnostics.DebuggerStepThroughAttribute"));
        }

        [Test]
        public void CommonExchangeTypes_AddNothingTheJoinCheckCounts()
        {
            var shapes = IlCallScanner.TypeShapes(typeof(StockItem).Assembly.Location, "Multiplayer.Common.Exchange");

            var names = shapes.Select(s => s.Name).ToList();
            Assert.That(names, Does.Contain("Multiplayer.Common.Exchange.StockItem"));
            Assert.That(names, Does.Contain("Multiplayer.Common.Exchange.StockSnapshot"));
            Assert.That(StockCallTable.ShapeOffenders(shapes, ["System.Object", "System.ValueType", "System.Enum"]),
                Is.Empty);
        }
    }
}
