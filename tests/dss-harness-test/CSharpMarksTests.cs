using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What C#'s implementation says for a change to be followed to the tests it affects, besides the paths its code makes
/// (<see cref="CSharpPathsTests"/>): what a runner lists each test by, what is run around one, what a test is given by a
/// name, and where code is found by none (<see cref="CSharpMarks"/>).
/// </summary>
public sealed class CSharpMarksTests
{
    /// <summary>
    /// xUnit's tests are listed by their names, with the title a constant gives them - the attribute's, put together or not,
    /// and none where code makes it - whether they have cases, and their traits, their type's first, each once.
    /// </summary>
    [Fact]
    public void AnXUnitTest_IsListedByItsName_WithItsTitleItsCasesAndItsTraits()
    {
        var extract = Read("""
            using Xunit;
            namespace App;

            [Trait("Area", "shop")]
            public class CartTests
            {
                [Fact]
                public void Adds() { }

                [Fact(DisplayName = "Removes " + "an item", Skip = "later"), Trait("Kind", "slow"), Trait("Area", "shop")]
                public void Removes() { }

                [Fact(DisplayName = Title)]
                public void Titled() { }

                [Theory(DisplayName = "Adds each")]
                [InlineData(1), InlineData(2)]
                public void Each(int count) { }

                [Theory, MemberData(nameof(Rows))]
                public void Sourced(int count) { }

                [InlineData(1)]
                public void Untested(int count) { }
            }
            """);

        Assert.Equal(
            [
                Row("Adds()"),
                Row("Removes()", title: "Removes an item", tags: "Area=shop,Kind=slow"),
                Row("Titled()"),
                Row("Each(int)", title: "Adds each", cases: true),
                Row("Sourced(int)", cases: true),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(RunnerTestRow.Of(extract).Select(row => row.Id), extract.Nodes.Where(node => node.Test).Select(node => node.Id.Whole()));
        Assert.Null(extract.Problem("csharp", 25));

        static RunnerTestRow Row(string tail, string? title = null, bool cases = false, string tags = "Area=shop")
            => new($"csharp:App.CartTests.{tail}", CodeTestFrameworks.XUnit, tail[..tail.IndexOf('(', StringComparison.Ordinal)], Title: title, Cases: cases, Tags: tags);
    }

    /// <summary>
    /// xUnit prints each case by the title its data gives, in the place of the test's own, and adds what tells the case, so
    /// a test has that title, and its cases, where all its data gives the one; else it has its own, where that is a
    /// constant whole. A case's label is no title, and neither is a property xUnit's data does not have.
    /// </summary>
    [Fact]
    public void AnXUnitTestsData_TitlesIt_WhereAllOfItGivesOneTitle()
    {
        var extract = Read("""
            using Xunit;
            class T
            {
                [Theory, InlineData(1, TestDisplayName = "One")] void A(int a) { }
                [Theory(DisplayName = "Own"), InlineData(1, TestDisplayName = "All"), MemberData(nameof(Rows), TestDisplayName = "A" + "ll")] void B(int a) { }
                [Theory(DisplayName = "Own"), InlineData(1, TestDisplayName = "One"), InlineData(2, TestDisplayName = "Two")] void C(int a) { }
                [Theory(DisplayName = "Own"), InlineData(1, TestDisplayName = "One"), ClassData(typeof(Rows))] void D(int a) { }
                [Theory, InlineData(1, Label = "One")] void E(int a) { }
                [Theory, InlineData(1, DisplayName = "One")] void F(int a) { }
                [Theory, InlineData(1, TestDisplayName = "")] void G(int a) { }
                [Test, TestCase(1, TestDisplayName = "One")] void H(int a) { }
                [Theory(DisplayName = "Own " + Title), InlineData(1)] void I(int a) { }
            }
            """);

        Assert.Equal(
            [
                Row("A", "One"), Row("B", "All"), Row("C", "Own"), Row("D", "Own"), Row("E", null), Row("F", null), Row("G", null),
                Row("H", null) with { Frameworks = CodeTestFrameworks.NUnit }, Row("I", null),
            ],
            RunnerTestRow.Of(extract));

        static RunnerTestRow Row(string name, string? title) => new($"csharp:T.{name}(int)", CodeTestFrameworks.XUnit, name, Title: title, Cases: true);
    }

    /// <summary>
    /// The tests of a type hold the tags it gives them once between them: one with none of its own, or only with some of
    /// those, holds the same ones, and one with its own those before them.
    /// </summary>
    [Fact]
    public void ATypesTests_HoldTheTagsItGivesThemOnce()
    {
        var extract = Read("""
            [Trait("Area", "shop"), Trait("Kind", "slow")]
            class Tests
            {
                [Fact] void A() { }
                [Fact] void B() { }
                [Fact, Trait("Kind", "slow")] void C() { }
                [Fact, Trait("Kind", "own")] void D() { }
            }
            """);
        var tags = extract.Nodes.Where(node => node.Listed is not null).Select(node => Assert.IsType<CodeTestNames<string>>(node.Listed!.Tags)).ToList();

        Assert.Equal(4, tags.Count);
        Assert.Equal("Area=shop,Kind=slow", string.Join(',', tags[0]));
        Assert.Same(tags[0], tags[1]);
        Assert.Same(tags[0], tags[2]);
        Assert.Equal("Kind=own", tags[3].Name);
        Assert.Same(tags[0], tags[3].Before);
    }

    /// <summary>
    /// NUnit's tests are listed by their names - each attribute of its that makes one, and those that make cases of one,
    /// its parameters' among them - with their categories, their type's first; the one case a test has gives it its title,
    /// and no other does: not one of two, one beside a source of more, nor one NUnit fills.
    /// </summary>
    [Fact]
    public void AnNUnitTest_IsListedByItsName_AndItsOneCaseGivesItItsTitle()
    {
        var extract = Read("""
            using NUnit.Framework;
            namespace App;

            [TestFixture, Category("shop")]
            public class CartTests
            {
                [Test]
                public void Adds() { }

                [TestCase(1, TestName = "One item")]
                public void One(int count) { }

                [TestCase(1, TestName = "First"), TestCase(2)]
                public void Two(int count) { }

                [TestCase(1, TestName = "{m} of one")]
                public void Filled(int count) { }

                [TestCase(1, TestName = "One of many"), TestCaseSource(nameof(Rows)), Category("slow")]
                public void Sourced(int count) { }

                [Test]
                public void Valued([Values] bool first) { }

                [Pairwise]
                public void Paired() { }

                [Theory]
                public void Proved() { }
            }
            """);

        Assert.Equal(
            [
                Row("Adds()"),
                Row("One(int)", title: "One item"),
                Row("Two(int)", cases: true),
                Row("Filled(int)", cases: true),
                Row("Sourced(int)", cases: true, tags: "shop,slow"),
                Row("Valued(bool)", cases: true),
                Row("Paired()", cases: true),
                Row("Proved()", cases: true),
            ],
            RunnerTestRow.Of(extract));
        Assert.DoesNotContain(extract.Nodes, node => node.Kind == CodeNodeKinds.Type && node.Test);

        static RunnerTestRow Row(string tail, string? title = null, bool cases = false, string tags = "shop")
            => new($"csharp:App.CartTests.{tail}", CodeTestFrameworks.NUnit, tail[..tail.IndexOf('(', StringComparison.Ordinal)], Title: title, Cases: cases, Tags: tags);
    }

    /// <summary>
    /// MSTest's tests are listed by their names, as only a test class runs them - a type marked one, by an attribute built
    /// on MSTest's among them - with the title their attribute or their one row gives them, where it is not blank, and
    /// their categories.
    /// </summary>
    [Fact]
    public void AnMSTestTest_IsListedByItsName_AndRunByATestClassAlone()
    {
        var extract = Read("""
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            namespace App;

            [TestClass]
            public class CartTests
            {
                [TestMethod]
                public void Adds() { }

                [TestMethod("Removes an item"), TestCategory("slow")]
                public void Removes() { }

                [TestMethod(DisplayName = "Empties it")]
                public void Empties() { }

                [DataTestMethod]
                public void Each() { }

                [TestMethod, DataRow(1, DisplayName = "One item")]
                public void One(int count) { }

                [TestMethod, DataRow(1, DisplayName = "First"), DataRow(2)]
                public void Two(int count) { }

                [TestMethod, DataRow(1, DisplayName = " ")]
                public void Blank(int count) { }

                [STATestMethod]
                public void Alone() { }
            }

            [STATestClass]
            public class WindowTests { }

            public class Helpers { }
            """);

        Assert.Equal(
            [
                Row("Adds()"),
                Row("Removes()", title: "Removes an item", tags: "slow"),
                Row("Empties()", title: "Empties it"),
                Row("Each()", cases: true),
                Row("One(int)", title: "One item"),
                Row("Two(int)", cases: true),
                Row("Blank(int)", cases: true),
                Row("Alone()"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["csharp:App.CartTests", "csharp:App.WindowTests"], extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type && node.Test).Select(node => node.Id.Whole()));

        static RunnerTestRow Row(string tail, string? title = null, bool cases = false, string? tags = null)
            => new($"csharp:App.CartTests.{tail}", CodeTestFrameworks.MSTest, tail[..tail.IndexOf('(', StringComparison.Ordinal)], Title: title, Cases: cases, ByType: true, Tags: tags);
    }

    /// <summary>
    /// A test's framework is the one written before its attribute, whatever else says; else the one its attribute's name is
    /// of; and where that is of several, or only ends as one that marks a test does, those its other attributes and then
    /// the file's usings leave - each, where they leave several, and never none.
    /// </summary>
    [Theory]
    [InlineData("", "[Fact]", "xunit")]
    [InlineData("", "[Test]", "nunit")]
    [InlineData("", "[TestMethod]", "mstest")]
    [InlineData("using NUnit.Framework;", "[Fact]", "xunit")]
    [InlineData("using NUnit.Framework;", "[Xunit.Theory]", "xunit")]
    [InlineData("using Xunit;", "[NUnit.Framework.Theory]", "nunit")]
    [InlineData("using Xunit;", "[global::Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]", "mstest")]
    [InlineData("", "[Theory]", "xunit,nunit")]
    [InlineData("using Xunit.Sdk;", "[Theory]", "xunit")]
    [InlineData("using NUnit.Framework;", "[Theory]", "nunit")]
    [InlineData("using NUnitExtras;", "[Theory]", "xunit,nunit")]
    [InlineData("", "[Theory, InlineData(1)]", "xunit")]
    [InlineData("using NUnit.Framework;", "[Theory, InlineData(1)]", "xunit")]
    [InlineData("using Xunit; using NUnit.Framework;", "[Theory]", "xunit,nunit")]
    [InlineData("", "[WindowsFact]", "xunit")]
    [InlineData("", "[SlowTheory]", "xunit,nunit")]
    [InlineData("", "[RetryTestCase(1)]", "nunit")]
    [InlineData("", "[RetryTestMethod]", "mstest")]
    [InlineData("", "[UiTest]", "xunit,nunit,mstest")]
    [InlineData("using Xunit;", "[UiTest]", "xunit")]
    [InlineData("using Xunit;", "[UiTest, DataRow(1)]", "mstest")]
    [InlineData("", "[Fact, TestMethod]", "xunit,mstest")]
    public void ATestsFramework_IsWhatTellsOne_ElseEachItMayBe(string usings, string attributes, string frameworks)
        => Assert.Equal(frameworks, Assert.Single(RunnerTestRow.Of(Read($"{usings} class T {{ {attributes} void Run(int at) {{ }} }}"))).Frameworks);

    /// <summary>A test's parameters' attributes tell its framework as its own do: NUnit's values make a theory its.</summary>
    [Fact]
    public void AParametersAttribute_TellsItsTestsFramework()
        => Assert.Equal([new RunnerTestRow("csharp:T.Run(int)", "nunit", "Run", Cases: true)], RunnerTestRow.Of(Read("class T { [Theory] void Run([Values] int at) { } }")));

    /// <summary>
    /// An attribute whose class the file declares means what the class it is built on does, down any chain of them and
    /// whatever it is named - one built on itself nothing - and a name that only ends as a framework's marks no test where
    /// another attribute does.
    /// </summary>
    [Fact]
    public void AnAttributeOfTheFilesOwn_MeansWhatItIsBuiltOn()
    {
        var extract = Read("""
            class SlowAttribute : RetryAttribute { }
            class RetryAttribute : Xunit.FactAttribute { }
            class RowsAttribute : MemberDataAttribute { }
            class LoopAttribute : LoopAttribute { }
            class BeforeAttribute : SetUpAttribute { }
            class OtherAttribute : Lib.ScheduledFactAttribute { }
            class GroupAttribute : TestClassAttribute { }

            [Group] class Grouped { }

            class Tests
            {
                [Slow] void Slows() { }
                [Other] void Others() { }
                [Loop] void Loops() { }
                [Before] void Befores() { }
                [Fact, Rows("Values")] void Facts() { }
                [Theory, UnitTest] void Units() { }
            }
            """);

        Assert.Equal(
            [
                new RunnerTestRow("csharp:Tests.Slows()", "xunit", "Slows"),
                new RunnerTestRow("csharp:Tests.Others()", "xunit", "Others"),
                new RunnerTestRow("csharp:Tests.Facts()", "xunit", "Facts", Cases: true),
                new RunnerTestRow("csharp:Tests.Units()", "xunit,nunit", "Units", Cases: true),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["csharp:Grouped"], extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type && node.Test).Select(node => node.Id.Whole()));
        Assert.Equal(["csharp:Tests.Befores()"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()));
        Assert.Equal(["csharp:Tests.Loops()"], extract.Nodes.Where(node => node.Found).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// What the parts of one type in a file say is said of it together: its mark, what makes it one no runner runs, and
    /// the tags each of its tests carries, wherever its part stands; a nested type's tests carry none of its.
    /// </summary>
    [Fact]
    public void ATypesParts_SayWhatItIsTogether()
    {
        var extract = Read("""
            [TestCategory("first")]
            partial class Tests
            {
                [TestMethod, TestCategory("own")] void Runs() { }
                class Inner { [TestMethod] void Nested() { } }
            }

            [TestClass, TestCategory("second")]
            abstract partial class Tests { }
            """);

        Assert.Equal([("csharp:Tests.Runs()", "first,second,own"), ("csharp:Tests.Inner.Nested()", null)], RunnerTestRow.Of(extract).OrderByDescending(row => row.Id, StringComparer.Ordinal).Select(row => (row.Id, row.Tags)));
        Assert.Equal((true, true), (Type(extract).Test, Type(extract).RunsNone));

        static ExtractNode Type(FileExtract extract) => Assert.Single(extract.Nodes, node => node.Id == "csharp:Tests");
    }

    /// <summary>
    /// No runner runs the tests of a type that cannot be made - abstract, an interface, a class whose own or whose outer
    /// type's type parameters nothing fills - nor has a static class any where it holds none here, and no other file a part
    /// of it. NUnit fills them from its fixture attribute's types, one it inherits among them, where the file may be its.
    /// </summary>
    [Theory]
    [InlineData("class T { [Fact] void A() { } }", false)]
    [InlineData("abstract class T { [Fact] void A() { } }", true)]
    [InlineData("interface T { [Test] void A(); }", true)]
    [InlineData("static class T { static void A() { } }", true)]
    [InlineData("static class T { [Fact] static void A() { } }", false)]
    [InlineData("static partial class T { }", false)]
    [InlineData("class T<K> { [Fact] void A() { } }", true)]
    [InlineData("record T<K> { }", true)]
    [InlineData("record struct T<K> { }", false)]
    [InlineData("struct T<K> { }", false)]
    [InlineData("class Outer<K> { class T { } }", true)]
    [InlineData("[TestFixture(typeof(int))] class T<K> { }", false)]
    [InlineData("[TestFixture<int>] class T<K> { }", false)]
    [InlineData("[TestFixture(TypeArgs = new[] { typeof(int) })] class T<K> { }", false)]
    [InlineData("[TestFixtureSource(nameof(Kinds))] class T<K> { }", false)]
    [InlineData("[TestFixture] class T<K> { }", true)]
    [InlineData("[TestFixture(Category = \"slow\")] class T<K> { }", true)]
    [InlineData("class T<K> : Cases { }", false)]
    [InlineData("class T<K> : ICases { }", true)]
    [InlineData("using NUnit.Framework; class T<K> : Cases { }", false)]
    [InlineData("using Xunit; class T<K> : Cases { }", true)]
    [InlineData("using Xunit; [TestFixture(typeof(int))] class T<K> { }", true)]
    public void ATypeWhoseTestsNoRunnerRuns_IsOneThatCannotBeMade_OrAStaticOneWithNone(string text, bool runsNone)
        => Assert.Equal(runsNone, Assert.Single(Read(text).Nodes, node => node.Kind == CodeNodeKinds.Type && CSharpExtractor.Plain(node.Name) == "T").RunsNone);

    /// <summary>
    /// No value is made of a type itself that is abstract, an interface or static, whichever of its parts says so and
    /// whatever it holds; one is of any other, and so of an open generic class, though no runner runs its tests.
    /// </summary>
    [Theory]
    [InlineData("class T { }", false)]
    [InlineData("abstract class T { }", true)]
    [InlineData("abstract record T { }", true)]
    [InlineData("abstract class T<K> { }", true)]
    [InlineData("interface T { }", true)]
    [InlineData("static class T { }", true)]
    [InlineData("static class T { [Fact] static void A() { } }", true)]
    [InlineData("abstract partial class T { } partial class T { }", true)]
    [InlineData("partial class T { } abstract partial class T { }", true)]
    [InlineData("static partial class T { } partial class T { }", true)]
    [InlineData("partial interface T { } interface T { }", true)]
    [InlineData("partial class T { }", false)]
    [InlineData("class T<K> { }", false)]
    [InlineData("class Outer<K> { class T { } }", false)]
    [InlineData("abstract class Outer { class T { } }", false)]
    [InlineData("sealed record T { }", false)]
    [InlineData("struct T { }", false)]
    [InlineData("enum T { }", false)]
    [InlineData("delegate void T();", false)]
    public void ATypeNoValueIsMadeOfItself_IsAbstract_AnInterface_OrStatic(string text, bool unmade)
        => Assert.Equal(unmade, Assert.Single(Read(text).Nodes, node => node.Kind == CodeNodeKinds.Type && CSharpExtractor.Plain(node.Name) == "T").Unmade);

    /// <summary>A generic base whose tests no runner runs of itself is reached from the type of another file that fills it, which a runner runs them of.</summary>
    [Fact]
    public void AGenericBasesTests_AreReachedFromTheTypeThatFillsIt()
    {
        var linked = Link(
            ("tests/Cases.cs", "public class Cases<T> { [Fact] public void Runs() { } }"),
            ("tests/Numbers.cs", "public class Numbers : Cases<int> { }"));

        Assert.Contains(linked.Edges, edge => edge is { From: "csharp:Numbers", To: "csharp:Cases`1", Kind: CodeEdgeKinds.Inherits });
    }

    /// <summary>
    /// What runs whenever its type is made, unmade or tested is run with what holds it: constructors and finalizers, the
    /// value a value's own field or property is declared with - but no static one's, nor a constant's, which no value's
    /// making runs - <c>Dispose</c>, <c>DisposeAsync</c> and <c>InitializeAsync</c>, each framework's set-ups and
    /// clean-ups, and the values NUnit's theories are given; and a test that is named as one is a test alone.
    /// </summary>
    [Fact]
    public void WhatRunsAroundATypesTests_IsRunWithWhatHoldsIt()
    {
        var extract = Read("""
            class T : IDisposable
            {
                [Datapoint] public int Zero;
                [DatapointSource] public int[] Many => [];
                public int Plain;
                public int Set = 1;
                public int Got { get; } = 1;
                public int Read => 1;
                public static int Shared = 1;
                public static int Kept { get; } = 1;
                public const int Most = 1;
                T() { }
                static T() { }
                ~T() { }
                void IDisposable.Dispose() { }
                protected virtual void Dispose(bool disposing) { }
                public ValueTask DisposeAsync() => default;
                public ValueTask InitializeAsync() => default;
                public ValueTask InitializeAsync(int count) => default;
                public static void Dispose(T one) { }
                [SetUp] public void A() { }
                [TearDown] public void B() { }
                [OneTimeSetUp] public void C() { }
                [OneTimeTearDown] public void D() { }
                [TestInitialize] public void E() { }
                [TestCleanup] public void F() { }
                [ClassInitialize] public static void G(TestContext context) { }
                [ClassCleanup] public static void H() { }
                public void Other() { }
                [Fact] public void Dispose(string text) { }
            }
            """);

        Assert.Equal(
            [
                "Zero", "Many", "Set", "Got", "T()", "static T()", "~T()", "IDisposable.Dispose()", "Dispose(bool)", "DisposeAsync()", "InitializeAsync()",
                "A()", "B()", "C()", "D()", "E()", "F()", "G(TestContext)", "H()",
            ],
            extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()["csharp:T.".Length..]));
        Assert.DoesNotContain(extract.Nodes, node => node.WithProject || node.Found);
        Assert.True(extract.Nodes.Single(node => node.Id == "csharp:T.Dispose(string)").Test);
    }

    /// <summary>
    /// What C# runs by a contract and by no name the code writes is run with what holds it, so a change to it reaches the
    /// code that uses its type: an operator, a conversion, an indexer, the methods a <c>foreach</c>, a deconstruction and
    /// an <c>await</c> call, and those every value's equality, hashing, ordering and printing call - an instance's, and
    /// no static method of those names.
    /// </summary>
    [Fact]
    public void WhatTheLanguageRunsByAContract_IsRunWithWhatHoldsIt()
    {
        var extract = Read("""
            class Money : IEnumerable<int>
            {
                public static Money operator +(Money left, Money right) => left;
                public static implicit operator int(Money money) => 0;
                public static explicit operator Money(int cents) => new();
                public int this[int at] => at;
                public IEnumerator<int> GetEnumerator() => null;
                public void Deconstruct(out int cents) => cents = 0;
                public Awaiter GetAwaiter() => default;
                public override bool Equals(object? other) => false;
                public override int GetHashCode() => 0;
                public override string ToString() => "";
                public int CompareTo(Money? other) => 0;
                public static bool Equals(Money left, Money right) => false;
                public void Add() { }
            }
            """);

        Assert.Equal(
            [
                "operator +(Money,Money)", "implicit operator int(Money)", "explicit operator Money(int)", "this[int]", "GetEnumerator()", "Deconstruct(out int)",
                "GetAwaiter()", "Equals(object?)", "GetHashCode()", "ToString()", "CompareTo(Money?)",
            ],
            extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()["csharp:Money.".Length..]));
    }

    /// <summary>
    /// What runs for the whole project is run with it: NUnit's <c>[SetUpFixture]</c> types, MSTest's set-ups of an assembly
    /// and of every test, a <c>[ModuleInitializer]</c> - and the attributes of the assembly and the module, a member of the
    /// file's own over their lines that holds what they name and their strings.
    /// </summary>
    [Fact]
    public void WhatRunsForTheWholeProject_IsRunWithIt_AndSoAreTheAssemblysAttributes()
    {
        const string Text = """
            using Xunit;

            [assembly: AssemblyFixture(typeof(Database))]
            [module: Labelled("all " + "of it", Reader = nameof(Database.Read))]

            class Database { public static void Read() { } }

            [SetUpFixture]
            class Everything { [OneTimeSetUp] public void Starts() { } }

            class Project
            {
                [AssemblyInitialize] public static void A(TestContext context) { }
                [AssemblyCleanup] public static void B() { }
                [GlobalTestInitialize] public static void C(TestContext context) { }
                [GlobalTestCleanup] public static void D(TestContext context) { }
                [ModuleInitializer] internal static void E() { }
                internal static void F() { }
            }
            """;
        const string Unit = "csharp:tests/Project.cs:[assembly]";
        var extract = Read(Text, "tests/Project.cs");

        Assert.Equal(
            [Unit, "csharp:Everything", "csharp:Project.A(TestContext)", "csharp:Project.B()", "csharp:Project.C(TestContext)", "csharp:Project.D(TestContext)", "csharp:Project.E()"],
            extract.Nodes.Where(node => node.WithProject).Select(node => node.Id.Whole()));
        Assert.Equal(["csharp:Everything.Starts()"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()));

        var unit = extract.Nodes.Single(node => node.Id == Unit);

        Assert.Equal((CodeNodeKinds.Member, "attributes", "[assembly]", 3, 4, null), (unit.Kind, unit.SubKind, unit.Name, unit.Start, unit.End, unit.Parent));
        Assert.Equal([new LiteralRow("all ", 4, Unit), new LiteralRow("of it", 4, Unit)], LiteralRow.Of(extract));
        Assert.Contains(new ExtractReference(Unit, CodeEdgeKinds.References, "AssemblyFixtureAttribute", 3), extract.References);
        Assert.Null(extract.Problem("csharp", 19));

        var linked = Link(("tests/Project.cs", Text));

        Assert.Contains(linked.Edges, edge => edge is { From: Unit, To: "csharp:Database", Kind: CodeEdgeKinds.References, Line: 3 });
        Assert.Contains(linked.Edges, edge => edge is { From: Unit, To: "csharp:Database.Read()", Kind: CodeEdgeKinds.Uses, Line: 4 });
        Assert.DoesNotContain(Read("class A { }").Nodes, node => node.WithProject);
    }

    /// <summary>
    /// What an attribute hands to code that finds it is found: a type, a method, a property, a field, an enum member, a
    /// delegate and a record's property that carry one which is no framework's and more than a description to the compiler
    /// or a reader - whatever it is named, and never a test, nor a type of tests, for any of theirs.
    /// </summary>
    [Fact]
    public void WhatAnAttributeHandsOn_IsFound_AndNoTestIs()
    {
        var extract = Read("""
            [Route("carts")]
            class Carts
            {
                [HttpGet] public void Get() { }
                [Obsolete, MethodImpl(256)] public void Old() { }
                [JsonPropertyName("count")] public int Count;
                [Key] public int Id { get; set; }
                [Handled] public event Action Changed { add { } remove { } }
                public void Plain([FromBody] int given) { }
            }

            enum Kinds { [EnumMember(Value = "one")] One, [Description("two")] Two }
            [Handles] delegate void Handler();
            record Point([property: Named] int X, int Y);
            [Serializable] class Kept { }
            [Flags] enum Bits { None }
            [DebuggerDisplay("{Name}")] struct Shown { }

            [TestClass, Owned] class Marked { }
            [Owned] class Holds { [Fact, Owned] public void A() { } [InlineData(1)] public void B(int b) { } }
            [SetUpFixture, Owned] class Project { [SetUp, Owned] public void Before() { } [ModuleInitializer, Owned] internal static void Loads() { } }
            """);

        Assert.Equal(
            ["Carts", "Carts.Get()", "Carts.Count", "Carts.Id", "Carts.Changed", "Kinds.One", "Handler", "Point.X", "Kept"],
            extract.Nodes.Where(node => node.Found).Select(node => node.Id.Whole()["csharp:".Length..]));
    }

    /// <summary>The statements at a file's top are what its top does, and nothing a declaration holds is.</summary>
    [Fact]
    public void TheStatementsAtAFilesTop_AreWhatItsTopDoes()
    {
        var extract = Read("[assembly: Labelled]\nSystem.Console.WriteLine();\nclass A { void M() { } }\n");

        Assert.Equal(["csharp:src/T.cs:Program.<Main>$(string[])"], extract.Nodes.Where(node => node.Top).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// A program begins at a static Main the compiler takes for one - of no type parameter, taking nothing or a string[]
    /// alone, returning nothing, an int or a task of one, however nullable its strings or its task are written and whatever
    /// alias of the file names them, or where it writes a type as a name the file cannot read, which may be a global alias
    /// another file declares - and at a file's top statements; at no other Main, nor at a declaring half, nor at one that
    /// returns an int?, what an alias names otherwise, or a type the file declares.
    /// </summary>
    [Fact]
    public void AProgram_BeginsAtAMainTheCompilerTakes_AndAtAFilesTopStatements()
    {
        var extract = Read("""
            using System.Threading.Tasks;
            using Code = System.Int32;
            using Args = string[];
            using Text = string;
            namespace App;
            static class Program { static int Main(string[] args) => 0; }
            class Second { public static void Main() { } }
            class Third { static async Task<int> Main() => await Task.FromResult(0); }
            class Fourth { static System.Threading.Tasks.Task Main(string[] args) => Task.CompletedTask; }
            class Instance { void Main(string[] args) { } }
            class Counted { static void Main(int count) { } }
            class Grid { static void Main(string[,] cells) { } }
            class Named { static string Main() => ""; }
            class Generic<T> { static void Main() { } }
            class Method { static void Main<T>() { } }
            partial class Split { static partial void Main(); }
            class Mains { static void Mains() { } }
            class Annotated { static int Main(string[]? args) => 0; }
            class Elements { static void Main(string?[] args) { } }
            class Aliased { static Code Main() => 0; }
            class AliasedArgs { static void Main(Args args) { } }
            class Later { static Task? Main() => null; }
            class Maybe { static int? Main() => 0; }
            class Wrong { static Text Main() => ""; }
            class Global { static void Main(Strings args) { } }
            class GlobalElements { static void Main(Word[] args) { } }
            class GlobalExit { static Exit Main() => default!; }
            class GlobalLater { static Task<Exit> Main() => null!; }
            class Own { static Second Main() => null!; }
            """);

        Assert.Equal(
            [
                "csharp:App.Program.Main(string[])", "csharp:App.Second.Main()", "csharp:App.Third.Main()", "csharp:App.Fourth.Main(string[])",
                "csharp:App.Annotated.Main(string[]?)", "csharp:App.Elements.Main(string?[])", "csharp:App.Aliased.Main()", "csharp:App.AliasedArgs.Main(Args)",
                "csharp:App.Later.Main()", "csharp:App.Global.Main(Strings)", "csharp:App.GlobalElements.Main(Word[])",
                "csharp:App.GlobalExit.Main()", "csharp:App.GlobalLater.Main()",
            ],
            extract.Nodes.Where(node => node.Entry).Select(node => node.Id.Whole()));
        Assert.Equal(["csharp:src/T.cs:Program.<Main>$(string[])"], Read("System.Console.WriteLine();\n").Nodes.Where(node => node.Entry).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// A program of statements at a file's top is of the type the compiler makes to hold them, which a test that runs it
    /// names - or of the file's own part of that type, and then of no other.
    /// </summary>
    [Fact]
    public void AProgramOfTopLevelStatements_IsNamedByItsType()
    {
        const string Test = "class ShopTests : IClassFixture<WebApplicationFactory<Program>> { }";
        const string Made = "csharp:src/Shop/Program.cs:Program";

        var linked = Link(("src/Shop/Program.cs", "Run();\nstatic void Run() { }\n"), ("tests/ShopTests.cs", Test));

        Assert.Contains(linked.Edges, edge => edge is { From: "csharp:ShopTests", To: Made, Kind: CodeEdgeKinds.References });
        Assert.Contains(linked.Edges, edge => edge is { From: Made, To: $"{Made}.<Main>$(string[])", Kind: CodeEdgeKinds.Contains });

        var written = Link(("src/Shop/Program.cs", "Run();\nstatic void Run() { }\npublic partial class Program { }\n"), ("tests/ShopTests.cs", Test));

        Assert.Equal(["csharp:Program"], written.Edges.Where(edge => edge is { From: "csharp:ShopTests", Kind: CodeEdgeKinds.References }).Select(edge => edge.To));
    }

    /// <summary>
    /// What reflection finds or makes is marked where the code asks for it, as what may make any type: a value made of a
    /// type, an assembly loaded or handed on, a type or a member named by a string, a type's members, an assembly's types,
    /// a generic made of types, and a call that takes types from an assembly by its name - through a <c>?.</c> and past a
    /// null-forgiving mark alike, and, by a name no other type has a member of, on a value of any type.
    /// </summary>
    [Fact]
    public void WhatReflectionFindsOrMakes_IsMarkedWhereTheCodeAsks()
    {
        var extract = Read("""
            class Finds
            {
                object[] All(Type type, Assembly assembly, object value, IServiceProvider services, MethodInfo method, Plugins plugins) =>
                [
                    Activator.CreateInstance(type),
                    ActivatorUtilities.GetServiceOrCreateInstance(services, type),
                    assembly.CreateInstance("App.Cart"),
                    typeof(Finds).Assembly.CreateInstance("App.Cart"),
                    Assembly.LoadFrom("Shop.dll").CreateInstance("App.Cart"),
                    AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName("Shop")),
                    Type.GetType("App.Cart"),
                    assembly.GetType("App.Cart"),
                    value.GetType().GetField("count", BindingFlags.NonPublic),
                    type.GetTypeInfo().GetDeclaredMethod("Add"),
                    type.GetMethods(),
                    unknown.GetProperties(BindingFlags.Public),
                    type.GetConstructor([typeof(int)]),
                    assembly.GetTypes(),
                    assembly.DefinedTypes,
                    assembly?.ExportedTypes,
                    type.MakeGenericType(typeof(int)),
                    RuntimeHelpers.GetUninitializedObject(type),
                    Register(Assembly.GetExecutingAssembly()),
                    Register(typeof(Finds).Assembly),
                    Register(value.GetType().Assembly),
                    AppDomain.CurrentDomain.GetAssemblies(),
                    services.AddValidatorsFromAssemblyContaining<Finds>(),
                    Assembly.GetEntryAssembly()!.CreateInstance("App.Cart"),
                    Register(type?.Assembly),
                    method.MakeGenericMethod(type),
                    plugins.LoadFromAssemblyPath("Shop.dll"),
                ];
            }
            """);

        Assert.Equal(
            [
                (5, "a type made by Activator.CreateInstance"),
                (6, "a type made by ActivatorUtilities.GetServiceOrCreateInstance"),
                (7, "a type made by assembly.CreateInstance"),
                (8, "a type made by Assembly.CreateInstance"),
                (9, "a type made by Assembly.CreateInstance"),
                (9, "an assembly loaded (LoadFrom)"),
                (10, "an assembly loaded (LoadFromAssemblyName)"),
                (11, "a type named by a string to reflection (GetType)"),
                (12, "a type named by a string to reflection (GetType)"),
                (13, "a member named by a string to reflection (GetField)"),
                (14, "a member named by a string to reflection (GetDeclaredMethod)"),
                (15, "a type's members (GetMethods)"),
                (16, "a type's members (GetProperties)"),
                (17, "a type's members (GetConstructor)"),
                (18, "an assembly's types (GetTypes)"),
                (19, "an assembly's types (DefinedTypes)"),
                (20, "an assembly's types (ExportedTypes)"),
                (21, "a generic made of types (MakeGenericType)"),
                (22, "a type made by GetUninitializedObject"),
                (23, "an assembly handed on (GetExecutingAssembly)"),
                (24, "an assembly handed on (Assembly)"),
                (25, "an assembly handed on (Assembly)"),
                (26, "an assembly handed on (GetAssemblies)"),
                (27, "types taken from an assembly (AddValidatorsFromAssemblyContaining)"),
                (28, "a type made by Assembly.CreateInstance"),
                (29, "an assembly handed on (Assembly)"),
                (30, "a generic made of types (MakeGenericMethod)"),
                (31, "an assembly loaded (LoadFromAssemblyPath)"),
            ],
            extract.Dynamic.Select(mark => (mark.Line, mark.Why)));
        Assert.All(extract.Dynamic, mark => Assert.Equal((CSharpExtractor.Reflection, true, false), (mark.Kind, mark.Reflects, mark.Unread)));
        CodeGraphContract.Signed(new CSharpExtractor(), extract, "src/T.cs");
    }

    /// <summary>
    /// What is none of reflection's, or is linked by what the code names, is not marked: a member <c>nameof</c> names, a
    /// value made of a type argument, a value's own type, an assembly only read, and a member named as one of reflection's
    /// on a value the file says is of another type.
    /// </summary>
    [Fact]
    public void WhatIsNoneOfReflections_IsNotMarked()
    {
        var extract = Read("""
            class Names
            {
                private readonly Registry _registry;

                object[] All(Type type, JsonElement json, object value, Registry given) =>
                [
                    type.GetMethod(nameof(All)),
                    Activator.CreateInstance<Names>(),
                    value.GetType(),
                    unknown.GetType(),
                    typeof(Names).Assembly.Location,
                    Assembly.GetExecutingAssembly().FullName,
                    (typeof(Names).Assembly)!.Location,
                    type?.Assembly?.Location,
                    json.GetProperty("name"),
                    this.GetMethods(),
                    this._registry.GetTypes(),
                    given.DefinedTypes,
                    given.GetType("cart"),
                    new Registry().GetFields(),
                    ((Registry)value).GetInterfaces(),
                    unknown.GetMembers("cart", 2),
                    unknown.GetTypes("cart"),
                    unknown.Load("cart"),
                    unknown.FromBody("cart"),
                ];
            }
            """);

        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// Each branch of a directive the parse leaves out is marked as code it did not read, where its code begins - past
    /// blank lines - at a file's top and in a type alike; a branch of white space, and one a symbol the file defines takes,
    /// is not.
    /// </summary>
    [Fact]
    public void EachBranchLeftOut_IsMarkedWhereItsCodeBegins()
    {
        var extract = Read("""
            #define TAKEN
            #if NET48
            using Old;
            #endif
            class A
            {
            #if DEBUG

                void First() { }
            #elif TRACE
                void Second() { }
            #elif TAKEN
                void Third() { }
            #else
                void Fourth() { }
            #endif
            #if NEVER

            #endif
            }
            """);

        Assert.Equal(["csharp:A", "csharp:A.Third()"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal(
            new[] { 3, 9, 11, 15 }.Select(line => new ExtractDynamic(line, "code under a preprocessor branch the parse does not take", CSharpExtractor.LeftOutBranch) { Unread = true }),
            extract.Dynamic);
    }

    /// <summary>
    /// A type of an xUnit collection reaches what defines it, in any file, by the name both say: a string's, put together
    /// or not, a <c>nameof</c>'s, a constant's of the type that defines it, of another or of the one type of its file that
    /// declares it, or a constant where it is defined in the file that writes it out and its text elsewhere - and nothing
    /// by another name.
    /// </summary>
    [Theory]
    [InlineData("\"Db\"", "\"Db\"", true)]
    [InlineData("\"D\" + \"b\"", "\"Db\"", true)]
    [InlineData("nameof(DbCollection)", "\"DbCollection\"", true)]
    [InlineData("Id", "DbCollection.Id", true)]
    [InlineData("Id", "\"Own\"", true)]
    [InlineData("DbCollection.Id", "App.DbCollection.Id", true)]
    [InlineData("Names.Db", "Names.Db", true)]
    [InlineData("Local.Db", "\"Here\"", true)]
    [InlineData("Only", "Local.Only", true)]
    [InlineData("Only", "\"Lone\"", true)]
    [InlineData("Twice", "\"One\"", false)]
    [InlineData("Twice", "\"Two\"", false)]
    [InlineData("Id", "\"Else\"", false)]
    [InlineData("\"Db\"", "\"db\"", false)]
    [InlineData("\"Db\"", "\"Own\"", false)]
    [InlineData("Names.Db", "Other.Db", false)]
    [InlineData("\"Names.Db\"", "Names.Db", false)]
    public void ATypeOfACollection_ReachesWhatDefinesIt_ByTheNameBothSay(string defined, string said, bool reached)
    {
        var linked = Link(
            ("tests/Db.cs", $$"""
                namespace App;
                static class Local { public const string Db = "Here", Id = "Else", Only = "Lone", Twice = "One"; } static class Second { public const string Twice = "Two"; }

                [CollectionDefinition({{defined}})]
                public class DbCollection : ICollectionFixture<Database>
                {
                    public const string Id = "Own";
                }
                """),
            ("tests/Database.cs", "namespace App;\npublic class Database { }\n"),
            ("tests/Tests.cs", $"namespace App;\n[Collection({said})]\npublic class Tests {{ }}\n"));
        var used = linked.Edges.Where(edge => edge is { From: "csharp:App.Tests", Kind: CodeEdgeKinds.Uses } && edge.To.StartsWith("csharp:App.DbCollection.", StringComparison.Ordinal) && edge.To != "csharp:App.DbCollection.Id").ToList();

        Assert.Equal(reached, used.Count > 0);
        Assert.All(used, edge => Assert.Equal((2, CodeConfidences.Exact), (edge.Line, edge.Confidence)));
        Assert.All(used, edge =>
        {
            // What defines it names its type, and what its bases are made with, as the first that defines one does, or by that.
            var first = Assert.Single(linked.Edges, made => made is { To: "csharp:App.Database", Kind: CodeEdgeKinds.References } && made.From.StartsWith("csharp:App.DbCollection.", StringComparison.Ordinal));

            Assert.Equal((5, CodeConfidences.Exact), (first.Line, first.Confidence));
            Assert.Contains(new CodeEdge(edge.To, "csharp:App.DbCollection", CodeEdgeKinds.References, 4, CodeConfidences.Exact), linked.Edges);
            Assert.True(edge.To == first.From || linked.Edges.Contains(new CodeEdge(edge.To, first.From, CodeEdgeKinds.References, 4, CodeConfidences.Exact)), edge.To);
        });
    }

    /// <summary>
    /// A type that defines several collections says what its bases are made with once: its first definition names them, and
    /// each other names that one, as each of one's two names does, so a change of what they are made with is one of each.
    /// </summary>
    [Fact]
    public void ATypeOfSeveralCollections_SaysWhatItsBasesAreMadeWithOnce()
    {
        var extract = Read("""
            [CollectionDefinition("One"), CollectionDefinition(Two)]
            class Data : ICollectionFixture<Database>, ICollectionFixture<Server>
            {
                const string Two = "Second";
            }
            """);

        Assert.Equal(
            [
                ("\"One\"", "Data", "own", "csharp:Data"), ("\"One\"", "Database", null, null), ("\"One\"", "Server", null, null),
                ("Data.Two", "Data", "own", "csharp:Data"), ("Data.Two", "\"One\"", "own", "csharp:Data.\"One\""),
                ("\"Second\"", "Data", "own", "csharp:Data"), ("\"Second\"", "\"One\"", "own", "csharp:Data.\"One\""),
            ],
            extract.References.Select(reference => (From: extract.Nodes.Single(node => node.Id == reference.From), Reference: reference))
                .Where(made => made.From.SubKind == CodeSubKinds.Fixture)
                .Select(made => (made.From.Name, made.Reference.Name, made.Reference.Qualifier?.Kind, made.Reference.Qualifier?.Name?.Whole())));
        Assert.Null(extract.Problem("csharp", 5));
    }

    /// <summary>
    /// A collection's definition is a fixture over its attribute's lines alone, named by the collection's name in its
    /// quotes and by the constant that says it after its type's - which no code's own name is - so a method of the
    /// collection's name reaches none; what is of a collection references the type whose constant names it.
    /// </summary>
    [Fact]
    public void ACollectionsDefinition_IsAFixture_OverItsAttributeAlone_ThatNoCodeNames()
    {
        var defined = Read("""
            namespace App;

            [Trait("Kind", "data")]
            [CollectionDefinition(
                Id)]
            public class DbCollection : ICollectionFixture<Database>
            {
                public const string Id = "Db";
            }
            """, "tests/Db.cs");
        var fixtures = defined.Nodes.Where(node => node.SubKind == CodeSubKinds.Fixture).ToList();

        Assert.Equal(
            [("csharp:App.DbCollection.DbCollection.Id", "DbCollection.Id"), ("csharp:App.DbCollection.\"Db\"", "\"Db\"")],
            fixtures.Select(node => (node.Id.Whole(), node.Name)));
        Assert.All(fixtures, node => Assert.Equal((CodeNodeKinds.Member, 4, 5, "csharp:App.DbCollection", "App.DbCollection"), (node.Kind, node.Start, node.End, node.Parent?.Whole(), node.Scope?.Whole())));
        Assert.Null(defined.Problem("csharp", 9));

        var linked = CodeGraphLinker.Link(
        [
            new CodeGraphFile("tests/Db.cs", "csharp", defined),
            new CodeGraphFile("tests/Tests.cs", "csharp", Read("namespace App;\n[Collection(DbCollection.Id)]\nclass Tests { void Run() { Db(); } }\n", "tests/Tests.cs")),
        ]);

        Assert.Equal(
            [new CodeEdge("csharp:App.Tests", "csharp:App.DbCollection.DbCollection.Id", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind != CodeEdgeKinds.Contains && fixtures.Exists(node => node.Id == edge.To) && !fixtures.Exists(node => node.Id == edge.From)));
        Assert.Contains(new CodeEdge("csharp:App.Tests", "csharp:App.DbCollection", CodeEdgeKinds.References, 2, CodeConfidences.Exact), linked.Edges);
    }

    /// <summary>A type a fixture is given to by its type - xUnit's <c>IClassFixture</c>, a collection named by its type - references it.</summary>
    [Fact]
    public void AFixtureGivenByItsType_IsReferenced()
    {
        var linked = Link((
            "tests/Tests.cs",
            "class Database { }\nclass DbCollection { }\nclass Other { }\n[Collection(typeof(DbCollection))] class Tests : IClassFixture<Database> { }\n[Collection<Other>] class More { }\n"));

        Assert.Equal(
            [("csharp:More", "csharp:Other"), ("csharp:Tests", "csharp:Database"), ("csharp:Tests", "csharp:DbCollection")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.References).Select(edge => (edge.From, edge.To)).Distinct().Order());
    }

    /// <summary>
    /// A test uses what its data attributes name by a string, in its own type and in the type they say it is of; by
    /// <c>nameof</c>, which is a use as it is, in that type alone; and where they name a type alone, what reads it from
    /// its first. A parameter's attribute says it too, and one no framework declares does of a test; a case, a title and
    /// text that is no name say none.
    /// </summary>
    [Fact]
    public void ATest_UsesWhereItsCasesAre()
    {
        const string Text = """
            class T
            {
                [Theory, MemberData("Rows")] void A(int a) { }
                [Theory, MemberData(nameof(Rows))] void B(int a) { }
                [Theory, MemberData("Rows", MemberType = typeof(Data))] void C(int a) { }
                [Theory, MemberData(nameof(Data.Rows), MemberType = typeof(Data))] void D(int a) { }
                [Theory, ClassData(typeof(Cases))] void E(int a) { }
                [Theory, ClassData<Cases>] void F(int a) { }
                [TestCaseSource(typeof(Data), "Rows")] void G(int a) { }
                [TestCaseSource(typeof(Cases))] void H(int a) { }
                [Test] void I([ValueSource("Rows")] int a) { }
                [TestMethod, DynamicData("Rows", typeof(Data))] void J(int a) { }
                [Theory, Stored("Rows", "not a name", DisplayName = "Rows")] void K(int a) { }
                [Theory, InlineData("Rows")] void L(string a) { }
                [Fact(DisplayName = "Rows"), Description("Rows")] void M() { }
                [MemberData("Rows")] void N() { }
                static int[] Rows => [];
            }

            [TestFixtureSource("Kinds"), Owned("Kinds")]
            class Fixture { static int[] Kinds => []; [Owned("Kinds")] void Untested() { } }

            class Data { public static int[] Rows => []; }
            class Cases { public IEnumerator<object[]> GetEnumerator() => null; }
            """;
        var extract = Read(Text);
        string[] named = ["Rows", "Kinds", "GetEnumerator", "not a name"];

        Assert.Equal(
            [
                ("A", "Rows", "this", null),
                ("B", "Rows", null, null),
                ("C", "Rows", "this", null), ("C", "Rows", "type", "Data"),
                ("D", "Rows", "type", "Data"), ("D", "Rows", "named", "Data"),
                ("E", "GetEnumerator", "type", "Cases"),
                ("F", "GetEnumerator", "type", "Cases"),
                ("G", "Rows", "this", null), ("G", "Rows", "type", "Data"),
                ("H", "GetEnumerator", "type", "Cases"),
                ("I", "Rows", "this", null),
                ("J", "Rows", "this", null), ("J", "Rows", "type", "Data"),
                ("K", "Rows", "this", null),
                ("Fixture", "Kinds", "this", null),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses && named.Contains(reference.Name))
                .Select(reference => (extract.Nodes.Single(node => node.Id == reference.From).Name, reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name?.Whole())));

        var linked = Link(("src/T.cs", Text));

        Assert.Equal(
            [
                ("csharp:Fixture", "csharp:Fixture.Kinds"),
                ("csharp:T.A(int)", "csharp:T.Rows"), ("csharp:T.B(int)", "csharp:T.Rows"),
                ("csharp:T.C(int)", "csharp:Data.Rows"), ("csharp:T.C(int)", "csharp:T.Rows"),
                ("csharp:T.D(int)", "csharp:Data.Rows"),
                ("csharp:T.E(int)", "csharp:Cases.GetEnumerator()"), ("csharp:T.F(int)", "csharp:Cases.GetEnumerator()"),
                ("csharp:T.G(int)", "csharp:Data.Rows"), ("csharp:T.G(int)", "csharp:T.Rows"),
                ("csharp:T.H(int)", "csharp:Cases.GetEnumerator()"),
                ("csharp:T.I(int)", "csharp:T.Rows"),
                ("csharp:T.J(int)", "csharp:Data.Rows"), ("csharp:T.J(int)", "csharp:T.Rows"),
                ("csharp:T.K(int)", "csharp:T.Rows"),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => (edge.From, edge.To)).Distinct()
                .OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
    }

    /// <summary>
    /// Each name a data attribute gives is looked for in one type besides its test's own: the one the property that says it
    /// for its own says, else the one its cases are a member of, else the first the attribute names - so any number of
    /// names and types costs each once. What says a text to a reader names no member, whatever it says, and nor does a
    /// character; and an attribute whose only name is of no case still uses what reads the types it names.
    /// </summary>
    [Fact]
    public void ANameADataAttributeGives_IsLookedForInTheOneTypeItIsOf()
    {
        var extract = Read("""
            class T
            {
                [Theory, MemberData("Rows", typeof(Model), MemberType = typeof(Data))] void A(int a) { }
                [Fact, Stored("Rows", typeof(Data), "Kinds", typeof(Model))] void B() { }
                [Fact, Stored<Data>("Rows", typeof(Model))] void C() { }
                [Theory, ClassData(typeof(Data), SkipUnless = "On", SkipType = typeof(Model))] void D(int a) { }
                [Theory, MemberData("Rows", MemberType = typeof(Data), SkipWhen = "Off")] void E(int a) { }
                [TestMethod, DynamicData("Rows", typeof(Data), DynamicDataDisplayName = "Named", DynamicDataDisplayNameDeclaringType = typeof(Model))] void F(int a) { }
                [Theory, MemberData("Rows", TestDisplayName = "Kinds", Label = "On", Skip = "Off")] void G(int a) { }
                [TestCaseSource("Rows", Category = "Kinds")] void H(int a) { }
                [TestMethod, DynamicData("Rows", IgnoreMessage = "Kinds")] void I(int a) { }
                [Fact, Stored(typeof(Data), typeof(Model), typeof(Data), 'r')] void J() { }
            }
            """);
        string[] named = ["Rows", "Kinds", "On", "Off", "Named", "r", "GetEnumerator"];

        Assert.Equal(
            [
                ("A", "Rows", "this", null), ("A", "Rows", "type", "Data"),
                ("B", "Rows", "this", null), ("B", "Rows", "type", "Data"), ("B", "Kinds", "this", null), ("B", "Kinds", "type", "Data"),
                ("C", "Rows", "this", null), ("C", "Rows", "type", "Data"),
                ("D", "On", "this", null), ("D", "On", "type", "Model"), ("D", "GetEnumerator", "type", "Data"),
                ("E", "Rows", "this", null), ("E", "Rows", "type", "Data"), ("E", "Off", "this", null),
                ("F", "Rows", "this", null), ("F", "Rows", "type", "Data"), ("F", "Named", "this", null), ("F", "Named", "type", "Model"),
                ("G", "Rows", "this", null),
                ("H", "Rows", "this", null),
                ("I", "Rows", "this", null),
                ("J", "GetEnumerator", "type", "Data"), ("J", "GetEnumerator", "type", "Model"),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses && named.Contains(reference.Name))
                .Select(reference => (extract.Nodes.Single(node => node.Id == reference.From).Name, reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name?.Whole())));
    }

    /// <summary>
    /// The help says each thing the reader does not see, in the order it is said, and the kind of each mark it makes is the
    /// sign of the limit that says what it marks.
    /// </summary>
    [Fact]
    public void TheHelp_SaysEachLimit_AndTheSignOfEachMark()
    {
        var limits = new CSharpExtractor().Help.DoesNotSee;

        Assert.Equal(
            [
                ("preprocessor-branches", "preprocessor-branch"), ("untyped-values", CodeGraphLimit.Candidates), ("local-functions", ""), ("dynamic-calls", "dynamic-call"),
                ("reflection", "reflection"), ("generic-extensions", CodeGraphLimit.Candidates), ("untyped-reads", ""), ("generated-sources", ""), ("same-named-types", ""),
                ("computed-paths", ""), ("other-listings", ""), ("test-attributes", ""), ("shared-collections", ""), ("conventions", ""), ("deep-nesting", "too-deep"),
                ("huge-files", "huge-file"),
            ],
            limits.Select(limit => (limit.Name, string.Join(',', limit.Signs))));
        Assert.Equal(
            [("preprocessor-branches", CSharpExtractor.LeftOutBranch), ("dynamic-calls", CSharpExtractor.DynamicCall), ("reflection", CSharpExtractor.Reflection), ("deep-nesting", CSharpExtractor.TooDeep), ("huge-files", CSharpExtractor.HugeFile)],
            limits.Where(limit => limit.Signs.Count > 0 && !limit.Signs.Contains(CodeGraphLimit.Candidates)).Select(limit => (limit.Name, Assert.Single(limit.Signs))));
    }

    private static FileExtract Read(string text, string path = "src/T.cs") => new CSharpExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>The files linked together, each read by C#'s implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "csharp", Read(file.Text, file.Path)))]);
}
