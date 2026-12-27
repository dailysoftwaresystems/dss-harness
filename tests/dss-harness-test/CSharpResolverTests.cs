using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// C#'s resolver binds each reference to what its compiler binds it to, never by a name: a same-named member of another type
/// is no reference, an interface's member is answered by each member that implements it as a dispatch, what is outside the
/// repository is named by its assembly and its documentation id, and what the compiler cannot bind is a doubt with its own
/// words. A project not ready is prepared first by the resolver's preparation, and a file no build compiles is unbound, with why.
/// </summary>
public sealed class CSharpResolverTests
{
    /// <summary>
    /// A call is linked to the member its compiler chose alone: of two types that declare a member of one name, the one of
    /// the other type is no reference - and a call through an interface is linked to the interface's member, answered by the
    /// member that implements it as a dispatch the compiler says.
    /// </summary>
    [Fact]
    public async Task ACall_IsBoundToTheMemberItsCompilerChose_NeverASameNamedOneOfAnotherType_AndAnInterfacesMemberDispatches()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Shop.cs", """
            namespace Shop;
            public interface IRun { void Run(); }
            public sealed class Job : IRun { public void Run() { } }
            public class Pages { public string A() => "a"; }
            public class Other { public string A() => "o"; }
            public static class Use
            {
                public static string Read() => new Pages().A();
                public static void Go() => Make().Run();
                private static IRun Make() => new Job();
            }
            """);

        Assert.True(bound.Bound);
        Assert.Equal(["csharp:/P/Shop.Pages.A()"], Targets(bound, "csharp:/P/Shop.Use.Read()", "A"));
        Assert.Equal(["csharp:/P/Shop.IRun.Run()"], Targets(bound, "csharp:/P/Shop.Use.Go()", "Run"));
        Assert.Equal([new ExtractEdge("csharp:/P/Shop.IRun.Run()", "csharp:/P/Shop.Job.Run()", CodeEdgeKinds.Dispatches, 3)], bound.Edges);

        var linked = CodeGraphLinker.Link([new CodeGraphFile("Shop.cs", CSharpExtractor.Name, bound)], TreeRoots.Any);

        EdgeAssert.Held(new CodeEdge("csharp:/P/Shop.Use.Read()", "csharp:/P/Shop.Pages.A()", CodeEdgeKinds.Calls, 8, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("csharp:/P/Shop.Use.Read()", "csharp:/P/Shop.Pages", CodeEdgeKinds.Instantiates, 8, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind != CodeEdgeKinds.Contains && edge.To == "csharp:/P/Shop.Other.A()");
        EdgeAssert.Held(new CodeEdge("csharp:/P/Shop.IRun.Run()", "csharp:/P/Shop.Job.Run()", CodeEdgeKinds.Dispatches, 3, CodeConfidences.Exact), linked);
    }

    /// <summary>
    /// A file the compiler binds keeps each declaration's summary - its documentation comment read as the reading of syntax
    /// alone reads it - though its project's build writes no documentation file, which is what its compiler parses them for.
    /// </summary>
    [Fact]
    public async Task ABoundFile_KeepsEachDeclarationsSummary_ThoughItsBuildWritesNoDocumentation()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Shop.cs", """
            namespace Shop;
            /// <summary>The pages a shop shows.</summary>
            public class Pages
            {
                /// <summary>Reads the first page.</summary>
                public string A() => "a";
            }
            """);
        var nodes = bound.Nodes.ToDictionary(node => node.Id);

        Assert.True(bound.Bound);
        Assert.Equal("The pages a shop shows.", nodes["csharp:/P/Shop.Pages"].Summary);
        Assert.Equal("Reads the first page.", nodes["csharp:/P/Shop.Pages.A()"].Summary);
    }

    /// <summary>A call of a member outside the repository is bound to it by its assembly and its documentation id, and counted external, never linked.</summary>
    [Fact]
    public async Task ACallOutsideTheRepository_IsBoundToItsAssemblysMember_ByItsDocumentationId()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Say.cs", "public static class Say { public static void Hi() => System.Console.WriteLine(\"hi\"); }\n");

        Assert.Equal(["outside:System.Console:M:System.Console.WriteLine(System.String)"], Targets(bound, "csharp:/P/Say.Hi()", "WriteLine"));

        var linked = CodeGraphLinker.Link([new CodeGraphFile("Say.cs", CSharpExtractor.Name, bound)], TreeRoots.Any);

        Assert.DoesNotContain(linked.Edges, edge => edge.From == "csharp:/P/Say.Hi()");
        Assert.Equal(1, linked.External["csharp:/P/Say.Hi()"]);
    }

    /// <summary>
    /// A reference bound to a declaration of the repository no file of the graph holds is never counted external: the link
    /// signs the declaration it is made in unplaced, a doubt where it is made.
    /// </summary>
    [Fact]
    public async Task AReferenceBoundToWhatTheGraphHoldsNoNodeOf_IsNeverExternal_ButSignedWhereItIsMade()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Say.cs", "public static class Say { public static void Hi() => System.Console.WriteLine(\"hi\"); }\n");
        var unplaced = bound with { References = [.. bound.References.Select(reference => reference.Name == "WriteLine" ? reference with { Targets = ["csharp:/P/Gone.Run()"] } : reference)] };

        var linked = CodeGraphLinker.Link([new CodeGraphFile("Say.cs", CSharpExtractor.Name, unplaced)], TreeRoots.Any);

        Assert.DoesNotContain(linked.Edges, edge => edge.From == "csharp:/P/Say.Hi()");
        Assert.False(linked.External.ContainsKey("csharp:/P/Say.Hi()"));
        Assert.Contains(CodeGraphResolverMarks.Unplaced, linked.Signs["csharp:/P/Say.Hi()"]);
    }

    /// <summary>
    /// A member the compiler makes and no syntax declares - a record's Equals and its operators, a delegate's Invoke - is
    /// bound to the declaration that makes it, its type, so a change of the type reaches what runs it - once from a member,
    /// a delegate's Invoke reached as the parameter naming its type reaches it: a reference of the type, never a making of one, which the copy a <c>with</c> makes and a constructor the compiler makes are; a property's
    /// field it makes is the property's. Never marked unplaced, never counted external.
    /// </summary>
    [Fact]
    public async Task AMemberTheCompilerMakes_IsBoundToTheTypeThatMakesIt_AReferenceNeverAMaking()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Use.cs", """
            public delegate void Run();

            public record Point(int X);

            public class Base { }

            public sealed class Derived : Base { public Derived(int size) { } }

            public sealed class Counter { public int Count { get => field; set => field = value; } }

            public static class Use
            {
                public static Point Make() => new(1);

                public static void Go(Run run, Point point) { run.Invoke(); point.Equals(point); }

                public static bool Differ() => Make() != Make();

                public static object Copy() => Make() with { X = 2 };
            }
            """);
        var linked = CodeGraphLinker.Link([new CodeGraphFile("Use.cs", CSharpExtractor.Name, bound)], TreeRoots.Any);
        var equals = Of("csharp:/P/Use.Go(Run,Point)", "Equals");

        Assert.DoesNotContain(bound.Dynamic, mark => mark.Kind is CodeGraphResolverMarks.Unplaced or CodeGraphResolverMarks.InError);
        Assert.Equal(CodeEdgeKinds.References, equals.Kind);

        // With the type, the member itself, which leads to each value it reads.
        Assert.Equal(["csharp:/P/Point", CodeGraphGeneratedMember.Of("P", "M:Point.Equals(Point)")], equals.Targets!);

        // A delegate's Invoke is a value invoked (its flows'), and reaches the delegate's type once, as the parameter that
        // names it already does: no second reference of what one already reaches.
        Assert.DoesNotContain(bound.References, reference => reference.Name == "Invoke");
        Assert.Equal([CodeEdgeKinds.References], To("csharp:/P/Use.Go(Run,Point)", "csharp:/P/Run"));
        Assert.Equal([CodeEdgeKinds.References], To("csharp:/P/Use.Differ()", "csharp:/P/Point"));
        Assert.Equal([CodeEdgeKinds.Instantiates], To("csharp:/P/Use.Copy()", "csharp:/P/Point"));
        Assert.Equal([CodeEdgeKinds.Instantiates], To("csharp:/P/Derived.Derived(int)", "csharp:/P/Base"));
        Assert.Empty(To("csharp:/P/Counter.Count", "csharp:/P/Counter"));
        Assert.DoesNotContain(linked.External.Keys, from => from.StartsWith("csharp:/P/Use.", StringComparison.Ordinal));

        ExtractReference Of(string from, string name) => CSharpTrees.Reference(bound, from, name);

        IEnumerable<string> To(string from, string to)
            => linked.Edges.Where(edge => edge.From == from && edge.To == to).Select(edge => edge.Kind).Distinct();
    }

    /// <summary>
    /// A member the compiler makes is bound by its symbol to the node made of it - a positional record's Deconstruct, of the
    /// record's parameter list - never to a member its type's code declares of the same name.
    /// </summary>
    [Fact]
    public async Task AMemberTheCompilerMakes_IsBoundToTheNodeMadeOfIt_NeverToOneOfItsName()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Use.cs", "public record Point(int X)\n{\n    public void Deconstruct(out int x, out int y) => (x, y) = (X, 0);\n}\n\npublic static class Use { public static bool Go(Point point) => point is Point(var a) && a > 0; }\n");

        Assert.Equal(["csharp:/P/Point.Deconstruct(out int)"], Targets(bound, "csharp:/P/Use.Go(Point)", "Deconstruct"));
        Assert.Equal(CodeEdgeKinds.Calls, bound.References.Single(reference => reference.From.Whole() == "csharp:/P/Use.Go(Point)" && reference.Name == "Deconstruct").Kind);
    }

    /// <summary>
    /// What a deconstruction calls in a file its compiler binds is what the compiler binds, once: a part taken apart in turn of
    /// a tuple a call gives back calls that part's type's Deconstruct, a loop's taken-apart items the same one, and a tuple the
    /// code writes, or a call gives back, calls none - no call of no target where only the code's text is read - while one
    /// whose Deconstruct the compiler cannot bind is a doubt with its error.
    /// </summary>
    [Fact]
    public async Task ADeconstruction_CallsWhatItsCompilerBinds_OnceAndNoneOfATuple()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();

        // A project that writes no global usings: with System's, the compiler says it cannot infer the type arguments of
        // System.TupleExtensions' Deconstruct instead, which is no Deconstruct of the type's.
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { BuildWrites = false }, "Apart.cs", """
            public sealed record Item(string Name, int Size);

            public sealed class NoParts { }

            public static class Apart
            {
                public static int All(Item[] items)
                {
                    var (a, (name, size)) = Pair();
                    foreach (var (n, s) in items) { }
                    var (d, e) = (1, 2);
                    return a + size + d + e;
                }

