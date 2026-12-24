using System.Collections.Concurrent;
using System.Text.Json;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Walks;
using Microsoft.CodeAnalysis;

namespace DssHarness.Tests;

/// <summary>One piece of work made of each of many items at once (<see cref="SideBySide"/>).</summary>
public sealed class SideBySideTests
{
    /// <summary>What each item makes stands in the items' order though a later one ends first, each made once, never more of them at once than are asked for, and each step of the work counted by whoever counts the caller's.</summary>
    [Fact]
    public void EachItem_IsMadeOnce_InTheItemsOrder_NeverMoreAtOnceThanAskedFor()
    {
        var items = Enumerable.Range(0, 400).ToList();
        var made = new ConcurrentBag<int>();
        var (under, most) = (0, 0);
        IReadOnlyList<string> results = [];

        var steps = Work.Counted(() => results = SideBySide.Each(
            items,
            item =>
            {
                Work.Step();
                var now = Interlocked.Increment(ref under);
                InterlockedMost(ref most, now);
                made.Add(item);
                Thread.SpinWait((items.Count - item) * 20);
                Interlocked.Decrement(ref under);
                return $"{item}";
            },
            TestContext.Current.CancellationToken,
            6));

        Assert.Equal(items.Select(item => $"{item}"), results);
        Assert.Equal(items, made.Order());
        Assert.InRange(most, 1, 6);
        Assert.Equal(items.Count, steps);
        Assert.Empty(SideBySide.Each<int, int>([], item => item, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The failure thrown is the first item's that fails, as it was thrown, though a later one fails before it does; every item
    /// begun has ended by then, and none is begun after.
    /// </summary>
    [Fact]
    public void TheFirstItemThatFails_IsWhatIsThrown_AsItWas()
    {
        for (var round = 0; round < 50; round++)
        {
            var (begun, ended) = (0, 0);

            var thrown = Assert.Throws<InvalidDataException>(() => SideBySide.Each<int, int>(
                [.. Enumerable.Range(0, 2000)],
                item =>
                {
                    Interlocked.Increment(ref begun);

                    try
                    {
                        Thread.SpinWait(item == 5 ? 20000 : 10);
                        return item >= 5 ? throw new InvalidDataException($"{item}") : item;
                    }
                    finally
                    {
                        Interlocked.Increment(ref ended);
                    }
                },
                TestContext.Current.CancellationToken));

            Assert.Equal("5", thrown.Message);
            Assert.Equal(begun, ended);
            Assert.InRange(begun, 6, 5 + CodebaseGraphService.ReadTogether);
        }
    }

    /// <summary>
    /// Where a thread beside the caller's cannot be started, what refused it is thrown once those started have ended the item
    /// each has under way, with no item begun after; where an item failed by then, that is what is thrown. Until the start
    /// itself has thrown, those started go on: here they always begin another item first.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AThreadThatCannotBeStarted_LeavesNoneOfTheOthersRunning(bool itemFails)
    {
        const int Items = 100000;
        var (begun, ended, starts) = (0, 0, 0);
        using var under = new CountdownEvent(3);
        using var refused = new ManualResetEventSlim();
        using var another = new ManualResetEventSlim();
        var each = Task.Run(() => SideBySide.Each<int, int>(
            [.. Enumerable.Range(0, Items)],
            item =>
            {
                if (Interlocked.Increment(ref begun) <= under.InitialCount)
                {
                    under.Signal();
                }
                else
                {
                    another.Set();
                }

                refused.Wait(TestContext.Current.CancellationToken);
                Thread.SpinWait(20000);
                Interlocked.Increment(ref ended);
                return itemFails ? throw new InvalidDataException($"{item}") : item;
            },
            8,
            take =>
            {
                if (starts++ < 3)
                {
                    return Task.Factory.StartNew(take, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }

                under.Wait(TestContext.Current.CancellationToken);
                refused.Set();

                if (!itemFails)
                {
                    another.Wait(TestContext.Current.CancellationToken);
                }

                throw new OutOfMemoryException("no thread more");
            },
            TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);

        var thrown = await Record.ExceptionAsync(() => each);
        var (begunThen, endedThen) = (begun, ended);

        Assert.Equal(itemFails ? "0" : "no thread more", thrown?.Message);
        Assert.Equal(begunThen, endedThen);
        Assert.InRange(begunThen, itemFails ? 3 : 4, Items - 1);
    }

    /// <summary>A stop is heard before the next item: the work under way ends, and the stop is what is thrown.</summary>
    [Fact]
    public void AStop_IsHeardBeforeTheNextItem()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var begun = 0;

        var thrown = Assert.ThrowsAny<OperationCanceledException>(() => SideBySide.Each<int, int>(
            [.. Enumerable.Range(0, 100000)],
            item =>
            {
                Interlocked.Increment(ref begun);
                stop.Cancel();
                return item;
            },
            stop.Token));

        Assert.Equal(stop.Token, thrown.CancellationToken);
        Assert.InRange(begun, 1, CodebaseGraphService.ReadTogether);
    }

    /// <summary>
    /// A bind of files side by side gives what one after another gives, to the byte: types of many parts, each in a file of its
    /// own, whose members, first uses and makings every file asks of; a file of two builds that compile it otherwise, joined in
    /// their order; and what a generator wrote, whose project says it in one order.
    /// </summary>
    [Fact]
    public void ABindOfFilesSideBySide_GivesWhatOneAfterAnotherGives()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var beside = temp.Combine("made");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(beside);
        var names = Enumerable.Range(0, 60).Select(at => $"F{at}.cs").ToList();
        var written = Enumerable.Range(0, 12).Select(at => Path.Combine(beside, $"G{at}.g.cs")).ToList();

        for (var at = 0; at < names.Count; at++)
        {
            File.WriteAllText(Path.Combine(root, names[at]), $$"""
                using System;
                public partial class Whole : IDisposable
                {
                    public static int S{{at}} = Other{{(at + 7) % 60}}.Made();
                #if NET10_0
                    public string M{{at}}(string a) => a + S{{(at + 1) % 60}} + new Whole().N{{(at + 3) % 60}}(1);
                #else
                    public string M{{at}}(int a) => a + "b" + S{{(at + 2) % 60}};
                #endif
                    public int N{{at}}(int a) { int Local(int b) => b + S{{at}}; Func<int, int> held = Local; return held(a) + Built.B{{at % 12}}(); }
                {{(at == 30 ? "    public void Dispose() { }" : string.Empty)}}
                }
                public class Other{{at}} : {{(at == 0 ? "object" : $"Other{at - 1}")}} { public static int Made() => new Other{{at}}().GetHashCode(); public override string ToString() => $"{base.ToString()}{nameof(Whole)}"; }
                """);
        }

        for (var at = 0; at < written.Count; at++)
        {
            File.WriteAllText(written[at], $"public static partial class Built {{ private static readonly int Kept{at} = Whole.S{at * 5}; public static int B{at}() => Kept{at} + new Whole().N{at}(B{(at + 1) % 12}()) + new Other{at}().GetHashCode(); }}\n");
        }

        var compilations = new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, root), root, CSharpTrees.PlaceOf(root));
        var project = CSharpTrees.Project(Path.Combine(root, "Tree.csproj"), [CSharpTrees.Library("net10.0", ["/define:NET10_0", .. names]), CSharpTrees.Library("net9.0", names)], [.. written]);
        var (_, compiled, assemblies) = CSharpTrees.Compile(compilations, root, [project with { Generated = [.. project.Generated, .. project.Generated] }]);
        Assert.All(compiled, build => Assert.Empty(build.Compilation!.GetDiagnostics(TestContext.Current.CancellationToken).Where(said => said.Severity == DiagnosticSeverity.Error)));
        var alone = Bound(1);

        Assert.Equal(names.Count, alone.Count - 1);
        Assert.All(Enumerable.Range(0, 5), _ => Assert.Equal(alone, Bound(16)));

        List<string> Bound(int together)
        {
            var bound = CSharpBinder.Bind(compiled, root, [.. names], assemblies, cancellationToken: TestContext.Current.CancellationToken, together: together);
            return [.. bound.Files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key} {JsonSerializer.Serialize(file.Value, JsonStateFile.LineOptions)}"), JsonSerializer.Serialize(bound.Projects, JsonStateFile.LineOptions)];
        }
    }

    /// <summary>
    /// And of what a bind asks beside the compiler: a project another compiler compiles, whose declarations each file asks it
    /// for; the member a test's data source names, found on the class that runs the test; the fixtures a collection's name
    /// joins; and what an attribute built on NUnit's gives it through a chain of constructors other files declare.
    /// </summary>
    [Fact]
    public void ABindOfTestsAndOfAnotherCompilersProject_SideBySide_GivesWhatOneAfterAnotherGives()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        var packages = temp.Combine("packages");
        Directory.CreateDirectory(Path.Combine(root, "Far"));
        Directory.CreateDirectory(packages);
        var (xunit, nunit, far) = (Path.Combine(packages, "xunit.v3.core.dll"), Path.Combine(packages, LibraryStandIns.NUnit + ".dll"), Path.Combine(packages, "Far.dll"));
        File.WriteAllBytes(xunit, MsbuildDouble.Emit("xunit.v3.core", MsbuildDouble.XunitSource));
        File.WriteAllBytes(nunit, LibraryStandIns.CompiledNUnit());
        File.WriteAllText(Path.Combine(root, "Far", "Far.cs"), "namespace Far;\npublic record Pair(int A, int B);\npublic class Case { public virtual int Runs() => 1; }\n" + CSharpTrees.Each(5, at => $"public class Kept{at} {{ public static int Held; public int Count() => Held; }}\n"));
        var names = Enumerable.Range(0, 48).Select(at => $"T{at}.cs").ToList();

        for (var at = 0; at < names.Count; at++)
        {
            File.WriteAllText(Path.Combine(root, names[at]), $$"""
                using System.Collections.Generic;
                public class T{{at}} : {{(at % 6 == 0 ? "Far.Case" : $"T{at - 1}")}}
                {
                    [Xunit.Theory, Xunit.MemberData("Rows")] public void Each{{at}}(int value) { }
                    public static new IEnumerable<object[]> Rows => new[] { new object[] { new Far.Kept{{at % 5}}().Count() + Far.Kept{{(at + 1) % 5}}.Held } };
                    public override int Runs() => base.Runs() + new Far.Pair(1, 2).A;
                }
                [Xunit.CollectionDefinition("c{{at % 7}}")] public class D{{at}} { }
                [Xunit.Collection("c{{(at + 3) % 7}}")] public class U{{at}} { [Xunit.Fact] public void Uses() { } }
                public class Fix{{at}}Attribute : {{(at % 6 == 0 ? "NUnit.Framework.TestFixtureAttribute" : $"Fix{at - 1}Attribute")}} { public Fix{{at}}Attribute(int a) : base(a) { } }
                [Fix{{(at + 11) % names.Count}}(1)] public class G{{at}}<T> { [NUnit.Framework.Test] public void Runs() { } }
                """);
        }

        var compilations = new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, root), root, CSharpTrees.PlaceOf(root));
        var project = Path.Combine(root, "Far", "Far.csproj");
        File.WriteAllBytes(far, Emitted(CSharpTrees.Compile(compilations, root, [CSharpTrees.Project(project, [CSharpTrees.Library("net10.0", "Far.cs")])]).Compiled[0]));
        var (_, compiled, assemblies) = CSharpTrees.Compile(
            new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, root), root, CSharpTrees.PlaceOf(root)),
            root,
            [CSharpTrees.Project(project, [CSharpTrees.Library("net10.0", "Far.cs")]), CSharpTrees.Project(Path.Combine(root, "Near.csproj"), [CSharpTrees.Library("net10.0", [$"/reference:\"{xunit}\"", $"/reference:\"{nunit}\"", $"/reference:\"{far}\"", .. names])])]);
        var (other, near) = (compiled.Single(build => build.Project == project), compiled.Single(build => build.Project != project));
        Assert.Empty(near.Compilation!.GetDiagnostics(cancellationToken).Where(said => said.Severity == DiagnosticSeverity.Error));
        var asked = 0;
        near = near with
        {
            Across = [new CSharpAcross(near.Compilation!.References.Single(reference => reference.Display == far), project, documented =>
            {
                Interlocked.Increment(ref asked);
                var declared = DocumentationCommentId.GetSymbolsForDeclarationId(documented, other.Compilation!).First();
                return new CompilerDeclared([.. CSharpBinder.SpotsOf(declared).Select(spot => (spot.Tree.FilePath, spot.At))], CSharpBinder.ItsTypes(declared));
            })],
        };
        HashSet<string> repository = ["Far/Far.cs", .. names];
        var alone = Bound(1);

        Assert.True(asked > 0);
        Assert.Contains(alone["T0.cs"].References, reference => reference.Targets?.Any(target => target.EndsWith("Far.Kept0", StringComparison.Ordinal)) == true);
        Assert.Contains(alone["T0.cs"].References, reference => reference.Name == "Rows" && reference.Targets?.Any(target => target.EndsWith("T5.Rows", StringComparison.Ordinal)) == true);
        Assert.Contains(alone["T0.cs"].References, reference => reference.Qualifier?.Kind == CodeQualifierKinds.Fixture && reference.Targets?.Count > 1);
        Assert.All(alone["T0.cs"].Nodes.Where(node => node.Name.StartsWith('G')), node => Assert.False(node.RunsNone));
        Assert.All(Enumerable.Range(0, 5), _ => Assert.Equal(Texts(alone), Texts(Bound(16))));

        IReadOnlyDictionary<string, FileExtract> Bound(int together)
        {
            var ids = new CompilerIds(CSharpIds.AssemblyOf);
            _ = CSharpBinder.Bind([other], root, repository, assemblies, shared: ids, cancellationToken: cancellationToken, together: together);
            return CSharpBinder.Bind([near], root, repository, assemblies, shared: ids, cancellationToken: cancellationToken, together: together).Files;
        }

        static List<string> Texts(IReadOnlyDictionary<string, FileExtract> bound)
            => [.. bound.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key} {JsonSerializer.Serialize(file.Value, JsonStateFile.LineOptions)}")];

        static byte[] Emitted(CSharpCompiled build)
        {
            using var image = new MemoryStream();
            Assert.True(build.Compilation!.Emit(image).Success);
            return image.ToArray();
        }
    }

    /// <summary>
    /// A file whose binding fails among others bound beside it: its failure is what the bind throws, as it is, and of several
    /// that fail the first file's, however many are bound at once, memory that ran out among them - and a stop asked for while a file is bound is heard before
    /// the next one is begun.
    /// </summary>
    [Fact]
    public void AFileThatFailsAmongOthers_AndAStop_EndABindAsOneAfterAnotherWould()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("tree");
        Directory.CreateDirectory(root);
        const int Files = 200;
        var uses = Enumerable.Range(0, Files).Select(at => $"U{at}.cs").ToList();
        var named = Enumerable.Range(0, Files).Select(at => $"N{at}.cs").ToList();

        for (var at = 0; at < Files; at++)
        {
            File.WriteAllText(Path.Combine(root, uses[at]), $"public class U{at} {{ public int Of() => N{at}.Made(); }}\n");
            File.WriteAllText(Path.Combine(root, named[at]), $"public static class N{at} {{ public static int Made() => {at}; }}\n");
        }

        string[] names = [.. uses, .. named];
        var compilations = new CSharpCompilations(CSharpTrees.Files, PathCase.In(CSharpTrees.Files, root), root, CSharpTrees.PlaceOf(root));
        var (_, compiled, assemblies) = CSharpTrees.Compile(compilations, root, [CSharpTrees.Project(Path.Combine(root, "Tree.csproj"), [CSharpTrees.Library("net10.0", names)])]);
        var whole = CSharpBinder.Bind(compiled, root, [.. names], assemblies, cancellationToken: TestContext.Current.CancellationToken).Files;

        foreach (var together in new[] { 1, 2, 16 })
        {
            // Every file from the fifth on names one whose extract does not read.
            var failed = Assert.Throws<InvalidDataException>(() => Bound(together, path => int.Parse(path[1..^3], System.Globalization.CultureInfo.InvariantCulture) >= 5 ? throw new InvalidDataException(path) : whole[path], TestContext.Current.CancellationToken));
            Assert.Equal("N5.cs", failed.Message);

            // Memory that ran out as one was bound is what the bind ends with, never an answer without that file.
            Assert.Throws<OutOfMemoryException>(() => Bound(together, path => path == "N5.cs" ? throw new OutOfMemoryException() : whole[path], TestContext.Current.CancellationToken));

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var read = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => Bound(
                together,
                path =>
                {
                    Interlocked.Increment(ref read);
                    stop.Cancel();
                    return whole[path];
                },
                stop.Token));
            Assert.InRange(read, 1, together);
        }

        void Bound(int together, Func<string, FileExtract?> extract, CancellationToken cancellationToken)
            => CSharpBinder.Bind(compiled, root, [.. names], assemblies, known: new CompilerKnown(named.ToHashSet(StringComparer.Ordinal), extract), files: uses.ToHashSet(StringComparer.Ordinal), cancellationToken: cancellationToken, together: together);
    }

    private static void InterlockedMost(ref int most, int now)
    {
        for (var seen = Volatile.Read(ref most); now > seen;)
        {
            seen = Interlocked.CompareExchange(ref most, now, seen);
        }
    }
}
