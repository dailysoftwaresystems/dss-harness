using System.Globalization;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The tests a change affects: what a changed declaration, file or project reaches and what it does not, and the path,
/// the changes and the old side each test is told by. What cannot be told is <see cref="CodebaseAffectedDoubtTests"/>'s.
/// </summary>
public sealed class CodebaseAffectedTests
{
    private const string Cart = "src/Cart.cs";

    // ---- Declarations ----

    /// <summary>
    /// A member's change is followed to what calls it, and to what reads or writes it - a field, a property, a constant -
    /// and to nothing else of its type: a test that only makes a value of the type names none of its members.
    /// </summary>
    [Theory]
    [InlineData("Add()", "Adds")]
    [InlineData("Count", "Adds,HasRoom")]
    [InlineData("Most", "HasRoom")]
    [InlineData("Made", "Counts")]
    [InlineData("_count", "Adds,HasRoom")]
    [InlineData("Alone()", "")]
    public void AMember_IsFollowedToWhatCallsReadsOrWritesIt(string member, string tests)
    {
        var tree = AffectedTree.Of(
            (Cart, """
                namespace Shop;

                public class Cart
                {
                    public const int Most = 5;
                    public static int Made;
                    private int _count;
                    public int Count => _count;
                    public void Add() { _count++; }
                    public int Room() => Most - Count;
                    public void Alone() { }
                }
                """),
            ("tests/CartTests.cs", """
                using Shop;

                public class CartTests
                {
                    [Fact] public void Adds() { var cart = new Cart(); cart.Add(); Assert.Equal(1, cart.Count); }
                    [Fact] public void HasRoom() { Assert.Equal(5, new Cart().Room()); }
                    [Fact] public void Starts() { Assert.NotNull(new Cart()); }
                    [Fact] public void Counts() { Assert.Equal(0, Cart.Made); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(Tests("CartTests", tests), AffectedTree.Named(tree.Affected(Cart, $"csharp:Shop.Cart.{member}").Tests));
    }

    /// <summary>
    /// A type's own head, what is made with it - a constructor, a field's initializer - and what disposes of it are
    /// followed to whatever makes or names it, to the types built on it, and to the tests of each; a test that calls its
    /// static member alone is reached by that member alone, for a change of the type's head is none of what it declares.
    /// </summary>
    [Theory]
    [InlineData("csharp:Shop.Cart", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart.Cart()", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart._lines", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart.Dispose()", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart.Sum()", "Sums")]
    [InlineData("csharp:Shop.Line", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Line.Line()", "Boxes,Makes,Names")]
    public void AType_IsFollowedToWhatMakesOrNamesIt(string changed, string tests)
    {
        var tree = AffectedTree.Of(
            (Cart, """
                namespace Shop;

                public class Cart : IDisposable
                {
                    private readonly Line _lines = new();
                    public Cart() { }
                    public void Dispose() { }
                    public static int Sum() => 1;
                }

                public class Box : Cart { }
                """),
            ("src/Line.cs", "namespace Shop;\n\npublic class Line { public Line() { } }\n"),
            ("tests/CartTests.cs", """
                using Shop;

                public class CartTests
                {
                    [Fact] public void Makes() { using var cart = new Cart(); }
                    [Fact] public void Names() { Assert.IsType<Cart>(null); }
                    [Fact] public void Boxes() { _ = new Box(); }
                    [Fact] public void Sums() { Assert.Equal(1, Cart.Sum()); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(Tests("CartTests", tests), AffectedTree.Named(tree.Affected(Cart, changed).Tests));
    }

    /// <summary>
    /// What C# runs by a contract and by no name the code writes - an operator, a conversion, an indexer, what a
    /// <c>foreach</c> calls, a value's text - is followed to whatever makes or names its type, as its constructor is: no
    /// reference names it, so with no such step a change to it would reach no test.
    /// </summary>
    [Theory]
    [InlineData("csharp:Shop.Money.operator +(Money,Money)")]
    [InlineData("csharp:Shop.Money.implicit operator int(Money)")]
    [InlineData("csharp:Shop.Money.this[int]")]
    [InlineData("csharp:Shop.Money.GetEnumerator()")]
    [InlineData("csharp:Shop.Money.ToString()")]
    public void WhatTheLanguageRunsByNoName_IsFollowedToWhatMakesOrNamesItsType(string changed)
    {
        var tree = AffectedTree.Of(
            ("src/Money.cs", """
                namespace Shop;

                public class Money
                {
                    public int Cents;
                    public static Money operator +(Money left, Money right) => left;
                    public static implicit operator int(Money money) => money.Cents;
                    public int this[int at] => Cents;
                    public IEnumerator<int> GetEnumerator() { yield return Cents; }
                    public override string ToString() => string.Empty;
                }
                """),
            ("tests/MoneyTests.cs", """
                using Shop;

                public class MoneyTests
                {
                    [Fact] public void Adds() { var sum = new Money() + new Money(); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(["csharp:MoneyTests.Adds()"], AffectedTree.Named(tree.Affected("src/Money.cs", changed).Tests));
    }

    /// <summary>
    /// Two assemblies that each declare a class of one full name are two nodes, each the declaration its own project's compiler
    /// binds: a change of one reaches the tests of the project built on it, and only those - never the other's, whose code
    /// names a class of the same name. A namespace, which no assembly owns, is one node of its name in each file, every block
    /// of it in a file one.
    /// </summary>
    [Fact]
    public void TwoAssembliesDeclaringOneFullName_AreTwoNodes_EachReachingItsOwnTestsAlone()
    {
        var library = new MsbuildProject().Text;
        var tree = AffectedTree.BoundByProjects(
            ("src/Retail/Retail.csproj", library),
            ("src/Retail/Prices.cs", "namespace Shop\n{\n    public class Prices { public int Of() => 1; }\n}\n\nnamespace Shop\n{\n    public class Tags { }\n}\n"),
            ("src/Wholesale/Wholesale.csproj", library),
            ("src/Wholesale/Prices.cs", "namespace Shop;\n\npublic class Prices { public int Of() => 2; }\n"),
            ("tests/Retail.Tests/Retail.Tests.csproj", new MsbuildProject { References = ["../../src/Retail/Retail.csproj"], Packages = ["xunit.v3"] }.Text),
            ("tests/Retail.Tests/RetailTests.cs", "public class RetailTests { [Fact] public void Prices() => new Shop.Prices().Of(); }\n"),
            ("tests/Wholesale.Tests/Wholesale.Tests.csproj", new MsbuildProject { References = ["../../src/Wholesale/Wholesale.csproj"], Packages = ["xunit.v3"] }.Text),
            ("tests/Wholesale.Tests/WholesaleTests.cs", "public class WholesaleTests { [Fact] public void Prices() => new Shop.Prices().Of(); }\n"));

        Assert.Equal(["csharp:/Retail.Tests/RetailTests.Prices()"], AffectedTree.Named(tree.Affected("src/Retail/Prices.cs", "csharp:/Retail/Shop.Prices.Of()").Tests));
        Assert.Equal(["csharp:/Retail.Tests/RetailTests.Prices()"], AffectedTree.Named(tree.Affected("src/Retail/Prices.cs", "csharp:/Retail/Shop.Prices").Tests));
        Assert.Equal(["csharp:/Wholesale.Tests/WholesaleTests.Prices()"], AffectedTree.Named(tree.Affected("src/Wholesale/Prices.cs", "csharp:/Wholesale/Shop.Prices.Of()").Tests));
        Assert.Equal(
            ["csharp:Shop", "csharp:Shop"],
            new[] { "src/Retail/Prices.cs", "src/Wholesale/Prices.cs" }.Select(path => tree.Queries.ExtractOf(path)!.Nodes.Single(node => node.Kind == CodeNodeKinds.Namespace).Id.Whole()));
    }

    /// <summary>
    /// Two projects of the repository that build assemblies of one name - an Api in each of two services - are two units: what
    /// each declares is named under its assembly and its project's file by its path from the root, so one full name declared
    /// in each is two nodes, and a change of one reaches the tests built on its own project alone, never one node the two
    /// share whose facts either may hold. A project whose assembly's name no other builds keeps its name alone. Red where the
    /// unit is the assembly's name alone: the two are one node.
    /// </summary>
    [Fact]
    public void TwoProjectsBuildingOneAssemblyName_AreTwoUnits_EachDeclarationANodeOfItsOwn_ReachingItsOwnTestsAlone()
    {
        const string Orders = "csharp:/Api?services/orders/Api/Api.csproj?/";
        const string Billing = "csharp:/Api?services/billing/Api/Api.csproj?/";
        var library = new MsbuildProject().Text;
        var tree = AffectedTree.BoundByProjects(
            ("services/orders/Api/Api.csproj", library),
            ("services/orders/Api/Handler.cs", "namespace Api;\n\npublic class Handler { public int Of() => 1; }\n"),
            ("services/billing/Api/Api.csproj", library),
            ("services/billing/Api/Handler.cs", "namespace Api;\n\npublic class Handler { public int Of() => 2; }\n"),
            ("tests/Orders.Tests/Orders.Tests.csproj", new MsbuildProject { References = ["../../services/orders/Api/Api.csproj"], Packages = ["xunit.v3"] }.Text),
            ("tests/Orders.Tests/OrdersTests.cs", "public class OrdersTests { [Fact] public void Handles() => new Api.Handler().Of(); }\n"),
            ("tests/Billing.Tests/Billing.Tests.csproj", new MsbuildProject { References = ["../../services/billing/Api/Api.csproj"], Packages = ["xunit.v3"] }.Text),
            ("tests/Billing.Tests/BillingTests.cs", "public class BillingTests { [Fact] public void Handles() => new Api.Handler().Of(); }\n"));

        Assert.Equal([$"{Orders}Api.Handler", $"{Orders}Api.Handler.Of()"], Declared(tree, "services/orders/Api/Handler.cs"));
        Assert.Equal([$"{Billing}Api.Handler", $"{Billing}Api.Handler.Of()"], Declared(tree, "services/billing/Api/Handler.cs"));
        Assert.Equal(["csharp:/Orders.Tests/OrdersTests", "csharp:/Orders.Tests/OrdersTests.Handles()"], Declared(tree, "tests/Orders.Tests/OrdersTests.cs"));
        Assert.Equal(["csharp:/Orders.Tests/OrdersTests.Handles()"], AffectedTree.Named(tree.Affected("services/orders/Api/Handler.cs", $"{Orders}Api.Handler.Of()").Tests));
        Assert.Equal(["csharp:/Billing.Tests/BillingTests.Handles()"], AffectedTree.Named(tree.Affected("services/billing/Api/Handler.cs", $"{Billing}Api.Handler.Of()").Tests));
    }

    /// <summary>
    /// Two test projects of one assembly name - a Tests project in each of two folders, each with a UnitTest1 - are two units:
    /// each test is a node of its own, reached by a change of the code its own project calls alone. Red where the unit is
    /// the assembly's name alone: the two tests are one node, reached by a change of either side's code.
    /// </summary>
    [Fact]
    public void TwoTestProjectsOfOneAssemblyName_AreTwoUnits_EachTestReachedByWhatItsOwnProjectCallsAlone()
    {
        var library = new MsbuildProject().Text;
        var tree = AffectedTree.BoundByProjects(
            ("orders/Lib/Orders.csproj", library),
            ("orders/Lib/Prices.cs", "public static class OrderPrices { public static int Of() => 1; }\n"),
            ("orders/Tests/Tests.csproj", new MsbuildProject { References = ["../Lib/Orders.csproj"], Packages = ["xunit.v3"] }.Text),
            ("orders/Tests/UnitTest1.cs", "public class UnitTest1 { [Fact] public void Test() => OrderPrices.Of(); }\n"),
            ("billing/Lib/Billing.csproj", library),
            ("billing/Lib/Prices.cs", "public static class BillPrices { public static int Of() => 2; }\n"),
            ("billing/Tests/Tests.csproj", new MsbuildProject { References = ["../Lib/Billing.csproj"], Packages = ["xunit.v3"] }.Text),
            ("billing/Tests/UnitTest1.cs", "public class UnitTest1 { [Fact] public void Test() => BillPrices.Of(); }\n"));

        Assert.Equal(["csharp:/Tests?orders/Tests/Tests.csproj?/UnitTest1.Test()"], AffectedTree.Named(tree.Affected("orders/Lib/Prices.cs", "csharp:/Orders/OrderPrices.Of()").Tests));
        Assert.Equal(["csharp:/Tests?billing/Tests/Tests.csproj?/UnitTest1.Test()"], AffectedTree.Named(tree.Affected("billing/Lib/Prices.cs", "csharp:/Billing/BillPrices.Of()").Tests));
    }

    /// <summary>The ids of what the file at <paramref name="path"/> of <paramref name="tree"/> declares but a namespace, in its order.</summary>
    private static IReadOnlyList<string> Declared(AffectedTree tree, string path)
        => [.. tree.Queries.ExtractOf(path)!.Nodes.Where(node => node.Kind != CodeNodeKinds.Namespace).Select(node => node.Id.Whole())];

    /// <summary>
    /// A file each framework of a project's builds compiles is one node of each declaration under the project's assembly,
    /// holding what every framework's bind says of it - the union of their facts: a test only one framework's defines take in
    /// is a test the graph holds, and what it calls reaches it; a method each build compiles that only one build's defines
    /// make a test is a test; whichever framework's build is bound first. Red where the first build's nodes alone are kept -
    /// one of the tests only one build declares is none - or the first's facts of a node both declare: one of the methods
    /// only one build makes a test is none. A test every framework's build compiles is picked once, not once a framework.
    /// </summary>
    [Fact]
    public void ATestOnlyOneFrameworksBuildCompiles_IsReached_ThroughThatBuildsBind()
    {
        const string Tests = """
            namespace Shop;

            public class PricesTests
            {
                [Fact] public void Each() => Prices.Of();
            #if NET8_0
                [Fact] public void Older() => Prices.Of();
            #endif
            #if NET10_0
                [Fact] public void Newer() => Prices.Twice();
            #endif

            #if NET8_0
                [Fact]
            #endif
                public void OlderOnly() => Prices.Of();

            #if NET10_0
                [Fact]
            #endif
                public void NewerOnly() => Prices.Twice();
            }
            """;
        var tree = AffectedTree.BoundByProjects(
            ("src/Shop/Shop.csproj", new MsbuildProject { Frameworks = ["net10.0", "net8.0"], Packages = ["xunit.v3"] }.Text),
            ("src/Shop/Prices.cs", "namespace Shop;\n\npublic static class Prices\n{\n    public static int Of() => 1;\n\n    public static int Twice() => 2;\n}\n"),
            ("src/Shop/PricesTests.cs", Tests));

        Assert.Equal(
            ["csharp:/Shop/Shop.PricesTests.Each()", "csharp:/Shop/Shop.PricesTests.Older()", "csharp:/Shop/Shop.PricesTests.OlderOnly()"],
            AffectedTree.Named(tree.Affected("src/Shop/Prices.cs", "csharp:/Shop/Shop.Prices.Of()").Tests));
        Assert.Equal(
            ["csharp:/Shop/Shop.PricesTests.Newer()", "csharp:/Shop/Shop.PricesTests.NewerOnly()"],
            AffectedTree.Named(tree.Affected("src/Shop/Prices.cs", "csharp:/Shop/Shop.Prices.Twice()").Tests));
        Assert.Equal(
            ["csharp:/Shop/Shop.PricesTests.Each()", "csharp:/Shop/Shop.PricesTests.Newer()", "csharp:/Shop/Shop.PricesTests.NewerOnly()", "csharp:/Shop/Shop.PricesTests.Older()", "csharp:/Shop/Shop.PricesTests.OlderOnly()"],
            tree.Queries.ExtractOf("src/Shop/PricesTests.cs")!.Nodes.Where(node => node.Test).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member of a type built on a type outside the tree is called by code outside it only through what that type
    /// declares: an override, as the compiler binds it to what it overrides there, is reached from what makes a value of its
    /// type, which may hand it there; a member it declares besides, from what calls it alone. Of a file no compiler binds,
    /// nothing says what an override answers for, and it is reached from what calls it alone.
    /// </summary>
    [Fact]
    public void AMemberOfATypeBuiltOnOneOutside_IsCalledFromOutside_OnlyWhereItAnswersForThatOne()
    {
        (string, string)[] files =
        [
            ("src/Worker.cs", "public class Worker : System.Collections.ObjectModel.Collection<int> { protected override void ClearItems() { } public void Plain() { } }\n"),
            ("tests/WorkerTests.cs", "using Xunit;\npublic class WorkerTests { [Fact] public void Makes() { _ = new Worker(); } [Fact] public void Plains() { new Worker().Plain(); } [Fact] public void Other() { } }\n"),
        ];
        var tree = AffectedTree.Bound(files);

        Assert.Equal(["csharp:/Tree/WorkerTests.Makes()", "csharp:/Tree/WorkerTests.Plains()"], AffectedTree.Named(tree.Affected("src/Worker.cs", "csharp:/Tree/Worker.ClearItems()").Tests));
        Assert.Equal(["csharp:/Tree/WorkerTests.Plains()"], AffectedTree.Named(tree.Affected("src/Worker.cs", "csharp:/Tree/Worker.Plain()").Tests));
        Assert.Empty(AffectedTree.Of(files).Affected("src/Worker.cs", "csharp:Worker.ClearItems()").Tests);
    }

    /// <summary>
    /// A call on a value of a type outside the tree comes only to what is built on that type: a member of the tree's by its
    /// name, of a type built on another outside it, is none of it.
    /// </summary>
    [Fact]
    public void ACallOnAValueOfATypeOutside_ComesOnlyToWhatIsBuiltOnIt()
    {
        var tree = AffectedTree.Of(
            ("src/Closing.cs", "public class Lid : IDisposable { public void Dispose() { } } public class Job : BackgroundService { protected override Task ExecuteAsync(CancellationToken token) => Task.CompletedTask; public override void Dispose() { } } public static class Closing { public static void Close(IDisposable one) => one.Dispose(); }\n"),
            ("tests/ClosingTests.cs", "public class ClosingTests { [Fact] public void Closes() { Closing.Close(new Lid()); } }\n"));

        Assert.Equal(["csharp:ClosingTests.Closes()"], AffectedTree.Named(tree.Affected("src/Closing.cs", "csharp:Lid.Dispose()").Tests));
        Assert.Empty(tree.Affected("src/Closing.cs", "csharp:Job.Dispose()").Tests);
    }

    /// <summary>What a type runs for all of it and for no value, its static constructor, is of everything it declares, whatever makes it or not.</summary>
    [Fact]
    public void AStaticConstructor_IsOfEverythingItsTypeDeclares()
    {
        var tree = AffectedTree.Of(
            (Cart, "public class Cart { static Cart() { } public static int Sum() => 1; }\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Sums() { Assert.Equal(1, Cart.Sum()); } [Fact] public void Other() { } }\n"));

        Assert.Equal(["csharp:CartTests.Sums()"], AffectedTree.Named(tree.Affected(Cart, "csharp:Cart.static Cart()").Tests));
    }

    /// <summary>
    /// A change of what a call may come to by dispatch - an override, what answers an interface's member - is one for what
    /// both makes a value of its type and calls what it answers for, as a call of that comes to it on such a value alone: a
    /// test that makes one and calls what it answers for, or calls the member itself; never one that only makes one, nor
    /// one that calls what it answers for on a value it was given, nor one that makes another type that answers the same
    /// member. A change of the base's own member is one for each override too, for its signature is theirs, and for what
    /// calls it.
    /// </summary>
    [Theory]
    [InlineData("csharp:Shop.Round.Area()", "AsksARound,Rounds")]
    [InlineData("csharp:Shop.Square.Area()", "Squares")]
    [InlineData("csharp:Shop.Shape.Area()", "Asks,AsksARound,Rounds,Squares")]
    [InlineData("csharp:Shop.File.Save()", "Files")]
    [InlineData("csharp:Shop.IStore.Save()", "Disks,Files,Saves")]
    public void WhatAnswersForAMember_IsFollowedToWhatMakesItsType_AndToNothingElseThatAnswers(string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("src/Shapes.cs", """
                namespace Shop;

                public abstract class Shape { public abstract int Area(); }
                public class Round : Shape { public override int Area() => 3; }
                public class Square : Shape { public override int Area() => 4; }

                public interface IStore { void Save(); }
                public class File : IStore { public void Save() { } }
                public class Disk : IStore { public void Save() { } }

                public static class Asking
                {
                    public static int Ask(Shape shape) => shape.Area();
                    public static void Store(IStore store) { store.Save(); }
                }
                """),
            ("tests/ShapeTests.cs", """
                using Shop;

                public class ShapeTests
                {
                    [Fact] public void Asks() { Asking.Ask(null!); }
                    [Fact] public void AsksARound() { Asking.Ask(new Round()); }
                    [Fact] public void MakesARound() { _ = new Round(); }
                    [Fact] public void Rounds() { var round = new Round(); round.Area(); }
                    [Fact] public void Squares() { var square = new Square(); square.Area(); }
                    [Fact] public void Saves() { Asking.Store(null!); }
                    [Fact] public void Files() { var file = new File(); file.Save(); }
                    [Fact] public void Disks() { var disk = new Disk(); disk.Save(); }
                }
                """));

        Assert.Equal(Tests("ShapeTests", tests), AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests));
    }

    /// <summary>
    /// A ring of types, each overriding its base's member by calling the next base's on a value of the next type it makes -
    /// the last the first's - is gone past gate by gate: a change of the last's member reaches the test that makes the first
    /// and calls what it overrides, past every gate of the ring, and no other test; and the walk takes work linear in the ring
    /// (each step counted, by <see cref="LinearWork.Holds"/>), never a going over of the ring for each gate, as going over a
    /// strongly connected set again while a gate's halves come to hold more would, each gate reading a part another fills.
    /// </summary>
    [Fact]
    public void ARingOfGatesEachPassingWhatTheNextHolds_IsGonePastInWorkLinearInTheRing()
    {
        static string Name(int at) => string.Create(CultureInfo.InvariantCulture, $"{at:D4}");

        static AffectedTree Tree(int size)
            => AffectedTree.Of(
                ("src/Ring.cs", "namespace Shop;\n\npublic static class Start { public static string Run(B0000 first) => first.R0000(); }\n" + string.Concat(Enumerable.Range(0, size).Select(at =>
                    $"public abstract class B{Name(at)} {{ public abstract string R{Name(at)}(); }}\n"
                    + $"public class C{Name(at)} : B{Name(at)} {{ public override string R{Name(at)}() => Next{Name(at)}(new C{Name((at + 1) % size)}()); private static string Next{Name(at)}(B{Name((at + 1) % size)} next) => next.R{Name((at + 1) % size)}(); }}\n"))),
                ("tests/RingTests.cs", "using Shop;\n\npublic class RingTests { [Fact] public void Runs() { Start.Run(new C0000()); } [Fact] public void Other() { } }\n"));

        static string Last(int size) => $"csharp:Shop.C{Name(size - 1)}.R{Name(size - 1)}()";

        Assert.Equal(["csharp:RingTests.Runs()"], AffectedTree.Named(Tree(20).Affected("src/Ring.cs", Last(20)).Tests));
        LinearWork.Holds(
            size =>
            {
                var tree = Tree(size);
                return () => tree.Affected("src/Ring.cs", Last(size));
            },
            20,
            "a ring of gates each passing what the next holds");
    }

    /// <summary>
    /// What answers for a member is reached where a call of what it answers for and a value of its type are both reached,
    /// a gate within a gate as well: so is what its code calls by dispatch in turn. A test of a composition root that makes
    /// every service runs a service's method only where it calls what that method answers for, by whatever way; one that
    /// calls what it answers for runs it only where it makes a value of the service's type, itself or by what it runs; and
    /// one that makes the value and calls what another type answers runs none of it. The path to a test past a gate says
    /// it does both.
    /// </summary>
    [Fact]
    public void WhatAnswersForAMember_IsReachedWhereACallOfWhatItAnswersForAndAValueOfItsTypeAreBothReached()
    {
        var tree = AffectedTree.Of(
            ("src/Jobs.cs", """
                namespace Shop;

                public interface IStore { void Save(); }
                public class Disk : IStore { public void Save() { } }
                public class Cloud : IStore { public void Save() { } }

                public interface IJob { void Run(); }
                public class SaveJob : IJob
                {
                    private readonly IStore _store;
                    public SaveJob(IStore store) { _store = store; }
                    public void Run() { _store.Save(); }
                }
                public class IdleJob : IJob { public void Run() { } }

                public class Root
                {
                    public IStore Store { get; } = new Disk();
                    public IJob Job { get; } = new SaveJob(new Disk());
                }
                """),
            ("tests/JobTests.cs", """
                using Shop;

                public class JobTests
                {
                    [Fact] public void Roots() { _ = new Root(); }
                    [Fact] public void RunsTheRootsJob() { IJob job = new Root().Job; job.Run(); }
                    [Fact] public void RunsADiskJob() { IJob job = new SaveJob(new Disk()); job.Run(); }
                    [Fact] public void RunsACloudJob() { IJob job = new SaveJob(new Cloud()); job.Run(); }
                    [Fact] public void RunsAnIdleJobByADisk() { _ = new Disk(); IJob job = new IdleJob(); job.Run(); }
                    [Fact] public void SavesToADisk() { IStore store = new Disk(); store.Save(); }
                }
                """));

        var affected = tree.Affected("src/Jobs.cs", "csharp:Shop.Disk.Save()");

        Assert.Equal(Tests("JobTests", "RunsADiskJob,RunsTheRootsJob,SavesToADisk"), AffectedTree.Named(affected.Tests));
        Assert.Equal(
            ["Shop.Disk.Save changed", "JobTests.RunsADiskJob calls what Shop.Disk.Save answers for and makes a value of a type that declares Shop.Disk.Save, itself or by what it runs"],
            AffectedTree.Said(affected.PathOf(affected.Tests.Single(test => test.Id == "csharp:JobTests.RunsADiskJob()"))));
    }

    /// <summary>
    /// What a record holds is read by the members its compiler makes, so what a property's or a field's code calls is
    /// followed to what calls one that reads it: its text each public one, its equality each field - an automatic property's -
    /// and never to what only makes the record. A file it names by a text is none's; a method's code, and a static member's,
    /// is followed to what names that alone.
    /// </summary>
    [Theory]
    [InlineData("src/Sums.cs", "csharp:/Tree/Sums.Sum()", "Prints")]
    [InlineData("src/Sums.cs", "csharp:/Tree/Sums.Kept()", "Same,Compares,Prints,Lines")]
    [InlineData("data/cart.txt", null, "")]
    [InlineData("src/Sums.cs", "csharp:/Tree/Sums.Most()", "")]
    [InlineData("src/Sums.cs", "csharp:/Tree/Sums.Text()", "")]
    [InlineData("src/Cart.cs", "csharp:/Tree/Cart._line", "Compares,Same")]
    [InlineData("src/Cart.cs", "csharp:/Tree/Cart.Total", "Prints")]
    [InlineData("src/Cart.cs", "csharp:/Tree/Cart.Text()", "")]
    public void WhatARecordHolds_IsFollowedToWhatRunsAMemberItsCompilerMakes(string path, string? changed, string tests)
    {
        var tree = AffectedTree.Bound(
            (Cart, """
                public record Cart
                {
                    private Line? _line;
                    public int Total => Sums.Sum();
                    public int Kept { get; init; } = Sums.Kept();
                    public string Read => System.IO.File.ReadAllText("data/cart.txt");
                    public static int Most => Sums.Most();
                    public string Text() => Sums.Text();
                }
                """),
            ("src/Line.cs", "public class Line { }\n"),
            ("src/Sums.cs", "public static class Sums { public static int Sum() => 1; public static int Kept() => 1; public static int Most() => 2; public static string Text() => string.Empty; }\n"),
            ("data/cart.txt", "text\n"),
            ("tests/CartTests.cs", "using Xunit;\npublic class CartTests { [Fact] public void Prints() { new Cart().ToString(); } [Fact] public void Same() { _ = new Cart() == new Cart(); } [Fact] public void Compares() { _ = new Cart().Equals((object)1); } [Fact] public void Lines() { _ = new Cart(); } [Fact] public void Other() { } }\n"));

        Assert.Equal(
            tests.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:/Tree/CartTests.{name}()").Order(StringComparer.Ordinal),
            AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    /// <summary>The parts of one type are one: a change of either is one for what makes it, and so is one of a half of a partial method, its halves in two files or in one.</summary>
    [Theory]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart")]
    [InlineData("src/Cart.More.cs", "csharp:Shop.Cart")]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart.Saved()")]
    [InlineData("src/Cart.More.cs", "csharp:Shop.Cart.Saved()")]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart.Loaded()")]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart.Loaded()~2")]
    public void ATypesParts_AreOne(string path, string changed)
    {
        var tree = AffectedTree.Of(
            (Cart, "namespace Shop;\n\npublic partial class Cart { public void Save() { Saved(); Loaded(); }\npartial void Saved();\npartial void Loaded();\npartial void Loaded() { } }\n"),
            ("src/Cart.More.cs", "namespace Shop;\n\npublic partial class Cart { partial void Saved() { } }\n"),
            ("tests/CartTests.cs", "using Shop;\n\npublic class CartTests { [Fact] public void Saves() { var cart = new Cart(); cart.Save(); } }\n"));

        Assert.Equal(["csharp:CartTests.Saves()"], AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    // ---- What a test is run with ----

    /// <summary>
    /// A test that changed selects itself, and its class, changed or added, each of its tests. What its class is made, begun
    /// and ended with - its constructor, a field it makes, <c>Dispose</c>, a fixture it takes, a collection it is of, a class
    /// it is built on - selects every test of the class, and a helper those alone that call it.
    /// </summary>
    [Theory]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.One()", "One")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests", "One,Two")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.CartTests()", "One,Two")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Dispose()", "One,Two")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Help()", "Two")]
    [InlineData("tests/Support.cs", "csharp:Folder.Folder()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Server.Server()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Database.Database()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Based.Based()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Based.Ask()", "One")]
    public void WhatATestIsRunWith_SelectsItsWholeClass_AndAHelperWhatCallsIt(string path, string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("tests/Support.cs", """
                public class Folder { public Folder() { } }
                public class Server { public Server() { } }
                public class Database { public Database() { } }
                public abstract class Based { protected Based() { } protected void Ask() { } }

                [CollectionDefinition("data")]
                public class Data : ICollectionFixture<Database> { }
                """),
            ("tests/CartTests.cs", """
                [Collection("data")]
                public class CartTests : Based, IClassFixture<Server>, IDisposable
                {
                    private readonly Folder _folder = new();
                    public CartTests() { }
                    [Fact] public void One() { Ask(); }
                    [Theory] public void Two(int number) { Help(); }
                    private void Help() { }
                    public void Dispose() { }
                }
                """),
            ("tests/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"));

        var expected = tests.Split(',').Select(name => name == "Two" ? "csharp:CartTests.Two(int)" : $"csharp:CartTests.{name}()");

        Assert.Equal(expected, AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    /// <summary>
    /// A collection said by its type - typeof, a type argument - is the one its definition that says no name makes, so what
    /// that definition is made with selects every test of a class of it, as a collection said by its name does.
    /// </summary>
    [Theory]
    [InlineData("[Collection(typeof(Data))]")]
    [InlineData("[Collection<Data>]")]
    public void ACollectionSaidByItsType_SelectsAsOneSaidByItsNameDoes(string said)
    {
        var tree = AffectedTree.Of(
            ("tests/Support.cs", "public class Database { public Database() { } }\n\n[CollectionDefinition]\npublic class Data : ICollectionFixture<Database> { }\n"),
            ("tests/CartTests.cs", $"{said}\npublic class CartTests {{ [Fact] public void One() {{ }} [Fact] public void Two() {{ }} }}\n"),
            ("tests/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"));

        Assert.Equal(["csharp:CartTests.One()", "csharp:CartTests.Two()"], AffectedTree.Named(tree.Affected("tests/Support.cs", "csharp:Database.Database()").Tests));
    }

    /// <summary>
    /// A test a base class of another file declares is run by each class built on it that a runner makes - itself where it
    /// may be, one built on one of those, and no abstract one - so a change of it, or of what it calls, is one for each, and
    /// a change of what one of them is made with for that one's alone.
    /// </summary>
    [Fact]
    public void ATestABaseDeclares_IsRunByEachClassBuiltOnIt()
    {
        var tree = AffectedTree.Of(
            (Cart, "namespace Shop;\n\npublic class Cart { public void Add() { } }\n"),
            ("tests/Base.cs", "using Shop;\n\npublic abstract class CartCase { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } }\n"),
            ("tests/Plain.cs", "namespace Plain;\n\npublic class Outer { public class CartTests : CartCase { public CartTests() { } [Fact] public void Own() { } } }\n"),
            ("tests/Between.cs", "public abstract class Between : CartCase { }\n"),
            ("tests/Last.Two.cs", "public partial class LastTests { }\n"),
            ("tests/Last.cs", "public partial class LastTests : Between { }\n"));

        var affected = tree.Affected(Cart, "csharp:Shop.Cart.Add()");

        Assert.Equal(["csharp:LastTests runs csharp:CartCase.Adds()", "csharp:Plain.Outer.CartTests runs csharp:CartCase.Adds()"], AffectedTree.Named(affected.Tests));
        Assert.Equal(
            ["csharp:Plain.Outer.CartTests runs csharp:CartCase.Adds()", "csharp:Plain.Outer.CartTests.Own()"],
            AffectedTree.Named(tree.Affected("tests/Plain.cs", "csharp:Plain.Outer.CartTests.CartTests()").Tests));

        // Each says what a runner's listing names it by: its own name, and the type that runs it - its scope, the types
        // around it, and the files it is in.
        var nested = affected.Tests.Single(test => test.RunBy == "csharp:Plain.Outer.CartTests");
        Assert.Equal(("Adds", "CartCase.Adds", "tests/Base.cs", 3, 3, "Plain"), (nested.Listed.Name, nested.Qualified, nested.Path, nested.Start, nested.End, nested.Scope));
        Assert.Equal(["Outer", "CartTests"], nested.Types);
        Assert.Equal(["tests/Plain.cs"], nested.Files);

        var last = affected.Tests.Single(test => test.RunBy == "csharp:LastTests");
        Assert.Null(last.Scope);
        Assert.Equal(["LastTests"], last.Types);
        Assert.Equal(["tests/Last.Two.cs", "tests/Last.cs"], last.Files);
    }

    /// <summary>
    /// Of a tree its compiler binds, a test a base class declares is run by each class built on it, the base being the class
    /// the compiler binds a class's first base to, whatever its name: one named as an interface is (<c>IApiTestBase</c>) is
    /// walked as any base is, through the classes built on a test's type (<c>CodebaseAffectedIndex</c>). Red with a bound
    /// base's kind read off its name (<c>CSharpReadSites.IsInterface</c>): then the class built on it implements it and runs
    /// none of its tests, so a change of what they call reaches none of them.
    /// </summary>
    [Fact]
    public void ATestABoundBaseDeclares_IsRunByEachClassItsCompilerBuildsOnIt_WhateverTheBasesName()
    {
        var tree = AffectedTree.Bound(
            (Cart, "public class Cart { public void Add() { } }\n"),
            ("tests/Base.cs", "public abstract class IApiTestBase { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } }\n"),
            ("tests/ApiTests.cs", "public class ApiTests : IApiTestBase { [Fact] public void Own() { } }\n"));

        Assert.Equal(["csharp:/Tree/ApiTests runs csharp:/Tree/IApiTestBase.Adds()"], AffectedTree.Named(tree.Affected(Cart, "csharp:/Tree/Cart.Add()").Tests));
    }

    /// <summary>
    /// An override with no mark of its own is what the mark of what it overrides says, however many are between, as a test
    /// framework reads it: a test of its type and of each built on it, or what each of their tests is begun with. An
    /// override of what has no mark is neither.
    /// </summary>
    [Theory]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Adds()", "Adds")]
    [InlineData("src/Calls.cs", "csharp:Calls.Adding()", "Adds")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Begin()", "Adds,Own")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Help()", "")]
    public void AnOverrideWithNoMark_IsWhatTheMarkOfWhatItOverridesSays(string path, string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("src/Calls.cs", "public static class Calls { public static void Adding() { } }\n"),
            ("tests/Based.cs", """
                public abstract class Based
                {
                    [SetUp] public virtual void Begin() { }
                    [Test] public virtual void Adds() { }
                    [Test] public void Own() { }
                    public virtual void Help() { }
                }

                public abstract class Between : Based { public override void Adds() { } }
                """),
            ("tests/CartTests.cs", """
                public class CartTests : Between
                {
                    public override void Begin() { }
                    public override void Adds() { Calls.Adding(); }
                    public override void Help() { }
                }

                public class LastTests : CartTests { }
                """),
            ("tests/OtherTests.cs", "public class OtherTests : Between { }\n"));

        var run = tests.Split(',', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            run.Select(name => $"csharp:CartTests runs csharp:Based.{name}()").Concat(run.Select(name => $"csharp:LastTests runs csharp:Based.{name}()")),
            AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    /// <summary>
    /// A test no type declares is run by itself, whatever file it is of. A group's own lines and what runs around its tests
    /// are run with each of them, what a test calls with that one alone, and what the file does outside them with all.
    /// </summary>
    [Fact]
    public void ATestInAGroup_IsRunWithWhatItsGroupsDo()
    {
        const string Path = "test/cart.test.js";

        var tree = AffectedTree.Of(
            ("src/cart.js", "export function add() {}\nexport function begin() {}\nexport function set() {}\n"),
            (Path, """
                import { add, begin, set } from '../src/cart.js';
                import { describe, test, beforeEach } from 'vitest';

                set();

                describe('a cart', () => {
                  beforeEach(() => begin());
                  test('adds', () => add());
                  test('is empty', () => {});
                });

                test('alone', () => {});
                """));

        const string Adds = $"javascript:{Path}.'a cart'.'adds'";
        const string Empty = $"javascript:{Path}.'a cart'.'is empty'";
        const string Alone = $"javascript:{Path}.'alone'";

        Assert.Equal([Adds], AffectedTree.Named(tree.Affected("src/cart.js", "javascript:src/cart.js.add").Tests));
        Assert.Equal([Adds, Empty], AffectedTree.Named(tree.Affected("src/cart.js", "javascript:src/cart.js.begin").Tests));
        Assert.Equal([Adds, Empty], AffectedTree.Named(tree.Affected(Path, $"javascript:{Path}.'a cart'").Tests));
        Assert.Equal([Adds, Empty, Alone], AffectedTree.Named(tree.Affected("src/cart.js", "javascript:src/cart.js.set").Tests));

        var adds = Assert.Single(tree.Affected(Path, Adds).Tests);
        Assert.Equal((null, Path, Path, 8, 8), (adds.RunBy, adds.Scope, adds.Path, adds.Start, adds.End));
        Assert.Equal(["a cart"], adds.Listed.Groups);
        Assert.Empty(adds.Types);
        Assert.Equal([Path], adds.Files);
    }

    /// <summary>
    /// What an implementation says is run with what it is declared in is of that, whatever it is: of a group's tests where
    /// the group declares it, and, in neither a group nor a type, of everything its file declares.
    /// </summary>
    [Theory]
    [InlineData("toy:begin", "toy:one")]
    [InlineData("toy:set", "toy:one,toy:two")]
    [InlineData("toy:help", "")]
    public void WhatIsRunWithItsHolder_IsOfAGroupOrAFileToo(string changed, string tests)
    {
        static ExtractNode Member(string name) => new($"toy:{name}", CodeNodeKinds.Member, name, name, 1, 1, name);

        var listed = new ExtractTest([]);
        var tree = AffectedTree.Of().With(("tests.toy", new FileExtract(
        [
            Member("group") with { Test = true },
            Member("begin") with { Parent = "toy:group", WithHolder = true },
            Member("help") with { Parent = "toy:group" },
            Member("one") with { Parent = "toy:group", Test = true, Listed = listed },
            Member("two") with { Test = true, Listed = listed },
            Member("set") with { WithHolder = true },
        ])));

        Assert.Equal(tests.Split(',', StringSplitOptions.RemoveEmptyEntries), AffectedTree.Named(tree.Affected("tests.toy", changed).Tests));
    }

    /// <summary>What is run for a whole project - a module's initializer, a type run before every test - selects every test of the project and no other's, and, in none, every test.</summary>
    [Fact]
    public void WhatIsRunForAProject_SelectsItsTests()
    {
        const string Starts = "using System.Runtime.CompilerServices;\n\ninternal static class Starts { [ModuleInitializer] internal static void Run() { Helps(); } private static void Helps() { } }\n";
        var tests = ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n");
        var others = ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n");

        var tree = AffectedTree.Of(("a/A.csproj", Project()), ("a/Starts.cs", Starts), tests, ("b/B.csproj", Project()), others);

        Assert.Equal(["csharp:ATests.A()"], AffectedTree.Named(tree.Affected("a/Starts.cs", "csharp:Starts.Helps()").Tests));
        Assert.Equal(["csharp:ATests.A()", "csharp:BTests.B()"], AffectedTree.Named(AffectedTree.Of(("a/Starts.cs", Starts), tests, others).Affected("a/Starts.cs", "csharp:Starts.Helps()").Tests));
    }

    // ---- Files ----

    /// <summary>
    /// Lines of a file outside its declarations are of what loading it does, so a change of them is one of everything it
    /// declares, and of each file that loads it, on and on. A change of a declaration is none of either, and neither is one
    /// of a file that nothing loads.
    /// </summary>
    [Fact]
    public void AFilesOwnLines_AreFollowedToWhatLoadsIt()
    {
        var tree = AffectedTree.Of(
            ("src/low.js", "import './other.js';\nexport function low() {}\nexport function unused() {}\n"),
            ("src/mid.js", "import { low } from './low.js';\nexport function mid() {}\n"),
            ("src/other.js", "export function other() {}\n"),
            ("test/mid.test.js", "import { mid } from '../src/mid.js';\nimport { test } from 'vitest';\ntest('mid', () => mid());\n"),
            ("test/low.test.js", "import { low } from '../src/low.js';\nimport { test } from 'vitest';\ntest('low', () => low());\n"),
            ("test/none.test.js", "import { test } from 'vitest';\ntest('none', () => {});\n"));

        Assert.Equal(["javascript:test/low.test.js.'low'", "javascript:test/mid.test.js.'mid'"], AffectedTree.Named(tree.Affected("src/low.js").Tests));
        Assert.Equal(["javascript:test/low.test.js.'low'"], AffectedTree.Named(tree.Affected("src/low.js", "javascript:src/low.js.low").Tests));
        Assert.Empty(tree.Affected("src/low.js", "javascript:src/low.js.unused").Tests);
        Assert.Equal(["javascript:test/mid.test.js.'mid'"], AffectedTree.Named(tree.Affected("src/mid.js").Tests));
    }

    /// <summary>
    /// What a file's top does is of loading it wherever what it calls is reached, and a macro is of its whole file, and of
    /// each that takes that in, whether or not a reference of it is seen.
    /// </summary>
    [Fact]
    public void WhatLoadingAFileDoes_AndAMacro_AreOfEachFileThatLoadsTheirs()
    {
        var script = AffectedTree.Of(
            ("src/set.js", "export function set() {}\n"),
            ("src/mid.js", "import { set } from './set.js';\nset();\nexport function mid() {}\n"),
            ("test/mid.test.js", "import { mid } from '../src/mid.js';\nimport { test } from 'vitest';\ntest('mid', () => {});\n"));

        Assert.Equal(["javascript:test/mid.test.js.'mid'"], AffectedTree.Named(script.Affected("src/set.js", "javascript:src/set.js.set").Tests));

        var header = AffectedTree.Of(
            ("src/size.h", "#pragma once\n#define WIDE 1\nint size();\n"),
            ("tests/size_test.cpp", "#include <gtest/gtest.h>\n#include \"../src/size.h\"\n#if WIDE\nTEST(Size, IsWide) { }\n#endif\n"),
            ("tests/other_test.cpp", "#include <gtest/gtest.h>\nTEST(Other, IsNone) { }\n"));

        var macro = Assert.Single(header.Queries.InFile("src/size.h"), id => id.EndsWith("WIDE", StringComparison.Ordinal));

        Assert.Equal(["cpp:tests/size_test.cpp:Size.IsWide"], AffectedTree.Named(header.Affected("src/size.h", macro).Tests));
    }

    /// <summary>
    /// A file that is no code is followed from its text to what imports it, never to code that names it, or a folder it is in, by
    /// a text; what imports it is changed whole, and, where that hands on what it imports, each that imports it in turn - a
    /// module that only exports others' is code like any other. A change of a declaration of code is none for what
    /// imports it, whatever that hands on.
    /// </summary>
    [Fact]
    public void AFilesText_IsFollowedToWhatImportsIt_NeverToWhatNamesItByAText()
    {
        var tree = AffectedTree.Of(
            ("data/a.json", "{ \"a\": 1 }\n"),
            ("data/b.json", "{ \"b\": 1 }\n"),
            ("src/kept.js", "import a from '../data/a.json';\nexport function kept() {}\n"),
            ("src/handed.js", "export { default as b } from '../data/b.json';\nexport function other() {}\n"),
            ("src/all.js", "export * from './kept.js';\nexport * from './handed.js';\n"),
            ("test/all.test.js", "import { kept } from '../src/all.js';\nimport { test } from 'vitest';\ntest('all', () => {});\n"),
            ("test/kept.test.js", "import { kept } from '../src/kept.js';\nimport { test } from 'vitest';\ntest('kept', () => kept());\n"),
            ("test/handed.test.js", "import { b } from '../src/handed.js';\nimport { test } from 'vitest';\ntest('handed', () => {});\n"),
            ("test/reads.test.js", "import fs from 'node:fs';\nimport { test } from 'vitest';\ntest('reads', () => fs.readFileSync('data/a.json'));\n"),
            ("test/lists.test.js", "import fs from 'node:fs';\nimport { test } from 'vitest';\ntest('lists', () => fs.readdirSync('data'));\n"));

        Assert.Equal(["javascript:test/kept.test.js.'kept'"], AffectedTree.Named(tree.Affected("data/a.json").Tests));
        Assert.Equal(["javascript:test/all.test.js.'all'", "javascript:test/handed.test.js.'handed'"], AffectedTree.Named(tree.Affected("data/b.json").Tests));
        Assert.Empty(tree.Affected("src/handed.js", "javascript:src/handed.js.other").Tests);

        // A key of the file is its text too.
        Assert.Equal(["javascript:test/kept.test.js.'kept'"], AffectedTree.Named(tree.Affected("data/a.json", "json:data/a.json#a").Tests));

        // What names it by a text is shown.
        Assert.Equal(
            ["javascript:test/lists.test.js.'lists'", "javascript:test/reads.test.js.'reads'"],
            tree.Queries.Steps("file:data/a.json", GraphRelations.Edges(GraphRelations.Readers)).Select(step => step.To).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A part of a document, or of a data file, is its file's text, so what imports that file is reached by a change of it;
    /// and a name it writes that nothing binds is no reference, so a change of a declaration of that name reaches none by it.
    /// </summary>
    [Theory]
    [InlineData(CodeNodeKinds.Section, null)]
    [InlineData(CodeNodeKinds.Member, CodeSubKinds.Key)]
    public void APartOfADocumentOrOfData_IsItsFilesText(string kind, string? subKind)
    {
        var tree = AffectedTree.Of(
                ("test/reads.test.js", "import part from '../data/part.toy';\nimport { test } from 'vitest';\ntest('reads', () => part);\n"),
                ("test/other.test.js", "import { test } from 'vitest';\ntest('other', () => {});\n"))
            .With(
                ("src/named.toy", new FileExtract([new ExtractNode("toy:Named", CodeNodeKinds.Member, "Named", "Named", 1, 1, "Named")])),
                ("data/part.toy", new FileExtract([new ExtractNode("toy:part", kind, "part", "part", 1, 1, "part") { SubKind = subKind }])
                {
                    References = [new ExtractReference("toy:part", CodeEdgeKinds.Uses, "Named", 1)],
                }));

        Assert.Equal(["javascript:test/reads.test.js.'reads'"], AffectedTree.Named(tree.Affected("data/part.toy", "toy:part").Tests));

        Assert.Empty(tree.Affected("src/named.toy", "toy:Named").Tests);
    }

    /// <summary>
    /// A key of a data file chooses no test of the code that names it: that code finds the file by a text that may be its path
    /// and the key by its name, which an answer shows - the property the document is read into its user.
    /// </summary>
    [Fact]
    public void AKeyOfADataFile_IsNotFollowedToTheCodeThatNamesIt()
    {
        var tree = AffectedTree.Of(
            ("data/app.json", "{ \"Timeout\": 30 }\n"),
            ("src/Options.cs", """
                using System.IO;
                using System.Text.Json;

                public class Options { public int Timeout { get; set; } }

                public static class Reader { public static Options Read() => JsonSerializer.Deserialize<Options>(File.ReadAllText("data/app.json")); }
                """),
            ("tests/OptionsTests.cs", "public class OptionsTests { [Fact] public void Reads() { _ = Reader.Read().Timeout; } [Fact] public void Makes() { _ = new Options().Timeout; } }\n"));

        Assert.Empty(tree.Affected("data/app.json", "json:data/app.json#Timeout").Tests);
        Assert.Empty(tree.Affected("data/app.json").Tests);
        Assert.Contains("csharp:Options.Timeout", tree.Queries.Steps("json:data/app.json#Timeout", GraphRelations.Edges(GraphRelations.Users)).Select(step => step.To));
    }

    /// <summary>A part of a style sheet that a file of code holds is of loading that file, as the rest of it is: what imports the component is reached, and nothing else.</summary>
    [Fact]
    public void AStyleOfAComponent_IsOfWhatImportsIt()
    {
        var tree = AffectedTree.Of(
            ("src/Cart.vue", "<template>\n  <p>one</p>\n</template>\n<style>\n.total { color: red; }\n</style>\n"),
            ("test/cart.test.js", "import Cart from '../src/Cart.vue';\nimport { mount } from '@vue/test-utils';\nimport { test } from 'vitest';\ntest('shows', () => mount(Cart));\n"),
            ("test/none.test.js", "import { test } from 'vitest';\ntest('none', () => {});\n"));

        Assert.Equal(["javascript:test/cart.test.js.'shows'"], AffectedTree.Named(tree.Affected("src/Cart.vue", "vue:src/Cart.vue#.total").Tests));
    }

    /// <summary>A file that is added or taken out chooses no test that names the folder it stands in by a text, which is shown as its reader.</summary>
    [Fact]
    public void AFileAddedOrTakenOut_IsNotFollowedToWhatNamesItsFolderByAText()
    {
        var before = AffectedTree.Of(
            ("data/first.json", "{}\n"),
            ("test/lists.test.js", "import fs from 'node:fs';\nimport { test } from 'vitest';\ntest('lists', () => fs.readdirSync('data'));\n"),
            ("test/none.test.js", "import { test } from 'vitest';\ntest('none', () => {});\n"));
        var after = before.With(("data/deep/second.json", "{}\n"));

        Assert.Empty(after.AffectedSince(before, new GraphAffecting("data/deep/second.json")).Tests);
        Assert.Empty(after.AffectedWithout(before, "data/deep/second.json").Tests);
        Assert.Empty(before.Affected("data/deep/second.json").Tests);
        Assert.Equal(["javascript:test/lists.test.js.'lists'"], after.Queries.Steps("file:data/deep/second.json", GraphRelations.Edges(GraphRelations.Readers)).Select(step => step.To));
    }

    /// <summary>
    /// What a file imports for others is theirs: a project's global using is of each test of the project, and where no
    /// project holds it, of the whole of its language; an import of every file below a folder is of those alone.
    /// </summary>
    [Fact]
    public void AnImportMadeForOtherFiles_IsOfThose()
    {
        var tests = ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n");
        var usings = ("a/Usings.cs", "global using System.Text;\n");
        var others = ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n");

        Assert.Equal(["csharp:ATests.A()"], AffectedTree.Named(AffectedTree.Of(("a/A.csproj", Project()), usings, tests, ("b/B.csproj", Project()), others).Affected("a/Usings.cs").Tests));
        Assert.Equal(["csharp:ATests.A()", "csharp:BTests.B()"], AffectedTree.Named(AffectedTree.Of(usings, tests, others).Affected("a/Usings.cs").Tests));

        var pages = AffectedTree.Bound(
            ("Shop/_Imports.razor", "@using System.Text\n@namespace Shop\n"),
            ("Shop/Pages/Cart.razor", "<p>cart</p>\n"),
            ("Other/Box.razor", "<p>box</p>\n"),
            ("tests/PageTests.cs", "public class PageTests { [Fact] public void Shows() { _ = new Shop.Pages.Cart(); } [Fact] public void Boxes() { _ = new Tree.Other.Box(); } }\n"));

        Assert.Equal(["csharp:/Tree/PageTests.Shows()"], AffectedTree.Named(pages.Affected("Shop/_Imports.razor").Tests));
    }

    // ---- Projects ----

    /// <summary>
    /// A project's own file selects its tests, and those of each project built on it, on and on - by their folders, and by
    /// the files each takes in from elsewhere - and no other's. What it is built by is its too: a file it imports or is
    /// given by its folder, but none it only takes in. A solution builds nothing: what is built on a project is never one,
    /// and its own lines are of each project it names.
    /// </summary>
    [Theory]
    [InlineData("src/Core/Core.csproj", "Core,Linked,Tool")]
    [InlineData("src/Tool/Tool.csproj", "Linked,Tool")]
    [InlineData("tests/Core/Core.Tests.csproj", "Core")]
    [InlineData("build/shared.props", "Linked,Tool")]
    [InlineData("Directory.Build.props", "Core,Linked,Other,Tool")]
    [InlineData("data/taken.txt", "")]
    [InlineData("All.slnx", "Linked,Other,Tool")]
    public void AProject_SelectsItsTests_AndThoseOfEachBuiltOnIt(string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("Directory.Build.props", "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
            ("build/shared.props", "<Project><PropertyGroup><A>1</A></PropertyGroup></Project>\n"),
            ("All.slnx", "<Solution><Project Path=\"tests/Tool/Tool.Tests.csproj\" /><Project Path=\"tests/Other/Other.Tests.csproj\" /></Solution>\n"),
            ("src/Core/Core.csproj", Project("""<EmbeddedResource Include="../../data/taken.txt" />""")),
            ("data/taken.txt", "text\n"),
            ("src/Tool/Tool.csproj", Project("""<ProjectReference Include="../Core/Core.csproj" />""")),
            ("tests/Core/Core.Tests.csproj", Project("""<ProjectReference Include="../../src/Core/Core.csproj" />""")),
            ("tests/Core/CoreTests.cs", "public class CoreTests { [Fact] public void Core() { } }\n"),
            ("tests/Tool/Tool.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../build/shared.props\" /><ItemGroup><ProjectReference Include=\"../../src/Tool/Tool.csproj\" /><Compile Include=\"../../shared/LinkedTests.cs\" /></ItemGroup></Project>\n"),
            ("tests/Tool/Deep/ToolTests.cs", "public class ToolTests { [Fact] public void Tool() { } }\n"),
            ("shared/LinkedTests.cs", "public class LinkedTests { [Fact] public void Linked() { } }\n"),
            ("tests/Other/Other.Tests.csproj", Project()),
            ("tests/Other/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"));

        var expected = tests.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:{name}Tests.{name}()");
        var affected = tree.Affected(changed);

        // A file a project only takes in is told by that, and by no test.
        string[] taking = changed == "data/taken.txt" ? ["src/Core/Core.csproj"] : [];

        Assert.Equal(expected, AffectedTree.Named(affected.Tests));
        Assert.Equal(taking, affected.Untested.SelectMany(affected.ReachedBy).Select(step => step.Name));
    }

    /// <summary>The tests of the files a project takes in by a pattern are its own, as they are each other project's that takes them in, and none of one that does not.</summary>
    [Theory]
    [InlineData("a/A.csproj", "One,Two")]
    [InlineData("b/B.csproj", "One,Two")]
    [InlineData("c/C.csproj", "")]
    public void AProject_SelectsTheTestsOfTheFilesAPatternTakesIn(string changed, string tests)
    {
        const string Shared = """<Compile Include="../shared/*Tests.cs" />""";

        var tree = AffectedTree.Of(
            ("a/A.csproj", Project(Shared)),
            ("b/B.csproj", Project(Shared)),
            ("c/C.csproj", Project()),
            ("shared/OneTests.cs", "public class OneTests { [Fact] public void One() { } }\n"),
            ("shared/TwoTests.cs", "public class TwoTests { [Fact] public void Two() { } }\n"),
            ("shared/Helper.cs", "public class Helper { }\n"),
            ("shared/deep/DeepTests.cs", "public class DeepTests { [Fact] public void Deep() { } }\n"));

        Assert.Equal(tests.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:{name}Tests.{name}()"), AffectedTree.Named(tree.Affected(changed).Tests));
    }

    /// <summary>
    /// A project that imports, at any remove, a file that may make more of the code below it its own than its own words do - a
    /// <c>Compile</c> that includes again what the project takes out (<see cref="FileExtract.SaysOfCode"/>) - keeps every file
    /// below it as its code: what its own words take out is not taken out alone. One that only takes code out leaves its words
    /// as they are.
    /// </summary>
    [Fact]
    public void AProjectThatImportsAFileThatMayIncludeCode_KeepsEveryFileBelowIt()
    {
        var tree = AffectedTree.Of(
            ("app/App.csproj", Project("<Compile Remove=\"fixtures/**\" />")),
            ("app/AppTests.cs", "public class AppTests { [Fact] public void App() { } }\n"),
            ("app/fixtures/FixtureTests.cs", "public class FixtureTests { [Fact] public void Fixture() { } }\n"));

        Assert.Empty(tree.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));

        var included = tree.With(
            ("Directory.Build.targets", "<Project>\n  <Import Project=\"build/code.targets\" />\n</Project>\n"),
            ("build/code.targets", "<Project>\n  <ItemGroup><Compile Include=\"fixtures/FixtureTests.cs\" /></ItemGroup>\n</Project>\n"));

        Assert.Equal(["msbuild:app/App.csproj"], included.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));
        Assert.Equal(["csharp:AppTests.App()", "csharp:FixtureTests.Fixture()"], AffectedTree.Named(included.Affected("app/App.csproj").Tests));

        var removed = tree.With(("Directory.Build.targets", "<Project>\n  <ItemGroup><Compile Remove=\"more/**\" /></ItemGroup>\n</Project>\n"));

        Assert.Empty(removed.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));
    }

    /// <summary>
    /// A test of a file only projects kept whole hold - what each imports may say more of its code than its items do, and
    /// its items leave the file out - is built only where what is not seen takes it in, which a runner's listing says
    /// (<see cref="GraphAffectedTest.BuiltUntold"/>): so a package's own build files, a file imported that may include code,
    /// and a project that takes in no SDK - and so is one every project above it leaves out by its own items, as a test
    /// project leaves out the fixtures below it. One its items take in, one a project takes in by name, and one of a project
    /// that tells its code are built as their projects say; and one no project stands above is not told so.
    /// </summary>
    [Fact]
    public void ATestOfAFileOnlyProjectsKeptWholeHold_IsBuiltOnlyWhereARunnerListsIt()
    {
        var tree = AffectedTree.Of(
            ("app/App.csproj", Project("<Compile Remove=\"fixtures/**\" /><PackageReference Include=\"Tool\" />")),
            ("app/AppTests.cs", "public class AppTests { [Fact] public void App() { } }\n"),
            ("app/fixtures/FixtureTests.cs", "public class FixtureTests { [Fact] public void Fixture() { } }\n"),
            ("loose/LooseTests.cs", "public class LooseTests { [Fact] public void Loose() { } }\n"));

        Assert.Equal(["csharp:AppTests.App() built", "csharp:FixtureTests.Fixture() untold"], Built(tree.Affected("app/App.csproj")));
        Assert.Equal(["msbuild:app/App.csproj"], tree.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));
        Assert.Equal(["csharp:LooseTests.Loose() built"], Built(tree.Affected("loose/LooseTests.cs")));

        // Taken in by name, or by its project's own items, it is built as they say.
        var taken = tree.With(("other/Other.csproj", Project("<Compile Include=\"../app/fixtures/FixtureTests.cs\" />")));
        Assert.Equal(["csharp:FixtureTests.Fixture() built"], Built(taken.Affected("app/fixtures/FixtureTests.cs")));

        var told = tree.With(("app/App.csproj", Project("<Compile Remove=\"fixtures/**\" /><PackageReference Include=\"Tool\" ExcludeAssets=\"build;buildMultitargeting;buildTransitive\" />")));
        Assert.Equal(["csharp:AppTests.App() built"], Built(told.Affected("app/App.csproj")));
        Assert.Equal(["csharp:FixtureTests.Fixture() untold"], Built(told.Affected("app/fixtures/FixtureTests.cs")));
        Assert.Empty(told.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));

        // A type a file its items hold declares in part runs it too: it is built where any file that runs it is.
        var parted = tree.With(("app/Part.cs", "public partial class FixtureTests { }\n"), ("app/fixtures/FixtureTests.cs", "public partial class FixtureTests { [Fact] public void Fixture() { } }\n"));
        Assert.Equal(["csharp:AppTests.App() built", "csharp:FixtureTests.Fixture() built"], Built(parted.Affected("app/App.csproj")));

        // A file imported that may include code, and a project of no SDK, keep it whole alike.
        var imported = told.With(("Directory.Build.targets", "<Project>\n  <ItemGroup><Compile Include=\"fixtures/FixtureTests.cs\" /></ItemGroup>\n</Project>\n"));
        Assert.Equal(["csharp:AppTests.App() built", "csharp:FixtureTests.Fixture() untold"], Built(imported.Affected("app/App.csproj")));

        var bare = tree.With(("app/App.csproj", "<Project><ItemGroup><Compile Include=\"AppTests.cs\" /></ItemGroup></Project>\n"));
        Assert.Equal(["csharp:AppTests.App() built", "csharp:FixtureTests.Fixture() untold"], Built(bare.Affected("app/App.csproj")));

        static IEnumerable<string> Built(CodebaseAffected affected)
            => affected.Tests.Select(test => $"{test.Id} {(test.BuiltUntold ? "untold" : "built")}").Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// A project's own tests are those of the files its items make its code, as its build works them out - the C# its SDK
    /// includes by itself, less what it removes, and what it includes again - and of its other files those of a language its
    /// kind builds: a file below it is not its code by where it stands alone. A file it keeps out is of the nearest project
    /// above it whose code holds it, or of none.
    /// </summary>
    [Fact]
    public void AProjectsOwnTests_AreThoseOfItsCode_NeverAFilesByWhereItStandsAlone()
    {
        var tree = AffectedTree.Of(
            ("app/App.csproj", Project("<Compile Remove=\"fixtures/**\" /><Compile Include=\"fixtures/kept/**\" />")),
            ("app/AppTests.cs", "public class AppTests { [Fact] public void App() { } }\n"),
            ("app/fixtures/FixtureTests.cs", "public class FixtureTests { [Fact] public void Fixture() { } }\n"),
            ("app/fixtures/kept/KeptTests.cs", "public class KeptTests { [Fact] public void Kept() { } }\n"),
            ("app/fixtures/py/test_fixture.py", "def test_fixture():\n    pass\n"),
            ("other/Other.csproj", Project()),
            ("other/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"),
            ("other/py/test_other.py", "def test_other():\n    pass\n"));

        Assert.Equal(["csharp:AppTests.App()", "csharp:KeptTests.Kept()"], AffectedTree.Named(tree.Affected("app/App.csproj").Tests));
        Assert.Equal(["csharp:OtherTests.Other()"], AffectedTree.Named(tree.Affected("other/Other.csproj").Tests));
        Assert.Empty(tree.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));
        Assert.Equal(["msbuild:app/App.csproj"], tree.Queries.Affecting.ProjectsOf("app/fixtures/kept/KeptTests.cs"));
        Assert.Empty(tree.Queries.Affecting.ProjectsOf("app/fixtures/py/test_fixture.py"));

        // A file a project keeps out is of the nearest above it whose code holds it - by where it stands, the project above
        // saying nothing of which of its code is its own - whose own tests it is among.
        var above = tree.With(("All.csproj", Project()));

        Assert.Equal(["msbuild:All.csproj"], above.Queries.Affecting.ProjectsOf("app/fixtures/FixtureTests.cs"));
        Assert.Equal(["msbuild:app/App.csproj"], above.Queries.Affecting.ProjectsOf("app/AppTests.cs"));
        Assert.Equal(["csharp:AppTests.App()", "csharp:KeptTests.Kept()"], AffectedTree.Named(above.Affected("app/App.csproj").Tests));
        Assert.Equal(
            ["csharp:AppTests.App()", "csharp:FixtureTests.Fixture()", "csharp:KeptTests.Kept()", "csharp:OtherTests.Other()"],
            AffectedTree.Named(above.Affected("All.csproj").Tests));
    }

    // ---- What was there before ----

    /// <summary>
    /// What a declaration only a compiler makes came to is followed through it where it is made otherwise now, and so is another: through each such, up to the code
    /// written, whichever of those between still stands, for the one that came to it or for another alone; and what another such came to is none of it.
    /// </summary>
    [Fact]
    public void WhatIsTakenOut_IsFollowedThroughWhatOnlyACompilerMade_ThoughThatIsMadeNoMore()
    {
        const string Shop = "src/Shop.cs";
        const string Till = "src/Till.cs";
        const string Kept = "    public static int Kept() => 1;\n";

        static ExtractEdge Runs(string from, string to) => new(from.StartsWith("csharp:", StringComparison.Ordinal) ? from : Made(from), to.StartsWith("csharp:", StringComparison.Ordinal) ? to : Made(to), CodeEdgeKinds.Calls, 1);
        static string Made(string name) => CodeGraphGeneratedMember.Of("till", name);

        var written = AffectedTree.Bound(
            (Shop, $"public static class Shop\n{{\n    public static int Price() => 2;\n{Kept}}}\n"),
            (Till, "public static class Till { public static int Sells() => 1; public static int Returns() => 1; public static int Keeps() => 1; }\n"),
            ("tests/TillTests.cs", "using Xunit;\npublic class TillTests { [Fact] public void Sells() => Till.Sells(); [Fact] public void Returns() => Till.Returns(); [Fact] public void Keeps() => Till.Keeps(); }\n"));
        var before = written.Rebound(Till, extract => extract with { Edges = [Runs("csharp:/Tree/Till.Sells()", "outer 1"), Runs("csharp:/Tree/Till.Returns()", "outer 1"), Runs("outer 1", "inner 1"), Runs("inner 1", "csharp:/Tree/Shop.Price()"), Runs("csharp:/Tree/Till.Keeps()", "kept"), Runs("kept", "csharp:/Tree/Shop.Kept()")] });
        var taken = written.BoundWith((Shop, $"public static class Shop\n{{\n{Kept}}}\n"));
        var price = new GraphAffecting(Shop) { Id = "csharp:/Tree/Shop.Price()" };

        Assert.Equal(["csharp:/Tree/TillTests.Returns()", "csharp:/Tree/TillTests.Sells()"], AffectedTree.Named(before.Affected(Shop, price.Id).Tests));

        foreach (var (sells, returns) in new[] { ("outer 1", "outer 1"), ("outer 2", "outer 2"), ("outer 2", "outer 1"), ("outer 1", "outer 2") })
        {
            var after = taken.Rebound(Till, extract => extract with { Edges = [Runs("csharp:/Tree/Till.Sells()", sells), Runs("csharp:/Tree/Till.Returns()", returns), Runs(sells, "inner 2"), Runs(returns, "inner 2"), Runs("inner 2", "csharp:/Tree/Shop.Kept()"), Runs("csharp:/Tree/Till.Keeps()", "kept"), Runs("kept", "csharp:/Tree/Shop.Kept()")] });

            Assert.Equal(["csharp:/Tree/TillTests.Returns()", "csharp:/Tree/TillTests.Sells()"], AffectedTree.Named(after.AffectedSince(before, price).Tests));
        }
    }

    /// <summary>
    /// What a change takes out is followed from what reached it before: its callers, what it answered for where a value of
    /// its type was made too, what it was built on - and what another change of the same took out is gone through to what
    /// is left. What the view still holds is none of it.
    /// </summary>
    [Fact]
    public void WhatIsTakenOut_IsFollowedFromWhatReachedItBefore()
    {
        const string Shapes = "src/Shapes.cs";
        const string Asking = "public static class Asking { public static int Ask(Shape shape) => shape.Area(); public static int Size() => Sizing.Size(); }\n";

        var before = AffectedTree.Of(
            (Shapes, """
                public abstract class Shape { public virtual int Area() => 0; }
                public class Round : Shape { public override int Area() => 3; }
                public static class Sizing { public static int Size() => 1; }
                """),
            ("src/Asking.cs", Asking),
            ("tests/ShapeTests.cs", "public class ShapeTests { [Fact] public void Asks() { Asking.Ask(new Round()); } [Fact] public void Sizes() { Asking.Size(); } [Fact] public void Other() { } }\n"));

        // An override, which no reference reaches: the base's callers that make a value of its type are answered otherwise.
        var plain = before.With((Shapes, "public abstract class Shape { public virtual int Area() => 0; }\npublic class Round : Shape { }\npublic static class Sizing { public static int Size() => 1; }\n"));
        Assert.Empty(plain.Affected(Shapes, "csharp:Round.Area()").Tests);
        Assert.Equal(["csharp:ShapeTests.Asks()"], AffectedTree.Named(before.AffectedWithout(plain, Shapes, "csharp:Round.Area()").Tests));

        // A type and, with it, what it declared; the file around what still stands.
        var unsized = before.With((Shapes, "public abstract class Shape { public virtual int Area() => 0; }\npublic class Round : Shape { public override int Area() => 3; }\n"));
        Assert.Equal(["csharp:ShapeTests.Sizes()"], AffectedTree.Named(unsized.AffectedSince(before, new GraphAffecting(Shapes) { Id = "csharp:Sizing" }, new GraphAffecting(Shapes) { Id = "csharp:Sizing.Size()" }).Tests));
        Assert.Equal(["csharp:ShapeTests.Asks()", "csharp:ShapeTests.Sizes()"], AffectedTree.Named(before.AffectedWithout(before.Without(Shapes), Shapes).Tests));

        // Each of two taken out reaches what the other was reached from: together, or one after the other, each with what
        // it was before it.
        var sizes = new GraphAffecting(Shapes) { Id = "csharp:Sizing.Size()" };
        var asks = new GraphAffecting("src/Asking.cs") { Id = "csharp:Asking.Size()" };
        var neither = unsized.With(("src/Asking.cs", "public static class Asking { public static int Ask(Shape shape) => shape.Area(); }\n"));
        var both = neither.AffectedSince(before, sizes, asks);
        var test = Assert.Single(both.Tests);
        var inTurn = CodebaseAffected.Of(neither.Queries, [sizes, asks], [before.Before(unsized, sizes), unsized.Before(neither, asks)]);

        Assert.Equal("csharp:ShapeTests.Sizes()", test.Id);
        Assert.Equal([sizes, asks], both.ChangesOf(test));
        Assert.Empty(both.Untested);
        Assert.Equal(["csharp:Asking.Size() taken out", "ShapeTests.Sizes tests csharp:Asking.Size()"], AffectedTree.Said(both.PathOf(test)));
        Assert.Equal([sizes, asks], inTurn.ChangesOf(Assert.Single(inTurn.Tests)));

        // The steps kept from the two taken out are the record's own: where they lead - to the type that went with the
        // member, to the test - is that of the changes to tell, no doubt of it.
        Assert.Empty(inTurn.Doubts);
    }

    /// <summary>
    /// A record of what the changes were before, made by another build of the graph - another linker's revision, other
    /// extractors, or none named - is kept as none: each change it told is `unheld`, saying which build told it; one of this build is told from as it is. A step a record keeps to a place the
    /// view holds no more leads nowhere.
    /// </summary>
    [Fact]
    public void ARecordOfAnotherBuild_IsKeptAsNone_AndAKeptStepToAPlaceTheViewDoesNotHold_LeadsNowhere()
    {
        const string Shapes = "src/Shapes.cs";
        var before = AffectedTree.Of(
            (Shapes, """
                public abstract class Shape { public virtual int Area() => 0; }
                public class Round : Shape { public override int Area() => 3; }
                public static class Sizing { public static int Size() => 1; }
                """),
            ("src/Asking.cs", "public static class Asking { public static int Ask(Shape shape) => shape.Area(); public static int Size() => Sizing.Size(); }\n"),
            ("tests/ShapeTests.cs", "public class ShapeTests { [Fact] public void Asks() { Asking.Ask(null!); } [Fact] public void Sizes() { Asking.Size(); } [Fact] public void Other() { } }\n"));
        var plain = before.With((Shapes, "public abstract class Shape { public virtual int Area() => 0; }\npublic class Round : Shape { }\npublic static class Sizing { public static int Size() => 1; }\n"));
        var round = new GraphAffecting(Shapes) { Id = "csharp:Round.Area()" };
        var was = before.Before(plain, round);

        // Of this build: told from, with no doubt.
        Assert.Equal((CodeGraphLinker.Revision, GraphBefore.ThisBuild), (was.Revision, was.Extractors));
        Assert.Empty(CodebaseAffected.Of(plain.Queries, [round], [was]).Doubts);

        // Another linker's revision, other extractors, no build named: kept as none, and said.
        const string Told = "the graph holds no such declaration, and what reached it before was told by a record of another build of the graph (";
        GraphBefore[] others =
        [
            was with { Revision = CodeGraphLinker.Revision + 1 },
            was with { Extractors = ["csharp 1"] },
            was with { Revision = 0, Extractors = [] },
        ];

        Assert.Equal(
            [
                Told + $"linker's revision {CodeGraphLinker.Revision + 1}, extractors {string.Join(", ", GraphBefore.ThisBuild)}) and is not known here",
                Told + $"linker's revision {CodeGraphLinker.Revision}, extractors csharp 1) and is not known here",
                Told + "a record that names no build) and is not known here",
            ],
            others.Select(other => Assert.Single(CodebaseAffected.Of(plain.Queries, [round], [other]).Doubts).Why));

        // A caller of a declaration the view still holds is gone: the declaration's kept step to it leads nowhere, and is no doubt.
        const string Calls = "src/Calls.cs";
        var withCallers = AffectedTree.Of(
            (Calls, "public class A { public void M() { } }\npublic class B { public void Call() { new A().M(); } }\npublic class C { public void Call() { new B().Call(); } }\n"),
            ("tests/CallTests.cs", "public class CallTests { [Fact] public void Runs() { new C().Call(); } }\n"));
        var withoutCallers = withCallers.With((Calls, "public class A { public void M() { } }\n"));
        var m = new GraphAffecting(Calls) { Id = "csharp:A.M()" };
        var lost = CodebaseAffected.Of(withoutCallers.Queries, [m], [withCallers.Before(withoutCallers, m)]);

        Assert.Empty(lost.Doubts);
        Assert.Equal([m], lost.Untested);

        var b = new GraphAffecting(Calls) { Id = "csharp:B.Call()" };
        Assert.Empty(CodebaseAffected.Of(withoutCallers.Queries, [b], [withCallers.Before(withoutCallers, b)]).Doubts);
    }

    /// <summary>
    /// A call that may be any of several methods (<see cref="CodeCandidateSet"/>) - of a type a bare import gives, of a file in
    /// a directory that is no package, which may be either of two modules - is bound to none, so a change of neither method
    /// reaches the test that makes it, nor one a change takes out; a call its reader resolves to one declaration does. Red where
    /// the walk follows a set of candidates.
    /// </summary>
    [Fact]
    public void ACallOfCandidates_IsBoundToNone_SoAChangeOfNoneOfThemReachesItsCaller()
    {
        const string A = "helper.py";
        const string B = "tests/helper.py";
        const string Saves = "from helper import Thing\n\n\ndef test_saves():\n    assert Thing().save()\n";

        var before = AffectedTree.Of(
            (A, "class Thing:\n    def save(self):\n        return 1\n"),
            (B, "class Thing:\n    def save(self):\n        return 2\n"),
            ("tests/test_save.py", Saves));
        var after = before.With((B, "class Thing:\n    def keep(self):\n        return 2\n"));

        Assert.True(before.Queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:helper.Thing.save", "python:tests.helper.Thing.save"])));
        Assert.Empty(before.Affected(A, "python:helper.Thing.save").Tests);
        Assert.Empty(before.Affected(B, "python:tests.helper.Thing.save").Tests);
        Assert.Empty(before.AffectedWithout(after, B, "python:tests.helper.Thing.save").Tests);

        // With one module of the name, a call of the function it imports is resolved to it; one on a value, whose
        // type no reader tells, is found by the method's name alone, and followed by none.
        (string, string) helper = (A, "class Thing:\n    def save(self):\n        return 1\n\n\ndef keeps():\n    return 2\n");
        Assert.Empty(AffectedTree.Of(helper, ("tests/test_save.py", Saves)).Affected(A, "python:helper.Thing.save").Tests);
        var one = AffectedTree.Of(helper, ("tests/test_save.py", "from helper import keeps\n\n\ndef test_saves():\n    assert keeps()\n"));
        Assert.Equal(["python:tests.test_save.test_saves"], AffectedTree.Named(one.Affected(A, "python:helper.keeps").Tests));

        // So is one of a method named through its class, which the import gives.
        var named = AffectedTree.Of((A, "class Thing:\n    def save(self):\n        return 1\n"), ("tests/test_save.py", "from helper import Thing\n\n\ndef test_saves():\n    assert Thing.save(Thing())\n"));
        Assert.Equal(["python:tests.test_save.test_saves"], AffectedTree.Named(named.Affected(A, "python:helper.Thing.save").Tests));
    }

    /// <summary>
    /// A reference bound to a set of candidates is bound to each of them: what the sites of a datum search by text for
    /// a reference of its name the graph bound to nothing (<see cref="CodebaseGraphQueries.UnboundNaming"/>) holds no file
    /// whose references of the name are bound through a set, and still the file whose reference is bound to nothing.
    /// </summary>
    [Fact]
    public void AReferenceBoundThroughASetOfCandidates_IsBound_AndOneBoundToNothingIsNot()
    {
        var tree = AffectedTree.Of(
            ("shop/a.py", "class A:\n    def save(self):\n        return 1\n"),
            ("shop/b.py", "class B:\n    def save(self):\n        return 2\n"),
            ("shop/use.py", "def go(thing):\n    return thing.save()\n\n\ndef keep(thing):\n    return thing.save()\n"),
            ("shop/other.py", "def other():\n    return save()\n"));

        Assert.True(tree.Queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:shop.a.A.save", "python:shop.b.B.save"])));
        Assert.Equal(["shop/other.py"], tree.Queries.UnboundNaming(["save"]));
    }

    /// <summary>
    /// A node a related walk reaches by an edge sure of it and through a set of candidates too is sure: the steps to it are merged, the surest kept, before the walk says whether it is sure of it - so a method
    /// calling its own method and a value's of the same name is that method's sure caller, and the other method's
    /// candidate one; and its callees the one sure, the other of candidates.
    /// </summary>
    [Fact]
    public void ANodeReachedSurelyAndThroughASetOfCandidates_IsSure()
    {
        var queries = AffectedTree.Of(
            ("shop/a.py", "class A:\n    def save(self):\n        return 1\n\n    def go(self, thing):\n        self.save()\n        return thing.save()\n"),
            ("shop/b.py", "class B:\n    def save(self):\n        return 2\n")).Queries;

        (string Id, bool Candidates)[] Related(string id, string relation)
            => [.. queries.Related(id, relation, 1).Select(reached => (reached.Card.Id, reached.Candidates))];

        Assert.True(queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:shop.a.A.save", "python:shop.b.B.save"])));
        Assert.Equal([("python:shop.a.A.go", false)], Related("python:shop.a.A.save", GraphRelations.Callers));
        Assert.Equal([("python:shop.a.A.go", true)], Related("python:shop.b.B.save", GraphRelations.Callers));
        Assert.Equal([("python:shop.a.A.save", false), ("python:shop.b.B.save", true)], Related("python:shop.a.A.go", GraphRelations.Callees));

        // A card counts the caller once, however many ways reach it.
        Assert.Equal(
            [(1, 0), (1, 0), (0, 2)],
            new[] { "python:shop.a.A.save", "python:shop.b.B.save", "python:shop.a.A.go" }.Select(id => (queries.Card(id).Callers, queries.Card(id).Callees)));
    }

    /// <summary>The queries of a view of <paramref name="files"/> linked in this run, none of them generated.</summary>
    /// <param name="files">The tree's files, each with its extract.</param>
    internal static CodebaseGraphQueries QueriesOf(IReadOnlyList<CodeGraphFile> files)
    {
        const string Blob = "0000000000000000000000000000000000000000";

        var linked = CodeGraphLinker.Link([.. files], TreeRoots.Any);
        var symbols = CodeGraphSymbolsFile.Of(linked, Blob);
        var entries = files.ToDictionary(
            file => file.Path,
            file => new CodeGraphFileEntry(Blob, CodeFileStates.Parsed, 1) { Language = file.Language, Lines = 1, Extract = CodeGraphIds.ExtractName(Blob, file.Path, file.Language!, 1) },
            StringComparer.Ordinal);

        return new CodebaseGraphQueries(new CodebaseGraphRead("base", TreeRoots.Any, null, entries, null, files.ToDictionary(file => file.Path, file => file.Extract!, StringComparer.Ordinal), () => symbols, (_, _, _) => null, linked.Join));
    }

    /// <summary>
    /// What a change of what stands takes away is followed too: what makes a value of a type whose override no more answers
    /// for its base's member, what an export no more hands on, and the files an import is no more made for. What a change adds and what it leaves as it was are the
    /// view's to say, so nothing is kept of either.
    /// </summary>
    [Fact]
    public void WhatAChangeTakesAwayOfWhatStands_IsFollowedAsItWas()
    {
        const string Shapes = "src/Shapes.cs";
        const string Asking = "public static class Asking { public static int Ask(Shape shape) => shape.Area(); }\n";
        var area = new GraphAffecting(Shapes) { Id = "csharp:Round.Area()" };

        AffectedTree Shaped(string modifier) => AffectedTree.Of(
            (Shapes, $"public abstract class Shape {{ public virtual int Area() => 0; }}\npublic class Round : Shape {{ public {modifier} int Area() => 3; }}\n"),
            ("src/Asking.cs", Asking),
            ("tests/ShapeTests.cs", "public class ShapeTests { [Fact] public void Asks() { Asking.Ask(new Round()); } [Fact] public void Other() { } }\n"));

        var (overriding, hiding) = (Shaped("override"), Shaped("new"));

        Assert.Equal(["csharp:ShapeTests.Asks()"], AffectedTree.Named(hiding.AffectedSince(overriding, area).Tests));
        Assert.Equal(["csharp:ShapeTests.Asks()"], AffectedTree.Named(overriding.AffectedSince(hiding, area).Tests));
        Assert.Empty(hiding.Affected(area).Tests);

        var kept = hiding.Before(overriding, area);

        Assert.Equal([(area, true)], kept.Changes.Select(was => (was.Change, was.Held)));
        Assert.Empty(kept.Changes[0].Began);
        Assert.Empty(kept.Steps);
        Assert.Equal(["declaration csharp:Round.Area()"], overriding.Before(hiding, area).Steps.Keys.Order(StringComparer.Ordinal));

        AffectedTree Exported(string export) => AffectedTree.Of(
            ("src/cart.js", $"{export}function add() {{}}\n"),
            ("test/cart.test.js", "import { add } from '../src/cart.js';\nimport { test } from 'vitest';\ntest('adds', () => add());\ntest('other', () => {});\n"));

        Assert.Equal(
            ["javascript:test/cart.test.js.'adds'"],
            AffectedTree.Named(Exported(string.Empty).AffectedSince(Exported("export "), new GraphAffecting("src/cart.js") { Id = "javascript:src/cart.js.add" }).Tests));

        AffectedTree Using(string usings) => AffectedTree.Of(
            ("a/A.csproj", Project()),
            ("a/Usings.cs", usings),
            ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n"),
            ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n"));

        Assert.Equal(["csharp:ATests.A()"], AffectedTree.Named(Using("using System;\n").AffectedSince(Using("global using System.Text;\n"), new GraphAffecting("a/Usings.cs")).Tests));
    }

    /// <summary>
    /// A file taken out chooses no test that named it by a text: the last of a folder, or of those a pattern or the
    /// beginning of an embedded name matched, and one of two that one name was of, which is now the other's alone.
    /// </summary>
    [Theory]
    [InlineData("data/last/only.json", true)]
    [InlineData("data/matched/only.json", true)]
    [InlineData("data/one/two.json", true)]
    [InlineData("data/begins.txt", true)]
    [InlineData("data/one/same.txt", true)]
    [InlineData("data/none.txt", false)]
    public void AFileTakenOut_IsNotFollowedToWhatNamedItByAText(string path, bool named)
    {
        var before = AffectedTree.Of(
            ("data/last/only.json", "{}\n"),
            ("data/matched/only.json", "{}\n"),
            ("data/one/two.json", "{}\n"),
            ("data/other/two.json", "{}\n"),
            ("data/begins.txt", "text\n"),
            ("data/one/same.txt", "text\n"),
            ("data/other/same.txt", "text\n"),
            ("data/none.txt", "text\n"),
            ("tests/Tests.csproj", Project("""
                <EmbeddedResource Include="../data/begins.txt" LogicalName="Texts.begins" />
                <EmbeddedResource Include="../data/one/same.txt" LogicalName="the-same" />
                <EmbeddedResource Include="../data/other/same.txt" LogicalName="the-same" />
                """)),
            ("tests/ReadTests.cs", """
                using System.IO;

                public class ReadTests
                {
                    [Fact] public void Lists() { Directory.GetFiles("data/last"); }
                    [Fact] public void Matches() { Directory.GetFiles("data/matched", "*.json"); }
                    [Fact] public void Ends() { Find.Text("two.json"); }
                    [Fact] public void Begins() { Find.Embedded("Texts." + Find.Name); }
                    [Fact] public void Same() { Find.Embedded("the-same"); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Empty(before.AffectedWithout(before.Without(path), path).Tests);
        Assert.Equal(named, before.Queries.Steps($"file:{path}", GraphRelations.Edges(GraphRelations.Readers)).Any());
    }

    /// <summary>A part of a type that another file holds the rest of is taken out with what it alone declared, and the type is still what it was part of.</summary>
    [Fact]
    public void APartTakenOut_IsOfItsType()
    {
        var before = AffectedTree.Of(
            (Cart, "public partial class Cart { public void Add() { } }\n"),
            ("src/Cart.More.cs", "public partial class Cart { public void Save() { } public static void Clear() { } }\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } [Fact] public void Clears() { Cart.Clear(); } [Fact] public void Other() { } }\n"));

        var after = before.Without("src/Cart.More.cs");

        Assert.Equal(["csharp:CartTests.Adds()", "csharp:CartTests.Clears()"], AffectedTree.Named(before.AffectedWithout(after, "src/Cart.More.cs").Tests));

        var taken = before.Before(after, new GraphAffecting("src/Cart.More.cs")).Steps;

        // What it declared, which the type holds no more; and of the type's own steps none but those.
        Assert.Contains("declaration csharp:Cart.Clear()", taken.Keys);
        Assert.Equal(["declaration csharp:Cart.Clear()", "declaration csharp:Cart.Save()"], taken["whole csharp:Cart"].Select(step => step.To).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(taken.Keys, place => place.EndsWith("Cart.Add()", StringComparison.Ordinal) || place == "type csharp:Cart");
    }

    /// <summary>What a file's change is told of is what the file declares, and nothing else of a namespace it declares a part of.</summary>
    [Fact]
    public void WhatAFileWas_IsNoneOfTheRestOfItsNamespace()
    {
        var before = AffectedTree.Of(
            ("src/a.cs", "namespace Shop;\n\npublic class A { public void Goes() => B.Go(); }\n"),
            ("src/b.cs", "namespace Shop;\n\npublic class B { public static void Go() { } }\n"));

        var after = before.Without("src/a.cs");
        var taken = before.Before(after, new GraphAffecting("src/a.cs")).Steps;

        Assert.Contains("whole csharp:Shop.A", taken.Keys);
        Assert.DoesNotContain(taken.Keys, place => place.Contains("Shop.B", StringComparison.Ordinal));

        // Nothing calls it any more, so it has a step less, which its own change is told of.
        Assert.Contains("declaration csharp:Shop.B.Go()", before.Before(after, new GraphAffecting("src/b.cs")).Steps.Keys);
    }

    /// <summary>What was there before is kept in a record, and read back as it was: with no test as one is run, which is the view's it was told by.</summary>
    [Fact]
    public void WhatWasBefore_ReadsBackAsItWasWritten()
    {
        var tree = AffectedTree.Of(
            (Cart, "public class Cart : IDisposable { public void Add() { } public void Dispose() { } }\n"),
            ("src/Shop.csproj", Project()),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } }\n"));

        var cart = new GraphAffecting(Cart);
        var after = tree.Without(Cart);
        var before = tree.Before(after, cart);
        var read = JsonSerializer.Deserialize<GraphBefore>(JsonSerializer.Serialize(before, JsonStateFile.Options), JsonStateFile.Options)!;
        var (was, same) = (Assert.Single(before.Changes), Assert.Single(read.Changes));

        Assert.Equal((cart, true), (same.Change, same.Held));
        Assert.Equal([$"loaded file:{Cart}"], was.Began.Select(step => step.To));
        Assert.Equivalent(was.Began, same.Began, strict: true);
        Assert.Equal(before.Steps.Keys, read.Steps.Keys);
        Assert.All(before.Steps, from => Assert.Equivalent(from.Value, read.Steps[from.Key], strict: true));
        Assert.Equal(
            ["declaration csharp:Cart.Add()", "declaration csharp:Cart.Dispose()"],
            before.Steps.Keys.Where(place => place.StartsWith("declaration", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:CartTests.Adds()"], AffectedTree.Named(CodebaseAffected.Of(after.Queries, [cart], [read]).Tests));

        var tests = tree.Before(tree.Without("tests/CartTests.cs"), new GraphAffecting("tests/CartTests.cs")).Steps.Values.SelectMany(steps => steps).Select(step => step.To).ToList();

        Assert.Contains("runs csharp:CartTests", tests);
        Assert.DoesNotContain(tests, place => place.StartsWith("run ", StringComparison.Ordinal));
    }

    // ---- What is told of it ----

    /// <summary>
    /// Each test is told with every change that reaches it and its best path - from the change, by each node once, each as
    /// it stands to the one before - and the tests a change is tested by directly come first. A change that reaches none
    /// is told with all it did reach, the nearest first, and one that reaches nothing with nothing.
    /// </summary>
    [Fact]
    public void EachTest_IsToldWithItsChangesAndItsPath_AndAChangeThatReachesNone_WithWhatItDid()
    {
        var tree = AffectedTree.Of(
            (Cart, """
                namespace Shop;

                public class Cart
                {
                    public void Add() { Check(); }
                    public static void Check() { }
                    public static void Print() { }
                    public static void Report() { Print(); }
                    public static void Alone() { }
                }
                """),
            ("src/Sizes.cs", "namespace Shop;\n\npublic static class Sizes { public static int Most() => 1; }\n"),
            ("data/none.txt", "text\n"),
            ("tests/CartTests.cs", """
                using Shop;

                public class CartTests
                {
                    private readonly int _most = Sizes.Most();
                    [Fact] public void Adds() { new Cart().Add(); }
                    [Fact] public void Checks() { Cart.Check(); }
                }
                """));

        var check = new GraphAffecting(Cart) { Id = "csharp:Shop.Cart.Check()" };
        var add = new GraphAffecting(Cart) { Id = "csharp:Shop.Cart.Add()" };
        var print = new GraphAffecting(Cart) { Id = "csharp:Shop.Cart.Print()" };
        var none = new GraphAffecting("data/none.txt");
        var most = new GraphAffecting("src/Sizes.cs") { Id = "csharp:Shop.Sizes.Most()" };
        var affected = tree.Affected(check, add, print, none, most);

        Assert.Equal([check, add, print, none, most], affected.Changes);
        Assert.Equal(["csharp:CartTests.Adds()", "csharp:CartTests.Checks()"], AffectedTree.Named(affected.Tests));
        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.Unbounded);
        Assert.Equal([print, none], affected.Untested);

        var adds = affected.Tests.Single(test => test.Id == "csharp:CartTests.Adds()");
        var checks = affected.Tests.Single(test => test.Id == "csharp:CartTests.Checks()");

        Assert.Equal([check, add, most], affected.ChangesOf(adds));
        Assert.Equal([check, most], affected.ChangesOf(checks));
        Assert.Equal(["Shop.Cart.Check changed", "CartTests.Checks tests Shop.Cart.Check"], AffectedTree.Said(affected.PathOf(checks)));

        // A path goes by each node once, however many places of it the walk went through.
        var read = tree.Affected("src/Sizes.cs", "csharp:Shop.Sizes.Most()");
        Assert.Equal(
            ["Shop.Sizes.Most changed", "CartTests._most calls Shop.Sizes.Most", "CartTests runs CartTests._most with it", "CartTests.Adds is run by CartTests"],
            AffectedTree.Said(read.PathOf(read.Tests.Single(test => test.Id == "csharp:CartTests.Adds()"))));

        Assert.Equal(["Shop.Cart.Report calls Shop.Cart.Print", "src/Cart.cs holds Shop.Cart.Print"], AffectedTree.Said(affected.ReachedBy(print)).Order(StringComparer.Ordinal));
        Assert.Empty(affected.ReachedBy(none));

        // Only what was asked of, and what was answered, is told of.
        Assert.Throws<ArgumentOutOfRangeException>("change", () => affected.ReachedBy(new GraphAffecting("other")));
        Assert.Throws<ArgumentOutOfRangeException>("test", () => affected.PathOf(adds with { Id = "other" }));
    }

    /// <summary>
    /// A document's link is no part of the text what imports the document takes in: a change of the file it links to reaches
    /// what imports that file, and never what imports the linking document alone.
    /// </summary>
    [Fact]
    public void ALinkOfADocument_CarriesNoChangeOfWhatItNames_ToWhatImportsTheDocument()
    {
        var tree = AffectedTree.Of(
            ("docs/guide.md", "# Guide\n\nSee [the cart](cart.md).\n"),
            ("docs/cart.md", "# Cart\n"),
            ("test/guide.test.js", "import guide from '../docs/guide.md';\nimport { test } from 'vitest';\ntest('guide', () => guide);\n"),
            ("test/cart.test.js", "import cart from '../docs/cart.md';\nimport { test } from 'vitest';\ntest('cart', () => cart);\n"));

        Assert.Equal(["javascript:test/cart.test.js.'cart'"], AffectedTree.Named(tree.Affected("docs/cart.md").Tests));
        Assert.Equal(["javascript:test/guide.test.js.'guide'"], AffectedTree.Named(tree.Affected("docs/guide.md").Tests));
    }

    /// <summary>
    /// What code names where the graph cannot bind it - a member of a value whose type its reader cannot tell - is no
    /// reference: a change of what it may name reaches none of the tests that run that code, and what a test's code names
    /// where it is bound is reached.
    /// </summary>
    [Fact]
    public void WhatCodeNamesWhereTheGraphCannotBindIt_IsNoReference()
    {
        var tree = AffectedTree.Of(
            ("src/Cart.cs", "public class Cart { public int Total() => 1; }\n"),
            ("src/Till.cs", "using System.Linq;\n\npublic class Till { public int Ring(Cart[] carts) => carts.Sum(cart => cart.Total()); }\n"),
            ("tests/TillTests.cs", "public class TillTests { [Fact] public void Rings() { _ = new Till().Ring([]); } }\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Totals() { _ = new Cart().Total(); } }\n"));

        Assert.Equal(["csharp:CartTests.Totals()"], AffectedTree.Named(tree.Affected("src/Cart.cs", "csharp:Cart.Total()").Tests));
        Assert.Equal(["csharp:TillTests.Rings()"], AffectedTree.Named(tree.Affected("src/Till.cs", "csharp:Till.Ring(Cart[])").Tests));
    }

    /// <summary>No change is no test and no doubt.</summary>
    [Fact]
    public void NoChange_AffectsNothing()
    {
        var affected = AffectedTree.Of(("tests/ATests.cs", "public class ATests { [Fact] public void A() { } }\n")).Affected();

        Assert.Empty(affected.Changes);
        Assert.Empty(affected.Tests);
        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Untested);
    }

    /// <summary>
    /// A program's own beginning that runs a test framework's tests runs every test it is built with, as the framework's
    /// own main would: a change that reaches only it reaches them. One that runs none of them reaches none.
    /// </summary>
    [Fact]
    public void AMainThatRunsATestFramework_ReachesTheTestsItRuns()
    {
        var tree = AffectedTree.Of(
            ("tests/cart_test.cpp", "#include <gtest/gtest.h>\nTEST(Cart, Adds) { }\n"),
            ("tests/main.cpp", "#include <gtest/gtest.h>\nint main(int argc, char** argv)\n{\n    testing::InitGoogleTest(&argc, argv);\n    return RUN_ALL_TESTS();\n}\n"),
            ("tools/main.cpp", "int main(int argc, char** argv) { return argc; }\n"));

        Assert.Equal(["cpp:tests/cart_test.cpp:Cart.Adds"], AffectedTree.Named(tree.Affected("tests/main.cpp", "cpp:tests/main.cpp:main(int,char**)").Tests));
        Assert.Empty(tree.Affected("tools/main.cpp", "cpp:tools/main.cpp:main(int,char**)").Tests);
    }

    /// <summary>
    /// What a runner's configuration has the runner load before every test - a set-up file, one joined to the configuration's
    /// own directory and named as a module, with no extension, whatever root the runner names the rest from, a global set-up, Mocha's first
    /// file, a test environment, a transformer's options however deep its value holds them - is a change of
    /// its project, as package.json's own sections' are: a change of one reaches every test the project runs, whether the
    /// configuration is code, JSON or YAML - a YAML alias read as the value its anchor names. One the configuration names by
    /// a value the reader does not read is named nowhere, so no test is chosen by it.
    /// </summary>
    [Fact]
    public void WhatARunnersConfigurationLoads_IsAChangeOfItsProject()
    {
        var tree = AffectedTree.Of(
            ("web/package.json", "{ \"name\": \"web\" }\n"),
            ("web/jest.config.js", "module.exports = {\n  rootDir: 'test',\n  setupFiles: ['<rootDir>/setup.js', 'jest-canvas-mock'],\n  setupFilesAfterEnv: [path.join(__dirname, 'test/after')],\n  globalSetup: require.resolve('./test/global.js'),\n  testEnvironment: '<rootDir>/env.js',\n  transform: { js: ['babel-jest', { configFile: './babel.js', cache: false, workers: 2 }] },\n};\n"),
            ("web/test/setup.js", "global.ready = true;\n"),
            ("web/test/after.js", "global.after = true;\n"),
            ("web/test/global.js", "module.exports = async () => {};\n"),
            ("web/test/env.js", "module.exports = class Env {};\n"),
            ("web/test/babel.js", "module.exports = {};\n"),
            ("web/test/cart.test.js", "test('adds', () => {});\n"),
            ("api/package.json", "{ \"name\": \"api\" }\n"),
            ("api/.mocharc.json", "{ \"require\": [\"ts-node/register\", \"./test/setup.js\"], \"file\": \"./test/first.js\" }\n"),
            ("api/test/setup.js", "global.ready = true;\n"),
            ("api/test/first.js", "global.first = true;\n"),
            ("api/test/order.spec.js", "it('ships', () => {});\n"),
            ("jobs/package.json", "{ \"name\": \"jobs\" }\n"),
            ("jobs/.mocharc.yml", "x-hooks: &hooks ./test/hooks.js\nrequire:\n  - *hooks\n  - ./test/more.js\n"),
            ("jobs/test/hooks.js", "global.ready = true;\n"),
            ("jobs/test/more.js", "global.more = true;\n"),
            ("jobs/test/run.spec.js", "it('runs', () => {});\n"));

        (string Setup, string Test)[] loaded =
        [
            ("web/test/setup.js", "web/test/cart.test.js"), ("web/test/after.js", "web/test/cart.test.js"), ("web/test/global.js", "web/test/cart.test.js"),
            ("web/test/env.js", "web/test/cart.test.js"), ("web/test/babel.js", "web/test/cart.test.js"),
            ("api/test/setup.js", "api/test/order.spec.js"), ("api/test/first.js", "api/test/order.spec.js"),
            ("jobs/test/hooks.js", "jobs/test/run.spec.js"), ("jobs/test/more.js", "jobs/test/run.spec.js"),
        ];

        foreach (var (setup, test) in loaded)
        {
            var affected = tree.Affected(setup);

            Assert.Equal([test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // Named by a value the reader does not read: what it loads is not known, and chooses no test.
        var computed = tree.With(("web/jest.config.js", "const setups = ['./test/setup.js'];\nmodule.exports = { setupFiles: setups };\n"));
        Assert.Empty(computed.Affected("web/test/after.js").Tests);

        // Nor does what an alias whose anchor the file does not hold stands for - as what it loads, or merged anywhere in the
        // file - and what follows the place a file stops reading at, in YAML as in JSON.
        (string Path, string Text, string Changed)[] unread =
        [
            ("jobs/.mocharc.yml", "require:\n  - *hooks\n  - ./test/more.js\n", "jobs/test/hooks.js"),
            ("jobs/.mocharc.yml", "<<: *defaults\nrequire: ./test/more.js\n", "jobs/test/hooks.js"),
            ("jobs/.mocharc.yml", "require: ./test/more.js\nfile: @{{ hooks }}\n", "jobs/test/hooks.js"),
            ("api/.mocharc.json", "{ \"require\": [\"./test/setup.js\" }\n", "api/test/first.js"),
        ];

        foreach (var (path, text, changed) in unread)
        {
            Assert.Empty(tree.With((path, text)).Affected(changed).Tests);
        }
    }

    /// <summary>
    /// What a runner's configuration has it load is named from the root its runner reads there: Vitest's and Vite's root,
    /// test.root before it, a workspace's project's own, a path joined to __dirname among them; Jest's rootDir, of the
    /// configuration or the project that gives it alone - a project that gives none named from the configuration's
    /// directory, and a &lt;rootDir&gt; a project's begins with that directory, in code, JSON and a package's jest section alike.
    /// An object that spreads another in, which may bring a root, and one no other holds in a file that gives a root, which
    /// may place it under one by a name, are named from every root the file gives and its directory. A Vitest configuration
    /// that merges a Vite one in - by mergeConfig or a spread, bound by an import of it, found with every extension a runner
    /// tries (.mts) - names its loads from that one's root first, and from every root besides where the Vite one comes after a
    /// root of its own: a root written alone from the run's directory, one joined to __dirname from the merged file's. Where
    /// the root cannot be told - a value the reader does not read, a path from the root of a disk, a configuration merged in
    /// that it cannot place or that does not tell its own - what the configuration loads is not known and chooses no test,
    /// never the file's directory taken for it.
    /// </summary>
    [Fact]
    public void WhatARunnersConfigurationLoads_IsNamedFromTheRootItsRunnerReads()
    {
        var tree = AffectedTree.Of(
            ("web/package.json", "{ \"name\": \"web\" }\n"),
            ("web/vitest.config.ts", "export default { root: 'src', test: { setupFiles: ['./setup.ts'] } };\n"),
            ("web/setup.ts", "export {};\n"),
            ("web/src/setup.ts", "export {};\n"),
            ("web/src/cart.test.ts", "import { test } from 'vitest';\ntest('adds', () => {});\n"),
            ("app/package.json", "{ \"name\": \"app\" }\n"),
            ("app/vite.config.ts", "import path from 'node:path';\nexport default defineConfig({\n  root: 'client',\n  test: { root: path.resolve(__dirname, 'spec'), globalSetup: './global.ts' },\n});\n"),
            ("app/client/global.ts", "export default () => {};\n"),
            ("app/spec/global.ts", "export default () => {};\n"),
            ("app/spec/page.test.ts", "import { test } from 'vitest';\ntest('shows', () => {});\n"),
            ("lib/package.json", "{ \"name\": \"lib\" }\n"),
            ("lib/jest.config.js", "module.exports = {\n  rootDir: 'src',\n  setupFiles: ['<rootDir>/own.js'],\n  projects: [{ setupFiles: ['<rootDir>/setup.js'] }],\n};\n"),
            ("lib/setup.js", "global.ready = true;\n"),
            ("lib/own.js", "global.own = true;\n"),
            ("lib/src/own.js", "global.own = true;\n"),
            ("lib/src/setup.js", "global.ready = true;\n"),
            ("lib/test/sum.test.js", "test('sums', () => {});\n"),
            ("kit/package.json", "{ \"name\": \"kit\" }\n"),
            ("kit/vitest.config.ts", "const base = { root: 'src' };\nexport default { ...base, test: { setupFiles: ['./setup.ts'] } };\n"),
            ("kit/setup.ts", "export {};\n"),
            ("kit/src/setup.ts", "export {};\n"),
            ("kit/src/kit.test.ts", "import { test } from 'vitest';\ntest('kits', () => {});\n"),
            ("ws/package.json", "{ \"name\": \"ws\" }\n"),
            ("ws/vitest.workspace.json", "[\n  { \"root\": \"pkg\", \"test\": { \"setupFiles\": [\"./setup.ts\"] } }\n]\n"),
            ("ws/setup.ts", "export {};\n"),
            ("ws/pkg/setup.ts", "export {};\n"),
            ("ws/pkg/one.test.ts", "import { test } from 'vitest';\ntest('one', () => {});\n"),
            ("pk/package.json", "{ \"name\": \"pk\", \"jest\": { \"rootDir\": \"src\", \"projects\": [{ \"rootDir\": \"other\", \"setupFiles\": [\"<rootDir>/setup.js\"] }] } }\n"),
            ("pk/other/setup.js", "global.ready = true;\n"),
            ("pk/src/setup.js", "global.ready = true;\n"),
            ("pk/test/pk.test.js", "test('packs', () => {});\n"),
            ("rd/package.json", "{ \"name\": \"rd\" }\n"),
            ("rd/jest.config.js", "module.exports = {\n  projects: [{ displayName: 'client', rootDir: '<rootDir>/client', setupFiles: ['<rootDir>/setup.js'] }],\n};\n"),
            ("rd/setup.js", "global.ready = true;\n"),
            ("rd/client/setup.js", "global.ready = true;\n"),
            ("rd/test/rd.test.js", "test('roots', () => {});\n"),
            ("rj/package.json", "{ \"name\": \"rj\" }\n"),
            ("rj/jest.config.json", "{ \"projects\": [{ \"rootDir\": \"<rootDir>/client\", \"setupFiles\": [\"<rootDir>/setup.js\"] }] }\n"),
            ("rj/setup.js", "global.ready = true;\n"),
            ("rj/client/setup.js", "global.ready = true;\n"),
            ("rj/test/rj.test.js", "test('reads', () => {});\n"),
            ("rp/package.json", "{ \"name\": \"rp\", \"jest\": { \"projects\": [{ \"rootDir\": \"<rootDir>/client\", \"setupFiles\": [\"<rootDir>/setup.js\"] }] } }\n"),
            ("rp/setup.js", "global.ready = true;\n"),
            ("rp/client/setup.js", "global.ready = true;\n"),
            ("rp/test/rp.test.js", "test('sections', () => {});\n"),
            ("vp/package.json", "{ \"name\": \"vp\" }\n"),
            ("vp/vitest.config.ts", "const test = { setupFiles: ['./setup.ts'] };\nexport default { root: 'src', test };\n"),
            ("vp/setup.ts", "export {};\n"),
            ("vp/src/setup.ts", "export {};\n"),
            ("vp/src/vp.test.ts", "import { test } from 'vitest';\ntest('placed', () => {});\n"),
            ("mv/package.json", "{ \"name\": \"mv\" }\n"),
            ("mv/vite.config.ts", "export default { root: 'src' };\n"),
            ("mv/vitest.config.ts", "import viteConfig from './vite.config';\nexport default mergeConfig(viteConfig, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n"),
            ("mv/base.ts", "export default {};\n"),
            ("mv/setup.ts", "export {};\n"),
            ("mv/lib/setup.ts", "export {};\n"),
            ("mv/src/setup.ts", "export {};\n"),
            ("mv/src/mv.test.ts", "import { test } from 'vitest';\ntest('merges', () => {});\n"),
            ("ms/package.json", "{ \"name\": \"ms\" }\n"),
            ("ms/vite.config.ts", "export default { root: 'src' };\n"),
            ("ms/vitest.config.ts", "import viteConfig from './vite.config';\nexport default { ...viteConfig, define: { ...process.env }, test: { exclude: ['e2e', ...configDefaults.exclude], setupFiles: ['./setup.ts'] } };\n"),
            ("ms/setup.ts", "export {};\n"),
            ("ms/src/setup.ts", "export {};\n"),
            ("ms/src/ms.test.ts", "import { test } from 'vitest';\ntest('spreads', () => {});\n"),
            ("fs/package.json", "{ \"name\": \"fs\" }\n"),
            ("fs/vite.config.ts", "export default { root: 'src' };\n"),
            ("fs/src/setup.ts", "export {};\n"),
            ("fa/package.json", "{ \"name\": \"fa\" }\n"),
            ("fa/vitest.config.ts", "import shared from '../fs/vite.config';\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n"),
            ("fa/src/setup.ts", "export {};\n"),
            ("fa/src/fa.test.ts", "import { test } from 'vitest';\ntest('roots', () => {});\n"),
            ("mt/package.json", "{ \"name\": \"mt\" }\n"),
            ("mt/vite.config.mts", "export default { root: 'src' };\n"),
            ("mt/vitest.config.ts", "import viteConfig from './vite.config';\nexport default mergeConfig(viteConfig, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n"),
            ("mt/setup.ts", "export {};\n"),
            ("mt/src/setup.ts", "export {};\n"),
            ("mt/src/mt.test.ts", "import { test } from 'vitest';\ntest('tries', () => {});\n"));

        (string Changed, string? Test)[] reached =
        [
            ("web/src/setup.ts", "web/src/cart.test.ts"), ("web/setup.ts", null),
            ("app/spec/global.ts", "app/spec/page.test.ts"), ("app/client/global.ts", null),
            ("lib/src/own.js", "lib/test/sum.test.js"), ("lib/own.js", null), ("lib/setup.js", "lib/test/sum.test.js"), ("lib/src/setup.js", null),
            ("kit/setup.ts", "kit/src/kit.test.ts"), ("kit/src/setup.ts", "kit/src/kit.test.ts"),
            ("ws/pkg/setup.ts", "ws/pkg/one.test.ts"), ("ws/setup.ts", null),
            ("pk/other/setup.js", "pk/test/pk.test.js"), ("pk/src/setup.js", null),
            ("rd/client/setup.js", "rd/test/rd.test.js"), ("rd/setup.js", null),
            ("rj/client/setup.js", "rj/test/rj.test.js"), ("rj/setup.js", null),
            ("rp/client/setup.js", "rp/test/rp.test.js"), ("rp/setup.js", null),
            ("vp/src/setup.ts", "vp/src/vp.test.ts"), ("vp/setup.ts", "vp/src/vp.test.ts"),
            ("mv/src/setup.ts", "mv/src/mv.test.ts"), ("mv/setup.ts", null), ("mv/lib/setup.ts", null),
            ("ms/src/setup.ts", "ms/src/ms.test.ts"), ("ms/setup.ts", null),
            ("fa/src/setup.ts", "fa/src/fa.test.ts"), ("fs/src/setup.ts", null),
            ("mt/src/setup.ts", "mt/src/mt.test.ts"), ("mt/setup.ts", null),
        ];

        foreach (var (changed, test) in reached)
        {
            var affected = tree.Affected(changed);

            Assert.Equal(test is null ? [] : [test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // A Vite configuration merged in after a root of the file's own may give the root over it: both are read.
        var after = tree.With(("mv/vitest.config.ts", "import viteConfig from './vite.config';\nexport default mergeConfig(defineConfig({ root: 'lib', test: { setupFiles: ['./setup.ts'] } }), viteConfig);\n"));

        foreach (var (changed, test) in (ReadOnlySpan<(string, string?)>)[("mv/src/setup.ts", "mv/src/mv.test.ts"), ("mv/lib/setup.ts", "mv/src/mv.test.ts")])
        {
            var affected = after.Affected(changed);

            Assert.Equal(test is null ? [] : [test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // A root a configuration merged in from another directory gives is named from the run's, but one joined to __dirname
        // from the merged file's own - however the tree was linked before.
        var beside = tree.With(("fs/vite.config.ts", "import path from 'node:path';\nexport default { root: path.resolve(__dirname, 'src') };\n"));

        foreach (var (changed, test) in (ReadOnlySpan<(string, string?)>)[("fs/src/setup.ts", "fa/src/fa.test.ts"), ("fa/src/setup.ts", null)])
        {
            var affected = beside.Affected(changed);

            Assert.Equal(test is null ? [] : [test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // A name the file binds to an object it writes - given a type, or by a define* call - is read by its own roots, and so
        // tells them; and a configuration merged in under a root of the file's own after it gives none over it.
        (string Path, string Text, string Changed, string Test)[] owned =
        [
            ("mv/vitest.config.ts", "const shared: UserConfig = { root: 'src' };\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts", "mv/src/mv.test.ts"),
            ("mv/vitest.config.ts", "const shared = defineConfig({ root: 'src' });\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts", "mv/src/mv.test.ts"),
            ("fs/vite.config.ts", "import shared from '../ms/vite.config';\nexport default mergeConfig(shared, { root: 'src' });\n", "fa/src/setup.ts", "fa/src/fa.test.ts"),
        ];

        foreach (var (path, text, changed, test) in owned)
        {
            var affected = tree.With((path, text)).Affected(changed);

            Assert.Equal([test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // A root the reader cannot tell - a value it does not read, a path from the root of a disk, a jest section's that is no
        // string, a property of its name written alone, a Vite configuration's, a configuration merged in it cannot place or
        // whose root it cannot tell - leaves what is loaded unknown, in code, JSON and a package's manifest alike.
        (string Path, string Text, string Changed)[] untold =
        [
            ("web/vitest.config.ts", "export default { root: process.env.ROOT, test: { setupFiles: ['./setup.ts'] } };\n", "web/src/setup.ts"),
            ("web/vitest.config.ts", "export default { root: '/srv/web', test: { setupFiles: ['./setup.ts'] } };\n", "web/src/setup.ts"),
            ("web/vitest.config.ts", "const root = 'src';\nexport default { root, test: { setupFiles: ['./setup.ts'] } };\n", "web/src/setup.ts"),
            ("web/vite.config.ts", "export default { root: process.env.ROOT };\n", "web/setup.ts"),
            ("mv/vitest.config.ts", "import base from '@acme/vitest-config';\nexport default mergeConfig(base, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts"),
            ("mv/vitest.config.ts", "import base from './base';\nexport default mergeConfig(base, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts"),
            ("mv/vitest.config.ts", "export default mergeConfig(makeBase(), defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts"),
            ("mv/vitest.config.ts", "import base from '@acme/vitest-config';\nconst shared = base;\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts"),
            ("mv/vitest.config.ts", "import viteConfig from './vite.config';\nconst base = viteConfig({ mode: 'test', command: 'serve' });\nexport default mergeConfig(base, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts"),
            ("mv/vitest.config.ts", "import viteConfig from './gone/vite.config';\nexport default mergeConfig(viteConfig, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts"),
            ("mv/vitest.config.ts", "let shared = { root: 'src' };\nshared = makeBase();\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/lib/setup.ts"),
            ("mv/vitest.config.ts", "function shared() { return { root: 'src' }; }\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/lib/setup.ts"),
            ("ws/vitest.workspace.json", "[\n  { \"root\": 2, \"test\": { \"setupFiles\": [\"./setup.ts\"] } }\n]\n", "ws/pkg/setup.ts"),
            ("pk/package.json", "{ \"name\": \"pk\", \"jest\": { \"rootDir\": [\"src\"], \"setupFiles\": [\"<rootDir>/setup.js\"] } }\n", "pk/src/setup.js"),
        ];

        foreach (var (path, text, changed) in untold)
        {
            Assert.Empty(tree.With((path, text)).Affected(changed).Tests);
        }

        // A configuration merged in that does not tell its roots - one it gives is not read, or one it merges in from elsewhere
        // under no root of its own, a Vite configuration's or a Vitest one's - leaves the merging one's loads unknown too.
        ((string Path, string Text)[] Files, string Changed)[] across =
        [
            ([("mv/vite.config.ts", "import shared from '../ms/vite.config';\nexport default mergeConfig(shared, { plugins: [] });\n")], "mv/src/setup.ts"),
            ([("fs/vite.config.ts", "export default { root: process.env.ROOT };\n")], "fa/src/setup.ts"),
            ([("fs/vite.config.ts", "import shared from '../ms/vite.config';\nexport default { root: 'src', ...shared };\n")], "fa/src/setup.ts"),
            ([("fs/vite.config.ts", "import shared from '../ms/vite.config';\nexport default mergeConfig({ root: 'src' }, shared);\n")], "fa/src/setup.ts"),
            ([("fs/vite.config.ts", "export default mergeConfig(makeBase(), {});\n")], "fa/src/setup.ts"),
            (
                [
                    ("fa/vitest.config.ts", "import shared from '../fs/vitest.config';\nexport default mergeConfig(shared, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n"),
                    ("fs/vitest.config.ts", "import base from './vite.config';\nexport default mergeConfig(base, {});\n"),
                ],
                "fa/src/setup.ts"),
        ];

        foreach (var (files, changed) in across)
        {
            Assert.Empty(tree.With(files).Affected(changed).Tests);
        }
    }

    /// <summary>
    /// What pytest's options have it load before any test - a plugin <c>-p</c> names, pytest-django's settings module - is a
    /// change of the project whose configuration names it, found as Python finds a module, from the configuration's directory
    /// or under a root of its layout, whether a pyproject.toml - its native <c>[tool.pytest]</c> too - a setup.cfg, or pytest's
    /// own pytest.ini, tox.ini or pytest.toml says it; one <c>-p no:</c> turns off names none.
    /// </summary>
    [Fact]
    public void WhatPytestsOptionsLoad_IsAChangeOfItsProject()
    {
        var tree = AffectedTree.Of(
            ("shop/pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest.ini_options]\naddopts = \"-p tests.plugin -p no:cacheprovider\"\nDJANGO_SETTINGS_MODULE = \"shop.settings\"\npythonpath = [\"src\"]\n"),
            ("shop/tests/plugin.py", "READY = True\n"),
            ("shop/src/shop/__init__.py", ""),
            ("shop/src/shop/settings.py", "DEBUG = True\n"),
            ("shop/tests/test_cart.py", "def test_adds():\n    assert True\n"),
            ("jobs/setup.cfg", "[metadata]\nname = jobs\n\n[tool:pytest]\naddopts =\n    -pfixtures.hooks\n"),
            ("jobs/fixtures/hooks/__init__.py", "READY = True\n"),
            ("jobs/tests/test_run.py", "def test_runs():\n    assert True\n"),
            ("jobs/tox.ini", "[tox]\nenvlist = py3\n\n[pytest]\naddopts = -p fixtures.extra\n"),
            ("jobs/fixtures/extra.py", "EXTRA = True\n"),
            ("api/pyproject.toml", "[project]\nname = \"api\"\n"),
            ("api/pytest.ini", "[pytest]\naddopts = -p api_hooks\npythonpath = support\n"),
            ("api/support/api_hooks.py", "READY = True\n"),
            ("api/support/util.py", "def helper():\n    return 1\n"),
            ("api/tests/test_api.py", "import util\n\ndef test_api():\n    assert util.helper()\n"),
            ("lab/pyproject.toml", "[project]\nname = \"lab\"\n\n[tool.pytest]\naddopts = [\"-p\", \"lab_plugin\"]\n"),
            ("lab/lab_plugin.py", "READY = True\n"),
            ("lab/tests/test_lab.py", "def test_lab():\n    assert True\n"),
            ("tools/pyproject.toml", "[project]\nname = \"tools\"\n"),
            ("tools/pytest.toml", "[pytest]\nDJANGO_SETTINGS_MODULE = \"conf.settings\"\n"),
            ("tools/conf/settings.py", "DEBUG = True\n"),
            ("tools/tests/test_tools.py", "def test_tools():\n    assert True\n"));

        // pytest's own configuration - pytest.ini, tox.ini, pytest.toml - is read as a project file is, and reaches the
        // project that looks for it; a pytest.ini's pythonpath is a root a test's bare import is looked for under.
        (string Loaded, string Test)[] loaded =
        [
            ("shop/tests/plugin.py", "shop/tests/test_cart.py"), ("shop/src/shop/settings.py", "shop/tests/test_cart.py"), ("jobs/fixtures/hooks/__init__.py", "jobs/tests/test_run.py"),
            ("jobs/fixtures/extra.py", "jobs/tests/test_run.py"), ("api/support/api_hooks.py", "api/tests/test_api.py"), ("api/support/util.py", "api/tests/test_api.py"),
            ("lab/lab_plugin.py", "lab/tests/test_lab.py"), ("tools/conf/settings.py", "tools/tests/test_tools.py"),
        ];

        foreach (var (file, test) in loaded)
        {
            Assert.Equal([test], tree.Affected(file).Tests.Select(one => one.Path));
        }
    }

    /// <summary>
    /// pytest's own configuration is given to every test below its directory, the root pytest runs them from, whether a
    /// project holds it or none does: a change of it, of a module its options load or of a conftest.py there is a change of
    /// each of those tests, and of no test outside it - a pytest.ini below a project's folder, which the project does not
    /// look for, among them. A testpaths entry outside the directory collects tests the file's place does not tell, which a
    /// change of what the file loads does not choose.
    /// </summary>
    [Fact]
    public void APytestConfigurationWithNoProject_IsAChangeOfTheTestsBelowIt()
    {
        var tree = AffectedTree.Of(
            ("ci/pytest.ini", "[pytest]\naddopts = -p ci_hooks\n"),
            ("ci/ci_hooks.py", "READY = True\n"),
            ("ci/conftest.py", "def helper():\n    return 1\n"),
            ("ci/tests/test_ci.py", "def test_ci():\n    assert True\n"),
            ("web/tox.ini", "[tox]\nenvlist = py3\n\n[pytest]\nDJANGO_SETTINGS_MODULE = site.settings\n"),
            ("web/site/__init__.py", ""),
            ("web/site/settings.py", "DEBUG = True\n"),
            ("web/tests/test_web.py", "def test_web():\n    assert True\n"),
            ("lib/pyproject.toml", "[project]\nname = \"lib\"\n"),
            ("lib/pkg/pytest.toml", "[pytest]\naddopts = [\"-p\", \"pkg_hooks\"]\n"),
            ("lib/pkg/pkg_hooks.py", "READY = True\n"),
            ("lib/pkg/tests/test_pkg.py", "def test_pkg():\n    assert True\n"),
            ("lib/tests/test_lib.py", "def test_lib():\n    assert True\n"),
            ("other/tests/test_other.py", "def test_other():\n    assert True\n"));

        (string Changed, string Test)[] reached =
        [
            ("ci/pytest.ini", "ci/tests/test_ci.py"), ("ci/ci_hooks.py", "ci/tests/test_ci.py"), ("ci/conftest.py", "ci/tests/test_ci.py"),
            ("web/tox.ini", "web/tests/test_web.py"), ("web/site/settings.py", "web/tests/test_web.py"),
            ("lib/pkg/pytest.toml", "lib/pkg/tests/test_pkg.py"), ("lib/pkg/pkg_hooks.py", "lib/pkg/tests/test_pkg.py"),
        ];

        foreach (var (changed, test) in reached)
        {
            var affected = tree.Affected(changed);

            Assert.Equal([test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Unbounded);
        }

        var outside = AffectedTree.Of(
            ("e2e/pytest.ini", "[pytest]\ntestpaths = tests ../suites\naddopts = -p e2e_hooks\n"),
            ("e2e/e2e_hooks.py", "READY = True\n"),
            ("e2e/tests/test_e2e.py", "def test_e2e():\n    assert True\n"),
            ("suites/test_flow.py", "def test_flow():\n    assert True\n"));

        Assert.Equal(["e2e/tests/test_e2e.py"], outside.Affected("e2e/e2e_hooks.py").Tests.Select(one => one.Path));
    }

    /// <summary>
    /// A module a configuration of pytest's loads - a plugin its addopts names, found under its pythonpath - is a change of the
    /// configuration's own tests wherever the module lives, outside every folder of the configuration's projects among them.
    /// </summary>
    [Fact]
    public void WhatAConfigurationLoadsFromOutsideItsProjects_IsAChangeOfItsOwnTests()
    {
        var tree = AffectedTree.Of(
            ("services/api/pyproject.toml", "[project]\nname = \"api\"\n\n[tool.pytest.ini_options]\npythonpath = [\"../../shared\"]\naddopts = \"-p shared_hooks\"\n"),
            ("services/api/tests/test_api.py", "def test_api():\n    assert True\n"),
            ("shared/shared_hooks.py", "READY = True\n"),
            ("integration/pyproject.toml", "[project]\nname = \"integration\"\n"),
            ("integration/api/test_flow.py", "def test_flow():\n    assert True\n"));

        Assert.Equal(["services/api/tests/test_api.py"], tree.Affected("shared/shared_hooks.py").Tests.Select(one => one.Path));
    }

    /// <summary>
    /// The Python files below a configuration of pytest's are read with what it says pytest collects tests by - python_files,
    /// python_classes, python_functions - so a change of what such a test calls reaches it, and a test only pytest's defaults
    /// name in a module only the configuration collects is none. pytest takes the first configuration it finds from where a run
    /// starts, which nothing says: a file is read with every configuration above it a run may take, each whole - one that sets
    /// nothing pytest's defaults - and with pytest's defaults where none stands at the tree's root, so what one run collects is a
    /// test; a configuration at the root leaves no run to the defaults. A change of the configuration's naming reads the files
    /// below it again.
    /// </summary>
    [Fact]
    public void WhatPytestsNamingNames_IsATestOfTheFilesBelowItsConfiguration()
    {
        const string Naming = "[pytest]\npython_files = check_*.py\npython_classes = Check\npython_functions = check\n";
        var tree = AffectedTree.Of(
            ("shop/pytest.ini", Naming),
            ("shop/cart.py", "def total():\n    return 1\n"),
            ("shop/tests/check_cart.py", "from cart import total\n\n\nclass CheckCart:\n    def check_total(self):\n        assert total()\n\n\ndef check_free():\n    assert total()\n\n\ndef test_old():\n    assert total()\n"),
            ("shop/tests/test_more.py", "from cart import total\n\n\ndef test_more():\n    assert total()\n"),
            ("shop/legacy/pytest.ini", "[pytest]\n"),
            ("shop/legacy/check_old.py", "from cart import total\n\n\ndef check_old():\n    assert total()\n"),
            ("shop/legacy/test_kept.py", "from cart import total\n\n\ndef test_kept():\n    assert total()\n"),
            ("web/tests/check_page.py", "def check_page():\n    assert True\n"),
            ("web/tests/test_page.py", "def test_page():\n    assert True\n"),
            ("api/pyproject.toml", "[project]\nname = \"api\"\n\n[tool.pytest.ini_options]\npython_files = [\"check_*.py\"]\n"),
            ("api/pytest.ini", "[pytest]\n"),
            ("api/check_api.py", "def check_api():\n    assert True\n"));

        // shop's run collects check_cart.py by check, and legacy's check_old.py too, a run started in shop/ taking shop's
        // configuration; a run that finds none - none stands at the root - and legacy's, which sets nothing, collect
        // test_more.py and test_kept.py by pytest's defaults. test_old, a test of no run, is none.
        Assert.Equal(
            ["python:shop.legacy.check_old.check_old", "python:shop.legacy.test_kept.test_kept", "python:shop.tests.check_cart.CheckCart.check_total", "python:shop.tests.check_cart.check_free", "python:shop.tests.test_more.test_more"],
            AffectedTree.Named(tree.Affected("shop/cart.py").Tests));
        Assert.Empty(tree.Affected("web/tests/check_page.py").Tests);
        Assert.Equal(["python:web.tests.test_page.test_page"], AffectedTree.Named(tree.Affected("web/tests/test_page.py").Tests));

        // Of two configurations of one directory, the one pytest takes first - a pytest.ini before a pyproject.toml - alone.
        Assert.Empty(tree.Affected("api/check_api.py").Tests);

        // pytest's defaults again: the files below the configuration are read again, and what only its naming named is no test -
        // check_cart.py no module pytest collects, so its test_old none either.
        var defaults = tree.With(("shop/pytest.ini", "[pytest]\n"));
        Assert.Equal(["python:shop.legacy.test_kept.test_kept", "python:shop.tests.test_more.test_more"], AffectedTree.Named(defaults.Affected("shop/cart.py").Tests));

        // A configuration at the root is taken by every run below it: none is left to pytest's defaults.
        var closed = AffectedTree.Of(
            ("pytest.ini", "[pytest]\npython_files = check_*.py\n"),
            ("lib/cart.py", "def total():\n    return 1\n"),
            ("lib/test_lib.py", "from cart import total\n\n\ndef test_lib():\n    assert total()\n"),
            ("lib/check_lib.py", "from cart import total\n\n\ndef test_checked():\n    assert total()\n"));
        Assert.Equal(["python:lib.check_lib.test_checked"], AffectedTree.Named(closed.Affected("lib/cart.py").Tests));

        // pytest reads an INI file's [pytest] alone, by its extension: a pytest.ini that holds only [tool:pytest] is a run of
        // pytest's defaults, and a tox.ini that holds only that is no configuration of pytest's, so a setup.cfg beside it is
        // the one pytest takes there.
        var sections = AffectedTree.Of(
            ("pytest.ini", "[tool:pytest]\npython_functions = check\n"),
            ("lib/cart.py", "def total():\n    return 1\n"),
            ("lib/test_lib.py", "from cart import total\n\n\ndef test_lib():\n    assert total()\n\n\ndef check_lib():\n    assert total()\n"),
            ("pkg/tox.ini", "[tool:pytest]\naddopts = -ra\n"),
            ("pkg/setup.cfg", "[metadata]\nname = pkg\n\n[tool:pytest]\npython_files = check_*.py\n"),
            ("pkg/money.py", "def total():\n    return 1\n"),
            ("pkg/check_money.py", "from money import total\n\n\ndef test_total():\n    assert total()\n"));
        Assert.Equal(["python:lib.test_lib.test_lib"], AffectedTree.Named(sections.Affected("lib/cart.py").Tests));
        Assert.Equal(["python:pkg.check_money.test_total"], AffectedTree.Named(sections.Affected("pkg/money.py").Tests));
    }

    /// <summary>
    /// A class's methods are named by every run of the tree, for a class built on it may stand in a file another
    /// configuration's run collects, which runs what it inherits by its own naming: so a change of what such a method calls
    /// reaches each test class built on it, though no run of the base's own file names it - a plain class's, or a test class's
    /// whose own runs name only test* - and so does a name such a class binds to a value; the test class itself runs neither, for
    /// none of its own runs names them. A package's <c>__init__.py</c> is collected as any module, where python_files names it
    /// alone: pytest 7 collected its module so too.
    /// </summary>
    [Fact]
    public void AClassesMethods_AreNamedByEveryRunOfTheTree_ForAClassBuiltOnIt()
    {
        var tree = AffectedTree.Of(
            ("suite/pytest.ini", "[pytest]\npython_functions = check\n"),
            ("lib/cart.py", "def total():\n    return 1\n"),
            ("lib/base.py", "from lib.cart import total\n\n\nclass Base:\n    def check_total(self):\n        assert total()\n\n    check_bound = total\n"),
            ("lib/test_base.py", "from lib.cart import total\n\n\nclass TestBase:\n    def check_more(self):\n        assert total()\n\n    check_also = total\n"),
            ("suite/test_shop.py", "from lib.base import Base\nfrom lib.test_base import TestBase\n\n\nclass TestShop(Base):\n    pass\n\n\nclass TestMore(TestBase):\n    pass\n"),
            ("pkg/pytest.ini", "[pytest]\npython_files = __init__.py\n"),
            ("pkg/__init__.py", "from lib.cart import total\n\n\ndef test_init():\n    assert total()\n"),
            ("other/__init__.py", "from lib.cart import total\n\n\ndef test_other():\n    assert total()\n"));

        Assert.Equal(
            [
                "python:pkg.test_init", "python:suite.test_shop.TestMore runs python:lib.test_base.TestBase.check_also",
                "python:suite.test_shop.TestMore runs python:lib.test_base.TestBase.check_more", "python:suite.test_shop.TestShop runs python:lib.base.Base.check_bound",
                "python:suite.test_shop.TestShop runs python:lib.base.Base.check_total",
            ],
            AffectedTree.Named(tree.Affected("lib/cart.py").Tests));
    }

    /// <summary>
    /// What PHPUnit's configuration has it load before any test - its bootstrap - is a change of the package that looks for
    /// it, under each name PHPUnit looks for it by, phpunit.xml.dist among them; where the file stops reading as XML, what it
    /// loads is not known and chooses no test.
    /// </summary>
    [Fact]
    public void WhatPhpUnitsConfigurationLoads_IsAChangeOfItsPackage()
    {
        var tree = AffectedTree.Of(
            ("shop/composer.json", "{ \"name\": \"acme/shop\" }\n"),
            ("shop/phpunit.xml.dist", "<phpunit bootstrap=\"tests/bootstrap.php\">\n</phpunit>\n"),
            ("shop/tests/bootstrap.php", "<?php\n\ndefine('READY', true);\n"),
            ("shop/src/money.php", "<?php\n\nfunction money() { return 1; }\n"),
            ("shop/tests/CartTest.php", "<?php\n\nuse PHPUnit\\Framework\\TestCase;\n\nclass CartTest extends TestCase { public function testAdds(): void { } }\n"));

        Assert.Equal(["shop/tests/CartTest.php"], tree.Affected("shop/tests/bootstrap.php").Tests.Select(test => test.Path));

        var broken = tree.With(("shop/phpunit.xml.dist", "<phpunit bootstrap=\"tests/bootstrap.php\">\n  <testsuites>\n</phpunit>\n")).Affected("shop/src/money.php");

        Assert.Empty(broken.Tests);
    }

    /// <summary>
    /// A test a helper of another file makes runs in the file whose code calls the helper - through each function that calls
    /// it in turn - so that file is what it is listed by, never the helper's; and a change of the group that calls the helper
    /// reaches it, for it runs there. One a helper nothing linked calls makes is no test listed: which file runs it is
    /// not known.
    /// </summary>
    [Fact]
    public void ATestAHelperOfAnotherFileMakes_RunsInTheFileThatCallsIt()
    {
        var tree = AffectedTree.Of(
            ("package.json", "{ \"name\": \"shop\" }\n"),
            ("test/shared.js", "export function behavesLikeACart(make) {\n  it('adds', () => { make().add(1); });\n}\nexport function viaAnother(make) {\n  behavesLikeACart(make);\n}\nexport function unused() {\n  it('never', () => {});\n}\n"),
            ("test/cart.test.js", "import { behavesLikeACart } from './shared.js';\ndescribe('Cart', () => {\n  behavesLikeACart(() => ({ add() {} }));\n});\n"),
            ("test/order.test.js", "import { viaAnother } from './shared.js';\ndescribe('Order', () => {\n  viaAnother(() => ({ add() {} }));\n});\n"));

        var affected = tree.Affected("test/shared.js");
        var made = Assert.Single(affected.Tests);

        Assert.Equal("test/shared.js", made.Path);
        Assert.Equal(["test/cart.test.js", "test/order.test.js"], made.Files);

        // A change of the group that calls the helper - itself, or through a function - runs what the helper makes in it.
        Assert.Contains(tree.Affected("test/cart.test.js").Tests, test => test.Path == "test/shared.js");
        Assert.Contains(tree.Affected("test/order.test.js").Tests, test => test.Path == "test/shared.js");
    }

    /// <summary>
    /// A test* name a pytest file binds to a value - <c>test_one = make(1)</c> - is a test that runs what the value is: a
    /// change of make reaches it. One bound to a value that says nothing of what it runs is
    /// reached by its own file alone.
    /// </summary>
    [Fact]
    public void ATestBoundToAValue_IsReachedByWhatTheValueCalls()
    {
        var tree = AffectedTree.Of(
            ("pyproject.toml", "[project]\nname = \"shop\"\n"),
            ("tests/helpers.py", "def make(n):\n    def check():\n        assert n\n    return check\n"),
            ("tests/test_bound.py", "from helpers import make\n\ntest_one = make(1)\ntest_other = CASES[0]\n"));

        var affected = tree.Affected("tests/helpers.py", "python:tests.helpers.make");

        Assert.Contains(affected.Tests, test => test.Id.EndsWith(".test_one", StringComparison.Ordinal));
        Assert.DoesNotContain(affected.Tests, test => test.Id.EndsWith(".test_other", StringComparison.Ordinal));
        Assert.Contains(tree.Affected("tests/test_bound.py").Tests, test => test.Id.EndsWith(".test_other", StringComparison.Ordinal));
    }

    /// <summary>
    /// A use of a macro of the project's own that writes a framework's test - another file's, given arguments and a body
    /// where a declaration stands - is a test where it is used, reached by a change of the macro's file through what it
    /// includes as by what its body calls, and the macro no test of its own: so the file that uses it is what the test is
    /// listed by; a use of a macro whose text writes such a macro of another file is one as well. A use of a macro no file
    /// of the tree defines is none.
    /// </summary>
    [Fact]
    public void AUseOfAMacroThatWritesATest_IsATestWhereItIsUsed()
    {
        var tree = AffectedTree.Of(
            ("tests/cart_test.h", "#pragma once\n#include <gtest/gtest.h>\n#define CART_TEST(name) TEST(Cart, name)\n"),
            ("tests/cart.h", "void add();\n"),
            ("tests/cart_test.cpp", "#include \"cart_test.h\"\n#include \"cart.h\"\n#include <bench/bench.h>\nCART_TEST(Adds)\n{\n    add();\n}\nBENCH_CASE(Speed)\n{\n    add();\n}\n"),
            ("tests/base_test.h", "#pragma once\n#include <gtest/gtest.h>\n#define BASE_TEST(name) TEST(Base, name)\n"),
            ("tests/shop_test.h", "#pragma once\n#include \"base_test.h\"\n#define SHOP_TEST(name) BASE_TEST(name)\n"),
            ("tests/shop_test.cpp", "#include \"shop_test.h\"\n#include \"cart.h\"\nSHOP_TEST(Pays)\n{\n    add();\n}\n"));

        Assert.Equal("tests/cart_test.cpp", Assert.Single(tree.Affected("tests/cart_test.h").Tests).Path);

        // A macro whose text writes another file's that writes a test writes one too, and that one is what its uses are made of.
        Assert.Equal("tests/shop_test.cpp", Assert.Single(tree.Affected("tests/base_test.h").Tests).Path);
        Assert.Equal("tests/shop_test.cpp", Assert.Single(tree.Affected("tests/shop_test.h").Tests).Path);

        var called = tree.Affected("tests/cart.h");

        Assert.Equal(["tests/cart_test.cpp", "tests/shop_test.cpp"], called.Tests.Select(test => test.Path).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(called.Tests, test => test.Id.Contains("BENCH_CASE", StringComparison.Ordinal));
    }

    // ---- Any size ----

    /// <summary>
    /// A chain of calls, a chain of types and a ring of both of any length are walked to their end on no thread's stack,
    /// each place once: twenty thousand calls deep, a test is reached, and so is one a base twenty thousand types up
    /// declares, by its changes told of it. The work is linear in the length - each node the sets' pass meets, way it
    /// follows and node of a set it closes, each place the walk settles and step it follows, each set, place and source of
    /// the reach a counted step (<see cref="LinearWork.Holds"/>), never a clock.
    /// </summary>
    [Fact]
    public void AChainAndARing_OfAnyLength_AreWalkedToTheirEnd()
    {
        static (CodebaseAffected Called, GraphAffecting[] Changes, CodebaseAffected Run) Walked(int deep)
        {
            var calls = new StringBuilder("public static class Calls\n{\n");
            var types = new StringBuilder("public class T0 { public T0() { } [Fact] public void Runs() { } }\n");

            for (var at = 0; at < deep; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"    public static void C{at}() {{ C{(at + 1) % deep}(); }}\n");
                types.Append(CultureInfo.InvariantCulture, $"public class T{at + 1} : T{at} {{ }}\n");
            }

            var tree = AffectedTree.Of(
                ("src/Calls.cs", calls.Append("}\n").ToString()),
                ("tests/Types.cs", types.ToString()),
                ("tests/CallTests.cs", $"public class CallTests {{ [Fact] public void Reaches() {{ Calls.C{deep / 2}(); }} }}\n"));

            var changes = Enumerable.Range(0, 100).Select(at => new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.C{at}()" }).ToArray();
            return (tree.Affected(changes), changes, tree.Affected("tests/Types.cs", "csharp:T0.Runs()"));
        }

        LinearWork.Holds(deep => () => Walked(deep), 200, "a chain of calls and a ring of types walked to their end");

        const int Deep = 20_000;
        var (called, changes, run) = Walked(Deep);
        var test = Assert.Single(called.Tests);

        Assert.Equal("csharp:CallTests.Reaches()", test.Id);
        Assert.Equal(changes, called.ChangesOf(test));

        Assert.Equal(Deep + 1, run.Tests.Count);
        Assert.Contains($"csharp:T{Deep} runs csharp:T0.Runs()", AffectedTree.Named(run.Tests));
    }

    /// <summary>
    /// In a file no compiler binds, a constructor's call of its base's is of the direct base's constructor alone, which no type
    /// inherits: where that base writes none, it is of none, never of a constructor of a type further up that has the direct
    /// base's name. A method such a type declares by that name is inherited, and a call through the base reaches it - from a
    /// method whether or not the direct base writes a constructor, from a constructor where it writes none. Red where such a
    /// call climbs past the direct base (the first two), or where a call of a method by that name does not (the others).
    /// </summary>
    /// <param name="types">The types, <c>A</c>'s base named <c>X</c>.</param>
    /// <param name="calls">Each call <c>A</c>'s code makes, by who makes it and what it is of.</param>
    [Theory]
    [InlineData("namespace N1 { public class X : N2.X { } } namespace N2 { public class X { public X() { } } } public class A : N1.X { }")]
    [InlineData("namespace N1 { public class X : N2.X { } } namespace N2 { public class X { public X() { } } } public class A : N1.X { public A() : base() { } }")]
    [InlineData("public class Y { protected void X() { } } public class X : Y { } public class A : X { public void Go() { base.X(); } }", "csharp:A.Go() > csharp:Y.X()")]
    [InlineData("public class Y { protected void X() { } } public class X : Y { public X() { } } public class A : X { public void Go() { base.X(); } }", "csharp:A > csharp:X.X()", "csharp:A.Go() > csharp:Y.X()")]
    [InlineData("public class Y { protected void X() { } } public class X : Y { } public class A : X { public A() { base.X(); } }", "csharp:A.A() > csharp:Y.X()")]
    public void AConstructorsCallOfItsBases_IsOfTheDirectBaseAlone_AndACallOfAMethodByItsNameClimbs(string types, params string[] calls)
    {
        var tree = AffectedTree.Of(("src/Types.cs", types));

        Assert.Equal(
            calls,
            tree.Queries.ExtractOf("src/Types.cs")!.Nodes.Select(node => node.Id.Whole()).Where(id => id == "csharp:A" || id.StartsWith("csharp:A.", StringComparison.Ordinal))
                .SelectMany(id => tree.Queries.Steps(id, [(GraphSide.Out, CodeEdgeKinds.Calls)]).Select(step => $"{id} > {step.To}")).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A chain of types every other of which writes a constructor that calls its base's by <c>base()</c>, its base writing none, is
    /// linked in work linear in the types: each call looks in its direct base, and climbs no further where no method has that
    /// base's name - each step counted (<see cref="LinearWork.Holds"/>), never a clock. Red where it climbs whatever has the name.
    /// </summary>
    [Fact]
    public void AChainOfTypesWhoseConstructorsCallABaseThatWritesNone_IsLinkedInWorkLinearInTheTypes()
        => LinearWork.Holds(
            size =>
            {
                var types = new StringBuilder("public class T0 { }\n");

                for (var at = 0; at < 2 * size; at += 2)
                {
                    types.Append(CultureInfo.InvariantCulture, $"public class T{at + 1} : T{at} {{ public T{at + 1}() : base() {{ }} }}\npublic class T{at + 2} : T{at + 1} {{ }}\n");
                }

                var text = types.ToString();
                return () => _ = AffectedTree.Of(("src/Types.cs", text));
            },
            100,
            "a chain of types whose constructors call a base that writes none");

    /// <summary>
    /// A hub that thousands of changes lead to, and thousands of tests are reached from, is gone through once: each test is
    /// told with every change in work linear in the changes and the tests - each set, place, arrival and source read of the
    /// reach (gathered, sorted, kept once, hashed), each node, way and place the walk and the sets' pass go through a
    /// counted step (<see cref="LinearWork.Holds"/>) - as those the same changes reach share one list of them. The reach is
    /// the orders of its sources, never a bit a change as wide as all of them: <see cref="AReach_IsTheOrdersOfItsSources_NeverAnArrayAsWideAsTheBatch"/>.
    /// </summary>
    [Fact]
    public void AHub_ThousandsOfChangesAndOfTestsMeetAt_IsGoneThroughOnce()
    {
        static void GoneThrough(int wide)
        {
            var calls = new StringBuilder("public static class Calls\n{\n    public static void Hub()\n    {\n");
            var tests = new StringBuilder("public class HubTests\n{\n");

            for (var at = 0; at < wide; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"        C{at}();\n");
                tests.Append(CultureInfo.InvariantCulture, $"    [Fact] public void T{at}() {{ Calls.Hub(); }}\n");
            }

            calls.Append("    }\n\n");

            for (var at = 0; at < wide; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"    public static void C{at}() {{ }}\n");
            }

            var tree = AffectedTree.Of(("src/Calls.cs", calls.Append("}\n").ToString()), ("tests/HubTests.cs", tests.Append("}\n").ToString()));
            var changes = Enumerable.Range(0, wide).Select(at => new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.C{at}()" }).ToArray();
            var affected = tree.Affected(changes);

            Assert.Equal(wide, affected.Tests.Count);
            Assert.Empty(affected.Untested);

            var reaching = affected.ChangesOf(affected.Tests[0]);

            Assert.Equal(changes, reaching);
            Assert.All(affected.Tests, test => Assert.Same(reaching, affected.ChangesOf(test)));
        }

        LinearWork.Holds(wide => () => GoneThrough(wide), 100, "a hub that thousands of changes and of tests meet at");

        const int Wide = 5_000;
        var calls = new StringBuilder("public static class Calls\n{\n    public static void Hub()\n    {\n");
        var tests = new StringBuilder("public class HubTests\n{\n");

        for (var at = 0; at < Wide; at++)
        {
            calls.Append(CultureInfo.InvariantCulture, $"        C{at}();\n");
            tests.Append(CultureInfo.InvariantCulture, $"    [Fact] public void T{at}() {{ Calls.Hub(); }}\n");
        }

        calls.Append("    }\n\n");

        for (var at = 0; at < Wide; at++)
        {
            calls.Append(CultureInfo.InvariantCulture, $"    public static void C{at}() {{ }}\n");
        }

        var tree = AffectedTree.Of(("src/Calls.cs", calls.Append("}\n").ToString()), ("tests/HubTests.cs", tests.Append("}\n").ToString()));
        var changes = Enumerable.Range(0, Wide).Select(at => new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.C{at}()" }).ToArray();
        var affected = tree.Affected(changes);

        Assert.Equal(Wide, affected.Tests.Count);
        Assert.Empty(affected.Untested);

        var reaching = affected.ChangesOf(affected.Tests[0]);

        Assert.Equal(changes, reaching);
        Assert.All(affected.Tests, test => Assert.Same(reaching, affected.ChangesOf(test)));
    }

    /// <summary>
    /// What a function makes to run where it is called is gone through once, however many call it: a registry that calls
    /// as many helpers, each making a test, as there are functions calling the registry, each from a group of a file of its
    /// own - a change of the registry reaches every group, and each group's tests - takes work linear in the groups and the
    /// tests together (each step counted, by <see cref="LinearWork.Holds"/>), never a walk of what the registry makes from
    /// each group, nor a walk of every caller for each helper to tell the files its test runs in: those are told once a
    /// function, and every helper the registry alone calls shares the registry's, the same set.
    /// </summary>
    [Fact]
    public void WhatAFunctionMakes_IsGoneThroughOnce_HoweverManyCallIt()
    {
        static AffectedTree Made(int many)
        {
            var shared = new StringBuilder();
            var files = new List<(string Path, string Text)> { ("package.json", "{ \"name\": \"shop\" }\n") };

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"export function make{at}() {{\n  it('t{at}', () => {{}});\n}}\n");
            }

            shared.Append("export function registry() {\n");

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"  make{at}();\n");
            }

            shared.Append("}\n");

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"export function via{at}() {{\n  registry();\n}}\n");
                files.Add(($"test/g{at}.test.js", $"import {{ via{at} }} from './shared.js';\ndescribe('G{at}', () => {{\n  via{at}();\n}});\n"));
            }

            files.Add(("test/shared.js", shared.ToString()));
            return AffectedTree.Of([.. files]);
        }

        LinearWork.Holds(
            many =>
            {
                var tree = Made(many);
                return () => Assert.Equal(many, tree.Affected("test/shared.js", "javascript:test/shared.js.registry").Tests.Count);
            },
            20,
            "a registry of helpers that many groups call");

        const int Many = 50;
        var affected = Made(Many).Affected("test/shared.js", "javascript:test/shared.js.registry");

        Assert.Equal(Many, affected.Tests.Count);
        Assert.Equal([.. Enumerable.Range(0, Many).Select(at => $"test/g{at}.test.js").Order(StringComparer.Ordinal)], affected.Tests[0].Files);
        Assert.All(affected.Tests, test => Assert.Same(affected.Tests[0].Files, test.Files));
        Assert.Empty(affected.Doubts);
    }

    /// <summary>
    /// A test a hub reaches and one of the hub's changes reach too is told by the hub's own list, not a copy of it made
    /// for what the change added - which was nothing: one list wherever the changes that reach are the same.
    /// </summary>
    [Fact]
    public void ATestReachedByAHubAndByOneOfItsChanges_SharesTheHubsListOfChanges()
    {
        var tree = AffectedTree.Of(
            ("src/Calls.cs", """
                public static class Calls
                {
                    public static void Hub()
                    {
                        A();
                        B();
                    }

                    public static void A() { }
                    public static void B() { }
                }
                """),
            ("tests/HubTests.cs", """
                public class HubTests
                {
                    [Fact] public void ByTheHub() { Calls.Hub(); }
                    [Fact] public void ByTheHubAndByA() { Calls.Hub(); Calls.A(); }
                }
                """));

        var a = new GraphAffecting("src/Calls.cs") { Id = "csharp:Calls.A()" };
        var b = new GraphAffecting("src/Calls.cs") { Id = "csharp:Calls.B()" };
        var affected = tree.Affected(a, b);

        Assert.Equal(["csharp:HubTests.ByTheHub()", "csharp:HubTests.ByTheHubAndByA()"], AffectedTree.Named(affected.Tests));

        var byTheHub = affected.ChangesOf(affected.Tests[0]);
        var byBoth = affected.ChangesOf(affected.Tests[1]);

        Assert.Equal([a, b], byTheHub);
        Assert.Equal([a, b], byBoth);
        Assert.Same(byTheHub, byBoth);
    }

    /// <summary>
    /// What a batch's reach costs in memory grows with its changes, never with their square: a change is one order in
    /// the reach of a set, never a bit in an array as wide as the batch. Changes that reach no test are sources each -
    /// they are asked of the first test that is asked - so of 1,024 of them and one tested, of 2,048 and of 4,096, the
    /// first asking allocates under 200 bytes a change more than 1,024's (measured: 6 and 13; a bit a change adds 128 and
    /// 384), its bytes a count, never a clock.
    /// </summary>
    [Fact]
    public void AReach_IsTheOrdersOfItsSources_NeverAnArrayAsWideAsTheBatch()
    {
        static long Bytes(int wide)
        {
            var calls = new StringBuilder("public static class Calls\n{\n    public static void Tested() { }\n");
            var changes = new List<GraphAffecting> { new("src/Calls.cs") { Id = "csharp:Calls.Tested()" } };

            for (var at = 0; at < wide; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"    public static void U{at}() {{ }}\n");
                changes.Add(new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.U{at}()" });
            }

            var tree = AffectedTree.Of(("src/Calls.cs", calls.Append("}\n").ToString()), ("tests/CallTests.cs", "public class CallTests { [Fact] public void One() { Calls.Tested(); } }\n"));
            var affected = tree.Affected([.. changes]);
            var test = Assert.Single(affected.Tests);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var reaching = affected.ChangesOf(test);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(changes[0], Assert.Single(reaching));
            return allocated;
        }

        const int Narrow = 1_024;
        var narrow = Bytes(Narrow) / (double)Narrow;

        foreach (var wide in new[] { 2 * Narrow, 4 * Narrow })
        {
            var grown = Bytes(wide) / (double)wide - narrow;

            Assert.True(grown < 200, $"the first asking of {wide:N0} changes allocated {grown:F0} bytes a change more than {Narrow:N0}'s: more than 200");
        }
    }

    /// <summary>An SDK project's text, with <paramref name="items"/> in one group.</summary>
    private static string Project(string items = "") => $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{items}</ItemGroup></Project>\n";

    /// <summary>The ids of the tests of <paramref name="type"/> named in <paramref name="names"/>, by a comma, in order.</summary>
    private static IEnumerable<string> Tests(string type, string names) => names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:{type}.{name}()");
}
