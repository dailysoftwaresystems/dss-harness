using System.Collections.Frozen;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// What a change reaches through code a C# file runs and no word of it names - an interface's member answered by its
/// implementation, a container that makes a type it is handed, an event raised, a type's initialization, a constructor's
/// chain, an operator, a conversion, an extension, a generic, an attribute, another project's code, a generator's - is
/// reached by what its compiler bound, each test by the path it takes, and nothing by a name alone.
/// </summary>
public sealed class CSharpBoundClosureTests
{
    /// <summary>
    /// A method given where any delegate is wanted, as a web application's routes are given theirs, is the method, by its name alone or read off its type, and no word says the compiler cannot bind it; one of a
    /// group no type chooses from is in error, as the compiler says.
    /// </summary>
    [Fact]
    public void AMethodGivenAsADelegate_IsTheMethod_AndNoErrorOfTheCompilers()
    {
        const string Routes = """
            namespace App;
            public static class Costs { public static int Apart() => 1; public static int Two() => 1; public static int Two(int of) => of; }
            public static class Routes
            {
                public static int Own() => 1;
                public static void Map(string path, System.Delegate handler) { }
                public static void All() { Map("/apart", Costs.Apart); Map("/own", Own); }
            }
            """;
        var bound = AffectedTree.BoundExtracts(("App/Routes.cs", Routes))["App/Routes.cs"];

        Assert.Empty(bound.Dynamic);
        Assert.Equal(["csharp:/Tree/App.Costs.Apart()", "csharp:/Tree/App.Routes.Own()"], bound.References.Where(reference => reference is { Line: 7, Name: "Apart" or "Own" }).SelectMany(reference => reference.Targets!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Contains("App/Routes.cs:7", Assert.Throws<InvalidOperationException>(() => AffectedTree.BoundExtracts(("App/Routes.cs", Routes.Replace("Costs.Apart", "Costs.Two", StringComparison.Ordinal)))).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether the compiler has an error at a method given where any delegate is wanted, or at a name it cannot bind, is read of the file's errors, asked once for them all: ten times the routes of one body cost ten times as much
    /// and not a hundred. Red where they are asked for each name.
    /// </summary>
    /// <param name="given">The method each route is given.</param>
    [Theory]
    [InlineData("Costs.Apart")]
    [InlineData("Costs.Two")]
    public void AFilesErrors_AreAskedOnce_HoweverManyMethodsItGivesAsDelegates(string given)
    {
        long Steps(int routes)
        {
            var text = $$"""
                namespace App;
                public static class Costs { public static int Apart() => 1; public static int Two() => 1; public static int Two(int of) => of; }
                public static class Routes
                {
                    public static void Map(string path, System.Delegate handler) { }
                    public static void All()
                    {
                {{string.Join('\n', Enumerable.Repeat($"        Map(\"/at\", {given});", routes))}}
                    }
                }
                """;
            return DssHarness.Core.Work.Counted(() => AffectedTree.BoundInError(("App/Routes.cs", text)));
        }

        var (few, some, many) = (Steps(10), Steps(110), Steps(1010));
        Assert.InRange(many - some, 1, (some - few) * 12);
    }

    private const string Job = "src/Job.cs";

    /// <summary>
    /// A change of a member reached only through the interface it implements reaches the test that calls the interface's member
    /// and makes a value of the member's type: past the gate of both halves, which its path says as one step.
    /// </summary>
    [Fact]
    public void AnImplementationReachedOnlyThroughItsInterface_ReachesItsTest_ByTheDispatch()
    {
        var tree = AffectedTree.Bound(
            (Job, "public interface IJob { void Run(); }\npublic sealed class Job : IJob { public void Run() { } }\npublic static class Jobs { public static IJob Make() => new Job(); }\n"),
            ("src/Runner.cs", "public sealed class Runner(IJob job) { public void Go() => job.Run(); }\n"),
            ("tests/RunnerTests.cs", "using Xunit;\npublic class RunnerTests { [Fact] public void Goes() => new Runner(Jobs.Make()).Go(); }\n"));

        var graph = tree.Affected(Job, "csharp:/Tree/Job.Run()");

        var goes = Assert.Single(graph.Tests);
        Assert.Equal("csharp:/Tree/RunnerTests.Goes()", goes.Id);
        Assert.Equal(
            ["Job.Run changed", "RunnerTests.Goes calls what Job.Run answers for and makes a value of a type that declares Job.Run, itself or by what it runs"],
            AffectedTree.Said(graph.PathOf(goes)));
    }

    /// <summary>A member of another type of the same name is no reference: its change reaches no test of the one the code calls.</summary>
    [Fact]
    public void ASameNamedMemberOfAnotherType_IsNoReference()
    {
        var tree = AffectedTree.Bound(
            ("src/Pages.cs", "public class Pages { public string A() => \"a\"; }\npublic class Other { public string A() => \"o\"; }\n"),
            ("tests/PagesTests.cs", "using Xunit;\npublic class PagesTests { [Fact] public void Reads() => new Pages().A(); }\n"));

        Assert.Empty(tree.Affected("src/Pages.cs", "csharp:/Tree/Other.A()").Tests);
        Assert.Equal(["csharp:/Tree/PagesTests.Reads()"], AffectedTree.Named(tree.Affected("src/Pages.cs", "csharp:/Tree/Pages.A()").Tests));
    }

    /// <summary>A type registered with a container, whose code makes it, is made by the registration: a change of its constructor reaches the test that resolves it.</summary>
    [Fact]
    public void ATypeAContainerMakes_IsMadeByItsRegistration()
    {
        var tree = AffectedTree.Bound(
            (Job, "public interface IJob { void Run(); }\npublic sealed class Job : IJob { public Job() { Made = true; } public static bool Made; public void Run() { } }\n"),
            ("src/Wiring.cs", "using Microsoft.Extensions.DependencyInjection;\npublic static class Wiring { public static IJob Resolve() { var services = new ServiceCollection(); services.AddSingleton<IJob, Job>(); return services.BuildServiceProvider().GetRequiredService<IJob>(); } }\n"),
            ("tests/WiringTests.cs", "using Xunit;\npublic class WiringTests { [Fact] public void Resolves() => Wiring.Resolve(); }\n"));

        var graph = tree.Affected(Job, "csharp:/Tree/Job.Job()");

        var resolves = Assert.Single(graph.Tests);
        Assert.Equal("csharp:/Tree/WiringTests.Resolves()", resolves.Id);
        Assert.Equal(["Job.Job", "Wiring.Resolve", "WiringTests.Resolves"], graph.PathOf(resolves).Select(step => step.Name));
    }

    /// <summary>
    /// A type handed to a container inside another it is given - a type argument of a type argument - is made by the
    /// registration as one handed alone is: a change of its constructor reaches the test that resolves it.
    /// </summary>
    [Fact]
    public void ATypeHandedInsideAnotherAContainerIsGiven_IsMadeByItsRegistration()
    {
        var tree = AffectedTree.Bound(
            ("src/Order.cs", "public sealed class Order { public Order() { Made = true; } public static bool Made; }\n"),
            ("src/Wiring.cs", "using System;\nusing Microsoft.Extensions.DependencyInjection;\npublic static class Wiring { public static Order Resolve() { var services = new ServiceCollection(); services.AddSingleton<Lazy<Order>>(); return services.BuildServiceProvider().GetRequiredService<Lazy<Order>>().Value; } }\n"),
            ("tests/WiringTests.cs", "using Xunit;\npublic class WiringTests { [Fact] public void Resolves() => Wiring.Resolve(); }\n"));

        Assert.Equal(["csharp:/Tree/WiringTests.Resolves()"], AffectedTree.Named(tree.Affected("src/Order.cs", "csharp:/Tree/Order.Order()").Tests));
    }

    /// <summary>
    /// A type registered by its description, or through a generic of the repository's own that hands its type parameter on to
    /// the container's - from another file, at two removes -, is made by the registration: a change of its constructor reaches
    /// the test that resolves it.
    /// </summary>
    [Theory]
    [InlineData("services.AddSingleton(typeof(IJob), typeof(Job));")]
    [InlineData("services.Register<IJob, Job>();")]
    [InlineData("services.Both<IJob, Job>();")]
    [InlineData("Registers.Register<IJob, Job>(services);")]
    public void ATypeRegisteredThroughAnother_IsMadeByItsRegistration(string registers)
    {
        var tree = AffectedTree.Bound(
            (Job, "public interface IJob { void Run(); }\npublic sealed class Job : IJob { public Job() { Made = true; } public static bool Made; public void Run() { } }\n"),
            ("src/Registers.cs", "using Microsoft.Extensions.DependencyInjection;\npublic static class Registers\n{\n    public static void Register<I, T>(this IServiceCollection services) where I : class where T : class, I => services.AddSingleton<I, T>();\n    public static void Both<I, T>(this IServiceCollection services) where I : class where T : class, I => services.Register<I, T>();\n}\n"),
            ("src/Wiring.cs", $"using Microsoft.Extensions.DependencyInjection;\npublic static class Wiring {{ public static IJob Resolve() {{ var services = new ServiceCollection(); {registers} return services.BuildServiceProvider().GetRequiredService<IJob>(); }} }}\n"),
            ("tests/WiringTests.cs", "using Xunit;\npublic class WiringTests { [Fact] public void Resolves() => Wiring.Resolve(); [Fact] public void Runs() => Wiring.Resolve().Run(); }\n"));

        Assert.Equal(["csharp:/Tree/WiringTests.Resolves()", "csharp:/Tree/WiringTests.Runs()"], AffectedTree.Named(tree.Affected(Job, "csharp:/Tree/Job.Job()").Tests));
        Assert.Equal(["csharp:/Tree/WiringTests.Runs()"], AffectedTree.Named(tree.Affected(Job, "csharp:/Tree/Job.Run()").Tests));
    }

    /// <summary>
    /// A static member runs its type's static constructor, and makes no value of the type: a change of what that runs reaches
    /// the test that calls it, and one of the instance constructor, of an instance initializer or of a member an interface's
    /// call comes to does not. What a static initializer runs is met by what reads the member it gives a value. A <c>nameof</c> runs none of them.
    /// </summary>
    [Fact]
    public void AStaticCall_RunsWhatItsTypesFirstUseDoes_AndMakesNoValue_AndANameofRunsNothing()
    {
        const string Held = "src/Held.cs";
        var tree = AffectedTree.Bound(
            (Held, "public interface IHeld { int Of(); }\npublic sealed class Held : IHeld { static Held() { Start.Begin(); } public static int First = Start.One(); private int _n = Start.Two(); public Held(int n) { _n = n; } public static int Go() => First; public int Of() => _n; }\npublic static class Start { public static void Begin() { } public static int One() => 1; public static int Two() => 2; }\n"),
            ("tests/HeldTests.cs", "using Xunit;\npublic class HeldTests { private static int Asks(IHeld? held) => held?.Of() ?? 0; [Fact] public void Calls() { Held.Go(); Asks(null); } [Fact] public void Names() { _ = nameof(Held) + nameof(Held.Go) + nameof(Held.First); Asks(null); } [Fact] public void Makes() => Asks(new Held(1)); }\n"));

        string[] Reached(string changed) => [.. AffectedTree.Named(tree.Affected(Held, changed).Tests).Select(id => id["csharp:/Tree/HeldTests.".Length..])];

        Assert.Equal(["Calls()", "Makes()"], Reached("csharp:/Tree/Start.Begin()"));
        Assert.Equal(["Calls()"], Reached("csharp:/Tree/Start.One()"));
        Assert.Equal(["Makes()"], Reached("csharp:/Tree/Start.Two()"));
        Assert.Equal(["Makes()"], Reached("csharp:/Tree/Held.Held(int)"));
        Assert.Equal(["Makes()"], Reached("csharp:/Tree/Held.Of()"));
        Assert.Equal(["Calls()"], Reached("csharp:/Tree/Held.Go()"));
    }

    /// <summary>
    /// A structure comes to be where no constructor runs - a <c>default</c>, an array's, by a type parameter that is a structure's -, so
    /// a change of a member of it an interface's call comes to reaches the test that makes one so, and one of its constructor
    /// does not; its constructor of no parameter is what a type parameter that makes one runs.
    /// </summary>
    [Fact]
    public void AStructureGivenByNoConstructor_IsMetByItsMembers_AndNotByItsConstructor()
    {
        const string Fnv = "src/Fnv.cs";
        var tree = AffectedTree.Bound(
            (Fnv, "public interface IMix { int Mix(); }\npublic struct Fnv : IMix { public int N; public Fnv(int n) { N = n; } public int Mix() => N; }\npublic struct Made : IMix { public int N; public Made() { N = 1; } public Made(int n) { N = n; } public int Mix() => N; }\npublic static class Hash { public static int Of<T>() where T : struct, IMix => default(T).Mix(); public static int New<T>() where T : IMix, new() => new T().Mix(); public static int Go(IMix one) => one.Mix(); }\n"),
            ("tests/HashTests.cs", "using Xunit;\npublic class HashTests { [Fact] public void Given() => Hash.Of<Fnv>(); [Fact] public void Default() => Hash.Go(default(Fnv)); [Fact] public void Array() => Hash.Go((new Fnv[1])[0]); [Fact] public void New() => Hash.Go(new Fnv(1)); [Fact] public void Made() => Hash.New<Made>(); }\n"));

        string[] Reached(string changed) => [.. AffectedTree.Named(tree.Affected(Fnv, changed).Tests).Select(id => id["csharp:/Tree/HashTests.".Length..])];

        Assert.Equal(["Array()", "Default()", "Given()", "New()"], Reached("csharp:/Tree/Fnv.Mix()"));
        Assert.Equal(["New()"], Reached("csharp:/Tree/Fnv.Fnv(int)"));
        Assert.Equal(["Made()"], Reached("csharp:/Tree/Made.Made()"));
        Assert.Empty(Reached("csharp:/Tree/Made.Made(int)"));
    }

    /// <summary>
    /// What a test framework makes for a test, and its declarations say nothing of, is made by it, as xUnit's own assemblies bind it: a class's
    /// fixture, a collection's, the assembly's, and the class that holds a theory's cases. A change of its constructor, of
    /// what the framework runs of it first and last, and of what either runs, reaches the tests it is made for and no other.
    /// </summary>
    /// <param name="xunit">The package that gives xUnit.</param>
    /// <param name="code">What the tests' file declares beside its tests.</param>
    /// <param name="marks">What marks the class.</param>
    /// <param name="heads">What the class is built on.</param>
    /// <param name="data">What marks its test.</param>
    [Theory]
    [InlineData(MsbuildDouble.RealXunit, "", "", " : IClassFixture<Server>", "[Fact]")]
    [InlineData(MsbuildDouble.RealXunit, "[CollectionDefinition(\"one\")] public class One : ICollectionFixture<Server> { }", "[Collection(\"one\")] ", "", "[Fact]")]
    [InlineData(MsbuildDouble.RealXunit, "public class One : ICollectionFixture<Server> { }", "[Collection(typeof(One))] ", "", "[Fact]")]
    [InlineData(MsbuildDouble.RealXunit, "", "", "", "[Theory, ClassData(typeof(Server))]")]
    [InlineData(MsbuildDouble.RealXunit, "", "", "", "[Theory, ClassData<Server>]")]
    [InlineData(MsbuildDouble.RealXunit, "[assembly: AssemblyFixture(typeof(Server))]", "", "", "[Fact]")]
    [InlineData(MsbuildDouble.RealXunit, "[assembly: AssemblyFixture<Server>]", "", "", "[Fact]")]
    [InlineData(MsbuildDouble.FormerXunit, "", "", " : IClassFixture<Server>", "[Fact]")]
    [InlineData(MsbuildDouble.FormerXunit, "[CollectionDefinition(\"one\")] public class One : ICollectionFixture<Server> { }", "[Collection(\"one\")] ", "", "[Fact]")]
    [InlineData(MsbuildDouble.FormerXunit, "", "", "", "[Theory, ClassData(typeof(Server))]")]
    public void WhatATestFrameworkMakesForATest_IsMadeByIt(string xunit, string code, string marks, string heads, string data)
    {
        const string Server = "src/Server.cs";
        var given = data.Contains("ClassData", StringComparison.Ordinal) ? "int" : string.Empty;
        var ended = xunit == MsbuildDouble.RealXunit ? ("ValueTask", "default") : ("Task", "System.Threading.Tasks.Task.CompletedTask");
        var tree = AffectedTree.BoundUnder(
            xunit,
            (Server, $"public sealed class Server : System.Collections.Generic.List<object[]>, Xunit.IAsyncLifetime {{ public Server() {{ Start.Begin(); }} public System.Threading.Tasks.{ended.Item1} InitializeAsync() {{ Start.Open(); return {ended.Item2}; }} public System.Threading.Tasks.{ended.Item1} DisposeAsync() {{ Start.Close(); return {ended.Item2}; }} }}\npublic static class Start {{ public static void Begin() {{ }} public static void Open() {{ }} public static void Close() {{ }} }}\n"),
            ("tests/CartTests.cs", $"using Xunit;\n{code}\n{marks}public class CartTests{heads} {{ {data} public void Goes({given}{(given.Length > 0 ? " one" : string.Empty)}) {{ }} }}\npublic class OtherTests {{ [Fact] public void Stays() {{ }} }}\n"));
        string[] goes = code.StartsWith("[assembly", StringComparison.Ordinal) ? ["csharp:/Tree/CartTests.Goes()", "csharp:/Tree/OtherTests.Stays()"] : [$"csharp:/Tree/CartTests.Goes({given})"];

        Assert.All(
            (string[])["Server.Server()", "Server.InitializeAsync()", "Server.DisposeAsync()", "Start.Begin()", "Start.Open()", "Start.Close()"],
            changed => Assert.Equal(goes, AffectedTree.Named(tree.Affected(Server, $"csharp:/Tree/{changed}").Tests)));
    }

    /// <summary>A method of a library that gives back a value it was given as an object, or that the code it runs threw, makes none: an assertion's type argument is what it looks for.</summary>
    [Theory]
    [InlineData("Assert.IsType<Shape>(null)")]
    [InlineData("Assert.Throws<Shape>(() => { })")]
    [InlineData("Assert.Single<Shape>([])")]
    public void WhatAnAssertionLooksFor_IsMadeByNoneOfIt(string asserts)
    {
        var tree = AffectedTree.BoundUnder(
            MsbuildDouble.RealXunit,
            ("src/Shape.cs", "public class Shape : System.Exception { public Shape(int sides) { } }\n"),
            ("tests/ShapeTests.cs", $"using Xunit;\npublic class ShapeTests {{ [Fact] public void Made() => new Shape(1); [Fact] public void Used() => {asserts}; }}\n"));

        Assert.Equal(["csharp:/Tree/ShapeTests.Made()"], AffectedTree.Named(tree.Affected("src/Shape.cs", "csharp:/Tree/Shape.Shape(int)").Tests));
    }

    /// <summary>What NUnit makes a generic class of tests of, by the type its fixture attribute is given among its arguments, is made by it.</summary>
    [Fact]
    public void ATypeANUnitFixtureIsGiven_IsMadeByIt()
    {
        var tree = AffectedTree.BoundUnder(
            LibraryStandIns.NUnit,
            ("src/Stores.cs", "public interface IStore { }\npublic sealed class FileStore : IStore { public FileStore() { } }\npublic sealed class OtherStore : IStore { public OtherStore() { } }\n"),
            ("tests/StoreTests.cs", "using NUnit.Framework;\n[TestFixture(typeof(FileStore))] public class StoreTests<T> where T : IStore { [Test] public void Saves() { } }\n[TestFixture] public class OtherTests { [Test] public void Stays() { } }\n"));

        Assert.Equal(["csharp:/Tree/StoreTests`1.Saves()"], AffectedTree.Named(tree.Affected("src/Stores.cs", "csharp:/Tree/FileStore.FileStore()").Tests));
        Assert.Empty(tree.Affected("src/Stores.cs", "csharp:/Tree/OtherStore.OtherStore()").Tests);
    }

    /// <summary>Whether a name stands in a <c>nameof</c> is told in work linear in a chain of names, each of which is asked of: a link passed is told with the one that asked.</summary>
    [Fact]
    public void AChainOfNames_IsBoundInWorkLinearInItsLinks()
    {
        // What the libraries answer is read once a process, by the first that binds with them.
        Bind(1);
        LinearWork.Holds(size => () => Bind(size), 50, "a chain of names bound");

        static void Bind(int size)
            => AffectedTree.Bound(("src/Link.cs", $"public class Link {{ public Link Next => this; public Link Last() => Next{string.Concat(Enumerable.Repeat(".Next", size))}; }}\n"));
    }

    /// <summary>A static member an interface declares is answered by the type a type argument gives, of which no value is made: a change of the answer reaches the test that gives the type.</summary>
    [Fact]
    public void AStaticMemberOfAnInterface_IsAnsweredByTheTypeGiven()
    {
        var tree = AffectedTree.Bound(
            ("src/Parses.cs", "public interface IParses { static abstract int Of(); }\npublic sealed class Parses : IParses { public static int Of() => 1; }\npublic sealed class Other : IParses { public static int Of() => 2; }\npublic static class Asks { public static int Go<T>() where T : IParses => T.Of(); }\n"),
            ("tests/ParsesTests.cs", "using Xunit;\npublic class ParsesTests { [Fact] public void One() => Asks.Go<Parses>(); [Fact] public void Two() => Asks.Go<Other>(); }\n"));

        Assert.Contains("csharp:/Tree/ParsesTests.One()", AffectedTree.Named(tree.Affected("src/Parses.cs", "csharp:/Tree/Parses.Of()").Tests));
    }

    /// <summary>
    /// A method named as a value and a lambda belong to the member that writes them: a change of what either runs reaches each
    /// test that runs that member - whatever is done with the value, a handler stored in an event, one taken out of it and one
    /// never invoked alike - and no test that raises the event but runs no code that names it.
    /// </summary>
    [Fact]
    public void AMethodNamedAsAValueAndALambda_AreReachedThroughTheMemberThatWritesThem_WhereverTheyGo()
    {
        var tree = AffectedTree.Bound(
            ("src/Bus.cs", "public sealed class Bus { public event System.Action? Changed; public void Raise() => Changed?.Invoke(); }\n"),
            ("src/Audit.cs", """
                public static class Audit
                {
                    public static int Seen;

                    public static void OnChanged() => Seen++;

                    public static void OnClosed() => Seen--;

                    public static Bus Wired() { var bus = new Bus(); bus.Changed += OnChanged; return bus; }

                    public static Bus Unwired() { var bus = new Bus(); bus.Changed -= OnChanged; return bus; }

                    public static System.Action Written() => () => OnClosed();
                }

                """),
            ("tests/BusTests.cs", "using Xunit;\npublic class BusTests { [Fact] public void Raises() => new Bus().Raise(); [Fact] public void Wires() => Audit.Wired(); [Fact] public void Unwires() => Audit.Unwired(); [Fact] public void Writes() => Audit.Written(); }\n"));

        var named = tree.Affected("src/Audit.cs", "csharp:/Tree/Audit.OnChanged()");
        var written = tree.Affected("src/Audit.cs", "csharp:/Tree/Audit.OnClosed()");

        Assert.Equal(["csharp:/Tree/BusTests.Unwires()", "csharp:/Tree/BusTests.Wires()"], AffectedTree.Named(named.Tests));
        Assert.Equal(["csharp:/Tree/BusTests.Writes()"], AffectedTree.Named(written.Tests));
        Assert.Empty(named.Doubts);
        Assert.Empty(written.Doubts);
        Assert.Equal(["csharp:/Tree/Audit.OnClosed()", "csharp:/Tree/Audit.Written().<lambda1>", "csharp:/Tree/Audit.Written()", "csharp:/Tree/BusTests.Writes()"], written.PathOf(written.Tests[0]).Select(step => step.Id));
    }

    /// <summary>What a static member's initializer runs is reached by what reads the member, and never by another use of its type.</summary>
    [Fact]
    public void AStaticMembersInitializer_IsReachedByWhatReadsTheMember_AndByNoOtherUseOfItsType()
    {
        var tree = AffectedTree.Bound(
            ("src/Table.cs", "public static class Table { private static readonly int[] Rows = Load(); static int[] Load() => [1, 2]; public static int Count() => 2; public static int First() => Rows[0]; }\n"),
            ("tests/TableTests.cs", "using Xunit;\npublic class TableTests { [Fact] public void Counts() => Table.Count(); [Fact] public void Reads() => Table.First(); }\n"));

        Assert.Equal(["csharp:/Tree/TableTests.Reads()"], AffectedTree.Named(tree.Affected("src/Table.cs", "csharp:/Tree/Table.Load()").Tests));
    }

    /// <summary>A constructor that names no other chains to its base's: a change of the base's constructor reaches the test that makes the derived type.</summary>
    [Fact]
    public void AConstructorsChain_ReachesTheBasesConstructor()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", "public class Shape { public Shape() { Count++; } public static int Count; }\npublic sealed class Square : Shape { public Square(int side) { Side = side; } public int Side { get; } }\npublic sealed class Dot : Shape { }\n"),
            ("tests/ShapeTests.cs", "using Xunit;\npublic class ShapeTests { [Fact] public void Squares() => new Square(2); [Fact] public void Dots() => new Dot(); }\n"));

        Assert.Equal(["csharp:/Tree/ShapeTests.Dots()", "csharp:/Tree/ShapeTests.Squares()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape()").Tests));
    }

    /// <summary>
    /// What the compiler binds past the text's names - an operator and a conversion no name calls, an extension and a generic's
    /// member through their definitions, an attribute's constructor - reaches the test whose code runs it, and no other.
    /// </summary>
    [Theory]
    [InlineData("csharp:/Tree/Money.operator +(Money,Money)", "csharp:/Tree/MoneyTests.Adds()")]
    [InlineData("csharp:/Tree/Money.implicit operator Money(int)", "csharp:/Tree/MoneyTests.Converts()")]
    [InlineData("csharp:/Tree/MoneyText.Show(Money)", "csharp:/Tree/MoneyTests.Shows()")]
    [InlineData("csharp:/Tree/Box`1.Take()", "csharp:/Tree/MoneyTests.Boxes()")]
    [InlineData("csharp:/Tree/MarkAttribute.MarkAttribute(string)", "csharp:/Tree/MoneyTests.Marks()")]
    public void WhatTheCompilerBinds_ReachesTheTestThatRunsIt(string changed, string test)
    {
        var tree = AffectedTree.Bound(
            ("src/Money.cs", "public readonly record struct Money(int Cents) { public static Money operator +(Money a, Money b) => new(a.Cents + b.Cents); public static implicit operator Money(int cents) => new(cents); }\npublic static class MoneyText { public static string Show(this Money money) => money.Cents.ToString(); }\npublic sealed class Box<T>(T held) { public T Take() => held; }\n[System.AttributeUsage(System.AttributeTargets.All)] public sealed class MarkAttribute : System.Attribute { public MarkAttribute(string said) { Said = said; } public string Said { get; } }\n[Mark(\"m\")] public sealed class Marked { }\n"),
            ("tests/MoneyTests.cs", "using Xunit;\npublic class MoneyTests { [Fact] public void Adds() { var sum = new Money(1) + new Money(2); } [Fact] public void Converts() { Money money = 3; } [Fact] public void Shows() => new Money(1).Show(); [Fact] public void Boxes() => new Box<int>(1).Take(); [Fact] public void Marks() => System.Attribute.GetCustomAttributes(typeof(Marked)); }\n"));

        Assert.Equal([test], AffectedTree.Named(tree.Affected("src/Money.cs", changed).Tests));
    }

    /// <summary>
    /// What the runtime compares a value by, where no code says so: a structure and a nullable call <c>Equals(object)</c> of what they hold; a record, a tuple and an anonymous type what
    /// <see cref="EqualityComparer{T}.Default"/> finds, the type's own of itself first. By this the graph leads to the one that runs.
    /// </summary>
    [Fact]
    public void TheRuntime_ComparesWhatAStructureHoldsByObject_AndWhatTheOthersHoldByTheComparer()
    {
        Assert.Equal("object", Asked(() => new Holds { Of = new Told() }.Equals(new Holds { Of = new Told() })));
        Assert.Equal("object", Asked(() => ((ToldValue?)new ToldValue()).Equals(new ToldValue())));
        Assert.Equal("itself", Asked(() => new HoldsOne(new Told()).Equals(new HoldsOne(new Told()))));
        Assert.Equal("itself", Asked(() => (1, new Told()).Equals((1, new Told()))));
        Assert.Equal("itself", Asked(() => new { Of = new Told() }.Equals(new { Of = new Told() })));

        static string Asked(Func<bool> compared)
        {
            Told.By.Value = null;
            Assert.True(compared());
            return Told.By.Value!;
        }
    }

    private sealed class Told : IEquatable<Told>
    {
        public static readonly AsyncLocal<string?> By = new();

        public bool Equals(Told? other) => (By.Value = "itself") is not null;

        public override bool Equals(object? obj) => (By.Value = "object") is not null;

        public override int GetHashCode() => 0;
    }

    private struct ToldValue : IEquatable<ToldValue>
    {
        public readonly bool Equals(ToldValue other) => (Told.By.Value = "itself") is not null;

        public override readonly bool Equals(object? obj) => (Told.By.Value = "object") is not null;

        public override readonly int GetHashCode() => 0;
    }

    private struct Holds
    {
        public Told Of;
    }

    private sealed record HoldsOne(Told Of);

    /// <summary>
    /// What a member the compiler makes of a type runs or reads, and what it binds with no word of the code, reaches each test
    /// that runs it and no other: a record's <c>ToString</c> each public value it and its base print and the <c>ToString</c> of
    /// what one holds, on a value typed as its base too; its <c>==</c>, and a record struct's, each field, as its type
    /// compares; a structure that says nothing of it, by each value it holds; a tuple and an anonymous type, by each of its parts; a <c>with</c> the setters it names; a <c>Deconstruct</c> the property of each part; a tuple's <c>==</c> the
    /// operator of each pair of its parts, at any depth. A struct made by the constructor its compiler makes or as its
    /// default, an enum's member and a delegate's call lead to the type.
    /// </summary>
    [Theory]
    [InlineData("Shape.Sides", "PrintsAsBase PrintsRing")]
    [InlineData("Ring.Width", "PrintsAsBase PrintsRing")]
    [InlineData("Ring.Hidden", "Compares ComparesAsBase")]
    [InlineData("Ring.Inner", "Copies")]
    [InlineData("Paint.ToString()", "PrintsAsBase PrintsRing")]
    [InlineData("Paint.Equals(object)", "Compares ComparesAsBase")]
    [InlineData("Spot.Y", "ComparesSpots TakesApart")]
    [InlineData("Money.Equals(Money)", "ComparesSpots")]
    [InlineData("Weight.GetHashCode()", "HashesStruct")]
    [InlineData("Weight.ToString()", "Appends Formats Joins JoinsMany PrintsAnonymous PrintsInAText PrintsParts PrintsWithAText Puts")]
    [InlineData("Weight.Equals(Weight)", "ComparesAnonymous ComparesHeldStruct ComparesParts ComparesStruct")]
    [InlineData("Box.Equals(object)", "ComparesBoxes ComparesMaybe")]
    [InlineData("Box.Equals(Box)", "ComparesRecordOfABox")]
    [InlineData("Box.ToString()", "PutsABox")]
    [InlineData("Coin.ToString()", "")]
    [InlineData("Said.ToString()", "FormatsWhatALibraryFormats")]
    [InlineData("By.ToString()", "")]
    [InlineData("Box.ToString(string,System.IFormatProvider)", "FormatsABox FormatsInACall")]
    [InlineData("Load.Of", "ComparesHeldStruct ComparesStruct HashesStruct")]
    [InlineData("Money.operator ==(Money,Money)", "ComparesTuples")]
    [InlineData("Money.operator !=(Money,Money)", "ComparesNested")]
    [InlineData("Tag.EqualityContract", "TagsCompare TagsHash")]
    [InlineData("Animal.Name", "TakesDogApart")]
    [InlineData("Plain", "DefaultsPlain MakesPlain")]
    [InlineData("Kind.B", "ShowsKind")]
    [InlineData("Run", "Invokes")]
    public void WhatTheCompilerMakesOfAType_ReachesTheTestsThatRunIt(string changed, string tests)
    {
        var tree = AffectedTree.Bound(
            ("src/Made.cs", """
                public record Shape { public int Sides => 1; }

                public sealed record Ring : Shape
                {
                    internal int Hidden;
                    public int Width => 2;
                    public Paint Color { get; init; }
                    internal int Inner { get => 1; init { } }
                }

                public readonly struct Paint
                {
                    public override string ToString() => "";
                    public override bool Equals(object other) => true;
                    public override int GetHashCode() => 0;
                }

                public readonly record struct Spot(int X, int Y) { public Money Price { get; init; } }

                public sealed class Money : System.IEquatable<Money>
                {
                    public bool Equals(Money other) => true;
                    public static bool operator ==(Money left, Money right) => true;
                    public static bool operator !=(Money left, Money right) => false;
                }

                public record Tag(int Id) { protected virtual System.Type EqualityContract => typeof(Tag); }

                public record Animal
                {
                    public Animal(string name) { }
                    public string Name { get => ""; init { } }
                }

                public record Dog(string Name) : Animal(Name);

                public struct Plain { public int Size; }

                public struct Box : System.IEquatable<Box>, System.IFormattable
                {
                    public bool Equals(Box other) => true;
                    public override bool Equals(object other) => true;
                    public override int GetHashCode() => 0;
                    public string ToString(string format, System.IFormatProvider by) => "";
                    public override string ToString() => "";
                }

                public struct Boxes { public Box Of; }

                public class Coin
                {
                    public static string operator +(Coin one, string two) => two;
                    public static implicit operator string(Coin one) => "";
                    public override string ToString() => "";
                }

                public class Said : System.FormattableString
                {
                    public override int ArgumentCount => 0;
                    public override string Format => "";
                    public override object GetArgument(int index) => null;
                    public override object[] GetArguments() => null;
                    public override string ToString(System.IFormatProvider by) => "";
                    public override string ToString() => "";
                }

                public class By : System.IFormatProvider
                {
                    public object GetFormat(System.Type of) => null;
                    public override string ToString() => "";
                }

                public record Crate(Box Of);

                public class Weight : System.IEquatable<Weight>
                {
                    public bool Equals(Weight other) => true;
                    public override string ToString() => "";
                    public override bool Equals(object other) => true;
                    public override int GetHashCode() => 0;
                }

                public struct Load { public (int, Weight) Of; }

                public record Carried(Load? Load);

                public enum Kind { A, B }

                public delegate void Run();

                public static class Some
                {
                    public static Ring Ring() => null!;
                    public static Shape Shape() => null!;
                    public static Spot Spot() => default;
                    public static (int, Money) Pair() => default;
                    public static (int, (Money, int)) Nested() => default;
                    public static Run Runs() => null!;
                    public static Tag Tag() => null!;
                    public static Weight Weight() => null!;
                    public static Load Load() => default;
                    public static Carried Carried() => null!;
                    public static Box Box() => default;
                    public static Coin Coin() => null!;
                    public static By By() => null!;
                    public static Said Said() => null!;
                    public static System.Collections.Generic.List<Weight> Weights() => null!;
                    public static Boxes Boxes() => default;
                    public static Crate Crate() => null!;
                    public static Box? Maybe() => null;
                    public static Dog Dog() => null!;
                }

                """),
            ("tests/MadeTests.cs", """
                using Xunit;

                public class MadeTests
                {
                    [Fact] public void PrintsRing() { _ = Some.Ring().ToString(); }
                    [Fact] public void PrintsAsBase() { _ = Some.Shape().ToString(); }
                    [Fact] public void Compares() { _ = Some.Ring() == Some.Ring(); }
                    [Fact] public void ComparesAsBase() { _ = Some.Shape() != Some.Shape(); }
                    [Fact] public void Copies() { _ = Some.Ring() with { Inner = 2 }; }
                    [Fact] public void ComparesSpots() { _ = Some.Spot() == Some.Spot(); }
                    [Fact] public void TakesApart() { var (x, y) = Some.Spot(); }
                    [Fact] public void ComparesBoxes() { _ = Some.Boxes().Equals(null); }
                    [Fact] public void ComparesMaybe() { _ = Some.Maybe().Equals(null); }
                    [Fact] public void ComparesRecordOfABox() { _ = Some.Crate() == Some.Crate(); }
                    [Fact] public void PutsABox() { _ = "" + Some.Box(); }
                    [Fact] public void AddsACoin() { _ = Some.Coin() + "x"; }
                    [Fact] public void TakesACoin() { new System.Text.StringBuilder().Append(Some.Coin()); }
                    [Fact] public void FormatsBySome() { _ = string.Format(Some.By(), "{0}", 1); }
                    [Fact] public void FormatsWhatALibraryFormats() { _ = $"{Some.Said()}"; }
                    [Fact] public void FormatsABox() { _ = $"{Some.Box()}"; }
                    [Fact] public void Puts() { object some = Some.Weight() is { } one ? string.Concat("", one) : null; }
                    [Fact] public void Formats() { _ = string.Format("{0} {1}", 1, Some.Weight()); }
                    [Fact] public void FormatsInACall() { _ = string.Format("{0}", Some.Box()); }
                    [Fact] public void Joins() { _ = string.Join(", ", 1, Some.Weight()); }
                    [Fact] public void JoinsMany() { _ = string.Join(", ", Some.Weights()); }
                    [Fact] public void Appends() { new System.Text.StringBuilder().Append(Some.Weight()); }
                    [Fact] public void PrintsInAText() { _ = $"{Some.Weight()}"; }
                    [Fact] public void PrintsWithAText() { _ = "" + Some.Weight(); }
                    [Fact] public void ComparesStruct() { _ = Some.Load().Equals(null); }
                    [Fact] public void HashesStruct() { _ = Some.Load().GetHashCode(); }
                    [Fact] public void ComparesHeldStruct() { _ = Some.Carried() == Some.Carried(); }
                    [Fact] public void ComparesParts() { _ = (1, Some.Weight()).Equals((2, null)); }
                    [Fact] public void PrintsParts() { _ = (1, Some.Weight()).ToString(); }
                    [Fact] public void ComparesAnonymous() { _ = new { Of = Some.Weight() }.Equals(null); }
                    [Fact] public void PrintsAnonymous() { _ = new { Of = Some.Weight() }.ToString(); }
                    [Fact] public void ComparesTuples() { _ = Some.Pair() == (1, null); }
                    [Fact] public void ComparesNested() { _ = Some.Nested() != Some.Nested(); }
                    [Fact] public void TagsCompare() { _ = Some.Tag() == Some.Tag(); }
                    [Fact] public void TagsHash() { _ = Some.Tag().GetHashCode(); }
                    [Fact] public void TakesDogApart() { Some.Dog().Deconstruct(out _); }
                    [Fact] public void MakesPlain() { _ = new Plain(); }
                    [Fact] public void DefaultsPlain() { _ = default(Plain); }
                    [Fact] public void ShowsKind() { _ = Kind.B.ToString(); }
                    [Fact] public void Invokes() { Some.Runs().Invoke(); }
                    [Fact] public void Other() { _ = Some.Ring(); _ = Some.Shape(); _ = Some.Spot(); }
                }

                """));

        Assert.Equal(
            tests.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(test => $"csharp:/Tree/MadeTests.{test}()"),
            AffectedTree.Named(tree.Affected("src/Made.cs", $"csharp:/Tree/{changed}").Tests).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a value of a type is made with - its head, a primary constructor's or a record's parameters among it, a constructor
    /// it writes, and the initializer of a field or a property, whoever wrote the constructor that runs it - reaches each test
    /// whose code makes one by the construction its compiler binds, one built on it too, and none that only names the type or
    /// calls a static member of it.
    /// </summary>
    [Theory]
    [InlineData("Implicit", null, "Implicits Built")]
    [InlineData("Implicit", "making", "Implicits Built")]
    [InlineData("Implicit._kept", null, "Implicits Built")]
    [InlineData("Implicit.Size", null, "Implicits Built")]
    [InlineData("Primary", null, "Primaries")]
    [InlineData("Primary", "making", "Primaries")]
    [InlineData("Line", null, "Records")]
    [InlineData("Line", "making", "Records")]
    [InlineData("Written.Written(int)", null, "Writtens")]
    [InlineData("Written._kept", null, "Writtens")]
    public void WhatMakesAValue_IsReachedFromWhatTheValueIsMadeWith(string changed, string? part, string tests)
    {
        var tree = AffectedTree.Bound(
            ("src/Made.cs", """
                public class Implicit { private readonly int _kept = 1; public int Size { get; } = 2; public static int Sum() => 3; }

                public sealed class Built : Implicit { }

                public sealed class Primary(int size) { public int Size => size; }

                public sealed record Line(int Size);

                public sealed class Written { private readonly int _kept = 1; public Written(int size) { } }

                """),
            ("tests/MadeTests.cs", """
                using Xunit;

                public class MadeTests
                {
                    [Fact] public void Implicits() { _ = new Implicit(); }
                    [Fact] public void Built() { _ = new Built(); }
                    [Fact] public void Primaries() { _ = new Primary(1); }
                    [Fact] public void Records() { _ = new Line(1); }
                    [Fact] public void Writtens() { Written one = new(1); }
                    [Fact] public void Sums() { _ = Implicit.Sum(); }
                    [Fact] public void Other() { }
                }

                """));
        var affected = tree.Affected(new GraphAffecting("src/Made.cs") { Id = $"csharp:/Tree/{changed}", Part = part is null ? null : GraphAffecting.Making });

        Assert.Equal(tests.Split(' ').Select(test => $"csharp:/Tree/MadeTests.{test}()").Order(StringComparer.Ordinal), AffectedTree.Named(affected.Tests).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the compiler binds with no word of the code - the length, the indexer and the slice a list pattern, an index from
    /// the end and a range read by, the true and the false a condition and a conditional operator ask of a value, the Add a
    /// collection expression gives each element by, inherited, an extension or of a spread - reaches each test whose code runs
    /// it, and no other.
    /// </summary>
    [Theory]
    [InlineData("Row.Length", "FromEnd Lists Ranges Slices")]
    [InlineData("Row.this[int]", "FromEnd Lists Slices")]
    [InlineData("Row.Slice(int,int)", "Ranges Slices")]
    [InlineData("Flag.operator true(Flag)", "Asks Both")]
    [InlineData("Flag.operator false(Flag)", "Both")]
    [InlineData("Flag.operator &(Flag,Flag)", "Both")]
    [InlineData("Bag.Add(int)", "Adds Inherits Spreads")]
    [InlineData("Piles.Add(Pile,int)", "Extends")]
    public void WhatTheCompilerBindsWithNoWord_ReachesTheTestsThatRunIt(string changed, string tests)
    {
        var tree = AffectedTree.Bound(
            ("src/Values.cs", """
                using System.Collections;
                using System.Collections.Generic;

                public sealed class Row { public int Length => 2; public int this[int at] => at; public Row Slice(int from, int count) => this; }

                public sealed class Flag
                {
                    public static bool operator true(Flag flag) => true;
                    public static bool operator false(Flag flag) => false;
                    public static Flag operator &(Flag left, Flag right) => left;
                }

                public class Bag : IEnumerable<int>
                {
                    public void Add(int one) { }
                    public IEnumerator<int> GetEnumerator() => null!;
                    IEnumerator IEnumerable.GetEnumerator() => null!;
                }

                public sealed class Crate : Bag { }

                public sealed class Pile : IEnumerable<int>
                {
                    public IEnumerator<int> GetEnumerator() => null!;
                    IEnumerator IEnumerable.GetEnumerator() => null!;
                }

                public static class Piles { public static void Add(this Pile pile, int one) { } }

                """),
            ("tests/ValueTests.cs", """
                using Xunit;

                public class ValueTests
                {
                    [Fact] public void Lists() { _ = new Row() is [1, _]; }
                    [Fact] public void Slices() { _ = new Row() is [1, .. var rest]; }
                    [Fact] public void FromEnd() { _ = new Row()[^1]; }
                    [Fact] public void Ranges() { _ = new Row()[1..]; }
                    [Fact] public void Asks() { if (new Flag()) { } }
                    [Fact] public void Both() { if (new Flag() && new Flag()) { } }
                    [Fact] public void Adds() { Bag bag = [1]; }
                    [Fact] public void Inherits() { Crate crate = [1]; }
                    [Fact] public void Spreads() { int[] all = [1]; Bag bag = [.. all]; }
                    [Fact] public void Extends() { Pile pile = [1]; }
                    [Fact] public void Makes() { _ = new Row(); _ = new Flag(); _ = new Bag(); _ = new Crate(); _ = new Pile(); }
                }

                """));

        Assert.Equal(
            tests.Split(' ').Select(test => $"csharp:/Tree/ValueTests.{test}()"),
            AffectedTree.Named(tree.Affected("src/Values.cs", $"csharp:/Tree/{changed}").Tests));
    }

    /// <summary>
    /// A text the repository's own data attribute is given, which may be a member's name or a title, chooses no test where that
    /// member changes, and is shown there as a doubt; one a nameof gives it is the member its test runs.
    /// </summary>
    [Fact]
    public void ATextThatOnlyMayNameAMember_ChoosesNoTest_AndIsShown_WhereANameofIsALink()
    {
        var tree = AffectedTree.Bound(("tests/ShelfTests.cs", """
            using System.Collections.Generic;
            using Xunit;

            public sealed class RowsAttribute(string title) : Xunit.v3.MemberDataAttributeBase(title, []) { }

            public class ShelfTests
            {
                public static IEnumerable<object[]> Total => [[1]];

                public static IEnumerable<object[]> Said => [[1]];

                [Theory, Rows("Total")] public void Titled(int value) { }

                [Theory, Rows(nameof(Said))] public void Named(int value) { }

                [Theory, MemberData("Said")] public void Given(int value) { }
            }

            """));

        Assert.Empty(tree.Affected("tests/ShelfTests.cs", "csharp:/Tree/ShelfTests.Total").Tests);
        Assert.Equal(
            ["csharp:/Tree/ShelfTests.Given(int)", "csharp:/Tree/ShelfTests.Named(int)"],
            AffectedTree.Named(tree.Affected("tests/ShelfTests.cs", "csharp:/Tree/ShelfTests.Said").Tests));
        Assert.Equal(
            [("csharp:/Tree/ShelfTests.Titled(int)", CodeConfidences.Doubted)],
            tree.Queries.Steps("csharp:/Tree/ShelfTests.Total", GraphRelations.Edges(GraphRelations.Users)).Select(step => (step.To, step.Confidence)));
    }

    /// <summary>A data file the code names by its path, a text, chooses no test that runs that code, and the code is shown as its reader.</summary>
    [Fact]
    public void ADataFileNamedByItsPath_ChoosesNoTest_AndWhatReadsItIsShown()
    {
        var tree = AffectedTree.Bound(
            ("data/rows.json", "[1, 2]\n"),
            ("src/Rows.cs", "public static class Rows { public static string Load() => System.IO.File.ReadAllText(\"data/rows.json\"); public static int None() => 0; }\n"),
            ("tests/RowsTests.cs", "using Xunit;\npublic class RowsTests { [Fact] public void Loads() => Rows.Load(); [Fact] public void Nothing() => Rows.None(); }\n"));

        Assert.Empty(tree.Affected("data/rows.json").Tests);
        Assert.Equal(["csharp:/Tree/Rows.Load()"], tree.Queries.Steps("file:data/rows.json", GraphRelations.Edges(GraphRelations.Readers)).Select(step => step.To));
    }

    /// <summary>The members a file's type answers of an interface are bound in work linear in the file: a dispatch from each member to its answer.</summary>
    [Fact]
    public void ManyMembersAnsweredOfAnInterface_AreBoundInWorkLinearInTheFile()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Binding(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Jobs.cs", "public interface IJob\n{\n"
                        + CSharpTrees.Each(size, at => $"    void R{at}();\n")
                        + "}\n\npublic sealed class Job : IJob\n{\n"
                        + CSharpTrees.Each(size, at => $"    public void R{at}() {{ }}\n")
                        + "}\n\npublic static class Runner\n{\n"
                        + CSharpTrees.Each(size, at => $"    public static void Go{at}(IJob job) => job.R{at}();\n")
                        + "}\n"));
                return () => bound = bind();
            },
            10,
            "binding the dispatches of a file's type");

        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Tree/IJob.R{at}() csharp:/Tree/Job.R{at}()").Order(StringComparer.Ordinal),
            bound!["Jobs.cs"].Edges!.Where(edge => edge.Kind == CodeEdgeKinds.Dispatches).Select(edge => $"{edge.From} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Whether each member of a type answers a member of an interface outside the repository - which runs it wherever a value of
    /// its type goes - is told in work linear in the type's members and its interfaces': each interface member asked once a
    /// type, never each member against every interface's. A class answering many instantiations of one such interface has
    /// each answer told so.
    /// </summary>
    [Fact]
    public void WhetherEachMemberAnswersAnInterfaceOutside_IsToldInWorkLinearInThem()
    {
        var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(path => Path.GetFileName(path) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll"))
            .Select(path => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path)).ToList();

        LinearWork.Holds(
            size =>
            {
                var types = string.Concat(Enumerable.Range(0, size).Select(at => $"public sealed class C{at} {{ }}\n"));
                var faces = string.Join(", ", Enumerable.Range(0, size).Select(at => $"System.IComparable<C{at}>"));
                var compares = string.Concat(Enumerable.Range(0, size).Select(at => $"    public int CompareTo(C{at}? other) => {at};\n"));
                var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText($"#nullable enable\n{types}public sealed class Box : {faces}\n{{\n{compares}}}\n", cancellationToken: TestContext.Current.CancellationToken);
                var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("box", [tree], framework, new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
                var members = compilation.GetTypeByMetadataName("Box")!.GetMembers("CompareTo");

                return () =>
                {
                    var bases = new CSharpBases([compilation.Assembly]);
                    Assert.Equal(size, members.Count(member => CSharpBinder.RunsByContract(member, bases)));
                };
            },
            10,
            "telling which members answer an interface outside the repository");
    }

    /// <summary>
    /// Whether a member answers an interface is the same asked alone, first or last: of a base's member a type built on it maps, an
    /// override of an answer below the type that maps it and none beside it, a type of source two others are built on, a
    /// structure, an interface's own default, a static member, a nested type - of code outside the repository and of every
    /// interface alike. And one asked of a sealed type makes nothing of any other: its cost is the same whatever is declared beside.
    /// </summary>
    [Fact]
    public void WhetherAMemberAnswersAnInterface_IsToldOfItsTypesTreeAlone_TheSameWhicheverIsAskedFirst()
    {
        const string Types = """
            public class Based { public void Dispose() { } public virtual void Close() { } public virtual void Other() { } }
            public interface IClose { void Close(); }
            public class Maps : Based, System.IDisposable, IClose { }
            public class Under : Maps { public override void Close() { } public override void Other() { } }
            public class Beside : Based { public override void Close() { } }
            public abstract class Runs : System.IDisposable { public abstract void Dispose(); }
            public sealed class RunsOn : Runs { public override void Dispose() { } public void Close() { } }
            public struct Held : System.IDisposable { public void Dispose() { } public void Close() { } }
            public interface IOwn : System.IDisposable { void System.IDisposable.Dispose() { } void Mine(); }
            public sealed class Alone : IClose { public void Close() { } public void Dispose() { } }
            public readonly struct Said : System.IParsable<Said> { public static Said Parse(string text, System.IFormatProvider? by) => default; public static bool TryParse(string? text, System.IFormatProvider? by, out Said said) { said = default; return true; } public static void Not() { } }
            public static class Around { public sealed class In : System.IDisposable { public void Dispose() { } public void Not() { } } }
            """;
        var framework = Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var compilation = Compiled(Types);
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(one => one.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        var members = compilation.GetSymbolsWithName(_ => true, Microsoft.CodeAnalysis.SymbolFilter.Type, TestContext.Current.CancellationToken).OfType<Microsoft.CodeAnalysis.INamedTypeSymbol>()
            .SelectMany(type => type.GetMembers()).Where(member => member is Microsoft.CodeAnalysis.IMethodSymbol { MethodKind: not Microsoft.CodeAnalysis.MethodKind.Constructor }).ToList();

        Assert.Equal(
            ["Around.In.Dispose()", "Based.Dispose()", "Held.Dispose()", "IOwn.System.IDisposable.Dispose()", "Runs.Dispose()", "RunsOn.Dispose()", "Said.Parse(string, System.IFormatProvider?)", "Said.TryParse(string?, System.IFormatProvider?, out Said)"],
            Asked(members, outside: true));
        Assert.Equal(
            ["Alone.Close()", "Around.In.Dispose()", "Based.Close()", "Based.Dispose()", "Held.Dispose()", "IOwn.System.IDisposable.Dispose()", "Runs.Dispose()", "RunsOn.Dispose()", "Said.Parse(string, System.IFormatProvider?)", "Said.TryParse(string?, System.IFormatProvider?, out Said)", "Under.Close()"],
            Asked(members, outside: false));

        foreach (var outside in new[] { true, false })
        {
            var asked = Asked(members, outside);
            Assert.Equal(asked, Asked([.. members.AsEnumerable().Reverse()], outside));
            Assert.Equal(asked, members.Where(member => new CSharpBases([compilation.Assembly]).AnswersAnInterface(member, outside)).Select(Said).Order(StringComparer.Ordinal));
        }

        Assert.Equal(Cost(1), Cost(40));

        IReadOnlyList<string> Asked(IReadOnlyList<Microsoft.CodeAnalysis.ISymbol> order, bool outside)
        {
            var bases = new CSharpBases([compilation.Assembly]);
            return [.. order.Where(member => bases.AnswersAnInterface(member, outside)).Select(Said).Order(StringComparer.Ordinal)];
        }

        static string Said(Microsoft.CodeAnalysis.ISymbol member) => member.ToDisplayString();

        long Cost(int beside)
        {
            var made = Compiled(Types + string.Concat(Enumerable.Range(0, beside).Select(at => $"public class More{at} : Based, System.IDisposable {{ public void Run{at}() {{ }} }}\n")));
            var member = made.GetTypeByMetadataName("Alone")!.GetMembers("Dispose").Single();
            return DssHarness.Core.Work.Counted(() => Assert.False(new CSharpBases([made.Assembly]).AnswersAnInterface(member, outside: true)));
        }

        Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compiled(string text)
            => Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
                "types",
                [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("#nullable enable\n" + text, cancellationToken: TestContext.Current.CancellationToken)],
                [framework],
                new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
    }

    /// <summary>
    /// The constant a buffer's bound names is found where the compiler answers of no name there, in work linear in the buffers of a file and the names asked of: where its bounds stand is looked for once a
    /// file. Red where it is looked for at each name.
    /// </summary>
    [Fact]
    public void WhatTheBoundsOfAFilesBuffersName_IsFoundInWorkLinearInThem()
    {
        var framework = CSharpTrees.Framework.Select(path => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path)).ToList();

        LinearWork.Holds(
            size =>
            {
                var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
                    $"public unsafe struct Rows\n{{\n    public const int Size = 4;\n{string.Concat(Enumerable.Range(0, size).Select(at => $"    public fixed byte Row{at}[Size];\n"))}}}\n",
                    cancellationToken: TestContext.Current.CancellationToken);
                var model = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("rows", [tree], framework, new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true))
                    .GetSemanticModel(tree);
                var names = tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax>().Where(name => name.Identifier.ValueText == "Size").ToList();

                return () =>
                {
                    Assert.Equal(size, names.Count);
                    Assert.All(names, name => Assert.Equal("Rows.Size", CSharpBinder.Named(model, name).Symbol?.ToDisplayString()));
                };
            },
            10,
            "what the bounds of a file's buffers name");
    }

    /// <summary>
    /// A call of another project's member is bound to its declaration in that project's file, through the referencing build's
    /// compilation of it - where that file is not bound again, to the node its record holds of the assembly the member is of.
    /// </summary>
    [Fact]
    public void ACallOfAnotherProjectsMember_IsBoundToItsDeclarationThere()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var app = temp.Combine("App", "App.csproj");
        var libOut = temp.Combine("Lib", "bin", "Lib.dll");
        temp.WriteFile(temp.Combine("Lib", "Pages.cs"), "public static class Pages { public static string A() => \"a\"; }\npublic static class Other { public static string A() => \"o\"; }\n");
        temp.WriteFile(temp.Combine("App", "Shop.cs"), "public static class Shop { public static string Use() => Pages.A(); }\n");
        var bind = CSharpTrees.Bind(
            temp.Path,
            [
                CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Shop.cs") with { References = [new CSharpReference(libOut, lib)] }]),
                CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Pages.cs") with { Outputs = [libOut] }]),
            ],
            "App/Shop.cs",
            "Lib/Pages.cs");

        var bound = bind.Of(null);

        Assert.Equal(["csharp:/Lib/Pages.A()"], bound["App/Shop.cs"].References.Single(reference => reference.From.Whole() == "csharp:/App/Shop.Use()" && reference.Name == "A").Targets!);

        // Lib's file not read again and no record of it held: the graph holds no node of Pages.A, which is no code outside the repository.
        var alone = bind.Of(new HashSet<string>([app], StringComparer.Ordinal))["App/Shop.cs"];

        Assert.Empty(alone.References.Single(reference => reference.From.Whole() == "csharp:/App/Shop.Use()" && reference.Name == "A").Targets!);
        Assert.Equal(
            [new ExtractDynamic(1, "the compiler binds 'A' to a declaration of Lib/Pages.cs the graph holds no node of", CodeGraphResolverMarks.Unplaced) { Node = "csharp:/App/Shop.Use()" }],
            alone.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.Unplaced));

        // Lib's file not read again, its record held: the node of Pages.A the record holds.
        var again = bind.Again(new HashSet<string>([app], StringComparer.Ordinal), new Dictionary<string, FileExtract>(StringComparer.Ordinal) { ["Lib/Pages.cs"] = bound["Lib/Pages.cs"] })["App/Shop.cs"];

        Assert.Equal(["csharp:/Lib/Pages.A()"], again.References.Single(reference => reference.From.Whole() == "csharp:/App/Shop.Use()" && reference.Name == "A").Targets!);
        Assert.DoesNotContain(again.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unplaced);
    }

    /// <summary>
    /// A member the compiler makes of another project's type is where its type is: bound to the type's declaration there, and
    /// where the graph holds no node of the type, a doubt that names the type's file, as a member written there is.
    /// </summary>
    [Fact]
    public void AMemberTheCompilerMakesOfAnotherProjectsType_IsWhereItsTypeIs()
    {
        using var temp = new TempDirectory();
        var lib = temp.Combine("Lib", "Lib.csproj");
        var app = temp.Combine("App", "App.csproj");
        var libOut = temp.Combine("Lib", "bin", "Lib.dll");
        temp.WriteFile(temp.Combine("Lib", "Pages.cs"), "public record Page(int Number);\n");
        // The call stands on a line of its own: a doubt of one kind is said once a line of a declaration (CSharpBinder.Doubt), and
        // the parameter's type, Page, is one of that kind on the line before.
        temp.WriteFile(temp.Combine("App", "Shop.cs"), "public static class Shop\n{\n    public static bool Same(Page page)\n        => page.Equals(page);\n}\n");
        var bind = CSharpTrees.Bind(
            temp.Path,
            [
                CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Shop.cs") with { References = [new CSharpReference(libOut, lib)] }]),
                CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Pages.cs") with { Outputs = [libOut] }]),
            ],
            "App/Shop.cs",
            "Lib/Pages.cs");

        var bound = bind.Of(null)["App/Shop.cs"];
        var alone = bind.Of(new HashSet<string>([app], StringComparer.Ordinal))["App/Shop.cs"];

        Assert.Equal(["csharp:/Lib/Page", CodeGraphGeneratedMember.Of("Lib", "M:Page.Equals(Page)")], Called(bound).Targets!);
        Assert.Empty(Called(alone).Targets!);
        Assert.Contains(new ExtractDynamic(4, "the compiler binds 'Equals' to a declaration of Lib/Pages.cs the graph holds no node of", CodeGraphResolverMarks.Unplaced) { Node = "csharp:/App/Shop.Same(Page)" }, alone.Dynamic);

        static ExtractReference Called(FileExtract extract) => extract.References.Single(reference => reference.From.Whole() == "csharp:/App/Shop.Same(Page)" && reference.Name == "Equals");
    }

    /// <summary>
    /// A member only what a generator wrote declares is reached through, wherever it was written - outside the tree, below the
    /// main checkout where the graph keeps what its resolvers ask (production's place), a build's own output folder: no file
    /// of the tree's listing, so never one of the repository's - a reference to it bound to the repository's code the
    /// generated member runs.
    /// </summary>
    [Theory]
    [InlineData("outside")]
    [InlineData("resolved")]
    [InlineData("obj")]
    public void WhatAGeneratorWrote_IsReachedThrough(string written)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var made = written switch
        {
            "outside" => temp.Combine("generated", "Shop.g.cs"),
            "resolved" => Path.Combine(root, HarnessLayout.OrchestratorsDirectoryName, "run", OrchestratorLayout.GraphDirectoryName, "resolved", "base", "csharp", "generated", "0", "Shop.g.cs"),
            _ => Path.Combine(root, "obj", "Debug", "net10.0", "Shop.g.cs"),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(made)!);
        File.WriteAllText(made, "public static partial class Shop { public static int Made() => Prices.Base(); }\n");
        Directory.CreateDirectory(root);
        temp.WriteFile(Path.Combine(root, "Shop.cs"), "public static partial class Shop { public static int Use() => Made(); }\npublic static class Prices { public static int Base() => 1; }\n");

        var (built, files) = CSharpTrees.OwningEach(root, [CSharpTrees.Project(Path.Combine(root, "Shop.csproj"), [CSharpTrees.Library("net10.0", "Shop.cs")], made)], "Shop.cs")();

        Assert.Equal([CodeGraphGeneratedMember.Of("Shop", "M:Shop.Made")], CSharpTrees.Targets(files["Shop.cs"], "csharp:/Shop/Shop.Use()", "Made"));
        Assert.Equal(["csharp:/Shop/Prices.Base()"], CSharpTrees.Reached(built.Values, files["Shop.cs"], "csharp:/Shop/Shop.Use()", "Made"));
    }

