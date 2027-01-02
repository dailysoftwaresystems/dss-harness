using DssHarness.Core.Testing.Shards;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Tests;

/// <summary>
/// What the marks of a .NET test assembly say of which of its classes never run beside one another, read of an assembly the
/// compiler made here: the frameworks' own marks stand in it by their names, which are all that is read of them. What each
/// real framework does by its marks <see cref="ShardsEndToEndTests.ClassesAFrameworksMarksKeepApart_AreKeptApartInShards"/> holds.
/// </summary>
public sealed class DotnetMarksTests : IDisposable
{
    /// <summary>The marks of each framework, as each declares them, less what nothing here reads.</summary>
    private const string Frameworks = """
        using System;

        namespace Xunit
        {
            public enum CollectionBehavior { CollectionPerAssembly, CollectionPerClass }
            public sealed class CollectionAttribute : Attribute, Xunit.v3.ICollectionAttribute { public CollectionAttribute(string name) { } public CollectionAttribute(Type type) { } }
            public sealed class CollectionAttribute<T> : Attribute, Xunit.v3.ICollectionAttribute { }
            public sealed class CollectionDefinitionAttribute : Attribute { public CollectionDefinitionAttribute() { } public CollectionDefinitionAttribute(string name) { } public bool DisableParallelization { get; set; } }
            [AttributeUsage(AttributeTargets.Assembly)] public sealed class CollectionBehaviorAttribute : Attribute
            {
                public CollectionBehaviorAttribute() { } public CollectionBehaviorAttribute(CollectionBehavior by) { } public CollectionBehaviorAttribute(Type factory) { }
                public CollectionBehaviorAttribute(string factory, string assembly) { }
                public bool DisableTestParallelization { get; set; } public int MaxParallelThreads { get; set; }
            }
            [AttributeUsage(AttributeTargets.Assembly)] public sealed class CollectionBehaviorAttribute<T> : Attribute { }
        }

        namespace Xunit.v3
        {
            public enum ParallelMode { None = 0, Collections = 1, All = 255 }
            public interface ICollectionAttribute { }
            [AttributeUsage(AttributeTargets.Assembly)] public sealed class ParallelizationAttribute : Attribute { public ParallelMode Mode { get; set; } public int MaxThreads { get; set; } }
        }

        namespace NUnit.Framework
        {
            [Flags] public enum ParallelScope { Default = 0, Self = 1, None = 2, Children = 256, Fixtures = 512, All = 257 }
            public class ParallelizableAttribute : Attribute { public ParallelizableAttribute() { } public ParallelizableAttribute(ParallelScope scope) { } }
            public sealed class NonParallelizableAttribute : ParallelizableAttribute { }
            public sealed class LevelOfParallelismAttribute : Attribute { public LevelOfParallelismAttribute(int level) { } }
            public class SetUpFixtureAttribute : Attribute { }
        }

        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            public class DoNotParallelizeAttribute : Attribute { }
            public class ParallelizeAttribute : Attribute { public int Workers { get; set; } }
        }

        namespace TUnit.Core
        {
            public class NotInParallelAttribute : Attribute { public NotInParallelAttribute() { } public NotInParallelAttribute(string key) { } public NotInParallelAttribute(string[] keys) { } public int Order { get; set; } }
            public class ParallelGroupAttribute(string group) : Attribute { public int Order { get; set; } }
            public sealed class ParallelLimiterAttribute<T> : Attribute { }
            public class TestRegisteredContext { public void SetParallelLimiter(object limit) { } }
        }
        """;

    /// <summary>What of the tests' own another assembly beside theirs declares.</summary>
    private const string Shared = """
        [NUnit.Framework.NonParallelizable] public abstract class Quiet { }
        public abstract class Louder<T> : Quiet { }
        public abstract class OneMethod { [Microsoft.VisualStudio.TestTools.UnitTesting.DoNotParallelize] public void M() { } }
        [Xunit.Collection("shared")] public abstract class Collected { }
        public sealed class ByCode : System.Attribute, Xunit.v3.ICollectionAttribute { }
        public sealed class Exclusive : TUnit.Core.NotInParallelAttribute { public Exclusive() : base("db") { } }
        """;

