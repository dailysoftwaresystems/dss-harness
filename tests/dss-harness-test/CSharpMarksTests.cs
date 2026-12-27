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

    /// <summary>
    /// Of a file its compiler binds, an attribute is the framework's its class is built on, whichever file declares the class
    /// and whatever its name: one built on xUnit's fact marks an xUnit test, one built on none that only ends as a framework's
    /// does marks none - which the file's syntax alone reads as a test of any framework - and xUnit's trait tags a test, a
    /// category the repository declares none.
    /// </summary>
    [Fact]
    public void ABoundAttribute_IsTheFrameworksItsClassIsBuiltOn_WhateverItsName()
    {
        const string Tests = "public class ShopTests\n{\n    [OnEveryMachine, Xunit.Trait(\"Area\", \"shop\"), Category(\"slow\")] public void Sells() { }\n    [SmokeTest] public void Opens() { }\n}\n";
        var bound = AffectedTree.BoundExtracts(
            ("src/Marks.cs", "public sealed class OnEveryMachineAttribute : Xunit.FactAttribute { }\npublic sealed class SmokeTestAttribute : System.Attribute { }\npublic sealed class CategoryAttribute : System.Attribute { public CategoryAttribute(string name) { } }\n"),
            ("tests/ShopTests.cs", Tests))["tests/ShopTests.cs"];

        var listed = Assert.Single(bound.Nodes, node => node.Listed is not null);

        Assert.Equal("csharp:/Tree/ShopTests.Sells()", listed.Id.Whole());
        Assert.Equal([CodeTestFrameworks.XUnit], listed.Listed!.Frameworks);
        Assert.Equal(["Area=shop"], listed.Listed.Tags!);
        Assert.Equal(["csharp:ShopTests.Opens()"], Read(Tests).Nodes.Where(node => node.Listed is not null).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// Of a file its compiler binds, an attribute is the nearest framework attribute its class is or is built on: one built on
    /// xUnit's theory - itself built on xUnit's fact - marks a test of cases as the theory does, never a fact's one case.
    /// </summary>
    [Fact]
    public void ABoundAttribute_IsTheNearestFrameworksAttributeItsClassIsBuiltOn()
    {
        var bound = AffectedTree.BoundExtracts(
            ("src/Marks.cs", "public sealed class OnEveryCaseAttribute : Xunit.TheoryAttribute { }\n"),
            ("tests/ShopTests.cs", "public class ShopTests\n{\n    [OnEveryCase] public void Sells() { }\n    [Xunit.Fact] public void Opens() { }\n}\n"))["tests/ShopTests.cs"];

        Assert.Equal(
            ["csharp:/Tree/ShopTests.Opens() False", "csharp:/Tree/ShopTests.Sells() True"],
            bound.Nodes.Where(node => node.Listed is not null).Select(node => $"{node.Id.Whole()} {node.Listed!.Cases}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Of a file its compiler binds, an attribute it cannot bind means nothing by its name: MSTest's test method's name marks
    /// no test there, and a generator's attribute's name marks no member for the generator - which the file's syntax alone
    /// reads them as - and each is a doubt of the declaration it is put on, in the compiler's own words: of the two names it
    /// says it looked for, the one the code writes, whichever it says first.
    /// </summary>
    [Fact]
    public async Task AnAttributeItsCompilerCannotBind_MeansNothingByItsName_AndIsADoubtOfItsDeclaration()
    {
        const string Jobs = "public class Jobs\n{\n    [TestMethod] public void Runs() { }\n    [GeneratedRegex(\"a+\")] public static void Many() { }\n}\n";
        using var temp = new TempDirectory();
        var bound = await CSharpTrees.BoundAsync(temp, "Jobs.cs", Jobs);

        Assert.DoesNotContain(bound.Nodes, node => node.Listed is not null);
        Assert.DoesNotContain(bound.References, reference => reference.Generator);
        Assert.Equal(
            [
                new ExtractDynamic(3, "the compiler cannot bind 'TestMethodAttribute': CS0246: The type or namespace name 'TestMethod' could not be found (are you missing a using directive or an assembly reference?)", CodeGraphResolverMarks.InError) { Node = "csharp:/P/Jobs.Runs()" },
                new ExtractDynamic(4, "the compiler cannot bind 'GeneratedRegexAttribute': CS0246: The type or namespace name 'GeneratedRegex' could not be found (are you missing a using directive or an assembly reference?)", CodeGraphResolverMarks.InError) { Node = "csharp:/P/Jobs.Many()" },
            ],
            bound.Dynamic);
        Assert.Equal(["csharp:Jobs.Runs()"], Read(Jobs).Nodes.Where(node => node.Listed is not null).Select(node => node.Id.Whole()));
        Assert.Contains(Read(Jobs).References, reference => reference.Generator);
    }

    /// <summary>
    /// Of a file its compiler binds, NUnit's and MSTest's attributes are told by their classes' ids as xUnit's are, declared
    /// where the frameworks declare them - in their own assemblies, code outside the repository (<see cref="LibraryStandIns.CompiledNUnit"/>,
    /// <see cref="LibraryStandIns.CompiledTestFramework"/>): NUnit's test, case and set-up, MSTest's test with its row, its
    /// test initializer and its assembly initializer - and a class of the repository's own namespace named as one of theirs is
    /// none of them, which the file's syntax alone reads by its name as NUnit's test.
    /// </summary>
    [Fact]
    public void NUnitsAndMSTestsBoundAttributes_AreToldByTheirClassesIds_NeverByTheirNames()
    {
        const string Tests = """
            public class CartTests
            {
                [NUnit.Framework.SetUp] public void Start() { }
                [NUnit.Framework.Test] public void Adds() { }
                [NUnit.Framework.TestCase(1)] public void Counts(int count) { }
                [Shop.Test] public void Shops() { }
            }

            [Microsoft.VisualStudio.TestTools.UnitTesting.TestClass]
            public class BoxTests
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestInitialize] public void Open() { }
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod, Microsoft.VisualStudio.TestTools.UnitTesting.DataRow(1)] public void Fills(int size) { }
                [Microsoft.VisualStudio.TestTools.UnitTesting.AssemblyInitialize] public static void Once(object context) { }
            }
            """;
        using var temp = new TempDirectory();
        var packages = temp.Combine("packages");
        var nunit = Path.Combine(packages, LibraryStandIns.NUnit + ".dll");
        var mstest = Path.Combine(packages, LibraryStandIns.TestFramework + ".dll");
        Directory.CreateDirectory(packages);
        File.WriteAllBytes(nunit, LibraryStandIns.CompiledNUnit());
        File.WriteAllBytes(mstest, LibraryStandIns.CompiledTestFramework());
        (string Name, string Text)[] files = [("Shop.cs", "namespace Shop\n{\n    public sealed class TestAttribute : System.Attribute { }\n}\n"), ("CartTests.cs", Tests)];

        foreach (var (name, text) in files)
        {
            File.WriteAllText(temp.Combine(name), text);
        }

        var bound = CSharpTrees.Bind(
            temp.Path,
            [CSharpTrees.Project(temp.Combine("Tree.csproj"), [CSharpTrees.Library("net10.0", [$"/reference:\"{nunit}\"", $"/reference:\"{mstest}\"", .. files.Select(file => file.Name)])])],
            files.Select(file => file.Name)).Of(null)["CartTests.cs"];

        Assert.DoesNotContain(bound.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.InError);

        Assert.Equal(
            ["csharp:/Tree/BoxTests.Fills(int) mstest", "csharp:/Tree/CartTests.Adds() nunit", "csharp:/Tree/CartTests.Counts(int) nunit"],
            bound.Nodes.Where(node => node.Listed is not null).Select(node => $"{node.Id.Whole()} {string.Join(",", node.Listed!.Frameworks)}").Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:/Tree/BoxTests.Open()", "csharp:/Tree/CartTests.Start()"], bound.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:/Tree/BoxTests.Once(object)"], bound.Nodes.Where(node => node.WithProject).Select(node => node.Id.Whole()));
        Assert.Contains("csharp:CartTests.Shops()", Read(Tests).Nodes.Where(node => node.Listed is not null).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// Of a file its compiler binds, an attribute of the repository's written as a framework's is told by its class, never by
    /// its name: a <c>Collection</c> and a <c>CollectionDefinition</c> of another namespace make no collection use and no
    /// fixture, a class attribute whose name ends as MSTest's marks no test type, and a <c>TestFixture</c> of another namespace
    /// fills no generic class's type parameters, nor does a class a generic one is built on: only a fixture attribute of NUnit's
    /// it bears fills them. The file's syntax alone reads each by its name, and fills none.
    /// </summary>
    [Fact]
    public void AnAttributeOfTheRepositoryWrittenAsAFrameworks_IsToldByItsBoundClass_NeverByItsName()
    {
        const string Tests = """
            [Shop.Collection("Db")]
            public class DbTests { }

            [Shop.CollectionDefinition("Db")]
            public class DbCollection { }

            [Shop.SmokeTestClass]
            public class SmokeChecks { }

            [Shop.TestFixture(typeof(int))]
            public class Filled<K> { }

            public class Based<K> : IOBase
            {
                [NUnit.Framework.Test] public void Adds() { }
            }
            """;
        var bound = AffectedTree.BoundExtracts(
            ("src/Frameworks.cs", """
                namespace NUnit.Framework
                {
                    public sealed class TestAttribute : System.Attribute { }
                }

                namespace Shop
                {
                    public sealed class CollectionAttribute : System.Attribute { public CollectionAttribute(string name) { } }
                    public sealed class CollectionDefinitionAttribute : System.Attribute { public CollectionDefinitionAttribute(string name) { } }
                    public sealed class SmokeTestClassAttribute : System.Attribute { }
                    public sealed class TestFixtureAttribute : System.Attribute { public TestFixtureAttribute(params object[] arguments) { } }
                }

                public class IOBase { }
                """),
            ("tests/ShopTests.cs", Tests))["tests/ShopTests.cs"];
        var read = Read(Tests);

        // The bound file: no collection use, no fixture, no test type; both generics open, no fixture attribute of NUnit's filling either.
        Assert.DoesNotContain(bound.References, reference => reference.Qualifier?.Kind == CodeQualifierKinds.Fixture);
        Assert.DoesNotContain(bound.Nodes, node => node.SubKind == CodeSubKinds.Fixture);
        Assert.Equal(
            [("Based", false, true), ("DbCollection", false, false), ("DbTests", false, false), ("Filled", false, true), ("SmokeChecks", false, false)],
            Types(bound));

        // The syntax alone: each by its name - a collection used and defined, a test type - but both generics open, for nothing
        // says a fixture attribute fills one of a file no compiler binds.
        Assert.Contains(read.References, reference => reference.Qualifier?.Kind == CodeQualifierKinds.Fixture);
        Assert.Contains(read.Nodes, node => node.SubKind == CodeSubKinds.Fixture);
        Assert.Equal(
            [("Based", false, true), ("DbCollection", false, false), ("DbTests", false, false), ("Filled", false, true), ("SmokeChecks", true, false)],
            Types(read));

        static (string Name, bool Test, bool RunsNone)[] Types(FileExtract extract)
            => [.. extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => (Name: CSharpExtractor.Plain(node.Name), node.Test, node.RunsNone)).OrderBy(type => type.Name, StringComparer.Ordinal)];
    }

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
    /// of it. Of a file no compiler binds, nothing says whether NUnit fills a generic class's, whatever the class bears or is
    /// built on: it is not said to.
    /// </summary>
    [Theory]
    [InlineData("class T { [Fact] void A() { } }", false)]
    [InlineData("abstract class T { [Fact] void A() { } }", true)]
    [InlineData("interface T { [Test] void A(); }", true)]
    [InlineData("static class T { static void A() { } }", true)]
    [InlineData("static class T { [Fact] static void A() { } }", false)]
    [InlineData("static partial class T { }", false)]
    [InlineData("using Xunit; class T<K> { [Fact] void A() { } }", true)]
    [InlineData("using Xunit; record T<K> { }", true)]
    [InlineData("record struct T<K> { }", false)]
    [InlineData("struct T<K> { }", false)]
    [InlineData("using Xunit; class Outer<K> { class T { } }", true)]
    [InlineData("class T<K> { }", true)]
    [InlineData("[TestFixture] class T<K> { }", true)]
    [InlineData("using NUnit.Framework; class T<K> { }", true)]
    [InlineData("using NUnit.Framework; class T<K> : ICases { }", true)]
    [InlineData("using Xunit; class T<K> : Cases { }", true)]
    [InlineData("using Xunit; [TestFixture(typeof(int))] class T<K> { }", true)]
    public void ATypeWhoseTestsNoRunnerRuns_IsOneThatCannotBeMade_OrAStaticOneWithNone(string text, bool runsNone)
        => Assert.Equal(runsNone, Assert.Single(Read(text).Nodes, node => node.Kind == CodeNodeKinds.Type && CSharpExtractor.Plain(node.Name) == "T").RunsNone);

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
            extract.Nodes.Where(node => node.WithHolder || node.Initialized).Select(node => node.Id.Whole()["csharp:T.".Length..]));
        Assert.DoesNotContain(extract.Nodes, node => node.WithProject);
        Assert.True(extract.Nodes.Single(node => node.Id == "csharp:T.Dispose(string)").Test);
    }

    /// <summary>
    /// An override of a member that answers an interface of code outside for its base - an interface the base's own base list
    /// names and the type's does not, which its compiler maps for the type as for the base - is run by that contract too, in
    /// the answer's place: run with what holds it, as the answer it overrides is. Red where only what a type's own base list
    /// maps is read as run by a contract.
    /// </summary>
    [Fact]
    public void AnOverrideOfABasesAnswerOfAnInterfaceOfCodeOutside_IsRunWithWhatHoldsIt()
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            ("Box.cs", "public class Box : System.IDisposable\n{\n    public virtual void Dispose() { }\n}\n\npublic class Crate : Box\n{\n    public override void Dispose() { }\n\n    public void Other() { }\n}\n"))();

        Assert.Equal(["csharp:/Tree/Box.Dispose()", "csharp:/Tree/Crate.Dispose()"], bound["Box.cs"].Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member answers an interface of code outside for the type whose base list maps it there, never for the type that
    /// declares it alone: a base's member that a type built on it maps is run by that contract, and so is an override of it
    /// in a type built on that one, whichever file is read first - but not an override in a type built on the base beside
    /// it, which nothing maps the interface for: neither one its compiler lists after the type that maps it nor one it lists
    /// before, whose file it reads first, which the walk of the types built on the base comes to after that type and all
    /// built on it. Red where what a member answers is told by the type that declares it, or an override answers for a type
    /// beside its own - one the walk comes to after the type that maps the answer kept as answering there.
    /// </summary>
    [Fact]
    public void AMemberABaseDeclaresAndATypeBuiltOnItMaps_IsRunWithWhatHoldsIt_AndSoIsAnOverrideBelowThatType()
    {
        using var temp = new TempDirectory();

        var bound = CSharpTrees.Binding(
            temp.Combine("tree"),
            ("Aside.cs", "public class Aside : Base\n{\n    public override void Dispose() { }\n}\n"),
            ("Crate.cs", "public class Crate : Box\n{\n    public override void Dispose() { }\n\n    public override void Other() { }\n}\n"),
            ("Base.cs", "public class Apart : Base\n{\n    public override void Dispose() { }\n}\n\npublic class Base\n{\n    public virtual void Dispose() { }\n\n    public virtual void Other() { }\n}\n\n"
                + "public class Box : Base, System.IDisposable { }\n\npublic class Loose : Base\n{\n    public override void Dispose() { }\n}\n"))();

        Assert.Equal(
            ["csharp:/Tree/Base.Dispose()", "csharp:/Tree/Crate.Dispose()"],
            bound.Values.SelectMany(extract => extract.Nodes).Where(node => node.WithHolder).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Many projects each built on the last of one chain of bases another project declares, whose first maps an interface of
    /// code outside, are told what their members answer in work linear in the projects and the chain: the chain is walked once
    /// a bind, never once for each project built on it, and each project's override of the last base's answer, as each base's
    /// override down the chain, runs with what holds it. Red where each project's assembly walks the chain it is built on again.
    /// </summary>
    [Fact]
    public void ManyProjectsBuiltOnOneChainOfBases_AreToldWhatTheirMembersAnswerInWorkLinearInThem()
    {
        using var temp = new TempDirectory();
        IReadOnlyDictionary<string, FileExtract>? bound = null;

        LinearWork.Holds(
            size =>
            {
                var root = temp.Combine(size.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var lib = Path.Combine(root, "Lib", "Lib.csproj");
                var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
                temp.WriteFile(Path.Combine(root, "Lib", "Chain.cs"), "public class B0 : System.IDisposable { public virtual void Dispose() { } }\n" + CSharpTrees.Each(size - 1, at => $"public class B{at + 1} : B{at} {{ public override void Dispose() {{ }} }}\n"));
                List<CSharpProjectSources> projects = [CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Chain.cs") with { Outputs = [libOut] }])];

                for (var at = 0; at < size; at++)
                {
                    var app = Path.Combine(root, $"App{at}", $"App{at}.csproj");
                    temp.WriteFile(Path.Combine(root, $"App{at}", "Top.cs"), $"public class Top{at} : B{size - 1} {{ public override void Dispose() {{ }} }}\n");
                    projects.Add(CSharpTrees.Project(app, [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Top.cs") with { References = [new CSharpReference(libOut, lib)] }]));
                }

                var bind = CSharpTrees.Bind(root, projects, ["Lib/Chain.cs", .. Enumerable.Range(0, size).Select(at => $"App{at}/Top.cs")]);
                return () => bound = bind.Of(null);
            },
            10,
            "telling what many projects built on one chain of bases answer");

        Assert.Equal(["csharp:/App0/Top0.Dispose()"], bound!["App0/Top.cs"].Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()));
        Assert.Equal(
            Enumerable.Range(0, 30).Select(at => $"csharp:/Lib/B{at}.Dispose()").Order(StringComparer.Ordinal),
            bound["Lib/Chain.cs"].Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a project's members answer is the same whichever projects are bound with it: a type of another project that maps
    /// a member of its base as the answer of an interface of code outside is that project's, so what the base's project holds
    /// is told alike bound alone and bound with it. Red where a member answers for a type of another assembly the walk of
    /// the bind's assemblies meets.
    /// </summary>
    [Fact]
    public void WhatAProjectsMembersAnswer_IsTheSameWhicheverProjectsAreBoundWithIt()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var lib = Path.Combine(root, "Lib", "Lib.csproj");
        var libOut = Path.Combine(root, "Lib", "bin", "Lib.dll");
        temp.WriteFile(Path.Combine(root, "Lib", "Base.cs"), "public class Base { public virtual void Dispose() { } }\n");
        temp.WriteFile(Path.Combine(root, "App", "Box.cs"), "public class Box : Base, System.IDisposable { }\n");
        var library = CSharpTrees.Project(lib, [CSharpTrees.Library("net10.0", "Base.cs") with { Outputs = [libOut] }]);
        var app = CSharpTrees.Project(Path.Combine(root, "App", "App.csproj"), [CSharpTrees.Library("net10.0", $"/reference:\"{libOut}\"", "Box.cs") with { References = [new CSharpReference(libOut, lib)] }]);

        var alone = CSharpTrees.Bind(root, [library], "Lib/Base.cs").Of(null)["Lib/Base.cs"];
        var both = CSharpTrees.Bind(root, [library, app], "Lib/Base.cs", "App/Box.cs").Of(null)["Lib/Base.cs"];

        Assert.Equal(
            alone.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()),
            both.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// What C# runs by a contract and by no name the code writes is run with what holds it, so a change to it reaches the
    /// code that uses its type: an operator, a conversion, an indexer, the methods a <c>foreach</c> and an <c>await</c>
    /// call, and those every value's equality, hashing, ordering and printing call - an instance's, and no static method of
    /// those names. A <c>Deconstruct</c> is none: each deconstruction is a call of it.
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
                "operator +(Money,Money)", "implicit operator int(Money)", "explicit operator Money(int)", "this[int]", "GetEnumerator()",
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
    /// Of a file its compiler binds, a program begins where its compilation's entry point is, never at a Main its compiler
    /// does not take: at a file's top statements, not at a static Main beside them; in a library, nowhere.
    /// </summary>
    [Fact]
    public void ABoundProgram_BeginsAtItsCompilationsEntryPoint_AndALibraryNowhere()
    {
        const string Tool = "public static class Tool { public static void Run() { } }\npublic static class Second { public static void Main() { } }\n";
        var program = AffectedTree.Bound(("src/Program.cs", "Tool.Run();\n"), ("src/Tool.cs", Tool)).Queries;
        var library = AffectedTree.Bound(("src/Tool.cs", Tool)).Queries;

        Assert.Equal(
            ["csharp:/Tree/src/Program.cs:Program.<Main>$(string[])"],
            new[] { "src/Program.cs", "src/Tool.cs" }.SelectMany(path => program.ExtractOf(path)!.Nodes).Where(node => node.Entry).Select(node => node.Id.Whole()));
        Assert.DoesNotContain(library.ExtractOf("src/Tool.cs")!.Nodes, node => node.Entry);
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
            EdgeAssert.Held(new CodeEdge(edge.To, "csharp:App.DbCollection", CodeEdgeKinds.References, 4, CodeConfidences.Exact), linked);
            Assert.True(edge.To == first.From || linked.Holds(new CodeEdge(edge.To, first.From, CodeEdgeKinds.References, 4, CodeConfidences.Exact)), edge.To);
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
            public class Data : ICollectionFixture<Database>, ICollectionFixture<Server>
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
        ], TreeRoots.Any);

        Assert.Equal(
            [new CodeEdge("csharp:App.Tests", "csharp:App.DbCollection.DbCollection.Id", CodeEdgeKinds.Uses, 2, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.Kind != CodeEdgeKinds.Contains && fixtures.Exists(node => node.Id == edge.To) && !fixtures.Exists(node => node.Id == edge.From)));
        EdgeAssert.Held(new CodeEdge("csharp:App.Tests", "csharp:App.DbCollection", CodeEdgeKinds.References, 2, CodeConfidences.Exact), linked);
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
    /// A collection said by a type - typeof, a type argument - uses the fixture named by the type's name in typeof, which a
    /// definition that says no name is of its own type, so the two meet by a name no member has; a type its file says no
    /// other assembly is given - not public, as each type it is declared in, nor a part another may make so - defines none:
    /// its framework lists the exported types alone.
    /// </summary>
    [Fact]
    public void ACollectionSaidByAType_MeetsTheDefinitionThatSaysNoName_AndATypeNotGivenOutDefinesNone()
    {
        var linked = Link(
            ("tests/Shops.cs", """
                namespace App;

                public class Database { }

                [CollectionDefinition]
                public class Shop : ICollectionFixture<Database> { }

                [CollectionDefinition("Hidden")]
                internal class Hidden : ICollectionFixture<Database> { }

                public static class Outer
                {
                    [CollectionDefinition("Nested")]
                    class Nested : ICollectionFixture<Database> { }
                }

                [CollectionDefinition("Parted")]
                partial class Parted : ICollectionFixture<Database> { }
                """),
            ("tests/Tests.cs", """
                namespace App;

                [Collection(typeof(Shop))] public class ShopTests { }

                [Collection<Shop>] public class OtherShopTests { }

                [Collection("Hidden")] public class HiddenTests { }

                [Collection("Nested")] public class NestedTests { }

                [Collection("Parted")] public class PartedTests { }
                """));

        Assert.Equal(
            [
                ("csharp:App.OtherShopTests", "csharp:App.Shop.typeof(Shop)"),
                ("csharp:App.PartedTests", "csharp:App.Parted.\"Parted\""),
                ("csharp:App.ShopTests", "csharp:App.Shop.typeof(Shop)"),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.From.EndsWith("Tests", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).Order());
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
                ("local-functions", ""), ("dynamic-calls", "dynamic-call"), ("reflection", "reflection"), ("generated-sources", CodeGraphLimit.Generator), ("build-steps", ""),
                ("same-named-types", ""), ("computed-paths", ""), ("other-listings", ""), ("test-attributes", CSharpExtractor.UntoldRelease), ("shared-collections", ""), ("conventions", ""), ("deep-nesting", "too-deep"),
                ("preprocessor-branches", "preprocessor-branch"), ("unbound-files", CodeGraphResolverMarks.Unbound), ("partly-bound-files", CodeGraphResolverMarks.PartlyBound), ("compile-errors", CodeGraphResolverMarks.InError),
                ("unplaced-declarations", CodeGraphResolverMarks.Unplaced), ("huge-files", "huge-file"),
            ],
            limits.Select(limit => (limit.Name, string.Join(',', limit.Signs))));
        Assert.Equal(
            [
                ("dynamic-calls", CSharpExtractor.DynamicCall), ("reflection", CSharpExtractor.Reflection), ("test-attributes", CSharpExtractor.UntoldRelease), ("deep-nesting", CSharpExtractor.TooDeep), ("preprocessor-branches", CSharpExtractor.LeftOutBranch),
                ("unbound-files", CodeGraphResolverMarks.Unbound), ("partly-bound-files", CodeGraphResolverMarks.PartlyBound), ("compile-errors", CodeGraphResolverMarks.InError), ("unplaced-declarations", CodeGraphResolverMarks.Unplaced), ("huge-files", CSharpExtractor.HugeFile),
            ],
            limits.Where(limit => limit.Signs.Count > 0 && !limit.Signs.Contains(CodeGraphLimit.Candidates) && !limit.Signs.Contains(CodeGraphLimit.Generator)).Select(limit => (limit.Name, Assert.Single(limit.Signs))));
    }

    private static FileExtract Read(string text, string path = "src/T.cs") => new CSharpExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>The files linked together, each read by C#'s implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "csharp", Read(file.Text, file.Path)))], TreeRoots.Any);
}
