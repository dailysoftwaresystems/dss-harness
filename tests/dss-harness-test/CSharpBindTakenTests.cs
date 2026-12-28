using System.Collections.Concurrent;
using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// A bind of a whole tree keeps the extract of each file on the disk as the file is bound (<see cref="CodeGraphResolveRequest.Take"/>), so it holds
/// those of the files under way and never the whole tree's, and what comes after it reads each back once.
/// </summary>
/// <remarks>Alone (<see cref="MemoryMeasured"/>): one row has everything collected as each file is taken.</remarks>
[Collection(MemoryMeasured.Name)]
public sealed class CSharpBindTakenTests
{
    /// <summary>
    /// A file's text is let go once its tree is made, and given again as it was, with its lines, by whoever asks the tree: whatever the text holds that is no code -
    /// what no build takes, what is no word of the language, line ends of each kind, a text with no end. Red where the tree is parsed from a text it keeps.
    /// </summary>
    [Theory]
    [InlineData("class A\r\n{\r\n    /// <summary>One.</summary>\r\n    int M() => 1; // two\r\n}\r\n")]
    [InlineData("#if NONE\nclass Gone { not code ; }\n#else\nclass A;\n#endif\n#line 7 \"b.razor\"\nclass B;")]
    [InlineData("\uFEFFclass A { string S = \"\u00e9\uD83D\uDE00\"; \u0001 ` } } }\r\u2028\u0085 /* no end")]
    [InlineData("")]
    public void ATreesText_IsHeldByItsNodesAlone_AndGivenAgainAsItWas(string written)
    {
        var (tree, given) = Parsed(written);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(written.Length == 0, given.TryGetTarget(out _));
        var (text, known) = (tree.GetText(TestContext.Current.CancellationToken), Microsoft.CodeAnalysis.Text.SourceText.From(written));
        Assert.Equal(written, text.ToString());
        Assert.Equal(written.Length, text.Length);
        Assert.Equal(known.Lines.Select(line => line.SpanIncludingLineBreak), text.Lines.Select(line => line.SpanIncludingLineBreak));
        var (from, to) = (Math.Min(1, written.Length), Math.Min(4, written.Length));
        Assert.Equal(written[from..to], text.ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(from, to)));