                public static void Bad() { (int x, int y) = new NoParts(); }

                public static bool Tested(NoParts parts) => parts is NoParts(var z);

                public static bool Varied(NoParts parts) => parts is var (z, _);

                private static (int, Item) Pair() => default;
            }
            """);
        const string NoDeconstruct = "the compiler cannot bind 'Deconstruct': CS1061: 'NoParts' does not contain a definition for 'Deconstruct' and no accessible extension method 'Deconstruct' accepting a first argument of type 'NoParts' could be found (are you missing a using directive or an assembly reference?)";

        Assert.Equal(
            [("csharp:/P/Apart.All(Item[])", 9, CodeEdgeKinds.Calls, "csharp:/P/Item.Deconstruct(out string,out int)")],
            bound.References.Where(reference => reference.Name == "Deconstruct").Select(reference => (reference.From.Whole(), reference.Line, reference.Kind, string.Join(",", reference.Targets ?? []))));
        Assert.Equal(
            [(15, NoDeconstruct, "csharp:/P/Apart.Bad()"), (17, NoDeconstruct, "csharp:/P/Apart.Tested(NoParts)"), (19, NoDeconstruct, "csharp:/P/Apart.Varied(NoParts)")],
            bound.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.InError).Select(mark => (mark.Line, mark.Why, mark.Node?.Whole())));
    }

    /// <summary>
    /// A static member is reached by its contract as an instance one is: a repository interface's static abstract member,
    /// which a call on a type parameter runs, dispatches to each type's that answers it, and an operator that answers a
    /// static abstract member of an interface outside the repository - one generic math calls - is run wherever a value of
    /// its type is.
    /// </summary>
    [Fact]
    public async Task AStaticMemberReachedByContract_DispatchesAndIsRunWithItsHolder()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Shop.cs", """
            using System.Numerics;
            namespace Shop;
            public interface IMake<T> where T : IMake<T> { static abstract T Create(); }
            public sealed class Widget : IMake<Widget> { public static Widget Create() => new(); }
            public readonly record struct Money(decimal Value) : IAdditionOperators<Money, Money, Money>
            {
                public static Money operator +(Money left, Money right) => new(left.Value + right.Value);
            }
            public static class Use
            {
                public static T Made<T>() where T : IMake<T> => T.Create();
            }
            """);

        Assert.Equal(["csharp:/P/Shop.IMake`1.Create()"], Targets(bound, "csharp:/P/Shop.Use.Made`1()", "Create"));
        Assert.Contains(new ExtractEdge("csharp:/P/Shop.IMake`1.Create()", "csharp:/P/Shop.Widget.Create()", CodeEdgeKinds.Dispatches, 4), bound.Edges!);
        Assert.True(Assert.Single(bound.Nodes, node => node.SubKind == "operator").WithHolder);
    }

    /// <summary>
    /// What a test framework finds by a name as it runs is bound by the compiler's types, never by a name the file writes: a
    /// data source's member on the type the attribute's type binds to - never the test's own member of that name - the
    /// enumerator a class of cases implements, whatever alias names it, and a collection's use to the fixture its compilation
    /// defines by the name the compiler reads of a constant another file declares; every reference of a bound file has its
    /// targets, none left to a name.
    /// </summary>
    [Fact]
    public void WhatATestFrameworkFindsByAName_IsBoundByTheCompilersTypes()
    {
        var extracts = AffectedTree.BoundExtracts(
            ("tests/App.Tests/Rows.cs", """
                namespace Shop.Fixtures
                {
                    public sealed class Rows : IEnumerable<object[]>
                    {
                        public IEnumerator<object[]> GetEnumerator() { yield return [1]; }

                        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                    }
                }

                namespace Other
                {
                    public sealed class Rows : IEnumerable<object[]>
                    {
                        public IEnumerator<object[]> GetEnumerator() { yield return [2]; }

                        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                    }
                }
                """),
            ("tests/App.Tests/RowsTests.cs", """
                using Data = Shop.Fixtures;

                public static class Shared { public static IEnumerable<object[]> Cases => [[1]]; }

                public class RowsTests
                {
                    public static IEnumerable<object[]> Cases => [[2]];

                    [Theory]
                    [ClassData(typeof(Data.Rows))]
                    public void Enumerated(int value) { }

                    [Theory]
                    [MemberData("Cases", MemberType = typeof(Shared))]
                    public void Given(int value) { }
                }
                """),
            ("tests/App.Tests/Names.cs", "public static class Names { public const string Db = \"Db\"; }\n"),
            ("tests/App.Tests/Db.cs", "public sealed class Database { }\n\n[CollectionDefinition(Names.Db)]\npublic class DbCollection : ICollectionFixture<Database> { }\n"),
            ("tests/App.Tests/DbTests.cs", "[Collection(\"Db\")]\npublic class DbTests { [Fact] public void Reads() { } }\n"));
        var enumerated = Targets(extracts["tests/App.Tests/RowsTests.cs"], "csharp:/Tree/RowsTests.Enumerated(int)", "GetEnumerator");

        Assert.Contains("csharp:/Tree/Shop.Fixtures.Rows.GetEnumerator()", enumerated);
        Assert.All(enumerated, target => Assert.StartsWith("csharp:/Tree/Shop.Fixtures.Rows.", target, StringComparison.Ordinal));
        Assert.Equal(["csharp:/Tree/Shared.Cases"], Targets(extracts["tests/App.Tests/RowsTests.cs"], "csharp:/Tree/RowsTests.Given(int)", "Cases"));
        Assert.Equal(
            extracts["tests/App.Tests/Db.cs"].Nodes.Where(node => node.SubKind == CodeSubKinds.Fixture).Select(node => node.Id.Whole()),
            Assert.Single(extracts["tests/App.Tests/DbTests.cs"].References, reference => reference.Kind == CodeEdgeKinds.Uses && reference.From.Whole() == "csharp:/Tree/DbTests").Targets!);
        Assert.Contains(extracts["tests/App.Tests/Db.cs"].Nodes, node => node.SubKind == CodeSubKinds.Fixture);
        Assert.All(extracts.Values.SelectMany(extract => extract.References), reference => Assert.NotNull(reference.Targets));
    }

    /// <summary>
    /// xUnit v3's MemberData is bound as xUnit v3 finds it as it runs: the name and the arguments its own constructor is
    /// given, no other; a public property, else a public field, else a method whose parameters take the arguments - each of
    /// a type an argument's is assignable to, a nullable of it, never a number widened, and a default for each after them;
    /// of more than one, the one of as many parameters - each found where it is declared nearest, the types a type is built on
    /// walked before its interfaces; on the type MemberType says, else on each class that runs the test, so one built on the
    /// class that declares it finds its own.
    /// </summary>
    [Fact]
    public void XunitThreesMemberData_IsBoundAsXunitThreeFindsIt()
    {
        var extracts = AffectedTree.BoundExtracts(("tests/App.Tests/ShelfTests.cs", """
            public interface IShared { static IEnumerable<object[]> Faced => [[1]]; }

            public static class Stock { public static IEnumerable<object[]> Rows => [[3]]; }

            public abstract class Shelves
            {
                public static IEnumerable<object[]> Inherited => [[1]];

                public static IEnumerable<object[]> Either => [[1]];

                public static IEnumerable<object[]> Kept() => [[1]];
            }

            public abstract class ShelfTests : Shelves, IShared
            {
                public static IEnumerable<object[]> Rows => [[1]];

                public static IEnumerable<object[]> Sized(int count) => [[count]];

                public static IEnumerable<object[]> Sized(string name) => [[1]];

                public static IEnumerable<object[]> Wide(int count, bool wide = false) => [[count]];

                public static IEnumerable<object[]> Named(string row) => [[1]];

                public static IEnumerable<object[]> Long(long count) => [[count]];

                public static IEnumerable<object[]> Maybe(int? count) => [[count ?? 0]];

                public static IEnumerable<object[]> Spread(int count) => [[count]];

                public static IEnumerable<object[]> Spread(int count, int more = 0) => [[count + more]];

                public static new IEnumerable<object[]> Either() => [[2]];

                private static new IEnumerable<object[]> Kept => [[2]];

                [Theory, MemberData(nameof(Rows))] public void Own(int value) { }

                [Theory, MemberData(nameof(Inherited))] public void Based(int value) { }

                [Theory, MemberData(nameof(Sized), 3)] public void Overloaded(int value) { }

                [Theory, MemberData(nameof(Wide), 3)] public void Defaulted(int value) { }

                [Theory, MemberData("Either")] public void PropertyFirst(int value) { }

                [Theory, MemberData("Kept")] public void PublicOnly(int value) { }

                [Theory, MemberData(nameof(IShared.Faced))] public void Faced(int value) { }

                [Theory, MemberData(nameof(Named), "Rows")] public void Given(int value) { }

                [Theory, MemberData(nameof(Long), 3)] public void Widened(int value) { }

                [Theory, MemberData(nameof(Maybe), 3)] public void Nullable(int value) { }

                [Theory, MemberData(nameof(Spread), 3)] public void Narrowed(int value) { }

                [Theory, MemberData(nameof(Stock.Rows), MemberType = typeof(Stock))] public void Typed(int value) { }
            }

            public sealed class SmallShelfTests : ShelfTests { public static new IEnumerable<object[]> Rows => [[2]]; }

            public sealed class LargeShelfTests : ShelfTests { }
            """));
        var tests = extracts["tests/App.Tests/ShelfTests.cs"];

        Assert.Equal(["csharp:/Tree/ShelfTests.Rows", "csharp:/Tree/SmallShelfTests.Rows"], Found(tests, "csharp:/Tree/ShelfTests.Own(int)", "Rows"));
        Assert.Equal(["csharp:/Tree/Shelves.Inherited"], Found(tests, "csharp:/Tree/ShelfTests.Based(int)", "Inherited"));
        Assert.Equal(["csharp:/Tree/ShelfTests.Sized(int)"], Found(tests, "csharp:/Tree/ShelfTests.Overloaded(int)", "Sized"));
        Assert.Equal(["csharp:/Tree/ShelfTests.Wide(int,bool)"], Found(tests, "csharp:/Tree/ShelfTests.Defaulted(int)", "Wide"));
        Assert.Equal(["csharp:/Tree/Shelves.Either"], Found(tests, "csharp:/Tree/ShelfTests.PropertyFirst(int)", "Either"));
        Assert.Equal(["csharp:/Tree/Shelves.Kept()"], Found(tests, "csharp:/Tree/ShelfTests.PublicOnly(int)", "Kept"));
        Assert.Equal(["csharp:/Tree/IShared.Faced"], Found(tests, "csharp:/Tree/ShelfTests.Faced(int)", "Faced"));
        Assert.Equal(["csharp:/Tree/ShelfTests.Named(string)"], Found(tests, "csharp:/Tree/ShelfTests.Given(int)", "Named"));
        Assert.DoesNotContain(tests.References, reference => reference.From.Whole() == "csharp:/Tree/ShelfTests.Given(int)" && reference.Name == "Rows");
        Assert.Equal([], Found(tests, "csharp:/Tree/ShelfTests.Widened(int)", "Long"));
        Assert.Equal(["csharp:/Tree/ShelfTests.Maybe(int?)"], Found(tests, "csharp:/Tree/ShelfTests.Nullable(int)", "Maybe"));
        Assert.Equal(["csharp:/Tree/ShelfTests.Spread(int)"], Found(tests, "csharp:/Tree/ShelfTests.Narrowed(int)", "Spread"));
        Assert.Equal(["csharp:/Tree/Stock.Rows"], Found(tests, "csharp:/Tree/ShelfTests.Typed(int)", "Rows"));
    }

    /// <summary>
    /// xUnit v2's MemberData is bound as xUnit v2 finds it: where MemberType says no type, on the type that declares the test
    /// alone - never one built on it - and a method whose parameters are as many as the arguments, a method of the name with a
    /// default at the nearest type giving up rather than looking further.
    /// </summary>
    [Fact]
    public async Task XunitTwosMemberData_IsFoundOnTheTypeThatDeclaresTheTest()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library("xunit.core", XunitTwo);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["xunit.core"] }, "ShelfTests.cs", """
            using System.Collections.Generic;
            using Xunit;