    private const string Usings = "using Xunit; using Xunit.v3; using NUnit.Framework; using Microsoft.VisualStudio.TestTools.UnitTesting; using TUnit.Core;\n";

    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Classes a mark never has beside each other are dealt as one, and one it has beside nothing runs alone, with those it is
    /// dealt with: each written as its name, <c>=</c> and the first of those it is dealt with where there is another, and
    /// <c>!</c> where it runs alone. A class no mark is about is dealt by itself.
    /// </summary>
    /// <param name="source">The tests.</param>
    /// <param name="dealt">Each class that is no mark of the row's own, as above, in the order of its name.</param>
    [Theory]
    // No mark: nothing is kept, whatever the framework's own order between classes is.
    [InlineData("class A { } class B { }", "A B")]
    // xUnit's collections, by each way one is named; a class of another collection, and one of none, are dealt apart.
    [InlineData("[Collection(\"x\")] class A { } [Collection(\"x\")] class B { } [Collection(\"y\")] class C { } class D { }", "A=A B=A C D")]
    [InlineData("class X { } [Collection(typeof(X))] class A { } [Collection<X>] class B { } [Collection(\"X\")] class C { }", "A=A B=A C X")]
    [InlineData("class A : Collected { } class B : Collected { } [Collection(\"own\")] class C : Collected { }", "A=A B=A C")]
    [InlineData("[ByCode] class A { } [ByCode] class B { } class C { }", "A=A B=A C")]
    // A collection that runs beside nothing.
    [InlineData("[CollectionDefinition(\"x\", DisableParallelization = true)] class D { } [Collection(\"x\")] class A { } [Collection(\"x\")] class B { } class C { }", "A=A! B=A! C D")]
    [InlineData("[CollectionDefinition(DisableParallelization = true)] class D { } [Collection(typeof(D))] class A { } class C { }", "A! C D")]
    [InlineData("[CollectionDefinition(\"x\")] class D { } [Collection(\"x\")] class A { } class C { }", "A C D")]
    // xUnit's assembly: one collection of every class with none, a factory whose collections only its code says, or no two at once.
    [InlineData("[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)] class A { } class B { } [Collection(\"x\")] class C { }", "A=A B=A C")]
    [InlineData("[assembly: CollectionBehavior(CollectionBehavior.CollectionPerClass)] class A { } class B { }", "A B")]
    [InlineData("[assembly: CollectionBehavior(typeof(A))] class A { } class B { }", "A=A B=A")]
    [InlineData("[assembly: CollectionBehavior<A>] class A { } class B { }", "A=A B=A")]
    [InlineData("[assembly: CollectionBehavior(\"F\", \"T\")] class A { } class B { }", "A=A B=A")]
    [InlineData("[assembly: CollectionBehavior(DisableTestParallelization = true)] class A { } class B { }", "A! B!")]
    [InlineData("[assembly: CollectionBehavior(MaxParallelThreads = 1)] class A { } class B { }", "A! B!")]
    [InlineData("[assembly: CollectionBehavior(MaxParallelThreads = 4)] class A { } class B { }", "A B")]
    [InlineData("[assembly: Parallelization(Mode = ParallelMode.None)] class A { } class B { }", "A! B!")]
    [InlineData("[assembly: Parallelization(MaxThreads = 1)] class A { } class B { }", "A! B!")]
    [InlineData("[assembly: Parallelization(Mode = ParallelMode.Collections)] class A { } class B { }", "A B")]
    // NUnit's, on a class, its base in another assembly, a method, a namespace's own set-up and the assembly, the nearest read.
    [InlineData("[NonParallelizable] class A { } class B { }", "A! B")]
    [InlineData("[Parallelizable(ParallelScope.None)] class A { } [Parallelizable(ParallelScope.Fixtures)] class B { } [Parallelizable] class C { }", "A! B C")]
    [InlineData("class A : Quiet { } class B : Louder<int> { } [Parallelizable(ParallelScope.Self)] class C : Quiet { }", "A! B! C")]
    [InlineData("class A { [NonParallelizable] public void M() { } public void N() { } } class B : A { } class C { }", "A! B! C")]
    [InlineData("namespace N { [SetUpFixture, NonParallelizable] class S { } class A { class I { } } } namespace N.M { class B { } } namespace O { class C { } }", "N.A! N.A+I! N.M.B! N.S! O.C")]
    [InlineData("[assembly: NonParallelizable] class A { } [Parallelizable] class B { }", "A! B")]
    [InlineData("[assembly: LevelOfParallelism(1)] class A { } [Parallelizable] class B { }", "A! B!")]
    // MSTest's.
    [InlineData("[DoNotParallelize] class A { } class B : OneMethod { } class C { }", "A! B! C")]
    [InlineData("[assembly: DoNotParallelize] class A { } class B { }", "A! B!")]
    [InlineData("[assembly: Parallelize(Workers = 1)] class A { } class B { }", "A! B!")]
    [InlineData("[assembly: Parallelize(Workers = 0)] class A { } class B { }", "A B")]
    // TUnit's: beside nothing, or beside none of a key; a class of two keys ties what shares either.
    [InlineData("[NotInParallel] class A { } class B { }", "A! B")]
    [InlineData("[NotInParallel(\"db\")] class A { } [NotInParallel(\"db\")] class B { } [NotInParallel(\"api\")] class C { } class D { }", "A=A B=A C D")]
    [InlineData("[NotInParallel(\"db\")] class A { } [NotInParallel(new[] { \"db\", \"net\" })] class B { } [NotInParallel(\"net\", Order = 1)] class C { } [NotInParallel(\"db \")] class D { }", "A=A B=A C=A D")]
    [InlineData("class A { [NotInParallel(\"db\")] public void M() { } } [NotInParallel(\"db\")] class B { } class C { [NotInParallel] public void M() { } }", "A=A B=A C!")]
    [InlineData("[assembly: NotInParallel(\"all\")] class A { } class B { } [NotInParallel(\"own\")] class C { }", "A=A B=A C")]
    [InlineData("[ParallelGroup(\"g\")] class A { } class B { }", "A! B")]
    // TUnit's limiters: of one, one process alone keeps to its limit; the widest that names one is the one it takes.
    [InlineData("class L { } [ParallelLimiter<L>] class A { } [ParallelLimiter<L>] class B { } class C { [ParallelLimiter<L>] public void M() { } } class D { }", "A=A B=A C=A D L")]
    [InlineData("class L { } class M { } [ParallelLimiter<L>] class A { } [ParallelLimiter<M>] class B : A { } [ParallelLimiter<M>] class C { [ParallelLimiter<L>] public void T() { } }", "A=A B=A C L M")]
    [InlineData("[assembly: ParallelLimiter<L>] class L { } class M { } [ParallelLimiter<M>] class A { } class B { }", "A=A B=A L=A M=A")]
    [InlineData("class R { public void M(TestRegisteredContext c) => c.SetParallelLimiter(this); } class A { }", "A! R!")]
    [InlineData("[Exclusive] class A { } class B { }", "A! B")]
    public void ClassesAMarkKeepsApart_AreDealtAsOne_OrRunAlone(string source, string dealt)
        => Assert.Equal(dealt, Dealt(source, null));