    /// <summary>
    /// A named argument of a data attribute is the framework's only where the property its compiler binds the name to is the
    /// framework's own: a repository attribute that hides MemberType with a property of its own says no type the framework
    /// looks on, so the member its name gives is found on the test's class, never on the type the hiding property is given.
    /// </summary>
    [Fact]
    public void ANamedArgumentOfAnAttributeHidingTheFrameworksProperty_SaysNoTypeTheFrameworkLooksOn()
    {
        var bound = AffectedTree.BoundExtracts(
            ("src/Other.cs", "public static class Other { public static System.Collections.Generic.IEnumerable<object[]> Cases => new[] { new object[] { 2 } }; }\n"),
            ("tests/ShopTests.cs", """
                public sealed class OwnDataAttribute(string name) : Xunit.v3.MemberDataAttributeBase(name, new object[0]) { public new System.Type MemberType { get; set; } }

                public class ShopTests
                {
                    public static System.Collections.Generic.IEnumerable<object[]> Cases => new[] { new object[] { 1 } };

                    [Xunit.Theory, OwnData("Cases", MemberType = typeof(Other))] public void Checks(int value) { }
                }
                """));

        Assert.Equal(["csharp:/Tree/ShopTests.Cases"], CSharpTrees.Targets(bound["tests/ShopTests.cs"], "csharp:/Tree/ShopTests.Checks(int)", "Cases"));
        Assert.Equal(CodeQualifierKinds.This, bound["tests/ShopTests.cs"].References.Single(reference => reference.Name == "Cases").Qualifier?.Kind);
    }