            public abstract class Shelves
            {
                public static IEnumerable<object[]> Wide(int count) => new[] { new object[] { count } };
            }

            public abstract class ShelfTests : Shelves
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                public static IEnumerable<object[]> Wide(int count, bool wide = false) => new[] { new object[] { count } };

                [Theory, MemberData(nameof(Rows))] public void Own(int value) { }

                [Theory, MemberData(nameof(Wide), 3)] public void Defaulted(int value) { }
            }

            public sealed class SmallShelfTests : ShelfTests { public static new IEnumerable<object[]> Rows => new[] { new object[] { 2 } }; }
            """);

        Assert.Equal(["csharp:/P/ShelfTests.Rows"], Found(bound, "csharp:/P/ShelfTests.Own(int)", "Rows"));
        Assert.Equal([], Found(bound, "csharp:/P/ShelfTests.Defaulted(int)", "Wide"));
    }

    /// <summary>
    /// xUnit v3 runs a test on each class built on the one that declares it, of whatever project, and finds its data source's
    /// member on the class that runs it: a class of a second project built on a test class of the first says, as an edge of
    /// its own file, that the test uses the member it finds there and on each class below it that finds another - while the
    /// first project's own reference finds its own alone.
    /// </summary>
    [Fact]
    public async Task XunitThreesMemberData_OnASubclassOfAnotherProject_IsWhatTheTestUsesThere()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var bound = await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(
            temp,
            ("Lib/Lib.csproj", new MsbuildProject { Packages = ["xunit.v3"] }.Text),
            ("Lib/ShelfTests.cs", """
                namespace Lib;

                public abstract class Shelves { [Xunit.Theory, Xunit.MemberData("Rows")] public void Based(int value) { } }

                public abstract class ShelfTests : Shelves
                {
                    public static IEnumerable<object[]> Rows => [[1]];

                    [Xunit.Theory, Xunit.MemberData(nameof(Rows))] public void Own(int value) { }
                }
                """),
            ("App/App.csproj", new MsbuildProject { Packages = ["xunit.v3"], References = ["../Lib/Lib.csproj"] }.Text),
            ("App/SmallShelfTests.cs", """
                namespace App;

                public class SmallShelfTests : Lib.ShelfTests { public static new IEnumerable<object[]> Rows => [[2]]; }

                public class TinyShelfTests : SmallShelfTests { }

                public class OtherShelfTests : SmallShelfTests { public static new IEnumerable<object[]> Rows => [[3]]; }
                """)));

        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.Rows"], Found(bound["Lib/ShelfTests.cs"].Extract, "csharp:/Lib/Lib.ShelfTests.Own(int)", "Rows"));
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.Rows"], Found(bound["Lib/ShelfTests.cs"].Extract, "csharp:/Lib/Lib.Shelves.Based(int)", "Rows"));

        // No class of the first project runs the test, so what it finds there is one it only may use.
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.Rows"], Perhaps(bound["Lib/ShelfTests.cs"].Extract, "csharp:/Lib/Lib.Shelves.Based(int)", "Rows"));
        Assert.Equal(
            [
                new ExtractEdge("csharp:/Lib/Lib.ShelfTests.Own(int)", "csharp:/App/App.OtherShelfTests.Rows", CodeEdgeKinds.Uses, 3),
                new ExtractEdge("csharp:/Lib/Lib.ShelfTests.Own(int)", "csharp:/App/App.SmallShelfTests.Rows", CodeEdgeKinds.Uses, 3),
                new ExtractEdge("csharp:/Lib/Lib.Shelves.Based(int)", "csharp:/App/App.OtherShelfTests.Rows", CodeEdgeKinds.Uses, 3),
                new ExtractEdge("csharp:/Lib/Lib.Shelves.Based(int)", "csharp:/App/App.SmallShelfTests.Rows", CodeEdgeKinds.Uses, 3),
            ],
            (bound["App/SmallShelfTests.cs"].Extract.Edges ?? []).Where(edge => edge.Kind == CodeEdgeKinds.Uses).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
    }

    /// <summary>
    /// Which arguments of a test's attributes name a member has one reader: of a data attribute built on xUnit v3's by a
    /// constructor of its own, each argument and each named one that may be a name - an array's items each - but never what the
    /// framework's own property says to a reader, is a text that only may be one, so its test only may use the member, and a
    /// class of another project that runs the test says none; and the SkipUnless of the test's own Fact, found as xUnit v3 finds
    /// it on each class that runs the test, of its own project and of another, is a link.
    /// </summary>
    [Fact]
    public async Task WhatATestsAttributesName_IsReadAlike_ForItsOwnProjectAndForAClassOfAnotherThatRunsIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var bound = await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(
            temp,
            ("Lib/Lib.csproj", new MsbuildProject { Packages = ["xunit.v3"] }.Text),
            ("Lib/ShelfTests.cs", """
                namespace Lib;

                public sealed class MyDataAttribute(params string[] names) : Xunit.v3.MemberDataAttributeBase(names[0], [])
                {
                    public string Extra { get; set; }
                }

                public abstract class ShelfTests
                {
                    public static IEnumerable<object[]> A => [[1]];

                    public static IEnumerable<object[]> B => [[1]];

                    public static IEnumerable<object[]> C => [[1]];

                    public static IEnumerable<object[]> D => [[1]];

                    public static IEnumerable<object[]> Rows => [[1]];

                    public static bool On => true;

                    [Xunit.Theory, MyData("A", Extra = "B", Label = "Rows")] public void Named(int value) { }

                    [Xunit.Theory, MyData(new[] { "C", "D" })] public void Listed(int value) { }

                    [Xunit.Fact(Skip = "Rows", SkipUnless = "On")] public void Skipped() { }
                }

                public sealed class LocalShelfTests : ShelfTests { public static new bool On => false; }
                """),
            ("App/App.csproj", new MsbuildProject { Packages = ["xunit.v3"], References = ["../Lib/Lib.csproj"] }.Text),
            ("App/SmallShelfTests.cs", """
                namespace App;

                public class SmallShelfTests : Lib.ShelfTests
                {
                    public static new IEnumerable<object[]> A => [[2]];

                    public static new IEnumerable<object[]> B => [[2]];

                    public static new IEnumerable<object[]> C => [[2]];

                    public static new IEnumerable<object[]> D => [[2]];

                    public static new IEnumerable<object[]> Rows => [[2]];

                    public static new bool On => false;
                }
                """)));
        var own = bound["Lib/ShelfTests.cs"].Extract;

        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.A"], Targets(own, "csharp:/Lib/Lib.ShelfTests.Named(int)", "A"));
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.B"], Targets(own, "csharp:/Lib/Lib.ShelfTests.Named(int)", "B"));
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.C"], Targets(own, "csharp:/Lib/Lib.ShelfTests.Listed(int)", "C"));
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.D"], Targets(own, "csharp:/Lib/Lib.ShelfTests.Listed(int)", "D"));
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.On", "csharp:/Lib/Lib.LocalShelfTests.On"], Targets(own, "csharp:/Lib/Lib.ShelfTests.Skipped()", "On"));

        Assert.All(
            new[] { ("Named", "A"), ("Named", "B"), ("Listed", "C"), ("Listed", "D") },
            one => Assert.Equal([$"csharp:/Lib/Lib.ShelfTests.{one.Item2}"], Perhaps(own, $"csharp:/Lib/Lib.ShelfTests.{one.Item1}(int)", one.Item2)));

        // The abstract class runs no test itself, and each class of its project built on it finds its own.
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.On"], Perhaps(own, "csharp:/Lib/Lib.ShelfTests.Skipped()", "On"));

        // What the framework's own Label and Skip say is a text: no test uses a member of that name.
        Assert.DoesNotContain(own.References, reference => reference.Name == "Rows");
        Assert.Equal(
            [
                new ExtractEdge("csharp:/Lib/Lib.ShelfTests.Skipped()", "csharp:/App/App.SmallShelfTests.On", CodeEdgeKinds.Uses, 3),
            ],
            (bound["App/SmallShelfTests.cs"].Extract.Edges ?? []).Where(edge => edge.Kind == CodeEdgeKinds.Uses).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
    }

    /// <summary>
    /// A data attribute of the repository's own, built on xUnit v3's by a constructor of its own, has each text it is given
    /// that may be a name looked for by xUnit v3's rule - on each class that runs the test - and its test only may use what is
    /// found: nothing says the text is a name.
    /// </summary>
    [Fact]
    public void ADataAttributeOfTheRepositoryBuiltOnXunitThrees_IsBoundByXunitThreesRule()
    {
        var extracts = AffectedTree.BoundExtracts(("tests/App.Tests/ShelfTests.cs", """
            public sealed class ShelvedAttribute(string name) : Xunit.v3.MemberDataAttributeBase(name, []) { }

            public abstract class ShelfTests
            {
                public static IEnumerable<object[]> Rows => [[1]];

                [Theory, Shelved("Rows")] public void Own(int value) { }
            }

            public sealed class SmallShelfTests : ShelfTests { public static new IEnumerable<object[]> Rows => [[2]]; }

            public sealed class LargeShelfTests : ShelfTests { }
            """));

        Assert.Equal(["csharp:/Tree/ShelfTests.Rows", "csharp:/Tree/SmallShelfTests.Rows"], Targets(extracts["tests/App.Tests/ShelfTests.cs"], "csharp:/Tree/ShelfTests.Own(int)", "Rows"));
        Assert.Equal(["csharp:/Tree/ShelfTests.Rows", "csharp:/Tree/SmallShelfTests.Rows"], Perhaps(extracts["tests/App.Tests/ShelfTests.cs"], "csharp:/Tree/ShelfTests.Own(int)", "Rows"));
    }

    /// <summary>
    /// A text a data attribute of the repository's own is given - an array's too - only may be a name, so a class of a second
    /// project built on the test's class says no edge by it, as it does by the name xUnit v3's own attribute is given.
    /// </summary>
    [Fact]
    public async Task ADataAttributeOfTheRepositoryBuiltOnXunitThrees_OnASubclassOfAnotherProject_SaysNoUseThere()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var bound = await CSharpTrees.BindAsync(build, temp, CSharpTrees.Write(
            temp,
            ("Lib/Lib.csproj", new MsbuildProject { Packages = ["xunit.v3"] }.Text),
            ("Lib/ShelfTests.cs", """
                namespace Lib;

                public sealed class ShelvedAttribute(string[] names) : Xunit.v3.MemberDataAttributeBase(names[0], []) { }

                public abstract class ShelfTests
                {
                    public static IEnumerable<object[]> Rows => [[1]];

                    [Xunit.Theory, Shelved(new[] { "Rows" })] public void Own(int value) { }
                }
                """),
            ("App/App.csproj", new MsbuildProject { Packages = ["xunit.v3"], References = ["../Lib/Lib.csproj"] }.Text),
            ("App/SmallShelfTests.cs", """
                namespace App;

                public class SmallShelfTests : Lib.ShelfTests { public static new IEnumerable<object[]> Rows => [[2]]; }
                """)));

        Assert.DoesNotContain(bound["App/SmallShelfTests.cs"].Extract.Edges ?? [], edge => edge.Kind == CodeEdgeKinds.Uses);
        Assert.Equal(["csharp:/Lib/Lib.ShelfTests.Rows"], Perhaps(bound["Lib/ShelfTests.cs"].Extract, "csharp:/Lib/Lib.ShelfTests.Own(int)", "Rows"));
    }

    /// <summary>
    /// A member that hides one of its name on a type its class is built on is found as reflection finds it for xUnit: the
    /// hiding one alone, where it is declared nearer the class that runs the test; an instance one hiding a static one is
    /// found, and the framework takes it for no data - never the static one it hides. And on the interfaces, which xUnit v3
    /// asks one by one after the types in reflection's own order, what each would give is one the test only may use: the
    /// method of each that takes the arguments, where more than one of them does.
    /// </summary>
    [Fact]
    public void XunitThreesMemberData_AHiddenMember_IsFoundAsReflectionFindsIt_AndEachInterfacesAlike()
    {
        var extracts = AffectedTree.BoundExtracts(("tests/App.Tests/BinTests.cs", """
            public interface ILeft { static IEnumerable<object[]> Sided(int count, int more = 0) => [[count]]; }

            public interface IRight { static IEnumerable<object[]> Sided(int count, int more = 0) => [[count]]; }

            public abstract class Bins
            {
                public static IEnumerable<object[]> Rows => [[1]];

                public static IEnumerable<object[]> Masked => [[1]];
            }

            public abstract class Hiding : Bins { public new IEnumerable<object[]> Masked => [[2]]; }

            public class BinTests : Hiding, ILeft, IRight
            {
                public static new IEnumerable<object[]> Rows => [[3]];

                [Theory, MemberData(nameof(Rows))] public void Own(int value) { }

                [Theory, MemberData(nameof(Masked))] public void Hidden(int value) { }

                [Theory, MemberData("Sided", 3)] public void Paired(int value) { }
            }
            """));
        var tests = extracts["tests/App.Tests/BinTests.cs"];

        Assert.Equal(["csharp:/Tree/BinTests.Rows"], Found(tests, "csharp:/Tree/BinTests.Own(int)", "Rows"));
        Assert.Equal([], Found(tests, "csharp:/Tree/BinTests.Hidden(int)", "Masked"));
        Assert.Equal(["csharp:/Tree/ILeft.Sided(int,int)", "csharp:/Tree/IRight.Sided(int,int)"], Found(tests, "csharp:/Tree/BinTests.Paired(int)", "Sided").Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:/Tree/ILeft.Sided(int,int)", "csharp:/Tree/IRight.Sided(int,int)"], Perhaps(tests, "csharp:/Tree/BinTests.Paired(int)", "Sided").Order(StringComparer.Ordinal));
        Assert.Empty(Perhaps(tests, "csharp:/Tree/BinTests.Own(int)", "Rows"));
    }

    /// <summary>
    /// MSTest's DynamicData, of the line whose kinds of source are a property and a method alone, is bound as it finds it: the
    /// property, else the method its kind says, declared by the type that declares the test alone - none a type it is built
    /// on declares - and no method where more than one is named so.
    /// </summary>
    [Fact]
    public void MSTestsDynamicData_IsFoundOnTheDeclaringTypeAlone_TheKindItSays()
    {
        var extracts = AffectedTree.BoundExtracts(("tests/App.Tests/RackTests.cs", """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class Racks { public static IEnumerable<object[]> Based => [[1]]; }

            [TestClass]
            public class RackTests : Racks
            {
                public static IEnumerable<object[]> Rows => [[1]];

                public static IEnumerable<object[]> Made() => [[1]];

                public static IEnumerable<object[]> Twice() => [[1]];

                public static IEnumerable<object[]> Twice(int count) => [[count]];

                [DataTestMethod, DynamicData(nameof(Rows))] public void Own(int value) { }

                [DataTestMethod, DynamicData(nameof(Based))] public void FromBase(int value) { }

                [DataTestMethod, DynamicData(nameof(Made), DynamicDataSourceType.Method)] public void ByMethod(int value) { }

                [DataTestMethod, DynamicData(nameof(Twice), DynamicDataSourceType.Method)] public void Overloaded(int value) { }
            }
            """));
        var tests = extracts["tests/App.Tests/RackTests.cs"];

        Assert.Equal(["csharp:/Tree/RackTests.Rows"], Found(tests, "csharp:/Tree/RackTests.Own(int)", "Rows"));
        Assert.Equal([], Found(tests, "csharp:/Tree/RackTests.FromBase(int)", "Based"));
        Assert.Equal(["csharp:/Tree/RackTests.Made()"], Found(tests, "csharp:/Tree/RackTests.ByMethod(int)", "Made"));
        Assert.Equal([], Found(tests, "csharp:/Tree/RackTests.Overloaded(int)", "Twice"));
    }

    /// <summary>
    /// MSTest's DynamicData of the line that detects a source's kind is no rule read: a member of its name on the type that
    /// declares the test and each type that one is built on.
    /// </summary>
    [Fact]
    public async Task MSTestsDynamicData_OfTheLineThatDetectsTheKind_IsEachMemberOfItsName()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library("MSTest.TestFramework", MSTestDetecting);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["MSTest.TestFramework"] }, "RackTests.cs", """
            using System.Collections.Generic;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class Racks { public static IEnumerable<object[]> Based => new[] { new object[] { 1 } }; }

            [TestClass]
            public class RackTests : Racks
            {
                [DataTestMethod, DynamicData(nameof(Based))] public void FromBase(int value) { }
            }
            """);

        Assert.Equal(["csharp:/P/Racks.Based"], Found(bound, "csharp:/P/RackTests.FromBase(int)", "Based"));
    }

    /// <summary>
    /// MSTest keeps its test framework's assembly version 14.0.0.0 over every release, so its informational version alone
    /// tells its release: of one that bears none, whatever its assembly version says, DynamicData is found by its name on the
    /// type that declares the test and each type that one is built on, as of a release no rule is read of; of one whose
    /// informational version says 3.1.1, by the rule read of that release - on the declaring type alone.
    /// </summary>
    [Theory]
    [InlineData(null, "3.1.1.0", false)]
    [InlineData("3.1.1+0123456789", "14.0.0.0", true)]
    public async Task MSTestsRelease_IsToldByItsInformationalVersionAlone(string? informational, string version, bool read)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library(LibraryStandIns.TestFramework, LibraryStandIns.TestFrameworkSource, informational, version);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = [LibraryStandIns.TestFramework] }, "RackTests.cs", """
            using System.Collections.Generic;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class Racks { public static IEnumerable<object[]> Based => new[] { new object[] { 1 } }; }

            [TestClass]
            public class RackTests : Racks
            {
                [DataTestMethod, DynamicData(nameof(Based))] public void FromBase(int value) { }
            }
            """);
        string[] based = read ? [] : ["csharp:/P/Racks.Based"];

        Assert.Equal(based, Found(bound, "csharp:/P/RackTests.FromBase(int)", "Based"));
    }

    /// <summary>
    /// A collection xUnit v3 is told of by a type - typeof, a type argument - is bound to the fixtures that type's definitions
    /// make, one that says no name among them, and to the type itself where it defines none: the framework makes a collection
    /// of it as it is. A type no other assembly is given defines none.
    /// </summary>
    [Fact]
    public void ACollectionSaidByAType_IsBoundToWhatItsTypeDefines_AndATypeNotGivenOutDefinesNone()
    {
        var extracts = AffectedTree.BoundExtracts(
            ("tests/App.Tests/Shops.cs", """
                public sealed class Database { }

                [CollectionDefinition]
                public class Shop : ICollectionFixture<Database> { }

                public class Plain : ICollectionFixture<Database> { }

                [CollectionDefinition("Hidden")]
                internal class Hidden : ICollectionFixture<Database> { }
                """),
            ("tests/App.Tests/ShopTests.cs", """
                [Collection(typeof(Shop))] public class ShopTests { [Fact] public void One() { } }

                [Collection<Shop>] public class OtherShopTests { [Fact] public void Two() { } }

                [Collection(typeof(Plain))] public class PlainTests { [Fact] public void Three() { } }

                [Collection("Hidden")] public class HiddenTests { [Fact] public void Four() { } }
                """));
        var tests = extracts["tests/App.Tests/ShopTests.cs"];

        Assert.Equal(["csharp:/Tree/Shop.typeof(Shop)"], extracts["tests/App.Tests/Shops.cs"].Nodes.Where(node => node.SubKind == CodeSubKinds.Fixture).Select(node => node.Id.Whole()));
        Assert.Equal(["csharp:/Tree/Shop.typeof(Shop)"], Collected(tests, "csharp:/Tree/ShopTests"));
        Assert.Equal(["csharp:/Tree/Shop.typeof(Shop)"], Collected(tests, "csharp:/Tree/OtherShopTests"));
        Assert.Equal(["csharp:/Tree/Plain"], Collected(tests, "csharp:/Tree/PlainTests"));
        Assert.Equal([], Collected(tests, "csharp:/Tree/HiddenTests"));

        static IReadOnlyList<string> Collected(FileExtract extract, string from)
            => Assert.Single(extract.References, reference => reference.From.Whole() == from && reference.Qualifier?.Kind == CodeQualifierKinds.Fixture).Targets!;
    }

    /// <summary>
    /// A test class with no collection attribute of its own is in its bases' collection, as reflection gives xUnit a class's
    /// attributes with those its bases bear whose AttributeUsage says Inherited: the nearest's, by a name or a type, through
    /// a base that says none; one of its own, or a nearer base's, of the same attribute class, which allows no multiple, hides
    /// a farther base's, while one of another class - a type argument's - does not.
    /// </summary>
    [Fact]
    public void ACollectionOfABase_IsADerivedClasss_AsReflectionInheritsIt()
    {
        var extracts = AffectedTree.BoundExtracts(
            ("tests/App.Tests/Shops.cs", """
                public sealed class Database { }

                [CollectionDefinition("Shop")]
                public class Shop : ICollectionFixture<Database> { }

                [CollectionDefinition("Till")]
                public class Till : ICollectionFixture<Database> { }

                [CollectionDefinition]
                public class Stock : ICollectionFixture<Database> { }
                """),
            ("tests/App.Tests/ShopTests.cs", """
                [Collection("Shop")] public abstract class ShopBase { }

                public abstract class MiddleBase : ShopBase { }

                [Collection<Stock>] public abstract class StockBase { }

                public class ShopTests : MiddleBase { [Fact] public void One() { } }

                [Collection("Till")] public class TillTests : MiddleBase { [Fact] public void Two() { } }

                [Collection<Stock>] public class StockedShopTests : MiddleBase { [Fact] public void Three() { } }

                public class StockTests : StockBase { [Fact] public void Four() { } }

                [Collection("Till")] public abstract class TillBase : ShopBase { }

                public class TillBaseTests : TillBase { [Fact] public void Five() { } }
                """));
        var tests = extracts["tests/App.Tests/ShopTests.cs"];

        Assert.Equal(["csharp:/Tree/Shop.\"Shop\""], Collected(tests, "csharp:/Tree/ShopTests"));
        Assert.Equal(["csharp:/Tree/Till.\"Till\""], Collected(tests, "csharp:/Tree/TillTests"));
        Assert.Equal(["csharp:/Tree/Stock.typeof(Stock)", "csharp:/Tree/Shop.\"Shop\""], Collected(tests, "csharp:/Tree/StockedShopTests"));
        Assert.Equal(["csharp:/Tree/Stock.typeof(Stock)"], Collected(tests, "csharp:/Tree/StockTests"));
        Assert.Equal(["csharp:/Tree/Till.\"Till\""], Collected(tests, "csharp:/Tree/TillBaseTests"));

        // Of a class in two collections nothing read says which its framework takes: it only may be in either.
        Assert.Equal([true, true], tests.References.Where(reference => reference.From.Whole() == "csharp:/Tree/StockedShopTests" && reference.Qualifier?.Kind == CodeQualifierKinds.Fixture).Select(reference => reference.Perhaps is not null));
        Assert.All(tests.References.Where(reference => reference.From.Whole() == "csharp:/Tree/ShopTests"), reference => Assert.Null(reference.Perhaps));
        Assert.Equal(["csharp:/Tree/Shop.\"Shop\""], Collected(tests, "csharp:/Tree/MiddleBase"));

        static IReadOnlyList<string> Collected(FileExtract extract, string from)
            => [.. extract.References.Where(reference => reference.From.Whole() == from && reference.Qualifier?.Kind == CodeQualifierKinds.Fixture).SelectMany(reference => reference.Targets!)];
    }

    /// <summary>
    /// The usage that says whether a class inherits a collection attribute is read from the framework's assembly, never
    /// assumed: a class built on one that bears an attribute whose usage says it is not inherited is in no collection by it.
    /// </summary>
    [Fact]
    public async Task ACollectionAttributeNotInherited_IsNoDerivedClasss()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library("xunit.core", XunitCollectionNotInherited);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["xunit.core"] }, "ShopTests.cs", """
            using Xunit;

            public sealed class Database { }

            [CollectionDefinition("Shop")]
            public class Shop : ICollectionFixture<Database> { }

            [Collection("Shop")] public abstract class ShopBase { }

            public class ShopTests : ShopBase { [Fact] public void One() { } }
            """);

        Assert.Equal(["csharp:/P/Shop.\"Shop\""], bound.References.Where(reference => reference.From.Whole() == "csharp:/P/ShopBase" && reference.Qualifier?.Kind == CodeQualifierKinds.Fixture).SelectMany(reference => reference.Targets!));
        Assert.DoesNotContain(bound.References, reference => reference.From.Whole() == "csharp:/P/ShopTests" && reference.Qualifier?.Kind == CodeQualifierKinds.Fixture);
    }

    /// <summary>
    /// A reference the compiler cannot bind is bound to nothing and is a doubt at its line, with the compiler's diagnostic, its
    /// id and its words - never bound by its name to a member of that name the call cannot reach.
    /// </summary>
    [Fact]
    public async Task AReferenceInError_IsADoubt_WithTheCompilersOwnDiagnostic()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Bad.cs", "public static class Bad\n{\n    public static void Go() => Missing();\n}\n\npublic static class Elsewhere { public static void Missing() { } }\n");

        Assert.Equal([], Targets(bound, "csharp:/P/Bad.Go()", "Missing"));
        Assert.Equal([new ExtractDynamic(3, "the compiler cannot bind 'Missing': CS0103: The name 'Missing' does not exist in the current context", CodeGraphResolverMarks.InError) { Node = "csharp:/P/Bad.Go()" }], bound.Dynamic);
        Assert.DoesNotContain(CodeGraphLinker.Link([new CodeGraphFile("Bad.cs", CSharpExtractor.Name, bound)], TreeRoots.Any).Edges, edge => edge.Kind != CodeEdgeKinds.Contains && edge.To == "csharp:/P/Elsewhere.Missing()");
    }

    /// <summary>
    /// A call the compiler binds to no method, its error lying at an argument of the wrong type, not at the name the call is
    /// made by, is bound to nothing and a doubt all the same, with the reason the compiler gives - never a reference that
    /// surely reaches nothing.
    /// </summary>
    [Fact]
    public async Task ACallTheCompilerBindsToNoMethod_ItsErrorAtAnArgument_IsADoubt_WithTheCompilersReason()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Bad.cs", "public static class Bad\n{\n    public static void Go() => Make(1, \"x\");\n\n    public static void Make(int one, int other) { }\n}\n");

        Assert.Equal([], Targets(bound, "csharp:/P/Bad.Go()", "Make"));
        Assert.Equal([new ExtractDynamic(3, "the compiler cannot bind 'Make': OverloadResolutionFailure", CodeGraphResolverMarks.InError) { Node = "csharp:/P/Bad.Go()" }], bound.Dynamic);
    }

    /// <summary>
    /// A name read off a qualifier the compiler cannot bind - a member access, <c>Gone.Thing.Make()</c>, a qualified name,
    /// <c>Gone.Thing</c>, or an alias's, <c>Nope::Thing</c>, no <c>Gone</c> or <c>Nope</c> anywhere - is bound to nothing and a
    /// doubt with the qualifier's error, which lies before the name, never a reference bound to nothing in silence: once for
    /// the line of its declaration.
    /// </summary>
    [Theory]
    [InlineData("    public static void Go() => Gone.Thing.Make();\n", "Make", "CS0103: The name 'Gone' does not exist in the current context")]
    [InlineData("    public static void Go() { Gone.Thing thing = null; }\n", "Thing", "CS0246: The type or namespace name 'Gone' could not be found")]
    [InlineData("    public static void Go() { Nope::Thing thing = null; }\n", "Thing", "CS0432: Alias 'Nope' not found")]
    public async Task ANameReadOffAQualifierTheCompilerCannotBind_IsADoubt_WithTheQualifiersError(string member, string name, string error)
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Bad.cs", $"public static class Bad\n{{\n{member}}}\n");

        Assert.Empty(Assert.Single(bound.References, reference => reference.Name == name).Targets!);
        var doubt = Assert.Single(bound.Dynamic);
        Assert.Equal((3, CodeGraphResolverMarks.InError, "csharp:/P/Bad.Go()"), (doubt.Line, doubt.Kind, doubt.Node));
        Assert.StartsWith("the compiler cannot bind '", doubt.Why, StringComparison.Ordinal);
        Assert.Contains($"': {error}", doubt.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each reference the compiler cannot bind is a doubt in the declaration it is part of, never of its line alone: two members
    /// on one line, each with its error, are two doubts, each in its own member.
    /// </summary>
    [Fact]
    public async Task EachReferenceInError_IsADoubtOfItsOwnDeclaration_NotOfItsLine()
    {
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Bad.cs", "public static class Bad\n{\n    public static void One() => Missing(); public static void Two() => Gone();\n}\n");

        Assert.Equal(
            [(3, "csharp:/P/Bad.One()", true), (3, "csharp:/P/Bad.Two()", false)],
            bound.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.InError).Select(mark => (mark.Line, mark.Node?.Whole(), mark.Why.Contains("'Missing'", StringComparison.Ordinal))));
    }

    /// <summary>
    /// Each mark of a call that binds as the code runs stands in the declaration it is part of, never of its line alone,
    /// whichever reading marks it: on one line, a delegate the syntax reading marks invoked in one member and a call on a
    /// dynamic value only the compiler tells in another are two marks, each in its own member.
    /// </summary>
    [Fact]
    public void EachDynamicCallMark_IsOfItsOwnDeclaration_NotOfItsLine()
    {
        var bound = AffectedTree.BoundExtracts(
            ("src/Calls.cs", "public static class Calls\n{\n    public static void One(Action act) => act(); public static void Two() => Holder.Value.Go();\n}\n"),
            ("src/Holder.cs", "public static class Holder\n{\n    public static dynamic Value => new object();\n}\n"))["src/Calls.cs"];

        Assert.Equal(
            [(3, "a delegate invoked through 'act'", "csharp:/Tree/Calls.One(Action)"), (3, "a call on a value that is dynamic, which the compiler binds while the code runs", "csharp:/Tree/Calls.Two()")],
            bound.Dynamic.Where(mark => mark.Kind == CSharpExtractor.DynamicCall).Select(mark => (mark.Line, mark.Why, mark.Node?.Whole())));
    }

    /// <summary>
    /// A tree with no project file is bound by no build: each of its files unbound at its first line with why, every reference
    /// of it bound to nothing - none linked by its name to the declaration of that name another file holds - and the build
    /// tool asked nothing.
    /// </summary>
    [Fact]
    public async Task AFileNoBuildCompiles_IsUnbound_EveryReferenceToNothing_WithWhy()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("Loose.cs", "public static class Loose { public static void Go() => Other.Run(); }\n"),
            ("Other.cs", "public static class Other { public static void Run() { } }\n"));

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Empty(build.Started);
        Assert.Equal(["Loose.cs", "Other.cs"], bound.Keys.Order(StringComparer.Ordinal));
        Assert.All(bound.Values, file =>
        {
            Assert.Equal(new ExtractDynamic(1, "no project's build compiles it", CodeGraphResolverMarks.Unbound), file.Extract.Dynamic[0]);
            Assert.All(file.Extract.References, reference => Assert.Equal([], reference.Targets!));
        });
        Assert.NotEmpty(bound["Loose.cs"].Extract.References);
        Assert.DoesNotContain(CodeGraphLinker.Link([.. bound.Select(file => new CodeGraphFile(file.Key, CSharpExtractor.Name, file.Value.Extract))], TreeRoots.Any).Edges, edge => edge.Kind == CodeEdgeKinds.Calls);
    }

    /// <summary>
    /// A file of a project's folder its project does not compile is unbound with why, its references bound to nothing - its
    /// call never linked by its name to the member of that name the project compiles - while the project's own files bind.
    /// </summary>
    [Fact]
    public async Task AFileItsFoldersProjectLeavesOut_IsUnbound_WhileTheProjectsFilesBind()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { Removed = ["Extra.cs"] }.Text),
            ("App/Other.cs", "public static class Other { public static void Run() { } public static void Go() => Run(); }\n"),
            ("App/Extra.cs", "public static class Extra { public static void Go() => Other.Run(); }\n"));

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(new ExtractDynamic(1, "no project's build compiles it", CodeGraphResolverMarks.Unbound), bound["App/Extra.cs"].Extract.Dynamic[0]);
        Assert.Equal([], Targets(bound["App/Extra.cs"].Extract, "csharp:Extra.Go()", "Run"));
        Assert.Equal(["csharp:/App/Other.Run()"], Targets(bound["App/Other.cs"].Extract, "csharp:/App/Other.Go()", "Run"));
        Assert.Empty(bound["App/Other.cs"].Extract.Dynamic);
        Assert.DoesNotContain(CodeGraphLinker.Link([.. bound.Select(file => new CodeGraphFile(file.Key, CSharpExtractor.Name, file.Value.Extract))], TreeRoots.Any).Edges, edge => edge.From == "csharp:Extra.Go()");
    }

    /// <summary>
    /// A project one of whose target frameworks' builds does not compile while another's does - a source only that framework's
    /// build wrote is gone - has its files bound as the other build binds them, each marked bound in part with why that build
    /// does not compile; a file of its folder no build that compiles compiles is unbound, naming that build and why.
    /// </summary>
    [Fact]
    public async Task AProjectOneOfWhoseFrameworksDoesNotCompile_MarksItsFilesBoundInPart_AndSaysWhyOfAFileNoneCompiles()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { Frameworks = ["net8.0", "net10.0"], Removed = ["Extra.cs"] }.Text),
            ("App/Other.cs", "public static class Other { public static void Run() { } public static void Go() => Run(); }\n"),
            ("App/Extra.cs", "public static class Extra { public static void Go() => Other.Run(); }\n"));
        await CSharpTrees.BindAsync(build, temp, entries);
        var gone = MsbuildDouble.Written(temp.Combine("App", "App.csproj"), "net8.0", build.IntermediateOf(temp.Combine("App", "App.csproj"), "net8.0"))[0];
        File.Delete(gone);
        var why = $"its build for net8.0 is not compiled: its source '{Path.GetFileName(gone)}' is not there";

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal([new ExtractDynamic(1, why, CodeGraphResolverMarks.PartlyBound)], bound["App/Other.cs"].Extract.Dynamic);
        Assert.Equal(["csharp:/App/Other.Run()"], Targets(bound["App/Other.cs"].Extract, "csharp:/App/Other.Go()", "Run"));
        Assert.Equal(new ExtractDynamic(1, $"no build of its project 'App/App.csproj' that compiles compiles it; {why}", CodeGraphResolverMarks.Unbound), bound["App/Extra.cs"].Extract.Dynamic[0]);
    }

    /// <summary>
    /// After a sync each project's obj/ holds what its restore wrote alone: its design-time build writes its intermediate files
    /// below the resolver's own place, the sources it writes read from there, and the project it references is named where
    /// that project's own build writes it - bound to its code; what a project's design-time build wrote goes with it when the
    /// tree no longer lists it, another's kept.
    /// </summary>
    [Fact]
    public async Task AfterASync_AProjectsObjHoldsWhatItsRestoreWroteAlone_AndWhatItsDesignTimeBuildWroteGoesWithIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("Lib/Lib.csproj", new MsbuildProject().Text),
            ("Lib/Thing.cs", "namespace Lib;\npublic static class Thing { public static int Make() => 1; }\n"),
            ("App/App.csproj", new MsbuildProject { References = ["../Lib/Lib.csproj"] }.Text),
            ("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => Lib.Thing.Make(); }\n"));
        string[] restored = ["project.assets.json", CSharpPreparation.NoOpCache, .. new[] { CSharpPreparation.GraphEnding, CSharpSdkReads.PropsEnding, CSharpSdkReads.TargetsEnding }.SelectMany(ending => new[] { "App.csproj" + ending, "Lib.csproj" + ending })];

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(bound["App/Use.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));

        foreach (var one in new[] { "App", "Lib" })
        {
            var project = temp.Combine(one, $"{one}.csproj");
            var intermediate = build.IntermediateOf(project);

            Assert.True(File.Exists(temp.Combine(one, "obj", "project.assets.json")));
            Assert.Empty(Directory.EnumerateDirectories(temp.Combine(one, "obj")));
            Assert.All(Directory.EnumerateFiles(temp.Combine(one, "obj")), file => Assert.Contains(Path.GetFileName(file), restored));
            Assert.StartsWith(temp.Combine(".resolved") + Path.DirectorySeparatorChar, intermediate);
            Assert.Equal(3, MsbuildDouble.Written(project, "net10.0", intermediate).Count);
            Assert.All(MsbuildDouble.Written(project, "net10.0", intermediate), file => Assert.True(File.Exists(file), file));
        }

        var app = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(build.IntermediateOf(temp.Combine("App", "App.csproj"))!))!;
        var lib = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(build.IntermediateOf(temp.Combine("Lib", "Lib.csproj"))!))!;
        File.Delete(temp.Combine("App", "App.csproj"));
        File.Delete(temp.Combine("App", "Use.cs"));
        entries.Remove("App/App.csproj");
        entries.Remove("App/Use.cs");

        await CSharpTrees.BindAsync(build, temp, entries);

        Assert.False(Directory.Exists(app), app);
        Assert.True(Directory.Exists(lib), lib);
    }

    /// <summary>
    /// A project one of whose target frameworks its build tool gives no command line of is bound by the others' builds: each
    /// file they bind marked bound in part with the build tool's own words of that framework, one they do not compile unbound
    /// with them, and the project asked again at the next sync, as any failure is.
    /// </summary>
    [Fact]
    public async Task AFrameworkItsBuildToolGivesNoCommandLineOf_MarksEachFileTheOthersBind_AndIsAskedAgain()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", new MsbuildProject { Frameworks = ["net8.0", "net10.0"], Removed = ["Extra.cs"] }.Text),
            ("App/Other.cs", "public static class Other { public static void Run() { } public static void Go() => Run(); }\n"),
            ("App/Extra.cs", "public static class Extra { }\n"));
        const string Failed = "App.csproj : error MSB4057: The target \"Compile\" does not exist.";
        build.Fail(temp.Combine("App", "App.csproj"), "net8.0", Failed);
        var resolvers = new CodeGraphResolvers([new CSharpResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, [])], build);
        var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries);

        var bound = (await resolvers.BindAsync(resolvers.All[0], tree, _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken)).Files;

        Assert.Equal([new ExtractDynamic(1, $"its build for net8.0 is not compiled: the build tool gives no compiler command line of it: {Failed}", CodeGraphResolverMarks.PartlyBound)], bound["App/Other.cs"].Extract.Dynamic);
        Assert.Equal(["csharp:/App/Other.Run()"], Targets(bound["App/Other.cs"].Extract, "csharp:/App/Other.Go()", "Run"));
        Assert.Equal(
            new ExtractDynamic(1, $"no build of its project 'App/App.csproj' that compiles compiles it; its build for net8.0 is not compiled: the build tool gives no compiler command line of it: {Failed}", CodeGraphResolverMarks.Unbound),
            bound["App/Extra.cs"].Extract.Dynamic[0]);
        Assert.Equal((true, (string?)null), await CodeGraphResolvers.MovedAsync(resolvers.All[0], tree, resolvers.Preparation(), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A project ready for its resolver - its restore's assets there - is prepared by nothing: only its build tool is asked,
    /// and each of its files is bound, tagged by its project's key.
    /// </summary>
    [Fact]
    public async Task AProjectReady_IsAskedOfItsBuildTool_NothingPrepared_AndItsFilesBound()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (_, entries) = Project(temp, restored: true);

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(["msbuild", "msbuild", "msbuild", "msbuild", "exec"], build.Started.Select(request => MsbuildDouble.Verb(request)));
        Assert.Equal("-t:GenerateRestoreGraphFile", build.Started[0].Arguments[6]);
        Assert.StartsWith("-pp:", MsbuildDouble.Given(build.Started[1])[6], StringComparison.Ordinal);
        Assert.StartsWith("-Property:RestoreGraphOutputPath=", build.Started[0].Arguments[7], StringComparison.Ordinal);
        Assert.Equal(["App/Shop.cs"], bound.Keys);
        Assert.StartsWith(CSharpResolver.Tag, bound["App/Shop.cs"].Tag, StringComparison.Ordinal);
        Assert.Equal(["csharp:/App/Shop.Pages.A()"], Targets(bound["App/Shop.cs"].Extract, "csharp:/App/Shop.Use.Read()", "A"));
    }

    /// <summary>
    /// A project whose restore's assets are there is ready only where its restore's own no-op check holds - the dependency
    /// graph that restore wrote beside them is the one its build gives now, the props and targets files it writes there for
    /// the build are there, its cache names the project and says it succeeded, and each package file it expects is there -
    /// else it is restored again before it is asked, and bound; where the build tool writes no graph of it now, whether its
    /// restore holds is not known, and it is restored - by the repository's own configuration, since no graph names the
    /// folder its packages are kept in.
    /// </summary>
    [Theory]
    [InlineData("assets alone")]
    [InlineData("project moved")]
    [InlineData("props gone")]
    [InlineData("targets gone")]
    [InlineData("package gone")]
    [InlineData("another's cache")]
    [InlineData("failed restore")]
    [InlineData("no graph now")]
    public async Task AProjectWhoseRestoreDoesNotHoldAsItStands_IsRestoredAgain_ThenBound(string how)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, entries) = Project(temp, restored: true);
        var obj = temp.Combine("App", "obj");
        var cache = Path.Combine(obj, CSharpPreparation.NoOpCache);

        switch (how)
        {
            case "assets alone":
                File.Delete(Path.Combine(obj, "App.csproj" + CSharpPreparation.GraphEnding));
                break;
            case "project moved":
                File.WriteAllText(project, new MsbuildProject { Frameworks = ["net10.0", "net9.0"] }.Text);
                break;
            case "props gone":
                File.Delete(Path.Combine(obj, "App.csproj" + CSharpSdkReads.PropsEnding));
                break;
            case "targets gone":
                File.Delete(Path.Combine(obj, "App.csproj" + CSharpSdkReads.TargetsEnding));
                break;
            case "package gone":
                Rewrite(cache, said => said["expectedPackageFiles"] = new JsonArray(JsonValue.Create(temp.Combine("packages", "gone", "1.0.0", "gone.1.0.0.nupkg.sha512"))));
                break;
            case "another's cache":
                Rewrite(cache, said => said["projectFilePath"] = temp.Combine("Other", "Other.csproj"));
                break;
            case "failed restore":
                Rewrite(cache, said => said["success"] = false);
                break;
            default:
                // No graph names the folder its restore keeps its packages in, so it is restored by the repository's own
                // configuration (CSharpPreparation.Prepare).
                build.Fail(project, MsbuildStep.RestoreGraph, "App.csproj : error MSB4057: The target \"GenerateRestoreGraphFile\" does not exist.");
                File.WriteAllText(temp.Combine("nuget.config"), "<configuration />\n");
                break;
        }

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal("restore", MsbuildDouble.Verb(build.Started[how == "no graph now" ? 2 : 1]));
        Assert.Equal(["csharp:/App/Shop.Pages.A()"], Targets(bound["App/Shop.cs"].Extract, "csharp:/App/Shop.Use.Read()", "A"));

        static void Rewrite(string file, Action<JsonNode> change)
        {
            var said = JsonNode.Parse(File.ReadAllText(file))!;
            change(said);
            File.WriteAllText(file, said.ToJsonString());
        }
    }

    /// <summary>A project whose restore has not run is restored first by its build's own restore - from the sources the repository's own NuGet configuration names - and then asked and bound.</summary>
    [Fact]
    public async Task AProjectNotReady_IsPreparedByItsBuildsRestore_ByTheRepositorysOwnConfiguration_ThenBound()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, entries) = Project(temp, restored: false);
        var configuration = temp.Combine("nuget.config");
        File.WriteAllText(configuration, "<configuration />\n");

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(["msbuild", project, "-nologo", "-noAutoResponse", "-t:Restore", $"-Property:RestoreConfigFile={MSBuildArguments.Switched(configuration)}", $"-RestoreProperty:RestoreConfigFile={MSBuildArguments.Switched(configuration)}", "-Property:RestoreRecursive=false", "-RestoreProperty:RestoreRecursive=false", "-getProperty:MSBuildProjectFullPath"], build.Started[1].Arguments);
        Assert.Equal(CSharpProjects.Dotnet, build.Started[1].FileName);
        Assert.Equal(["msbuild", "restore", "msbuild", "msbuild", "msbuild", "msbuild", "exec"], build.Started.Select(request => MsbuildDouble.Verb(request)));
        Assert.Equal(["csharp:/App/Shop.Pages.A()"], Targets(bound["App/Shop.cs"].Extract, "csharp:/App/Shop.Use.Read()", "A"));
    }

    /// <summary>
    /// A reading of a project that failed is never kept as its answer: with no file of the tree changed, the project is asked
    /// again at the next sync - the resolver says the tree moved - so a toolchain put right since binds it.
    /// </summary>
    [Fact]
    public async Task AProjectWhoseBuildToolFailed_IsAskedAgainAtTheNextSync_AndBindsOnceTheToolchainIsThere()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble { Sdk = false };
        var (_, entries) = Project(temp, restored: true);
        var resolvers = new CodeGraphResolvers([new CSharpResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, [])], build);
        var tree = new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries);

        var before = (await resolvers.BindAsync(resolvers.All[0], tree, _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken)).Files;

        Assert.Equal(
            new ExtractDynamic(1, "its project 'App/App.csproj' is not compiled: the build tool reads no properties of it: A compatible .NET SDK was not found.", CodeGraphResolverMarks.Unbound),
            before["App/Shop.cs"].Extract.Dynamic[0]);
        Assert.Equal((true, (string?)null), await CodeGraphResolvers.MovedAsync(resolvers.All[0], tree, resolvers.Preparation(), TestContext.Current.CancellationToken));

        build.Sdk = true;
        var after = (await resolvers.BindAsync(resolvers.All[0], tree, _ => null, resolvers.Preparation(), TestContext.Current.CancellationToken)).Files;

        Assert.Equal(["csharp:/App/Shop.Pages.A()"], Targets(after["App/Shop.cs"].Extract, "csharp:/App/Shop.Use.Read()", "A"));

        // Judged as the next sync finds the tree: each file holding what that bind answered.
        var held = tree with { Entries = entries.ToDictionary(entry => entry.Key, entry => after.TryGetValue(entry.Key, out var file) ? entry.Value with { Settings = file.Tag } : entry.Value, StringComparer.Ordinal) };
        Assert.False((await CodeGraphResolvers.MovedAsync(resolvers.All[0], held, resolvers.Preparation(), TestContext.Current.CancellationToken)).Moved);
    }

    /// <summary>
    /// Whether a project is restored is what its build says: the assets file its build names (<c>ProjectAssetsFile</c>) - under
    /// an artifacts folder, not beside the project - there, nothing is restored; and a build tool that fails after a restore
    /// ran is said as the build tool's failure, never as a restore not run.
    /// </summary>
    [Fact]
    public async Task AProjectIsRestoredAsItsBuildNamesItsAssets_AndAFailureAfterARestoreIsTheBuildTools()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, entries) = Project(temp, restored: false, new MsbuildProject { Artifacts = "../artifacts" });
        MsbuildDouble.Restored(project);

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.True(File.Exists(temp.Combine("artifacts", "obj", "App", "project.assets.json")));
        Assert.False(File.Exists(temp.Combine("App", "obj", "project.assets.json")));
        Assert.Equal(["msbuild", "msbuild", "msbuild", "msbuild", "exec"], build.Started.Select(request => MsbuildDouble.Verb(request)));
        Assert.Equal(["csharp:/App/Shop.Pages.A()"], Targets(bound["App/Shop.cs"].Extract, "csharp:/App/Shop.Use.Read()", "A"));

        using var other = new TempDirectory();
        using var failing = new MsbuildDouble();
        var (failingProject, failingEntries) = Project(other, restored: false);
        failing.Fail(failingProject, MsbuildStep.CommandLine, "App.csproj : error MSB4057: The target \"Compile\" does not exist.");

        var refused = await CSharpTrees.BindAsync(failing, other, failingEntries);

        Assert.Equal(["msbuild", "restore", "msbuild", "msbuild", "msbuild", "msbuild"], failing.Started.Select(request => MsbuildDouble.Verb(request)));
        Assert.Equal(
            "its project 'App/App.csproj' is not compiled: the build tool gives no compiler command line of it for net10.0: App.csproj : error MSB4057: The target \"Compile\" does not exist.",
            refused["App/Shop.cs"].Extract.Dynamic[0].Why);
    }

    /// <summary>A build tool that cannot be started is each of its project's files' why, naming it - never the end of the sync.</summary>
    [Fact]
    public async Task ABuildToolThatCannotBeStarted_IsItsProjectsWhy_NamingIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble { Installed = false };
        var (_, entries) = Project(temp, restored: true);

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(
            new ExtractDynamic(1, $"its project 'App/App.csproj' is not compiled: the build tool reads no properties of it: 'dotnet' could not be started: {new ExecutableNotFoundException(CSharpProjects.Dotnet).Message.TrimEnd('.')}", CodeGraphResolverMarks.Unbound),
            bound["App/Shop.cs"].Extract.Dynamic[0]);
        Assert.All(bound["App/Shop.cs"].Extract.References, reference => Assert.Equal([], reference.Targets!));
    }

    /// <summary>
    /// A preparation's child runs with the tool's environment less its secret-shaped names and with its entry's own settings
    /// alone: C#'s restore with C#'s, another language's command with none of them.
    /// </summary>
    [Fact]
    public async Task APreparationsChild_RunsWithItsEntrysOwnSettings_AndNoOtherLanguages()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, _) = Project(temp, restored: false);
        string[] own = ["PATH", "SHOP_API_TOKEN"];
        var preparation = new ResolverPreparation(build, own);

        // The build tool its readiness is asked of is given the tool's environment the preparation is given: each takes the
        // process's own where none is given.
        await preparation.PrepareAsync(new CSharpPreparation(CSharpTrees.Files, new CSharpProjects(build, CSharpTrees.Files, TestHost.System, own)), project, temp.Path, TestContext.Current.CancellationToken);
        await preparation.PrepareAsync(new ToyPreparation(), temp.Combine("App", "shop.toy"), temp.Path, TestContext.Current.CancellationToken);

        var restore = build.Started.Single(request => MsbuildDouble.Verb(request) == "restore");
        var toy = build.Started.Single(request => request.FileName == "toy");

        Assert.Equal("1", restore.Environment["MSBUILDDISABLENODEREUSE"]);
        Assert.Equal("1", restore.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]);
        Assert.Equal("1", toy.Environment["TOY_OFFLINE"]);
        Assert.DoesNotContain("MSBUILDDISABLENODEREUSE", toy.Environment.Keys);
        Assert.DoesNotContain("DOTNET_CLI_TELEMETRY_OPTOUT", toy.Environment.Keys);
        Assert.DoesNotContain("TOY_OFFLINE", restore.Environment.Keys);
        Assert.All(build.Started, request => Assert.Null(request.Environment["SHOP_API_TOKEN"]));
    }

    /// <summary>
    /// A preparation that fails having run without the tool's secret-shaped names says which it ran without, their names
    /// alone, that a feed's credentials may be read from them, and that where its failure is one of those the project's own
    /// build, run with them, may prepare it - never that it does, which nothing but its error tells; one that ran without none
    /// says nothing of them.
    /// </summary>
    [Fact]
    public async Task APreparationThatFailsWithNamesWithheld_SaysTheirNamesAlone_AndThatItsBuildMayPrepareIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, _) = Project(temp, restored: false, new MsbuildProject { Packages = ["Gone"] });
        var entry = new CSharpPreparation(CSharpTrees.Files, new CSharpProjects(build, CSharpTrees.Files, TestHost.System, []));

        var withheld = await new ResolverPreparation(build, ["PATH", "SHOP_API_TOKEN", "FEED_PASSWORD"]).PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken);
        var none = await new ResolverPreparation(build, ["PATH"]).PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken);

        var ranWithout = Assert.IsType<ResolverPrepared.Ran>(withheld);
        var ranWith = Assert.IsType<ResolverPrepared.Ran>(none);

        Assert.Equal(["FEED_PASSWORD", "SHOP_API_TOKEN"], ranWithout.Withheld);
        Assert.EndsWith(" - it ran without the names this tool keeps from what it starts: FEED_PASSWORD and SHOP_API_TOKEN, which a feed's credentials may be read from; where its failure is one of those, the project's own build, run with them, may prepare it", ranWithout.Doubt, StringComparison.Ordinal);
        Assert.Empty(ranWith.Withheld);
        Assert.DoesNotContain("ran without", ranWith.Doubt!, StringComparison.Ordinal);
    }

    /// <summary>A toy language's preparation: never ready, prepared by its own command with its own setting.</summary>
    private sealed class ToyPreparation : IResolverPreparationEntry
    {
        public string Language => "toy";

        public IReadOnlyDictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.Ordinal) { ["TOY_OFFLINE"] = "1" };

        public Task<bool> IsReadyAsync(string project, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<string> StandingAsync(string project, CancellationToken cancellationToken = default) => Task.FromResult(string.Empty);

        public Task<ResolverCommand> PrepareAsync(string project, string root, CancellationToken cancellationToken = default) => Task.FromResult<ResolverCommand>(new ResolverCommand.Told("toy", ["install", project]));
    }

    /// <summary>A restore that fails - its project names a package no source holds - leaves its project's files unbound, each marked with the restore's command, where it ran, and its error.</summary>
    [Fact]
    public async Task ARestoreThatFails_IsADoubtOnEachFileOfItsProject_NamingTheCommandAndItsError()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, entries) = Project(temp, restored: false, new MsbuildProject { Packages = ["Gone"] });
        var configuration = temp.Combine("nuget.config");
        File.WriteAllText(configuration, "<configuration />\n");

        var bound = await CSharpTrees.BindAsync(build, temp, entries);

        Assert.Equal(["msbuild", "restore"], build.Started.Select(request => MsbuildDouble.Verb(request)));
        Assert.Equal(
            new ExtractDynamic(1, $"its project 'App/App.csproj' is not compiled: not restored: 'dotnet msbuild App.csproj -nologo -noAutoResponse -t:Restore -Property:RestoreConfigFile=../nuget.config -RestoreProperty:RestoreConfigFile=../nuget.config -Property:RestoreRecursive=false -RestoreProperty:RestoreRecursive=false -getProperty:MSBuildProjectFullPath' in 'App' failed: App/App.csproj : error NU1101: Unable to find package Gone. No packages exist with this id in source(s): offline - this restore asked the sources the repository's NuGet configuration names, and no other: name one there that has it", CodeGraphResolverMarks.Unbound),
            bound["App/Shop.cs"].Extract.Dynamic[0]);
        Assert.All(bound["App/Shop.cs"].Extract.References, reference => Assert.Equal([], reference.Targets!));
    }

    /// <summary>
    /// A restore that lacks a package where the repository names no source - a targeting pack of an older framework, which a
    /// newer SDK asks for, among them - names it and what a person runs to have it, as one that did not reach a source, or was not signed in to it, does, and its project is lacking whole, for which
    /// every test of it runs. One that failed otherwise names nothing to run.
    /// </summary>
    [Theory]
    [InlineData("error NU1101: Unable to find package Microsoft.NETCore.App.Ref. No packages exist with this id in source(s): offline", Lacking)]
    [InlineData("error NU1102: Unable to find package Microsoft.NETCore.App.Ref with version (= 10.0.15)", Lacking)]
    [InlineData("error NU1301: Unable to load the service index for source https://feed.example/v3/index.json.", " - a package source the repository's NuGet configuration names was not reached, or asks for a sign-in: run 'dotnet restore App/App.csproj --interactive' from the tree's root once, which signs in where the source asks for it")]
    [InlineData("error NU1900: Warning As Error: Error occurred while getting package vulnerability data", " - a package source was not reached, or asks for a sign-in, so nothing told whether the packages have known vulnerabilities, a warning this project takes for an error: run 'dotnet restore App/App.csproj --interactive' from the tree's root once, which signs in where the source asks for it, or name NU1900 in the project's WarningsNotAsErrors")]
    [InlineData("error MSB4019: The imported project was not found", "")]
    public async Task ARestoreThatLacksAPackage_WithNoSourceNamed_NamesItAndHowToHaveIt_AndItsProjectIsLackingWhole(string error, string toHaveIt)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var (project, entries) = Project(temp, restored: false);
        build.Fail(project, MsbuildStep.Restore, error);

        var lack = (await CSharpTrees.BindAsync(build, temp, entries))["App/Shop.cs"].Extract.Lack;

        Assert.NotNull(lack);
        Assert.Equal("App/App.csproj", lack.Project);
        Assert.StartsWith("its project 'App/App.csproj' is not compiled: not restored: 'dotnet msbuild ", lack.Why, StringComparison.Ordinal);
        Assert.EndsWith(
            $" failed: {error}{toHaveIt}",
            lack.Why,
            StringComparison.Ordinal);
    }

    /// <summary>What a person does for a package no source was asked for.</summary>
    private const string Lacking = " - the repository names no package source, so this restore asked none and looked in this machine's packages alone: run 'dotnet restore App/App.csproj' from the tree's root once, where its packages can be had, which keeps what it lacks there";

    /// <summary>
    /// A tree of one project, <c>App/App.csproj</c> - an SDK project, or <paramref name="spec"/> - of one file, <c>App/Shop.cs</c>;
    /// its restore's assets there where it is <paramref name="restored"/>.
    /// </summary>
    private static (string Project, IReadOnlyDictionary<string, CodeGraphFileEntry> Entries) Project(TempDirectory temp, bool restored, MsbuildProject? spec = null)
    {
        var entries = CSharpTrees.Write(
            temp,
            ("App/App.csproj", (spec ?? new MsbuildProject()).Text),
            ("App/Shop.cs", "namespace Shop;\npublic class Pages { public string A() => \"a\"; }\npublic class Other { public string A() => \"o\"; }\npublic static class Use { public static string Read() => new Pages().A(); }\n"));

        if (restored)
        {
            MsbuildDouble.Restored(temp.Combine("App", "App.csproj"));
        }

        return (temp.Combine("App", "App.csproj"), entries);
    }

    /// <summary>The targets of the reference from <paramref name="from"/> by the name <paramref name="name"/> in <paramref name="extract"/>.</summary>
    private static IReadOnlyList<string> Targets(FileExtract extract, string from, string name) => CSharpTrees.Targets(extract, from, name);

    /// <summary>Those of <see cref="Found"/> the reference only may be of (<see cref="ExtractReference.Perhaps"/>); none where it is of each.</summary>
    private static IReadOnlyList<string> Perhaps(FileExtract extract, string from, string name)
        => Assert.IsType<ExtractReference>(extract.References.FirstOrDefault(reference => reference.From.Whole() == from && reference.Name == name)).Perhaps ?? [];

    /// <summary>
    /// The targets of the reference from <paramref name="from"/> to the member a test's data attribute names by
    /// <paramref name="name"/> in <paramref name="extract"/>: the first made of that name - the one its framework finds, which
    /// a test's reading makes before it walks the test's code, where a use a <c>nameof</c> naming it makes, as of any name the
    /// code names, follows it; else that use alone, which binds no other where no rule of the framework's release is read.
    /// </summary>
    private static IReadOnlyList<string> Found(FileExtract extract, string from, string name)
        => Assert.IsType<ExtractReference>(extract.References.FirstOrDefault(reference => reference.From.Whole() == from && reference.Name == name)).Targets!;

    /// <summary>A stand-in of xUnit v2's attributes a test is given its data by, as xunit.core 2.9.3 declares them.</summary>
    private const string XunitTwo = """
        using System;

        namespace Xunit.Sdk
        {
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public abstract class DataAttribute : Attribute { }
        }

        namespace Xunit
        {
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public class FactAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public class TheoryAttribute : FactAttribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public abstract class MemberDataAttributeBase : Xunit.Sdk.DataAttribute
            {
                protected MemberDataAttributeBase(string memberName, object[] parameters) { }

                public Type MemberType { get; set; }
            }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
            public sealed class MemberDataAttribute : MemberDataAttributeBase
            {
                public MemberDataAttribute(string memberName, params object[] parameters) : base(memberName, parameters) { }
            }
        }
        """;

    /// <summary>
    /// A stand-in of a framework whose collection attribute's usage says it is not inherited: the collection attributes of
    /// xunit.core's line, its fact and its fixture's interface, but that usage.
    /// </summary>
    private const string XunitCollectionNotInherited = """
        using System;

        namespace Xunit
        {
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public class FactAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
            public sealed class CollectionAttribute : Attribute
            {
                public CollectionAttribute(string name) { }
            }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
            public sealed class CollectionDefinitionAttribute : Attribute
            {
                public CollectionDefinitionAttribute(string name) { }
            }

            public interface ICollectionFixture<TFixture> where TFixture : class { }
        }
        """;

    /// <summary>A stand-in of MSTest's DynamicData of the line whose kinds of source detect a source's kind, which is no rule read.</summary>
    private const string MSTestDetecting = """
        using System;

        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public enum DynamicDataSourceType { Property = 0, Method = 1, AutoDetect = 2 }

            [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
            public class TestClassAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public class DataTestMethodAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class DynamicDataAttribute : Attribute
            {
                public DynamicDataAttribute(string dynamicDataSourceName, DynamicDataSourceType dynamicDataSourceType = DynamicDataSourceType.AutoDetect) { }
            }
        }
        """;

    /// <summary>
    /// A text a test's attribute is given that is no identifier - none, or words - names no member, as no member bears such a
    /// name: no reference is made of it, so the file is bound as its compiler binds it, each name beside it found.
    /// </summary>
    [Fact]
    public async Task ATextATestsAttributeIsGivenThatIsNoIdentifier_NamesNothing_AndTheFileIsBound()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["xunit.v3"] }, "ShelfTests.cs", """
            namespace Lib;

            public sealed class MyDataAttribute(params string[] names) : Xunit.v3.MemberDataAttributeBase(names[0], [])
            {
                public string Extra { get; set; }
            }

            public sealed class ShelfTests
            {
                public static IEnumerable<object[]> A => [[1]];

                [Xunit.Theory, MyData("A", "", Extra = "two words")] public void Named(int value) { }

                [Xunit.Fact(SkipUnless = "")] public void Skipped() { }
            }
            """);

        Assert.DoesNotContain(bound.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unbound);
        Assert.Equal(["csharp:/P/Lib.ShelfTests.A"], Targets(bound, "csharp:/P/Lib.ShelfTests.Named(int)", "A"));
        Assert.DoesNotContain(bound.References, reference => reference.Name is "" or "two words");
    }
}