    /// <summary>
    /// Where a class is listed by a name no type of the assembly has, as NUnit lists a fixture given one of its own, it may
    /// be any of those marked: it runs alone where one is, and is dealt as any other where none is.
    /// </summary>
    [Fact]
    public void AClassListedByANameOfItsOwn_RunsAlone_OnlyWhereTheAssemblyMarksOne()
    {
        Assert.Equal("A! N.eu!", Dealt("[NonParallelizable] class A { }", ["A", "N.eu"]));
        Assert.Equal("A N.eu", Dealt("class A { }", ["A", "N.eu"]));
        Assert.Equal("Cart<Int32>(\"eu\")!", Dealt("[NonParallelizable] class Cart<T> { } class A { }", ["Cart<Int32>(\"eu\")"]));
    }

    /// <summary>
    /// What two assemblies name alike they never share, for each runs in a process of its own: only a class both hold ties
    /// what it is tied to in either.
    /// </summary>
    [Fact]
    public void CollectionsOfOneName_InTwoAssemblies_AreTwo()
    {
        const string Collected = "[Collection(\"x\")] class {0} { } [Collection(\"x\")] class {1} { }";

        Assert.Equal("A=A B=A C=C D=C", Both("C", "D"));
        Assert.Equal("A=A B=A C=A", Both("B", "C"));

        string Both(string third, string fourth)
        {
            var one = Marks(Collected.Replace("{0}", "A").Replace("{1}", "B"), $"One{third}");
            var two = Marks(Collected.Replace("{0}", third).Replace("{1}", fourth), $"Two{third}");

            return Said(DotnetClasses.Of(new[] { "A", "B", third, fourth }.Select(Test), [(one, ["A", "B"]), (two, [third, fourth])]));
        }
    }