    /// <summary>
    /// A declaration only a generator wrote is what the code of each of its parts its compiler binds runs of the repository's:
    /// a property by its getter's - the command an MVVM generator writes reaches the method it is made of - and a type by each
    /// member's, its primary constructor's call of its base and its fields' initializers among them, so what makes one
    /// comes to each of those; never nothing, as reading a whole declaration's syntax gave.
    /// </summary>
    [Fact]
    public void ADeclarationOnlyAGeneratorWrote_IsWhatTheCodeOfEachOfItsPartsRuns_AGettersAnInitializersAPrimaryConstructors()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var made = temp.Combine("generated", "Made.g.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(made)!);
        File.WriteAllText(made, """
            public partial class Shop
            {
                private Command _save;
                public Command SaveCommand => _save ??= new Command(new System.Action(Save));
            }

            public sealed class OrderDto(int total) : Totals(Mapper.Map(total))
            {
                private readonly int _counted = Audit.Count();
            }
            """);
        Directory.CreateDirectory(root);
        temp.WriteFile(Path.Combine(root, "Shop.cs"), """
            public static class Mapper { public static int Map(int value) => value; }
            public static class Audit { public static int Count() => 2; }
            public class Totals(int total) { public int Total { get; } = total; }
            public sealed class Command(System.Action run) { public void Execute(object parameter) => run(); }
            public partial class Shop
            {
                private void Save() { }
                public static void Use() { new Shop().SaveCommand.Execute(null); _ = new OrderDto(1); }
            }
            """);

        var (built, files) = CSharpTrees.OwningEach(root, [CSharpTrees.Project(Path.Combine(root, "Shop.csproj"), [CSharpTrees.Library("net10.0", "Shop.cs")], made)], "Shop.cs")();
        var bound = files["Shop.cs"];
        var led = CSharpTrees.Led(built.Values, bound.References.Where(reference => reference.Name == "OrderDto").SelectMany(reference => (reference.Targets ?? []).Concat(reference.Constructor ?? [])));

        Assert.Contains("csharp:/Shop/Shop.Save()", CSharpTrees.Led(built.Values, bound.References.Single(reference => reference.Name == "SaveCommand").Targets ?? []));
        Assert.Contains("csharp:/Shop/Mapper.Map(int)", led);
        Assert.Contains("csharp:/Shop/Audit.Count()", led);
        Assert.DoesNotContain(bound.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unplaced);
    }

    /// <summary>
    /// A type only a generator wrote reaches what its head names, as the same type written in a file of the repository does:
    /// each base of the repository's it derives from or implements, each attribute of the repository's it
    /// bears, its constructor and each member its arguments set, and, where it declares no constructor, the base's constructor the one its
    /// compiler makes chains to. A <c>new</c> of it, which names its constructor alone, reaches what making one runs and is built on, and
    /// none of what only its type says, its attributes. One that declares a constructor reaches the base's that
    /// constructor's code calls, never another the compiler's own would chain to.
    /// </summary>
    [Fact]
    public void ATypeOnlyAGeneratorWrote_ReachesItsBasesItsAttributes_AndTheBaseConstructorTheOneItsCompilerMakesChainsTo()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var made = temp.Combine("generated", "Made.g.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(made)!);
        File.WriteAllText(made, """
            [Audited(Level = 2)]
            public sealed class OrderDto : Entity, IStamped
            {
                public int Total { get; set; }
            }

            public sealed class OwnDto : Entity
            {
                public OwnDto() : base(1) { }
            }
            """);
        Directory.CreateDirectory(root);
        temp.WriteFile(Path.Combine(root, "Shop.cs"), """
            public static class Clock { public static long Now() => 1; }
            public abstract class Entity
            {
                protected Entity() => Stamp = Clock.Now();
                protected Entity(int stamp) => Stamp = stamp;
                public long Stamp { get; }
            }
            public interface IStamped { }
            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class AuditedAttribute : System.Attribute { public AuditedAttribute() { } public int Level { get; set; } }
            public static class Shop
            {
                public static object Made() => new OrderDto();
                public static System.Type Own() => typeof(OwnDto);
            }
            """);

        var (built, files) = CSharpTrees.OwningEach(root, [CSharpTrees.Project(Path.Combine(root, "Shop.csproj"), [CSharpTrees.Library("net10.0", "Shop.cs")], made)], "Shop.cs")();
        var bound = files["Shop.cs"];
        string[] Reached(string name) => [.. CSharpTrees.Led(built.Values, bound.References.Where(reference => reference.Name == name).SelectMany(reference => reference.Targets ?? [])).Where(id => !CodeGraphGeneratedMember.Is(id))];

        Assert.Equal(["csharp:/Shop/Entity", "csharp:/Shop/Entity.Entity()", "csharp:/Shop/IStamped"], Reached("OrderDto"));
        Assert.Equal(
            ["csharp:/Shop/AuditedAttribute", "csharp:/Shop/AuditedAttribute.AuditedAttribute()", "csharp:/Shop/AuditedAttribute.Level", "csharp:/Shop/Entity", "csharp:/Shop/Entity.Entity()", "csharp:/Shop/IStamped"],
            CSharpTrees.Led(built.Values, [CodeGraphGeneratedMember.Of("Shop", "T:OrderDto")]).Where(id => !CodeGraphGeneratedMember.Is(id)));
        Assert.Contains("csharp:/Shop/Entity.Entity(int)", Reached("OwnDto"));
        Assert.Contains("csharp:/Shop/Entity", Reached("OwnDto"));
        Assert.DoesNotContain("csharp:/Shop/Entity.Entity()", Reached("OwnDto"));
    }