        // A text of its own, which only the tree may hold once this has returned; an empty one is every empty one's.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (Microsoft.CodeAnalysis.SyntaxTree Tree, WeakReference<string> Given) Parsed(string written)
        {
            var own = new string(written.AsSpan());
            return (CSharpParsedText.Parse(own, Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default, "a.cs"), new WeakReference<string>(own));
        }
    }

    /// <summary>
    /// Of forty files, no extract is held once its file is taken but those of the files other threads are at: each is looked for as the next is taken,
    /// everything collected first. Red where the bind holds what it bound until its end.
    /// </summary>
    [Fact]
    public async Task ABindOfAWholeTree_HoldsTheExtractsOfTheFilesUnderWayAlone()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var store = new CodeGraphKeptExtracts((path, name) => throw new InvalidOperationException($"'{path}' is read back as the tree is bound"));
        var taken = new List<WeakReference>();
        var most = 0;

        var bound = await BindAsync(build, temp, (path, file) =>
        {
            lock (taken)
            {
                GC.Collect();
                most = Math.Max(most, taken.Count(one => one.IsAlive));
                taken.Add(new WeakReference(file.Extract));
            }

            return file.KeptAs(store.Of(path, path));
        });

        Assert.Null(bound.Failed);
        Assert.Equal(40, taken.Count);
        Assert.Equal(Names, bound.Files.Keys.Order(StringComparer.Ordinal));
        Assert.All(bound.Files, file => Assert.Equal(file.Key, file.Value.Kept?.Name));
        Assert.True(most <= CodebaseGraphService.ReadTogether, $"{most} of the extracts taken were held as another file was, past the {CodebaseGraphService.ReadTogether} files bound at once");
    }

    /// <summary>An extract that cannot be kept ends the bind as what it is, a failure of the graph's own files, never as C#'s resolver failing: that would leave every file bound to nothing and say the compiler did.</summary>
    [Fact]
    public async Task AnExtractThatCannotBeKept_EndsTheBindAsItIs_NeverAsItsResolversFailure()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var full = new IOException("There is not enough space on the disk.");

        Assert.Same(full, await Assert.ThrowsAsync<IOException>(() => BindAsync(build, temp, (_, _) => throw full)));
    }

    /// <summary>
    /// A sync of a whole tree writes each file's bound extract once and reads it back once, for the link. Red where what is let go is read again by each that asks it.
    /// </summary>
    [Fact]
    public async Task ASyncOfAWholeTree_WritesEachBoundExtractOnce_AndReadsItBackOnce()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var files = new Extracts(tree.Harness.FileSystem, tree.Run.GraphExtractsDirectory);
        await WrittenAsync(tree.WithFiles(files).Over([.. CodeGraphExtractors.OfThisBuild.All]));
        await tree.SyncAsync();

        var entries = tree.Manifest().Files;
        var linked = entries.Keys.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Names, linked);

        foreach (var file in linked.Select(path => tree.Run.GraphExtractFile(entries[path].Extract!)))
        {
            Assert.Equal((file, 1), (file, files.Reads.GetValueOrDefault(file)));
        }

        Assert.DoesNotContain(files.Reads, file => file.Value > 1);
    }

    /// <summary>What a resolver had taken before it failed is named by no file of the graph, and is swept as the sync ends. Red where a failed bind leaves its extracts on the disk.</summary>
    [Fact]
    public async Task WhatWasTakenBeforeAResolverFailed_IsNamedByNothing_AndIsSwept()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var failing = new FailingAtTheEnd(new ToyResolver([]));
        tree.Resolving(failing);
        tree.Write("a.toy", "class A\n");
        tree.Write("b.toy", "class B\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        Assert.Equal(["a.toy", "b.toy"], failing.Taken.Select(taken => taken.Path));

        var named = tree.Manifest().Files.Values.Select(entry => entry.Extract).OfType<string>().Select(tree.Run.GraphExtractFile).Order(StringComparer.Ordinal).ToList();
        Assert.DoesNotContain(failing.Taken, taken => named.Contains(tree.Run.GraphExtractFile(taken.Name)));
        Assert.Equal(named, Directory.EnumerateFiles(tree.Run.GraphExtractsDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
    }

    /// <summary>The forty files, in order.</summary>
    private static readonly List<string> Names = [.. Enumerable.Range(10, 40).Select(at => $"F{at.ToString(CultureInfo.InvariantCulture)}.cs")];

    /// <summary>The text of the file named <paramref name="name"/>: it calls the one after it.</summary>
    private static string Text(string name)
    {
        var at = Names.IndexOf(name);
        return $"public static class {name[..^3]} {{ public static int M() => {(at + 1 < Names.Count ? $"{Names[at + 1][..^3]}.M()" : "1")}; }}\n";
    }

    private static async Task WrittenAsync(CodebaseGraphTree tree)
    {
        tree.Project("P.csproj");

        foreach (var name in Names)
        {
            tree.Write(name, Text(name));
        }

        await tree.CommitAsync();
    }

    private static Task<CodeGraphBinding> BindAsync(MsbuildDouble build, TempDirectory temp, Func<string, CodeGraphBoundFile, CodeGraphBoundFile> keep)
    {
        var entries = CSharpTrees.Write(temp, [("P.csproj", new MsbuildProject().Text), .. Names.Select(name => (name, Text(name)))]);
        var resolvers = new CodeGraphResolvers([new CSharpResolver(build, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, [])], build);

        return resolvers.BindAsync(
            resolvers.All[0],
            new CodeGraphTree(temp.Path, temp.Combine(".resolved"), entries),
            path => path.EndsWith(".csproj", StringComparison.Ordinal) ? new FileExtract([]) : null,
            new ResolverPreparation(build, CSharpTrees.RowEnvironment()),
            TestContext.Current.CancellationToken,
            keep);
    }

    /// <summary>Counts how often each file below <paramref name="folder"/> is opened to be read.</summary>
    private sealed class Extracts(IFileSystem inner, string folder) : PassThroughFileSystem(inner)
    {
        public ConcurrentDictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

        public override Stream OpenRead(string path)
        {
            if (path.StartsWith(folder, StringComparison.Ordinal))
            {
                Reads.AddOrUpdate(path, 1, static (_, count) => count + 1);
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>A toy resolver that has each file taken as it is bound, and fails once every one is.</summary>
    private sealed class FailingAtTheEnd(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        /// <summary>Each file taken, with what its extract was kept by.</summary>
        public List<(string Path, string Name)> Taken { get; } = [];

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => inner.JudgeAsync(tree, cancellationToken);

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            foreach (var (path, file) in (await inner.BindAsync(request, cancellationToken)).OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                Taken.Add((path, request.Take!(path, file).Kept!.Name));
            }

            throw new InvalidOperationException("the toy toolchain is gone.");
        }
    }
}