    /// <summary>
    /// An application's marks are its assembly's, beside the executable that starts it, whether that is written with its
    /// ending or as Linux and macOS name one. One that is no assembly, or is not there, says why, and nothing is marked by it.
    /// </summary>
    [Fact]
    public void AnApplicationsMarks_AreItsAssemblys_AndOneThatCannotBeReadSaysWhy()
    {
        Marks("[NonParallelizable] class A { }", "One");
        _temp.WriteFile("bin/One", "starts it");
        _temp.WriteFile("bin/Two.dll", "no assembly");

        foreach (var application in new[] { "bin/One.dll", "bin/One.exe", "bin/One" })
        {
            Assert.True(DotnetMarks.Read(Tests, application, _temp.Path).Marks!.Of("A").BesideNothing);
        }

        const string Why = "which classes of '{0}' never run beside each other could not be read, for ";

        var (none, unread) = DotnetMarks.Read(Tests, "bin/None.dll", _temp.Path);

        Assert.Equal((null, Why.Replace("{0}", "bin/None.dll") + "it is no assembly of .NET, nor is one beside it"), (none, unread));
        Assert.StartsWith(Why.Replace("{0}", "bin/Two.dll"), DotnetMarks.Read(Tests, "bin/Two.dll", _temp.Path).Unread, StringComparison.Ordinal);
    }

    /// <summary>xUnit's configuration beside the assembly has each of its classes run beside nothing where it says one at a time; the one of its own name is read over the other's, and one that is no JSON says nothing.</summary>
    [Theory]
    [InlineData("xunit.runner.json", "{ \"parallelizeTestCollections\": false }", true)]
    [InlineData("xunit.runner.json", "{ \"parallelMode\": \"none\", }", true)]
    [InlineData("xunit.runner.json", "{ // one\n \"maxParallelThreads\": 1 }", true)]
    [InlineData("xunit.runner.json", "{ \"maxParallelThreads\": 4, \"parallelizeTestCollections\": true }", false)]
    [InlineData("Tests.xunit.runner.json", "{ \"maxParallelThreads\": 1 }", true)]
    [InlineData("xunit.runner.json", "none", false)]
    [InlineData("Tests.testconfig.json", "{ \"xUnit\": { \"parallelizeTestCollections\": false } }", true)]
    [InlineData("Tests.testconfig.json", "{ \"xUnit\": { \"maxParallelThreads\": \"1\" } }", true)]
    [InlineData("Tests.testconfig.json", "{ \"mstest\": { \"parallelism\": { \"workers\": 1 } } }", true)]
    [InlineData("Tests.testconfig.json", "{ \"MSTest\": { \"Parallelism\": { \"enabled\": false, }, } }", true)]
    [InlineData("Tests.testconfig.json", "{ \"mstest\": { \"parallelism\": { \"enabled\": true, \"workers\": 0 } } }", false)]
    [InlineData("Tests.testconfig.json", "{ \"commandLineOptions\": { \"maximum-parallel-tests\": 1 } }", true)]
    [InlineData("Tests.testconfig.json", "{ \"commandLineOptionDefaults\": { \"parallel\": \"none\" } }", false)]
    [InlineData("Tests.testconfig.json", "{ \"parallelMode\": \"none\" }", false)]
    [InlineData("testconfig.json", "{ \"mstest\": { \"parallelism\": { \"workers\": 1 } } }", false)]
    public void AConfigurationBesideIt_SaysOneAtATime(string file, string text, bool alone)
    {
        _temp.WriteFile($"bin/{file}", text);

        Assert.Equal(alone ? "A! B!" : "A B", Dealt("class A { } class B { }", null));
    }