    /// <summary>
    /// A constructor that names none chains to the base's constructor its compiler binds for no argument - one that takes
    /// none before one whose parameters are all optional, whichever is declared first - never the first that may take none;
    /// the constructor the compiler makes for a type that declares none, whose call of its base's no code holds, chains to
    /// each of the base's it may reach that may be called with no argument.
    /// </summary>
    [Fact]
    public void AConstructorThatNamesNone_ChainsToTheBasesItsCompilerBinds_NeverTheFirstThatMayTakeNoArgument()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", "public class Shape\n{\n    public Shape(int sides = 3) { Sides = sides; }\n\n    public Shape() { }\n\n    public int Sides { get; }\n}\n\npublic sealed class Square : Shape { public Square() { } }\n\npublic sealed class Dot : Shape { }\n"),
            ("tests/ShapeTests.cs", "using Xunit;\npublic class ShapeTests { [Fact] public void Squares() => new Square(); [Fact] public void Dots() => new Dot(); }\n"));

        Assert.Equal(["csharp:/Tree/ShapeTests.Dots()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape(int)").Tests));
        Assert.Equal(["csharp:/Tree/ShapeTests.Dots()", "csharp:/Tree/ShapeTests.Squares()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape()").Tests));
    }

    /// <summary>
    /// A constructor is reached by what its compiler binds to it - a <c>new</c>, a primary constructor's base given its arguments
    /// and one given none - and by what makes its type and says no constructor: the type an activator is asked for. A test
    /// that runs another of its constructors is not its change's.
    /// </summary>
    [Fact]
    public void AConstructorOfABoundFile_IsReachedByWhatItsCompilerBindsToIt_AndByWhatMakesItsTypeAndSaysNone()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", "public class Shape\n{\n    public Shape(int sides) { Sides = sides; }\n\n    public Shape() { }\n\n    public int Sides { get; }\n}\n\npublic sealed class Ring(int sides) : Shape(sides);\n\npublic sealed class Disc(int size) : Shape { public int Size => size; }\n"),
            ("tests/ShapeTests.cs", """
                using Xunit;
                public class ShapeTests
                {
                    [Fact] public void Sided() => new Shape(1);
                    [Fact] public void Plain() => new Shape();
                    [Fact] public void Rings() => new Ring(1);
                    [Fact] public void Discs() => new Disc(1);
                    [Fact] public void Made() => System.Activator.CreateInstance<Shape>();
                }
                """));

        Assert.Equal(["csharp:/Tree/ShapeTests.Made()", "csharp:/Tree/ShapeTests.Rings()", "csharp:/Tree/ShapeTests.Sided()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape(int)").Tests));
        Assert.Equal(["csharp:/Tree/ShapeTests.Discs()", "csharp:/Tree/ShapeTests.Made()", "csharp:/Tree/ShapeTests.Plain()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape()").Tests));
    }

    /// <summary>
    /// A <c>with</c> runs its record's copy constructor and says so, beside a <c>new</c> of the record in the same code as alone: a
    /// change of that constructor, or of what it runs, reaches the test that copies one and no test that only makes one; a
    /// change of another constructor reaches no test that only copies. Red with a <c>with</c>'s reference dropped beside a
    /// <c>new</c>'s, or made with no constructor (<c>CSharpReadSites.CopyOf</c>, <c>CSharpBinder.ConstructorAt</c>), or with the
    /// record named as a parameter's and a return's type taken for what may make one (<c>ExtractReference.MakesNone</c>).
    /// </summary>
    [Fact]
    public void AWith_RunsItsRecordsCopyConstructor_BesideANewOfItAsAlone_AndNoOtherConstructor()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", """
                public record Shape
                {
                    public Shape(int sides) { Sides = sides; }

                    protected Shape(Shape other) { Copies.Copied(); }

                    public int Sides { get; init; }
                }

                public static class Copies { public static void Copied() { } }

                public static class Shapes { public static Shape Grown(Shape shape) => shape with { Sides = 4 }; }

                """),
            ("tests/ShapeTests.cs", """
                using Xunit;
                public class ShapeTests
                {
                    [Fact] public void Both() { var shape = new Shape(1); var grown = shape with { Sides = 2 }; }
                    [Fact] public void Copied() => Shapes.Grown(null!);
                    [Fact] public void Made() => new Shape(1);
                }
                """));

        Assert.All(
            (string[])["csharp:/Tree/Shape.Shape(Shape)", "csharp:/Tree/Copies.Copied()"],
            changed => Assert.Equal(["csharp:/Tree/ShapeTests.Both()", "csharp:/Tree/ShapeTests.Copied()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests)));
        Assert.Equal(["csharp:/Tree/ShapeTests.Both()", "csharp:/Tree/ShapeTests.Made()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape(int)").Tests));
    }

    /// <summary>
    /// Code that names a type only as the type a declaration is of - a parameter's, a return's of a method, a local function, a
    /// delegate, an operator, a conversion or a lambda, a field's, a property's, an indexer's, a variable's, a loop's, a catch's,
    /// an <c>out</c> one's, itself or what a nullable, an array or a reference, scoped or not, is of - or as the type a cast, an
    /// <c>as</c>, an <c>is</c> or a pattern gives or tests a value as, makes no value of it, so a change of a
    /// constructor of the type reaches no test by that code; nor does code that gives the type as a type argument, asks
    /// <c>typeof</c> of it, names a static member on it, or names it in a <c>nameof</c>. What makes one is code that gives it where
    /// the compiler says one is made: to a type parameter with a <c>new()</c> constraint, to one or a parameter annotated so, or
    /// to one of the repository's own whose code hands it on to such a one, at any remove, in a ring too. Red where any of the
    /// first is taken for what makes one (<c>ExtractReference.MakesNone</c>, <c>CodebaseAffectedIndex.NamesOnlyAsDeclared</c>),
    /// or any of the last for what does not (<c>CSharpMakers</c>).
    /// </summary>
    [Theory]
    [InlineData("public static int Use(Shape? given) => 1;", false)]
    [InlineData("public static Shape? Use(object? given) => null;", false)]
    [InlineData("private static Shape? held; public static object? Use(object? given) => held;", false)]
    [InlineData("public static object? Use(object? given) { Shape? local = null; return local; }", false)]
    [InlineData("public static object? Use(object? given) => (Shape?)given;", false)]
    [InlineData("public static object? Use(object? given) => given as Shape;", false)]
    [InlineData("public static bool Use(object? given) => given is Shape;", false)]
    [InlineData("public static object? Use(object? given) => given is Shape shape ? shape : null;", false)]
    [InlineData("public static int Use(object? given) => given switch { Shape => 1, _ => 0 };", false)]
    [InlineData("public static int Use(object? given) => given switch { global::Shape => 1, _ => 0 };", false)]
    [InlineData("public static bool Use(object? given) => given is Shape { };", false)]
    [InlineData("public static object? Use(object? given) { foreach (Shape shape in new object[0]) { return shape; } return null; }", false)]
    [InlineData("public static object? Use(object? given) { try { return given; } catch (Shape shape) { return shape; } }", false)]
    [InlineData("private static bool Take(object? given, out Shape? shape) { shape = null; return false; }\n    public static object? Use(object? given) => Take(given, out Shape? shape) ? shape : null;", false)]
    [InlineData("private static Shape? Held { get; set; }\n    public static object? Use(object? given) => Held;", false)]
    [InlineData("private sealed class Box { public Shape? this[int at] => null; }\n    public static object? Use(object? given) => new Box()[0];", false)]
    [InlineData("public static object? Use(object? given) { return Local(); static Shape? Local() => null; }", false)]
    [InlineData("public delegate Shape? Maker();\n    public static object? Use(object? given) { Maker make = () => null; return make(); }", false)]
    [InlineData("private sealed class Box { public static Shape? operator +(Box one, Box two) => null; }\n    public static object? Use(object? given) => new Box() + new Box();", false)]
    [InlineData("private sealed class Box { public static explicit operator Shape(Box box) => null!; }\n    public static object? Use(object? given) => (Shape)new Box();", false)]
    [InlineData("public static object? Use(object? given) { var make = Shape () => null!; return make(); }", false)]
    [InlineData("public static object? Use(Shape[]? given) => given;", false)]
    [InlineData("public static object? Use(object? given) { Shape? held = null; ref Shape? at = ref held; return at; }", false)]
    [InlineData("public static object? Use(object? given) { Shape? held = null; scoped ref Shape? at = ref held; return at; }", false)]
    [InlineData("public static object Use(object? given) => new System.Collections.Generic.List<Shape>();", false)]
    [InlineData("public static object Use(object? given) => typeof(Shape);", false)]
    [InlineData("public static object Use(object? given) => new System.Collections.Concurrent.ConcurrentQueue<Shape[]>();", false)]
    [InlineData("public static object Use(object? given) => System.Array.Empty<Shape>();", false)]
    [InlineData("public static object Use(object? given) => System.Threading.Tasks.Task.FromResult<Shape?>(null);", false)]
    [InlineData("public static object Use(object? given) => (System.Func<Shape?>)(() => null);", false)]
    [InlineData("private static int Count<T>() => new System.Collections.Generic.List<T>().Count;\n    public static int Use(object? given) => Count<Shape>();", false)]
    [InlineData("private static string Name<T>() => typeof(T).Name;\n    public static string Use(object? given) => Name<Shape>();", false)]
    [InlineData("public static string Use(object? given) => nameof(Shape);", false)]
    [InlineData("public static string Use(object? given) => nameof(Shape.Sides);", false)]
    [InlineData("public static int Use(object? given) => Shape.Sides;", false)]
    [InlineData("public static int Use(object? given) => global::Shape.Count();", false)]
    [InlineData("public static object? Use(object? given) => Shape.Inner.None;", false)]
    [InlineData("public static object? Use(object? given) => System.Activator.CreateInstance<Shape>();", true)]
    [InlineData("public static object? Use(object? given) => System.Activator.CreateInstance(typeof(Shape));", true)]
    [InlineData("public static object? Use(object? given) => new System.Lazy<Shape>();", true)]
    [InlineData("private static T Make<T>() where T : new() => new();\n    public static object? Use(object? given) => Make<Shape>();", true)]
    [InlineData("private static T Make<T>() => System.Activator.CreateInstance<T>();\n    public static object? Use(object? given) => Make<Shape>();", true)]
    [InlineData("private static object? Make<T>() => System.Activator.CreateInstance(typeof(T));\n    public static object? Use(object? given) => Make<Shape>();", true)]
    [InlineData("private static T Far<T>(int at) => at > 0 ? Far<T>(at - 1) : Near<T>();\n    private static T Near<T>() => System.Activator.CreateInstance<T>();\n    public static object? Use(object? given) => Far<Shape>(1);", true)]
    [InlineData("private static int Far<T>(int at) => at > 0 ? Far<T>(at - 1) : Near<T>();\n    private static int Near<T>() => Far<T>(0);\n    public static object? Use(object? given) => Far<Shape>(1);", false)]
    [InlineData("[System.AttributeUsage(System.AttributeTargets.All)] private sealed class Many(params string[] all) : System.Attribute { public string[] All => all; }\n    private static object? Take<[Many(\"a\", \"b\")] T>([Many(\"c\")] System.Type of) => null;\n    public static object? Use(object? given) => Take<Shape>(typeof(Shape));", false)]
    [InlineData("private sealed class Repo<T> where T : new() { public T Create() => new T(); }\n    private static readonly Repo<Shape> Held = new();\n    public static object? Use(object? given) => Held.Create();", true)]
    [InlineData("private sealed class Repo<T> where T : new() { public T Create() => new T(); }\n    public static object? Use(object? given) { Repo<Shape>? one = given is null ? new() : null; return one; }", true)]
    [InlineData("private sealed class Bag<T> { public int Count => 0; }\n    private static readonly Bag<Shape> Held = new();\n    public static int Use(object? given) => Held.Count;", false)]
    [InlineData("private class Base<T> { public T Held = System.Activator.CreateInstance<T>(); }\n    private sealed class Built : Base<Shape> { }\n    public static object? Use(object? given) { Built one = new(); return one; }", true)]
    [InlineData("private static Kept<T> Make<T>() => new();\n    private sealed class Kept<T> { public T Held = System.Activator.CreateInstance<T>(); }\n    public static object? Use(object? given) => Make<Shape>();", true)]
    [InlineData("public static object? Use(object? given) { System.Lazy<Shape> one = new(); return one; }", true)]
    [InlineData("public static object? Use(object? given) { System.Collections.Generic.List<Shape> one = new(); return one; }", false)]
    [InlineData("private static bool Read<T>(out T one) where T : new() { one = new(); return true; }\n    public static object? Use(object? given) => Read(out Shape one) ? one : null;", true)]
    [InlineData("private interface IModels { T Create<T>(); }\n    private sealed class Models : IModels { public T Create<T>() => System.Activator.CreateInstance<T>(); }\n    private static object? Go(IModels models) => models.Create<Shape>();\n    public static object? Use(object? given) => Go(new Models());", true)]
    [InlineData("private interface IModels { T? Create<T>(); }\n    private sealed class Models : IModels { public T? Create<T>() => default; }\n    private static object? Go(IModels models) => models.Create<Shape>();\n    public static object? Use(object? given) => Go(new Models());", false)]
    [InlineData("private abstract class Models { public abstract object? Create<T>(); }\n    private sealed class Made : Models { public override object? Create<T>() => System.Activator.CreateInstance<T>(); }\n    private static object? Go(Models models) => models.Create<Shape>();\n    public static object? Use(object? given) => Go(new Made());", true)]
    [InlineData("public interface IModels { T Create<T>(); }\n    public static object? Use(object? given) => (given as IModels)?.Create<Shape>();", true)]
    [InlineData("public static object? Use(object? given) => given is null ? null : System.Text.Json.JsonSerializer.Deserialize<Shape>(\"\");", true)]
    [InlineData("public static object? Use(object? given) => given is null ? null : System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, Shape[]>>(\"\");", true)]
    [InlineData("private static T? Read<T>(string text) => System.Text.Json.JsonSerializer.Deserialize<T>(text);\n    public static object? Use(object? given) => given is null ? null : Read<System.Collections.Generic.List<Shape>>(\"\");", true)]
    [InlineData("public static object? Use(object? given) => given is null ? null : System.Text.Json.JsonSerializer.Deserialize(\"\", typeof(Shape));", true)]
    [InlineData("public static object? Use(object? given) => (given as System.Net.Http.HttpContent) is { } content ? System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<System.Collections.Generic.List<Shape>>(content) : null;", true)]
    [InlineData("public static object? Use(object? given) => System.Text.Json.JsonSerializer.Serialize<Shape?>(null);", false)]
    [InlineData("public static object? Use(object? given) => System.Activator.CreateInstance(given is null ? typeof(Shape) : typeof(object));", true)]
    [InlineData("public static object? Use(object? given) => System.Activator.CreateInstance(given switch { null => typeof(Shape), _ => typeof(object) });", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.ServiceFilter(typeof(Shape))] public static object? Use(object? given) => given;", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.ServiceFilter<Shape>] public static object? Use(object? given) => given;", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.TypeFilter(typeof(Shape))] public static object? Use(object? given) => given;", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.TypeFilter<Shape>] public static object? Use(object? given) => given;", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.ModelBinder(typeof(Shape))] public static object? Use(object? given) => given;", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.ModelBinder(BinderType = typeof(Shape))] public static object? Use(object? given) => given;", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.ModelBinder<Shape>] public static object? Use(object? given) => given;", true)]
    [InlineData("public static object? Use(object? given) => Moq.Mock.Of<System.Collections.Generic.IList<Shape>>();", false)]
    [InlineData("public static object? Use(object? given) => System.Threading.Tasks.Task.FromException<Shape>(new System.Exception());", false)]
    [InlineData("public static object? Use(object? given) => System.Threading.Tasks.ValueTask.FromCanceled<Shape>(new System.Threading.CancellationToken(true));", false)]
    [InlineData("public interface IBus { System.Threading.Tasks.Task Publish<T>(T one); }\n    public static object? Use(object? given) => given is Shape one ? (given as IBus)?.Publish(one) : null;", false)]
    [InlineData("public static object? Use(object? given) => (given as NSubstitute.Core.CallInfo)?.Arg<Shape>();", false)]
    [InlineData("public static object? Use(object? given) => (given as Microsoft.AspNetCore.Http.Features.IFeatureCollection)?.Get<Shape>();", false)]
    [InlineData("public static object? Use(object? given) => Polly.Policy.Handle<Shape>(one => one.Message.Length > 0);", false)]
    [InlineData("public static object? Use(object? given) => Moq.Match.Create<Shape>(one => one.Message.Length > 0);", false)]
    [InlineData("public static object? Use(object? given) => (given as AutoMapper.IMapperBase)?.Map<System.Collections.Generic.List<Shape>>(given!);", true)]
    [InlineData("public static object? Use(object? given) => new Moq.MockRepository().Create<Shape>();", true)]
    [InlineData("public static object? Use(object? given) => new Microsoft.AspNetCore.Mvc.Filters.FilterCollection().Add<Shape>();", true)]
    [InlineData("public static object? Use(object? given) => new Microsoft.AspNetCore.Mvc.Filters.FilterCollection().Add(typeof(Shape));", true)]
    [InlineData("[Microsoft.AspNetCore.Mvc.MiddlewareFilter(typeof(Shape))] public static object? Use(object? given) => given;", true)]
    [InlineData("[Newtonsoft.Json.JsonProperty(ItemConverterType = typeof(Shape))] public static object? Use(object? given) => given;", true)]
    [InlineData("public static object? Use(object? given) => Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.List<Shape>>(\"\");", true)]
    [InlineData("public static object? Use(object? given) => given is null ? null : System.Text.Json.JsonSerializer.Deserialize(\"\", typeof(System.Collections.Generic.List<Shape>));", true)]
    [InlineData("public static object? Use(object? given) => (given as Newtonsoft.Json.Linq.JToken)?.ToObject<System.Collections.Generic.List<Shape>>();", true)]
    [InlineData("public static object? Use(object? given) => (given as YamlDotNet.Serialization.IDeserializer)?.Deserialize<System.Collections.Generic.List<Shape>>(\"\");", true)]
    [InlineData("public static object? Use(object? given) => new YamlDotNet.Serialization.Deserializer().Deserialize<System.Collections.Generic.List<Shape>>(\"\");", true)]
    [InlineData("public static object? Use(object? given) => new YamlDotNet.Serialization.Deserializer().Deserialize(\"\", typeof(Shape));", true)]
    [InlineData("public static object? Use(object? given) => Moq.Mock.Of<Shape>();", true)]
    [InlineData("public static object? Use(object? given) => new Moq.Mock<Shape>();", true)]
    [InlineData("public static object? Use(object? given) => Moq.It.IsAny<Shape>();", false)]
    [InlineData("public static object? Use(object? given) => Moq.It.Is<Shape>(one => one != null);", false)]
    [InlineData("public static object? Use(object? given) => new Shape[0];", false)]
    [InlineData("public static object? Use(object? given) => default(Shape);", false)]
    [InlineData("private static class Kept<T> { public static T Go() => System.Activator.CreateInstance<T>(); }\n    public static object? Use(object? given) => Kept<Shape>.Go();", true)]
    [InlineData("private sealed class Kept<T> { public T Held = System.Activator.CreateInstance<T>(); }\n    public static object? Use(object? given) => new Kept<Shape>();", true)]
    [InlineData("private sealed class Kept<T> { public T Held = System.Activator.CreateInstance<T>(); }\n    public static object? Use(object? given) => given as Kept<Shape>;", false)]
    public void CodeThatNamesAType_MakesAValueOfItOnlyWhereWhatItIsGivenToSaysSo(string use, bool makes)
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", $"public class Shape : System.Exception\n{{\n    static Shape() {{ }}\n    public Shape(int sides) {{ }}\n    public Shape() : this(0) {{ }}\n    public static int Sides => 1;\n    public static int Count() => 2;\n    public static class Inner {{ public static object? None => null; }}\n}}\n\npublic static class Uses\n{{\n    {use}\n}}\n"),
            ("tests/ShapeTests.cs", "using Xunit;\npublic class ShapeTests { [Fact] public void Made() => new Shape(1); [Fact] public void Used() => Uses.Use(null); }\n"));

        Assert.Equal(
            makes ? ["csharp:/Tree/ShapeTests.Made()", "csharp:/Tree/ShapeTests.Used()"] : ["csharp:/Tree/ShapeTests.Made()"],
            AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Shape.Shape(int)").Tests));
    }

    /// <summary>
    /// The copy constructor the compiler makes for a record runs its base's, at any depth, though no code holds that call: a
    /// change of the one a base writes reaches the test that copies a record built on it, and not one that only makes it.
    /// </summary>
    [Fact]
    public void AWithOfARecordBuiltOnAnother_RunsTheCopyConstructorTheNearestBaseWrites()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", """
                public record Shape
                {
                    public Shape() { }

                    protected Shape(Shape other) { Copies.Copied(); }

                    public int Sides { get; init; }
                }

                public record Ring : Shape;

                public sealed record Disc : Ring;

                public static class Copies { public static void Copied() { } }

                """),
            ("tests/ShapeTests.cs", """
                using Xunit;
                public class ShapeTests
                {
                    [Fact] public void Rings() { var grown = new Ring() with { Sides = 2 }; }
                    [Fact] public void Discs() { var grown = new Disc() with { Sides = 2 }; }
                    [Fact] public void Made() => new Disc();
                }
                """));

        Assert.All(
            (string[])["csharp:/Tree/Shape.Shape(Shape)", "csharp:/Tree/Copies.Copied()"],
            changed => Assert.Equal(["csharp:/Tree/ShapeTests.Discs()", "csharp:/Tree/ShapeTests.Rings()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests)));
    }

    /// <summary>
    /// Code that calls a copy constructor the compiler makes for a record - a written one's <c>base(...)</c>, a <c>new</c> of it
    /// in its own record's code - runs the one the nearest base writes, which the one its compiler makes runs though no code
    /// holds that call: a change of it reaches the test that copies a record built on it by either, and not one that only makes
    /// one. Red where that call, or that <c>new</c>, is read as running nothing the base writes (<c>CSharpBinder.CopiedBy</c>).
    /// </summary>
    [Fact]
    public void ACallOrANewOfACopyConstructorItsCompilerMakes_RunsTheOneTheNearestBaseWrites()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", """
                public record Shape
                {
                    public Shape() { }

                    protected Shape(Shape other) { Copies.Copied(); }

                    public int Sides { get; init; }
                }

                public record Ring : Shape
                {
                    public Ring Twin() => new Ring(this);
                }

                public sealed record Disc : Ring
                {
                    public Disc() { }

                    private Disc(Disc other) : base(other) { }
                }

                public static class Copies { public static void Copied() { } }

                """),
            ("tests/ShapeTests.cs", """
                using Xunit;
                public class ShapeTests
                {
                    [Fact] public void Discs() { var grown = new Disc() with { Sides = 2 }; }
                    [Fact] public void Twins() => new Ring().Twin();
                    [Fact] public void Made() => new Ring();
                }
                """));

        Assert.All(
            (string[])["csharp:/Tree/Shape.Shape(Shape)", "csharp:/Tree/Copies.Copied()"],
            changed => Assert.Equal(["csharp:/Tree/ShapeTests.Discs()", "csharp:/Tree/ShapeTests.Twins()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests)));
    }

    /// <summary>
    /// A <c>with</c> in code a generator wrote runs the copy constructor of its record too: one the record writes, and, of a
    /// record whose own its compiler makes, the one its base writes - so written code that calls that code reaches it, and no
    /// other constructor. Red where such code's <c>with</c> is read as running nothing, or the one its compiler makes as
    /// running no other.
    /// </summary>
    [Theory]
    [InlineData("Shape")]
    [InlineData("Ring")]
    public void AWithInGeneratedCode_RunsTheCopyConstructorCodeWrites(string record)
    {
        using var temp = new TempDirectory();

        var (built, files) = CSharpTrees.Owning(
            temp.Combine("tree"),
            [("Made.g.cs", $"public static class Made {{ public static {record} Grow({record} one) => one with {{ Sides = 2 }}; }}\n")],
            ("Shapes.cs", "public record Shape\n{\n    public Shape() { }\n\n    protected Shape(Shape other) { }\n\n    public int Sides { get; init; }\n}\n\npublic record Ring : Shape;\n"),
            ("Use.cs", $"public static class Use {{ public static {record} Run({record} one) => Made.Grow(one); }}\n"))();

        var targets = CSharpTrees.Reached([built], files["Use.cs"], $"csharp:/Tree/Use.Run({record})", "Grow");
        Assert.Contains("csharp:/Tree/Shape.Shape(Shape)", targets);
        Assert.DoesNotContain("csharp:/Tree/Shape.Shape()", targets);
    }

    /// <summary>
    /// A written member that answers a member of an interface only generated code declares, or overrides a member of a class
    /// only generated code declares, is joined to a call of that member by the one id both name it by, whichever file each is
    /// bound in: the call is bound to it, and the answer's file says the edge from it - the type's dispatch, the interface
    /// named by the base list of the type's generated part or of its written one, or the override's own reference; of a
    /// generic one, through whatever type it is built with, the id the member its definition declares; a virtual member, an
    /// interface's member with a body of its own too. Red where the call is bound to anything else - an answer frozen into the
    /// caller's file - or the answer's file says no edge from the id.
    /// </summary>
    /// <param name="made">What a generator wrote.</param>
    /// <param name="client">The written part of the type that answers.</param>
    /// <param name="asked">The type the call is made through.</param>
    /// <param name="generated">The id its compiler gives the member a call through it is bound to.</param>
    /// <param name="joined">How the answer's file joins it: its edge's kind, or its reference's.</param>
    /// <param name="answer">The written member the call reaches.</param>
    [Theory]
    [InlineData("public interface IGo { int Go(); }\npublic partial class Client : IGo { }\n", "public partial class Client { public int Go() => 1; }\n", "IGo", "M:IGo.Go", CodeEdgeKinds.Dispatches, "csharp:/Tree/Client.Go()")]
    [InlineData("public interface IGo { int Go(); }\n", "public partial class Client : IGo { public int Go() => 1; }\n", "IGo", "M:IGo.Go", CodeEdgeKinds.Dispatches, "csharp:/Tree/Client.Go()")]
    [InlineData("public abstract class Goer { public abstract int Go(); }\n", "public class Client : Goer { public override int Go() => 1; }\n", "Goer", "M:Goer.Go", CodeEdgeKinds.Overrides, "csharp:/Tree/Client.Go()")]
    [InlineData("public interface IGo<T> { T Go(); }\n", "public class Client : IGo<int> { public int Go() => 1; }\n", "IGo<int>", "M:IGo`1.Go", CodeEdgeKinds.Dispatches, "csharp:/Tree/Client.Go()")]
    [InlineData("public interface IGo<T> { T Go(); }\n", "public class Client<T> : IGo<T> { public T Go() => default!; }\n", "IGo<int>", "M:IGo`1.Go", CodeEdgeKinds.Dispatches, "csharp:/Tree/Client`1.Go()")]
    [InlineData("public abstract class Goer<T> { public abstract T Go(); }\n", "public class Client : Goer<int> { public override int Go() => 1; }\n", "Goer<int>", "M:Goer`1.Go", CodeEdgeKinds.Overrides, "csharp:/Tree/Client.Go()")]
    [InlineData("public class Goer { public virtual int Go() => 0; }\n", "public class Client : Goer { public override int Go() => 1; }\n", "Goer", "M:Goer.Go", CodeEdgeKinds.Overrides, "csharp:/Tree/Client.Go()")]
    [InlineData("public interface IGo { int Go() => 0; }\n", "public class Client : IGo { public int Go() => 1; }\n", "IGo", "M:IGo.Go", CodeEdgeKinds.Dispatches, "csharp:/Tree/Client.Go()")]
    public void AWrittenAnswerOfAMemberOnlyGeneratedCodeDeclares_IsJoinedToACallOfThatMemberByTheIdBothNameItBy(string made, string client, string asked, string generated, string joined, string answer)
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            [("Made.g.cs", made)],
            ("Client.cs", client),
            ("Use.cs", $"public static class Use {{ public static int Run({asked} one) => one.Go(); }}\n"))();
        var id = CodeGraphGeneratedMember.Of("Tree", generated);

        Assert.Equal([id], CSharpTrees.Targets(bound["Use.cs"], $"csharp:/Tree/Use.Run({asked})", "Go"));
        Assert.Equal([$"{joined} {answer}"], CSharpTrees.Joined(bound["Client.cs"], id));
    }

    /// <summary>
    /// A member only generated code declares that answers or overrides another such member is named by its own id: a call
    /// from the id of the one it answers to it - said by the project's own code where the type that answers is generated
    /// too, by the written type's file where only the member is, its base's -, and a call from it to each of what its code
    /// reaches, said by the project's own code, so a call bound to the id reaches it, whichever file the call is in, the
    /// project's own code's among them. Red where such an answer is said from nothing, said as a dispatch, said as what its
    /// code reaches from the id it answers, or not kept by the project's own code, or where the project's own code's call
    /// of the member is bound to none, or the project is said to reach what such a member names in its place.
    /// </summary>
    [Fact]
    public void AGeneratedAnswerOfAGeneratedMember_IsSaidAsWhatACallOfItsIdRuns_ByWhicheverCodeDeclaresTheType()
    {
        using var temp = new TempDirectory();
        var id = CodeGraphGeneratedMember.Of("Tree", "M:IGo.Go");

        var (built, files) = CSharpTrees.Owning(
            temp.Combine("tree"),
            [("Made.g.cs", "public interface IGo { int Go(); }\npublic sealed class Made : IGo { public int Go() => Core.Do(); }\npublic class Base { public int Go() => Core.More(); }\n"
                + "public abstract class Goer { public abstract int Go(); }\npublic class Gone : Goer { public override int Go() => Core.Do(); }\npublic static class Door { public static int Open(IGo one) => one.Go(); }\n")],
            ("Core.cs", "public static class Core { public static int Do() => 1; public static int More() => 2; }\n"),
            ("Client.cs", "public sealed class Client : Base, IGo { }\n"),
            ("Use.cs", "public static class Use { public static int Run(IGo one) => one.Go(); }\n"))();

        Assert.Equal([id], CSharpTrees.Targets(files["Use.cs"], "csharp:/Tree/Use.Run(IGo)", "Go"));
        var (goer, gone) = (CodeGraphGeneratedMember.Of("Tree", "M:Goer.Go"), CodeGraphGeneratedMember.Of("Tree", "M:Gone.Go"));
        var (made, based, open) = (CodeGraphGeneratedMember.Of("Tree", "M:Made.Go"), CodeGraphGeneratedMember.Of("Tree", "M:Base.Go"), CodeGraphGeneratedMember.Of("Tree", "M:Door.Open(IGo)"));
        Assert.Equal(
            new[]
            {
                $"{id} {CodeEdgeKinds.Calls} {made}", $"{made} {CodeEdgeKinds.Calls} csharp:/Tree/Core.Do()",
                $"{goer} {CodeEdgeKinds.Calls} {gone}", $"{gone} {CodeEdgeKinds.Calls} csharp:/Tree/Core.Do()",
                $"{based} {CodeEdgeKinds.Calls} csharp:/Tree/Core.More()", $"{open} {CodeEdgeKinds.Calls} {id}",

                // No type of them leads anywhere: each member is run by what names it, or a call of what it answers for.
            }.Order(StringComparer.Ordinal),
            (built.Edges ?? []).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
        Assert.Empty(built.Reaches);
        Assert.Equal([$"{CodeEdgeKinds.Calls} {based}"], CSharpTrees.Joined(files["Client.cs"], id));
    }

    /// <summary>
    /// A written answer of a member only generated code declares whose own code reaches a written member is said from that
    /// member's id alone: the answer's file says the one edge from the id, never one from each of what the asked member's
    /// code reaches, which no call of it comes to through the answer - while a call of the member, which runs that code where
    /// a type does not answer it, is bound to what the code reaches and to the id. Red where an answer is said from what the
    /// asked member reaches - a written node made to raise what it never runs.
    /// </summary>
    [Fact]
    public void AWrittenAnswerOfAGeneratedMemberWhoseCodeReachesAWrittenOne_IsSaidFromItsIdAlone()
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            [("Made.g.cs", "public interface IGo { int Go() => Core.More(); }\n")],
            ("Core.cs", "public static class Core { public static int More() => 2; }\n"),
            ("Client.cs", "public class Client : IGo { public int Go() => 1; }\n"),
            ("Use.cs", "public static class Use { public static int Run(IGo one) => one.Go(); }\n"))();
        var id = CodeGraphGeneratedMember.Of("Tree", "M:IGo.Go");

        Assert.Equal([id], CSharpTrees.Targets(bound["Use.cs"], "csharp:/Tree/Use.Run(IGo)", "Go"));
        Assert.Equal(
            [$"{id} {CodeEdgeKinds.Dispatches} csharp:/Tree/Client.Go()"],
            (bound["Client.cs"].Edges ?? []).Select(edge => $"{edge.From} {edge.Kind} {edge.To}"));
    }

    /// <summary>
    /// A written override of a member only generated code declares whose own code reaches a written member is bound, by its
    /// own reference, to that member's id alone - the node every call of it names, which joins the call to the override -
    /// never to what the overridden code reaches, which the override never runs: so what overrides or is overridden by the
    /// written member stays what the compiler says. Red where the override's reference is bound to what the member it
    /// overrides reaches too - an edge saying the override overrides a member it never names.
    /// </summary>
    [Fact]
    public void AWrittenOverrideOfAGeneratedMemberWhoseCodeReachesAWrittenOne_IsBoundToItsIdAlone()
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            [("Made.g.cs", "public class Goer { public virtual int Go() => Core.More(); }\n")],
            ("Core.cs", "public static class Core { public static int More() => 2; }\n"),
            ("Client.cs", "public class Client : Goer { public override int Go() => 1; }\n"),
            ("Use.cs", "public static class Use { public static int Run(Goer one) => one.Go(); }\n"))();
        var id = CodeGraphGeneratedMember.Of("Tree", "M:Goer.Go");

        Assert.Equal([id], CSharpTrees.Targets(bound["Use.cs"], "csharp:/Tree/Use.Run(Goer)", "Go"));
        Assert.Equal(
            [$"{CodeEdgeKinds.Overrides} [{id}]"],
            bound["Client.cs"].References.Where(reference => reference.From.Whole() == "csharp:/Tree/Client.Go()")
                .Select(reference => $"{reference.Kind} [{string.Join(", ", reference.Targets ?? [])}]"));
        Assert.DoesNotContain(bound["Client.cs"].Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unplaced);
    }

    /// <summary>
    /// A written answer of a property only generated code declares is said from the property's id, which a use of it names -
    /// its accessors' too, never an id of an accessor, which no use names: so a read of the property reaches what answers it.
    /// Red where an accessor that answers is said from an id of its own, a node no use of the property joins.
    /// </summary>
    [Fact]
    public void AWrittenAnswerOfAGeneratedProperty_IsSaidFromThePropertysId_ThatAReadOfItNames()
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            [("Made.g.cs", "public interface IGo { int Sides { get; } }\n")],
            ("Client.cs", "public class Client : IGo { public int Sides => 1; }\n"),
            ("Use.cs", "public static class Use { public static int Run(IGo one) => one.Sides; }\n"))();
        var id = CodeGraphGeneratedMember.Of("Tree", "P:IGo.Sides");

        Assert.Equal([id], CSharpTrees.Targets(bound["Use.cs"], "csharp:/Tree/Use.Run(IGo)", "Sides"));
        Assert.Equal([id], (bound["Client.cs"].Edges ?? []).Select(edge => edge.From).Distinct(StringComparer.Ordinal));
        Assert.Contains($"{CodeEdgeKinds.Dispatches} csharp:/Tree/Client.Sides", CSharpTrees.Joined(bound["Client.cs"], id));
    }

    /// <summary>
    /// A member the compiler makes of a record only generated code declares that a call of may come to another member - its
    /// <c>ToString</c>, its <c>Equals</c> - is named by its id as a member such code writes is: a call of it through the
    /// generated record is bound to the id, and a written override of it in a record built on that one is joined to it by its
    /// own reference, so a change of the override reaches the call. Red where such a call is bound to what the generated
    /// record reaches alone, which no written override is joined to.
    /// </summary>
    [Fact]
    public void AMemberTheCompilerMakesOfAGeneratedRecord_IsJoinedToAWrittenOverrideOfIt_ByItsId()
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            [("Made.g.cs", "public record Made(int Sides);\n")],
            ("Ring.cs", "public record Ring() : Made(1)\n{\n    public override string ToString() => Core.Show();\n}\n"),
            ("Core.cs", "public static class Core { public static string Show() => \"\"; }\n"),
            ("Use.cs", "public static class Use { public static string Run(Made one) => one.ToString(); }\n"))();
        var id = CodeGraphGeneratedMember.Of("Tree", "M:Made.ToString");

        Assert.Equal([id], CSharpTrees.Targets(bound["Use.cs"], "csharp:/Tree/Use.Run(Made)", "ToString"));
        Assert.Equal([$"{CodeEdgeKinds.Overrides} csharp:/Tree/Ring.ToString()"], CSharpTrees.Joined(bound["Ring.cs"], id));
    }

    /// <summary>
    /// A written answer of a member only generated code declares that a sync by paths adds - a fake of a generated interface
    /// in a test project - joins the calls of that member linked before, which that sync binds none of again: a change of the
    /// answer reaches the tests that call through the interface on a value of its type, as a sync of the whole tree finds,
    /// and a change of another project's answer - one no test makes a value of - reaches none; the member is a node of the
    /// kind generated, in no file, named by its compiler's id. Red where what a call of the member reaches is frozen into the
    /// caller's file, which a sync by paths does not bind again, or a walk does not go through the member's node.
    /// </summary>
    [Fact]
    public void AWrittenAnswerOfAGeneratedMemberASyncByPathsAdds_JoinsTheCallsLinkedBefore_AsAWholeSyncFinds()
    {
        var library = new MsbuildProject().Text;
        (string Path, string Text)[] before =
        [
            ("src/Lib/Lib.csproj", library),
            ("src/Lib/IGreeter.g.cs", "// <auto-generated/>\nnamespace Lib;\n\npublic interface IGreeter { string Say(); }\n"),
            ("src/App/App.csproj", new MsbuildProject { References = ["../Lib/Lib.csproj"] }.Text),
            ("src/App/Use.cs", "namespace App;\n\npublic static class Use { public static string Run(Lib.IGreeter greeter) => greeter.Say(); }\n"),
            ("src/Server/Server.csproj", new MsbuildProject { References = ["../Lib/Lib.csproj"] }.Text),
            ("src/Server/Greeter.cs", "namespace Server;\n\npublic sealed class Greeter : Lib.IGreeter { public string Say() => \"hello\"; }\n"),
            ("tests/App.Tests/App.Tests.csproj", new MsbuildProject { References = ["../../src/App/App.csproj", "../../src/Lib/Lib.csproj"], Packages = ["xunit.v3"] }.Text),
            ("tests/App.Tests/UseTests.cs", "public class UseTests { [Fact] public void Runs() { } [Fact] public void Other() { } }\n"),
        ];
        (string Path, string Text)[] added =
        [
            ("tests/App.Tests/FakeGreeter.cs", "public sealed class FakeGreeter : Lib.IGreeter { public string Say() => \"fake\"; }\n"),
            ("tests/App.Tests/UseTests.cs", "public class UseTests { [Fact] public void Runs() => App.Use.Run(new FakeGreeter()); [Fact] public void Other() { } }\n"),
        ];
        var whole = AffectedTree.BoundByProjects([.. before.Where(file => !added.Any(one => one.Path == file.Path)), .. added]);
        var byPaths = AffectedTree.BoundByProjects(before).BoundByPaths(byProjects: true, added);

        Assert.All(
            (AffectedTree[])[whole, byPaths],
            tree =>
            {
                Assert.Equal(["csharp:/App.Tests/UseTests.Runs()"], AffectedTree.Named(tree.Affected("tests/App.Tests/FakeGreeter.cs", "csharp:/App.Tests/FakeGreeter.Say()").Tests));
                Assert.Empty(tree.Affected("src/Server/Greeter.cs", "csharp:/Server/Server.Greeter.Say()").Tests);

                var card = tree.Queries.Card(CodeGraphGeneratedMember.Of("Lib", "M:Lib.IGreeter.Say"));
                Assert.Equal((CodeNodeKinds.Generated, "M:Lib.IGreeter.Say", string.Empty, true), (card.Kind, card.Name, card.Path, card.Generated));
            });
    }

    /// <summary>
    /// Many calls of a member of an interface only generated code declares, and many written members that answer it, are
    /// bound in work linear in the calls and the answers: each call is bound to the member's one id and each answer's type
    /// says one edge from it, never each call bound to every answer. Red where a call reaches each answer itself.
    /// </summary>
    [Fact]
    public void ManyCallsAndManyAnswersOfAGeneratedMember_AreBoundInWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;
        var id = CodeGraphGeneratedMember.Of("Tree", "M:IGo.Go");

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Binding(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", "public interface IGo { int Go(); }\n")],
                    ("Client.cs", CSharpTrees.Each(size, at => $"public sealed class Client{at} : IGo {{ public int Go() => {at}; }}\n")),
                    ("Use.cs", CSharpTrees.Each(size, at => $"public static class Use{at} {{ public static int Run(IGo one) => one.Go(); }}\n")));
                return () => bound = bind();
            },
            10,
            "binding many calls and many answers of a generated member");

        Assert.All(Enumerable.Range(0, 30), at => Assert.Equal([id], CSharpTrees.Targets(bound!["Use.cs"], $"csharp:/Tree/Use{at}.Run(IGo)", "Go")));
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"{CodeEdgeKinds.Dispatches} csharp:/Tree/Client{at}.Go()").Order(StringComparer.Ordinal),
            CSharpTrees.Joined(bound!["Client.cs"], id).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What each type answers of an interface is told at the type whose base list names the interface, never again at each
    /// type built on it, which the compiler maps it for as its base does: so many types built on one that answers an interface
    /// of many members - one only generated code declares, a call through which is bound to its member's id - are bound in
    /// work linear in them and its members, each answer said once from that id. Red where each type's walk goes over every
    /// interface it inherits, or says an answer once for each type built on its own.
    /// </summary>
    [Fact]
    public void ManyTypesBuiltOnOneThatAnswersAnInterfaceOfManyMembers_AreBoundInWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Owning(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", "public interface IEntity\n{\n" + CSharpTrees.Each(size, at => $"    int A{at}();\n") + "}\n\npublic static class Made\n{\n    public static int Run(IEntity one) => one.A0();\n}\n")],
                    ("Entity.cs", "public class EntityBase : IEntity\n{\n" + CSharpTrees.Each(size, at => $"    public int A{at}() => {at};\n") + "}\n\n" + CSharpTrees.Each(size, at => $"public sealed class Entity{at} : EntityBase {{ }}\n")),
                    ("Use.cs", "public static class Use { public static int Run() => Made.Run(new Entity0()); }\n"));
                return () => bound = bind();
            },
            10,
            "binding many types built on one that answers an interface of many members");

        var first = CodeGraphGeneratedMember.Of("Tree", "M:IEntity.A0");
        var (built, files) = bound!.Value;
        Assert.Contains(first, CSharpTrees.Led([built], CSharpTrees.Targets(files["Use.cs"], "csharp:/Tree/Use.Run()", "Run")));
        Assert.Equal([$"{CodeEdgeKinds.Dispatches} csharp:/Tree/EntityBase.A0()"], CSharpTrees.Joined(files["Entity.cs"], first));
    }

    /// <summary>
    /// Many types that list an interface again over a base only generated code declares, whose member answers it and reaches
    /// many members, are bound in work linear in the types and what the answer reaches: the answer is named by its own id,
    /// each type says one edge to it from what asks it, beside the one to the constructor its own chains to, and what it reaches is said from its id once, by the project's own
    /// code - of an interface only generated code declares and of a written one alike. Red where each type says what the
    /// answer reaches again.
    /// </summary>
    /// <param name="generated">Whether only generated code declares the interface too.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManyTypesThatAGeneratedMemberAnswersFor_AreBoundInWorkLinearInThemAndWhatItReaches(bool generated)
    {
        using var temp = new TempDirectory();
        (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;
        const string Face = "public interface IGo { int Go(); }\n";

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Owning(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", (generated ? Face : string.Empty) + "public class Base\n{\n    public int Go()\n    {\n" + CSharpTrees.Each(size, at => $"        Core.A{at}();\n") + "        return 0;\n    }\n}\n")],
                    ("Face.cs", generated ? "public static class Face { }\n" : Face),
                    ("Core.cs", "public static class Core\n{\n" + CSharpTrees.Each(size, at => $"    public static void A{at}() {{ }}\n") + "}\n"),
                    ("Client.cs", CSharpTrees.Each(size, at => $"public sealed class Client{at} : Base, IGo {{ }}\n")));
                return () => bound = bind();
            },
            10,
            "binding many types a generated member that reaches many answers for");

        var (built, files) = bound!.Value;
        var (asked, answer) = (generated ? CodeGraphGeneratedMember.Of("Tree", "M:IGo.Go") : "csharp:/Tree/IGo.Go()", CodeGraphGeneratedMember.Of("Tree", "M:Base.Go"));

        // Beside the answer, the constructor its compiler makes of each type chains to the base's.
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Tree/Client{at} {CodeEdgeKinds.Calls} {CodeGraphGeneratedMember.Of("Tree", "M:Base.#ctor")}").Append($"{asked} {CodeEdgeKinds.Calls} {answer}").Order(StringComparer.Ordinal),
            (files["Client.cs"].Edges ?? []).Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"{CodeEdgeKinds.Calls} csharp:/Tree/Core.A{at}()").Order(StringComparer.Ordinal),
            (built.Edges ?? []).Where(edge => edge.From == answer).Select(edge => $"{edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member only generated code declares that answers another for a type of a project built for two target frameworks
    /// is said as each build compiles its code: what a call of its id runs is what either build's code reaches, so a change
    /// only the second build's code reaches still reaches a call through what it answers. Red where only the reach of the
    /// build bound first is said.
    /// </summary>
    [Fact]
    public void AGeneratedAnswerOfAProjectOfTwoBuilds_IsSaidAsEachBuildCompilesIt()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var project = Path.Combine(root, "Tree", "Tree.csproj");
        var made = temp.Combine("generated", "Made.g.cs");
        temp.WriteFile(made, "public class Base\n{\n    public int Go()\n    {\n        Core.A();\n#if SECOND\n        Core.B();\n#endif\n        return 0;\n    }\n}\n");
        temp.WriteFile(Path.Combine(root, "Tree", "Core.cs"), "public static class Core { public static void A() { } public static void B() { } }\n");
        temp.WriteFile(Path.Combine(root, "Tree", "Client.cs"), "public interface IGo { int Go(); }\npublic sealed class Client : Base, IGo { }\n");
        var builds = CSharpTrees.Project(project, [CSharpTrees.Library("net8.0", "Core.cs", "Client.cs"), CSharpTrees.Library("net10.0", "/define:SECOND", "Core.cs", "Client.cs")]);
        IReadOnlyList<CSharpProjectSources> projects = [builds with { Generated = [new CSharpGenerated([made], null), new CSharpGenerated([made], null)] }];

        var built = CSharpTrees.Owning(root, projects, null, "Tree/Core.cs", "Tree/Client.cs")[project];

        var answer = CodeGraphGeneratedMember.Of("Tree", "M:Base.Go");
        Assert.Equal(
            [$"{CodeEdgeKinds.Calls} csharp:/Tree/Core.A()", $"{CodeEdgeKinds.Calls} csharp:/Tree/Core.B()"],
            (built.Edges ?? []).Where(edge => edge.From == answer).Select(edge => $"{edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member another project's generated code declares that many projects' types map as the answer of an interface, and
    /// whose code reaches many members, is bound in work linear in the projects and what it reaches: each mapping project's
    /// file says one edge to its id, beside the one to the constructor its type's chains to, and what it reaches is said from the id once, by the own code of the project that
    /// declares it - which says it of a member a type of another project may map though none of its own maps it, so it holds
    /// where that project is not bound again. Red where each mapping project says what the answer reaches again.
    /// </summary>
    [Fact]
    public void ManyProjectsThatMapAnotherProjectsGeneratedMember_AreBoundInWorkLinearInThemAndWhatItReaches()
    {
        using var temp = new TempDirectory();
        (IReadOnlyDictionary<string, ExtractBuilt> Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;
        string? declares = null;

        LinearWork.Holds(
            size =>
            {
                var root = temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var lib = declares = Path.Combine(root, "Lib", "Lib.csproj");
                var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
                var made = temp.Combine("generated", size.ToString(System.Globalization.CultureInfo.InvariantCulture), "Made.g.cs");
                temp.WriteFile(made, "public class Base\n{\n    public int Go()\n    {\n" + CSharpTrees.Each(size, at => $"        Core.A{at}();\n") + "        return 0;\n    }\n}\n");
                temp.WriteFile(Path.Combine(root, "Lib", "Core.cs"), "public interface IGo { int Go(); }\n\npublic static class Core\n{\n" + CSharpTrees.Each(size, at => $"    public static void A{at}() {{ }}\n") + "}\n");
                List<CSharpProjectSources> projects = [CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Core.cs") with { Outputs = [libOut] }], made)];

                for (var at = 0; at < size; at++)
                {
                    var app = Path.Combine(root, $"App{at}", $"App{at}.csproj");
                    temp.WriteFile(Path.Combine(root, $"App{at}", "Client.cs"), $"public sealed class Client{at} : Base, IGo {{ }}\n");
                    projects.Add(CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Client.cs") with { References = [new CSharpReference(libOut, lib)] }]));
                }

                var bind = CSharpTrees.OwningEach(root, projects, ["Lib/Core.cs", .. Enumerable.Range(0, size).Select(at => $"App{at}/Client.cs")]);
                return () => bound = bind();
            },
            10,
            "binding many projects that map another project's generated member");

        var (built, files) = bound!.Value;
        var answer = CodeGraphGeneratedMember.Of("Lib", "M:Base.Go");
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"{CodeEdgeKinds.Calls} csharp:/Lib/Core.A{at}()").Order(StringComparer.Ordinal),
            (built[declares!].Edges ?? []).Where(edge => edge.From == answer).Select(edge => $"{edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
        Assert.Equal([declares], built.Where(project => project.Value.Edges is not null).Select(project => project.Key));
        Assert.Equal(
            [$"csharp:/App0/Client0 {CodeEdgeKinds.Calls} {CodeGraphGeneratedMember.Of("Lib", "M:Base.#ctor")}", $"csharp:/Lib/IGo.Go() {CodeEdgeKinds.Calls} {answer}"],
            (files["App0/Client.cs"].Edges ?? []).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the code of each declaration only generated code declares names is said from its id by its own project's code,
    /// whatever it is and whoever may see it - a method, a property, an event, an operator, a conversion, a constructor, an
    /// initializer - of a class sealed, static, private, private protected or its file's alone, or of an interface - for a
    /// reference to it, in whichever project, holds its id alone; one its file keeps to itself is named with that file, so two of
    /// one name in two files are two. Red where one kind of declaration, or one no other project sees, is left unsaid.
    /// </summary>
    /// <param name="made">What a generator wrote.</param>
    /// <param name="member">The declaration's id in its assembly.</param>
    [Theory]
    [InlineData("public class Base { public int Go() => Core.More(); }\n", "M:Base.Go")]
    [InlineData("public sealed class Base { public int Go() => Core.More(); }\n", "M:Base.Go")]
    [InlineData("public static class Base { public static int Go() => Core.More(); }\n", "M:Base.Go")]
    [InlineData("public class Base { internal int Go() => Core.More(); }\n", "M:Base.Go")]
    [InlineData("public class Outer { private class Base { public int Go() => Core.More(); } }\n", "M:Outer.Base.Go")]
    [InlineData("public class Outer { private protected class Base { public int Go() => Core.More(); } }\n", "M:Outer.Base.Go")]
    [InlineData("file class Base { public int Go() => Core.More(); }\n", "M:Base.Go@Made.g.cs")]
    [InlineData("public interface IGo { int Go() => Core.More(); }\n", "M:IGo.Go")]
    [InlineData("public class Base { public int Sides => Core.More(); }\n", "P:Base.Sides")]
    [InlineData("public class Base { public int Sides { get; } = Core.More(); }\n", "P:Base.Sides")]
    [InlineData("public class Base { public int Sides = Core.More(); }\n", "F:Base.Sides")]
    [InlineData("public class Base { public event System.Action Fired { add => Core.More(); remove { } } }\n", "E:Base.Fired")]
    [InlineData("public class Base { public static int operator +(Base one, Base other) => Core.More(); }\n", "M:Base.op_Addition(Base,Base)")]
    [InlineData("public class Base { public static implicit operator int(Base one) => Core.More(); }\n", "M:Base.op_Implicit(Base)~System.Int32")]
    [InlineData("public class Base { public Base() { Core.More(); } }\n", "M:Base.#ctor")]
    [InlineData("public class Base { static Base() { Core.More(); } }\n", "M:Base.#cctor")]
    public void WhatADeclarationOnlyAGeneratorWroteNames_IsSaidFromItsIdByItsOwnProject_WhoeverMaySeeIt(string made, string member)
    {
        using var temp = new TempDirectory();

        var (built, _) = CSharpTrees.Owning(
            temp.Combine("tree"),
            [("Made.g.cs", made)],
            ("Core.cs", "public static class Core { public static int More() => 2; }\n"))();

        var id = CodeGraphGeneratedMember.Of("Tree", member);
        Assert.Contains($"{CodeEdgeKinds.Calls} csharp:/Tree/Core.More()", (built.Edges ?? []).Where(edge => edge.From == id).Select(edge => $"{edge.Kind} {edge.To}"));
    }

    /// <summary>
    /// A member of a type another project's generated code declares answers for a type of this project that maps it, whatever
    /// member it is - a property, an event with accessors, an operator, a conversion: this project's file says the edge
    /// from what asks it to its id, and what a call through the interface comes to is what the member's code runs. Red where one kind of
    /// member is mapped to no id, or its id says nothing - a change of what it runs lost to every test that calls it through the interface.
    /// </summary>
    /// <param name="face">The interface, written in the project that declares the member.</param>
    /// <param name="made">What a generator wrote there.</param>
    /// <param name="client">The type of this project that maps it.</param>
    /// <param name="member">The member's id in its assembly.</param>
    [Theory]
    [InlineData("public interface IGo { int Sides { get; } }\n", "public class Base { public int Sides => Core.More(); }\n", "public sealed class Client : Base, IGo { }\n", "P:Base.Sides")]
    [InlineData("public interface IGo { event System.Action Fired; }\n", "public class Base { public event System.Action Fired { add => Core.More(); remove { } } }\n", "public sealed class Client : Base, IGo { }\n", "E:Base.Fired")]
    [InlineData("public interface IGo<T> where T : IGo<T> { static abstract int operator +(T one, T other); }\n", "public class Base : IGo<Base> { public static int operator +(Base one, Base other) => Core.More(); }\n", "public sealed class Client : Base, IGo<Base> { }\n", "M:Base.op_Addition(Base,Base)")]
    [InlineData("public interface IGo<T> where T : IGo<T> { static abstract implicit operator int(T one); }\n", "public class Base : IGo<Base> { public static implicit operator int(Base one) => Core.More(); }\n", "public sealed class Client : Base, IGo<Base> { }\n", "M:Base.op_Implicit(Base)~System.Int32")]
    public void AMemberOfAnotherProjectsGeneratedTypeOfAnyKind_AnswersForATypeOfThisOne(string face, string made, string client, string member)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var lib = Path.Combine(root, "Lib", "Lib.csproj");
        var app = Path.Combine(root, "App", "App.csproj");
        var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
        var written = temp.Combine("generated", "Made.g.cs");
        temp.WriteFile(written, made);
        temp.WriteFile(Path.Combine(root, "Lib", "Core.cs"), face + "public static class Core { public static int More() => 2; }\n");
        temp.WriteFile(Path.Combine(root, "App", "Client.cs"), client);

        var (built, files) = CSharpTrees.OwningEach(
            root,
            [
                CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Client.cs") with { References = [new CSharpReference(libOut, lib)] }]),
                CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Core.cs") with { Outputs = [libOut] }], written),
            ],
            "Lib/Core.cs",
            "App/Client.cs")();

        var id = CodeGraphGeneratedMember.Of("Lib", member);
        Assert.DoesNotContain(files["App/Client.cs"].Dynamic, mark => mark.Kind is CodeGraphResolverMarks.InError or CodeGraphResolverMarks.Unplaced);
        var edges = (files["App/Client.cs"].Edges ?? []).DistinctBy(edge => (edge.From, edge.Kind, edge.To)).ToList();

        // Beside the answer, the constructor its compiler makes of the type chains to the base's.
        Assert.Single(edges, edge => edge.From == "csharp:/App/Client" && edge.Kind == CodeEdgeKinds.Calls && edge.To == CodeGraphGeneratedMember.Of("Lib", "M:Base.#ctor"));
        var edge = Assert.Single(edges, edge => edge.From != "csharp:/App/Client");
        Assert.StartsWith("csharp:/Lib/IGo", edge.From, StringComparison.Ordinal);
        Assert.Equal((CodeEdgeKinds.Calls, id), (edge.Kind, edge.To));
        Assert.Contains("csharp:/Lib/Core.More()", CSharpTrees.Led([built[lib]], [id]));
    }

    /// <summary>
    /// A member of a class another project's generated code keeps to the types built on its holder in its own assembly
    /// (<c>private protected</c>) answers for a type of a friend assembly that maps it: that type's file says the edge to the
    /// member's id, and the project that declares the member says what its code reaches from it, though none of its own types
    /// maps it. Red where such a class is taken for one no other assembly may build on, which leaves the id's reach unsaid - a
    /// change of what it reaches lost to every test that calls through the interface.
    /// </summary>
    [Fact]
    public void AGeneratedMemberAFriendAssemblysTypeMaps_HasItsReachSaidByItsOwnProject()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var lib = Path.Combine(root, "Lib", "Lib.csproj");
        var app = Path.Combine(root, "App", "App.csproj");
        var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
        var made = temp.Combine("generated", "Made.g.cs");
        temp.WriteFile(made, "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]\npublic class Outer { private protected class Base { public int Go() => Core.More(); } }\n");
        temp.WriteFile(Path.Combine(root, "Lib", "Core.cs"), "public interface IGo { int Go(); }\npublic static class Core { public static int More() => 2; }\n");
        temp.WriteFile(Path.Combine(root, "App", "Client.cs"), "public class Client : Outer { private protected sealed class Mapped : Base, IGo { } }\n");

        var (built, files) = CSharpTrees.OwningEach(
            root,
            [
                CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Client.cs") with { References = [new CSharpReference(libOut, lib)] }]),
                CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Core.cs") with { Outputs = [libOut] }], made),
            ],
            "Lib/Core.cs",
            "App/Client.cs")();

        var id = CodeGraphGeneratedMember.Of("Lib", "M:Outer.Base.Go");
        Assert.DoesNotContain(files["App/Client.cs"].Dynamic, mark => mark.Kind is CodeGraphResolverMarks.InError or CodeGraphResolverMarks.Unplaced);

        // Beside the answer, the constructor its compiler makes of each type chains to its base's.
        Assert.Equal(
            [
                $"csharp:/App/Client {CodeEdgeKinds.Calls} {CodeGraphGeneratedMember.Of("Lib", "M:Outer.#ctor")}",
                $"csharp:/App/Client.Mapped {CodeEdgeKinds.Calls} {CodeGraphGeneratedMember.Of("Lib", "M:Outer.Base.#ctor")}",
                $"csharp:/Lib/IGo.Go() {CodeEdgeKinds.Calls} {id}",
            ],
            (files["App/Client.cs"].Edges ?? []).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
        Assert.Equal([$"{CodeEdgeKinds.Calls} csharp:/Lib/Core.More()"], (built[lib].Edges ?? []).Where(edge => edge.From == id).Select(edge => $"{edge.Kind} {edge.To}"));
    }

    /// <summary>
    /// A type that lists a chain of interfaces whole - each built on the one before - is bound in work linear in them: each
    /// interface is entered once, through each one's own base list, however many of the others it is built on too, and an
    /// interface tells only what a member of its own answers. Red where each listed interface's walk goes over every one it
    /// is built on again.
    /// </summary>
    [Fact]
    public void ATypeThatListsAChainOfInterfacesWhole_IsBoundInWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Binding(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Faces.cs", "public interface I0 { int A0(); }\n" + CSharpTrees.Each(size - 1, at => $"public interface I{at + 1} : I{at} {{ int A{at + 1}(); }}\n")),
                    ("Chain.cs", $"public sealed class Chain : {string.Join(", ", Enumerable.Range(0, size).Select(at => $"I{at}"))}\n{{\n" + CSharpTrees.Each(size, at => $"    public int A{at}() => {at};\n") + "}\n"));
                return () => bound = bind();
            },
            10,
            "binding a type that lists a chain of interfaces whole");

        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Tree/I{at}.A{at}() {CodeEdgeKinds.Dispatches} csharp:/Tree/Chain.A{at}()").Order(StringComparer.Ordinal),
            (bound!["Chain.cs"].Edges ?? []).Where(edge => edge.Kind == CodeEdgeKinds.Dispatches).Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Many <c>new</c>s of a type of many members only generated code declares, whose constructor its compiler makes, are bound
    /// in work linear in them and its members: whether a constructor is one its compiler makes is told by its kind, and what
    /// making one runs is read once, where it is first reached - each <c>new</c> reaches it, its members' initializer among it.
    /// Red where what making one runs is gathered again at each reference that asks whether a constructor is such a one.
    /// </summary>
    [Fact]
    public void ManyNewsOfAGeneratedTypeOfManyMembers_AreBoundInWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Owning(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", "public class Made\n{\n    public int Held = Core.One();\n" + CSharpTrees.Each(size, at => $"    public int A{at}() => {at};\n") + "}\n")],
                    ("Core.cs", "public static class Core { public static int One() => 1; }\n"),
                    ("Use.cs", "public static class Use\n{\n" + CSharpTrees.Each(size, at => $"    public static object M{at}() => new Made();\n") + "}\n"));
                return () => bound = bind();
            },
            10,
            "binding many news of a generated type of many members");

        var (built, files) = bound!.Value;
        var made = CodeGraphGeneratedMember.Of("Tree", "M:Made.#ctor");
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Tree/Use.M{at}() {made}").Order(StringComparer.Ordinal),
            files["Use.cs"].References.SelectMany(reference => (reference.Targets ?? []).Select(target => $"{reference.From.Whole()} {target}")).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Contains("csharp:/Tree/Core.One()", CSharpTrees.Led([built], [made]));
    }

    /// <summary>
    /// A <c>with</c> of a value typed as a base record runs the copy constructor of the record it is: one a record built on
    /// another writes is reached by the test that makes that record, whose copy is asked of the base.
    /// </summary>
    [Fact]
    public void ACopyConstructorOfARecordBuiltOnAnother_IsReachedByWhatMakesIt_CopiedAsItsBase()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", """
                public record Shape { public int Sides { get; init; } }

                public sealed record Ring : Shape
                {
                    public Ring() { }

                    private Ring(Ring other) : base(other) { Copies.Copied(); }
                }

                public static class Copies { public static void Copied() { } }

                """),
            ("tests/ShapeTests.cs", "using Xunit;\npublic class ShapeTests { [Fact] public void Copied() { Shape shape = new Ring(); var grown = shape with { Sides = 2 }; } [Fact] public void Plain() => new Shape(); }\n"));

        Assert.Equal(["csharp:/Tree/ShapeTests.Copied()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", "csharp:/Tree/Copies.Copied()").Tests));
    }

    /// <summary>
    /// A record that writes its copy constructor alone is made by the constructor its compiler still makes for it, which runs its
    /// members' initializers and its base's constructor: a test that makes one is a change's of what they run.
    /// </summary>
    [Fact]
    public void ARecordThatWritesItsCopyConstructorAlone_IsMadeByTheOneItsCompilerMakes()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", """
                public record Shape { public Shape() { } protected Shape(Shape other) { } }

                public record Ring : Shape
                {
                    protected Ring(Ring other) : base(other) { }

                    public int Area { get; init; } = Sizes.Area();
                }

                public static class Sizes { public static int Area() => 1; }

                """),
            ("tests/ShapeTests.cs", "using Xunit;\npublic class ShapeTests { [Fact] public void Rings() => new Ring(); }\n"));

        Assert.All(
            (string[])["csharp:/Tree/Shape.Shape()", "csharp:/Tree/Sizes.Area()"],
            changed => Assert.Equal(["csharp:/Tree/ShapeTests.Rings()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests)));
    }

    /// <summary>
    /// The copy constructor each <c>with</c> runs is told in work linear in the records of a chain, each built on the one before
    /// and copied: each record of the chain is gone through once, however many of those built on it are copied.
    /// </summary>
    [Fact]
    public void TheCopyConstructorEachWithRuns_IsToldInWorkLinearInAChainOfRecords()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Binding(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Chain.cs", "public record R0 { public R0() { } protected R0(R0 other) { } }\n"
                        + CSharpTrees.Each(size, at => $"public record R{at + 1} : R{at};\n")
                        + "public static class Copies\n{\n"
                        + CSharpTrees.Each(size, at => $"    public static R{at + 1} C{at}(R{at + 1} given) => given with {{ }};\n")
                        + "}\n"));
                return () => bound = bind();
            },
            10,
            "telling the copy constructor each copy of a chain of records runs");

        Assert.All(Enumerable.Range(0, 30), at => Assert.Contains("csharp:/Tree/R0.R0(R0)", bound!["Chain.cs"].References.Where(reference => reference.From.Whole() == $"csharp:/Tree/Copies.C{at}(R{at + 1})").SelectMany(reference => reference.Targets ?? [])));
    }

    /// <summary>
    /// A type its primary constructor makes runs each of its members' initializers and, where its head gives its base no
    /// arguments, the base's constructor that may be called with none, as one that declares no constructor does: a test that
    /// makes one is a change's of what they run.
    /// </summary>
    [Fact]
    public void ATypeItsPrimaryConstructorMakes_RunsItsMembersInitializers_AndTheBasesConstructorItsHeadGivesNothing()
    {
        var tree = AffectedTree.Bound(
            ("src/Shapes.cs", "public class Shape { public Shape() { Sizes.Based(); } }\n\npublic sealed class Disc(int size) : Shape { private readonly int _area = Sizes.Area(size); }\n\npublic static class Sizes { public static int Area(int size) => size; public static void Based() { } }\n"),
            ("tests/DiscTests.cs", "using Xunit;\npublic class DiscTests { [Fact] public void Discs() => new Disc(1); }\n"));

        Assert.All(
            (string[])["csharp:/Tree/Sizes.Area(int)", "csharp:/Tree/Sizes.Based()"],
            changed => Assert.Equal(["csharp:/Tree/DiscTests.Discs()"], AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests)));
    }

    /// <summary>
    /// The declaration each operation of a body is code of is told in work linear in the file, however deep the blocks it
    /// stands in: each call of the one method, a block deeper than the one before, bound to what it calls.
    /// </summary>
    [Fact]
    public void WhatEachOperationIsCodeOf_IsToldInWorkLinearInTheFile_HoweverDeepItsBlocks()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Binding(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Deep.cs", "public static class Deep\n{\n"
                        + CSharpTrees.Each(size, at => $"    public static void F{at}() {{ }}\n")
                        + "\n    public static void Run()\n    {\n"
                        + CSharpTrees.Each(size, at => $"        {{ F{at}();\n")
                        + new string('}', size) + "\n    }\n}\n"));
                return () => bound = bind();
            },
            10,
            "telling the declaration each operation of a deep body is code of");

        Assert.All(Enumerable.Range(0, 30), at => Assert.Equal([$"csharp:/Tree/Deep.F{at}()"], CSharpTrees.Targets(bound!["Deep.cs"], "csharp:/Tree/Deep.Run()", $"F{at}")));
    }

    /// <summary>
    /// Members of what a generator wrote that run one another are one cycle: a call of either reaches what both of them run,
    /// whichever a file calls first - the member read while the other was is never short of what that one runs after it.
    /// </summary>
    [Fact]
    public void MembersOfGeneratedCodeThatRunOneAnother_EachReachWhatBothRun_WhicheverIsCalledFirst()
    {
        using var temp = new TempDirectory();

        var (built, files) = CSharpTrees.Owning(
            temp.Combine("tree"),
            [("Made.g.cs", "public static class Made\n{\n    public static int A(int n) => n > 0 ? B(n - 1) : Core.Do();\n\n    public static int B(int n) => n > 0 ? A(n - 1) : Core.More();\n}\n")],
            ("Core.cs", "public static class Core\n{\n    public static int Do() => 1;\n\n    public static int More() => 2;\n}\n"),
            ("Caller.cs", "public static class Caller\n{\n    public static int Run() => Made.B(1);\n\n    public static int Back() => Made.A(1);\n}\n"))();

        Assert.Equal(["csharp:/Tree/Core.Do()", "csharp:/Tree/Core.More()"], CSharpTrees.Reached([built], files["Caller.cs"], "csharp:/Tree/Caller.Run()", "B").Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:/Tree/Core.Do()", "csharp:/Tree/Core.More()"], CSharpTrees.Reached([built], files["Caller.cs"], "csharp:/Tree/Caller.Back()", "A").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A cycle, and a chain, of many members of what a generator wrote is read in work linear in its code: a call of one of
    /// them reaches what each of them it leads to runs, each member's code read once, none handed what another reaches while
    /// both are read, and what one reaches held once, never copied into each that reaches it.
    /// </summary>
    /// <param name="cycle">Whether the last calls the first.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManyGeneratedMembersThatReachOneAnother_AreReadInWorkLinearInTheirCode(bool cycle)
    {
        using var temp = new TempDirectory();
        (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Owning(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", "public static class Made\n{\n" + CSharpTrees.Each(size, at => $"    public static int M{at}(int n) => n > 0 ? {(cycle || at + 1 < size ? $"M{(at + 1) % size}(n - 1)" : "0")} : Core.F{at}();\n") + "}\n")],
                    ("Core.cs", "public static class Core\n{\n" + CSharpTrees.Each(size, at => $"    public static int F{at}() => {at};\n") + "}\n"),
                    ("Caller.cs", "public static class Caller\n{\n    public static int Run() => Made.M0(1);\n}\n"));
                return () => bound = bind();
            },
            10,
            "reading generated members that reach one another");

        var (built, files) = bound!.Value;
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Tree/Core.F{at}()").Order(StringComparer.Ordinal),
            CSharpTrees.Reached([built], files["Caller.cs"], "csharp:/Tree/Caller.Run()", "M0").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Many references into many members of what a generator wrote that reach little are bound in work linear in the references
    /// and the members, whichever is named first, each reaching what its code and all below it run: into a chain whose members say
    /// nothing until its end, each say what the next does, or one thing and another in turn; a chain each of whose members calls
    /// one more; members of one shared hub; one member that leads to as many; a chain each of whose members leads two ways to the
    /// next, asked in order; many members each of which leads to one shared chain and one more; one member that leads two ways,
    /// one of them a chain each of whose members adds one more, the answer growing along it, and a member mid-way down that chain
    /// named after it, which says what lies from it down alone; one member that leads to many that
    /// each add one thing to one shared member that says as many; one member that leads to many that each lead into a chain at
    /// another of its members, in its order and backwards; and a chain each of whose members leads to the next and to one shared
    /// member. Red where each reference walks what lies below what it names: with a member that adds nothing not passed over, or
    /// what one below several says not kept (<c>CSharpBinder.ThroughReach.Say</c>); and where a member below one asked is told a
    /// whole answer of its own, or what lies below it is copied for each that leads to it (<c>Tell</c>).
    /// </summary>
    /// <param name="form">What the members do, and which are named, in which order.</param>
    [Theory]
    [InlineData("silent")]
    [InlineData("silent, the first alone")]
    [InlineData("speaking")]
    [InlineData("speaking, the last first")]
    [InlineData("in turn")]
    [InlineData("each with a helper")]
    [InlineData("hub")]
    [InlineData("one of many, the first alone")]
    [InlineData("two ways")]
    [InlineData("over a shared chain")]
    [InlineData("a growing chain under a hub")]
    [InlineData("a growing chain under a hub, then one of it")]
    [InlineData("runs into one")]
    [InlineData("mid-way")]
    [InlineData("mid-way backwards")]
    [InlineData("each also to one")]
    public void ManyReferencesIntoManyGeneratedMembers_AreBoundInWorkLinearInThem(string form)
    {
        using var temp = new TempDirectory();
        (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;
        var shape = form.Split(',')[0];

        int Named(int size, int at) => form.EndsWith("the first alone", StringComparison.Ordinal) ? 0 : form.EndsWith("the last first", StringComparison.Ordinal) ? size - 1 - at : at;

        string Member(int size, int at)
        {
            var next = at + 1 < size ? $"M{at + 1}(n - 1)" : null;
            return shape switch
            {
                "silent" => next ?? "Core.Do()",
                "speaking" => $"{next ?? "0"} + Core.Do()",
                "in turn" => $"{next ?? "0"} + Core.{(at % 2 == 0 ? "Do" : "Done")}()",
                "each with a helper" => $"{next ?? "0"} + Help()",
                "hub" => $"Core.F{at}() + Hub()",
                "two ways" => next is null ? "Core.Do() + Core.Done()" : $"L{at}(n) + R{at}(n)",
                "over a shared chain" => $"Core.F{at}() + C0() + D()",
                "a growing chain under a hub" => at == 0 ? "A0() + D()" : at == 1 && form.EndsWith("then one of it", StringComparison.Ordinal) ? $"A{size / 2}()" : "Core.Do()",
                "runs into one" => at == 0 ? string.Join(" + ", Enumerable.Range(0, size).Select(each => $"W{each}()")) : "Core.Do()",
                "mid-way" => at == 0 ? string.Join(" + ", Enumerable.Range(0, size).Select(each => $"B{each}()")) : "Core.Do()",
                "mid-way backwards" => at == 0 ? string.Join(" + ", Enumerable.Range(0, size).Reverse().Select(each => $"B{each}()")) : "Core.Do()",
                "each also to one" => at == 0 ? "K0()" : "Core.Do()",
                _ => at == 0 ? "Hub()" : "Core.Do()",
            };
        }

        // What the members of the shapes that lead to more than the next member lead to besides.
        string Besides(int size) => shape switch
        {
            "two ways" => CSharpTrees.Each(size - 1, at => $"    public static int L{at}(int n) => Core.Do() + M{at + 1}(n - 1);\n    public static int R{at}(int n) => Core.Done() + M{at + 1}(n - 1);\n"),
            "over a shared chain" => CSharpTrees.Each(size, at => $"    public static int C{at}() => Core.Do(){(at + 1 < size ? $" + C{at + 1}()" : string.Empty)};\n") + "    public static int D() => Core.Done();\n",
            "a growing chain under a hub" => CSharpTrees.Each(size, at => $"    public static int A{at}() => Core.F{at}(){(at + 1 < size ? $" + A{at + 1}()" : string.Empty)};\n") + "    public static int D() => Core.Done();\n",
            "runs into one" => CSharpTrees.Each(size, at => $"    public static int W{at}() => Core.F{at}() + X();\n")
                + $"    public static int X() => {string.Join(" + ", Enumerable.Range(0, size).Select(each => $"Core.F{each}()"))};\n",
            "mid-way" or "mid-way backwards" => CSharpTrees.Each(size, at => $"    public static int A{at}() => Core.F{at}(){(at + 1 < size ? $" + A{at + 1}()" : string.Empty)};\n    public static int B{at}() => Core.Done() + A{at}();\n"),
            "each also to one" => CSharpTrees.Each(size, at => $"    public static int K{at}() => Core.F{at}(){(at + 1 < size ? $" + K{at + 1}()" : string.Empty)} + D();\n") + "    public static int D() => Core.Done();\n",
            _ => string.Empty,
        };

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Owning(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", "public static class Made\n{\n" + CSharpTrees.Each(size, at => $"    public static int M{at}(int n) => {Member(size, at)};\n") + Besides(size)
                        + "    public static int Help() => Core.Do();\n" + CSharpTrees.Each(size, at => $"    public static int H{at}() => Core.{(at % 2 == 0 ? "Do" : "Done")}();\n")
                        + "    public static int Hub()\n    {\n" + CSharpTrees.Each(size, at => $"        H{at}();\n") + "        return 0;\n    }\n}\n")],
                    ("Core.cs", "public static class Core\n{\n    public static int Do() => 1;\n    public static int Done() => 2;\n" + CSharpTrees.Each(size, at => $"    public static int F{at}() => {at};\n") + "}\n"),
                    ("Caller.cs", "public static class Caller\n{\n" + CSharpTrees.Each(size, at => $"    public static int Run{at}() => Made.M{Named(size, at)}(1);\n") + "}\n"));
                return () => bound = bind();
            },
            10,
            "binding references into generated members");

        var (built, files) = bound!.Value;
        var size = files["Caller.cs"].Nodes.Count(node => node.Id.Whole().StartsWith("csharp:/Tree/Caller.Run", StringComparison.Ordinal));
        Assert.All(
            Enumerable.Range(0, 30),
            at => Assert.Equal(
                shape switch
                {
                    "in turn" when Named(size, at) < size - 1 => ["csharp:/Tree/Core.Do()", "csharp:/Tree/Core.Done()"],
                    "in turn" => [(size - 1) % 2 == 0 ? "csharp:/Tree/Core.Do()" : "csharp:/Tree/Core.Done()"],
                    "hub" => ["csharp:/Tree/Core.Do()", "csharp:/Tree/Core.Done()", $"csharp:/Tree/Core.F{at}()"],
                    "one of many" or "two ways" => ["csharp:/Tree/Core.Do()", "csharp:/Tree/Core.Done()"],
                    "over a shared chain" => ["csharp:/Tree/Core.Do()", "csharp:/Tree/Core.Done()", $"csharp:/Tree/Core.F{at}()"],
                    "a growing chain under a hub" or "mid-way" or "mid-way backwards" or "each also to one" when at == 0 => [.. Enumerable.Range(0, size).Select(each => $"csharp:/Tree/Core.F{each}()").Append("csharp:/Tree/Core.Done()").Order(StringComparer.Ordinal)],
                    "a growing chain under a hub" when at == 1 && form.EndsWith("then one of it", StringComparison.Ordinal) => [.. Enumerable.Range(size / 2, size - (size / 2)).Select(each => $"csharp:/Tree/Core.F{each}()").Order(StringComparer.Ordinal)],
                    "runs into one" when at == 0 => [.. Enumerable.Range(0, size).Select(each => $"csharp:/Tree/Core.F{each}()").Order(StringComparer.Ordinal)],
                    _ => ["csharp:/Tree/Core.Do()"],
                },
                CSharpTrees.Reached([built], files["Caller.cs"], $"csharp:/Tree/Caller.Run{at}()", $"M{Named(size, at)}").Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// A chain of classes a generator wrote, each making the next by a constructor its compiler makes, is read in work linear
    /// in its code: such a constructor is held as the class that makes it, never a copy of all that class reaches. Red where it
    /// is expanded at each class.
    /// </summary>
    [Fact]
    public void AChainOfGeneratedClassesEachMakingTheNext_IsReadInWorkLinearInItsCode()
    {
        using var temp = new TempDirectory();
        (ExtractBuilt Built, IReadOnlyDictionary<string, FileExtract> Files)? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Owning(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    [("Made.g.cs", CSharpTrees.Each(size, at => $"public class C{at} {{ public int M() => {(at + 1 < size ? $"new C{at + 1}().M() + " : null)}Core.F{at}(); }}\n"))],
                    ("Core.cs", "public static class Core\n{\n" + CSharpTrees.Each(size, at => $"    public static int F{at}() => {at};\n") + "}\n"),
                    ("Caller.cs", "public static class Caller\n{\n    public static int Run() => new C0().M();\n}\n"));
                return () => bound = bind();
            },
            10,
            "reading generated classes that each make the next");

        var (built, files) = bound!.Value;
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Tree/Core.F{at}()").Order(StringComparer.Ordinal),
            CSharpTrees.Reached([built], files["Caller.cs"], "csharp:/Tree/Caller.Run()", "M").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member of what a generator wrote into another project's build is read by that build's compilation, which holds its
    /// code: a file of a project that references it reaches what its code runs of the repository's - never nothing.
    /// </summary>
    [Fact]
    public void AMemberGeneratedIntoAnotherProject_IsReadByThatProjectsCompilation_ReachingWhatItRuns()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var lib = Path.Combine(root, "Lib", "Lib.csproj");
        var app = Path.Combine(root, "App", "App.csproj");
        var made = temp.Combine("generated", "Made.g.cs");
        var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
        temp.WriteFile(made, "public static class Made { public static int Go() => Core.Do(); }\n");
        temp.WriteFile(Path.Combine(root, "Lib", "Core.cs"), "public static class Core { public static int Do() => 1; }\n");
        temp.WriteFile(Path.Combine(root, "App", "Use.cs"), "public static class Use { public static int Run() => Made.Go(); }\n");

        var (built, files) = CSharpTrees.OwningEach(
            root,
            [
                CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Use.cs") with { References = [new CSharpReference(libOut, lib)] }]),
                CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Core.cs") with { Outputs = [libOut] }], made),
            ],
            "App/Use.cs",
            "Lib/Core.cs")();

        Assert.Equal(["csharp:/Lib/Core.Do()"], CSharpTrees.Reached(built.Values, files["App/Use.cs"], "csharp:/App/Use.Run()", "Go"));
    }

    /// <summary>
    /// Of a file its compiler binds, what disposes of a value is never told by its name: a method named so that answers no
    /// contract is run by what calls it alone, never by what makes its type; what a <c>using</c> disposes by - a ref
    /// struct's <c>Dispose</c>, the <c>DisposeAsync</c> an <c>await using</c> finds on a type that answers no contract - is a
    /// call of the code that has the <c>using</c>, as the compiler lowers it.
    /// </summary>
    [Fact]
    public void WhatDisposesOfAValue_IsWhatTheCompilerCallsForIt_NeverAMethodByItsName()
    {
        var tree = AffectedTree.Bound(
            ("src/Pools.cs", """
                public sealed class Pool { public void Dispose() { } }

                public ref struct Lease { public void Dispose() { } }

                public static class Leasing { public static int Run() { using var lease = new Lease(); return 1; } }

                public sealed class Door { public System.Threading.Tasks.ValueTask DisposeAsync() => default; }

                public static class Closing { public static async System.Threading.Tasks.Task RunAsync() { await using (var door = new Door()) { } } }
                """),
            ("tests/PoolTests.cs", "using Xunit;\npublic class PoolTests { [Fact] public void Makes() => new Pool(); [Fact] public void Leases() => Leasing.Run(); [Fact] public System.Threading.Tasks.Task Closes() => Closing.RunAsync(); }\n"));

        Assert.Empty(AffectedTree.Named(tree.Affected("src/Pools.cs", "csharp:/Tree/Pool.Dispose()").Tests));
        Assert.Equal(["csharp:/Tree/PoolTests.Leases()"], AffectedTree.Named(tree.Affected("src/Pools.cs", "csharp:/Tree/Lease.Dispose()").Tests));
        Assert.Equal(["csharp:/Tree/PoolTests.Closes()"], AffectedTree.Named(tree.Affected("src/Pools.cs", "csharp:/Tree/Door.DisposeAsync()").Tests));
    }

    /// <summary>
    /// What the <c>using</c>s of a body dispose by is read in work linear in the body, however many it holds: the graph the
    /// compiler lowers the body to read once, each <c>using</c> a call of its resource's <c>Dispose</c>.
    /// </summary>
    [Fact]
    public void WhatManyUsingsOfABodyDisposeBy_IsReadInWorkLinearInTheBody()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = CSharpTrees.Binding(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Leases.cs", "public ref struct Lease\n{\n    public void Dispose() { }\n}\n\npublic static class Leasing\n{\n    public static void Run()\n    {\n"
                        + CSharpTrees.Each(size, at => $"        using var lease{at} = new Lease();\n")
                        + "    }\n}\n"));
                return () => bound = bind();
            },
            10,
            "reading what the usings of a body dispose by");

        Assert.Contains("csharp:/Tree/Lease.Dispose()", bound!["Leases.cs"].References.Where(reference => reference.From.Whole() == "csharp:/Tree/Leasing.Run()").SelectMany(reference => reference.Targets ?? []));
    }

    /// <summary>
    /// Of a file its compiler binds, whether NUnit fills a generic class's type parameters is read of the fixture attributes
    /// it bears as the compilation binds them - its own and those its bases give it, as their usage says - never of the
    /// file's usings, which may name another framework alone, nor of its being built on a class that says no types.
    /// </summary>
    [Fact]
    public void AGenericClassNUnitFills_IsReadOfTheFixtureAttributesItBears_NeverOfTheFilesUsings()
    {
        using var temp = new TempDirectory();

        var bound = OnNUnit(
            temp.Combine("tree"),
            null,
            ("Xunit.cs", """
                namespace Xunit
                {
                    public sealed class FactAttribute : System.Attribute { }
                }
                """),
            ("Cases.cs", """
                using Xunit;

                [NUnit.Framework.TestFixture(typeof(int))]
                public class Filled<T> { [NUnit.Framework.Test] public void A() { } }

                public class Bare<T> { [NUnit.Framework.Test] public void A() { } }

                [NUnit.Framework.TestFixture(typeof(int))]
                public class Base<T> { }

                public class Built<T> : Base<T> { [NUnit.Framework.Test] public void A() { } }
                """),
            ("Plain.cs", """
                using NUnit.Framework;

                public class Plain { }

                public class OnPlain<T> : Plain { [Test] public void A() { } }
                """))();

        Assert.Equal(
            ["Bare`1 True", "Built`1 False", "Filled`1 False", "OnPlain`1 True"],
            bound.Values.SelectMany(extract => extract.Nodes).Where(node => node.Id.Whole() is "csharp:/Tree/Filled`1" or "csharp:/Tree/Bare`1" or "csharp:/Tree/Built`1" or "csharp:/Tree/OnPlain`1")
                .Select(node => $"{node.Id.Whole()["csharp:/Tree/".Length..]} {node.RunsNone}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a fixture attribute of the repository's built on NUnit's gives NUnit's is read as the compiler binds the chain of
    /// constructors it is made by - a base(...), a this(...), a primary constructor's base call, the base() the compiler binds
    /// where none is written, the constructor it makes where none is declared, a write of NUnit's own TypeArgs - each usage's
    /// arguments by the parameter they reach, never the usage's arguments as NUnit's; and TypeArgs by the property a named
    /// argument sets, never one of the repository's that hides NUnit's.
    /// </summary>
    [Fact]
    public void AFixtureAttributeBuiltOnNUnits_FillsTypesByWhatTheConstructorsItIsMadeByHandUp()
    {
        using var temp = new TempDirectory();

        var bound = OnNUnit(
            temp.Combine("tree"),
            null,
            ("Fixtures.cs", """
                using System;
                using NUnit.Framework;

                public class Typed : TestFixtureAttribute { public Typed() : base(typeof(int)) { } }

                public class Passing : TestFixtureAttribute { public Passing(params object[] arguments) : base(arguments) { } }

                public class Chained : TestFixtureAttribute { public Chained() : this(typeof(int)) { } public Chained(Type type) : base(type) { } }

                public class Setting : TestFixtureAttribute { public Setting() { TypeArgs = new[] { typeof(int) }; } }

                public class Titled : TestFixtureAttribute { public Titled(string title) { } }

                public class Hiding : TestFixtureAttribute { public new Type[] TypeArgs { get; set; } }

                public class Primary() : TestFixtureAttribute(typeof(int));

                public class Defaulted : TestFixtureAttribute { }
                """),
            ("Cases.cs", """
                using NUnit.Framework;

                [Typed] public class ByBase<T> { [Test] public void A() { } }

                [Passing] public class PassedNone<T> { [Test] public void A() { } }

                [Passing(typeof(int))] public class Passed<T> { [Test] public void A() { } }

                [Chained] public class ByThis<T> { [Test] public void A() { } }

                [Setting] public class BySet<T> { [Test] public void A() { } }

                [Titled("slow")] public class ByNone<T> { [Test] public void A() { } }

                [Hiding(TypeArgs = new[] { typeof(int) })] public class Hidden<T> { [Test] public void A() { } }

                [Primary] public class ByPrimary<T> { [Test] public void A() { } }

                [Defaulted] public class ByDefault<T> { [Test] public void A() { } }
                """))();

        Assert.Equal(
            ["ByBase`1 False", "ByDefault`1 True", "ByNone`1 True", "ByPrimary`1 False", "BySet`1 False", "ByThis`1 False", "Hidden`1 True", "PassedNone`1 True", "Passed`1 False"],
            bound["Cases.cs"].Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => $"{node.Id.Whole()["csharp:/Tree/".Length..]} {node.RunsNone}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A fixture attribute built on NUnit's whose constructor's code the compiler gives none of - one of code outside the
    /// repository other than NUnit's own - is not said to hand NUnit's a value: nothing says the generic class bearing it
    /// fills its type parameters, as nothing says one bearing the repository's attribute made alike does.
    /// </summary>
    [Fact]
    public void AFixtureAttributeWhoseConstructorsCodeTheCompilerGivesNone_IsNotSaidToFillTypes()
    {
        using var temp = new TempDirectory();

        var bound = OnNUnit(
            temp.Combine("tree"),
            """
            namespace Vendor
            {
                public class SuiteAttribute : NUnit.Framework.TestFixtureAttribute
                {
                    public SuiteAttribute() : base(typeof(int)) { }
                }
            }
            """,
            ("Fixtures.cs", """
                public class OwnSuiteAttribute : NUnit.Framework.TestFixtureAttribute
                {
                    public OwnSuiteAttribute() { }
                }
                """),
            ("Cases.cs", """
                using NUnit.Framework;

                [Vendor.Suite] public class ByVendor<T> { [Test] public void A() { } }

                [OwnSuite] public class ByOwn<T> { [Test] public void A() { } }
                """))();

        Assert.Equal(
            ["ByOwn`1 True", "ByVendor`1 True"],
            bound["Cases.cs"].Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => $"{node.Id.Whole()["csharp:/Tree/".Length..]} {node.RunsNone}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A fixture attribute of the repository's that writes NUnit's TypeArgs through code it runs fills a generic class's types
    /// as the chain reads that code: the setter of a property of its own a named argument of the usage sets is followed to
    /// the value the usage gives it - none given, none filled - while a method of its own the constructor calls with the
    /// attribute, one a class built on it may override, and code the constructor hands the attribute to are not read, and
    /// nothing said by them; a property of its own with no code of its own is none.
    /// </summary>
    [Fact]
    public void AFixtureAttributeThatWritesTypeArgsThroughCodeItRuns_FillsTypesByASetter_AndByNothingACallMayDo()
    {
        using var temp = new TempDirectory();

        var bound = OnNUnit(
            temp.Combine("tree"),
            null,
            ("Fixtures.cs", """
                using System;
                using NUnit.Framework;

                public sealed class ForTypesAttribute : TestFixtureAttribute
                {
                    public ForTypesAttribute(params Type[] types) => Use(types);

                    private void Use(Type[] types) => TypeArgs = types;
                }

                public sealed class TypedAttribute : TestFixtureAttribute
                {
                    public Type[] Types { get => TypeArgs; set => TypeArgs = value; }
                }

                public sealed class QuietAttribute : TestFixtureAttribute
                {
                    public QuietAttribute(string title) { Title = title; }

                    public string Title { get; set; } = "";
                }

                public sealed class HandingAttribute : TestFixtureAttribute
                {
                    public HandingAttribute(params Type[] types) => Fixtures.Fill(this, types);
                }

                public static class Fixtures
                {
                    public static void Fill(TestFixtureAttribute to, Type[] types) => to.TypeArgs = types;
                }

                public abstract class FillingAttribute : TestFixtureAttribute
                {
                    protected FillingAttribute() => Fill();

                    protected abstract void Fill();
                }

                public sealed class LateAttribute : FillingAttribute
                {
                    protected override void Fill() => TypeArgs = new[] { typeof(int) };
                }
                """),
            ("Cases.cs", """
                using System;
                using NUnit.Framework;

                [ForTypes(typeof(int))] public class ByCall<T> { [Test] public void A() { } }

                [Typed(Types = new[] { typeof(int) })] public class BySetter<T> { [Test] public void A() { } }

                [Typed(Types = new Type[0])] public class BySetterGivenNone<T> { [Test] public void A() { } }

                [Quiet("slow")] public class ByQuiet<T> { [Test] public void A() { } }

                [Handing(typeof(int))] public class ByHanding<T> { [Test] public void A() { } }

                [Late] public class ByOverride<T> { [Test] public void A() { } }
                """))();

        Assert.Equal(
            ["ByCall`1 True", "ByHanding`1 True", "ByOverride`1 True", "ByQuiet`1 True", "BySetterGivenNone`1 True", "BySetter`1 False"],
            bound["Cases.cs"].Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => $"{node.Id.Whole()["csharp:/Tree/".Length..]} {node.RunsNone}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a chain of generic classes inherits of a fixture attribute the first bears is read in work linear in the chain:
    /// what each class gives the classes built on it found once, of its base's.
    /// </summary>
    [Fact]
    public void WhatAChainOfGenericClassesInheritsOfAFixture_IsReadInWorkLinearInTheChain()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = OnNUnit(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    null,
                    ("Chain.cs", "[NUnit.Framework.TestFixture(typeof(int))]\npublic class C0<T> { }\n\n"
                        + CSharpTrees.Each(size, at => $"public class C{at + 1}<T> : C{at}<T> {{ }}\n")));
                return () => bound = bind();
            },
            10,
            "reading what a chain of generic classes inherits of a fixture");

        Assert.All(bound!["Chain.cs"].Nodes.Where(node => node.Kind == CodeNodeKinds.Type), node => Assert.False(node.RunsNone));
    }

    /// <summary>
    /// The reads of one file by two builds of its project are joined reference by reference where each is made: two of one
    /// name on one line, each bound to an overload of its own, keep their own targets - never one given the other's.
    /// </summary>
    [Fact]
    public void TheReadsOfAFileByTwoBuilds_AreJoinedWhereEachReferenceIsMade_TwoOfOneNameOnALineKeptApart()
    {
        using var temp = new TempDirectory();
        var bound = Joining(temp.Path, 1)()["Shop/Prices.cs"];

        Assert.Equal(
            ["csharp:/Shop/Prices.Run(int)", "csharp:/Shop/Prices.Run(string)"],
            bound.References.Where(reference => reference.From.Whole() == "csharp:/Shop/Prices.Use0()" && reference.Name == "Run").Select(reference => string.Join(" ", reference.Targets!)));
    }

    /// <summary>
    /// Two references alike in all a join reads of them - their node, kind, name and line, and the syntax they are made at -
    /// are paired in the order each build made them: a call handed a type of the repository's makes each of its constructors
    /// there, and the two builds' reads join into one reference of each, each keeping its own target.
    /// </summary>
    [Fact]
    public void TwoReferencesAlikeInAllAJoinReads_ArePairedInTheOrderEachBuildMadeThem()
    {
        using var temp = new TempDirectory();
        var bound = Joining(temp.Path, "public sealed class Order\n{\n    public Order() { }\n\n    public Order(int n) { }\n}\n\npublic static class Prices\n{\n    public static object Make() => System.Activator.CreateInstance<Order>();\n}\n")()["Shop/Prices.cs"];

        Assert.Equal(
            ["csharp:/Shop/Order.Order()", "csharp:/Shop/Order.Order(int)"],
            bound.References.Where(reference => reference.From.Whole() == "csharp:/Shop/Prices.Make()" && reference.Targets is [_, ..] targets && targets.All(target => target.StartsWith("csharp:/Shop/Order.Order(", StringComparison.Ordinal)))
                .Select(reference => string.Join(" ", reference.Targets!)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the binder adds of two builds' reads of a file is joined where each reference is made, never by its order on its
    /// line: where code only one build compiles already reached one of two enumerators a line's loops call, that build adds
    /// the other's call alone, and it stays the other's.
    /// </summary>
    [Fact]
    public void WhatTwoBuildsAddOfAFile_IsJoinedWhereEachIsMade_NeverByItsOrderOnTheLine()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("Walks", "Walks.csproj");
        temp.WriteFile(temp.Combine("Walks", "Walks.cs"), """
            public sealed class Bag { public System.Collections.Generic.IEnumerator<int> GetEnumerator() { yield break; } }
            public sealed class Box { public System.Collections.Generic.IEnumerator<int> GetEnumerator() { yield break; } }
            public static class Walks
            {
                public static void Walk(Bag bag, Box box)
                {
            #if OLDER
                    foreach (var item in bag) { }
            #endif
                    foreach (var a in bag) { } foreach (var b in box) { }
                }
            }
            """);
        var bound = CSharpTrees.Bind(temp.Path, [CSharpTrees.Project(project, [CSharpTrees.Library("net8.0", "/define:OLDER", "Walks.cs"), CSharpTrees.Library("net10.0", "Walks.cs")])], "Walks/Walks.cs").Of(null)["Walks/Walks.cs"];

        Assert.Equal(
            ["csharp:/Walks/Bag.GetEnumerator()", "csharp:/Walks/Box.GetEnumerator()"],
            bound.References.Where(reference => reference.From.Whole().StartsWith("csharp:/Walks/Walks.Walk(", StringComparison.Ordinal) && reference.Name == "GetEnumerator" && reference.Line == 10)
                .Select(reference => string.Join(" ", reference.Targets!)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The reads of a file by two builds join what each says of a call: one a build binds and the other binds to nothing is
    /// bound to what the one binds, and only one neither binds is bound to nothing.
    /// </summary>
    [Fact]
    public void TheReadsOfAFileByTwoBuilds_BindACallEitherBinds()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("Shop", "Shop.csproj");
        temp.WriteFile(temp.Combine("Shop", "Prices.cs"), """
            public static class Prices
            {
            #if OLDER
                public static int Gone(int n) => n;
            #else
                public static int Fresh(int n) => n;
            #endif

                public static int Calls() => Gone(1) + Fresh(2) + Lost(3);
            }
            """);
        var bound = CSharpTrees.Bind(temp.Path, [CSharpTrees.Project(project, [CSharpTrees.Library("net8.0", "/define:OLDER", "Prices.cs"), CSharpTrees.Library("net10.0", "Prices.cs")])], "Shop/Prices.cs").Of(null)["Shop/Prices.cs"];

        Assert.Equal(
            ["Fresh csharp:/Shop/Prices.Fresh(int)", "Gone csharp:/Shop/Prices.Gone(int)", "Lost "],
            bound.References.Where(reference => reference.Name is "Gone" or "Fresh" or "Lost").Select(reference => $"{reference.Name} {string.Join(' ', reference.Targets!)}").Order(StringComparer.Ordinal));
    }

    /// <summary>The reads of a file by two builds are joined in work linear in the file, however many references it holds.</summary>
    [Fact]
    public void TheReadsOfAFileByTwoBuilds_AreJoinedInWorkLinearInTheFile()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = Joining(temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)), size);
                return () => bound = bind();
            },
            10,
            "joining the reads of a file by two builds");

        Assert.All(
            Enumerable.Range(0, 30),
            at => Assert.Equal(
                ["csharp:/Shop/Prices.Run(int)", "csharp:/Shop/Prices.Run(string)"],
                bound!["Shop/Prices.cs"].References.Where(reference => reference.From.Whole() == $"csharp:/Shop/Prices.Use{at}()" && reference.Name == "Run").Select(reference => string.Join(" ", reference.Targets!))));
    }

    /// <summary>
    /// What binds the one file of a project below <paramref name="root"/> that two builds compile, compiled first: <paramref name="size"/>
    /// members, each calling two overloads of one name on one line.
    /// </summary>
    private static Func<IReadOnlyDictionary<string, FileExtract>> Joining(string root, int size)
        => Joining(
            root,
            "public static class Prices\n{\n    public static int Run(int n) => n;\n\n    public static int Run(string s) => s.Length;\n\n"
                + CSharpTrees.Each(size, at => $"    public static int Use{at}() => Run(1) + Run(\"a\");\n") + "}\n");

    /// <summary>
    /// A source the build tool names in another case than the listing spells it, on a tree that compares paths without case,
    /// is the listing's file, bound by the listing's path - never one the graph holds no entry of, nor left unbound.
    /// </summary>
    [Fact]
    public void ASourceTheBuildToolNamesInAnotherCase_IsBoundByTheListingsPath()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "Shop"));
        File.WriteAllText(Path.Combine(temp.Path, "Shop", "Prices.cs"), "public static class Prices { public static int Make() => 1; }\n");
        var bind = CSharpTrees.Listed(temp.Path, [CSharpTrees.Project(Path.Combine(temp.Path, "Shop", "Shop.csproj"), [CSharpTrees.Library("net10.0", "Prices.cs")])], _ => new HashSet<string>(["shop/prices.cs"], StringComparer.OrdinalIgnoreCase));

        var bound = bind.Of(null);

        Assert.Equal(["shop/prices.cs"], bound.Keys);
        Assert.Contains(bound["shop/prices.cs"].Nodes, node => node.Id == "csharp:/Shop/Prices.Make()");
    }

    /// <summary>What binds Shop/Prices.cs, holding <paramref name="text"/>, the one file of a project below <paramref name="root"/> that two builds compile, compiled first.</summary>
    private static Func<IReadOnlyDictionary<string, FileExtract>> Joining(string root, string text)
    {
        Directory.CreateDirectory(Path.Combine(root, "Shop"));
        File.WriteAllText(Path.Combine(root, "Shop", "Prices.cs"), text);
        var bind = CSharpTrees.Bind(root, [CSharpTrees.Project(Path.Combine(root, "Shop", "Shop.csproj"), [CSharpTrees.Library("net8.0", "Prices.cs"), CSharpTrees.Library("net10.0", "Prices.cs")])], "Shop/Prices.cs");

        return () => bind.Of(null);
    }

    /// <summary>
    /// xUnit v3's rules - its MemberData's, its SkipUnless's - are a test's where the framework's assembly the build references
    /// is of a release their code was read of, by its name and the release it says it is: a theory a base class declares finds
    /// its data and its skip condition on the class built on it that runs it, of xunit.v3.core 4.0.0 to 4.0.4, the commit a
    /// release is stamped with left out. Of an earlier or a later release - a fourth part told apart - of a prerelease whose
    /// assembly version tells none, or of an assembly of another name, each is found by its name on the test's own type and the
    /// types it is built on, as of a framework whose rule is not read.
    /// </summary>
    [Theory]
    [InlineData("xunit.v3.core", "4.0.0", true)]
    [InlineData("xunit.v3.core", "4.0.4", true)]
    [InlineData("xunit.v3.core", "4.0.4+0c7aa4991f", true)]
    [InlineData("xunit.v3.core", "3.2.2", false)]
    [InlineData("xunit.v3.core", "4.1.0", false)]
    [InlineData("xunit.v3.core", "4.0.4.1", false)]
    [InlineData("xunit.v3.core", "4.0.4-pre.1", false)]
    [InlineData("xunit.v3.extended", "4.0.4", false)]
    public async Task XunitThreesRules_AreThoseOfTheReleaseTheBuildReferences_AnotherFoundByItsName(string assembly, string release, bool read)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library(assembly, MsbuildDouble.XunitSource, release);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = [assembly] }, "ShelfTests.cs", """
            using System.Collections.Generic;

            public abstract class ShelfTests
            {
                [Xunit.Theory, Xunit.MemberData("Rows")] public void Each(int value) { }

                [Xunit.Fact(SkipUnless = "Ready")] public void Skipped() { }
            }

            public sealed class SmallShelfTests : ShelfTests
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                public static bool Ready => true;
            }
            """);
        string[] rows = read ? ["csharp:/P/SmallShelfTests.Rows"] : [];
        string[] ready = read ? ["csharp:/P/SmallShelfTests.Ready"] : [];

        Assert.Equal(rows, CSharpTrees.Targets(bound, "csharp:/P/ShelfTests.Each(int)", "Rows"));
        Assert.Equal(ready, CSharpTrees.Targets(bound, "csharp:/P/ShelfTests.Skipped()", "Ready"));
    }

    /// <summary>
    /// xUnit v2's MemberData rule is a test's where the xunit.core the build references is of a release its code was read of -
    /// 2.9.2 or 2.9.3 - which uses a static member alone; of another release, each member of its name on the test's type and the
    /// types it is built on, an instance property among them.
    /// </summary>
    [Theory]
    [InlineData("2.9.2", true)]
    [InlineData("2.9.3", true)]
    [InlineData("2.8.0", false)]
    [InlineData("2.9.4", false)]
    public async Task XunitTwosRule_IsThatOfTheReleaseTheBuildReferences_AnotherFoundByItsName(string release, bool read)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library("xunit.core", XunitTwo, release);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["xunit.core"] }, "ShelfTests.cs", """
            using System.Collections.Generic;

            public sealed class ShelfTests
            {
                public IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                [Xunit.Theory, Xunit.MemberData("Rows")] public void Own(int value) { }
            }
            """);
        string[] rows = read ? [] : ["csharp:/P/ShelfTests.Rows"];

        Assert.Equal(rows, CSharpTrees.Targets(bound, "csharp:/P/ShelfTests.Own(int)", "Rows"));

        // Found by its name alone, it only may be the one.
        Assert.All(bound.References.Where(reference => reference.Name == "Rows"), reference => Assert.Equal(read ? null : rows, reference.Perhaps));
    }

    /// <summary>
    /// A data source of a framework whose assembly tells no release it is of - an informational version that is no release's
    /// number, and no assembly version - is found by its name, as of a release no rule is read of, and is a doubt of its test,
    /// said with why.
    /// </summary>
    [Fact]
    public async Task ADataSourceOfAFrameworkThatTellsNoRelease_IsFoundByItsName_AndADoubtSaidWithWhy()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library("xunit.core", XunitTwo, string.Empty);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["xunit.core"] }, "ShelfTests.cs", """
            using System.Collections.Generic;

            public sealed class ShelfTests
            {
                public IEnumerable<object[]> Rows => new[] { new object[] { 1 } };

                [Xunit.Theory, Xunit.MemberData("Rows")] public void Own(int value) { }
            }
            """);

        Assert.Equal(["csharp:/P/ShelfTests.Rows"], CSharpTrees.Targets(bound, "csharp:/P/ShelfTests.Own(int)", "Rows"));
        var mark = Assert.Single(bound.Dynamic ?? [], one => one.Kind == CSharpExtractor.UntoldRelease);
        Assert.Equal(7, mark.Line);
        Assert.Equal("csharp:/P/ShelfTests.Own(int)", mark.Node?.ToString());
        Assert.StartsWith("'xunit.core' tells no release it is of", mark.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// The release a framework's assembly says it is of is read of the informational version its package's build stamps it with,
    /// the commit of its source after a '+' left out: of xunit.v3.core as this suite runs on it, the release it says before its
    /// commit - which its assembly version says too, as xUnit's packages stamp it (<see cref="CSharpDataLine.Versioned"/>).
    /// </summary>
    [Fact]
    public void TheReleaseAFrameworksAssemblySays_IsTheInformationalVersionItsPackagesBuildStampsItWith()
    {
        var framework = typeof(Xunit.FactAttribute).Assembly;
        var said = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(framework)!.InformationalVersion;
        var reference = Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(framework.Location);
        var runtime = CSharpTrees.Framework.Select(path => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path));
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("release", references: [reference, .. runtime]);

        Assert.Contains("+", said, StringComparison.Ordinal);
        var stated = Version.Parse(said[..said.IndexOf('+', StringComparison.Ordinal)]);
        var release = new Version(stated.Major, stated.Minor, Math.Max(stated.Build, 0), Math.Max(stated.Revision, 0));
        Assert.Equal(release, CSharpLibraries.ReleaseOf((Microsoft.CodeAnalysis.IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!, CSharpLibraries.DataLines[CSharpDataRule.XunitThree].Versioned));
        Assert.Equal(release, framework.GetName().Version);
    }

    /// <summary>
    /// Of a framework's assembly that bears no informational version, one that says no version, or one that says a prerelease -
    /// no release's number -, the release it says is its assembly version, where its framework stamps that with its release:
    /// xUnit v3's rules are a test's where that is a release their code was read of. Of another release, and of one that tells
    /// a release by neither - an assembly version of 0.0.0.0, a prerelease's too - each is found by its name, as of a framework
    /// whose rule is not read; a doubt said with why of those that tell no release alone - never of one whose assembly version
    /// tells a release no rule is read of, a prerelease's among them.
    /// </summary>
    [Theory]
    [InlineData(null, "4.0.4.0", true, false)]
    [InlineData(null, "4.0.0.0", true, false)]
    [InlineData(null, "3.2.2.0", false, false)]
    [InlineData("a local build", "4.0.4.0", true, false)]
    [InlineData(null, "4.1.0.0", false, false)]
    [InlineData("4.0.4-pre.1", "4.0.4.0", true, false)]
    [InlineData("4.1.0-pre.1", "4.1.0.0", false, false)]
    [InlineData("4.0.4-pre.1", "0.0.0.0", false, true)]
    [InlineData(null, "0.0.0.0", false, true)]
    public async Task XunitThreesRules_OfAnAssemblyWithNoInformationalVersion_AreThoseOfTheReleaseItsAssemblyVersionSays(string? informational, string version, bool read, bool untold)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        build.Library("xunit.v3.core", MsbuildDouble.XunitSource, informational, version);
        var bound = await CSharpTrees.BoundAsync(build, temp, new MsbuildProject { Packages = ["xunit.v3.core"] }, "ShelfTests.cs", """
            using System.Collections.Generic;

            public abstract class ShelfTests
            {
                [Xunit.Theory, Xunit.MemberData("Rows")] public void Each(int value) { }
            }

            public sealed class SmallShelfTests : ShelfTests
            {
                public static IEnumerable<object[]> Rows => new[] { new object[] { 1 } };
            }
            """);
        string[] rows = read ? ["csharp:/P/SmallShelfTests.Rows"] : [];
        string[] marks = untold ? ["'xunit.v3.core' tells no release it is of - no informational version that is a release's number - a prerelease's is none -, nor an assembly version its framework stamps with its release - so its framework's rule of a data source is not read, and the member is found by its name"] : [];

        Assert.Equal(rows, CSharpTrees.Targets(bound, "csharp:/P/ShelfTests.Each(int)", "Rows"));
        Assert.Equal(marks, (bound.Dynamic ?? []).Where(one => one.Kind == CSharpExtractor.UntoldRelease).Select(one => one.Why));
    }

    /// <summary>
    /// What each test of a chain of classes finds of its data is found in work linear in the chain: what a class finds of a
    /// source is found from what the class it is built on finds of it, each class read once a source.
    /// </summary>
    [Fact]
    public void WhatEachTestOfAChainOfClassesFindsOfItsData_IsFoundInWorkLinearInTheChain()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = Tested(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    "public class C0 { public static System.Collections.Generic.IEnumerable<object[]> Data => new[] { new object[] { 1 } }; }\n"
                        + CSharpTrees.Each(size, at => $"public class C{at + 1} : C{at} {{ [Xunit.Theory, Xunit.MemberData(\"Data\")] public void T{at + 1}(int value) {{ }} }}\n"),
                    null);
                return () => bound = bind();
            },
            10,
            "finding what each test of a chain of classes finds of its data");

        Assert.All(Enumerable.Range(1, 30), at => Assert.Equal(["csharp:/Lib/C0.Data"], CSharpTrees.Targets(bound!["Lib/Tests.cs"], $"csharp:/Lib/C{at}.T{at}(int)", "Data")));
    }

    /// <summary>
    /// What the classes of a project find of the data of a test of another project's class they are built on is found in work
    /// linear in that one's chain: the sources each class of the other project inherits found once a class, and what a class
    /// finds of a source from what the class it is built on finds.
    /// </summary>
    [Fact]
    public void WhatTheClassesOfAProjectFindOfTheDataOfAnotherProjectsTest_IsFoundInWorkLinearInItsChain()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = Tested(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    "public class C0 { [Xunit.Theory, Xunit.MemberData(\"Data\")] public void T(int value) { } }\n" + CSharpTrees.Each(size, at => $"public class C{at + 1} : C{at} {{ }}\n"),
                    CSharpTrees.Each(size, at => $"public sealed class L{at} : C{at} {{ public static System.Collections.Generic.IEnumerable<object[]> Data => new[] {{ new object[] {{ 1 }} }}; }}\n"));
                return () => bound = bind();
            },
            10,
            "finding what the classes of a project find of another project's test's data");

        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/App/L{at}.Data").Order(StringComparer.Ordinal),
            bound!["App/Leaves.cs"].Edges!.Where(edge => edge.From == "csharp:/Lib/C0.T(int)" && edge.Kind == CodeEdgeKinds.Uses).Select(edge => edge.To).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What many tests of a class find of their data on the interfaces it has is found once for them all: what a source finds
    /// on a class is kept, so the class's interfaces are asked once a source, however many tests name it.
    /// </summary>
    [Fact]
    public void WhatManyTestsOfAClassFindOfTheirDataOnItsInterfaces_IsFoundInWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = Tested(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    "public interface I0 { static System.Collections.Generic.IEnumerable<object[]> Data => new[] { new object[] { 1 } }; }\n"
                        + CSharpTrees.Each(size, at => $"public interface I{at + 1} {{ }}\n")
                        + "public class Shelf : I0" + CSharpTrees.Each(size, at => $", I{at + 1}") + "\n{\n"
                        + CSharpTrees.Each(size, at => $"    [Xunit.Theory, Xunit.MemberData(\"Data\")] public void T{at}(int value) {{ }}\n") + "}\n",
                    null);
                return () => bound = bind();
            },
            10,
            "finding what many tests of a class find of their data on its interfaces");

        Assert.All(Enumerable.Range(0, 30), at => Assert.Equal(["csharp:/Lib/I0.Data"], CSharpTrees.Targets(bound!["Lib/Tests.cs"], $"csharp:/Lib/Shelf.T{at}(int)", "Data")));
    }

    /// <summary>
    /// The tests of a chain of data attribute classes - each built on the one before it, each given to one test with the type
    /// its cases are on - are read in work linear in the chain: what each class's chain answers - the framework's attribute it
    /// is built on, the rule its data is found by, the property its named argument sets - is found from its base's answer and
    /// kept for every file the binder reads, never walked again for each use.
    /// </summary>
    [Fact]
    public void TheTestsOfAChainOfDataAttributeClasses_AreReadInWorkLinearInTheChain()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var bind = Tested(
                    temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    "public static class Cases { public static System.Collections.Generic.IEnumerable<object[]> Rows => new[] { new object[] { 1 } }; }\n"
                        + "public class D0Attribute(string name) : Xunit.v3.MemberDataAttributeBase(name, new object[0]) { }\n"
                        + CSharpTrees.Each(size, at => $"public class D{at + 1}Attribute(string name) : D{at}Attribute(name) {{ }}\n")
                        + "public class ChainTests\n{\n"
                        + CSharpTrees.Each(size, at => $"    [Xunit.Theory, D{at + 1}(\"Rows\", MemberType = typeof(Cases))] public void T{at + 1}(int value) {{ }}\n")
                        + "}\n",
                    null);
                return () => bound = bind();
            },
            10,
            "reading the tests of a chain of data attribute classes");

        Assert.All(Enumerable.Range(1, 30), at => Assert.Equal(["csharp:/Lib/Cases.Rows"], CSharpTrees.Targets(bound!["Lib/Tests.cs"], $"csharp:/Lib/ChainTests.T{at}(int)", "Rows")));
    }

    /// <summary>
    /// What binds <paramref name="files"/>, each a file of the repository written in <paramref name="root"/> by its name, as
    /// <see cref="CSharpTrees.Binding(string, ValueTuple{string, string}[])"/> binds them, the library compiled against NUnit's
    /// stand-in (<see cref="LibraryStandIns.CompiledNUnit"/>) and, where given, the assembly <paramref name="vendor"/> is
    /// compiled to - code outside the repository built on NUnit's - each an assembly of its own, none of the repository's.
    /// </summary>
    private static Func<IReadOnlyDictionary<string, FileExtract>> OnNUnit(string root, string? vendor, params (string Name, string Text)[] files)
    {
        var packages = Path.Combine(root, "packages");
        var nunit = Path.Combine(packages, LibraryStandIns.NUnit + ".dll");
        Directory.CreateDirectory(packages);
        File.WriteAllBytes(nunit, LibraryStandIns.CompiledNUnit());
        List<string> references = [$"/reference:\"{nunit}\""];

        if (vendor is not null)
        {
            var built = Path.Combine(packages, "Vendor.dll");
            File.WriteAllBytes(built, MsbuildDouble.Emit("Vendor", vendor, null, null, LibraryStandIns.CompiledNUnit()));
            references.Add($"/reference:\"{built}\"");
        }

        foreach (var (name, text) in files)
        {
            File.WriteAllText(Path.Combine(root, name), text);
        }

        var bind = CSharpTrees.Bind(root, [CSharpTrees.Project(Path.Combine(root, "Tree.csproj"), [CSharpTrees.Library("net10.0", [.. references, .. files.Select(file => file.Name)])])], files.Select(file => file.Name));

        return () => bind.Of(null);
    }

    /// <summary>
    /// What binds <paramref name="lib"/>, the one file of a project Lib below <paramref name="root"/>, and <paramref name="app"/>,
    /// where given, the one file of a project App that references Lib - compiled first against the framework's own assemblies
    /// and xUnit v3's stand-in (<see cref="MsbuildDouble.XunitSource"/>), of the release whose rules are read.
    /// </summary>
    private static Func<IReadOnlyDictionary<string, FileExtract>> Tested(string root, string lib, string? app)
    {
        var xunit = Path.Combine(root, "packages", "xunit.v3.core.dll");
        var libProject = Path.Combine(root, "Lib", "Lib.csproj");
        var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
        Directory.CreateDirectory(Path.Combine(root, "packages"));
        Directory.CreateDirectory(Path.Combine(root, "Lib"));
        File.WriteAllBytes(xunit, MsbuildDouble.Emit("xunit.v3.core", MsbuildDouble.XunitSource));
        File.WriteAllText(Path.Combine(root, "Lib", "Tests.cs"), lib);
        List<CSharpProjectSources> projects = [CSharpTrees.Project(libProject, [CSharpTrees.Library("net10.0", $"/reference:\"{xunit}\"", "Tests.cs") with { Outputs = [libOut] }])];
        List<string> files = ["Lib/Tests.cs"];

        if (app is not null)
        {
            Directory.CreateDirectory(Path.Combine(root, "App"));
            File.WriteAllText(Path.Combine(root, "App", "Leaves.cs"), app);
            projects.Add(CSharpTrees.Project(Path.Combine(root, "App", "App.csproj"), [CSharpTrees.Library("net10.0", $"/reference:\"{xunit}\"", $"/reference:\"{libOut}\"", "Leaves.cs") with { References = [new CSharpReference(libOut, libProject)] }]));
            files.Add("App/Leaves.cs");
        }

        var bind = CSharpTrees.Bind(root, projects, files);

        return () => bind.Of(null);
    }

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
    /// What two builds of a file each make alike - the marks of what finds declarations as it runs - is one fact by its contents,
    /// kept once where their reads are joined: the joined read holds as many as either build's alone.
    /// </summary>
    [Fact]
    public void WhatTwoBuildsOfAFileEachMakeAlike_IsKeptOnce_ByItsContents()
    {
        using var temp = new TempDirectory();
        var project = temp.Combine("Makes", "Makes.csproj");
        temp.WriteFile(temp.Combine("Makes", "Makes.cs"), "public static class Makes\n{\n    public static object? Find() => typeof(Makes).GetMethod(\"Find\");\n}\n");

        var one = Bound(Build("net10.0"));
        var two = Bound(Build("net8.0"), Build("net10.0"));

        Assert.NotEmpty(one.Dynamic);
        Assert.Equal(one.Dynamic, two.Dynamic);

        FileExtract Bound(params CSharpBuild[] builds) => CSharpTrees.Bind(temp.Path, [CSharpTrees.Project(project, builds)], "Makes/Makes.cs").Of(null)["Makes/Makes.cs"];

        static CSharpBuild Build(string target) => CSharpTrees.Library(target, "/nullable:enable", "Makes.cs");
    }
}