    /// <summary>
    /// The options of a test application, and the settings of a <c>dotnet test</c> on its command line or in the file it is
    /// given, that have the tests run one at a time have the shards run so, the leg's line naming which.
    /// </summary>
    [Theory]
    [InlineData("--parallel none", "", "its command gives '--parallel none', which has its tests run one at a time")]
    [InlineData("-parallel:none", "", "its command gives '-parallel:none', which has its tests run one at a time")]
    [InlineData("-maxThreads 1", "", "its command gives '-maxThreads 1', which has its tests run one at a time")]
    [InlineData("--maximum-parallel-tests=1", "", "its command gives '--maximum-parallel-tests=1', which has its tests run one at a time")]
    [InlineData("--parallel collections --max-threads 8", "", null)]
    [InlineData("--settings a.runsettings", "<RunSettings><NUnit><NumberOfTestWorkers>0</NumberOfTestWorkers></NUnit></RunSettings>", "'{file}' gives NUnit.NumberOfTestWorkers '0', which has its tests run one at a time")]
    [InlineData("--settings a.runsettings", "<RunSettings><MSTest><Parallelize><Workers>1</Workers></Parallelize></MSTest></RunSettings>", "'{file}' gives MSTest.Parallelize.Workers '1', which has its tests run one at a time")]
    [InlineData("--settings a.runsettings", "<RunSettings><RunConfiguration><DisableParallelization>True</DisableParallelization></RunConfiguration></RunSettings>", "'{file}' gives RunConfiguration.DisableParallelization 'True', which has its tests run one at a time")]
    [InlineData("--settings a.runsettings", "<RunSettings><NUnit><NumberOfTestWorkers>4</NumberOfTestWorkers></NUnit></RunSettings>", null)]
    [InlineData("--config-file a.runsettings", "{ \"xUnit\": { \"parallelMode\": \"none\" } }", "'{file}' gives xUnit:parallelMode 'none', which has its tests run one at a time")]
    [InlineData("--config-file a.runsettings", "{ \"xUnit\": { \"parallelMode\": \"all\" } }", null)]
    [InlineData("--no-ansi", "mstest__parallelism__workers", "its environment gives mstest:parallelism:workers '1', which has its tests run one at a time")]
    public void AnApplicationToldToRunOneAtATime_HasItsShardsRunSo(string handed, string settings, string? told)
    {
        _temp.WriteFile("a.runsettings", settings);

        Assert.Equal(
            told?.Replace("{file}", _temp.Combine("a.runsettings"), StringComparison.Ordinal),
            OneWorker.OfApplication(Tests with { Variable = name => name == settings ? "1" : null }, handed.Split(' '), _temp.Path));
    }

    /// <summary>The settings after a <c>dotnet test</c>'s <c>--</c>, by their names as VSTest reads them, and a file of them that cannot be read, which says why.</summary>
    [Fact]
    public void ADotnetTestsSettings_SayOneAtATime_AndAFileThatCannotBeReadSaysWhy()
    {
        Assert.Equal("its command gives 'NUnit.NumberOfTestWorkers=1', which has its tests run one at a time", OneWorker.Setting(["RunConfiguration.MaxCpuCount=1", "NUnit.NumberOfTestWorkers=1"]));
        Assert.Equal("its command gives 'xunit.parallelizetestcollections = false', which has its tests run one at a time", OneWorker.Setting(["xunit.parallelizetestcollections = false"]));
        Assert.Null(OneWorker.Setting(["xUnit.MaxParallelThreads=4", "MSTest.Parallelize.Workers"]));

        _temp.WriteFile("b.runsettings", "<RunSettings>");

        Assert.StartsWith($"whether '{_temp.Combine("b.runsettings")}' has its tests run one at a time could not be read: ", OneWorker.SettingsFile(Tests, _temp.Combine("b.runsettings")), StringComparison.Ordinal);
    }

    /// <summary>The marks are read in work linear in the assembly: each class more, each a base deeper than the last, costs the same.</summary>
    [Fact]
    public void Marks_AreReadInStepsOfTheAssembly()
    {
        long[] steps = [.. new[] { 100, 200, 400 }.Select(count => DssHarness.Core.Work.Counted(() => Marks(
            "[NotInParallel(\"k\")] class A0 { }" + string.Concat(Enumerable.Range(1, count).Select(at => $"class A{at} : A{at - 1} {{ public void M() {{ }} }}")),
            $"Many{count}")))];

        Assert.Equal(steps[2] - steps[1], 2 * (steps[1] - steps[0]));
    }

    private SplitTests Tests => Shards.Tests(_temp.Path, "dotnet", _ => ["test"], new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty)));

    private static (string Class, ListedTest Test) Test(string name) => (name, new ListedTest($"{name}.M", $"{name}.M"));

    /// <summary>How the classes of <paramref name="source"/>, or those <paramref name="listed"/>, are dealt.</summary>
    private string Dealt(string source, IReadOnlyList<string>? listed)
    {
        var marks = Marks(source, "Tests");

        listed ??= [.. Declared(CSharpSyntaxTree.ParseText(source).GetRoot(), string.Empty).Order(StringComparer.Ordinal)];

        return Said(DotnetClasses.Of(listed.Select(Test), [(marks, listed)]));
    }

    private static string Said(IReadOnlyList<TestUnit> units)
        => string.Join(' ', units.Select(unit => $"{unit.Name}{(unit.Together is null ? string.Empty : $"={unit.Together}")}{(unit.Alone ? "!" : string.Empty)}"));

    private static IEnumerable<string> Declared(SyntaxNode node, string within) => node.ChildNodes().SelectMany(child => child switch
    {
        Microsoft.CodeAnalysis.CSharp.Syntax.NamespaceDeclarationSyntax space => Declared(space, $"{space.Name}."),
        Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax type => [$"{within}{type.Identifier.Text}", .. Declared(type, $"{within}{type.Identifier.Text}+")],
        _ => [],
    });

    /// <summary>The marks of the assembly <paramref name="name"/>, made of <paramref name="source"/> beside the frameworks' and what it shares.</summary>
    private DotnetMarks Marks(string source, string name)
    {
        Directory.CreateDirectory(_temp.Combine("bin"));

        var frameworks = Made(Frameworks, "Frameworks");
        var shared = Made(Shared, "Shared", frameworks);
        var (marks, unread) = DotnetMarks.Read(Tests, Made(Usings + source, name, frameworks, shared), _temp.Path);

        Assert.Null(unread);

        return marks!;
    }

    private string Made(string source, string name, params string[] references)
    {
        var file = _temp.Combine($"bin/{name}.dll");

        if (name is "Tests" || !File.Exists(file))
        {
            var made = CSharpCompilation.Create(
                name,
                [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)],
                CSharpTrees.Framework.Concat(references).Select(path => MetadataReference.CreateFromFile(path)),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(file, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(made.Success, string.Join('\n', made.Diagnostics));
        }

        return file;
    }
}
