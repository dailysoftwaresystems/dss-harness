using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using NSubstitute;
using Graph = DssHarness.Tests.CodebaseGraphTree;

namespace DssHarness.Tests;

/// <summary>
/// The sync of a run's codebase graph over real git and real trees, with a toy language: what it reads, what it reuses
/// and why, every state a file is listed in, what it never lists, what it seeds from, and the records it leaves.
/// </summary>
public sealed class CodebaseGraphServiceTests
{
    /// <summary>
    /// A first sync reads every file it keeps, links them, and writes the manifest, the link result, an extract for each
    /// file read and one line of <c>sync.jsonl</c>, and tells of it.
    /// </summary>
    [Fact]
    public async Task AFirstSync_ReadsEveryFile_LinksThem_AndWritesItsRecords()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\ncall B\n");
        graph.Write("src/b.toy", "class B\n");
        graph.Write("notes.txt", "plain\n");
        graph.WriteBytes("logo.bin", [0x89, 0x50, 0x00, 0x47]);
        await graph.CommitAsync();

        var synced = await graph.SyncAsync();
        var manifest = graph.Manifest();
        var symbols = graph.Symbols();

        Assert.Equal((5, 4, 0, 0, 0, false), (synced.Files, synced.Extracted, synced.Reused, synced.Removed, synced.Hashed, synced.Dirty));
        Assert.Equal(await graph.HeadAsync(), synced.Commit);
        Assert.Equal(["listed:1", "markdown:1", "toy:2"], synced.Languages.Select(language => $"{language.Language}:{language.Files}"));
        Assert.Equal([("logo.bin", CodeFileStates.Binary)], synced.Skipped.Select(file => (file.Path, file.State)));
        Assert.Null(synced.Rebuilt);
        Assert.Null(synced.SeededFrom);

        Assert.Equal(CodeFileStates.Parsed, manifest.Files["src/a.toy"].State);
        Assert.Equal(CodeFileStates.Outlined, manifest.Files["README.md"].State);
        Assert.Equal(CodeFileStates.Listed, manifest.Files["notes.txt"].State);
        Assert.Equal(CodeFileStates.Binary, manifest.Files["logo.bin"].State);
        Assert.Equal("19.9.9", manifest.Tool);
        Assert.Equal(graph.Tree, manifest.Tree);
        Assert.Equal(manifest.Digest, symbols.Graph);
        Assert.Contains(symbols.Edges, edge => edge is { From: "toy:A", To: "toy:B", Kind: CodeEdgeKinds.Instantiates, Confidence: CodeConfidences.Doubted });
        Assert.Equal(4, graph.Extracts().Count);

        Assert.Equal(symbols.Edges.Count, synced.EdgeKinds.Sum(kind => kind.Count));
        Assert.Equal(synced.EdgeKinds.Select(kind => kind.Kind).Order(StringComparer.Ordinal), synced.EdgeKinds.Select(kind => kind.Kind));
        Assert.All(synced.EdgeKinds, kind => Assert.Equal(symbols.Edges.Count(edge => edge.Kind == kind.Kind), kind.Count));
        Assert.Contains(new CodebaseGraphEdgeKind(CodeEdgeKinds.Instantiates, 1), synced.EdgeKinds);

        var line = Assert.Single(graph.SyncLines());
        Assert.Contains("\"why\":\"graph#1\"", line, StringComparison.Ordinal);
        Assert.Contains("\"extracted\":4", line, StringComparison.Ordinal);
        Assert.Contains("{\"kind\":\"instantiates\",\"count\":1}", line, StringComparison.Ordinal);
        var told = Assert.Single(graph.Events.OfType<GraphSynced>());
        Assert.Equal((graph.Run.GraphDirectory, CodebaseGraphService.BaseView, "graph#1", 5, 4, 0, 0), (told.Graph, told.View, told.Why, told.Listed, told.Extracted, told.Reused, told.Removed));
    }

    /// <summary>A sync of a tree that has not changed reads no file, and keeps the lookups it has.</summary>
    [Fact]
    public async Task ASyncOfAnUnchangedTree_ReadsNoFile()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var reads = graph.Toy.Reads;
        var symbols = File.ReadAllText(graph.LookupsFile);

        var synced = await graph.SyncAsync();

        Assert.Equal((0, 2, 0), (synced.Extracted, synced.Reused, synced.Hashed));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal(symbols, File.ReadAllText(graph.LookupsFile));
        Assert.Equal(2, graph.SyncLines().Count);
    }

    /// <summary>
    /// A changed file is hashed and read again, alone, and the tree is dirty; once it is committed, the blob git gives it
    /// is the one already read, and it is not read again.
    /// </summary>
    [Fact]
    public async Task AChangedFile_IsReadAgainAlone_AndNotOnceCommitted()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Write("src/b.toy", "class B\nclass C\n");
        var changed = await graph.SyncAsync();

        Assert.Equal((1, 1, true), (changed.Extracted, changed.Hashed, changed.Dirty));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:C");

        await graph.CommitAsync();
        var committed = await graph.SyncAsync();

        Assert.Equal((0, 0, false), (committed.Extracted, committed.Hashed, committed.Dirty));
    }

    /// <summary>
    /// A file kept unread for its state - binary, claimed by two - whose content changed is looked at again, as is a file
    /// read whatever its size: its state is its blob's, never its path's.
    /// </summary>
    [Fact]
    public async Task ASettledFileWhoseContentChanged_IsLookedAtAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.WriteBytes("logo.toy", [0x63, 0x00, 0x0A]);
        graph.Write("big.toy", "class Big\n" + new string('x', 300) + "\n");
        graph.Write("both.amb", "either\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Write("logo.toy", "class Logo\n");
        graph.Write("big.toy", "class Big\n");
        graph.Write("both.amb", "or\n");
        var synced = await graph.SyncAsync();
        var files = graph.Manifest().Files;

        Assert.Equal((3, 2), (synced.Hashed, synced.Extracted));
        Assert.Equal((CodeFileStates.Parsed, CodeFileStates.Parsed), (files["logo.toy"].State, files["big.toy"].State));
        Assert.Equal((CodeFileStates.Ambiguous, (await graph.RunGitAsync("hash-object", "both.amb")).Trim()), (files["both.amb"].State, files["both.amb"].Blob));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Logo");
    }

    /// <summary>A raised version reads again the files of its implementation and no other, and the old extracts are removed.</summary>
    [Fact]
    public async Task ARaisedVersion_ReadsItsFilesAgain_AndNoOther()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Toy.Version = 2;
        var synced = await graph.SyncAsync();

        Assert.Equal((2, 1), (synced.Extracted, synced.Reused));
        Assert.Equal(3, graph.Extracts().Count);
        Assert.DoesNotContain(graph.Extracts(), name => name.EndsWith(".toy-1.json.gz", StringComparison.Ordinal));
        Assert.Contains(new CodeGraphExtractorVersion("toy", 2), graph.Manifest().Extractors);
    }

    /// <summary>
    /// A file is read with the settings every configuration above it a run may take gives - what pytest collects tests by, for a
    /// Python file - and with every one of the tree's, which name a class's methods for a class built on it in any file; its
    /// entry and its extract's name hold their digest: a configuration whose settings changed has each file that takes them -
    /// every Python file of the tree - read again, its blob as it was, and no other; one changed otherwise has none read again
    /// but itself.
    /// </summary>
    [Fact]
    public async Task AConfigurationsChangedSettings_ReadTheFilesThatTakeThemAgain_AndNoOther()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over(new PythonExtractor(), new PyprojectExtractor(), new ListedExtractor(), new MarkdownExtractor()).Resolving();
        graph.Write("shop/pytest.ini", "[pytest]\npython_files = check_*.py\npython_functions = check\n");
        graph.Write("shop/tests/check_cart.py", "def check_total():\n    assert True\n");
        graph.Write("web/test_page.py", "def test_page():\n    assert True\n");
        graph.Write("README.md", "# Shop\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        var files = graph.Manifest().Files;
        Assert.NotNull(files["shop/tests/check_cart.py"].Settings);
        Assert.NotNull(files["web/test_page.py"].Settings);
        Assert.NotEqual(files["shop/tests/check_cart.py"].Settings, files["web/test_page.py"].Settings);
        Assert.Null(files["README.md"].Settings);
        Assert.Contains((await graph.ReadOnlyAsync())!.Extract("shop/tests/check_cart.py")!.Nodes, node => node is { Name: "check_total", Test: true });

        // A file changed below it is read once, with the settings the last link knew.
        graph.Write("shop/tests/check_cart.py", "def check_total():\n    assert 1\n");
        Assert.Equal(1, (await graph.SyncAsync()).Extracted);

        graph.Write("shop/pytest.ini", "[pytest]\npython_files = check_*.py\npython_functions = check\naddopts = -q\n");
        var same = await graph.SyncAsync();

        Assert.Equal(1, same.Extracted);

        graph.Write("shop/pytest.ini", "[pytest]\n");
        var changed = await graph.SyncAsync();

        Assert.Equal(3, changed.Extracted);
        Assert.Null(graph.Manifest().Files["shop/tests/check_cart.py"].Settings);
        Assert.Null(graph.Manifest().Files["web/test_page.py"].Settings);
        Assert.DoesNotContain((await graph.ReadOnlyAsync())!.Extract("shop/tests/check_cart.py")!.Nodes, node => node.Test);
    }

    /// <summary>
    /// A binding that moves the settings a file gives - bound after each file that takes them was read with those it gave as
    /// read - leaves the tree no settings: the next sync makes them of every file as it is linked and reads each file that takes
    /// them again with them, so no file is held as read with settings no file of the tree gives any longer. Red where the sync
    /// keeps the settings its files were read with.
    /// </summary>
    [Fact]
    public async Task ABindingThatMovesTheSettingsAFileGives_LeavesTheTreeNone_SoTheNextSyncReadsTheFilesThatTakeThemAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over(new PythonExtractor(), new PyprojectExtractor(), new ListedExtractor(), new MarkdownExtractor()).Resolving(new Ungiving());
        graph.Write("shop/pytest.ini", "[pytest]\npython_files = check_*.py\npython_functions = check\n");
        graph.Write("shop/tests/check_cart.py", "def check_total():\n    assert True\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        // Read with the settings the configuration gave as read, which its binding took away after.
        Assert.NotNull(graph.Manifest().Files["shop/tests/check_cart.py"].Settings);

        graph.Write("shop/tests/check_more.py", "def check_more():\n    assert True\n");
        await graph.SyncPathsAsync("shop/tests/check_more.py");

        Assert.Null(graph.Manifest().Files["shop/tests/check_cart.py"].Settings);
        Assert.DoesNotContain((await graph.ReadOnlyAsync())!.Extract("shop/tests/check_cart.py")!.Nodes, node => node.Test);
    }

    /// <summary>A resolver of pytest's configurations that binds each to the very extract the graph holds of it, giving no settings.</summary>
    private sealed class Ungiving : ICodeGraphResolver
    {
        public string Language => "pyproject";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(new CodeGraphJudgement([]));

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, CodeGraphBoundFile>>(request.Entries
                .Where(entry => entry.Value.Language == Language && request.Held(entry.Key) is not null)
                .ToDictionary(entry => entry.Key, entry => new CodeGraphBoundFile(request.Held(entry.Key)! with { Bound = true, Gives = null }, "bound:ungiving"), StringComparer.Ordinal));
    }

    /// <summary>A new implementation that claims files the fallback listed takes them, and reads them.</summary>
    [Fact]
    public async Task ANewClaimant_TakesItsFilesFromTheFallback()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        var before = await graph.Over(new ListedExtractor(), new MarkdownExtractor()).SyncAsync();

        Assert.Equal(CodeFileStates.Listed, graph.Manifest().Files["src/a.toy"].State);

        var after = await graph.Over(graph.Toy, new ListedExtractor(), new MarkdownExtractor()).SyncAsync();

        Assert.Equal((2, 1, 1), (before.Extracted, after.Extracted, after.Reused));
        Assert.Equal(CodeFileStates.Parsed, graph.Manifest().Files["src/a.toy"].State);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
    }

    /// <summary>
    /// A claim the workflow maps an ending by, come since the last sync, gives the files of that ending to the
    /// implementation it names: they are read again by it, and every other file keeps its extract.
    /// </summary>
    [Fact]
    public async Task AClaimCome_ReadsAgainTheFilesItGivesAnotherImplementation_AndNoOther()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.lang.json", "class B\n");
        await graph.CommitAsync();
        await graph.Over(graph.Toy, new JsonExtractor(), new ListedExtractor(), new MarkdownExtractor()).SyncAsync();

        Assert.Equal("json", graph.Manifest().Files["src/b.lang.json"].Language);

        var claimed = await graph.Shaped(CodebaseGraphShape.Of(null, null, null, null, null, null, claims: new Dictionary<string, IReadOnlyList<string>> { ["toy"] = [".lang.json"] })).SyncAsync();

        Assert.Equal((1, 2), (claimed.Extracted, claimed.Reused));
        Assert.Equal("toy", graph.Manifest().Files["src/b.lang.json"].Language);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:B");
    }

    /// <summary>
    /// The keys' join follows the workflow's keyNaming: a policy come since the last sync links the graph again, reading
    /// no file, joining a bound document's key to the member of its type and none of another type of that name; and an
    /// agent's view is linked under the policies its base was synced by. Its C# files are its project's, bound by their compiler.
    /// </summary>
    [Fact]
    public async Task AChangedKeyNaming_LinksAgainReadingNoFile_AndAViewJoinsUnderItsBases()
    {
        const string Key = "json:app.json#calling_convention";
        const string Property = "csharp:/Repository/Reader.CallingConvention";
        const string Reads = "using System.IO;\nusing System.Text.Json;\n";

        using var graph = await Graph.CreateAsync();
        graph.Project(Graph.RepositoryProject, Graph.RepositoryBuild);
        graph.Write("app.json", "{ \"calling_convention\": \"cdecl\" }\n");
        graph.Write("Reader.cs", Reads + "class Reader\n{\n    Options Read() => JsonSerializer.Deserialize<Options>(File.ReadAllText(\"app.json\"))!;\n}\n");
        graph.Write("Options.cs", "class Options\n{\n    public string CallingConvention { get; set; }\n}\n");
        graph.Write("Other.cs", "class Other\n{\n    public string CallingConvention { get; set; }\n}\n");
        await graph.CommitAsync();
        await graph.Over(new CSharpExtractor(), new JsonExtractor(), new ListedExtractor(), new MarkdownExtractor()).SyncAsync();

        Assert.DoesNotContain(graph.Symbols().Edges, edge => edge is { To: Key, Kind: CodeEdgeKinds.Uses, Confidence: not CodeConfidences.Doubted });

        var snake = await graph.Shaped(CodebaseGraphShape.Of(null, null, null, null, null, keyNaming: [CodebaseGraphShape.SnakeCase])).SyncAsync();

        Assert.Equal(0, snake.Extracted);
        Assert.Equal(
            ["csharp:/Repository/Options.CallingConvention"],
            graph.Symbols().Edges.Where(edge => edge is { To: Key, Kind: CodeEdgeKinds.Uses, Confidence: not CodeConfidences.Doubted }).Select(edge => edge.From));

        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "Reader.cs", Reads + "class Reader\n{\n    public string CallingConvention { get; set; }\n\n    Reader Read() => JsonSerializer.Deserialize<Reader>(File.ReadAllText(\"app.json\"))!;\n}\n");
        await graph.SyncViewAsync("w", worktree);
        var read = (await graph.CheckAsync("w", worktree, "Reader.cs")).Read;

        // As sure as the read of the file is: the path a literal names, found as the only file of its name.
        Assert.Contains(read.Symbols.Edges, edge => edge is { From: Property, To: Key, Kind: CodeEdgeKinds.Uses, Confidence: CodeConfidences.Unique });
    }

    /// <summary>A manifest that does not read is never guessed at: the graph is built again whole, and says why.</summary>
    [Fact]
    public async Task AManifestThatDoesNotRead_IsBuiltAgainWhole()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        File.WriteAllText(graph.Run.GraphManifestFile, File.ReadAllText(graph.Run.GraphManifestFile).Replace($"\"schema\": {CodeGraphManifest.CurrentSchema}", "\"schema\": 99", StringComparison.Ordinal));

        // What only the manifest that does not read named is named by no record once it is written again - an extract
        // of it, as the stray stands for, goes with the sweep, though this process synced the graph before.
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "ab", "stray.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "{}");

        var synced = await graph.SyncAsync();

        Assert.False(File.Exists(stray));
        Assert.Equal(2, synced.Extracted);
        Assert.StartsWith("its manifest did not read, and a graph is never guessed at: ", synced.Rebuilt, StringComparison.Ordinal);
        Assert.Contains("schema is 99", synced.Rebuilt, StringComparison.Ordinal);
        Assert.Contains("\"rebuilt\":", graph.SyncLines()[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A graph a release through 0.7.2 wrote - its manifest of schema 1, its link in symbols.jsonl and its journal -, or a build since, of schema 5, is built again whole by the
    /// first sync, which says so once and takes that link out; the next finds a graph as any other. Red where what the release kept is left
    /// beside the lookups, or the graph is built again twice.
    /// </summary>
    /// <param name="schema">The schema of its manifest.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task AGraphAnEarlierBuildWrote_IsBuiltAgainOnce_AndTheLinkItKeptGoesOut(int schema)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        File.WriteAllText(graph.Run.GraphManifestFile, File.ReadAllText(graph.Run.GraphManifestFile).Replace($"\"schema\": {CodeGraphManifest.CurrentSchema}", $"\"schema\": {schema}", StringComparison.Ordinal));
        Directory.Delete(graph.Run.GraphLookupsDirectory, recursive: true);
        File.WriteAllText(graph.Run.GraphSymbolsFile, "{}\n");
        File.WriteAllText(graph.Run.GraphSymbolsJournalFile, "{}\n");

        var first = await graph.Restarted().SyncAsync();
        var second = await graph.Restarted().SyncAsync();

        Assert.Contains($"schema is {schema}", first.Rebuilt, StringComparison.Ordinal);
        Assert.Equal((2, 2), (first.Listed, first.Extracted));
        Assert.False(File.Exists(graph.Run.GraphSymbolsFile));
        Assert.False(File.Exists(graph.Run.GraphSymbolsJournalFile));
        Assert.Equal((0, null), (second.Extracted, second.Rebuilt));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
    }

    /// <summary>
    /// A graph another linker's revision linked is linked again by the next process, though no file changed, and no
    /// file is read again: the manifest still reads, and only the lookups name the linker.
    /// </summary>
    [Fact]
    public async Task AGraphOfAnotherLinker_IsLinkedAgain_AndNoFileIsReadAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\ncall B\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.LookupsMadeOf(made => made with { Linker = CodeGraphLinker.Revision + 1 });
        var reads = graph.Toy.Reads;

        var synced = await graph.Restarted().SyncAsync();

        Assert.Equal((0, 3, null), (synced.Extracted, synced.Reused, synced.Rebuilt));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal(CodeGraphLinker.Revision, graph.Symbols().Linker);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:B", Kind: CodeEdgeKinds.Instantiates });
        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
    }

    /// <summary>
    /// A configuration that extends a file of the tree by its absolute path - the machine's, an ESLint one's here - reaches
    /// that file: each link of the tree, a sync's and a read's that links in memory alike, is told where the tree stands.
    /// </summary>
    [Fact]
    public async Task AnExtendsOfAFileOfTheTreeByItsAbsolutePath_ReachesIt_AsEachLinkIsToldWhereTheTreeStands()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("cfg/.eslintrc.json", $$"""{ "extends": "{{graph.Tree.Replace('\\', '/')}}/shared/base.json" }""");
        graph.Write("shared/base.json", "{}");
        await graph.CommitAsync();
        await graph.SyncAsync();

        static bool Reached(CodeEdge edge) => edge is { From: "file:cfg/.eslintrc.json", To: "file:shared/base.json", Kind: CodeEdgeKinds.Imports };

        Assert.Contains(graph.Symbols().Edges, Reached);

        graph.LookupsMadeOf(made => made with { Linker = CodeGraphLinker.Revision + 1 });

        Assert.Contains((await graph.Restarted().ReadOnlyAsync())!.Symbols.Edges, Reached);
    }

    /// <summary>
    /// A tree moved whole with its run's records, as a directory renamed or mounted elsewhere is, is linked again by its next
    /// sync there though no file of it changed: an import by the machine's absolute path reaches the file that path names
    /// where the tree stands now, and one by a path of where it stood reaches none - a whole sync's, and a sync's by paths that
    /// found nothing changed, with nothing read again and the manifest's digest what it was. And lookups left behind their
    /// manifest - a process stopped between the two writings - are never taken for that manifest's where they were made of the tree
    /// as it stood before, by a read only and by the next sync alike. Red where lookups are kept by the manifest's digest
    /// and the linker's revision alone.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATreeMovedElsewhere_IsLinkedAgainByItsNextSyncThere_ThoughNoFileOfItChanged(bool whole)
    {
        using var graph = await Graph.CreateAsync();
        var (here, there) = (graph.Tree.Replace('\\', '/'), graph.Elsewhere.Replace('\\', '/'));
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("here/.eslintrc.json", $$"""{ "extends": "{{here}}/shared/base.json" }""");
        graph.Write("there/.eslintrc.json", $$"""{ "extends": "{{there}}/shared/base.json" }""");
        graph.Write("shared/base.json", "{}");
        await graph.CommitAsync();
        await graph.SyncAsync();

        static string[] Reading(CodeGraphSymbolsFile symbols)
            => [.. symbols.Edges.Where(edge => edge is { To: "file:shared/base.json", Kind: CodeEdgeKinds.Imports }).Select(edge => edge.From)];

        var (digest, left) = (graph.Manifest().Digest, File.ReadAllBytes(graph.LookupsFile));
        Assert.Equal(["file:here/.eslintrc.json"], Reading(graph.Symbols()));

        graph.MoveElsewhere();
        var synced = whole ? await graph.SyncAsync() : await graph.SyncPathsAsync("shared/base.json");

        Assert.Equal(0, synced!.Extracted);
        Assert.Equal((digest, graph.Tree), (graph.Manifest().Digest, graph.Manifest().Tree));
        Assert.Equal(["file:there/.eslintrc.json"], Reading(graph.Symbols()));

        // The lookups of the tree as it stood, left behind the manifest of where it stands.
        File.WriteAllBytes(graph.LookupsFile, left);

        Assert.Equal(["file:there/.eslintrc.json"], Reading((await graph.Restarted().ReadOnlyAsync())!.Symbols));

        _ = whole ? await graph.Restarted().SyncAsync() : await graph.Restarted().SyncPathsAsync("shared/base.json");

        Assert.Equal(["file:there/.eslintrc.json"], Reading(graph.Symbols()));
    }

    /// <summary>
    /// Lookups left behind their manifest - a process stopped between the two writings - are never taken for that manifest's
    /// where their keys were joined under other naming policies than the manifest says: the next sync links the tree again, though
    /// the manifest's digest, which is of its files alone, is the one they were made from. Red where lookups do not say the
    /// naming they were made under.
    /// </summary>
    [Fact]
    public async Task LookupsLeftBehindAManifestOfOtherNamingPolicies_AreMadeAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "type A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var left = File.ReadAllBytes(graph.LookupsFile);
        graph.Shaped(CodebaseGraphShape.Default with { KeyNaming = [CodebaseGraphShape.SnakeCase] });
        await graph.SyncAsync();

        Assert.Equal([CodebaseGraphShape.SnakeCase], graph.LookupsMade().KeyNaming);

        File.WriteAllBytes(graph.LookupsFile, left);
        await graph.Restarted().SyncAsync();

        Assert.Equal([CodebaseGraphShape.SnakeCase], graph.Manifest().KeyNaming);
        Assert.Equal([CodebaseGraphShape.SnakeCase], graph.LookupsMade().KeyNaming);
    }

    /// <summary>
    /// A comparison tells what a change took out was before it by views of the tree it links in memory, each told where the
    /// tree stands as a sync's link is: a file a configuration extends by its absolute path, taken out, was what that
    /// configuration read - the step from the file's text to the configuration's is said gone - as the tree's own views before
    /// and after the change say it. Red where a comparison's views are linked of a tree standing elsewhere: the configuration
    /// then read none of it, and nothing is said gone.
    /// </summary>
    [Fact]
    public async Task WhatAComparisonTellsWasBefore_ReadsAnExtendsByItsAbsolutePath_AsTheTreesOwnViewsReadIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("cfg/.eslintrc.json", $$"""{ "extends": "{{graph.Tree.Replace('\\', '/')}}/shared/base.json" }""");
        graph.Write("shared/base.json", "{}");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var blob = (await graph.RunGitAsync("rev-parse", "HEAD:shared/base.json")).Trim();
        var before = new CodebaseGraphQueries((await graph.CheckAsync(null, null)).Read);
        File.Delete(Path.Combine(graph.Tree, "shared", "base.json"));
        await graph.CommitAsync();
        await graph.SyncAsync();
        var after = new CodebaseGraphQueries((await graph.CheckAsync(null, null)).Read);

        var compared = await graph.Restarted().Service.CompareAsync(
            graph.Request(),
            [new CodeFileSides("shared/base.json", new CodeFileSide.Blob(blob), CodeFileSide.Nothing)],
            reach: true,
            TestContext.Current.CancellationToken);
        List<GraphAffecting> changes = [.. compared.Before!.Changes.Select(was => was.Change)];

        Assert.Null(compared.Unheld);
        Assert.Contains(
            compared.Before!.Steps.Values.SelectMany(steps => steps),
            step => step.To == CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Content, "file:cfg/.eslintrc.json"));
        Assert.Equal(Json(CodebaseAffected.Before(before, after, changes)), Json(compared.Before));

        static string Json(GraphBefore? made) => JsonSerializer.Serialize(made, JsonStateFile.Options);
    }

    /// <summary>A step that says rebuild reads every file again, whatever the graph holds.</summary>
    [Fact]
    public async Task ARebuild_ReadsEveryFileAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/gone.toy", "class Gone\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        File.Delete(Path.Combine(graph.Tree, "src", "gone.toy"));

        var synced = await graph.SyncAsync(rebuild: true);

        // It keeps nothing it read, and counts what left the graph all the same.
        Assert.Equal((2, 0, 1), (synced.Extracted, synced.Reused, synced.Removed));
        Assert.Equal("the step said rebuild: every file is extracted again", synced.Rebuilt);

        // Asked again of a tree that did not change, it links the graph again too.
        File.SetLastWriteTimeUtc(graph.LookupsFile, DateTime.UnixEpoch);
        await graph.SyncAsync(rebuild: true);

        Assert.NotEqual(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(graph.LookupsFile));
    }

    /// <summary>
    /// A side-task's first sync seeds from the newest graph of the repository's runs or side-tasks alike: a side-task's
    /// graph is held under its records in the one shape every graph's records take, so the same seed answers for it.
    /// </summary>
    [Fact]
    public async Task AFirstSync_OfASideTask_SeedsFromTheNewestGraph_RunsAndSideTasksAlike()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.ForRun("alpha").SyncAsync();
        graph.Clock.Advance(TimeSpan.FromMinutes(1));

        var side = OrchestratorLayout.RecordLessGraph("t1", Path.Combine(graph.Layout.SideTasksDirectory, "t1"));
        var first = await graph.Service.SyncAsync(new CodebaseGraphSync(graph.Layout, side, CodebaseGraphShape.Default, graph.WorktreesRoot, Rebuild: false, "the side-task 't1' opened"), TestContext.Current.CancellationToken);

        Assert.Equal("alpha", first.SeededFrom);

        // The side-task's own graph seeds the next comer, run or side-task, once it is the newest.
        graph.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await graph.ForRun("bravo").SyncAsync();

        Assert.Equal("t1", second.SeededFrom);
    }

    /// <summary>
    /// A run's first sync starts from the graph of the earlier run synced last - not the first or the last by name -
    /// copying the extracts it reuses, and reads only what changed since; nothing is counted removed from a graph it never
    /// had.
    /// </summary>
    [Fact]
    public async Task AFirstSync_SeedsFromTheRunSyncedLast_AndReadsOnlyWhatChanged()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/gone.toy", "class Gone\n");
        await graph.CommitAsync();

        foreach (var run in new[] { "alpha", "zulu", "bravo" })
        {
            await graph.ForRun(run).SyncAsync();
            graph.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        File.Delete(Path.Combine(graph.Tree, "src", "gone.toy"));
        graph.Write("src/new.toy", "class New\n");
        await graph.CommitAsync();
        var reads = graph.Toy.Reads;

        var synced = await graph.ForRun("mike").SyncAsync();

        Assert.Equal("bravo", synced.SeededFrom);
        Assert.Equal((1, 2, 0), (synced.Extracted, synced.Reused, synced.Removed));
        Assert.Equal(reads + 1, graph.Toy.Reads);
        Assert.Equal(3, graph.Extracts().Count);
        Assert.Contains("\"seededFrom\":\"bravo\"", graph.SyncLines()[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A run's first sync passes over the graph of a run whose deletion has begun - the mark down beside its record (agent.json.deleting), as
    /// delete-orchestrator puts it - though it was synced last: a run being deleted reads as gone, and what its removal under
    /// way leaves seeds nothing; the run synced last before it seeds the sync. Red where the seed's look at the other runs
    /// (CodebaseGraphService's Previous) does not ask OrchestrationStore.Gone. A mark there that does not read is a
    /// deletion begun all the same: red where it is taken for none (OrchestrationStore.Gone through
    /// OrchestrationStore.DeletionMark).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFirstSync_PassesOverARunBeingDeleted_AndSeedsFromTheOneSyncedLastBesides(bool markReads)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();

        foreach (var run in new[] { "alpha", "bravo" })
        {
            await graph.ForRun(run).SyncAsync();
            graph.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var bravo = OrchestratorLayout.Of(graph.Layout, "bravo");
        var record = new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "bravo", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Parallel = 1 };
        graph.Store.WriteOrchestrator(bravo, record);

        if (markReads)
        {
            graph.Store.MarkDeleting(bravo, record, deleteEvidence: false);
        }
        else
        {
            File.WriteAllText(bravo.DeletionMarkFile, "not a mark\n");
        }

        var synced = await graph.ForRun("mike").SyncAsync();

        Assert.Equal("alpha", synced.SeededFrom);
    }

    /// <summary>
    /// A run's first sync looking for a graph to seed from, over another run beside which a mark of a deletion begun is down
    /// that this process could not read at all, ends well and seeds nothing from that run: whether it is being deleted cannot
    /// be told, so what a removal under way may be taking away is never copied, and another run's record never ends this
    /// one's sync. Its graph is the one built from nothing. Red where the mark's failure ends the sync, and where that run is
    /// taken for one that stands (CodebaseGraphService's Previous through OrchestrationStore.Gone).
    /// </summary>
    [Fact]
    public async Task AFirstSync_OverARunWhoseMarkCouldNotBeReadAtAll_SeedsNothingFromIt_AndEndsWell()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.ForRun("bravo").SyncAsync();

        var bravo = OrchestratorLayout.Of(graph.Layout, "bravo");
        var record = new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "bravo", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Parallel = 1 };
        graph.Store.WriteOrchestrator(bravo, record);
        graph.Store.MarkDeleting(bravo, record, deleteEvidence: false);
        var mike = graph.ForRun("mike").WithFiles(new Held(graph.Harness.FileSystem, bravo.DeletionMarkFile));

        var synced = await mike.SyncAsync();
        var made = Whole();
        var again = await mike.SyncAsync(rebuild: true);

        Assert.Equal((null, 0, 2), (synced.SeededFrom, synced.Reused, synced.Extracted));
        Assert.Equal(2, again.Extracted);
        Assert.Equal(Whole(), made);
        Assert.Contains("toy:A", made, StringComparison.Ordinal);

        // The graph as its records hold it: what each file came to, its extracts and its link.
        string Whole() => string.Join('\n', JsonSerializer.Serialize(mike.Manifest().Files, JsonStateFile.LineOptions), string.Join(' ', mike.Extracts()), JsonSerializer.Serialize(mike.Symbols(), JsonStateFile.LineOptions));
    }

    /// <summary>
    /// What no implementation is ever given is never listed: the credential slots, the tool's own state and the
    /// workflows' own files - the prompts every step is given - tracked or not; nor what the repository ignores. A runner
    /// action beside them, the repository's own code, is graphed. And the tool's own state is no change of the tree.
    /// </summary>
    [Fact]
    public async Task TheCredentialSlotsAndTheToolsOwnState_AreNeverListed_NorAnIgnoredFile()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write(".gitignore", "*.log\n");
        graph.Write(".harness-config/runner/.secrets/token", "secret\n");
        graph.Write(".harness-config/workflows/flow/prompts/plan.toy", "class Prompted\n");
        graph.Write(".harness-config/runner/actions/corpus/run.toy", "class Corpus\n");
        await graph.CommitAsync(force: ".harness-config/runner/.secrets/token");
        graph.Write(".harness-config/sshItems/host/id", "key\n");
        graph.Write(".harness-config/workflows/flow/prompts/review.toy", "class Prompted\n");
        graph.Write(".m/worker/a.toy", "class Worker\n");
        graph.Write("debug.log", "noise\n");

        var synced = await graph.SyncAsync();

        Assert.Equal([".gitignore", ".harness-config/runner/actions/corpus/run.toy", "README.md"], graph.Manifest().Files.Keys);
        Assert.False(synced.Dirty);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id is "toy:Worker" or "toy:Prompted");
        Assert.Contains(HarnessLayout.WorkflowsDirectoryRelative, CodebaseGraphService.NeverListed(".worktrees"));
    }

    /// <summary>
    /// A file untracked is graphed, a file deleted from the tree leaves it - counted removed - and a file git ignores is
    /// never graphed.
    /// </summary>
    [Fact]
    public async Task AnUntrackedFileIsGraphed_ADeletedOneLeaves_AndAnIgnoredOneIsNot()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write(".gitignore", "ignored.toy\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        File.Delete(Path.Combine(graph.Tree, "src", "a.toy"));
        graph.Write("src/new.toy", "class New\n");
        graph.Write("ignored.toy", "class Ignored\n");
        var synced = await graph.SyncAsync();

        Assert.Equal([".gitignore", "README.md", "src/new.toy"], graph.Manifest().Files.Keys);
        Assert.Equal((1, 1, 1, true), (synced.Removed, synced.Extracted, synced.Hashed, synced.Dirty));
    }

    /// <summary>
    /// Every state a file the core does not give an implementation is in: a Git LFS pointer, undecodable, claimed by two
    /// that both say yes, a link git records as one, a submodule, an extract that is none - one that gives settings of a kind
    /// its implementation does not say it gives among them - each listed with why; and none for its size alone.
    /// </summary>
    [Fact]
    public async Task EveryStateTheCoreGivesAFile_IsListedWithWhy()
    {
        using var graph = await Graph.CreateAsync();
        var head = await graph.HeadAsync();
        graph.Write("big.toy", "class Big\n" + new string('x', 300) + "\n");
        graph.Write("model.toy", "version https://git-lfs.github.com/spec/v1\noid sha256:" + new string('a', 64) + "\nsize 9\n");
        graph.WriteBytes("bad.toy", [0x63, 0xE9, 0x0A]);
        graph.Write("both.amb", "either\n");
        graph.Write("boom.toy", "boom\n");
        graph.Write("wrong.toy", "wrong\n");
        graph.Write("gives.toy", "gives\n");
        graph.Write("linked", "target.toy");
        await graph.RunGitAsync("config", "core.symlinks", "false");
        await graph.CommitAsync();
        var blob = (await graph.RunGitAsync("hash-object", "-w", "linked")).Trim();
        await graph.RunGitAsync("rm", "--cached", "--quiet", "linked");
        await graph.RunGitAsync("update-index", "--add", "--cacheinfo", $"120000,{blob},linked");
        await graph.RunGitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},vendor/sub");
        Directory.CreateDirectory(Path.Combine(graph.Tree, "vendor", "sub"));
        await graph.RunGitAsync("commit", "--quiet", "-m", "link and submodule");

        var synced = await graph.SyncAsync();
        var states = synced.Skipped.ToDictionary(file => file.Path, file => (file.State, file.Why));

        // A link and a submodule are listed without a read, and a first sync keeps nothing it never had.
        Assert.Equal(0, synced.Reused);

        Assert.False(states.ContainsKey("big.toy"));
        Assert.Equal(CodeFileStates.Parsed, graph.Manifest().Files["big.toy"].State);
        Assert.Equal((CodeFileStates.Binary, "a Git LFS pointer, whose file git keeps elsewhere"), states["model.toy"]);
        Assert.Equal(CodeFileStates.Unreadable, states["bad.toy"].State);
        Assert.Equal((CodeFileStates.Ambiguous, "'ambone', 'ambtwo' each say by their content tests that it is theirs"), states["both.amb"]);
        Assert.Equal(CodeFileStates.Unreadable, states["boom.toy"].State);
        Assert.StartsWith("its implementation 'toy' failed on it: ", states["boom.toy"].Why, StringComparison.Ordinal);
        Assert.Equal((CodeFileStates.Link, "a link, or a path one lies along, which the graph does not follow"), states["linked"]);
        Assert.Equal((CodeFileStates.Submodule, "a submodule, which the graph does not enter"), states["vendor/sub"]);
        Assert.Equal(CodeFileStates.Unreadable, states["wrong.toy"].State);
        Assert.StartsWith("its implementation 'toy' answered what is no extract: its node 'toy:Wrong': its lines 1-9 are not lines of the file's 1", states["wrong.toy"].Why, StringComparison.Ordinal);
        Assert.Equal((CodeFileStates.Unreadable, "its implementation 'toy' answered what is no extract: it gives settings of 'toy-naming', which 'toy' does not say it gives"), states["gives.toy"]);
        Assert.Equal(["bad.toy", "boom.toy", "gives.toy", "wrong.toy"], synced.Unreadable.Select(file => file.Path));

        // Settled states are kept, unread, while their blob is; an unreadable file is looked at again.
        var again = await graph.SyncAsync();
        Assert.Equal((0, 0, synced.Files - 4), (again.Extracted, again.Hashed, again.Reused));
    }

    /// <summary>
    /// Generated code is kept, marked and read like any other under <c>low</c>; under <c>exclude</c> it is listed
    /// <c>generated</c> and its declarations left out - and a change of the shape alone reads nothing again.
    /// </summary>
    [Fact]
    public async Task GeneratedCode_IsKeptUnderLow_AndLeftOutUnderExclude_WithoutAReadAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("gen.toy", "// generated\nclass Gen\n");
        await graph.CommitAsync();

        var low = await graph.SyncAsync();
        var entry = graph.Manifest().Files["gen.toy"];

        Assert.Equal((CodeFileStates.Parsed, "a generator wrote it"), (entry.State, entry.Why));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Gen");
        Assert.DoesNotContain(low.Skipped, file => file.Path == "gen.toy");

        var exclude = await graph.Shaped(CodebaseGraphShape.Default with { ExcludeGenerated = true }).SyncAsync();

        Assert.Equal(0, exclude.Extracted);
        Assert.Equal(CodeFileStates.Generated, graph.Manifest().Files["gen.toy"].State);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id == "toy:Gen");
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "file:gen.toy");
        Assert.Contains(exclude.Skipped, file => file is { Path: "gen.toy", State: CodeFileStates.Generated });
    }

    /// <summary>
    /// The shape's patterns decide which paths are graphed; its languages which implementations read - a file whose claimant
    /// is left out is the fallback's - and a change of them reads such files again.
    /// </summary>
    [Fact]
    public async Task TheShapesPatternsAndLanguages_DecideWhatIsGraphed_AndHowItIsRead()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        graph.Write("docs/x.md", "# X\n");
        await graph.CommitAsync();

        await graph.Shaped(CodebaseGraphShape.Of(["src/**", "docs/**"], ["src/b.toy"], ["markdown"], null, null, null)).SyncAsync();

        Assert.Equal(["docs/x.md", "src/a.toy"], graph.Manifest().Files.Keys);
        Assert.Equal(("listed", CodeFileStates.Listed), (graph.Manifest().Files["src/a.toy"].Language, graph.Manifest().Files["src/a.toy"].State));
        Assert.Equal(["markdown"], graph.Manifest().Languages);

        var all = await graph.Shaped(CodebaseGraphShape.Of(["src/**", "docs/**"], ["src/b.toy"], null, null, null, null)).SyncAsync();

        Assert.Equal(1, all.Extracted);
        Assert.Equal(("toy", CodeFileStates.Parsed), (graph.Manifest().Files["src/a.toy"].Language, graph.Manifest().Files["src/a.toy"].State));
        Assert.Null(graph.Manifest().Languages);
        Assert.Empty(all.Notes);

        // A choice takes each of its alternatives, and an include that takes no file is said, each sync of the whole tree.
        var chosen = await graph.Shaped(CodebaseGraphShape.Of(["{src,docs}/*.{toy,md}", "lib/*.{c,h}"], null, null, null, null, null)).SyncAsync();

        Assert.Equal(["docs/x.md", "src/a.toy", "src/b.toy"], graph.Manifest().Files.Keys);
        Assert.Equal(["codebaseGraph.include names 'lib/*.{c,h}', which takes no file of the tree the graph keeps: nothing of the graph is there by it."], chosen.Notes);
    }

    /// <summary>
    /// A sync of a run's graph whose run was deleted - read by its name alone, its folder gone - names itself under no run
    /// and brings no folder of it back: it is refused as the run that is not there (13), nothing of the graph written; a
    /// graph kept beside no record - the tree's own - syncs as it did. Red where an orchestrator read by its name alone names
    /// its sync outside the door of one that stands (OrchestrationStore.BeginGraphSyncs).
    /// </summary>
    [Fact]
    public async Task ASyncOfADeletedRunsGraph_IsRefusedAsNotThere_AndBringsNoFolderBack()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var run = graph.ForRun("alpha").Run;
        Directory.Delete(run.Directory, recursive: true);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.SyncAsync());

        Assert.Equal((HarnessExit.Refused, OrchestrationReports.NoOrchestrator("alpha")), (refused.ExitCode, refused.Message));
        Assert.True(OrchestratorGoneException.Is(refused));
        Assert.False(Directory.Exists(run.Directory));
    }

    /// <summary>
    /// A sweep leaves every extract alone while another process has a sync of the run's graph under way - one that wrote, or
    /// took, extracts its record does not name yet - and the next sync to end once its syncs ended removes what no record
    /// names; a process named whose lock no one holds ended without taking its name out, is no bar, and is taken out. Red
    /// where a sweep looks at no other process's syncs, or keeps the name of one that ended.
    /// </summary>
    [Fact]
    public async Task AnExtractNoRecordNames_IsLeftAlone_WhileAnotherProcessHasASyncUnderWay()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "ab", "stray.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "{}");

        var other = graph.Store.BeginGraphSyncs(graph.Run);
        await graph.Restarted().SyncAsync();

        Assert.True(File.Exists(stray));

        other.Dispose();
        var ended = Path.Combine(graph.Run.GraphSyncsDirectory, "0123456789abcdef0123456789abcdef");
        File.WriteAllText(ended, string.Empty);
        await graph.Restarted().SyncAsync();

        Assert.False(File.Exists(stray));
        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// An extract no record names - what a crash or an earlier state left - is removed by a process's first sync, of a tree
    /// that did not change too; then by a sync that wrote a record no longer naming one it named, and never looked for by
    /// a sync that did not.
    /// </summary>
    [Fact]
    public async Task AnExtractNoRecordNames_IsRemoved_ByAProcesssFirstSync_AndByOneThatUnnamedAnExtract()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "ab", "stray.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "{}");

        var unchanged = await graph.Restarted().SyncAsync();

        Assert.Equal(0, unchanged.Extracted);
        Assert.False(File.Exists(stray));

        File.WriteAllText(stray, "{}");
        graph.Write("src/b.toy", "class B\n");
        await graph.SyncAsync();

        Assert.True(File.Exists(stray));
        Assert.Equal(4, graph.Extracts().Count);

        graph.Write("src/a.toy", "class A\nclass A2\n");
        await graph.SyncAsync();

        Assert.False(File.Exists(stray));
        Assert.Equal(3, graph.Extracts().Count);
    }

    /// <summary>
    /// A sync by paths sweeps the extracts its change stopped naming alone: the one its changed file named goes, and an
    /// extract no record names that it did not stop naming - one a crash left after the process's first sweep - is left to
    /// the next whole sweep, so a sync by paths never lists every extract. Red where a sync by paths looks at every
    /// extract, or sweeps nothing of its change.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_SweepsTheExtractsItsChangeStoppedNaming_AndNoOther()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var was = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "ab", "stray.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "{}");
        graph.Write("a.toy", "class A\nclass A2\n");

        _ = await graph.SyncPathsAsync("a.toy");

        var now = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        Assert.NotEqual(was, now);
        Assert.Equal((false, true, true), (File.Exists(was), File.Exists(stray), File.Exists(now)));
    }

    /// <summary>
    /// A sync by paths that finds the file it was given gone sweeps the extract that file's entry named: the extracts on disk
    /// are those the manifest names, as a whole sweep leaves them. Red where an entry taken out leaves what it named.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_SweepsTheExtractOfAFileThatIsGone()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var gone = graph.Run.GraphExtractFile(graph.Manifest().Files["b.toy"].Extract!);
        Assert.True(File.Exists(gone));
        File.Delete(Path.Combine(graph.Tree, "b.toy"));

        _ = await graph.SyncPathsAsync("b.toy");

        Assert.DoesNotContain("b.toy", graph.Manifest().Files.Keys);
        Assert.False(File.Exists(gone));
        Assert.Equal(graph.Manifest().Files.Values.Select(entry => entry.Extract).OfType<string>().Select(name => Path.GetFileName(graph.Run.GraphExtractFile(name))).Order(StringComparer.Ordinal), graph.Extracts());
    }

    /// <summary>
    /// A sync by paths whose changed file its resolver binds sweeps the extract its own read gave the file before the bind
    /// replaced it - one no record ever named - as it sweeps what its change stopped naming: the extracts on disk are those
    /// the manifest names, as a whole sweep leaves them. Red where the per-change sweep leaves the extract the bind replaced.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_SweepsTheExtractItsBindReplaced_LeavingWhatTheManifestNames()
    {
        using var graph = await Graph.CreateAsync();
        graph.Resolving(new ToyResolver([]));
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\ncall A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Write("a.toy", "class A\nclass A2\n");

        _ = await graph.SyncPathsAsync("a.toy");

        Assert.Equal(graph.Manifest().Files.Values.Select(entry => entry.Extract).OfType<string>().Select(name => Path.GetFileName(graph.Run.GraphExtractFile(name))).Order(StringComparer.Ordinal), graph.Extracts());
    }

    /// <summary>
    /// A sync by paths whose change holds a configuration whose settings moved and a file they govern, changed too, reads the
    /// file with the settings the tree held and again with those it gives now - two extracts of one sync, the first named by
    /// no record ever - and sweeps the first as it sweeps what its change stopped naming: the extracts on disk are those the
    /// manifest names, as a whole sweep leaves them. Red where an entry the sync wrote and wrote over again leaves the
    /// extract it named first.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_SweepsTheExtractItsOwnReadWrote_ThatAReadUnderTheSettingsMovedReplaced()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over(new PythonExtractor(), new PyprojectExtractor(), new ListedExtractor(), new MarkdownExtractor()).Resolving();
        graph.Write("pytest.ini", "[pytest]\npython_files = test_*.py\npython_functions = check\n");
        graph.Write("tests/test_a.py", "def check_a():\n    assert True\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var settings = graph.Manifest().Files["tests/test_a.py"].Settings;
        graph.Write("pytest.ini", "[pytest]\n");
        graph.Write("tests/test_a.py", "def check_a():\n    assert 1\n");

        var synced = await graph.SyncPathsAsync("pytest.ini", "tests/test_a.py");

        // The premise: the file was read twice - under the settings the tree held, then under those it gives now.
        Assert.Equal(3, synced!.Extracted);
        Assert.NotNull(settings);
        Assert.Null(graph.Manifest().Files["tests/test_a.py"].Settings);
        Assert.Equal(graph.Manifest().Files.Values.Select(entry => entry.Extract).OfType<string>().Select(name => Path.GetFileName(graph.Run.GraphExtractFile(name))).Order(StringComparer.Ordinal), graph.Extracts());
    }

    /// <summary>
    /// A read only of the base, in the process whose sync linked it, reads the extract of a file as it is asked of,
    /// and none other: the process holds no extract once its sync ended. Red where the read only reads any extract before it
    /// is asked of one, or another beside it.
    /// </summary>
    [Fact]
    public async Task AReadOnlyOfTheBaseThisProcessLinked_ReadsTheExtractsItIsAskedOfAlone()
    {
        using var graph = await Graph.CreateAsync();
        var reads = new ReadsUnder(graph.Harness.FileSystem, graph.Run.GraphExtractsDirectory);
        graph.WithFiles(reads);
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        reads.Bytes = 0;

        using var read = (await graph.Service.ReadOnlyAsync(graph.Run, null, null, TestContext.Current.CancellationToken))!;

        Assert.Equal(0, reads.Bytes);
        Assert.Equal(["toy:A"], read.Extract("a.toy")!.Nodes.Select(node => node.Id));
        Assert.Equal(Size("a.toy"), reads.Bytes);
        Assert.Equal(["toy:B"], read.Extract("b.toy")!.Nodes.Select(node => node.Id));
        Assert.Equal(Size("a.toy") + Size("b.toy"), reads.Bytes);

        long Size(string path) => new FileInfo(graph.Run.GraphExtractFile(graph.Manifest().Files[path].Extract!)).Length;
    }

    /// <summary>
    /// The sweep of a sync by paths of one agent's view asks what the other views name of the index of the views - each
    /// view's record held to it by its head alone - so the sync reads as many bytes of the views' records whatever another
    /// view holds, and still removes the extract its change stopped naming: never every view's record read whole for it.
    /// Red on its count where the sweep reads each view's record.
    /// </summary>
    [Fact]
    public async Task ASweepByAChangeOfAView_ReadsAsMuchOfTheViewsRecordsWhateverAnotherViewHolds()
    {
        var measured = new List<long>();
        var held = new List<long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var graph = await Graph.CreateAsync();
            var reads = new ReadsUnder(graph.Harness.FileSystem, graph.Run.GraphViewsDirectory);
            graph.WithFiles(reads);
            graph.Write("a.toy", "class A\n");
            await graph.CommitAsync();
            var (u, w) = (await graph.WorktreeAsync("u"), await graph.WorktreeAsync("w"));

            for (var at = 0; at < size; at++)
            {
                Graph.WriteIn(u, $"u{at}.toy", $"class U{at}\n");
            }

            await graph.SyncViewAsync("u", u);

            // What the other view holds grows with the size: u's view lists each file its worktree holds untracked, and its
            // record on disk holds each.
            Assert.Equal(size, graph.View("u").Files.Keys.Count(path => path.StartsWith('u')));
            held.Add(new FileInfo(graph.Run.GraphViewFile("u")).Length);
            await graph.SyncViewAsync("w", w);
            Graph.WriteIn(w, "a.toy", "class A\nclass One\n");
            _ = await graph.Service.SyncPathsAsync(graph.Request("w", w), ["a.toy"], TestContext.Current.CancellationToken);
            var one = graph.View("w").Files["a.toy"].Extract!;
            Graph.WriteIn(w, "a.toy", "class A\nclass Two\n");
            reads.Bytes = 0;

            _ = await graph.Service.SyncPathsAsync(graph.Request("w", w), ["a.toy"], TestContext.Current.CancellationToken);

            measured.Add(reads.Bytes);
            Assert.NotEqual(one, graph.View("w").Files["a.toy"].Extract);
            Assert.False(File.Exists(graph.Run.GraphExtractFile(one)));
        }

        Assert.True(held[0] < held[1] && held[1] < held[2]);
        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>The real file system, counting the bytes read of each file under one directory, opened by its path.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="directory">The directory.</param>
    private sealed class ReadsUnder(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        private readonly string _under = directory + Path.DirectorySeparatorChar;
        private long _bytes;

        /// <summary>The bytes read so far.</summary>
        public long Bytes
        {
            get => Interlocked.Read(ref _bytes);
            set => Interlocked.Exchange(ref _bytes, value);
        }

        public override Stream OpenRead(string path)
            => path.StartsWith(_under, StringComparison.Ordinal) ? new Counted(base.OpenRead(path), this) : base.OpenRead(path);

        /// <summary>A stream read as the one it holds is, each byte read counted.</summary>
        private sealed class Counted(Stream inner, ReadsUnder reads) : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => inner.CanSeek;

            public override bool CanWrite => false;

            public override long Length => inner.Length;

            public override long Position
            {
                get => inner.Position;
                set => inner.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = inner.Read(buffer, offset, count);
                Interlocked.Add(ref reads._bytes, read);
                return read;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// The sweep of a sync by paths of one agent's view keeps the extract its change stopped naming that another agent's view
    /// names - though that view's record was written again by an earlier release's process beside this build's index of the
    /// views, which still names what it named before: its record's head names no writing the index took on, so the sweep
    /// reads it, takes it in and says so - as it says a record a writing of this build's that stopped before the index took
    /// it on left - once: the next sync by paths says neither again. Red where the sweep asks the index alone, or no view,
    /// whether a view names the extract, says the two alike, or says one again.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfAView_KeepsTheExtractAnotherViewNames_ThoughAnEarlierReleaseWroteThatView()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var (u, v, w) = (await graph.WorktreeAsync("u"), await graph.WorktreeAsync("v"), await graph.WorktreeAsync("w"));
        Graph.WriteIn(u, "a.toy", "class A\nclass Au\n");
        Graph.WriteIn(v, "a.toy", "class A\nclass Av\n");
        Graph.WriteIn(w, "a.toy", "class A\nclass Aw\n");
        await graph.SyncViewAsync("u", u);
        await graph.SyncViewAsync("v", v);
        await graph.SyncViewAsync("w", w);
        var shared = graph.View("w").Files["a.toy"];

        // A writing of u's record this build's process stopped before the index took it on.
        JsonStateFile.Write(graph.Harness.FileSystem, graph.Run.GraphViewFile("u"), graph.View("u") with { Writing = JournalLines.MadeName() }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);

        // An earlier release's process syncs v's worktree, now as w's, and writes its record again, keeping no index.
        var record = graph.View("v");
        JsonStateFile.Write(graph.Harness.FileSystem, graph.Run.GraphViewFile("v"), record with { Writing = null, Files = new SortedDictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["a.toy"] = shared } }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        Graph.WriteIn(w, "a.toy", "class A\nclass Aw2\n");

        _ = await graph.Service.SyncPathsAsync(graph.Request("w", w), ["a.toy"], TestContext.Current.CancellationToken);

        Assert.NotEqual(shared.Extract, graph.View("w").Files["a.toy"].Extract);
        Assert.True(File.Exists(graph.Run.GraphExtractFile(shared.Extract!)));

        // Said once: the next sweep finds each record named by the index.
        Graph.WriteIn(w, "a.toy", "class A\nclass Aw3\n");
        _ = await graph.Service.SyncPathsAsync(graph.Request("w", w), ["a.toy"], TestContext.Current.CancellationToken);

        Assert.True(File.Exists(graph.Run.GraphExtractFile(shared.Extract!)));
        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "u", earlier: false));
        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "v", earlier: true));
        graph.Output.DidNotReceive().Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "w", earlier: false));
        graph.Output.DidNotReceive().Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "w", earlier: true));
    }

    /// <summary>
    /// A whole sync makes the index of the views whole of their records: a view an earlier release's process wrote beside the
    /// index while it stood, which the index does not name, is named by it once the base is synced whole, as another process
    /// reads it - its record written again under a writing of its own and said, once: the next whole sync says nothing of it.
    /// Red where a whole sync keeps the index as it stood, takes the record in unsaid, or says it again.
    /// </summary>
    [Fact]
    public async Task AWholeSync_NamesInTheIndexOfTheViews_AViewAnEarlierReleaseWroteBesideIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        Graph.WriteIn(w, "a.toy", "class A\nclass Aw\n");
        await graph.SyncViewAsync("w", w);
        var named = graph.View("w").Files["a.toy"].Extract!;
        JsonStateFile.Write(graph.Harness.FileSystem, graph.Run.GraphViewFile("old"), graph.View("w") with { Agent = "old", Writing = null }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        await graph.DropAsync("w");
        bool Named() => new OrchestrationStore(graph.Harness.FileSystem, Substitute.For<IHarnessOutput>()).GraphViewsNamingHeld(graph.Run)!.Names("a.toy", named);
        var before = Named();

        await graph.SyncAsync();

        Assert.Equal((false, true), (before, Named()));
        Assert.NotNull(graph.View("old").Writing);
        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));

        graph.Write("a.toy", "class A\nclass A2\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));
    }

    /// <summary>
    /// An extract that does not read is made again from its file while linking, never linked as it is - by the process that
    /// wrote it, which holds none once its sync ended, and by one that begins after alike. Its file, made again,
    /// gives one, so nothing of it is left to say: neither the store, which cannot say what becomes of it, nor the graph
    /// tells it. One of a file the change moves nothing of is not read, and is left for the first that asks it.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_IsMadeAgainWhileLinking()
    {
        using var graph = await Graph.CreateAsync();

        // A's call is found again as what it names comes and goes.
        graph.Write("src/a.toy", "class A\ncall C\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["src/a.toy"].Extract!;
        File.WriteAllText(graph.Run.GraphExtractFile(name), "not json");

        graph.Write("src/b.toy", "class B\nclass C\n");
        var held = await graph.SyncAsync();

        Assert.Equal((2, 1, 3), (held.Extracted, held.Reused, held.Files));
        Assert.NotNull(graph.Store.ReadGraphExtract(graph.Run.GraphExtractFile(name), out var remade, out _));
        Assert.Null(remade);

        File.WriteAllText(graph.Run.GraphExtractFile(name), "not json");
        graph.Write("src/b.toy", "class B\nclass D\n");
        var synced = await graph.Restarted().SyncAsync();

        // The file made again is counted read, and no longer kept: every file is counted once.
        Assert.Equal((2, 1, 3), (synced.Extracted, synced.Reused, synced.Files));
        Assert.Contains("\"extracted\":2,\"reused\":1", graph.SyncLines()[^1], StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
        Assert.NotNull(graph.Store.ReadGraphExtract(graph.Run.GraphExtractFile(name), out var unread, out _));
        Assert.Null(unread);

        // Neither the store the graph's records are read through - the tool's own, whose warnings this harness writes - nor
        // the graph says it.
        Assert.DoesNotContain(Path.GetFileName(graph.Run.GraphExtractFile(name)), graph.Harness.StandardError.ToString(), StringComparison.Ordinal);
        graph.Output.DidNotReceiveWithAnyArgs().Warn(default!, default!);
    }

    /// <summary>
    /// An extract that does not read, made again from its file by the sync that links it, is said where its file gives none
    /// either - once, with both whys, by the graph - and the file is held as that read left it: not read, which the next sync
    /// reads again.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_WhoseFileGivesNoneEither_IsSaidOnce()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.Write("a.toy", "class A\ncall C\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var why = Graph.Unread(extract);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "a.toy")
            {
                throw new IOException("the disk is unwell");
            }
        };
        graph.Write("b.toy", "class B\nclass C\n");

        await graph.WithFiles(files).SyncAsync();

        Assert.Equal((CodeFileStates.Unreadable, "it could not be read: the disk is unwell"), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Files["a.toy"].Why));
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id == "toy:A");
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {why}. It was made again from 'a.toy', which gives none either: it could not be read: the disk is unwell.");
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A read of the graph that is no sync - the query verb's - finding an extract that does not read takes it out of the
    /// graph and says so, once, with why: what the file holds is untold there, and the next sync, finding the extract not
    /// there, makes it again from the file, after which a read finds its declarations and says nothing. Red where the read
    /// leaves it there, which no sync makes again: a kept file's extract is never read by a sync that changed nothing.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_FoundByAReadOnly_IsTakenOut_AndTheNextSyncMakesItAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var why = Graph.Unread(extract);

        var read = (await graph.Restarted().ReadOnlyAsync())!;

        Assert.Null(read.Extract("a.toy"));
        Assert.Null(read.Extract("a.toy"));
        Assert.False(File.Exists(extract));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {why}. It was taken out of the graph; what 'a.toy' holds is untold here; the graph's next sync makes it again.");

        var synced = await graph.Restarted().SyncAsync();
        var again = (await graph.Restarted().ReadOnlyAsync())!;

        Assert.Equal((1, 2), (synced.Extracted, synced.Reused));
        Assert.Equal(["toy:A"], again.Extract("a.toy")!.Nodes.Select(node => node.Id));
        Assert.True(File.Exists(extract));
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A read of the graph that is no sync - the query verb's - finding an extract that does not read whose take-out cannot
    /// be done - its move aside refused, or how its file stands no longer to be looked at - answers what the file holds
    /// untold all the same and says why it could not be taken out: a clean-up's failure never fails the read, nor is the
    /// warning that the file was taken out given where it was not. The file stays there, marked for the graph's next sync
    /// to make again, and the next read that meets it tries again. Red where the take-out's failure is raised over the
    /// read, or nothing is marked.
    /// </summary>
    [Theory]
    [InlineData(nameof(IFileSystem.ReplaceFileAsync), "the file is held", "the file is held")]
    [InlineData(nameof(IFileSystem.StandingOf), "the disk is unwell", "how it stands could not be looked at: the disk is unwell")]
    public async Task AnExtractThatDoesNotRead_WhoseTakeOutCannotBeDone_IsUntoldToAReadOnly_AndSaidWithWhy(string refused, string error, string why)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var unread = Graph.Unread(extract);
        var (files, refusal) = TakeOutRefused(graph, extract, refused, error);

        var read = (await graph.WithFiles(files).ReadOnlyAsync())!;

        Assert.Null(read.Extract("a.toy"));
        Assert.Equal(["toy:B"], read.Extract("b.toy")!.Nodes.Select(node => node.Id));
        Assert.True(refusal.Refused);
        Assert.True(File.Exists(extract));
        Assert.Equal([(graph.Manifest().Files["a.toy"].Extract!, "a.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {unread}. It could not be taken out of the graph: {why}; what 'a.toy' holds is untold here; the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out.");
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// An extract a read found not to read and could not take out is made again by the graph's next sync - though the
    /// process that syncs holds the file's link already and would read the extract no more, and the file is there: the
    /// one owner of whether an extract is present takes a marked one for none (<see cref="OrchestrationStore.GraphExtractsUnread"/>),
    /// so its file is read again and its mark taken out. Red where a file there is taken for present whatever its mark.
    /// </summary>
    [Fact]
    public async Task AnExtractLeftThere_ByATakeOutThatCouldNotBeDone_IsMadeAgainByTheNextSync_ThoughItsProcessHoldsItsLink()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);
        _ = Graph.Unread(extract);
        var (files, refusal) = TakeOutRefused(graph, extract, nameof(IFileSystem.ReplaceFileAsync), "the file is held");

        Assert.Null((await graph.WithFiles(files).ReadOnlyAsync())!.Extract("a.toy"));
        Assert.True(refusal.Refused);
        Assert.Equal([name], graph.Store.GraphExtractsUnread(graph.Run).Keys);

        graph.Write("b.toy", "class B\nclass C\n");
        var synced = await graph.SyncAsync();

        Assert.Equal((2, 1), (synced.Extracted, synced.Reused));
        Assert.Empty(graph.Store.GraphExtractsUnread(graph.Run));
        Assert.NotNull(graph.Store.ReadGraphExtract(extract, out var still, out _));
        Assert.Null(still);
    }

    /// <summary>
    /// A read of the graph that is no sync finding an extract that does not read whose file was not there as its standing
    /// was looked at - one that came there between the look and the read - never says it taken out: nothing confirms which
    /// file was read, so it is left there, marked for the graph's next sync to make again, and said with why. Red where such
    /// a file is taken for one taken out.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_WhoseFileWasNotThereAtTheLook_IsLeftMarked_NeverSaidTakenOut()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);
        var unread = Graph.Unread(extract);
        var away = extract + ".away";
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (arguments?[0] as string != extract)
            {
                return;
            }

            // Not there as its standing is looked at, and there again as the read looks at what is at its path.
            if (method == nameof(IFileSystem.StandingOf) && File.Exists(extract) && !File.Exists(away))
            {
                File.Move(extract, away);
            }
            else if (method == nameof(IFileSystem.KindOf) && File.Exists(away))
            {
                File.Move(away, extract);
            }
        };

        var read = (await graph.WithFiles(files).ReadOnlyAsync())!;

        Assert.Null(read.Extract("a.toy"));
        Assert.True(File.Exists(extract));
        Assert.False(File.Exists(away));
        Assert.Equal([(name, "a.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {unread}. It could not be taken out of the graph: how it stood as it was read is not known, for no file was there as it was looked at, so nothing confirms the file there is the one read; what 'a.toy' holds is untold here; the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out.");
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// The mark of an extract no record names - left by a read that could not take it out, the extract since named by none
    /// - is taken out with it by the graph's sweep, never left to mark one the graph does not hold. Red where the sweep
    /// leaves it.
    /// </summary>
    [Fact]
    public async Task TheMarkOfAnExtractNoRecordNames_IsTakenOutWithIt_ByTheSweep()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        const string Stray = "ab/stray.json";
        var stray = graph.Run.GraphExtractFile(Stray);
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "no record");
        Assert.NotNull(graph.Store.DeleteGraphExtract(graph.Run, Stray, "src/stray.toy", read: null, TestContext.Current.CancellationToken));
        Assert.Equal([(Stray, "src/stray.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));

        await graph.Restarted().SyncAsync();

        Assert.False(File.Exists(stray));
        Assert.Empty(graph.Store.GraphExtractsUnread(graph.Run));
    }

    /// <summary>
    /// A sync lists the marks of the extracts reads left once, however many files it weighs and however many of them are
    /// marked - and its sweep once more - each marked one made again and its mark taken out. Counted: two listings for a
    /// sync of six marked files. Red where the marks are listed again for each file weighed.
    /// </summary>
    [Fact]
    public async Task TheMarksReadsLeft_AreListedOnceASync_HoweverManyFilesItWeighs()
    {
        using var graph = await Graph.CreateAsync();
        string[] paths = ["a.toy", "b.toy", "c.toy", "d.toy", "e.toy", "f.toy"];

        foreach (var path in paths)
        {
            graph.Write(path, $"class {char.ToUpperInvariant(path[0])}\n");
        }

        await graph.CommitAsync();
        await graph.SyncAsync();

        foreach (var path in paths)
        {
            Assert.NotNull(graph.Store.DeleteGraphExtract(graph.Run, graph.Manifest().Files[path].Extract!, path, read: null, TestContext.Current.CancellationToken));
        }

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var listed = 0;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.EnumerateFiles) && arguments?[0] as string == graph.Run.GraphExtractsUnreadDirectory)
            {
                Interlocked.Increment(ref listed);
            }
        };

        var synced = await graph.WithFiles(files).SyncAsync();

        // The README.md the repository was made with is marked by nothing: its extract is reused.
        Assert.Equal((6, 1, 2), (synced.Extracted, synced.Reused, Volatile.Read(ref listed)));
        Assert.Empty(graph.Store.GraphExtractsUnread(graph.Run));
    }

    /// <summary>
    /// An extract a read found not to read and could not take out is made again by the graph's next sync by paths, though no
    /// path it is given names its file: each path whose extract the tree names is marked is taken too, a step each mark, as a
    /// whole sync takes it - its file read again and its mark taken out. Red where a sync by paths asks its given paths alone,
    /// leaving the mark to the next whole sync.
    /// </summary>
    [Fact]
    public async Task AnExtractLeftThere_IsMadeAgainByTheNextSyncByPaths_ThoughNoPathGivenNamesIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);

        // The premise: the extract is left there, marked, holding the path of its file.
        Assert.Equal(new GraphExtractLeft("how it stood as it was read is not known, for no file was there as it was looked at, so nothing confirms the file there is the one read", Marked: true), graph.Store.DeleteGraphExtract(graph.Run, name, "a.toy", read: null, TestContext.Current.CancellationToken));
        Assert.Equal([(name, "a.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));

        graph.Write("b.toy", "class B\nclass C\n");
        var synced = await graph.SyncPathsAsync("b.toy");

        Assert.Equal(2, synced!.Extracted);
        Assert.Equal(name, graph.Manifest().Files["a.toy"].Extract);
        Assert.Empty(graph.Store.GraphExtractsUnread(graph.Run));
        Assert.NotNull(graph.Store.ReadGraphExtract(extract, out var still, out _));
        Assert.Null(still);
    }

    /// <summary>
    /// The sweep of a sync by paths takes out the mark of an extract its change stopped naming with the extract - as the whole
    /// sweep takes out the mark of each extract no record names - and still looks at nothing else: an extract no record names
    /// that the change did not drop stays for the next whole sweep. Red where the sweep by change leaves the mark of an
    /// extract it removed.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_SweepsTheMarkOfAnExtractItsChangeStoppedNaming_WithTheExtract()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "ab", "stray.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "{}");
        Assert.NotNull(graph.Store.DeleteGraphExtract(graph.Run, name, "a.toy", read: null, TestContext.Current.CancellationToken));
        graph.Write("a.toy", "class A\nclass A2\n");

        _ = await graph.SyncPathsAsync("a.toy");

        // The premise: the sweep was by change - the stray, which no change dropped, stays.
        Assert.True(File.Exists(stray));
        Assert.NotEqual(name, graph.Manifest().Files["a.toy"].Extract);
        Assert.False(File.Exists(extract));
        Assert.Empty(graph.Store.GraphExtractsUnread(graph.Run));
    }

    /// <summary>What refuses an extract's take-out in a row, and whether it did.</summary>
    internal sealed class TakeOutRefusal
    {
        /// <summary>Whether the take-out was refused.</summary>
        public bool Refused { get; set; }
    }

    /// <summary>
    /// The tree's file system, refusing <paramref name="refused"/> of <paramref name="extract"/> with
    /// <paramref name="error"/> once the extract was opened to be read - the take-out of one found that does not read, which
    /// looks at how the file stands and removes it after the read looked at it and opened it.
    /// </summary>
    private static (IFileSystem Files, TakeOutRefusal Refusal) TakeOutRefused(Graph graph, string extract, string refused, string error)
    {
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var refusal = new TakeOutRefusal();
        var opened = false;
        watch.Before = (method, arguments) =>
        {
            if (arguments?[0] as string != extract)
            {
                return;
            }

            if (method == nameof(IFileSystem.OpenRead))
            {
                opened = true;
            }
            else if (method == refused && opened)
            {
                refusal.Refused = true;
                throw new IOException(error);
            }
        };

        return (files, refusal);
    }

    /// <summary>
    /// The build units a comparison names a file's sides under, read of the records outside a sync, finding a file's extract
    /// that does not read, take it out of the graph and say so, once, as every read of the graph outside a sync's link does -
    /// the file told its units as one the last bind never saw - never pass it over in silence, left there for each read to
    /// meet again. Red where the units read the records by a lookup of their own.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_FoundByTheUnitsOfAComparison_IsTakenOutAndSaid()
    {
        using var kept = new TempDirectory();
        var read = new List<(string Path, bool Held)>();
        using var graph = (await Graph.CreateAsync()).Resolving(new UnitsReading(read));
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var why = Graph.Unread(extract);
        read.Clear();

        CodeFileSide Held(string text)
        {
            var file = Path.Combine(kept.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, text);
            return new CodeFileSide.Bytes(file, FileContentHash.Of(File.ReadAllBytes(file)));
        }

        await graph.Restarted().Service.CompareAsync(
            graph.Request(),
            [new CodeFileSides("b.toy", Held("class B\n"), Held("class B2\n"))],
            reach: false,
            TestContext.Current.CancellationToken);

        Assert.Equal([("a.toy", false), ("b.toy", true)], read.Where(one => one.Path.EndsWith(".toy", StringComparison.Ordinal)));
        Assert.False(File.Exists(extract));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {why}. It was taken out of the graph; what 'a.toy' holds is untold here; the graph's next sync makes it again.");
    }

    /// <summary>
    /// A tree's files of a language a resolver reads (<see cref="ICodeGraphResolver.Reads"/>) are read by the implementation its
    /// reading of the tree gives, asked once a sync, never by the tool's own; each extract holds the reading's key, so a tree
    /// whose reading changes is read again though none of its files did, and one whose reading cannot be had is read by
    /// nothing, with why. Red where the tool's own implementation reads them, or where the key is not in the extract.
    /// </summary>
    [Fact]
    public async Task ATreesFiles_AreReadByTheReadingItsResolverGives_AndReadAgainWhereThatReadingChanges()
    {
        var own = new CountingReader(new MarkdownExtractor());
        var reading = new ReadingResolver(own) { Key = "one" };
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("notes.md", "# Notes\n");
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();

        await graph.SyncAsync();
        var first = graph.Manifest().Files["notes.md"];

        Assert.Equal((1, 1), (own.ReadsOf("notes.md"), reading.Asked));
        Assert.Equal(CodeGraphReadings.Digest(null, [], "one"), first.Settings);
        Assert.Equal(CodeGraphIds.ExtractName(first.Blob!, "notes.md", "markdown", 4, first.Settings), first.Extract);

        await graph.SyncAsync();

        // The same reading: nothing is read again.
        Assert.Equal((1, 2), (own.ReadsOf("notes.md"), reading.Asked));

        reading.Key = "two";
        await graph.SyncAsync();

        Assert.Equal(2, own.ReadsOf("notes.md"));
        Assert.Equal(CodeGraphReadings.Digest(null, [], "two"), graph.Manifest().Files["notes.md"].Settings);

        reading.Untold = "no compiler";
        await graph.SyncAsync();
        var unread = graph.Manifest().Files["notes.md"];

        Assert.Equal((2, CodeFileStates.Unreadable, "the reading of its tree cannot be had: no compiler"), (own.ReadsOf("notes.md"), unread.State, unread.Why));
        Assert.Equal(1, graph.Toy.Reads);
    }

    /// <summary>
    /// A sync of a tree that is as it was links nothing, whichever sync it is: one that kept the base as it stood keeps the
    /// readings it was linked by, so the next judges them as it did, and a process begun again judges the base it takes on by
    /// the readings its manifest records - and once the tree's reading is another, the base kept so is linked again, by
    /// whichever process. Red where a kept base holds no reading, or where the manifest records none.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachSyncOfATreeThatIsAsItWas_LinksNothing(bool restarted)
    {
        var reading = new ReadingResolver(new CountingReader(new MarkdownExtractor()));
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("notes.md", "# Notes\n");
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var syncing = restarted ? graph.Restarted() : graph;

        Assert.Equal(1, reading.Bound);

        await syncing.SyncAsync();
        await syncing.SyncAsync();
        await syncing.SyncAsync();

        Assert.Equal(1, reading.Bound);

        reading.Key = "two";
        syncing = restarted ? syncing.Restarted() : syncing;
        await syncing.SyncAsync();

        Assert.Equal(2, reading.Bound);
        Assert.Equal(CodeGraphReadings.Digest(null, [], "two"), syncing.Manifest().Files["notes.md"].Settings);

        syncing = restarted ? syncing.Restarted() : syncing;
        await syncing.SyncAsync();

        Assert.Equal(2, reading.Bound);
    }

    /// <summary>
    /// Where a held tree's reading can no longer be had, every file of its languages is unreadable with why - one its resolver
    /// bound among them, which holds its binding's key and never the reading's, never left holding what it was bound to -, the
    /// one outcome a file of those languages has however it was read before.
    /// </summary>
    [Fact]
    public async Task AHeldTreeWhoseReadingCannotBeHad_HasEveryFileOfItsLanguagesUnreadable_ItsBoundOnesAmongThem()
    {
        var reading = new ReadingResolver(new CountingReader(new ToyExtractor())) { Reads = ["toy"] };
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        Assert.StartsWith(ToyResolver.Tag, graph.Manifest().Files["a.toy"].Settings, StringComparison.Ordinal);

        reading.Untold = "no compiler";
        await graph.SyncAsync();
        var unread = graph.Manifest().Files["a.toy"];

        Assert.Equal((CodeFileStates.Unreadable, "the reading of its tree cannot be had: no compiler", null), (unread.State, unread.Why, unread.Extract));
    }

    /// <summary>
    /// Generated code the graph keeps out, of a language a resolver binds, is read by the tree's reading as any file of it is,
    /// never bound: read again where the reading changes, and unreadable with why where it cannot be had.
    /// </summary>
    [Fact]
    public async Task GeneratedCodeKeptOut_IsReadAgainWhereTheReadingChanges_AndUnreadableWhereItCannotBeHad()
    {
        var own = new CountingReader(new ToyExtractor());
        var reading = new ReadingResolver(own) { Reads = ["toy"] };
        using var graph = (await Graph.CreateAsync()).Resolving(reading).Shaped(CodebaseGraphShape.Default with { ExcludeGenerated = true });
        graph.Write("gen.toy", "// generated\nclass Gen\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.Manifest().Files["gen.toy"];

        Assert.Equal((CodeFileStates.Generated, CodeGraphReadings.Digest(null, [], "one"), 1), (first.State, first.Settings, own.Reads));

        reading.Key = "two";
        await graph.SyncAsync();
        var again = graph.Manifest().Files["gen.toy"];

        Assert.Equal((CodeFileStates.Generated, CodeGraphReadings.Digest(null, [], "two"), 2), (again.State, again.Settings, own.Reads));

        reading.Untold = "no compiler";
        await graph.SyncAsync();
        var unread = graph.Manifest().Files["gen.toy"];

        Assert.Equal((CodeFileStates.Unreadable, "the reading of its tree cannot be had: no compiler", 2), (unread.State, unread.Why, own.Reads));
    }

    /// <summary>
    /// The sides of a change a comparison reads are read by the tree's reading, as a sync reads its files: each by the reading's
    /// own implementation, never the tool's; and where the reading cannot be had, a side is read by nothing, so the file is
    /// not compared, with why.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAComparison_AreReadByTheTreesReading()
    {
        using var kept = new TempDirectory();
        var own = new CountingReader(new MarkdownExtractor());
        var reading = new ReadingResolver(own);
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("notes.md", "# Notes\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        CodeFileSide Held(string text)
        {
            var file = Path.Combine(kept.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, text);
            return new CodeFileSide.Bytes(file, FileContentHash.Of(File.ReadAllBytes(file)));
        }

        var sides = new CodeFileSides("notes.md", Held("# Notes\n"), Held("# Notes\n\n## More\n"));
        var synced = own.Reads;
        var compared = await graph.Restarted().Service.CompareAsync(graph.Request(), [sides], reach: false, TestContext.Current.CancellationToken);

        Assert.Equal((null, 2), (Assert.Single(compared.Files).Uncompared, own.Reads - synced));

        reading.Untold = "no compiler";
        var untold = await graph.Restarted().Service.CompareAsync(graph.Request(), [sides], reach: false, TestContext.Current.CancellationToken);

        Assert.Equal((CodeFileSides.BeforeUnread("the reading of its tree cannot be had: no compiler"), 2), (Assert.Single(untold.Files).Uncompared, own.Reads - synced));
    }

    /// <summary>
    /// The base's side of a file a view changed is read by the tree's reading, as a sync reads it: where the reading cannot be
    /// had, the file is not compared, with why, at the base.
    /// </summary>
    [Fact]
    public async Task TheBasesSideOfAChange_IsReadByTheTreesReading()
    {
        var reading = new ReadingResolver(new CountingReader(new MarkdownExtractor()));
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("notes.md", "# Notes\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var based = await graph.HeadAsync();
        graph.Write("notes.md", "# Notes\n\n## More\n");
        var read = (await graph.CheckAsync(null, null, "notes.md")).Read;
        reading.Untold = "no compiler";

        var changes = await graph.Service.ChangesAsync(graph.Request(), read, based, TestContext.Current.CancellationToken);

        Assert.Equal([new CodeUncomparedFile("notes.md", "the reading of its tree cannot be had: no compiler at the base")], changes.Uncompared);
    }

    /// <summary>
    /// A resolver's reading is asked with the stop of the sync that asks it: a stop that ends the asking ends the sync, never
    /// taken for a reading untold; and an asking that fails otherwise is a reading untold with what it said, each file it
    /// governs read by nothing with that why.
    /// </summary>
    [Fact]
    public async Task AReadingsAsking_TakesTheSyncsStop_AndIsUntoldWithWhatItSaidWhereItFails()
    {
        using var stop = new CancellationTokenSource();
        var stopped = new ReadingResolver(new MarkdownExtractor())
        {
            Asking = given =>
            {
                stop.Cancel();
                given.ThrowIfCancellationRequested();
            },
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() => new CodeGraphReadings([stopped], Path.GetTempPath()).ReadyAsync([(new MarkdownExtractor(), "notes.md")], stop.Token));
        Assert.Equal(stop.Token, stopped.Given);

        var failing = new ReadingResolver(new MarkdownExtractor()) { Throws = new InvalidOperationException("the compiler broke.") };
        var readings = new CodeGraphReadings([failing], Path.GetTempPath());
        await readings.ReadyAsync([(new MarkdownExtractor(), "notes.md")], TestContext.Current.CancellationToken);
        var (_, key, untold, _) = readings.Of(new MarkdownExtractor(), "notes.md");

        Assert.Equal(("untold: its reading could not be told: the compiler broke", "its reading could not be told: the compiler broke"), (key, untold));
    }

    /// <summary>
    /// The languages a reading reads are its resolver's, the one list of them: a reading whose implementations are of other
    /// languages than its resolver reads is a defect of the resolver, refused, never read through the tool's own instead.
    /// </summary>
    [Fact]
    public async Task AReadingOfOtherLanguagesThanItsResolverReads_IsRefusedAsADefect()
    {
        var readings = new CodeGraphReadings([new ReadingResolver(new ToyExtractor())], Path.GetTempPath());

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => readings.ReadyAsync([(new MarkdownExtractor(), "notes.md")], TestContext.Current.CancellationToken));

        Assert.Equal("the reading of 'toy' is of 'toy', where its resolver reads 'markdown': a defect of the resolver", refused.Message);
    }

    /// <summary>
    /// A tree that holds no file whose reading is C#'s asks no <c>dotnet</c>: a Maven tree's <c>pom.xml</c> is an XML data
    /// file, whose kind writes no name C# reads, judged of the file and never of its implementation, which reads a
    /// <c>.props</c>'s names by C#'s; and no C# resolver is judged, told or asked of a tree that holds no C# file.
    /// </summary>
    [Fact]
    public async Task AMavenTree_AsksNoProcess()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("pom.xml", "<project>\n  <artifactId>app</artifactId>\n</project>\n");
        await graph.CommitAsync();

        await graph.SyncAsync();

        Assert.Empty(graph.Msbuild.Started);
        Assert.Equal("xml", graph.Manifest().Files["pom.xml"].Language);
    }

    /// <summary>
    /// Where a tree's SDK is not told, each file whose implementation reads a name by C#'s reading - a project and a <c>.props</c>, each with a <c>Using</c> item - has that name read as an SDK's reads it, by the compiler
    /// the tool ships with, whose key it is held by, so once an SDK is told it is read again; what binds the project is lacking, with why. A solution and an XML data file of the same tree, whose implementations read none
    /// by it, hold no key. Red where a reading no SDK bound is held as one's.
    /// </summary>
    [Fact]
    public async Task ATreesUsingItems_AreReadByTheToolsOwnCompiler_WhereNoSdkIsTold_AndAgainOnceOneIs()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Msbuild.Installed = false;
        const string Using = "<Project>\n  <ItemGroup>\n    <Using Include=\"A.B\" />\n  </ItemGroup>\n</Project>\n";
        graph.Write("App.csproj", Using.Replace("<Project>", "<Project Sdk=\"Microsoft.NET.Sdk\">", StringComparison.Ordinal));
        graph.Write("A.cs", "class A { }\n");
        graph.Write("Directory.Build.props", Using);
        graph.Write("App.slnx", "<Solution>\n</Solution>\n");
        graph.Write("pom.xml", "<project>\n  <artifactId>app</artifactId>\n</project>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var (_, why) = await new CSharpCompilers(graph.Msbuild, graph.Harness.FileSystem, TestHost.System).SdkAsync(graph.Tree, TestContext.Current.CancellationToken);
        var files = graph.Manifest().Files;
        var key = CodeGraphReadings.Digest(null, [], $"C# by SDK '{CSharpCompilers.NoSdk}''s compiler {CSharpBoundWith.Running(CSharpCompilers.NoSdk).Compiler}");
        var read = (await graph.ReadOnlyAsync())!;
        var props = read.Extract("Directory.Build.props")!;

        Assert.NotNull(why);
        Assert.Equal([key, key, null, null], new[] { "App.csproj", "Directory.Build.props", "App.slnx", "pom.xml" }.Select(path => CodeGraphReadings.Read(files[path].Settings)));
        Assert.All(new[] { "App.csproj", "Directory.Build.props" }, path => Assert.DoesNotContain(read.Extract(path)!.Dynamic, mark => mark.Kind == MsbuildItems.UnseenUsing));

        // As the graph keeps it: the tree's own place is said from its root, never by where this one stands.
        Assert.Contains(why.Replace($"'{graph.Tree}'", "'.'", StringComparison.Ordinal), Assert.Single(new CodebaseGraphQueries(read).Affecting.Lacking).Lack.Why, StringComparison.Ordinal);

        graph.Msbuild.Installed = true;
        await graph.SyncAsync();

        Assert.NotEqual(key, graph.Manifest().Files["Directory.Build.props"].Settings);
        Assert.Equal(Told(props), Told((await graph.ReadOnlyAsync())!.Extract("Directory.Build.props")!));

        static string Told(FileExtract extract) => System.Text.Json.JsonSerializer.Serialize(extract);
    }

    /// <summary>
    /// Where a resolver's reading of C# cannot be had, a sync says of each <c>Using</c> item - a project's and a <c>.props</c>'s - that its names are not told, with why, each file held by that reading's key; one whose
    /// implementation reads no name by it holds neither. Once the reading is had, each is read again and says it no more.
    /// </summary>
    [Fact]
    public async Task ATreesUsingItems_AreUntoldWithWhy_WhereAResolversReadingCannotBeHad_UntilItIs()
    {
        var reading = new ReadingResolver(new CSharpExtractor()) { Language = "csharp", Reads = ["csharp"], Untold = "no compiler" };
        using var graph = (await Graph.CreateAsync()).Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(reading);
        const string Using = "<Project>\n  <ItemGroup>\n    <Using Include=\"A.B\" />\n  </ItemGroup>\n</Project>\n";
        graph.Write("App.csproj", Using);
        graph.Write("Directory.Build.props", Using);
        graph.Write("App.slnx", "<Solution>\n</Solution>\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        string[] read = ["App.csproj", "Directory.Build.props"];
        const string Untold = "a Using item whose names the tree's csharp reading reads, which cannot be had: no compiler - a namespace, a type or an alias every C# file of its project imports, not told";

        var untold = await SaidAsync();
        Assert.Equal([Untold, Untold], read.Select(path => Assert.Single(untold[path].Usings)));
        Assert.All(read, path => Assert.Equal(CodeGraphReadings.Digest(null, [], "untold: no compiler"), untold[path].Settings));
        Assert.Equal((null, 0), (untold["App.slnx"].Settings, untold["App.slnx"].Usings.Count));

        reading.Untold = null;
        await graph.SyncAsync();

        var had = await SaidAsync();
        Assert.All(read, path => Assert.Empty(had[path].Usings));
        Assert.All(read, path => Assert.NotEqual(untold[path].Settings, had[path].Settings));

        async Task<Dictionary<string, (string? Settings, IReadOnlyList<string> Usings)>> SaidAsync()
        {
            var held = (await graph.ReadOnlyAsync())!;
            return read.Append("App.slnx").ToDictionary(path => path, path => (graph.Manifest().Files[path].Settings, (IReadOnlyList<string>)[.. held.Extract(path)!.Dynamic.Where(mark => mark.Kind == MsbuildItems.UnseenUsing).Select(mark => mark.Why)]), StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// A solution writes no name C# reads - only a project holds items -, so a tree that holds one and no project or C# file
    /// asks no <c>dotnet</c>, though its implementation reads a project's names by C#'s reading.
    /// </summary>
    [Fact]
    public async Task ASolutionAlone_AsksNoProcess()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("App.slnx", "<Solution>\n</Solution>\n");
        await graph.CommitAsync();

        await graph.SyncAsync();

        Assert.Empty(graph.Msbuild.Started);
        Assert.Equal("msbuild", graph.Manifest().Files["App.slnx"].Language);
    }

    /// <summary>
    /// A Python-only tree on a machine without the SDK warns nothing: no resolver of a language the tree holds no file of is
    /// judged, told of its generators or asked anything, so none says its toolchain could not be found.
    /// </summary>
    [Fact]
    public async Task APythonOnlyTreeOnAMachineWithoutTheSdk_WarnsNothing()
    {
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Msbuild.Installed = false;
        graph.Write("app.py", "def run():\n    return 1\n");
        await graph.CommitAsync();

        await graph.SyncAsync();

        Assert.Empty(graph.Msbuild.Started);
        graph.Output.DidNotReceive().Warn(Arg.Any<string>(), Arg.Any<string>());
    }

    /// <summary>
    /// A workflow that names C# as its graph's one language, run by a process that could not load the part that reads it - so
    /// its registry knows no such language -, is answered as a tool missing, naming the part: never as a workflow's
    /// own fault, nor a graph of the files alone.
    /// </summary>
    [Fact]
    public async Task AGraphOfCSharpAlone_InAProcessThatCouldNotLoadItsPart_IsRefusedAsAToolMissing()
    {
        var unloaded = new DssHarness.Core.CorePartUnloaded(Path.Combine(AppContext.BaseDirectory, DssHarness.Core.CoreParts.CSharp + ".dll"), "the file is not there");
        using var made = await Graph.CreateAsync(new CodebaseGraphShape([], [], ["csharp"], ExcludeGenerated: false, CodebaseGraphShape.DefaultMapTokens));
        var graph = made.Over([.. CodeGraphExtractors.OfThisBuild.All.Where(extractor => extractor.Language != "csharp")]).Without(unloaded);
        graph.Write("A.cs", "class A { }\n");
        await graph.CommitAsync();

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.SyncAsync());

        Assert.Equal((HarnessExit.ToolMissing, CodebaseGraphService.PartUnloaded(unloaded)), (refused.ExitCode, refused.Message));
        Assert.False(Directory.Exists(graph.Run.GraphDirectory));
    }

    /// <summary>
    /// A process that could not load a part of the core reads none of its languages' files by their implementations: a sync of
    /// its graph is refused as a tool missing, naming the part's file and why, and nothing of the graph is written.
    /// </summary>
    [Fact]
    public async Task AGraphOfAProcessThatCouldNotLoadAPart_IsRefused_NamingThePartAndWhy()
    {
        var unloaded = new DssHarness.Core.CorePartUnloaded(Path.Combine(AppContext.BaseDirectory, DssHarness.Core.CoreParts.CSharp + ".dll"), "the file is not there");
        using var graph = (await Graph.CreateAsync()).Without(unloaded);
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.SyncAsync());

        Assert.Equal(
            (HarnessExit.ToolMissing, $"The codebase graph cannot be read or synced: the tool's part '{unloaded.File}' could not be loaded: the file is not there. Nothing of the graph was read or written; install the tool again."),
            (refused.ExitCode, refused.Message));
        Assert.False(Directory.Exists(graph.Run.GraphDirectory));
        Assert.Equal(0, graph.Toy.Reads);
    }

    /// <summary>An implementation that reads as <paramref name="inner"/> does, counting the files it reads.</summary>
    private sealed class CountingReader(ICodeGraphExtractor inner) : ICodeGraphExtractor
    {
        private int _reads;

        /// <summary>How many files it read.</summary>
        public int Reads => _reads;

        /// <summary>How many times it read each file, by its path.</summary>
        private readonly ConcurrentDictionary<string, int> _byPath = new(StringComparer.Ordinal);

        /// <summary>How many times it read the file at <paramref name="path"/>.</summary>
        public int ReadsOf(string path) => _byPath.GetValueOrDefault(path);

        public string Language => inner.Language;

        public int Version => inner.Version;

        public CodeGraphClaims Claims => inner.Claims;

        public bool Outlines => inner.Outlines;

        public CodeGraphExtractorHelp Help => inner.Help;

        public FileExtract Extract(CodeFileInput input)
        {
            Interlocked.Increment(ref _reads);
            _byPath.AddOrUpdate(input.Path, 1, (_, was) => was + 1);
            return inner.Extract(input);
        }
    }

    /// <summary>The toy language's resolver, whose reading of a tree reads its Markdown by <paramref name="reader"/>, named by <see cref="Key"/>, or untold for <see cref="Untold"/>.</summary>
    private sealed class ReadingResolver(ICodeGraphExtractor reader) : ICodeGraphResolver
    {
        private readonly ToyResolver _toy = new([]);
        private int _asked;
        private int _bound;

        /// <summary>The key of its reading.</summary>
        public string Key { get; set; } = "one";

        /// <summary>Why its reading cannot be had; null where it can.</summary>
        public string? Untold { get; set; }

        /// <summary>How many times its reading was asked.</summary>
        public int Asked => _asked;

        /// <summary>How many links bound a tree by it.</summary>
        public int Bound => _bound;

        public string Language { get; init; } = "toy";

        public IResolverPreparationEntry? Preparation => null;

        public IReadOnlyList<string> Reads { get; init; } = ["markdown"];

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => _toy.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _bound);
            return _toy.BindAsync(request, cancellationToken);
        }

        /// <summary>What its asking throws, where it throws.</summary>
        public Exception? Throws { get; set; }

        /// <summary>The stop its last asking was given.</summary>
        public CancellationToken Given { get; private set; }

        /// <summary>What its asking does first, given its stop: a stop that comes while it is asked, where one is given.</summary>
        public Action<CancellationToken>? Asking { get; set; }

        public Task<CodeGraphReading?> ReadingAsync(string root, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _asked);
            Given = cancellationToken;
            Asking?.Invoke(cancellationToken);
            return Throws is { } thrown ? Task.FromException<CodeGraphReading?>(thrown)
                : Task.FromResult<CodeGraphReading?>(Untold is { } why ? CodeGraphReading.UntoldFor(why, Language) : CodeGraphReading.By(Key, [reader], new CSharpUsingNames()));
        }
    }

    /// <summary>The toy language's resolver, saying of each file of the tree whether the graph held an extract its build units were read with.</summary>
    private sealed class UnitsReading(List<(string Path, bool Held)> read) : ICodeGraphResolver
    {
        private readonly ToyResolver _toy = new([]);

        public string Language => _toy.Language;

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => _toy.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => _toy.BindAsync(request, cancellationToken);

        public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default)
        {
            read.AddRange(tree.Entries.Keys.Order(StringComparer.Ordinal).Select(path => (path, held(path) is not null)));
            return Task.FromResult<Func<string, CodeGraphUnits>>(_ => CodeGraphUnits.Alone);
        }
    }

    /// <summary>
    /// A sync by paths whose files read as they were - its manifest's digest the same - asks each resolver whether its reading
    /// moved of the tree told its change since the entries the link it follows was made of (<see cref="CodeGraphTree.Changed"/>,
    /// <see cref="CodeGraphTree.Since"/>), as its bind is told it: the paths the sync wrote, so its judgement is kept and
    /// compared by them alone (<see cref="ResolverPreparation.JudgedAsync"/>), never by every file.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsWhoseFilesReadAsTheyWere_AsksWhetherTheReadingMoved_ByItsChange()
    {
        var judged = new List<CodeGraphTree>();
        using var graph = (await Graph.CreateAsync()).Resolving(new JudgedTelling(judged));
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        judged.Clear();

        await graph.SyncPathsAsync("a.toy");

        Assert.NotEmpty(judged);
        Assert.Equal(["a.toy"], judged[0].Changed!.Order(StringComparer.Ordinal));
        Assert.NotNull(judged[0].Since);
    }

    /// <summary>
    /// A sync by paths whose files read as they were - its manifest's digest the same - takes as many steps in a tree of thirty
    /// files as in one of sixty and ninety: the resolver is asked whether its reading moved of the tree told its change, which
    /// its judgement is kept and compared by alone, never a look at every file. Red on its count where the move check asks of
    /// the whole tree, or the judgement is kept or compared by every entry - a judgement kept whole counts each entry it
    /// copies (<see cref="JudgedTree.Of"/>), though no bind follows it here - and red on the change it asserts where the move
    /// check is told none.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsWhoseFilesReadAsTheyWere_TakesAsManyStepsWhateverTheTreeHolds()
    {
        var measured = new List<long>();

        foreach (var size in new[] { 30, 60, 90 })
        {
            var judged = new List<CodeGraphTree>();
            using var graph = (await Graph.CreateAsync()).Resolving(new JudgedTelling(judged));

            for (var at = 0; at < size; at++)
            {
                graph.Write($"src/f{at}.toy", $"class F{at}\ndef run\nuse F{(at + 1) % size}\n");
            }

            await graph.CommitAsync();
            await graph.SyncAsync();
            graph.Write("src/f0.toy", "class F0\ndef run\nuse F1\ndef more\n");
            await graph.SyncPathsAsync("src/f0.toy");
            judged.Clear();
            measured.Add(await DssHarness.Core.Work.CountedAsync(() => graph.SyncPathsAsync("src/f0.toy")));

            Assert.NotEmpty(judged);
            Assert.Equal(["src/f0.toy"], judged[^1].Changed!.Order(StringComparer.Ordinal));
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>The toy language's resolver, keeping each tree it is asked to judge.</summary>
    private sealed class JudgedTelling(List<CodeGraphTree> judged) : ICodeGraphResolver
    {
        private readonly ToyResolver _toy = new([]);

        public string Language => _toy.Language;

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            judged.Add(tree);
            return _toy.JudgeAsync(tree, cancellationToken);
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => _toy.BindAsync(request, cancellationToken);
    }

    /// <summary>
    /// A read of the graph that is no sync - a work item's affected ask reads the view so - finding a file's extract that
    /// does not read names the file once, never as holding nothing in silence: no test is chosen by what it names, and with no
    /// change nothing is said. Red where the file is answered as holding nothing with no doubt said.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_FoundByAnAffectedRead_IsNamedOnce_AndChoosesNoTest()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("c.toy", "class C\n");
        graph.Write("h.toy", "class H\ndef Go\ncall C\n");
        graph.Write("t.toy", "class T\ntest Check\ncall H\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Graph.Unread(graph.Run.GraphExtractFile(graph.Manifest().Files["h.toy"].Extract!));

        // With no lookups on disk the read links the view in memory from the extracts alone, as it does a view.
        File.Delete(graph.LookupsFile);

        var view = new CodebaseGraphQueries((await graph.Restarted().ReadOnlyAsync())!);
        var change = new GraphAffecting("c.toy") { Id = "toy:C" };
        var affected = CodebaseAffected.Of(view, [change], []);
        var doubt = Assert.Single(affected.Doubts, one => one.Kind == GraphAffectedDoubts.NotRead);

        Assert.Equal(["h.toy"], view.Unheld);
        Assert.Equal(("h.toy", CodebaseAffected.NotReadBack, (string?)null), (doubt.Path, doubt.Why, doubt.Id));
        Assert.Empty(affected.Tests);
        Assert.Empty(affected.Unbounded);
        Assert.Equal([change], affected.Untested);
        Assert.Empty(CodebaseAffected.Of(view, [], []).Doubts);
    }

    /// <summary>
    /// The same read of a graph whose lookups stand on the disk loses nothing by it: they hold what the extract said, by their own digest, so the answer is the one
    /// the graph gives with the extract there, and no doubt of the file is told. Whatever reads that extract warns of it, and the next sync makes it again.
    /// Red where the ask reads an extract the lookups answer for.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_TakesNothingFromAnAffectedReadOfTheLookups_AndIsMadeAgainByTheNextSync()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("c.toy", "class C\n");
        graph.Write("h.toy", "class H\ndef Go\ncall C\n");
        graph.Write("t.toy", "class T\ntest Check\ncall H\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var change = new GraphAffecting("c.toy") { Id = "toy:C" };
        CodebaseAffected whole;

        using (var intact = (await graph.Restarted().ReadOnlyAsync())!)
        {
            whole = CodebaseAffected.Of(new CodebaseGraphQueries(intact), [change], []);
            Assert.DoesNotContain(whole.Doubts, one => one.Kind == GraphAffectedDoubts.NotRead);
        }

        Graph.Unread(graph.Run.GraphExtractFile(graph.Manifest().Files["h.toy"].Extract!));

        using var read = (await graph.Restarted().ReadOnlyAsync())!;
        Assert.NotNull(read.Kept);
        var view = new CodebaseGraphQueries(read);
        var affected = CodebaseAffected.Of(view, [change], []);

        Assert.Empty(view.Unheld);
        Assert.Equal(whole.Doubts, affected.Doubts);
        Assert.Equal(whole.Tests.Select(test => test.Id), affected.Tests.Select(test => test.Id));

        Assert.Null(view.ExtractOf("h.toy"));
        Assert.Equal(["h.toy"], view.Unheld);
        await graph.SyncAsync();
        Assert.NotNull(new CodebaseGraphQueries((await graph.Restarted().ReadOnlyAsync())!).ExtractOf("h.toy"));
    }

    /// <summary>
    /// A file the graph gave to no implementation - one it could not read, one whose claimants each say it is theirs - that
    /// did not change is named once, never in silence, where an implementation the graph uses claims it: no test is chosen by
    /// what it names, and with no change nothing is said. One only the fallback would read - claimed by none, or by one the
    /// graph leaves out, as the workflow's languages and claims say - holds nothing the graph says, read or not. Red where such
    /// an unchanged file is not said, and where one the fallback alone would read is.
    /// </summary>
    [Fact]
    public async Task AnUnchangedFileGivenToNoImplementation_IsNamedOnce_WhereOneTheGraphUsesClaimsIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("c.toy", "class C\n");
        graph.Write("both.amb", "either\n");
        graph.WriteBytes("bad.toy", [0x63, 0xE9, 0x0A]);
        graph.WriteBytes("bad.lang.json", [0x63, 0xE9, 0x0A]);
        graph.WriteBytes("notes.txt", [0x63, 0xE9, 0x0A]);
        await graph.CommitAsync();
        var synced = await graph.SyncAsync();

        var view = new CodebaseGraphQueries((await graph.Restarted().ReadOnlyAsync())!);
        var change = new GraphAffecting("c.toy") { Id = "toy:C" };
        var affected = CodebaseAffected.Of(view, [change], []);
        var doubts = affected.Doubts.Where(one => one.Kind == GraphAffectedDoubts.NotRead).ToList();
        var files = graph.Manifest().Files;

        Assert.Equal(["bad.lang.json", "bad.toy", "notes.txt"], synced.Unreadable.Select(file => file.Path));
        Assert.Equal(["bad.toy", "both.amb"], view.Untold);
        Assert.Equal(
            [
                ("bad.toy", $"the graph could not read it: {files["bad.toy"].Why}, so no test is chosen by what it names"),
                ("both.amb", $"the graph could not read it: {files["both.amb"].Why}, so no test is chosen by what it names"),
            ],
            doubts.OrderBy(doubt => doubt.Path, StringComparer.Ordinal).Select(doubt => (doubt.Path, doubt.Why)));
        Assert.All(doubts, doubt => Assert.Null(doubt.Id));
        Assert.Empty(affected.Unbounded);
        Assert.Empty(CodebaseAffected.Of(view, [], []).Doubts);

        // An ending the workflow maps to an implementation claims the file; a language it leaves out claims none.
        await graph.Shaped(CodebaseGraphShape.Of(null, null, null, null, null, null, claims: new Dictionary<string, IReadOnlyList<string>> { ["toy"] = [".lang.json"] })).SyncAsync();
        Assert.Equal(["bad.lang.json", "bad.toy", "both.amb"], new CodebaseGraphQueries((await graph.Restarted().ReadOnlyAsync())!).Untold);

        await graph.Shaped(CodebaseGraphShape.Of(null, null, ["markdown"], null, null, null)).SyncAsync();
        Assert.Empty(new CodebaseGraphQueries((await graph.Restarted().ReadOnlyAsync())!).Untold);
    }

    /// <summary>
    /// The check of the files an answer names, finding one the graph holds as read whose extract does not read - or is not
    /// there, another read having taken it out - refuses, naming it and why, never answering it as holding nothing; a file
    /// named whose extract reads is answered, and nothing is warned. A refused check gives no answer and leaves this process
    /// nothing of the graph but what an answer given before holds, so the check after it syncs the graph first - the next
    /// sync, which makes the extract again. Red where the check answers the file with no extract, a refused check keeps its
    /// read, or the base a refused check found short of an extract is checked again as it stands.
    /// </summary>
    [Fact]
    public async Task TheCheckOfAnAnswersFiles_RefusesOneWhoseExtractDoesNotRead_NamingIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var why = Graph.Unread(extract);
        const string Untold = "what it holds is untold, so the check of the files an answer names refuses it rather than answer it as holding nothing; the graph's next sync makes it again";

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.Restarted().CheckAsync(null, null, "a.toy", "b.toy"));

        Assert.Equal((HarnessExit.Refused, false, 0), (refused.ExitCode, File.Exists(extract), Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory).Count()));
        Assert.Equal($"the codebase graph's view 'base' holds 'a.toy' as read, and its extract '{extract}' does not read as one: {why} - it was taken out of the graph: {Untold}", refused.Message);

        // The check after it syncs the graph first, and is answered from the extract that sync made again.
        var made = await graph.CheckAsync(null, null, "a.toy", "b.toy");

        Assert.Equal(["toy:A", "toy:B"], new[] { "a.toy", "b.toy" }.SelectMany(path => made.Read.Extract(path)!.Nodes).Select(node => node.Id));
        Assert.True(File.Exists(extract));

        // The answer left this process the graph, so the next check looks at its file alone: one another read took out since is untold.
        File.Delete(extract);
        var gone = await Assert.ThrowsAsync<HarnessException>(() => graph.CheckAsync(null, null, "a.toy"));

        Assert.Equal((HarnessExit.Refused, false), (gone.ExitCode, File.Exists(extract)));
        Assert.Equal($"the codebase graph's view 'base' holds 'a.toy' as read, and its extract '{extract}' is not there: {Untold}", gone.Message);
        graph.Output.DidNotReceiveWithAnyArgs().Warn(default!, default!);
    }

    /// <summary>
    /// The check of the files an answer names, finding one whose extract does not read and whose take-out cannot be done -
    /// its move aside refused, or how its file stands no longer to be looked at - refuses it as untold all the same, saying
    /// why it could not be taken out and what becomes of it: it is marked for the graph's next sync to make again, and the
    /// next read that meets it before then tries again. A clean-up's failure is never raised over the check. Red where it
    /// is raised as it came.
    /// </summary>
    [Theory]
    [InlineData(nameof(IFileSystem.ReplaceFileAsync), "the file is held", "the file is held")]
    [InlineData(nameof(IFileSystem.StandingOf), "the disk is unwell", "how it stands could not be looked at: the disk is unwell")]
    public async Task TheCheckOfAnAnswersFiles_WhereAnExtractThatDoesNotReadCannotBeTakenOut_RefusesIt_SayingWhy(string refused, string error, string why)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var unread = Graph.Unread(extract);
        var (files, refusal) = TakeOutRefused(graph, extract, refused, error);

        var check = await Assert.ThrowsAsync<HarnessException>(() => graph.WithFiles(files).CheckAsync(null, null, "a.toy", "b.toy"));

        Assert.True(refusal.Refused);
        Assert.Equal(HarnessExit.Refused, check.ExitCode);
        Assert.Equal(
            $"the codebase graph's view 'base' holds 'a.toy' as read, and its extract '{extract}' does not read as one: {unread} - it could not be taken out of the graph: {why}: what it holds is untold, so the check of the files an answer names refuses it rather than answer it as holding nothing; the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out",
            check.Message);
        Assert.True(File.Exists(extract));
        graph.Output.DidNotReceiveWithAnyArgs().Warn(default!, default!);
    }

    /// <summary>
    /// The check of the files an answer names takes an extract that does not read out of the graph once its view's gate is
    /// let go: the take-out's move waits while another program holds its file, and no request of the view waits behind it
    /// meanwhile - another check of the view runs to its end while the move is under way. Red where the take-out is made
    /// under the gate, where that check waits for it (ended here at the bound, as no move here ever ends).
    /// </summary>
    [Fact]
    public async Task TheCheckOfAnAnswersFiles_TakesAnExtractOutWithItsViewsGateLetGo_SoAMovesWaitHoldsNoOtherRequest()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var unread = Graph.Unread(extract);
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        using var ended = new ManualResetEventSlim();
        Task<CodebaseGraphChecked>? other = null;
        watch.Before = (method, arguments) =>
        {
            if (method != nameof(IFileSystem.ReplaceFileAsync) || arguments?[0] as string != extract || other is not null)
            {
                return;
            }

            // Another check of the view, while the move is under way, which the move waits for.
            other = graph.Service.CheckAsync(graph.Request(), ["b.toy"], TestContext.Current.CancellationToken);
            _ = other.ContinueWith(_ => ended.Set(), TaskScheduler.Default);
            Assert.True(ended.Wait(TestBound.Hang.Span, TestContext.Current.CancellationToken), "another check of the view waited for the take-out's move");
        };

        var check = await Assert.ThrowsAsync<HarnessException>(() => graph.WithFiles(files).CheckAsync(null, null, "a.toy"));
        using var read = (await other!).Read;

        Assert.Equal(["toy:B"], read.Extract("b.toy")!.Nodes.Select(node => node.Id));
        Assert.Equal(
            $"the codebase graph's view 'base' holds 'a.toy' as read, and its extract '{extract}' does not read as one: {unread} - it was taken out of the graph: what it holds is untold, so the check of the files an answer names refuses it rather than answer it as holding nothing; the graph's next sync makes it again",
            check.Message);
        Assert.False(File.Exists(extract));
    }

    /// <summary>
    /// The check of the files an answer names, whose take-out of an extract that does not read is stopped by its caller as
    /// the move waits - the first Ctrl+C, a safe pause - refuses it as untold all the same, saying the move was stopped: the
    /// file is left there, marked for the graph's next sync to make again, and the next read that meets it tries again.
    /// Red where the move is given no stop of the caller's, and takes the file out all the same.
    /// </summary>
    [Fact]
    public async Task TheCheckOfAnAnswersFiles_WhoseTakeOutItsCallerStops_LeavesTheExtractMarked_AndSaysSo()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);
        var unread = Graph.Unread(extract);
        using var stop = new CancellationTokenSource();
        var files = new StoppedWhileHeld(graph.Harness.FileSystem, nameof(IFileSystem.ReplaceFileAsync), stop);

        var check = await Assert.ThrowsAsync<HarnessException>(() => graph.WithFiles(files).Service.CheckAsync(graph.Request(), ["a.toy", "b.toy"], stop.Token));

        Assert.Equal(HarnessExit.Refused, check.ExitCode);
        Assert.Equal(
            $"the codebase graph's view 'base' holds 'a.toy' as read, and its extract '{extract}' does not read as one: {unread} - it could not be taken out of the graph: its move aside was stopped before it was done: {StoppedWhileHeld.Undone(files.Held!)}: what it holds is untold, so the check of the files an answer names refuses it rather than answer it as holding nothing; the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out",
            check.Message);
        Assert.True(File.Exists(extract));
        Assert.Equal([(name, "a.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(extract)!, "*" + OrchestrationStore.GraphExtractAsideExtension));
    }

    /// <summary>
    /// A view is made by one call and asked by many after it: a read of it as a later call asks - an extract that does not
    /// read, taken out of the graph - waits on the stop that call names (<see cref="CodebaseGraphRead.AskedBy"/>), never the
    /// stop the view was made under, which that call's end let go or left stopped (a turn cut after its check answered).
    /// The move is handed the asking call's stop, and takes the extract out. Red where the read waits on the stop it was
    /// made under, stopped by then, which would end any wait of the move at once.
    /// </summary>
    [Fact]
    public async Task AViewMadeUnderAStopSinceEnded_IsReadAsALaterCallAsks_ItsTakeOutWaitingOnThatCallsStop()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var unread = Graph.Unread(extract);
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var handed = new List<CancellationToken>();
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.ReplaceFileAsync) && arguments?[0] as string == extract)
            {
                handed.Add((CancellationToken)arguments[2]!);
            }
        };
        var made = new CancellationTokenSource();
        using var read = (await graph.WithFiles(files).Service.ReadOnlyAsync(graph.Run, null, null, made.Token))!;

        // The call that made the view ends: its stop is stopped, and let go.
        made.Cancel();
        made.Dispose();
        using var asking = new CancellationTokenSource();

        using (CodebaseGraphRead.AskedBy(asking.Token))
        {
            Assert.Null(read.Extract("a.toy"));
        }

        // Once the asking call is done, the stop it named is let go: none is named for a read after it.
        Assert.Null(CodebaseGraphRead.Asking);
        Assert.Equal([asking.Token], handed);
        Assert.False(File.Exists(extract));
        Assert.Empty(graph.Store.GraphExtractsUnread(graph.Run));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {unread}. It was taken out of the graph; what 'a.toy' holds is untold here; the graph's next sync makes it again.");
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A read of a view as a later call asks it, whose take-out of an extract that does not read that call stops as the move
    /// waits - the first Ctrl+C, a safe pause, the turn's cut - leaves the extract there, marked for the graph's next sync to
    /// make again, and says the move was stopped, though the stop the view was made under stands. Red where the move waits
    /// on the view's own stop, which nothing ends: it takes the file out.
    /// </summary>
    [Fact]
    public async Task AViewsReadAsALaterCallAsks_WhoseTakeOutThatCallStops_LeavesTheExtractMarked_ThoughTheViewsOwnStopStands()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);
        var unread = Graph.Unread(extract);
        using var asking = new CancellationTokenSource();

        // The asking call is stopped as the move waits for another program to let go of the file.
        var files = new StoppedWhileHeld(graph.Harness.FileSystem, nameof(IFileSystem.ReplaceFileAsync), asking);

        // Made under the test's own stop, which stands to the end.
        var read = (await graph.WithFiles(files).ReadOnlyAsync())!;

        using (CodebaseGraphRead.AskedBy(asking.Token))
        {
            Assert.Null(read.Extract("a.toy"));
        }

        Assert.True(File.Exists(extract));
        Assert.Equal([(name, "a.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(extract)!, "*" + OrchestrationStore.GraphExtractAsideExtension));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {unread}. It could not be taken out of the graph: its move aside was stopped before it was done: {StoppedWhileHeld.Undone(files.Held!)}; what 'a.toy' holds is untold here; the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out.");
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// A read of a view no asking call named a stop for - <c>query-codebase-graph</c>'s - waits on the stop the view was made
    /// under: a take-out of an extract that does not read, which that stop ends as the move waits - the verb's Ctrl+C -
    /// leaves the extract there, marked for the graph's next sync to make again, and says the move was stopped. Red where
    /// such a read waits on no stop: the move takes the file out.
    /// </summary>
    [Fact]
    public async Task AViewsReadNoAskingCallNamedAStopFor_WhoseTakeOutTheViewsOwnStopEnds_LeavesTheExtractMarked()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["a.toy"].Extract!;
        var extract = graph.Run.GraphExtractFile(name);
        var unread = Graph.Unread(extract);
        using var made = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // The view's own stop is stopped as the move waits for another program to let go of the file.
        var files = new StoppedWhileHeld(graph.Harness.FileSystem, nameof(IFileSystem.ReplaceFileAsync), made);
        using var read = (await graph.WithFiles(files).Service.ReadOnlyAsync(graph.Run, null, null, made.Token))!;

        Assert.Null(CodebaseGraphRead.Asking);
        Assert.Null(read.Extract("a.toy"));
        Assert.True(File.Exists(extract));
        Assert.Equal([(name, "a.toy")], graph.Store.GraphExtractsUnread(graph.Run).Select(mark => (mark.Key, mark.Value)));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(extract)!, "*" + OrchestrationStore.GraphExtractAsideExtension));
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {unread}. It could not be taken out of the graph: its move aside was stopped before it was done: {StoppedWhileHeld.Undone(files.Held!)}; what 'a.toy' holds is untold here; the graph's next sync makes it again - it is left there marked for it - and the next read that meets it before then tries again to take it out.");
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// The settings a comparison reads a file's sides with, read of the records outside a sync, where a file that may give
    /// them holds no extract that reads, are untold: a file of a kind it may give is not compared, saying why, never read
    /// with the settings of the rest as if it gave none; the extract is taken out and said. Red where the comparison reads
    /// the file with no settings and tells its change.
    /// </summary>
    [Fact]
    public async Task SettingsAFileMayGive_WhoseExtractDoesNotRead_AreUntold_AndAFileTheyMayGovernIsNotCompared()
    {
        using var kept = new TempDirectory();
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("pyproject.toml", "[tool.pytest.ini_options]\npython_files = [\"check_*.py\"]\n");
        graph.Write("tests/check_a.py", "def test_a():\n    pass\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["pyproject.toml"].Extract!);
        var why = Graph.Unread(extract);

        CodeFileSide Held(string text)
        {
            var file = Path.Combine(kept.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, text);
            return new CodeFileSide.Bytes(file, FileContentHash.Of(File.ReadAllBytes(file)));
        }

        var compared = await graph.Restarted().Service.CompareAsync(
            graph.Request(),
            [new CodeFileSides("tests/check_a.py", Held("def test_a():\n    pass\n"), Held("def test_a():\n    return\n"))],
            reach: false,
            TestContext.Current.CancellationToken);
        var file = Assert.Single(compared.Files);

        Assert.Equal(
            CodeFileSides.BeforeUnread("the settings it is read with are untold: 'pyproject.toml' may give them, and the graph holds it as read, and no extract of it reads"),
            file.Uncompared);
        Assert.Empty(file.Nodes);
        graph.Output.Received(1).Warn(
            "graph",
            $"'{extract}' is {OrchestrationStore.GraphExtractKind}, and does not read as one: {why}. It was taken out of the graph; what 'pyproject.toml' holds is untold here; the graph's next sync makes it again.");
    }

    /// <summary>
    /// A comparison of an agent's side, in a process that holds none of the graph, reads it with the settings of the agent's
    /// own view as its records say - the one view whose build units it is read under too - never the base's: a configuration
    /// the agent's worktree holds that the graph could not read leaves the file it governs uncompared, though the base's
    /// reads. Red where the settings are read of the base's records while the units are of the agent's view.
    /// </summary>
    [Fact]
    public async Task AnAgentsSide_ComparedOfTheRecords_IsReadWithItsOwnViewsSettings_NeverTheBases()
    {
        using var kept = new TempDirectory();
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("tests/pyproject.toml", "[tool.pytest.ini_options]\npython_files = [\"check_*.py\"]\n");
        graph.Write("tests/check_a.py", "def check_a():\n    pass\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var worktree = await graph.WorktreeAsync("w");
        File.WriteAllBytes(Path.Combine(worktree, "tests", "pyproject.toml"), [0x5B, 0xE9, 0x0A]);
        await graph.SyncViewAsync("w", worktree);
        var untold = $"the settings it is read with are untold: 'tests/pyproject.toml' may give them, and the graph could not read it: {graph.View("w").Files["tests/pyproject.toml"].Why}";

        CodeFileSide Held(string text)
        {
            var file = Path.Combine(kept.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, text);
            return new CodeFileSide.Bytes(file, FileContentHash.Of(File.ReadAllBytes(file)));
        }

        var compared = await graph.Restarted().Service.CompareAsync(
            graph.Request("w", worktree),
            [new CodeFileSides("tests/check_a.py", Held("def check_a():\n    pass\n"), Held("def check_a():\n    return\n"))],
            reach: false,
            TestContext.Current.CancellationToken);

        Assert.Equal(CodeFileSides.BeforeUnread(untold), Assert.Single(compared.Files).Uncompared);
    }

    /// <summary>
    /// A file that may give settings that the graph could not read gives what is untold, never none - in a sync and in a read
    /// of its records alike: each file of a kind it may give at its directory or below is not read, saying why, so it is untold,
    /// named by every ask of what changes affect, and a change of it is not compared; a file elsewhere is read and compared. Once it reads, the
    /// next sync reads each file it governs with what it gives. Red where it is taken as giving none - the files below it read
    /// with pytest's defaults, a test its configuration names missed - and red where it leaves a file elsewhere untold.
    /// </summary>
    [Fact]
    public async Task AFileThatMayGiveSettings_TheGraphCouldNotRead_LeavesEachFileItGovernsUntold_AndNoOther()
    {
        using var kept = new TempDirectory();
        using var graph = await Graph.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.WriteBytes("tests/pyproject.toml", [0x5B, 0xE9, 0x0A]);
        graph.Write("tests/check_a.py", "def check_a():\n    pass\n");
        graph.Write("lib/check_b.py", "def check_b():\n    pass\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var files = graph.Manifest().Files;
        var untold = $"the settings it is read with are untold: 'tests/pyproject.toml' may give them, and the graph could not read it: {files["tests/pyproject.toml"].Why}";

        Assert.Equal((CodeFileStates.Unreadable, untold, (string?)null), (files["tests/check_a.py"].State, files["tests/check_a.py"].Why, files["tests/check_a.py"].Extract));
        Assert.Equal(("python", true), (files["lib/check_b.py"].Language, files["lib/check_b.py"].Extract is not null));

        // Read first, before the settings were known, and again once they were: what the first read made is linked of none.
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Kind != CodeNodeKinds.File && node.Paths.Contains("tests/check_a.py"));
        Assert.Contains(graph.Symbols().Nodes, node => node.Kind != CodeNodeKinds.File && node.Paths.Contains("lib/check_b.py"));

        // A read of the records: the file it governs is untold, and every ask names it.
        var view = new CodebaseGraphQueries((await graph.Restarted().ReadOnlyAsync())!);
        var affected = CodebaseAffected.Of(view, [new GraphAffecting("lib/check_b.py")], []);
        Assert.Equal(["tests/check_a.py", "tests/pyproject.toml"], view.Untold.Order(StringComparer.Ordinal));
        Assert.Equal(
            $"the graph could not read it: {untold}, so no test is chosen by what it names",
            Assert.Single(affected.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.NotRead && doubt.Path == "tests/check_a.py").Why);

        CodeFileSide Held(string text)
        {
            var file = Path.Combine(kept.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllText(file, text);
            return new CodeFileSide.Bytes(file, FileContentHash.Of(File.ReadAllBytes(file)));
        }

        // A comparison, its settings read of the records: a change of a file it governs is not compared; one elsewhere is.
        var compared = await graph.Restarted().Service.CompareAsync(
            graph.Request(),
            [
                new CodeFileSides("lib/check_b.py", Held("def check_b():\n    pass\n"), Held("def check_b():\n    return\n")),
                new CodeFileSides("tests/check_a.py", Held("def check_a():\n    pass\n"), Held("def check_a():\n    return\n")),
            ],
            reach: false,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [("lib/check_b.py", (string?)null), ("tests/check_a.py", CodeFileSides.BeforeUnread(untold))],
            compared.Files.OrderBy(file => file.Path, StringComparer.Ordinal).Select(file => (file.Path, file.Uncompared)));

        // Once it reads, the next sync reads the file it governs with what it gives: check_a a test by its python_files and
        // python_functions - this process read it first with the settings it last linked, which left it untold.
        graph.Write("tests/pyproject.toml", "[tool.pytest.ini_options]\npython_files = [\"check_*.py\"]\npython_functions = [\"check\"]\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var told = graph.Manifest().Files["tests/check_a.py"];
        var read = (await graph.Restarted().ReadOnlyAsync())!;

        Assert.Equal(("python", true, true), (told.Language, told.Extract is not null, told.Settings is not null));
        Assert.Contains(read.Extract("tests/check_a.py")!.Nodes, node => node.Name == "check_a" && node.Test);
    }

    /// <summary>
    /// An extract that reads, but as another file's - its path or its blob not the ones its name is made of - is made again
    /// from its file while linking, never linked as the file's. The sync that meets it is begun again from the records, so the
    /// file that changed is read twice, and counted once.
    /// </summary>
    [Fact]
    public async Task AnExtractThatIsAnotherFiles_IsMadeAgainWhileLinking()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\ncall Cee\n");
        graph.Write("src/c.toy", "class C\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var files = graph.Manifest().Files;
        File.Copy(graph.Run.GraphExtractFile(files["src/a.toy"].Extract!), graph.Run.GraphExtractFile(files["src/b.toy"].Extract!), overwrite: true);
        graph.Write("src/c.toy", "class C\nclass Cee\n");
        var reads = graph.Toy.Reads;

        var synced = await graph.Restarted().SyncAsync();

        Assert.Equal((2, 2), (synced.Extracted, synced.Reused));
        Assert.Equal(reads + 3, graph.Toy.Reads);
        Assert.Equal(["src/b.toy"], graph.Symbols().Nodes.Single(node => node.Id == "toy:B").Paths);
        Assert.Equal(["src/a.toy"], graph.Symbols().Nodes.Single(node => node.Id == "toy:A").Paths);
    }

    /// <summary>
    /// The extracts keep names and not targets: a file added that declares a name binds the caller in a file that did not
    /// change, which is not read again.
    /// </summary>
    [Fact]
    public async Task ANewFilesName_BindsAnUnchangedCaller_WhichIsNotReadAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\ncall Fresh\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        Assert.Equal(1, graph.Symbols().External["toy:A"]);

        graph.Write("src/fresh.toy", "class Fresh\n");
        var synced = await graph.SyncAsync();

        Assert.Equal(1, synced.Extracted);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:Fresh", Kind: CodeEdgeKinds.Instantiates });
        Assert.Empty(graph.Symbols().External);
    }

    /// <summary>
    /// A tree git refuses to list fails the sync with git's own words and git's own code - never as git not answering, and
    /// never an empty graph.
    /// </summary>
    [Fact]
    public async Task ATreeGitRefusesToList_FailsTheSync_WithGitsWords()
    {
        using var graph = await Graph.CreateAsync();
        Directory.Move(Path.Combine(graph.Tree, ".git"), Path.Combine(graph.Tree, ".git-gone"));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.SyncAsync());

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.StartsWith($"git could not list '{graph.Tree}' for the codebase graph: Could not read the working tree's status: ", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(graph.Run.GraphManifestFile));
    }

    /// <summary>
    /// git that could not be started did not answer: the sync fails as a tool missing (exit 14), naming the tree it was
    /// listing - never an empty graph.
    /// </summary>
    [Fact]
    public async Task GitThatCouldNotBeStarted_FailsTheSync_AsNotAnswering()
    {
        using var graph = await Graph.CreateAsync();
        var git = Substitute.For<IGitClient>();
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<GitIndexEntry>>(new DssHarness.Core.Processes.ProgramStartException("git", "'git' could not be started: Text file busy")));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.WithGit(git).SyncAsync());

        Assert.Equal(HarnessExit.ToolMissing, refused.ExitCode);
        Assert.Equal($"git did not answer while the codebase graph listed '{graph.Tree}': 'git' could not be started: Text file busy.", refused.Message);
        Assert.False(File.Exists(graph.Run.GraphManifestFile));
    }

    /// <summary>
    /// Syncs of one graph asked at once wait for each other: no two list the tree at once - each listing held open long
    /// enough for another to begin - each ends whole, and the graph reads.
    /// </summary>
    [Fact]
    public async Task SyncsAskedAtOnce_WaitForEachOther()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var gate = new object();
        var listing = 0;
        var most = 0;

        // A whole listing begins with its working files, and ends with its index.
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            lock (gate)
            {
                most = Math.Max(most, ++listing);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(150), call.ArgAt<CancellationToken>(1));
            return await real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));
        });
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var indexed = await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));

            lock (gate)
            {
                listing--;
            }

            return indexed;
        });

        graph.WithGit(git);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => graph.SyncAsync()));

        Assert.Equal(1, most);
        Assert.Equal(4, git.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(IGitClient.ListIndexAsync) && ListsWhole(call)));
        Assert.Equal(4, graph.SyncLines().Count);
        Assert.Equal(2, graph.Extracts().Count);
        Assert.NotNull(graph.Manifest());
    }

    /// <summary>
    /// A view an earlier build left holding a file <c>tooLarge</c> - unread for its size - reads it at its next sync, says
    /// so once, and holds no file in that state again: the next sync reads nothing and says nothing of it. Red with the
    /// retired state settled as it was kept.
    /// </summary>
    [Fact]
    public async Task AViewThatHoldsAFileTooLarge_ReadsIt_AndSaysSoOnce()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("big.toy", "class Big\n" + new string('x', 300) + "\n");
        graph.Write("small.toy", "class Small\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        // The manifest as an earlier build wrote it: the file kept unread for its size, with no extract.
        var manifest = graph.Manifest();
        var files = new SortedDictionary<string, CodeGraphFileEntry>(manifest.Files.ToDictionary(), StringComparer.Ordinal)
        {
            ["big.toy"] = new CodeGraphFileEntry(manifest.Files["big.toy"].Blob, CodeFileStates.TooLarge, manifest.Files["big.toy"].Bytes) { Why = "311 bytes, over maxFileBytes (200)" },
        };
        graph.Store.WriteGraphManifest(graph.Run, manifest with { Files = files, Digest = CodeGraphManifest.DigestOf(manifest.Extractors, files) }, null, null, _ => null, null, out _, out _);

        var read = await graph.Restarted().SyncAsync();

        Assert.Equal(1, read.Extracted);
        Assert.Equal(CodeFileStates.Parsed, graph.Manifest().Files["big.toy"].State);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Big");
        graph.Output.Received(1).Info("graph", $"the codebase graph of run 'run' read {ReportText.Counted(1, "file")} an earlier build of this tool listed {CodeFileStates.TooLarge}, when the graph left a file past a size unread: every file it claims is read whole now, whatever its size.");

        var again = await graph.SyncAsync();

        Assert.Equal(0, again.Extracted);
        graph.Output.Received(1).Info("graph", Arg.Is<string>(said => said.Contains(CodeFileStates.TooLarge, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A read only's answer holds the graph while it lives, as a sync under way does: another process's sync that moves the
    /// records leaves every extract the answer's records name to its sweep, so the answer reads a.toy's as it is asked -
    /// after that sweep - as its records name it; let go, its name is taken out, and the next sweep takes the extract out.
    /// Red where the read holds nothing: the sweep takes the extract out from under it, and it reads as holding nothing.
    /// </summary>
    [Fact]
    public async Task AReadOnlysAnswer_KeepsTheExtractsItsRecordsName_FromAnotherProcesssSweepWhileItReads()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var read = (await graph.Restarted().ReadOnlyAsync())!;

        // Another process syncs a.toy changed: its record names another extract, and its sweep looks.
        graph.Write("a.toy", "class A\nclass Aye\n");
        await graph.Restarted().SyncPathsAsync("a.toy");

        Assert.True(File.Exists(extract));
        Assert.Equal(["toy:A"], read.Extract("a.toy")!.Nodes.Select(node => node.Id));

        read.Dispose();
        await graph.SyncAsync();

        Assert.False(File.Exists(extract));
        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// A sync of the process that reads, ending while a read only's answer is held, leaves the extracts the answer's records
    /// name - the last to end sweeps, and the read has not ended - and the read's letting go, the last to end with a sync
    /// among them, takes out what no record names. Red where a read holds nothing in its own process.
    /// </summary>
    [Fact]
    public async Task ASyncOfTheProcessThatReads_LeavesTheReadsExtracts_AndTheReadsEndSweeps()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var read = (await graph.Restarted().ReadOnlyAsync())!;

        graph.Write("a.toy", "class A\nclass Aye\n");
        await graph.SyncPathsAsync("a.toy");

        Assert.True(File.Exists(extract));
        Assert.Equal(["toy:A"], read.Extract("a.toy")!.Nodes.Select(node => node.Id));

        read.Dispose();

        Assert.False(File.Exists(extract));
        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// A check's answer, used long after its check ended, holds the graph as a read only's does, from its making until it
    /// is disposed: a sync of the same process that takes out an extract the answer's records name leaves it for the answer
    /// to read, and the answer's end sweeps it, naming the process among the graph's syncs no more. Red where a check's
    /// answer holds nothing - the sync's end sweeps what the answer reads.
    /// </summary>
    [Fact]
    public async Task AChecksAnswer_HoldsTheGraphUntilItIsDisposed_AndItsEndSweeps()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var read = (await graph.CheckAsync(null, null)).Read;

        graph.Write("a.toy", "class A\nclass Aye\n");
        await graph.SyncPathsAsync("a.toy");

        Assert.True(File.Exists(extract));
        Assert.Single(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));

        read.Dispose();

        Assert.False(File.Exists(extract));
        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// Many answers of one process made and let go at once, with syncs among them, leave no name of the process among the
    /// graph's syncs once all ended: whichever end leaves none under way looks, however the others' starts and ends fall
    /// around it. A stress of the ends' race: the interleaving that left the name is not forced by any seam.
    /// </summary>
    [Fact]
    public async Task ManyAnswersMadeAndLetGoAtOnce_LeaveNoNameOfTheProcess_OnceAllEnded()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(4, Environment.ProcessorCount * 2), CancellationToken = TestContext.Current.CancellationToken };

        await Parallel.ForEachAsync(Enumerable.Range(0, 400), options, async (at, token) =>
        {
            if (at % 50 == 0)
            {
                (await graph.Service.CheckAsync(graph.Request(), [], token)).Read.Dispose();
            }

            (await graph.Service.ReadOnlyAsync(graph.Run, null, null, token))!.Dispose();
        });

        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// A read whose process's name among the graph's syncs under way cannot be written is refused by the name's owner,
    /// naming the directory and why - never a raw failure of the file system a step's graph does not take for a graph that
    /// is not there; its cause, which what goes on past it says, is what failed alone. Red where the failure escapes as it was
    /// thrown, or the cause says nothing was changed.
    /// </summary>
    [Fact]
    public async Task AReadWhoseNameCannotBeWritten_IsRefused_NamingTheGraphsSyncsDirectory()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenToWrite) && arguments?[0] is string path && path.StartsWith(graph.Run.GraphSyncsDirectory, StringComparison.Ordinal))
            {
                throw new IOException("the disk is full");
            }
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.WithFiles(files).ReadOnlyAsync());

        Assert.Equal(
            (HarnessExit.FileFailed, $"the codebase graph of run 'run' could not name this process among its syncs under way in '{graph.Run.GraphSyncsDirectory}': the disk is full. Nothing of the graph was changed."),
            (refused.ExitCode, refused.Message));

        // What goes on past it says what failed alone, never that nothing was changed.
        Assert.Equal($"the codebase graph of run 'run' could not name this process among its syncs under way in '{graph.Run.GraphSyncsDirectory}': the disk is full.", HarnessException.CauseOf(refused));
        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// A read only of a view reads the base's manifest and the view's record as one reading: another process's sync of the
    /// base, and its rebase of the view, coming between the two reads, the pair is read again and the view answered as it
    /// stands on the base on disk - never refused for that moment. Red where the read refuses the view as standing on a
    /// base the graph no longer keeps.
    /// </summary>
    [Fact]
    public async Task AViewReadWhileAnotherProcessMovesTheBaseAndHoldsTheView_IsAnsweredAsItStandsNow()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", w);
        var record = graph.Run.GraphViewFile("w");
        var other = graph.Service;
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var armed = 1;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record && Interlocked.Exchange(ref armed, 0) == 1)
            {
                graph.Write("a.toy", "class A\nclass Moved\n");
                other.SyncAsync(graph.Request(), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        var read = (await graph.WithFiles(files).ReadOnlyAsync("w"))!;

        Assert.Equal(0, armed);
        Assert.Equal((graph.Manifest().Digest, "w"), (graph.View("w").Base, read.View));
    }

    /// <summary>
    /// A view read once the base moved and before the base's sync comes to hold the views - its lookups to write first, and each view's
    /// gate to wait for - is answered as it stands on the base on disk, by what moved alone: every view moves with the manifest, in the one section
    /// that writes it. Red where the read refuses the view as standing on a base the graph no longer keeps, as a work item's verify met it while another
    /// item was folded.
    /// </summary>
    [Fact]
    public async Task AViewReadOnceTheBaseMoved_BeforeItsSyncHoldsTheViews_StandsOnTheBaseOnDisk()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");

        for (var at = 0; at < 20; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\nclass G{at}\ncall F{at}\ncall G{at}\ncall F{at}\n");
        }

        await graph.CommitAsync();
        var (readers, reading) = Watched.Over(graph.Harness.FileSystem);
        var extracts = 0;
        reading.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && path.StartsWith(graph.Run.GraphExtractsDirectory, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref extracts);
            }
        };
        graph.WithFiles(readers);
        var w = await graph.WorktreeAsync("w");
        Graph.WriteIn(w, "b.toy", "class B\ncall A\n");
        await graph.SyncViewAsync("w", w);
        var before = graph.Manifest().Digest;
        var reader = graph.Service;
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        (string Base, string View, bool Holds)? met = null;
        var armed = 1;

        // The manifest is on disk, and the sync comes to write its lookups: what follows holds the views.
        watch.Before = (_, arguments) =>
        {
            if (Volatile.Read(ref armed) == 1 && arguments?.FirstOrDefault() is string path && path.StartsWith(graph.Run.GraphLookupsDirectory, StringComparison.Ordinal)
                && graph.Manifest().Digest != before && Interlocked.Exchange(ref armed, 0) == 1)
            {
                Volatile.Write(ref extracts, 0);
                using var read = reader.ReadOnlyAsync(graph.Run, "w", null, TestContext.Current.CancellationToken).GetAwaiter().GetResult()!;
                met = (graph.View("w").Base, read.View, new CodebaseGraphQueries(read).Resolve("B") is GraphResolve.Found);
            }
        };

        graph.WithFiles(files);
        graph.Write("a.toy", "class A\nclass Moved\n");
        await graph.SyncAsync();

        Assert.Equal((graph.Manifest().Digest, "w", true), met);

        // Linked by what moved, from the lookups of the base the reader holds, though the new base's are not written: never the tree whole.
        Assert.InRange(extracts, 0, 4);
        Assert.Equal(["a.toy", "b.toy"], graph.View("w").Files.Keys);
    }

    /// <summary>
    /// A view read between the two writings - the manifest is there, the view's record not moved yet - waits for the section that writes both,
    /// and is answered on the new base. Red where two looks that find the same pair are taken for a view left behind.
    /// </summary>
    [Fact]
    public async Task AViewReadBetweenTheManifestAndItsRecord_WaitsForTheSectionThatWritesBoth()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        Graph.WriteIn(w, "b.toy", "class B\ncall A\n");
        await graph.SyncViewAsync("w", w);
        var before = graph.Manifest().Digest;
        var record = graph.Run.GraphViewFile("w");
        var (read, reading) = Watched.Over(graph.Harness.FileSystem);
        using var begun = new ManualResetEventSlim();
        using var written = new ManualResetEventSlim();
        using var looked = new ManualResetEventSlim();

        // The reader has begun, and comes to the manifest: it goes on once the sync has written the next one.
        reading.Before = (_, arguments) =>
        {
            if (arguments?.FirstOrDefault() as string == graph.Run.GraphManifestFile && !begun.IsSet)
            {
                begun.Set();
                Assert.True(written.Wait(TestBound.Hang.Span));
            }
        };
        reading.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record)
            {
                looked.Set();
            }
        };
        var reader = graph.WithFiles(read).Service;
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var armed = 1;

        // The sync comes to read the view's record to move it, the manifest written: the reader looks at both now, and the sync goes on once it has.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record && graph.Manifest().Digest != before && Interlocked.Exchange(ref armed, 0) == 1)
            {
                written.Set();
                Assert.True(looked.Wait(TestBound.Hang.Span));
            }
        };

        graph.WithFiles(files);
        graph.Write("a.toy", "class A\nclass Moved\n");
        var answer = Task.Run(() => reader.ReadOnlyAsync(graph.Run, "w", null, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        Assert.True(begun.Wait(TestBound.Hang.Span, TestContext.Current.CancellationToken));
        await graph.SyncAsync();
        using var answered = (await answer)!;

        Assert.Equal(0, armed);

        Assert.IsType<GraphResolve.Found>(new CodebaseGraphQueries(answered).Resolve("B"));
        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
    }

    /// <summary>
    /// A view left standing on a base that is gone - the process ended between the manifest and the view's record, or that record could not
    /// be written - is made again by who reads it, where this process synced it: listed, and read as it stands. Red where the read refuses
    /// what the harness can mend.
    /// </summary>
    [Fact]
    public async Task AViewWhoseBaseIsGone_IsMadeAgainByItsRead_WhereThisProcessSyncedIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        Graph.WriteIn(w, "b.toy", "class B\ncall A\n");
        await graph.SyncViewAsync("w", w);
        var record = File.ReadAllText(graph.Run.GraphViewFile("w"));
        File.WriteAllText(graph.Run.GraphViewFile("w"), record.Replace(graph.Manifest().Digest, new string('a', 64), StringComparison.Ordinal));
        var lines = graph.SyncLines().Count;

        using var read = (await graph.ReadOnlyAsync("w"))!;

        Assert.IsType<GraphResolve.Found>(new CodebaseGraphQueries(read).Resolve("B"));
        Assert.Equal((graph.Manifest().Digest, "w"), (graph.View("w").Base, read.View));
        Assert.Equal(lines + 1, graph.SyncLines().Count);
        Assert.Equal((0, "the read of a view whose base is gone"), ((int)System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!["extracted"]!, (string)System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!["why"]!));
    }

    /// <summary>
    /// A worktree inside the main checkout whose git directory is gone - its .git file taken out, or its own repository's left empty - is answered
    /// for by no repository, never the main checkout around it, which ignores it: every sync of its view, whole, by paths or as a check, ends as git does,
    /// naming the worktree, and the view stands as it was. Red where the view is written with every file of the worktree gone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorktreeWhoseGitDirectoryIsGone_IsNeverListedFromTheCheckoutAroundIt(bool repository)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write(".gitignore", "worktrees/\n");
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = Path.Combine(graph.Layout.WorktreesDirectoryUnder(graph.WorktreesRoot), "run", "w");
        await graph.RunGitAsync([.. repository ? (string[])["clone", "-q", graph.Tree, w] : ["worktree", "add", "--detach", w]]);
        Graph.WriteIn(w, "b.toy", "class B\ncall A\n");
        await graph.SyncViewAsync("w", w);
        var stood = File.ReadAllText(graph.Run.GraphViewFile("w"));

        if (repository)
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(w, ".git"), "HEAD"))
            {
                File.Delete(file);
            }
        }
        else
        {
            File.Delete(Path.Combine(w, ".git"));
        }

        var whole = await Record.ExceptionAsync(() => graph.SyncViewAsync("w", w));
        var began = await Record.ExceptionAsync(() => graph.Restarted().SyncViewAsync("w", w));
        var paths = await Record.ExceptionAsync(() => graph.Service.SyncPathsAsync(graph.Request("w", w), ["b.toy"], TestContext.Current.CancellationToken));
        var check = await Record.ExceptionAsync(() => graph.CheckAsync("w", w, "b.toy"));
        var differing = await Record.ExceptionAsync(() => graph.Service.DifferingAsync(graph.Request("w", w), "HEAD", TestContext.Current.CancellationToken));

        Assert.Contains("b.toy", graph.View("w").Whole(graph.Manifest().Files).Keys);
        Assert.Equal(stood, File.ReadAllText(graph.Run.GraphViewFile("w")));
        Assert.Equal(
            (GitFailure.Exit, $"Could not read what the work tree changes since HEAD: '{w}' is not a git repository: its .git is gone, or holds nothing git can read."),
            ((differing as HarnessException)?.ExitCode, differing?.Message));
        Assert.All([whole, began, paths, check], end => Assert.Equal((GitFailure.Exit, true), ((end as HarnessException)?.ExitCode, end?.Message.Contains($"'{w}'", StringComparison.Ordinal))));
    }

    /// <summary>
    /// A comparison made by a process that holds no view of the agent's reads the view and the base as one: where another process's sync of the base,
    /// which moves the view with it, comes between its two reads, the sides are read as the worktree's files are, never silently as the base's. Red
    /// where the manifest read before the move is held against the view read after it, and the base's files are taken.
    /// </summary>
    [Fact]
    public async Task AComparisonOfAnAgentsFile_ReadsItsViewWithTheBaseItStandsOn_WhereTheBaseMovesBetweenTheTwo()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        Graph.WriteIn(w, "b.toy", "class B\ncall A\n");
        await graph.SyncViewAsync("w", w);
        graph.Write("a.toy", "class A\nclass Moved\n");
        var request = graph.Request("w", w);
        var other = graph.Service;
        var asked = new List<string[]>();
        var resolver = Substitute.For<ICodeGraphResolver>();
        resolver.Language.Returns("toy");
        resolver.Languages.Returns(["toy"]);
        resolver.Reads.Returns([]);
        resolver.UnitsOfAsync(Arg.Any<CodeGraphTree>(), Arg.Any<Func<string, FileExtract?>>(), Arg.Any<IReadOnlySet<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            asked.Add([.. call.Arg<CodeGraphTree>().Entries.Keys.Order(StringComparer.Ordinal)]);
            return Task.FromResult<Func<string, CodeGraphUnits>>(_ => CodeGraphUnits.Alone);
        });
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var moves = 0;

        // Each time the comparison comes from the manifest to the view's record, the base moves and the view with it, once for its settings and once for its units.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == graph.Run.GraphViewFile("w") && moves < 2 && !Environment.StackTrace.Contains(nameof(OrchestrationStore.ReadGraphViewOnItsBase), StringComparison.Ordinal))
            {
                graph.Write("a.toy", $"class A\nclass Moved{++moves}\n");
                Task.Run(() => other.SyncAsync(graph.Request(), TestContext.Current.CancellationToken)).GetAwaiter().GetResult();
            }
        };

        var fresh = graph.WithFiles(files).Resolving(resolver).Service;
        await fresh.CompareAsync(request, [new CodeFileSides("b.toy", CodeFileSide.Nothing, new CodeFileSide.Unread("not asked"))], reach: false, TestContext.Current.CancellationToken);

        Assert.Equal(2, moves);
        Assert.Contains("b.toy", Assert.Single(asked));
    }

    /// <summary>
    /// A read only's name among the graph's syncs under way that its process left behind - it ended without letting go, its
    /// lock let go with it - is taken out by the next sweep, as a sync's is, and that sweep takes out what no record names.
    /// Red where a read names itself nowhere, where its letting go keeps its lock, or where a sweep keeps a name whose lock
    /// no one holds.
    /// </summary>
    [Fact]
    public async Task AReadOnlysNameItsProcessLeft_IsTakenOutByTheNextSweep()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        var read = (await graph.Restarted().ReadOnlyAsync())!;
        var name = Assert.Single(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));

        // The reader's process ends: its lock goes with it, and its name is left where it was.
        read.Dispose();
        File.WriteAllText(name, string.Empty);
        graph.Write("a.toy", "class A\nclass Aye\n");
        await graph.Restarted().SyncPathsAsync("a.toy");

        Assert.False(File.Exists(extract));
        Assert.Empty(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
    }

    /// <summary>
    /// A process that only reads the graph never sweeps it: a read only let go, with no sync of its process among those
    /// under way, leaves an extract no record names for the next sync to end. Red where the last read to end sweeps as the
    /// last sync does - a cost on every query.
    /// </summary>
    [Fact]
    public async Task AProcessThatOnlyReads_SweepsNothing()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "ab", "stray.json");
        Directory.CreateDirectory(Path.GetDirectoryName(stray)!);
        File.WriteAllText(stray, "{}");

        (await graph.Restarted().ReadOnlyAsync())!.Dispose();

        Assert.True(File.Exists(stray));

        await graph.SyncAsync();

        Assert.False(File.Exists(stray));
    }

    /// <summary>
    /// A read only of a run whose graph has no directory answers none and makes nothing for it - no name among its syncs.
    /// Red where the read names itself first, making the graph's directory of a run that has none.
    /// </summary>
    [Fact]
    public async Task AReadOnlyOfARunWithNoGraph_MakesNothingForIt()
    {
        using var graph = await Graph.CreateAsync();

        Assert.Null(await graph.ReadOnlyAsync());
        Assert.False(Directory.Exists(graph.Run.GraphDirectory));
    }

    /// <summary>
    /// A run's first sync seeded from another run's graph writes each extract it takes from that run as every extract is
    /// written - to a temporary name and renamed, so a reader finds it whole or not at all - and reads no file again: never
    /// copied in place, where a reader of this run's graph could find part of one. Red where the seeding copies the file.
    /// </summary>
    [Fact]
    public async Task AFirstSyncSeededFromAnotherRun_WritesEachExtractItTakesWhole()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.ForRun("alpha").SyncAsync();
        var seeded = graph.Extracts();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var written = new ConcurrentQueue<string>();
        graph.ForRun("bravo");
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.CopyFile) && arguments is [_, string to, ..] && to.StartsWith(graph.Run.GraphExtractsDirectory, StringComparison.Ordinal))
            {
                throw new IOException("an extract copied in place may be found part written");
            }

            if (method == nameof(IFileSystem.WriteAtomic) && arguments?[0] is string path && path.StartsWith(graph.Run.GraphExtractsDirectory, StringComparison.Ordinal))
            {
                written.Enqueue(Path.GetFileName(path));
            }
        };
        var reads = graph.Toy.Reads;

        var synced = await graph.WithFiles(files).SyncAsync();

        Assert.Equal("alpha", synced.SeededFrom);
        // Each extract the run it was seeded from holds: of the two files and of the README.md the repository was made with.
        Assert.Equal((0, 3, reads), (synced.Extracted, synced.Reused, graph.Toy.Reads));
        Assert.Equal(seeded, graph.Extracts());
        Assert.Equal(seeded, written.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A run's first sync seeds past an earlier run whose manifest does not read, from the newest that does, and reads
    /// again a file whose extract that run no longer holds.
    /// </summary>
    [Fact]
    public async Task AFirstSync_SeedsPastAManifestThatDoesNotRead_AndReadsWhatTheSeedLacks()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.ForRun("alpha").SyncAsync();
        var lacking = graph.Run.GraphExtractFile(graph.Manifest().Files["src/a.toy"].Extract!);
        graph.Clock.Advance(TimeSpan.FromMinutes(1));
        await graph.ForRun("bravo").SyncAsync();
        File.WriteAllText(graph.Run.GraphManifestFile, "not json");
        File.Delete(lacking);
        var reads = graph.Toy.Reads;

        var synced = await graph.ForRun("mike").SyncAsync();

        Assert.Equal("alpha", synced.SeededFrom);
        Assert.Equal((1, 2, 0), (synced.Extracted, synced.Reused, synced.Removed));
        Assert.Equal(reads + 1, graph.Toy.Reads);
        Assert.Equal(3, graph.Extracts().Count);
    }

    /// <summary>
    /// A run's first sync seeds past an earlier run of which nothing can tell whether it stands - its record does not read
    /// beside a mark of its deletion. Red where that run's refusal ends this run's sync (CodebaseGraphService's Previous).
    /// </summary>
    [Fact]
    public async Task AFirstSync_SeedsPastARunThatCannotBeToldToStand()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.ForRun("alpha").SyncAsync();
        graph.Clock.Advance(TimeSpan.FromMinutes(1));
        await graph.ForRun("bravo").SyncAsync();
        File.WriteAllText(graph.Run.RecordFile, "not a record");
        File.WriteAllText(graph.Run.DeletionMarkFile, "not a mark");

        var synced = await graph.ForRun("mike").SyncAsync();

        Assert.Equal("alpha", synced.SeededFrom);
    }

    /// <summary>
    /// A run's first sync seeds past an earlier run whose manifest this process could not read at all. Red where that
    /// failure ends this run's sync (CodebaseGraphService's read of another run's manifest).
    /// </summary>
    [Fact]
    public async Task AFirstSync_SeedsPastAManifestThisProcessCannotRead()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.ForRun("alpha").SyncAsync();
        graph.Clock.Advance(TimeSpan.FromMinutes(1));
        await graph.ForRun("bravo").SyncAsync();
        var denied = graph.Run.GraphManifestFile;
        var met = 0;
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.ForRun("mike");
        watch.Before = (_, arguments) =>
        {
            if (arguments is [string path, ..] && path == denied)
            {
                met++;
                throw new UnauthorizedAccessException("Access to the path is denied.");
            }
        };

        var synced = await graph.WithFiles(files).SyncAsync();

        Assert.True(met > 0, "the denied manifest was asked for");
        Assert.Equal("alpha", synced.SeededFrom);
    }

    /// <summary>A repository with no commit yet is graphed from its index and files, naming no commit, and dirty.</summary>
    [Fact]
    public async Task ARepositoryWithNoCommit_IsGraphed_NamingNoCommit()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.RunGitAsync("add", "--all");
        await graph.RunGitAsync("update-ref", "-d", "HEAD");

        var synced = await graph.SyncAsync();

        Assert.Null(synced.Commit);
        Assert.Null(graph.Manifest().Head);
        Assert.True(synced.Dirty);
        Assert.Equal(["README.md", "src/a.toy"], graph.Manifest().Files.Keys);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
    }

    /// <summary>
    /// Every credential slot and every place of the tool's own state the layout names - under the worktrees root the run
    /// says, read from the request - is never listed, tracked or not; a directory of that name elsewhere is graphed.
    /// </summary>
    [Fact]
    public async Task EveryCredentialSlotAndStatePath_IsNeverListed_UnderTheWorktreesRootTheRunSays()
    {
        using var graph = await Graph.CreateAsync();
        graph.WorktreesRoot = "build/trees";
        var never = HarnessLayout.SecretSlots.Concat(HarnessLayout.StatePaths(graph.WorktreesRoot)).ToList();

        // The lock and a synced copy's marker are files; every other place is a folder of them.
        string[] files = [$"{HarnessLayout.DirectoryName}/{HarnessLayout.LockFileName}", $"{HarnessLayout.DirectoryName}/{HarnessLayout.SyncedCopyMarkerName}"];

        foreach (var slot in never)
        {
            graph.Write(files.Contains(slot) ? slot : slot + "/inside.toy", "class Never\n");
        }

        graph.Write("worktrees/agent/a.toy", "class Kept\n");
        await graph.CommitAsync();

        foreach (var slot in never.Except(files))
        {
            graph.Write(slot + "/untracked.toy", "class Never\n");
        }

        await graph.SyncAsync();

        Assert.Contains("build/trees", never);
        Assert.All(files, file => Assert.Contains(file, never));
        Assert.Equal(["README.md", "worktrees/agent/a.toy"], graph.Manifest().Files.Keys);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id == "toy:Never");
    }

    /// <summary>A repository inside the tree that git lists whole as untracked is not entered, as a submodule is not.</summary>
    [Fact]
    public async Task AnUntrackedRepositoryInsideTheTree_IsNotEntered()
    {
        using var graph = await Graph.CreateAsync();
        Directory.CreateDirectory(Path.Combine(graph.Tree, "inner"));
        await graph.Harness.InitializeGitRepositoryAsync(Path.Combine(graph.Tree, "inner"), TestContext.Current.CancellationToken);
        graph.Write("inner/x.toy", "class Inner\n");
        graph.Write("src/a.toy", "class A\n");

        var synced = await graph.SyncAsync();

        Assert.Equal(["README.md", "src/a.toy"], graph.Manifest().Files.Keys);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id == "toy:Inner");
        Assert.Empty(synced.Skipped);
    }

    /// <summary>
    /// A path git keeps out of the checkout - marked skip-worktree, as a sparse checkout marks it - is graphed as its file
    /// stands, which git does not look at, and leaves the graph where its file is not there.
    /// </summary>
    [Fact]
    public async Task APathKeptOutOfTheCheckout_IsGraphedAsItsFileStands_AndNotWhereItIsAbsent()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.RunGitAsync("update-index", "--skip-worktree", "src/b.toy");
        graph.Write("src/b.toy", "class B\nclass Changed\n");

        var present = await graph.SyncAsync();

        Assert.Equal(1, present.Hashed);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Changed");
        Assert.NotEqual((await graph.RunGitAsync("rev-parse", ":src/b.toy")).Trim(), graph.Manifest().Files["src/b.toy"].Blob);

        File.Delete(Path.Combine(graph.Tree, "src", "b.toy"));
        var absent = await graph.SyncAsync();

        Assert.Equal(["README.md", "src/a.toy"], graph.Manifest().Files.Keys);
        Assert.Equal(1, absent.Removed);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id == "toy:B");
    }

    /// <summary>The shape's patterns compare names as the machine's file system does: without regard to case where it does, and with it where it does not.</summary>
    [Theory]
    [InlineData(StringComparison.OrdinalIgnoreCase)]
    [InlineData(StringComparison.Ordinal)]
    public async Task TheShapesPatterns_CompareNames_AsTheMachinesFileSystemDoes(StringComparison comparison)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        var platform = Substitute.For<IHostPlatform>();
        platform.PathComparison.Returns(comparison);

        await graph.WithPlatform(platform).Shaped(CodebaseGraphShape.Of(["SRC/**"], null, null, null, null, null)).SyncAsync();

        string[] graphed = comparison == StringComparison.OrdinalIgnoreCase ? ["src/a.toy"] : [];
        Assert.Equal(graphed, graph.Manifest().Files.Keys);
    }

    /// <summary>A file kept unread for its state - binary, claimed by two - keeps the state its content gives it, and a file of any size is read.</summary>
    [Fact]
    public async Task AFilePastAnySize_IsRead_AndItsStateKept()
    {
        using var graph = await Graph.CreateAsync();
        graph.WriteBytes("bin.toy", [.. Enumerable.Repeat((byte)'a', 300), 0]);
        graph.Write("both.amb", new string('e', 300) + "\n");
        graph.Write("big.toy", "class Big\n" + new string('x', 300) + "\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        var again = await graph.Shaped(CodebaseGraphShape.Default).SyncAsync();
        var files = graph.Manifest().Files;

        Assert.Equal((0, 4), (again.Extracted, again.Reused));
        Assert.Equal((CodeFileStates.Binary, CodeFileStates.Ambiguous, CodeFileStates.Parsed), (files["bin.toy"].State, files["both.amb"].State, files["big.toy"].State));
    }

    /// <summary>A content test that fails on a file lists that file unreadable, naming its implementation and claim, and the sync goes on.</summary>
    [Fact]
    public async Task AContentTestThatFails_ListsItsFileUnreadable_AndTheSyncGoesOn()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.chk", "check\n");
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();

        var synced = await graph.Over(graph.Toy, new ListedExtractor(), new MarkdownExtractor(), new CheckingExtractor()).SyncAsync();
        var failed = Assert.Single(synced.Unreadable);

        Assert.Equal(("a.chk", "its implementation 'checking' failed on it in the content test of its claim '.chk': no test of this"), (failed.Path, failed.Why));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
    }

    /// <summary>Memory that runs out as a resolver's reading of the tree is asked ends the sync with it: no file it reads is said to be untold.</summary>
    [Fact]
    public async Task MemoryThatRunsOutAsAReadingIsAsked_EndsTheSync()
    {
        var reading = new ReadingResolver(new MarkdownExtractor());
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("notes.md", "# Notes\n");
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var before = File.ReadAllBytes(graph.Run.GraphManifestFile);
        graph.Write("notes.md", "# Notes again\n");
        reading.Throws = new OutOfMemoryException();

        await Assert.ThrowsAsync<OutOfMemoryException>(() => graph.SyncAsync());

        Assert.Equal(before, File.ReadAllBytes(graph.Run.GraphManifestFile));
    }

    /// <summary>
    /// A file longer than any object .NET makes, whose implementation makes one object of it, is unreadable with why, and the sync goes
    /// on to every other file: such a tree has a graph. The length is a double's.
    /// </summary>
    [Fact]
    public async Task AFileLongerThanAnyObject_IsUnreadableWithWhy_AndTheSyncGoesOn()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.shr", "short\n");
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        graph.Over(graph.Toy, new ListedExtractor(), new MarkdownExtractor(), new ShortExtractor(testing: false));

        var synced = await graph.WithFiles(new LongFile(graph.Harness.FileSystem, "a.shr", 3_000_000_000)).SyncAsync();
        var file = Assert.Single(synced.Unreadable);

        Assert.Equal(("a.shr", "its implementation 'short' failed on it: it is 3,000,000,000 bytes long, and what was made of it is past the largest object .NET makes"), (file.Path, file.Why));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
    }

    /// <summary>The file of a name said to be of a length it is not.</summary>
    private sealed class LongFile(IFileSystem inner, string name, long length) : PassThroughFileSystem(inner)
    {
        public override FileStanding? StandingOf(string path)
            => base.StandingOf(path) is { } standing ? Path.GetFileName(path) == name ? standing with { Length = length } : standing : null;
    }

    /// <summary>Memory that runs out in any language's implementation ends the sync with it, the graph before standing: its file is never said to be unreadable.</summary>
    /// <param name="testing">Whether it runs out as the content is tested; else as the file is read.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MemoryThatRunsOutInAnImplementation_EndsTheSync_AndTheGraphBeforeStands(bool testing)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        graph.Over(graph.Toy, new ListedExtractor(), new MarkdownExtractor(), new ShortExtractor(testing));
        await graph.SyncAsync();
        var before = File.ReadAllBytes(graph.Run.GraphManifestFile);
        graph.Write("a.shr", "short\n");
        await graph.CommitAsync();

        await Assert.ThrowsAsync<OutOfMemoryException>(() => graph.SyncAsync());

        Assert.Equal(before, File.ReadAllBytes(graph.Run.GraphManifestFile));
    }

    /// <summary>
    /// Two files of one content whose paths' digests begin with the same eight characters keep two extracts, each named by
    /// its path's whole digest, so neither file's extract is the other's. Red with the path's part of an extract's name cut
    /// to eight characters ([..8]).
    /// </summary>
    [Fact]
    public async Task CollidingShortDigests_KeepTwoExtracts()
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        (string First, string Second)? colliding = null;

        for (var at = 0; colliding is null; at++)
        {
            var path = $"c/{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}.toy";

            if (!seen.TryAdd(FileContentHash.OfText(path)[..8], path))
            {
                colliding = (seen[FileContentHash.OfText(path)[..8]], path);
            }
        }

        var (first, second) = colliding.Value;
        using var graph = await Graph.CreateAsync();
        graph.Write(first, "same\n");
        graph.Write(second, "same\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var files = graph.Manifest().Files;

        Assert.NotEqual(files[first].Extract, files[second].Extract);
        Assert.Equal(CodeGraphIds.ExtractName(files[first].Blob!, first, "toy", graph.Toy.Version), files[first].Extract);
        Assert.Equal(3, graph.Extracts().Count);
        Assert.Equal(FileContentHash.OfText(first)[..8], FileContentHash.OfText(second)[..8]);
    }

    /// <summary>
    /// What the graph does not hold of a file whose reader could not bind it is every place it could not, however many -
    /// how many, then each by its line and why, in the file's order - never the first alone. Red with the first mark alone
    /// said (First()).
    /// </summary>
    [Fact]
    public async Task EveryDynamicMark_IsListed()
    {
        const int Marks = 300;
        using var graph = await Graph.CreateAsync();
        graph.Write("calls.dyn", string.Concat(Enumerable.Range(1, Marks).Select(at => $"dyn{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}\nplain\n")));
        await graph.CommitAsync();
        await graph.Over(graph.Toy, new ListedExtractor(), new DynamicExtractor()).SyncAsync();
        var queries = new CodebaseGraphQueries((await graph.ReadOnlyAsync())!);

        var unread = queries.Unread("calls.dyn");

        Assert.Equal(
            [$"{Marks} place(s) the graph cannot bind:", .. Enumerable.Range(1, Marks).Select(at => $"line {((at * 2) - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)}: a call through dyn{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}")],
            unread);
    }

    /// <summary>
    /// Where two implementations claim one extension, the one whose content test finds its marker claims the file, wherever
    /// in its text the marker stands - past its first eight thousand characters too - and a file neither marks is listed
    /// ambiguous. Red with the probe cut at the text's first characters (ProbeCharacters), which hold neither marker.
    /// </summary>
    [Fact]
    public async Task AClaimMarkerPastEightThousandCharacters_Claims()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("far.mk", new string('x', 9000) + "\n@late\n");
        graph.Write("none.mk", new string('x', 9000) + "\n");
        await graph.CommitAsync();

        await graph.Over(graph.Toy, new ListedExtractor(), new MarkedExtractor("early", "@early"), new MarkedExtractor("late", "@late")).SyncAsync();
        var files = graph.Manifest().Files;

        Assert.Equal("late", files["far.mk"].Language);
        Assert.NotEqual(CodeFileStates.Ambiguous, files["far.mk"].State);
        Assert.Equal(CodeFileStates.Ambiguous, files["none.mk"].State);
    }

    /// <summary>A file whose name is not UTF-8, listed by the index and by status alike, is said once, unreadable, with why.</summary>
    [Fact]
    public async Task AFileWhoseNameIsNotUtf8_IsSaidOnce_AsUnreadable()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a file named in no UTF-8 is made through Linux's file system alone.");

        using var graph = await Graph.CreateAsync();
        Shell(graph, "printf 'class A\\n' > \"$(printf 'caf\\351.toy')\"");
        await graph.CommitAsync();
        Shell(graph, "printf 'class B\\n' >> \"$(printf 'caf\\351.toy')\"");

        var synced = await graph.SyncAsync();
        var unreadable = Assert.Single(synced.Unreadable);

        Assert.Equal("its name is not UTF-8, and this tool opens a file only by a UTF-8 name", unreadable.Why);
        Assert.Equal(["README.md"], graph.Manifest().Files.Keys);

        static void Shell(Graph graph, string command)
        {
            using var shell = Process.Start(new ProcessStartInfo("sh", ["-c", command]) { WorkingDirectory = graph.Tree })!;
            shell.WaitForExit();
            Assert.Equal(0, shell.ExitCode);
        }
    }

    /// <summary>
    /// An agent's view is held against the base - synced first where the run has none - as the overlay of each file its
    /// worktree holds otherwise and each of the base's it does not hold: no file is read whose extract the base made, and a
    /// sync of a worktree that did not change reads none; the base keeps what the worktree deleted, and the view's link
    /// holds the worktree's files alone.
    /// </summary>
    [Fact]
    public async Task AnAgentsView_HoldsWhatItsWorktreeHoldsOtherwise_AndReadsNoFileTheBaseRead()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("c.toy", "class C\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\nclass Bee\n");
        Graph.WriteIn(worktree, "d.toy", "class D\ncall A\n");
        File.Delete(Path.Combine(worktree, "c.toy"));

        var synced = await graph.SyncViewAsync("w", worktree);
        var view = graph.View("w");
        var again = await graph.SyncViewAsync("w", worktree);
        var read = (await graph.CheckAsync("w", worktree, "d.toy")).Read;

        // The repository's README is the base's, and the view's alike.
        Assert.Equal(("w", 4, 2, 2), (synced.View, synced.Files, synced.Extracted, synced.Reused));

        // Linked again from the base's link: d's call alone is found - b's new name is named by no reference.
        Assert.Equal(1, synced.Resolved);
        Assert.Equal(5, graph.Toy.Reads);
        Assert.Equal((graph.Manifest().Digest, worktree, "w"), (view.Base, view.Tree, view.Agent));
        Assert.Equal(graph.Manifest().Digest, synced.Base);
        Assert.Equal(["b.toy", "d.toy"], view.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["c.toy"], view.Deleted);
        Assert.Contains("c.toy", graph.Manifest().Files.Keys);
        Assert.Equal((0, 4), (again.Extracted, again.Reused));
        Assert.Equal(5, graph.Toy.Reads);
        Assert.Contains(read.Symbols.Edges, edge => edge is { From: "toy:D", To: "toy:A" });
        Assert.Contains(read.Symbols.Nodes, node => node.Id == "toy:Bee");
        Assert.DoesNotContain(read.Symbols.Nodes, node => node.Id == "toy:C");
        Assert.Equal(["base", "w", "w", "w"], graph.SyncLines().Select(line => (string)System.Text.Json.Nodes.JsonNode.Parse(line)!["view"]!));
    }

    /// <summary>
    /// A view is held against a base that moved without a file read: each file of its worktree the new base holds alike
    /// leaves its overlay, each the base changed and the worktree did not joins it with its earlier extract, which the sweep
    /// keeps - and the next sync of the view, in this process or one begun again, reads no file whose extract exists.
    /// </summary>
    [Fact]
    public async Task AViewIsHeldAgainstABaseThatMoved_AndReadsNoFileWhoseExtractExists()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\nclass Bee\n");
        await graph.SyncViewAsync("w", worktree);
        var before = graph.Manifest();

        graph.Write("b.toy", "class B\nclass Bee\n");
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("e.toy", "class E\n");
        var moved = await graph.SyncAsync();
        var view = graph.View("w");

        Assert.Equal(3, moved.Extracted);
        Assert.Equal(6, graph.Toy.Reads);
        Assert.NotEqual(before.Digest, view.Base);
        Assert.Equal(graph.Manifest().Digest, view.Base);
        Assert.Equal(["a.toy"], view.Files.Keys);
        Assert.Equal(before.Files["a.toy"], view.Files["a.toy"]);
        Assert.Equal(["e.toy"], view.Deleted);
        Assert.True(File.Exists(graph.Run.GraphExtractFile(view.Files["a.toy"].Extract!)));

        var synced = await graph.SyncViewAsync("w", worktree);
        var restarted = await graph.Restarted().SyncViewAsync("w", worktree);

        Assert.Equal((0, 3), (synced.Extracted, synced.Reused));
        Assert.Equal((0, 3), (restarted.Extracted, restarted.Reused));
        Assert.Equal(6, graph.Toy.Reads);
        Assert.Equal(view.Base, graph.View("w").Base);
        Assert.Equal(["a.toy"], graph.View("w").Files.Keys);
    }

    /// <summary>
    /// Syncs of one view wait for each other by its gate, and syncs of different views and of the base run side by side -
    /// each listing held open long enough for another to begin - each view on one snapshot of the base: a base that moved
    /// among them leaves every view held against the manifest it wrote, whatever their order.
    /// </summary>
    [Fact]
    public async Task SyncsOfOneView_WaitForEachOther_AndOfDifferentViews_RunSideBySide()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var one = await graph.WorktreeAsync("one");
        var two = await graph.WorktreeAsync("two");
        Graph.WriteIn(one, "b.toy", "class B\n");
        Graph.WriteIn(two, "c.toy", "class C\n");
        await graph.SyncAsync();
        graph.Write("a.toy", "class A\ncall B\n");

        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var gate = new object();
        var listing = new Dictionary<string, int>(StringComparer.Ordinal);
        var mostOfOne = 0;
        var most = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var tree = call.ArgAt<string>(0);

            lock (gate)
            {
                listing[tree] = listing.GetValueOrDefault(tree) + 1;
                mostOfOne = Math.Max(mostOfOne, listing[tree]);
                most = Math.Max(most, listing.Values.Sum());

                if (listing.GetValueOrDefault(one) > 0 && listing.GetValueOrDefault(two) > 0)
                {
                    both.TrySetResult();
                }
            }

            // Each view's first listing is held until the other view's goes on beside it, however late that begins.
            if (tree == one || tree == two)
            {
                await Task.WhenAny(both.Task, Task.Delay(TestBound.Hang.Span, call.ArgAt<CancellationToken>(1)));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), call.ArgAt<CancellationToken>(1));
            return await real.ListWorkingFilesAsync(tree, call.ArgAt<CancellationToken>(1));
        });

        // A whole listing begins with its working files, and ends with its index.
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var indexed = await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));

            lock (gate)
            {
                listing[call.ArgAt<string>(0)]--;
            }

            return indexed;
        });

        graph.WithGit(git);
        await Task.WhenAll(graph.SyncViewAsync("one", one), graph.SyncViewAsync("one", one), graph.SyncViewAsync("two", two), graph.SyncViewAsync("two", two), graph.SyncAsync());

        Assert.Equal(1, mostOfOne);
        Assert.True(most > 1, $"at most {most} listing(s) at once");
        Assert.All(new[] { "one", "two" }, agent => Assert.Equal(graph.Manifest().Digest, graph.View(agent).Base));
        Assert.Equal(["a.toy", "b.toy"], graph.View("one").Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["a.toy", "c.toy"], graph.View("two").Files.Keys.Order(StringComparer.Ordinal));
        Assert.All(new[] { "one", "two" }, agent => Assert.Empty(graph.View(agent).Deleted));
    }

    /// <summary>
    /// A base synced by paths asks git of those paths alone: each changed one read again, each gone one taken out, a path git
    /// holds nothing of counted and left - and a file it was not given kept as the graph had it, though it changed; a view
    /// held against the base after. A run with no graph is not brought up to date: nothing is made.
    /// </summary>
    [Fact]
    public async Task ABaseSyncedByPaths_TakesThosePathsAlone()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("c.toy", "class C\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");

        Assert.Null(await graph.SyncPathsAsync("a.toy"));
        Assert.False(File.Exists(graph.Run.GraphManifestFile));

        await graph.SyncViewAsync("w", worktree);
        var b = graph.Manifest().Files["b.toy"];
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\nclass Bee\n");
        graph.Write("e.toy", "class E\n");
        File.Delete(Path.Combine(graph.Tree, "c.toy"));

        var synced = (await graph.SyncPathsAsync("a.toy", "c.toy", "e.toy", "gone.toy"))!;

        Assert.Equal((4, 2, 1, 2), (synced.Listed, synced.Extracted, synced.Removed, synced.Hashed));
        Assert.Equal(5, graph.Toy.Reads);
        Assert.Equal(["README.md", "a.toy", "b.toy", "e.toy"], graph.Manifest().Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(b, graph.Manifest().Files["b.toy"]);
        Assert.True(graph.Manifest().Dirty);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:B" });
        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
        Assert.Equal(["a.toy", "c.toy"], graph.View("w").Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["e.toy"], graph.View("w").Deleted);
    }

    /// <summary>
    /// A sync by paths writes what it changed of the manifest alone: a line of its journal naming each entry it put in or
    /// replaced and each path it took out, the record left as the whole sync before it wrote it. The manifest read back -
    /// the record with its journal - is the one a whole sync of the same tree makes, entry for entry and digest for digest,
    /// and so are the sync's answers; and the whole sync writes the record whole and clears the journal. The lookups it
    /// writes over the ones before hold the very link a whole link of the tree makes.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_WritesWhatItChangedAsALineOfTheManifestsJournal_AndAWholeSyncFindsTheSameManifest()
    {
        using var graph = await Graph.CreateAsync();

        for (var at = 0; at < 8; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var record = File.ReadAllBytes(graph.Run.GraphManifestFile);
        Assert.False(File.Exists(graph.Run.GraphJournalFile));
        graph.Write("f0.toy", "class F0\ncall F1\n");
        graph.Write("new.toy", "class New\n");
        File.Delete(Path.Combine(graph.Tree, "f7.toy"));

        var synced = (await graph.SyncPathsAsync("f0.toy", "new.toy", "f7.toy"))!;

        var change = JsonSerializer.Deserialize<CodeGraphManifestChange>(Assert.Single(File.ReadAllLines(graph.Run.GraphJournalFile)), JsonStateFile.LineOptions)!;
        var journaled = graph.Manifest();

        Assert.Equal(record, File.ReadAllBytes(graph.Run.GraphManifestFile));
        Assert.Equal(["f0.toy", "new.toy"], change.Put.Keys);
        Assert.Equal(["f7.toy"], change.Removed);
        Assert.Equal((change.Journal, change.Digest, 4), (journaled.Journal, journaled.Digest, change.Units));
        Assert.Equal(CodeGraphManifest.DigestOf(journaled.Extractors, journaled.Files), journaled.Digest);
        Assert.Equal(journaled.Digest, graph.Symbols().Graph);
        var byPaths = JsonSerializer.Serialize(graph.Symbols(), JsonStateFile.LineOptions);

        var whole = await graph.Restarted().SyncAsync();

        Assert.Equal(journaled.Digest, graph.Manifest().Digest);
        Assert.Equal(JsonSerializer.Serialize(journaled.Files, JsonStateFile.LineOptions), JsonSerializer.Serialize(graph.Manifest().Files, JsonStateFile.LineOptions));
        Assert.Equal((synced.Files, synced.Nodes, synced.Edges), (whole.Files, whole.Nodes, whole.Edges));
        Assert.Equal((0, 0), (whole.Extracted, whole.Removed));
        Assert.False(File.Exists(graph.Run.GraphJournalFile));

        var rebuilt = await graph.Restarted().SyncAsync(rebuild: true);

        Assert.Equal((synced.Nodes, synced.Edges), (rebuilt.Nodes, rebuilt.Edges));
        Assert.Equal(byPaths, JsonSerializer.Serialize(graph.Symbols(), JsonStateFile.LineOptions));
    }

    /// <summary>
    /// A sync by paths of one file changed takes as many steps in a tree of thirty files as in one of sixty and ninety - after a
    /// sync by paths of it, so what a first such sync makes once is made: it reads, links, settles, binds, tells and writes what
    /// its change moved, never a look at every file of the tree - with no resolver, and with one told the change, which answers
    /// the file of it alone, its own pass counted. Red where it links every file again, makes the settings of every file, looks
    /// at every entry for its settings, writes the link result whole or makes it to say what it holds, tells a resolver no
    /// change, asks it of every file or finds which files it binds by a look at every entry, or where the resolver's own pass
    /// looks at every file it holds. Each search of an ordered list is one step (<see cref="DssHarness.Core.Work.Operation"/>), for
    /// its steps down grow by one as the list doubles.
    /// </summary>
    /// <param name="resolving">Whether the toy language's resolver binds the tree.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASyncByPaths_TakesAsManyStepsWhateverTheTreeHolds(bool resolving)
    {
        var measured = new List<long>();

        foreach (var size in new[] { 30, 60, 90 })
        {
            using var graph = await Graph.CreateAsync();

            if (resolving)
            {
                graph.Resolving(new ToyResolver([]));
            }

            for (var at = 0; at < size; at++)
            {
                graph.Write($"src/f{at}.toy", $"class F{at}\ndef run\nuse F{(at + 1) % size}\n");
            }

            await graph.CommitAsync();
            await graph.SyncAsync();
            graph.Write("src/f0.toy", "class F0\ndef run\nuse F1\ndef more\n");
            Assert.NotNull(await graph.SyncPathsAsync("src/f0.toy"));
            graph.Write("src/f0.toy", "class F0\ndef run\nuse F1\ndef again\n");
            CodebaseGraphSynced? synced = null;
            measured.Add(await DssHarness.Core.Work.CountedAsync(async () => synced = await graph.SyncPathsAsync("src/f0.toy"), operations: true));

            Assert.Equal(1, synced!.Extracted);
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// Two processes syncing one run's base by paths follow each other: the second's line of the manifest's journal is made
    /// from the manifest on disk as it writes, under the journal's section - its changes made again over what the first
    /// wrote after it found the manifest as it left it - never from the manifest it read, so the manifest never holds a line
    /// that follows another and is never built again for it. It holds both syncs' changes, the second is answered the base
    /// as it stands - its line counting the path given it that the records cannot name among what it could not read - and
    /// links the base over it, writing that manifest's link result; its next sync by paths
    /// follows that manifest by the path it takes; and its whole sync then finds the same manifest, reading no file again,
    /// and links both changes. The processes hold their own stores, as two processes do, and the tree holds more files than
    /// the three lines change, so each is kept as a line of the journal (<see cref="JournalLines.Takes"/>).
    /// </summary>
    [Fact]
    public async Task TwoProcessesSyncingOneBaseByPaths_FollowEachOther_AndTheManifestHoldsBothChanges()
    {
        using var graph = await Graph.CreateAsync();

        for (var at = 0; at < 8; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        await graph.WithFiles(files).SyncAsync();
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        var before = graph.Manifest();
        graph.Write("f0.toy", "class F0\ncall F1\n");
        graph.Write("f1.toy", "class F1\nclass Fee\n");
        var armed = 1;
        CodebaseGraphSynced? theirs = null;

        // This process finds the manifest as it left it, and syncs f0; while it reads that file another process syncs f1.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "f0.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                theirs = other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };
        var synced = (await first.SyncPathsAsync(graph.Request(), ["f0.toy", @"..\x.toy"], TestContext.Current.CancellationToken))!;

        var manifest = graph.Manifest();

        Assert.Equal(0, armed);
        Assert.Equal((1, 1), (theirs!.Extracted, synced.Extracted));
        Assert.Equal(1, graph.Store.ReadGraphSyncs(graph.Run)[^1].Unreadable);
        Assert.NotEqual(before.Files["f0.toy"].Blob, manifest.Files["f0.toy"].Blob);
        Assert.NotEqual(before.Files["f1.toy"].Blob, manifest.Files["f1.toy"].Blob);
        Assert.Equal(CodeGraphManifest.DigestOf(manifest.Extractors, manifest.Files), manifest.Digest);
        Assert.Equal(manifest.Digest, synced.Base);
        Assert.NotEqual(theirs!.Base, manifest.Digest);
        Assert.Equal(manifest.Digest, graph.Symbols().Graph);
        Assert.Equal(2, File.ReadAllLines(graph.Run.GraphJournalFile).Length);

        graph.Write("f2.toy", "class F2\nclass Two\n");
        var next = (await first.SyncPathsAsync(graph.Request(), ["f2.toy"], TestContext.Current.CancellationToken))!;

        Assert.Equal((1, graph.Manifest().Digest), (next.Extracted, next.Base));
        Assert.Equal(3, File.ReadAllLines(graph.Run.GraphJournalFile).Length);

        var reads = graph.Toy.Reads;
        graph.Clock.Advance(TimeSpan.FromSeconds(1));
        var whole = await first.SyncAsync(graph.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(next.Base, graph.Manifest().Digest);
        Assert.Equal((0, reads), (whole.Extracted, graph.Toy.Reads));
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:F0", To: "toy:F1" });
    }

    /// <summary>
    /// A sync by paths answers what its tree counts - the files each implementation read and the nodes they hold, the edges of
    /// each kind, each file it holds no declaration of, how many it could not read - as a whole sync of the same tree answers
    /// them in a process that holds none of it, though it counts them by the paths it changed alone: a file come of a
    /// language the tree held none of, one gone, one become unreadable, one become binary and one that declares again. Red
    /// where what is carried from sync to sync misses a change.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_CountsItsTreeByWhatItChanged_AsAWholeSyncOfTheSameTreeCountsIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\ncall B\n");
        graph.Write("src/b.toy", "class B\ncall A\n");
        graph.Write("src/c.toy", "class C\n");
        graph.Write("src/d.toy", "class D\n");
        graph.WriteBytes("src/e.toy", [0x89, 0x50, 0x00, 0x47]);
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Write("docs/notes.md", "# Notes\n");
        File.Delete(Path.Combine(graph.Tree, "src", "c.toy"));
        graph.Write("src/d.toy", "boom\n");
        graph.WriteBytes("src/b.toy", [0x00, 0x01, 0x02]);
        graph.Write("src/e.toy", "class E\ncall A\n");

        var byPaths = (await graph.SyncPathsAsync("docs/notes.md", "src/c.toy", "src/d.toy", "src/b.toy", "src/e.toy"))!;
        var whole = await graph.Restarted().SyncAsync();

        Assert.Equal(Counts(whole), Counts(byPaths));
        Assert.Equal([("src/b.toy", CodeFileStates.Binary), ("src/d.toy", CodeFileStates.Unreadable)], byPaths.Skipped.Select(file => (file.Path, file.State)));
        Assert.Equal([1, 1], graph.Store.ReadGraphSyncs(graph.Run).TakeLast(2).Select(line => line.Unreadable));
        Assert.Contains(byPaths.Languages, language => language is { Language: "markdown", Files: 2 });

        static string[] Counts(CodebaseGraphSynced synced)
            => [.. synced.Languages.Select(language => $"{language.Language}: {language.Files} files, {language.Nodes} nodes"),
                .. (synced.EdgeKinds ?? []).Select(kind => $"{kind.Kind}: {kind.Count}"),
                .. synced.Skipped.Select(file => $"{file.Path}: {file.State}, {file.Why}"),
                $"{synced.Files} files, {synced.Nodes} nodes, {synced.Edges} edges"];
    }

    /// <summary>
    /// A sync by paths links its tree as a whole sync of the same tree links it, made again from nothing in a process that
    /// holds none of it: the link its lookups hold - each symbol, edge, sign and name outside the tree - is the whole sync's,
    /// line for line, though it linked the paths it changed alone: a file whose calls now reach another, one added calling
    /// one taken out and one kept, one taken out, and one become unreadable. Red where a link made again per change misses
    /// what a whole link finds.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_WritesTheLinkAWholeSyncOfTheSameTreeWrites()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\ncall B\n");
        graph.Write("src/b.toy", "class B\n");
        graph.Write("src/c.toy", "class C\ncall A\n");
        graph.Write("src/d.toy", "class D\ncall C\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Write("src/b.toy", "class B\ncall A\n");
        graph.Write("src/e.toy", "class E\ncall C\ncall A\n");
        File.Delete(Path.Combine(graph.Tree, "src", "c.toy"));
        graph.Write("src/d.toy", "boom\n");

        await graph.SyncPathsAsync("src/b.toy", "src/e.toy", "src/c.toy", "src/d.toy");
        var byPaths = Lines(graph.Symbols());
        File.Delete(graph.LookupsFile);
        await graph.Restarted().SyncAsync(rebuild: true);

        Assert.Equal(Lines(graph.Symbols()), byPaths);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:B", To: "toy:A" });
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:E", To: "toy:A" });

        static string Lines(CodeGraphSymbolsFile symbols) => JsonSerializer.Serialize(symbols, JsonStateFile.LineOptions);
    }

    /// <summary>
    /// A sync whose changes are made again over a manifest another process's sync wrote while it read links the base over
    /// the manifest it wrote - the other's change with its own, the other's file linked from the extract that manifest
    /// names - and writes the link result of that manifest, so the link result never stands behind the manifest; it is
    /// answered so, and holds the base so, linked: its next sync by paths follows it, reading the file it was given alone.
    /// Red where a sync made over another process's manifest leaves its link and its link result to the next sync.
    /// </summary>
    [Fact]
    public async Task ASyncMadeOverAManifestAnotherProcessWroteWhileItRead_LinksOverThatManifest_AndWritesItsLinkResult()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);

        for (var at = 0; at < 4; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        graph.Write("f0.toy", "class F0\ncall F1\n");
        graph.Write("f1.toy", "class F1\nclass Fee\n");

        // While this process reads f0, another process syncs f1.
        var armed = 1;
        watch.After = (method, args) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && args?[0] is string path && Path.GetFileName(path) == "f0.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                _ = other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        var synced = (await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken))!;

        var manifest = graph.Manifest();
        var symbols = graph.Symbols();
        Assert.Equal(0, armed);
        Assert.Equal((manifest.Digest, manifest.Digest), (synced.Base, symbols.Graph));
        Assert.Contains(symbols.Nodes, node => node.Id == "toy:Fee");
        Assert.Contains(symbols.Edges, edge => edge is { From: "toy:F0", To: "toy:F1" });
        Assert.Equal((symbols.Nodes.Count, symbols.Edges.Count), (synced.Nodes, synced.Edges));

        var reads = graph.Toy.Reads;
        graph.Write("f2.toy", "class F2\nclass Fie\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f2.toy"], TestContext.Current.CancellationToken);

        Assert.Equal(reads + 1, graph.Toy.Reads);
        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Fie");
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Fee");
    }

    /// <summary>
    /// A base's first sync, linked as its lookups are written, while another process writes a newer manifest: its record is not written over that one's, what it
    /// wrote answers for the tree it read, and its next sync follows the other's change with its own. Red where such a sync ends with neither a link nor lookups.
    /// </summary>
    [Fact]
    public async Task ABaseLinkedAsItsLookupsAreWritten_WhileAnotherProcessWritesANewerManifest_IsAnsweredAsItRead_AndItsNextSyncFollowsTheOther()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        graph.Write("f0.toy", "class F0\ncall F1\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;

        // While this process puts its lookups in place, its manifest written, another syncs a change of f1.
        var armed = 1;
        watch.After = (method, args) =>
        {
            if (method == nameof(IFileSystem.WriteAtomic) && args?[0] is string path && Path.GetDirectoryName(path) == graph.Run.GraphLookupsDirectory && path.EndsWith(".bin", StringComparison.Ordinal) && Interlocked.Exchange(ref armed, 0) == 1)
            {
                graph.Write("f1.toy", "class F1\nclass Fee\n");
                _ = other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        var synced = await first.SyncAsync(graph.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(0, armed);
        Assert.NotEqual(graph.Manifest().Digest, synced.Base);
        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Fee");

        // Its own answers: a node each file and the two classes, the call between them, as it read them, and nothing of the other's.
        Assert.Equal((2, 1), (synced.Nodes - synced.Files, synced.Edges - synced.EdgeKinds.Single(kind => kind.Kind == CodeEdgeKinds.Contains).Count));

        graph.Write("f0.toy", "class F0\ncall F1\ncall Fee\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);

        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:F0", To: "toy:F1" });
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:F0", To: "toy:Fee" });
    }

    /// <summary>
    /// A sync by a change, linked from the lookups, that another process's newer manifest has link again when those lookups do not read any more: the tree is
    /// linked whole, and the sync says the references that link found, every one of the tree. Red where it says the few the link it let go of found.
    /// </summary>
    [Fact]
    public async Task ASyncLinkedAgainWhole_OverANewerManifest_SaysTheReferencesThatLinkFound_NotThoseOfTheOneItLetGoOf()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\ncall F1\n");

        // More declared in one file than a block of the lookups holds, so a change of it reads blocks the change of the other does not.
        graph.Write("f1.toy", "class F1\n" + string.Concat(Enumerable.Range(0, 2_000).Select(at => $"class Other{at:D4}\n")));
        graph.Write("f2.toy", "class F2\ncall F0\ncall F1\n");
        graph.Write("f3.toy", "class F3\ncall F0\ncall F2\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.Service;
        var other = graph.Restarted().Service;
        var before = JsonStateFile.Read<GraphLookupsRecord>(graph.Harness.FileSystem, graph.LookupsFile)!.Files.Select(file => Path.Combine(graph.Run.GraphLookupsDirectory, file.Name)).ToList();
        List<int> found = [];

        // Its link of f0 made, and before its manifest is written: another process syncs f1, and the lookups this one goes from are there no more.
        ((CodebaseGraphService)first).LinkedByMoved = (_, resolved) =>
        {
            found.Add(resolved);

            if (found.Count == 1)
            {
                graph.Write("f1.toy", "class F1\n" + string.Concat(Enumerable.Range(0, 2_000).Select(at => $"class Another{at:D4}\n")));
                other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
                before.ForEach(File.Delete);
            }
        };

        graph.Write("f0.toy", "class F0\ncall F1\ncall F2\n");
        var synced = (await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken))!;

        // One link of the change alone, of the two references of f0; the one after it whole, of those of every file.
        Assert.Equal([2], found);
        Assert.Equal(6, synced.Resolved);
        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:F0", To: "toy:F2" });
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Another0007");
    }

    /// <summary>
    /// Two processes' syncs that go on from one manifest, one of which adds the tree's first file of a language a resolver
    /// reads: whichever writes second, both changes stand, the manifest records the reading, the link result is of it, and
    /// the next process's sync of the tree as it is links nothing. Red where two manifests are read alike only where they
    /// record the same readings - the second sync then writes the first one's change away, in silence - or where the one made
    /// over the other drops a reading.
    /// </summary>
    [Theory]
    [InlineData("a.toy", "notes.md")]
    [InlineData("notes.md", "a.toy")]
    public async Task TwoProcessesSyncs_OneOfTheTreesFirstFileOfALanguage_BothStand(string before, string after)
    {
        var reading = new ReadingResolver(new CountingReader(new ToyExtractor())) { Reads = ["toy"] };
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        graph.Write("notes.md", "# Notes\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var second = graph.Service;
        var first = graph.WithFiles(graph.Harness.FileSystem).Service;

        Assert.Empty(graph.Manifest().Readings!);

        graph.Write("a.toy", "class A\n");
        graph.Write("notes.md", "# Notes\n\n## More\n");

        // While the second process reads its file, the first syncs its own, from the manifest both know.
        var armed = 1;
        watch.After = (method, args) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && args?[0] is string path && Path.GetFileName(path) == after && Interlocked.Exchange(ref armed, 0) == 1)
            {
                _ = first.SyncPathsAsync(graph.Request(), [before], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        _ = await second.SyncPathsAsync(graph.Request(), [after], TestContext.Current.CancellationToken);

        var manifest = graph.Manifest();
        var symbols = graph.Symbols();
        Assert.Equal(0, armed);
        Assert.Equal(["README.md", "a.toy", "notes.md"], manifest.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([("toy", "one")], manifest.Readings!.Select(held => (held.Key, held.Value)));
        Assert.Equal(manifest.Digest, symbols.Graph);
        Assert.Contains(symbols.Nodes, node => node.Id == "toy:A");
        Assert.Contains(symbols.Nodes, node => node.Id.EndsWith("More", StringComparison.OrdinalIgnoreCase));

        var bound = reading.Bound;
        await graph.Restarted().SyncAsync();

        Assert.Equal((bound, manifest.Digest), (reading.Bound, graph.Manifest().Digest));
    }

    /// <summary>
    /// A manifest of this schema that records no reading, as a build before they were recorded wrote it, does not say how its
    /// files were read: the first sync that takes it on links the tree again, though no file of it changed, and records the
    /// readings; the next links nothing. Red where readings not recorded are taken for the tree's - the old link then stands
    /// whatever reading the tree has now - or where the base linked again records none.
    /// </summary>
    [Fact]
    public async Task AManifestThatRecordsNoReading_IsLinkedAgainOnce_ThenNothing()
    {
        var reading = new ReadingResolver(new CountingReader(new MarkdownExtractor()));
        using var graph = (await Graph.CreateAsync()).Resolving(reading);
        graph.Write("notes.md", "# Notes\n");
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var synced = graph.Manifest();
        File.WriteAllText(graph.Run.GraphManifestFile, JsonSerializer.Serialize(synced with { Readings = null }, JsonStateFile.Options));
        var unrecorded = graph.Manifest();

        Assert.Equal((1, CodeGraphManifest.CurrentSchema, synced.Digest, true), (reading.Bound, unrecorded.Schema, unrecorded.Digest, unrecorded.Readings is null));

        await graph.Restarted().SyncAsync();

        Assert.Equal((2, synced.Digest), (reading.Bound, graph.Manifest().Digest));
        Assert.Equal([("toy", "one")], graph.Manifest().Readings!.Select(held => (held.Key, held.Value)));

        await graph.Restarted().SyncAsync();

        Assert.Equal(2, reading.Bound);
    }

    /// <summary>
    /// A sync that changed nothing, of a process holding the link result it read back of the manifest it follows, made over a
    /// manifest another process's sync wrote while it looked at its file, holds the link result of that manifest: an answer read of the
    /// base after it holds what the other's sync linked. Red where the base keeps the link result it read back of the
    /// manifest the sync began from.
    /// </summary>
    [Fact]
    public async Task ASyncThatChangedNothing_MadeOverAManifestAnotherProcessWrote_HoldsTheLinkResultOfThatManifest()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);

        for (var at = 0; at < 4; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.WithFiles(files).Service;
        _ = await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        graph.Write("f1.toy", "class F1\nclass Fee\n");

        // While this process looks at f0, which git lists as it was - so its extract alone is asked of, never the file -
        // another process syncs f1.
        var extract = Path.GetFileName(graph.Run.GraphExtractFile(graph.Manifest().Files["f0.toy"].Extract!));
        var armed = 1;
        watch.After = (method, args) =>
        {
            if (method == nameof(IFileSystem.FileExists) && args?[0] is string path && Path.GetFileName(path) == extract && Interlocked.Exchange(ref armed, 0) == 1)
            {
                _ = other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        _ = await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);
        using var read = (await first.ReadOnlyAsync(graph.Run, null, null, TestContext.Current.CancellationToken))!;

        Assert.Equal(0, armed);
        Assert.Equal(graph.Manifest().Digest, read.Symbols.Graph);
        Assert.Contains(read.Symbols.Nodes, node => node.Id == "toy:Fee");
    }

    /// <summary>
    /// A path two processes' syncs both changed, which the manifest made over the other's keeps as the other read it - the
    /// file written again after this sync read it, so it stands as the other's - is linked, as the base is linked over
    /// that manifest, from the extract the manifest names: never from what this sync read of the file before. Red where the
    /// link over another process's manifest takes this sync's own read of a path that manifest holds otherwise.
    /// </summary>
    [Fact]
    public async Task APathBothProcessesChanged_IsLinkedOverTheManifestFromTheExtractItKeeps_NeverFromThisSyncsOwnRead()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        graph.Write("f1.toy", "class F1\nclass Bee\n");

        // Once this process has read f1 - its look after the read, which finds the file as it read it - the file is written
        // again and another process syncs it so.
        var looks = 0;
        watch.After = (method, args) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && args?[0] is string path && Path.GetFileName(path) == "f1.toy" && Interlocked.Increment(ref looks) == 2)
            {
                File.WriteAllText(path, "class F1\nclass Fee\nclass Foo\n");
                _ = other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        _ = await first.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken);

        // The other's read is the manifest's, and the link result's.
        var symbols = graph.Symbols();
        Assert.Equal(graph.Manifest().Digest, symbols.Graph);
        Assert.Contains(symbols.Nodes, node => node.Id == "toy:Foo");
        Assert.DoesNotContain(symbols.Nodes, node => node.Id == "toy:Bee");
    }

    /// <summary>
    /// A path two processes' syncs by paths both changed otherwise is the later write's where its file stands as that sync
    /// found it - its size and time, that time older than the record of the process's last whole sync - though the other
    /// process synced it, as it stood a moment, after this sync found the manifest as it left it: the manifest holds the
    /// file as it is. The process's next sync by paths, nothing written between, follows that manifest and goes through.
    /// Red where the service's write holds a file both changed to no whole sync's record, and keeps the other's at every
    /// such path; or where the base this process holds after a write made again alike over the other's is not the
    /// manifest's own map, so its next sync by paths finds no manifest it follows. The tree holds more files than the lines
    /// change, so each write is kept as a line of the journal (<see cref="JournalLines.Takes"/>).
    /// </summary>
    [Fact]
    public async Task APathTwoProcessesSyncedOtherwise_IsTheOneItsFileStandsAs_WhenTheLaterWrites()
    {
        using var graph = await Graph.CreateAsync();

        for (var at = 0; at < 8; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        var file = Path.Combine(graph.Tree, "f0.toy");
        var back = DateTime.UtcNow.AddHours(-1);
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        await graph.WithFiles(files).SyncAsync();
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        const string Mine = "class F0\nclass Mine\n";
        graph.Write("f0.toy", Mine);
        File.SetLastWriteTimeUtc(file, back);
        var armed = 1;
        CodebaseGraphSynced? theirs = null;

        // While this sync is to read f0, another process syncs it as it stood a moment otherwise; then it stands again as this
        // sync found it, dated before this process's whole sync.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "f0.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                File.WriteAllText(file, "class F0\nclass Theirs\nclass Longer\n");
                theirs = other.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
                File.WriteAllText(file, Mine);
                File.SetLastWriteTimeUtc(file, back);
            }
        };

        var synced = (await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken))!;

        var manifest = graph.Manifest();
        var blob = (await graph.RunGitAsync("hash-object", "f0.toy")).Trim();
        Assert.Equal(0, armed);
        Assert.Equal((1, 1), (theirs!.Extracted, synced.Extracted));
        Assert.Equal(blob, manifest.Files["f0.toy"].Blob);
        Assert.Equal(manifest.Digest, synced.Base);
        Assert.Equal(2, File.ReadAllLines(graph.Run.GraphJournalFile).Length);

        graph.Write("f1.toy", "class F1\nclass More\n");
        var next = (await first.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken))!;

        Assert.Equal((1, graph.Manifest().Digest), (next.Extracted, next.Base));
    }

    /// <summary>
    /// A sync by paths whose write finds the base's manifest on disk not reading - a line of its journal takes out a path
    /// the record does not hold - writes it again whole from what it made, and never in silence: its line says the
    /// manifest was written again whole and why, in the read's own words, and a warning tells it; the manifest reads after.
    /// The process holds the base, and meets the manifest not reading at the sync's start: it is never refused for it.
    /// Red where the write takes a manifest on disk that does not read for none, and says nothing, or where a process
    /// holding the base refuses a sync by paths for it.
    /// </summary>
    [Fact]
    public async Task ASyncWhoseWriteFindsTheManifestOnDiskNotReading_WritesItAgainWhole_SayingWhy()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var manifest = graph.Manifest();
        var line = new CodeGraphManifestChange(manifest.Journal!, "19.9.9", manifest.Head, false, DateTimeOffset.UnixEpoch, new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal), ["gone.toy"], manifest.Digest, JournalLines.MadeName());
        File.WriteAllText(graph.Run.GraphJournalFile, JsonSerializer.Serialize(line, JsonStateFile.LineOptions) + "\n");
        var unread = Assert.Throws<HarnessException>(() => graph.Store.ReadGraphManifest(graph.Run)).Cause;
        graph.Write("a.toy", "class A\nclass Aa\n");

        var synced = (await graph.SyncPathsAsync("a.toy"))!;

        Assert.Equal(unread, graph.Store.ReadGraphSyncs(graph.Run)[^1].Rewritten);
        Assert.Equal(synced.Base, graph.Manifest().Digest);
        Assert.False(File.Exists(graph.Run.GraphJournalFile));
        graph.Output.Received(1).Warn(
            "graph",
            $"the codebase graph's manifest of run '{graph.Run.Name}' on disk did not read, and this sync wrote it again whole from what it made: {ReportText.Sentence(unread)} A change another process's sync wrote in it since is taken again by the next sync of its file, or check that looks at it.");
    }

    /// <summary>
    /// A check by a process holding the base, whose manifest on disk does not read, builds the graph again whole first,
    /// saying why in that sync's line, then looks at the file - never answered from what the process held over a manifest
    /// that does not read, which would stay so. Red where a check starts from the base it holds whatever the disk holds. The
    /// manifest that does not read is another writing's - a later build's, as one names a journal of its own anew - for the
    /// holder tells the manifest it left on disk by that name alone, never by reading it.
    /// </summary>
    [Fact]
    public async Task ACheckByAProcessHoldingABaseWhoseManifestDoesNotRead_BuildsItAgainWholeFirst_SayingWhy()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var left = graph.Manifest().Journal!;
        File.WriteAllText(graph.Run.GraphManifestFile, File.ReadAllText(graph.Run.GraphManifestFile)
            .Replace($"\"schema\": {CodeGraphManifest.CurrentSchema}", "\"schema\": 99", StringComparison.Ordinal)
            .Replace($"\"{left}\"", $"\"{JournalLines.MadeName()}\"", StringComparison.Ordinal));
        var unread = Assert.Throws<HarnessException>(() => graph.Store.ReadGraphManifest(graph.Run)).Cause;

        var check = await graph.CheckAsync(null, null, "a.toy");

        var lines = graph.Store.ReadGraphSyncs(graph.Run);
        Assert.Equal(1, check.Checked);
        Assert.Equal(CodeGraphManifest.CurrentSchema, graph.Manifest().Schema);
        Assert.Equal($"its manifest did not read, and a graph is never guessed at: {unread}", lines[^2].Rebuilt);
        Assert.Equal(["a.toy"], lines[^1].Checked);
    }

    /// <summary>
    /// A sync by paths that found the base's manifest standing as this process left it, whose manifest stops reading before
    /// its write - a line of its journal, taking out a path the record does not hold, written while the sync reads the file
    /// it took - writes it again whole from what it made, saying why in its line and a warning; the manifest reads after.
    /// Red where the write takes the manifest it started from for the one on disk, or one that does not read for none.
    /// </summary>
    [Fact]
    public async Task ASyncWhoseManifestStopsReadingAfterItStarted_WritesItAgainWhole_SayingWhy()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.WithFiles(files).SyncAsync();
        var manifest = graph.Manifest();
        var line = new CodeGraphManifestChange(manifest.Journal!, "19.9.9", manifest.Head, false, DateTimeOffset.UnixEpoch, new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal), ["gone.toy"], manifest.Digest, JournalLines.MadeName());
        var bad = JsonSerializer.Serialize(line, JsonStateFile.LineOptions) + "\n";
        File.WriteAllText(graph.Run.GraphJournalFile, bad);
        var unread = Assert.Throws<HarnessException>(() => graph.Store.ReadGraphManifest(graph.Run)).Cause;
        File.Delete(graph.Run.GraphJournalFile);
        var armed = 1;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "a.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                File.WriteAllText(graph.Run.GraphJournalFile, bad);
            }
        };
        graph.Write("a.toy", "class A\nclass Aa\n");

        var synced = (await graph.SyncPathsAsync("a.toy"))!;

        Assert.Equal(0, armed);
        Assert.Equal(unread, graph.Store.ReadGraphSyncs(graph.Run)[^1].Rewritten);
        Assert.Equal(synced.Base, graph.Manifest().Digest);
        Assert.False(File.Exists(graph.Run.GraphJournalFile));
        graph.Output.Received(1).Warn(
            "graph",
            $"the codebase graph's manifest of run '{graph.Run.Name}' on disk did not read, and this sync wrote it again whole from what it made: {ReportText.Sentence(unread)} A change another process's sync wrote in it since is taken again by the next sync of its file, or check that looks at it.");
    }

    /// <summary>
    /// A view's record is written over the base on disk: another process's sync moved the base, and rebased the view's
    /// record, since this process last synced the view, so this process's sync of it writes the record rebased over that
    /// base - the file the worktree holds as the base held it now one the view holds otherwise - never back over the one it
    /// held. Red where a view's record is written over the base it was made on.
    /// </summary>
    [Fact]
    public async Task AViewsRecord_IsWrittenOverTheBaseOnDisk_WhereAnotherProcessMovedIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", worktree);
        var first = graph.Service;
        graph.Write("f0.toy", "class F0\nclass G0\n");
        _ = await graph.WithFiles(graph.Harness.FileSystem).SyncPathsAsync("f0.toy");
        File.WriteAllText(Path.Combine(worktree, "f1.toy"), "class F1\nclass G1\n");

        _ = await first.SyncPathsAsync(graph.Request("w", worktree), ["f1.toy"], TestContext.Current.CancellationToken);

        var view = graph.View("w");
        Assert.Equal(graph.Manifest().Digest, view.Base);
        Assert.Equal(["f0.toy", "f1.toy"], view.Files.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A view held against the base's new manifest after another process's sync moved the base again meanwhile is written
    /// over the base on disk, and that base is kept while this process holds the view on it: the view's next sync by paths
    /// goes through, over that base. Red where the rebase lets go of every base no record it found stands on, so the view
    /// this process holds stands on one it no longer knows.
    /// </summary>
    [Fact]
    public async Task AViewHeldOverABaseAnotherProcessMovedDuringTheRebase_ItsNextSyncByPathsGoesThroughOverIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        await graph.WithFiles(files).SyncAsync();
        await graph.SyncViewAsync("w", worktree);
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        var armed = 1;

        // Once the first's sync of the base wrote the manifest and the views' records with it, and before it holds the views against it under
        // their gates, outside every section, another process's sync moves the base again.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.EnumerateFiles) && arguments?[0] as string == graph.Run.GraphViewsDirectory
                && new System.Diagnostics.StackTrace().ToString().Contains("RebaseViewsAsync", StringComparison.Ordinal) && Interlocked.Exchange(ref armed, 0) == 1)
            {
                _ = other.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };
        graph.Write("f0.toy", "class F0\nclass G0\n");
        graph.Write("f1.toy", "class F1\nclass G1\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);
        Graph.WriteIn(worktree, "f0.toy", "class F0\nclass W0\n");

        var synced = (await first.SyncPathsAsync(graph.Request("w", worktree), ["f0.toy"], TestContext.Current.CancellationToken))!;

        var manifest = graph.Manifest();
        Assert.Equal(0, armed);
        Assert.Equal((await graph.RunGitAsync("hash-object", "f1.toy")).Trim(), manifest.Files["f1.toy"].Blob);
        Assert.Equal((manifest.Digest, manifest.Digest), (synced.Base, graph.View("w").Base));
        Assert.Equal(1, synced.Extracted);
    }

    /// <summary>
    /// A view whose record stands on another base than the manifest a sync of the base followed - one another process's sync
    /// moved the base past without holding the view against it, its views not listed - is held against the new manifest by
    /// every path the two bases hold otherwise, never by the paths that sync changed alone: the worktree's files the bases
    /// moved stay its own. Red where the paths the sync changed are taken for those of a view on any base.
    /// </summary>
    [Fact]
    public async Task AViewOnAnotherBaseThanTheOneASyncFollowed_IsHeldAgainstTheNewOne_ByEveryPathTheBasesHoldOtherwise()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncAsync();
        await graph.SyncViewAsync("w", worktree);
        var own = graph.Manifest().Files["f0.toy"].Blob;
        var first = graph.Service;
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var other = graph.WithFiles(files).Service;
        var armed = 1;

        // The other process's sync of the base lists no view, so it holds none against what it wrote: neither with the manifest nor after.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.EnumerateFiles) && arguments?[0] as string == graph.Run.GraphViewsDirectory)
            {
                Volatile.Write(ref armed, 0);
                throw new IOException("the views could not be listed");
            }
        };
        graph.Write("f0.toy", "class F0\nclass G0\n");
        _ = await other.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);
        var stood = graph.View("w").Base;
        graph.Write("f1.toy", "class F1\nclass G1\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken);

        var view = graph.View("w");
        Assert.Equal(0, armed);
        Assert.NotEqual(stood, graph.Manifest().Digest);
        Assert.Equal(graph.Manifest().Digest, view.Base);
        Assert.Equal(["f0.toy", "f1.toy"], view.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(own, view.Files["f0.toy"].Blob);
    }

    /// <summary>
    /// A view's record is read, to be held against the base's new manifest, where it is written - inside the journal's
    /// section - so another process's sync of the view, which writes its record where that section is free, is never
    /// written over with the older overlay this process read before it: the record holds what that sync found. Red where
    /// the rebase reads the record before it takes the section, and the other's record written between the two is lost.
    /// </summary>
    [Fact]
    public async Task AViewsRecord_IsReadInsideTheSectionItIsHeldAgainstTheBaseIn_SoAnotherProcesssNewerOneIsNeverWrittenOver()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        var files = new AfterRead(graph.Harness.FileSystem, graph.Run.GraphViewFile("w"));
        await graph.WithFiles(files).SyncAsync();
        await graph.SyncViewAsync("w", worktree);
        var first = graph.Service;
        var other = graph.WithFiles(graph.Harness.FileSystem).Service;
        var section = DssHarness.Core.Execution.MachineWideFile.NameFor(TestFiles.Here, graph.Run.GraphJournalFile);
        var waited = false;

        // Another process syncs the view, its worktree's f1 changed, once the first's rebase has read the view's record: at
        // once where the journal's section is free - looked at from a thread of its own, which the first's hold is not - and
        // once the first lets it go otherwise, as a process waiting for it does.
        Graph.WriteIn(worktree, "f1.toy", "class F1\nclass W1\n");
        files.Then = () =>
        {
            if (MachineWideMutex.TryHold(section, "a test as another process") is not { } free)
            {
                waited = true;
                return;
            }

            free.Dispose();
            _ = other.SyncAsync(graph.Request("w", worktree), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        };
        graph.Write("f0.toy", "class F0\nclass G0\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);

        if (waited)
        {
            _ = await other.SyncAsync(graph.Request("w", worktree), TestContext.Current.CancellationToken);
        }

        var view = graph.View("w");
        var blob = (await graph.Harness.RunGitAsync(worktree, ["hash-object", "f1.toy"], TestContext.Current.CancellationToken)).StandardOutput.Trim();
        Assert.Null(files.Then);
        Assert.Equal(graph.Manifest().Digest, view.Base);
        Assert.Equal(blob, view.Files["f1.toy"].Blob);
    }

    /// <summary>
    /// A process holding the base looks at the disk before it uses it: another process's sync wrote the manifest since, so
    /// its check starts from the manifest that sync left - answering the file that sync took as it took it, linked as it
    /// stands - and reads no file that sync took. Red where a process takes what it holds for the graph as it stands, and
    /// answers the file as it held it.
    /// </summary>
    [Fact]
    public async Task AProcessHoldingTheBase_StartsACheckFromWhatAnotherProcessWroteSince()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.Service;
        graph.Write("f0.toy", "class F0\nclass G0\n");
        _ = await graph.WithFiles(graph.Harness.FileSystem).SyncPathsAsync("f0.toy");
        var reads = graph.Toy.Reads;

        var check = await first.CheckAsync(graph.Request(), ["f1.toy"], TestContext.Current.CancellationToken);

        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal(graph.Manifest().Files["f0.toy"].Blob, check.Read.Files["f0.toy"].Blob);
        Assert.Contains(check.Read.Symbols.Nodes, node => node.Id == "toy:G0");
    }

    /// <summary>
    /// A process holding the base follows another process's sync that changed nothing: that sync wrote the manifest's
    /// record whole again, under a journal of a new name, at the digest this process holds - so this process holds the base
    /// as the manifest read again says it, its entries that manifest's own map, and its next sync by paths follows that
    /// manifest and goes through, a line of its journal holding the change. Each process on a store of its own, so a read
    /// of the test moves what neither left. Red where a base read again at the digest it held keeps its own entries beside
    /// the manifest read, which the next sync by paths then follows by no manifest.
    /// </summary>
    [Fact]
    public async Task AProcessHoldingTheBase_FollowsAnotherProcesssSyncThatChangedNothing_AndItsNextSyncByPathsGoesThrough()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("f0.toy", "class F0\n");
        graph.Write("f1.toy", "class F1\n");
        await graph.CommitAsync();
        await graph.WithFiles(graph.Harness.FileSystem).SyncAsync();
        var first = graph.Service;
        var before = graph.Manifest();
        var whole = await graph.WithFiles(graph.Harness.FileSystem).SyncAsync();
        var again = graph.Manifest();
        graph.Write("f0.toy", "class F0\nclass G0\n");

        var synced = (await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken))!;

        var manifest = graph.Manifest();
        Assert.Equal((0, before.Digest), (whole.Extracted, again.Digest));
        Assert.NotEqual(before.Journal, again.Journal);
        Assert.Equal((1, manifest.Digest, again.Journal), (synced.Extracted, synced.Base, manifest.Journal));
        Assert.NotEqual(before.Files["f0.toy"].Blob, manifest.Files["f0.toy"].Blob);
        Assert.Single(File.ReadAllLines(graph.Run.GraphJournalFile));
    }

    /// <summary>
    /// On a file system that tells no file's times, which confirms no file's standing, a process holding the base still
    /// knows the manifest on disk for the one it last left - by the names its writings put in it, never by times - so each
    /// sync by paths follows the manifest and goes through, each a line of its journal - the tree holds more files than the
    /// two lines change (<see cref="JournalLines.Takes"/>). Red where such a file system makes a sync by paths write the
    /// manifest whole, or lose a change.
    /// </summary>
    [Fact]
    public async Task OnAFileSystemOfNoTimes_EachSyncByPathsOfTheBase_FollowsTheManifestItLeft()
    {
        using var graph = await Graph.CreateAsync();

        for (var at = 0; at < 8; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        await graph.WithFiles(new NoTimes(graph.Harness.FileSystem)).SyncAsync();
        var before = graph.Manifest();
        graph.Write("f0.toy", "class F0\nclass G0\n");
        var one = (await graph.SyncPathsAsync("f0.toy"))!;
        graph.Write("f1.toy", "class F1\nclass G1\n");

        var two = (await graph.SyncPathsAsync("f1.toy"))!;

        var manifest = graph.Manifest();
        Assert.Equal((1, 1), (one.Extracted, two.Extracted));
        Assert.Equal((manifest.Digest, before.Journal), (two.Base, manifest.Journal));
        Assert.All(["f0.toy", "f1.toy"], path => Assert.NotEqual(before.Files[path].Blob, manifest.Files[path].Blob));
        Assert.Equal(2, File.ReadAllLines(graph.Run.GraphJournalFile).Length);
    }

    /// <summary>
    /// Syncs by paths of one process, each after another process's line, keep what that process wrote since: the other's
    /// line moves the journal's end, so each sync reads the manifest again and follows it as it stands on disk - never
    /// written whole from what this process held, which would lose the other's change. The write made again over another
    /// process's manifest - alike, or of another digest - is not met here: the row that two processes' syncs of one path
    /// meet in pins it (<see cref="APathTwoProcessesSyncedOtherwise_IsTheOneItsFileStandsAs_WhenTheLaterWrites"/>).
    /// </summary>
    [Fact]
    public async Task ASyncByPathsAfterOneMadeOverAnotherProcesssManifest_KeepsWhatThatProcessWroteSince()
    {
        using var graph = await Graph.CreateAsync();

        for (var at = 0; at < 12; at++)
        {
            graph.Write($"f{at}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        await graph.SyncAsync();
        var first = graph.Service;
        var before = graph.Manifest();
        graph.Write("f0.toy", "class F0\ncall F1\n");

        // Another process syncs f0, then this one syncs f0 alike; then the other syncs f1, and this one f2.
        _ = await graph.WithFiles(graph.Harness.FileSystem).SyncPathsAsync("f0.toy");
        _ = await first.SyncPathsAsync(graph.Request(), ["f0.toy"], TestContext.Current.CancellationToken);
        graph.Write("f1.toy", "class F1\nclass Fee\n");
        _ = await graph.SyncPathsAsync("f1.toy");
        graph.Write("f2.toy", "class F2\nclass Fie\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f2.toy"], TestContext.Current.CancellationToken);

        // That sync was made over the other's f1, its manifest of another digest than its own: the base it left is the
        // manifest's too, and the next sync by paths follows it.
        graph.Write("f3.toy", "class F3\nclass Foe\n");
        _ = await first.SyncPathsAsync(graph.Request(), ["f3.toy"], TestContext.Current.CancellationToken);

        var manifest = graph.Manifest();

        Assert.All(["f0.toy", "f1.toy", "f2.toy", "f3.toy"], path => Assert.NotEqual(before.Files[path].Blob, manifest.Files[path].Blob));
        Assert.Equal(CodeGraphManifest.DigestOf(manifest.Extractors, manifest.Files), manifest.Digest);
        Assert.Equal(5, File.ReadAllLines(graph.Run.GraphJournalFile).Length);
    }

    /// <summary>
    /// A sync by paths given a directory moved or deleted whole takes every file beneath it: those the graph held there,
    /// gone, and those git lists there now, read - and never a file whose name only begins as the directory's does.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_OfADirectoryMovedWhole_TakesEveryFileBeneathItAtBothEnds()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("lib/a.toy", "class A\n");
        graph.Write("lib/deep/b.toy", "class B\n");
        graph.Write("libs.toy", "class L\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Directory.Move(Path.Combine(graph.Tree, "lib"), Path.Combine(graph.Tree, "moved"));

        var synced = (await graph.SyncPathsAsync("lib", "moved"))!;

        Assert.Equal((2, 2), (synced.Extracted, synced.Removed));
        Assert.Equal(["README.md", "libs.toy", "moved/a.toy", "moved/deep/b.toy"], graph.Manifest().Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["lib", "moved"], graph.Store.ReadGraphSyncs(graph.Run)[^1].Took!);
    }

    /// <summary>
    /// A sync by paths given a directory that a file of its name replaced takes the file and every file the graph kept
    /// beneath the directory, gone: none is left beneath a file, and the line names the one path it took whole.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_OfADirectoryAFileReplaced_TakesTheFileAndEveryFileTheGraphKeptBeneathIt()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("lib/a.toy", "class A\n");
        graph.Write("lib/deep/b.toy", "class B\n");
        graph.Write("libs.toy", "class L\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Directory.Delete(Path.Combine(graph.Tree, "lib"), recursive: true);
        graph.Write("lib", "class Lib\n");

        var synced = (await graph.SyncPathsAsync("lib"))!;

        Assert.Equal((3, 2), (synced.Listed, synced.Removed));
        Assert.Equal(["README.md", "lib", "libs.toy"], graph.Manifest().Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["lib"], graph.Store.ReadGraphSyncs(graph.Run)[^1].Took!);
    }

    /// <summary>
    /// A file a sync by paths put into a view is among what the next sync by paths takes beneath its directory, the base's
    /// and an agent's view alike: the paths a tree keeps are carried from sync to sync in order, each put in or taken out as
    /// its entry is, never made again - so a directory deleted after it leaves none of its files in the view.
    /// </summary>
    [Fact]
    public async Task AFileASyncByPathsPutIn_IsTakenWithItsDirectoryByTheNext_InTheBaseAndInAView()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("lib/a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncAsync();
        await graph.SyncViewAsync("w", worktree);

        File.WriteAllText(Path.Combine(worktree, "lib", "b.toy"), "class B\n");
        Assert.NotNull(await graph.Service.SyncPathsAsync(graph.Request("w", worktree), ["lib/b.toy"], TestContext.Current.CancellationToken));
        Directory.Delete(Path.Combine(worktree, "lib"), recursive: true);

        var view = (await graph.Service.SyncPathsAsync(graph.Request("w", worktree), ["lib"], TestContext.Current.CancellationToken))!;

        Assert.Equal(2, view.Removed);
        Assert.Empty(graph.View("w").Files);
        Assert.Equal(["lib/a.toy"], graph.View("w").Deleted);

        graph.Write("lib/b.toy", "class B\n");
        Assert.NotNull(await graph.SyncPathsAsync("lib/b.toy"));
        Directory.Delete(Path.Combine(graph.Tree, "lib"), recursive: true);

        var synced = (await graph.SyncPathsAsync("lib"))!;

        Assert.Equal(2, synced.Removed);
        Assert.Equal(["README.md"], graph.Manifest().Files.Keys);

        // What it took out is out of the paths carried too: the directory asked again takes itself alone, as a path gone.
        Assert.Equal(1, (await graph.SyncPathsAsync("lib"))!.Listed);
    }

    /// <summary>
    /// The check of the files an answer names stats each against what the view recorded, hashes only one whose size or time
    /// moved, and reads again one whose blob moved before it answers: a file changed under a view between two answers is
    /// answered the second time with its new span and blob, never the old; one whose time alone moved, to before the view's
    /// last whole sync, is hashed once; one the check read again, its time not older than that sync, is hashed by every
    /// check after; and one gone leaves the view - and the base's own check holds every view against what it moved.
    /// </summary>
    [Fact]
    public async Task TheCheckOfTheFilesAnAnswerNames_AnswersEachAsItIs()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "a.toy", "class A\nclass Aye\n");
        await graph.SyncViewAsync("w", worktree);

        var first = await graph.CheckAsync("w", worktree, "a.toy", "b.toy", "none.toy");
        Graph.WriteIn(worktree, "a.toy", "\n\nclass A\n");
        File.SetLastWriteTimeUtc(Path.Combine(worktree, "b.toy"), DateTime.UtcNow.AddMinutes(-5));
        var second = await graph.CheckAsync("w", worktree, "a.toy", "b.toy");
        var third = await graph.CheckAsync("w", worktree, "a.toy", "b.toy");

        Assert.Equal((2, 1, 0, 0), (first.Checked, first.Hashed, first.Extracted, first.Removed));
        Assert.Equal(2, first.Read.Extract("a.toy")!.Nodes.Count(node => node.Kind == CodeNodeKinds.Type));
        Assert.Equal((2, 2, 1, 0), (second.Checked, second.Hashed, second.Extracted, second.Removed));
        Assert.Equal((2, 1, 0, 0), (third.Checked, third.Hashed, third.Extracted, third.Removed));

        var blob = (await graph.Harness.RunGitAsync(worktree, ["hash-object", "a.toy"], TestContext.Current.CancellationToken)).StandardOutput.Trim();

        Assert.All(new[] { second, third }, made => Assert.Equal((3, blob), (made.Read.Extract("a.toy")!.Nodes.Single(node => node.Name == "A").Start, made.Read.Files["a.toy"].Blob)));
        Assert.DoesNotContain(third.Read.Symbols.Nodes, node => node.Id == "toy:Aye");
        Assert.Equal(blob, graph.View("w").Files["a.toy"].Blob);
        Assert.Equal(4, graph.Toy.Reads);

        File.Delete(Path.Combine(worktree, "b.toy"));
        var gone = await graph.CheckAsync("w", worktree, "b.toy");

        Assert.Equal((1, 0, 0, 1), (gone.Checked, gone.Hashed, gone.Extracted, gone.Removed));
        Assert.Equal(["b.toy"], graph.View("w").Deleted);

        graph.Write("a.toy", "class A\ncall B\n");
        var own = await graph.CheckAsync(null, null, "a.toy");

        Assert.Equal((1, 1, 1, 0), (own.Checked, own.Hashed, own.Extracted, own.Removed));
        Assert.Contains(own.Read.Symbols.Edges, edge => edge is { From: "toy:A", To: "toy:B" });
        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
    }

    /// <summary>
    /// A view a process begun again did not link is answered from its own link: the check of a file that did not move holds
    /// what the view holds, never what the base does, and reads no file again.
    /// </summary>
    [Fact]
    public async Task ACheckOfAViewTheProcessDidNotLink_AnswersFromTheViewsOwnLink()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncAsync();
        Graph.WriteIn(worktree, "a.toy", "class A\nclass Aye\n");
        await graph.SyncViewAsync("w", worktree);
        var reads = graph.Toy.Reads;

        var check = await graph.Restarted().CheckAsync("w", worktree, "b.toy");

        Assert.Equal((1, 0, 0), (check.Checked, check.Extracted, check.Removed));
        Assert.Contains(check.Read.Symbols.Nodes, node => node.Id == "toy:Aye");
        Assert.Equal(reads, graph.Toy.Reads);
    }

    /// <summary>
    /// A view's file whose content goes back to the base's is taken from the base by the next check, its file not read
    /// again: the view holds it as the base does.
    /// </summary>
    [Fact]
    public async Task AViewsFileThatGoesBackToTheBases_IsTakenFromTheBase_AtItsCheck()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncAsync();
        Graph.WriteIn(worktree, "a.toy", "class A\nclass Aye\n");
        await graph.SyncViewAsync("w", worktree);
        var reads = graph.Toy.Reads;
        Graph.WriteIn(worktree, "a.toy", "class A\n");

        var check = await graph.CheckAsync("w", worktree, "a.toy");

        Assert.Equal((1, 1, 0), (check.Checked, check.Hashed, check.Extracted));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.DoesNotContain("a.toy", graph.View("w").Files.Keys);
        Assert.DoesNotContain(check.Read.Symbols.Nodes, node => node.Id == "toy:Aye");
    }

    /// <summary>The sync log's lines appended at once by many syncs are each written whole, and none is lost.</summary>
    [Fact]
    public async Task SyncLinesAppendedAtOnce_AreEachWrittenWhole()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var before = graph.SyncLines().Count;

        Parallel.For(0, 64, at => graph.Store.AppendGraphSync(graph.Run, new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, $"v{at}", "test", 0, 0, 0, 0, 0, 0)));

        Assert.Equal(before + 64, graph.SyncLines().Count);
        Assert.All(graph.SyncLines(), line => Assert.NotNull(System.Text.Json.Nodes.JsonNode.Parse(line)));
    }

    /// <summary>
    /// A link or a submodule the graph lists without a read is no file a check looks at: neither is hashed nor taken out,
    /// though the submodule stands as a directory and the link's file holds other text than git's.
    /// </summary>
    [Fact]
    public async Task TheCheck_LooksAtNoLinkNorSubmodule()
    {
        using var graph = await Graph.CreateAsync();
        var head = await graph.HeadAsync();
        graph.Write("linked", "target.toy");
        await graph.RunGitAsync("config", "core.symlinks", "false");
        await graph.CommitAsync();
        var blob = (await graph.RunGitAsync("hash-object", "-w", "linked")).Trim();
        await graph.RunGitAsync("rm", "--cached", "--quiet", "linked");
        await graph.RunGitAsync("update-index", "--add", "--cacheinfo", $"120000,{blob},linked");
        await graph.RunGitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},vendor/sub");
        Directory.CreateDirectory(Path.Combine(graph.Tree, "vendor", "sub"));
        await graph.RunGitAsync("commit", "--quiet", "-m", "link and submodule");
        await graph.SyncAsync();
        graph.Write("linked", "elsewhere.toy");

        var check = await graph.CheckAsync(null, null, "linked", "vendor/sub");

        Assert.Equal((0, 0, 0), (check.Checked, check.Hashed, check.Removed));
        Assert.Equal((CodeFileStates.Link, CodeFileStates.Submodule), (graph.Manifest().Files["linked"].State, graph.Manifest().Files["vendor/sub"].State));
    }

    /// <summary>
    /// A file gone between its check's look at it and the listing that asks git of it again leaves the tree, as one gone
    /// before the look does: git lists it gone.
    /// </summary>
    [Fact]
    public async Task AFileGoneBetweenItsLookAndItsListing_LeavesTheTree()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Write("b.toy", "class B\nclass Bee\n");
        watch.After = (method, args) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && args?[0] is string path && Path.GetFileName(path) == "b.toy")
            {
                File.Delete(path);
            }
        };

        var check = await graph.CheckAsync(null, null, "a.toy", "b.toy");

        Assert.Equal((2, 1, 0, 1), (check.Checked, check.Hashed, check.Extracted, check.Removed));
        Assert.DoesNotContain("b.toy", graph.Manifest().Files.Keys);
    }

    /// <summary>
    /// What a sync that did not end read is on disk, and no record names it: the sweep at its end removes it, though no
    /// record it wrote named less than the one before; and the process holds nothing of the graph after it, so the next
    /// sync takes the tree as its records say, its lookups among them, and links its change from those: the graph is the one a
    /// build of it whole makes - whatever failure ended it, the system's abort of a write,
    /// which the runtime raises as a cancellation nobody gave, among them: that is no stop, which alone leaves what the
    /// process holds as its records say.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatASyncThatDidNotEndRead_IsRemovedAtItsEnd_AndTheNextTakesTheRecords(bool aborted)
    {
        Exception ending = aborted ? new OperationCanceledException("the system ended the write.") : new IOException("the disk is full");
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("c.toy", "class C\ncall D\n");
        graph.Write("d.toy", "class D\n");
        await graph.CommitAsync();
        var first = await graph.SyncAsync();
        var held = graph.Extracts();
        var made = 0;
        watch.Before = (method, args) =>
        {
            if (method == nameof(IFileSystem.CreateDirectory) && args?[0] is string directory
                && directory.StartsWith(graph.Run.GraphExtractsDirectory, StringComparison.Ordinal)
                && Interlocked.Increment(ref made) == 2)
            {
                throw ending;
            }
        };
        graph.Write("a.toy", "class A\nclass Aye\n");
        graph.Write("b.toy", "class B\nclass Bee\n");

        var ended = await Record.ExceptionAsync(() => graph.SyncAsync());

        Assert.Equal(ending.Message, ended?.Message);
        Assert.False(ended is not null && KnownCauses.Stop(ended), "the system's abort of a write was read as a stop");

        Assert.Equal(held, graph.Extracts());

        watch.Before = null;
        var again = await graph.SyncAsync();

        // The one reference, of a file that did not change, is not found again.
        Assert.Equal((1, 0), (first.Resolved, again.Resolved));
        var linked = JsonSerializer.Serialize(graph.Symbols(), JsonStateFile.LineOptions);
        await graph.Restarted().SyncAsync(rebuild: true);
        Assert.Equal(linked, JsonSerializer.Serialize(graph.Symbols(), JsonStateFile.LineOptions));
    }

    /// <summary>
    /// A sync links again only what its change could have changed, in the process that linked the tree before: the first
    /// finds every reference; one of a file whose calls alone changed finds its own again; one that adds a name finds again
    /// those of the file that calls it, and of no other - each as its sync line says; and a process begun again over a tree that did not change
    /// links nothing.
    /// </summary>
    [Fact]
    public async Task ASync_LinksAgainOnlyWhatItsChangeCouldHaveChanged()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\ncall Fresh\n");
        graph.Write("b.toy", "class B\ncall A\n");
        graph.Write("c.toy", "class C\ncall A\ncall B\n");
        await graph.CommitAsync();

        var whole = await graph.SyncAsync();
        graph.Write("c.toy", "class C\ncall B\n");
        var own = await graph.SyncAsync();
        graph.Write("fresh.toy", "class Fresh\n");
        var named = await graph.SyncAsync();
        var restarted = await graph.Restarted().SyncAsync();

        Assert.Equal((5, 1, 2), (whole.Resolved, own.Resolved, named.Resolved));
        Assert.Null(restarted.Resolved);
        Assert.Contains("\"resolved\":5", graph.SyncLines()[0], StringComparison.Ordinal);
        Assert.Contains("\"resolved\":1", graph.SyncLines()[1], StringComparison.Ordinal);
        Assert.DoesNotContain("\"resolved\"", graph.SyncLines()[3], StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:Fresh" });
        Assert.DoesNotContain(graph.Symbols().Edges, edge => edge is { From: "toy:C", To: "toy:A" });
    }

    /// <summary>
    /// A file whose resolver hands back the very extract the graph holds of it keeps the very file its link was given, so a
    /// sync by paths links again what its change could have changed alone: of a tree whose resolver keeps what it bound, the
    /// first sync finds every reference, and one of a file whose calls alone changed finds its own again - none of a file
    /// the resolver kept; a whole sync, which asks it of every file, finds none of those it handed back.
    /// </summary>
    [Fact]
    public async Task AFileWhoseResolverHandsBackTheExtractTheGraphHolds_KeepsTheFileItsLinkWasGiven()
    {
        using var graph = await Graph.CreateAsync();
        graph.Resolving(new ToyResolver([], keeps: true));
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\ncall A\n");
        graph.Write("c.toy", "class C\ncall A\ncall B\n");
        await graph.CommitAsync();

        var whole = await graph.SyncAsync();
        graph.Write("c.toy", "class C\ncall B\n");
        var own = await graph.SyncPathsAsync("c.toy");

        // A whole sync asks the resolver of every file: those it hands back as they were held keep their very files.
        graph.Write("c.toy", "class C\n");
        var again = await graph.SyncAsync();

        Assert.Equal((4, 1, 0), (whole.Resolved, own!.Resolved, again.Resolved));
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:B" });
        Assert.DoesNotContain(graph.Symbols().Edges, edge => edge is { From: "toy:C", To: "toy:A" });
    }

    /// <summary>A view dropped leaves the graph, and what only it named goes with the sync that ends it; the base keeps its own.</summary>
    [Fact]
    public async Task ADroppedView_LeavesTheGraph_AndWhatOnlyItNamedGoes()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\nclass Bee\n");
        await graph.SyncViewAsync("w", worktree);
        var own = graph.View("w").Files["b.toy"].Extract!;

        await graph.DropAsync("w");

        Assert.Empty(graph.Store.GraphViews(graph.Run));
        Assert.False(File.Exists(graph.Run.GraphExtractFile(own)));
        Assert.True(File.Exists(graph.Run.GraphExtractFile(graph.Manifest().Files["b.toy"].Extract!)));

        // Made again, the view reads its file again: nothing of it was kept.
        Assert.Equal(1, (await graph.SyncViewAsync("w", worktree)).Extracted);
    }

    /// <summary>
    /// A file a view took from the base is no file the view read: its first check hashes it whatever its size and time say,
    /// though both are the base's file's - and a content that differs is read again.
    /// </summary>
    [Fact]
    public async Task AFileAViewTookFromTheBase_IsHashedAtItsFirstCheck_WhateverItsSizeAndTime()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("b.toy", "class B\n");

        // The base's file is dated an hour back, so the time the view's file takes from it below never falls in the second
        // the worktree's checkout wrote that file in. Git for Windows holds a file's time to its index entry's only to the
        // second, and takes the file's time of creation, which a rewrite keeps, for its time of change: a file of the same
        // size dated into that second is one it finds clean, whatever the file holds, once the worktree's index was written
        // in a later second.
        File.SetLastWriteTimeUtc(Path.Combine(graph.Tree, "b.toy"), DateTime.UtcNow.AddHours(-1));
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", worktree);

        Graph.WriteIn(worktree, "b.toy", "class Q\n");
        File.SetLastWriteTimeUtc(Path.Combine(worktree, "b.toy"), File.GetLastWriteTimeUtc(Path.Combine(graph.Tree, "b.toy")));
        var check = await graph.CheckAsync("w", worktree, "b.toy");

        Assert.Equal((1, 1, 1), (check.Checked, check.Hashed, check.Extracted));
        Assert.Contains(check.Read.Symbols.Nodes, node => node.Id == "toy:Q");
    }

    /// <summary>
    /// A view's sync reads the base without the base's gate: one that read the base's manifest before a base sync moved it
    /// never puts that older base back as the one the process holds, so the next sync of the base starts from what the
    /// moved one left.
    /// </summary>
    [Fact]
    public async Task AViewThatReadTheBaseBeforeItMoved_NeverPutsTheOlderBaseBack()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("c.toy", "class C\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncAsync();
        graph.Write("a.toy", "class A\nclass Aye\n");

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        using var read = new ManualResetEventSlim();
        using var moved = new ManualResetEventSlim();
        var armed = 1;

        // The view opens the manifest and is held there until the base's sync has moved it and said so: it reads the older
        // manifest through the handle it holds.
        watch.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == graph.Run.GraphManifestFile && Interlocked.Exchange(ref armed, 0) == 1)
            {
                read.Set();
                Assert.True(moved.Wait(TestBound.Hang.Span));
            }
        };
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenForAppend) && read.IsSet)
            {
                moved.Set();
            }
        };

        graph.WithFiles(files);
        var view = Task.Run(() => graph.SyncViewAsync("w", worktree), TestContext.Current.CancellationToken);
        Assert.True(read.Wait(TestBound.Hang.Span, TestContext.Current.CancellationToken));
        await graph.SyncAsync();
        await view;
        await graph.SyncPathsAsync("c.toy");

        var blob = (await graph.RunGitAsync("hash-object", "a.toy")).Trim();

        Assert.Equal(blob, graph.Manifest().Files["a.toy"].Blob);
        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
    }

    /// <summary>
    /// A view whose first sync is under way when the base moves - no record of it written yet - is held against the moved
    /// base all the same: the base's sync waits for its gate, and holds it against the new manifest once it is written.
    /// </summary>
    [Fact]
    public async Task AViewWhoseFirstSyncIsUnderWay_IsHeldAgainstTheBaseThatMovedMeanwhile()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\n");
        await graph.SyncAsync();
        graph.Write("a.toy", "class A\ncall B\n");

        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var listed = new TaskCompletionSource();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var looked = new TaskCompletionSource();
        var armed = 1;

        // The base's sync, once it has moved the base, looks for the views it holds against it: the view's first, whose
        // record is not written yet, is among them only by its gate.
        watch.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.DirectoryExists) && arguments?[0] as string == graph.Run.GraphViewsDirectory)
            {
                looked.TrySetResult();
            }
        };

        // The view lists its worktree once the base has listed the main tree, and hashes it only once the base's sync looks
        // for the views: its record is written after the base's sync has moved the base, and waited for its gate.
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (call.ArgAt<string>(0) == worktree)
            {
                await listed.Task.WaitAsync(TestBound.Hang, call.ArgAt<CancellationToken>(1));
            }

            return await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));
        });
        git.ResolveCommitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var head = await real.ResolveCommitAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<CancellationToken>(2));

            if (call.ArgAt<string>(0) == graph.Tree)
            {
                listed.TrySetResult();
            }

            return head;
        });
        git.HashWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (call.ArgAt<string>(0) == worktree && Interlocked.Exchange(ref armed, 0) == 1)
            {
                await looked.Task.WaitAsync(TestBound.Hang, call.ArgAt<CancellationToken>(2));
            }

            return await real.HashWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2));
        });

        graph.WithFiles(files).WithGit(git);
        await Task.WhenAll(graph.SyncViewAsync("w", worktree), graph.SyncAsync());

        Assert.True(looked.Task.IsCompleted);

        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
        Assert.Equal(["a.toy", "b.toy"], graph.View("w").Files.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Only the last sync to end with none under way removes what no record names: a sync that ends while a view's sync
    /// has written an extract its view does not name yet leaves it, and the view names it once written.
    /// </summary>
    [Fact]
    public async Task ASyncThatEndsWhileAnotherIsUnderWay_RemovesNothingItHasWritten()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        var other = await graph.WorktreeAsync("v");
        Graph.WriteIn(worktree, "x.toy", "class X\n");
        Graph.WriteIn(worktree, "y.toy", "class Y\n");
        await graph.SyncAsync();
        var held = graph.Extracts();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        using var gate = new ManualResetEventSlim();
        var written = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        watch.After = (_, _) =>
        {
            // An extract of the view is there, and its sync goes no further till the row lets it: the view's record names none yet.
            if (!written.Task.IsCompleted && graph.Extracts().Except(held).ToList() is { Count: > 0 } made && written.TrySetResult(made))
            {
                Assert.True(gate.Wait(TestBound.Hang.Span), "the view's sync was never let go on");
            }
        };
        graph.WithFiles(files);
        var view = Task.Run(() => graph.SyncViewAsync("w", worktree), TestContext.Current.CancellationToken);
        var unnamed = await written.Task.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        // The first sync of another view ends meanwhile - one that replaced a record it did not hold, after which a sweep is
        // owed, and that waits for no other view's gate.
        await graph.SyncViewAsync("v", other);
        Assert.Subset(graph.Extracts().ToHashSet(), unnamed.ToHashSet());
        gate.Set();
        await view;

        Assert.True(File.Exists(graph.Run.GraphExtractFile(graph.View("w").Files["x.toy"].Extract!)));
        Assert.True(File.Exists(graph.Run.GraphExtractFile(graph.View("w").Files["y.toy"].Extract!)));
    }

    /// <summary>
    /// A tracked file marked assume-unchanged and edited is graphed as its file stands, as one marked skip-worktree is: git's
    /// listings say nothing of the edit, so its blob is the edited bytes' and its extract is named by that blob - never the
    /// index's, whose extract every tree holding that blob would take - and it leaves the graph once its file is gone.
    /// </summary>
    [Fact]
    public async Task AnEditedFileMarkedAssumeUnchanged_IsGraphedAsItsFileStands()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.RunGitAsync("update-index", "--assume-unchanged", "src/b.toy");
        graph.Write("src/b.toy", "class B\nclass Edited\n");
        var indexed = (await graph.RunGitAsync("rev-parse", ":src/b.toy")).Trim();

        var present = await graph.SyncAsync();

        var blob = (await graph.RunGitAsync("hash-object", "src/b.toy")).Trim();
        Assert.NotEqual(indexed, blob);
        Assert.Equal(1, present.Hashed);
        Assert.Equal((CodeFileStates.Parsed, blob), (graph.Manifest().Files["src/b.toy"].State, graph.Manifest().Files["src/b.toy"].Blob));
        Assert.Equal(CodeGraphIds.ExtractName(blob, "src/b.toy", "toy", 1), graph.Manifest().Files["src/b.toy"].Extract);
        Assert.DoesNotContain(graph.Extracts(), name => name.StartsWith(indexed, StringComparison.Ordinal));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Edited");

        File.Delete(Path.Combine(graph.Tree, "src", "b.toy"));
        var absent = await graph.SyncAsync();

        Assert.Equal(["README.md", "src/a.toy"], graph.Manifest().Files.Keys);
        Assert.Equal(1, absent.Removed);
    }

    /// <summary>
    /// A file whose bytes changed between its listing and its read is never kept under the blob it was listed by: it is
    /// listed unreadable, saying so, no extract is stored under that blob, the sync's line counts it, and the next sync
    /// reads it again as it stands.
    /// </summary>
    [Fact]
    public async Task AFileChangedBetweenItsListingAndItsRead_KeepsNothingUnderTheListedBlob()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.Write("a.toy", "class A\n");
        graph.Write("x.toy", "class Listed\n");
        await graph.CommitAsync();
        var listed = (await graph.RunGitAsync("rev-parse", ":x.toy")).Trim();
        var armed = 1;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "x.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                File.WriteAllText(path, "class Rewritten\n");
            }
        };

        var synced = await graph.WithFiles(files).SyncAsync();

        Assert.Equal((CodeFileStates.Unreadable, "it changed while it was read"), (graph.Manifest().Files["x.toy"].State, graph.Manifest().Files["x.toy"].Why));
        Assert.Equal(["x.toy"], synced.Unreadable.Select(file => file.Path));
        Assert.DoesNotContain(graph.Extracts(), name => name.StartsWith(listed, StringComparison.Ordinal));
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id is "toy:Rewritten" or "toy:Listed");
        Assert.Equal(1, (int)System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!["unreadable"]!);

        var again = await graph.SyncAsync();

        Assert.Equal(1, again.Extracted);
        Assert.Equal(CodeFileStates.Parsed, graph.Manifest().Files["x.toy"].State);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Rewritten");
    }

    /// <summary>
    /// Two syncs of the base whose holding of the views overlaps never put a view back on the older base: the older one,
    /// held up until the newer has held every view against its own manifest, holds none. It is held where its rebase of the
    /// views looks for them, outside every section - never at the look its making of the index of the views whole takes,
    /// inside the journal's section, where the newer sync waits for it as it is to.
    /// </summary>
    [Fact]
    public async Task OverlappingRebases_NeverPutAViewBackOnAnOlderBase()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\n");
        await graph.SyncViewAsync("w", worktree);

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var armed = 1;

        // The first base sync, once it has moved the base, is held where its rebase looks for the views to hold against it.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.DirectoryExists) && arguments?[0] as string == graph.Run.GraphViewsDirectory
                && new System.Diagnostics.StackTrace().ToString().Contains("RebaseViewsAsync", StringComparison.Ordinal) && Interlocked.Exchange(ref armed, 0) == 1)
            {
                holding.Set();
                Assert.True(release.Wait(TestBound.Hang.Span));
            }
        };

        graph.WithFiles(files);
        graph.Write("a.toy", "class A\nclass One\n");
        var older = Task.Run(() => graph.SyncAsync(), TestContext.Current.CancellationToken);
        Assert.True(holding.Wait(TestBound.Hang.Span, TestContext.Current.CancellationToken));

        graph.Write("a.toy", "class A\nclass Two\n");
        await graph.SyncAsync();
        var held = graph.View("w").Base;
        release.Set();
        await older;

        Assert.Equal(graph.Manifest().Digest, held);
        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
        Assert.Equal(["a.toy", "b.toy"], graph.View("w").Files.Keys);
    }

    /// <summary>
    /// The first syncs of three views asked at once, the main tree changing at every listing of it, make the base once and
    /// end: a view's sync takes no gate of its own until the base is made, and one that waited for the base's gate makes
    /// none where another made it meanwhile - so no two hold each other's gates, and the main tree is listed once.
    /// </summary>
    [Fact]
    public async Task FirstSyncsOfManyViewsAtOnce_MakeTheBaseOnce_AndEnd()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var trees = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var agent in new[] { "x", "y", "z" })
        {
            trees[agent] = await graph.WorktreeAsync(agent);
            Graph.WriteIn(trees[agent], $"{agent}.toy", $"class {agent.ToUpperInvariant()}\n");
        }

        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var started = new TaskCompletionSource();
        var listings = 0;

        // Each listing of the main tree finds it changed since the last, once every view's sync has been asked.
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (call.ArgAt<string>(0) == graph.Tree)
            {
                await started.Task.WaitAsync(TestBound.Hang, call.ArgAt<CancellationToken>(1));
                graph.Write("main.toy", $"class Main{Interlocked.Increment(ref listings)}\n");
            }

            return await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));
        });

        graph.WithGit(git);
        var syncs = trees.Select(tree => graph.SyncViewAsync(tree.Key, tree.Value)).ToList();
        started.SetResult();
        await Task.WhenAll(syncs).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(1, listings);
        Assert.All(trees.Keys, agent => Assert.Equal(graph.Manifest().Digest, graph.View(agent).Base));
    }

    /// <summary>
    /// The extracts of the files a check named are read before the check returns: an answer made from it after a sweep took
    /// an extract out still holds each - here a base the process holds by its link result alone, no extract in memory.
    /// </summary>
    [Fact]
    public async Task TheExtractsOfTheFilesACheckNamed_AreReadBeforeItReturns()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        await graph.Restarted().SyncAsync();

        var check = await graph.CheckAsync(null, null, "a.toy");
        File.Delete(graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!));

        Assert.Equal(["toy:A"], check.Read.Extract("a.toy")!.Nodes.Select(node => node.Id));
    }

    /// <summary>
    /// A sync by paths of a graph whose manifest does not read takes nothing and says why - the store's own refusal, which
    /// names the manifest and what is wrong with it, marked as a record that does not read for a taker that serves such a
    /// graph as none to tell it from a lock another user holds - and changes nothing. Red where the refusal is raised
    /// unmarked.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfAManifestThatDoesNotRead_IsRefused_SayingWhy()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        File.WriteAllText(graph.Run.GraphManifestFile, File.ReadAllText(graph.Run.GraphManifestFile).Replace($"\"schema\": {CodeGraphManifest.CurrentSchema}", "\"schema\": 99", StringComparison.Ordinal));
        var written = File.ReadAllText(graph.Run.GraphManifestFile);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.Restarted().SyncPathsAsync("a.toy"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.True(refused.Unreadable);
        Assert.Equal($"'{graph.Run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: its schema is 99, and this build reads {SchemaAlone.Reads(CodeGraphManifest.ReadSchemas())}. Nothing was changed: a record is never guessed at.", refused.Message);
        Assert.Equal(written, File.ReadAllText(graph.Run.GraphManifestFile));
    }

    /// <summary>
    /// An extract that could not be read at all - not one that does not read - fails the sync, saying so: it is never taken
    /// for an extract that is not there and made again over.
    /// </summary>
    [Fact]
    public async Task AnExtractThatCouldNotBeReadAtAll_FailsTheSync_NeverTakenForNone()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.Write("a.toy", "class A\ncall Bee\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["a.toy"].Extract!);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == extract)
            {
                throw new IOException("the disk is unwell");
            }
        };
        graph.Write("b.toy", "class B\nclass Bee\n");
        var reads = graph.Toy.Reads;

        var failed = await Assert.ThrowsAsync<HarnessException>(() => graph.WithFiles(files).SyncAsync());

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal($"'{extract}', {OrchestrationStore.GraphExtractKind}, could not be read: the disk is unwell. Nothing was changed.", failed.Message);
        Assert.Equal(reads + 1, graph.Toy.Reads);
    }

    /// <summary>
    /// Memory that runs out as a view is held against the base's new manifest ends the base's sync with it - never said of
    /// that view, the sync going on: the sync alone is named - the base's new graph standing whole on the disk, and the view made again against it by its
    /// next sync. Red where the view's catch takes it (CodebaseGraphService.RebaseViewsAsync).
    /// </summary>
    [Fact]
    public async Task MemoryThatRunsOutAsAViewIsHeldAgainstTheBase_EndsTheSync_TheBasesNewGraphStanding()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\n");
        await graph.SyncViewAsync("w", worktree);
        var stood = graph.View("w").Base;

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.WriteAtomic) && arguments?[0] as string == graph.Run.GraphViewFile("w"))
            {
                throw new OutOfMemoryException();
            }
        };
        graph.Write("a.toy", "class A\nclass Moved\n");

        await Assert.ThrowsAsync<OutOfMemoryException>(() => graph.WithFiles(files).SyncAsync());

        Assert.NotEqual(stood, graph.Manifest().Digest);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Moved");
        Assert.Equal(stood, graph.View("w").Base);
        graph.Output.Received(1).Warn("graph", Arg.Any<string>());
        graph.Output.Received(1).Warn("graph", CodebaseGraphService.MemoryRanOut(graph.Run));

        watch.Before = null;
        await graph.SyncViewAsync("w", worktree);

        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
        Assert.Equal(["a.toy", "b.toy"], graph.View("w").Files.Keys);
    }

    /// <summary>
    /// A view the base's sync could not hold against its new manifest is said - a warning and a line of the sync log for
    /// the view, with why - and left to its next whole sync, which makes it again against the base: the base's sync stands.
    /// </summary>
    [Fact]
    public async Task AViewTheBaseCouldNotHold_IsSaid_AndTheBasesSyncStands()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\n");
        await graph.SyncViewAsync("w", worktree);
        var stood = graph.View("w").Base;

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.WriteAtomic) && arguments?[0] as string == graph.Run.GraphViewFile("w"))
            {
                throw new IOException("the disk is full");
            }
        };
        graph.Write("a.toy", "class A\nclass Moved\n");

        var synced = await graph.WithFiles(files).SyncAsync();

        Assert.Equal(graph.Manifest().Digest, synced.Base);
        Assert.NotEqual(stood, synced.Base);
        Assert.Equal(stood, graph.View("w").Base);
        graph.Output.Received(1).Warn("graph", $"the codebase graph's view 'w' of run 'run' stands as it was (graph#1): it was not held against the base's new manifest: the disk is full. The base's sync went through; the view's next whole sync makes it again against the base as it stands.");
        var line = System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!;
        Assert.Equal(("w", "it was not held against the base's new manifest: the disk is full"), ((string)line["view"]!, (string)line["failed"]!));

        watch.Before = null;
        await graph.SyncViewAsync("w", worktree);

        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
        Assert.Equal(["a.toy", "b.toy"], graph.View("w").Files.Keys);
    }

    /// <summary>
    /// Lookups a crash left of an earlier manifest - the manifest written, its lookups not - are made again by
    /// the next process, though no file changed, and no file is read again.
    /// </summary>
    [Fact]
    public async Task LookupsOfAnEarlierManifest_AreMadeAgain_ByTheNextProcess()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var earlier = File.ReadAllText(graph.LookupsFile);
        graph.Write("c.toy", "class C\ncall A\n");
        await graph.SyncAsync();
        File.WriteAllText(graph.LookupsFile, earlier);
        var reads = graph.Toy.Reads;

        var synced = await graph.Restarted().SyncAsync();

        Assert.Equal((0, null), (synced.Extracted, synced.Rebuilt));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:C", To: "toy:A" });
    }

    /// <summary>
    /// A file whose recorded time is not older than the tree's last whole sync is hashed by every check, as git hashes a
    /// racily clean entry: rewritten at the same length with its time put back, it is read again and answered as it is.
    /// One whose time is older is held to its size and time.
    /// </summary>
    [Fact]
    public async Task AFileWhoseTimeIsNotOlderThanTheTreesSync_IsHashedByTheCheck_AsGitHashesARacyEntry()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("racy.toy", "class Q\n");
        graph.Write("old.toy", "class O\n");
        var racy = Path.Combine(graph.Tree, "racy.toy");
        var old = Path.Combine(graph.Tree, "old.toy");
        var later = DateTime.UtcNow.AddHours(1);
        var earlier = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(racy, later);
        File.SetLastWriteTimeUtc(old, earlier);
        await graph.CommitAsync();
        await graph.SyncAsync();

        File.WriteAllText(racy, "class R\n");
        File.SetLastWriteTimeUtc(racy, later);
        var check = await graph.CheckAsync(null, null, "racy.toy");

        Assert.Equal((1, 1, 1), (check.Checked, check.Hashed, check.Extracted));
        Assert.Equal(["toy:R"], check.Read.Extract("racy.toy")!.Nodes.Select(node => node.Id));

        var trusted = await graph.CheckAsync(null, null, "old.toy");

        Assert.Equal((1, 0, 0), (trusted.Checked, trusted.Hashed, trusted.Extracted));
    }

    /// <summary>
    /// A link on disk - an untracked one, a tracked file replaced by one, and a directory link: a junction on Windows,
    /// which git walks into as a directory and lists the files below, a symbolic link elsewhere, which git lists as one
    /// - is listed a link and never followed: no extract is made of it, nothing is read through it, and the text of what
    /// it leads to is in no extract.
    /// </summary>
    [Fact]
    public async Task ALinkOnDiskLeadingOutOfTheTree_IsListedALink_AndItsTargetIsNeverRead()
    {
        using var graph = await Graph.CreateAsync();
        using var outside = new TempDirectory();
        var target = outside.WriteFile("target.toy", "class Outside\n");
        Directory.CreateDirectory(Path.Combine(outside.Path, "folder"));
        outside.WriteFile("folder/inner.toy", "class Inner\n");
        graph.Write("replaced.toy", "class Replaced\n");
        await graph.CommitAsync();
        File.Delete(Path.Combine(graph.Tree, "replaced.toy"));
        string[] links = ["untracked.toy", "replaced.toy", OperatingSystem.IsWindows() ? "folder/inner.toy" : "folder"];

        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(Path.Combine(graph.Tree, "untracked.toy"), target);
            File.CreateSymbolicLink(Path.Combine(graph.Tree, "replaced.toy"), target);
        });

        TestLinks.DirectoryLink(Path.Combine(graph.Tree, "folder"), Path.Combine(outside.Path, "folder"));
        var reads = graph.Toy.Reads;
        var synced = await graph.SyncAsync();
        var manifest = graph.Manifest();

        Assert.All(links, link => Assert.Equal((CodeFileStates.Link, null), (manifest.Files[link].State, manifest.Files[link].Extract)));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id is "toy:Outside" or "toy:Inner" or "toy:Replaced");
        Assert.All(Directory.EnumerateFiles(graph.Run.GraphExtractsDirectory, "*", SearchOption.AllDirectories), file =>
        {
            Assert.DoesNotContain("Outside", CodebaseGraphTree.ExtractText(file), StringComparison.Ordinal);
            Assert.DoesNotContain("Inner", CodebaseGraphTree.ExtractText(file), StringComparison.Ordinal);
        });
        Assert.DoesNotContain(synced.Unreadable, file => links.Contains(file.Path));
    }

    /// <summary>
    /// A changed file whose directory leads untold past a place is not taken for a link - nothing says one lies there - but
    /// the sync raises it as the walk raised it, naming the place, and writes no record that lists it either way.
    /// </summary>
    [Fact]
    public async Task AFileWhoseWalkMeetsAnUntoldPlace_IsRaisedAsTheSyncLooksAtIt_NeverListedALink()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        graph.Write("src/b.toy", "class B2\n");
        var untold = new UntoldPast(graph.Harness.FileSystem, Path.Combine(graph.Tree, "src"));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => graph.WithFiles(untold).SyncAsync());

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(Path.Combine(graph.Tree, "src/b.toy")), raised.Message);
        Assert.Null(graph.Store.ReadGraphManifest(graph.Run));
    }

    /// <summary>
    /// A sync's line says it listed its tree whole where it did - the base's whole sync and a view's - and a sync by paths
    /// says nothing of it, but names each path it took, the base's and a view's alike: a whole sync takes all a view owes
    /// after a write its sync could not take, one by paths what it owed at or beneath a path it took
    /// (<see cref="CodeGraphSyncLine.OwedOf"/>); a check names no path taken, but each file it looked at - whether or not
    /// one moved - and no line but a check's names one.
    /// </summary>
    [Fact]
    public async Task ASyncsLine_SaysItWasWhole_OnlyWhereItListedTheTreeWhole()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");

        await graph.SyncAsync();
        await graph.SyncViewAsync("w", worktree);
        graph.Write("a.toy", "class A\nclass Again\n");
        Assert.NotNull(await graph.SyncPathsAsync("a.toy"));
        File.WriteAllText(Path.Combine(worktree, "a.toy"), "class A\nclass Other\n");
        Assert.NotNull(await graph.Service.SyncPathsAsync(graph.Request("w", worktree), ["a.toy"], TestContext.Current.CancellationToken));

        graph.Write("a.toy", "class A\nclass Checked\n");
        _ = await graph.CheckAsync(null, null, "a.toy");
        _ = await graph.CheckAsync("w", worktree, "a.toy");

        Assert.Equal(
            [
                (CodebaseGraphService.BaseView, (bool?)true, (string?)null, (string?)null),
                ("w", true, null, null),
                (CodebaseGraphService.BaseView, null, "a.toy", null),
                ("w", null, "a.toy", null),
                (CodebaseGraphService.BaseView, null, null, "a.toy"),
                ("w", null, null, "a.toy"),
            ],
            graph.Store.ReadGraphSyncs(graph.Run).Select(line => (line.View, line.Whole, line.Took is { } took ? string.Join(" ", took) : null, line.Checked is { } looked ? string.Join(" ", looked) : null)));
    }

    /// <summary>
    /// A check that goes through writes a line naming each file it looked at, whether or not any moved - one that changed
    /// nothing a line of its own, counting the files its tree could not read - as the sync's line that left the tree
    /// counted them - and no file listed, read or taken out, with no
    /// event - so what a view owed at each such file is owed no more (<see cref="CodeGraphSyncLine.OwedOf"/>): that file
    /// alone, never a place beneath its path, nor a file it was not given, nor one the view does not keep, which it does not
    /// look at; a check given no file it looks at writes none.
    /// </summary>
    [Fact]
    public async Task ACheckThatGoesThrough_NamesEachFileItLookedAt_AndTheViewOwesThemNoMore_EvenWhereNoneMoved()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("boom.toy", "boom\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        graph.Store.AppendGraphSync(graph.Run, new CodeGraphSyncLine(DateTimeOffset.UnixEpoch, CodebaseGraphService.BaseView, "s1:create_file", 0, 0, 0, 0, 0, 0)
        {
            Failed = "the disk is full",
            Owed = ["a.toy", "a.toy/x.toy", "b.toy", "gone.toy"],
        });
        var lines = graph.Store.ReadGraphSyncs(graph.Run).Count;
        var events = graph.Events.Count;

        _ = await graph.CheckAsync(null, null, "a.toy", "gone.toy");
        _ = await graph.CheckAsync(null, null, "gone.toy");

        var written = graph.Store.ReadGraphSyncs(graph.Run);
        var line = Assert.Single(written.Skip(lines));

        Assert.Equal((CodebaseGraphService.BaseView, 0, 0, 0, 0, 1, (string?)null, (bool?)null, (IReadOnlyList<string>?)null), (line.View, line.Listed, line.Extracted, line.Reused, line.Removed, line.Unreadable, line.Failed, line.Whole, line.Took));
        Assert.Equal(["a.toy"], line.Checked!);
        Assert.Equal(events, graph.Events.Count);
        Assert.Equal(
            [new CodeGraphOwed("a.toy/x.toy", "the disk is full"), new CodeGraphOwed("b.toy", "the disk is full"), new CodeGraphOwed("gone.toy", "the disk is full")],
            CodeGraphSyncLine.OwedOf(written, CodebaseGraphService.BaseView));

        // A file that moved is said in the line of the sync the check made, the same file named.
        graph.Write("b.toy", "class B\nclass Moved\n");
        _ = await graph.CheckAsync(null, null, "b.toy");

        var moved = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        Assert.Equal((1, 1, "b.toy"), (moved.Listed, moved.Unreadable, Assert.Single(moved.Checked!)));
        Assert.Equal(
            [new CodeGraphOwed("a.toy/x.toy", "the disk is full"), new CodeGraphOwed("gone.toy", "the disk is full")],
            CodeGraphSyncLine.OwedOf(graph.Store.ReadGraphSyncs(graph.Run), CodebaseGraphService.BaseView));
    }

    /// <summary>
    /// A file a check finds replaced by a link, or whose directory it finds replaced by a directory link - a junction on
    /// Windows - is a link of the graph from then on, and never read through: what it leads to is in no extract and no
    /// answer, and nothing is read.
    /// </summary>
    [Fact]
    public async Task AFileACheckFindsLeadingOutOfTheTree_IsALink_AndNeverReadThroughIt()
    {
        using var graph = await Graph.CreateAsync();
        using var outside = new TempDirectory();
        var target = outside.WriteFile("target.toy", "class Outside\n");
        Directory.CreateDirectory(Path.Combine(outside.Path, "folder"));
        outside.WriteFile("folder/inner.toy", "class Inner\n");
        graph.Write("a.toy", "class A\n");
        graph.Write("dir/inner.toy", "class Within\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        File.Delete(Path.Combine(graph.Tree, "a.toy"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(graph.Tree, "a.toy"), target));
        Directory.Delete(Path.Combine(graph.Tree, "dir"), recursive: true);
        TestLinks.DirectoryLink(Path.Combine(graph.Tree, "dir"), Path.Combine(outside.Path, "folder"));
        var reads = graph.Toy.Reads;

        var check = await graph.CheckAsync(null, null, "a.toy", "dir/inner.toy");

        Assert.Equal((2, 2, 0, 0), (check.Checked, check.Hashed, check.Extracted, check.Removed));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal((CodeFileStates.Link, CodeFileStates.Link), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Files["dir/inner.toy"].State));
        Assert.DoesNotContain(check.Read.Symbols.Nodes, node => node.Id is "toy:Outside" or "toy:Inner" or "toy:A" or "toy:Within");
        Assert.Null(check.Read.Extract("a.toy"));
        Assert.Null(check.Read.Extract("dir/inner.toy"));
    }

    /// <summary>
    /// A tracked file whose directory is replaced by a directory link leading where no such file is - which git lists as
    /// gone, below a junction and a symbolic link alike - is a link of the graph, never gone: by a check, which asks git
    /// nothing of a file it finds not there, and by a whole sync.
    /// </summary>
    [Fact]
    public async Task AFileWhoseDirectoryALinkReplaced_LeadingWhereNoSuchFileIs_IsALink_NeverGone()
    {
        using var graph = await Graph.CreateAsync();
        using var outside = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(outside.Path, "empty"));
        graph.Write("dir/inner.toy", "class Within\n");
        graph.Write("other/inner.toy", "class Other\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Directory.Delete(Path.Combine(graph.Tree, "dir"), recursive: true);
        TestLinks.DirectoryLink(Path.Combine(graph.Tree, "dir"), Path.Combine(outside.Path, "empty"));

        var check = await graph.CheckAsync(null, null, "dir/inner.toy");

        Assert.Equal((1, 0, 0, 0), (check.Checked, check.Hashed, check.Extracted, check.Removed));
        Assert.Equal(CodeFileStates.Link, graph.Manifest().Files["dir/inner.toy"].State);

        Directory.Delete(Path.Combine(graph.Tree, "other"), recursive: true);
        TestLinks.DirectoryLink(Path.Combine(graph.Tree, "other"), Path.Combine(outside.Path, "empty"));

        var synced = await graph.SyncAsync();

        Assert.Equal(0, synced.Removed);
        Assert.Equal((CodeFileStates.Link, CodeFileStates.Link), (graph.Manifest().Files["dir/inner.toy"].State, graph.Manifest().Files["other/inner.toy"].State));
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id is "toy:Within" or "toy:Other");
    }

    /// <summary>
    /// A file git holds by a name the graph's records cannot hold - where a machine allows one: a backslash part, a drive, a
    /// leading backslash, an empty part, a '..' - is said unreadable, why named, as a name that is not UTF-8 is, and the
    /// graph builds; a sync by paths given one says it too, and never asks git of it, nor names it among the paths it took.
    /// </summary>
    [Fact]
    public async Task AFileByANameTheRecordsCannotHold_IsSaidUnreadable_AndTheGraphBuilds()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        string[] names = [@"\Foo.toy", @"C:\x.toy", @"a\\b.toy", @"dir\", @"..\x.toy"];
        var blob = (await graph.RunGitAsync("rev-parse", ":a.toy")).Trim();

        // git holds each as a machine that allows the name would have it: the files are not made here, where they cannot be.
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
            [.. await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)), .. names.Select(name => new GitIndexEntry('H', "100644", blob, 0, new GitName(name, IsUtf8: true)))]);

        var synced = await graph.WithGit(git).SyncAsync();

        Assert.Equal(["README.md", "a.toy"], graph.Manifest().Files.Keys);
        Assert.Equal(names.Order(StringComparer.Ordinal), synced.Unreadable.Select(file => file.Path));
        Assert.All(synced.Unreadable, file => Assert.Equal(NoRecordedName, file.Why));

        var paths = await graph.SyncPathsAsync("a.toy", @"..\x.toy");

        Assert.Equal([(@"..\x.toy", NoRecordedName)], paths!.Unreadable.Select(file => (file.Path, file.Why)));
        await git.DidNotReceive().ListIndexAsync(Arg.Any<string>(), Arg.Is<IReadOnlyList<string>>(asked => asked.Contains(@"..\x.toy")), Arg.Any<CancellationToken>());
        Assert.Equal(["a.toy"], graph.Store.ReadGraphSyncs(graph.Run)[^1].Took!);
    }

    /// <summary>
    /// A file git holds by a name no pattern reads - a name of white space alone in it, a no-break space, which every system
    /// keeps in a name - is said unreadable, why named, where the workflow's include and exclude would be asked of it, and
    /// the graph builds; the files the tree differs in leave it out.
    /// </summary>
    [Fact]
    public async Task AFileByANameNoPatternReads_IsSaidUnreadable_AndTheGraphBuilds()
    {
        const string Unread = "docs/\u00A0/b.toy";
        using var graph = await Graph.CreateAsync(CodebaseGraphShape.Of(["docs/**"], null, null, null, null, null));
        graph.Write("docs/a.toy", "class A\n");
        await graph.CommitAsync();
        var before = await graph.HeadAsync();
        graph.Write(Unread, "class B\n");
        graph.Write("docs/c.toy", "class C\n");
        await graph.CommitAsync();

        var synced = await graph.SyncAsync();

        Assert.Equal(["docs/a.toy", "docs/c.toy"], graph.Manifest().Files.Keys);
        Assert.Equal(
            [(Unread, "its name is no path a pattern reads (it holds a name of white space alone), so whether the workflow's include and exclude take it cannot be asked")],
            synced.Unreadable.Select(file => (file.Path, file.Why)));
        Assert.Equal(["docs/c.toy"], await graph.Service.DifferingAsync(graph.Request(), before, TestContext.Current.CancellationToken));
    }

    /// <summary>Why the graph says a file whose name its records cannot hold is not in it.</summary>
    private const string NoRecordedName = "its name is no path relative to the tree that every machine reads alike - a drive, a leading "
        + "slash or backslash, or a part empty, '.' or '..', by either slash - and the graph's records name a file only by one";

    /// <summary>
    /// A view whose record is there and does not read, met as the base's sync holds the views against its new manifest, is
    /// said - a warning and a line of the sync log naming it and why - and what the process held of it let go, its next
    /// whole sync making it again. Red where the rebase lets the view go without saying.
    /// </summary>
    [Fact]
    public async Task AViewWhoseRecordDoesNotRead_WhenTheBaseMoves_IsSaid_AndLetGo()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", w);
        File.WriteAllText(graph.Run.GraphViewFile("w"), "{");
        _ = graph.Store.ReadGraphViewOrNull(graph.Run, "w", out var unread);
        graph.Write("a.toy", "class A\nclass Moved\n");

        await graph.SyncAsync();

        graph.Output.Received(1).Warn("graph", $"the codebase graph's view 'w' of run 'run' stands as it was (graph#1): it was not held against the base's new manifest: {unread!.Cause} The base's sync went through; the view's next whole sync makes it again against the base as it stands.");
        Assert.Equal("w", (string)System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!["view"]!);
    }

    /// <summary>
    /// The sweep of a sync by paths that meets a view's record that does not read removes nothing - the record names nothing
    /// it can be trusted for, so an extract the change stopped naming stays - and says so with why, warned, never giving up
    /// in silence: whether the index of the views stands, and the record is met as its head is looked at, or the index is
    /// made again of every view's record. Red where the sweep by a change gives up without a word on either.
    /// </summary>
    [Fact]
    public async Task ASweepByAChange_ThatMeetsAViewsRecordThatDoesNotRead_RemovesNothing_AndSaysWhy()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var w = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", w);
        graph.Write("a.toy", "class A\nclass One\n");
        await graph.SyncPathsAsync("a.toy");
        var one = graph.Manifest().Files["a.toy"].Extract!;
        File.WriteAllText(graph.Run.GraphViewFile("w"), "{");
        _ = graph.Store.ReadGraphViewOrNull(graph.Run, "w", out var unread);
        var said = $"the codebase graph of 'run' keeps extracts no record names, which were not removed: {unread!.Cause} The next sync tries again.";
        graph.Write("a.toy", "class A\nclass Two\n");

        await graph.SyncPathsAsync("a.toy");

        graph.Output.Received(1).Warn("graph", said);
        var two = graph.Manifest().Files["a.toy"].Extract!;
        Assert.NotEqual(one, two);
        Assert.True(File.Exists(graph.Run.GraphExtractFile(one)));

        // The index of the views gone, the sweep makes it again of every view's record, and meets the one that does not read.
        File.Delete(graph.Run.GraphViewsIndexFile);
        File.Delete(graph.Run.GraphViewsIndexJournalFile);
        graph.Write("a.toy", "class A\nclass Three\n");

        await graph.SyncPathsAsync("a.toy");

        graph.Output.Received(2).Warn("graph", said);
        Assert.True(File.Exists(graph.Run.GraphExtractFile(one)));
        Assert.True(File.Exists(graph.Run.GraphExtractFile(two)));
    }

    /// <summary>
    /// The whole sweep of a process's first sync that meets a view's record that does not read removes nothing - not even
    /// an extract no record names - and says so with why, warned, never giving up in silence. Red where the whole sweep gives
    /// up without a word.
    /// </summary>
    [Fact]
    public async Task AWholeSweep_ThatMeetsAViewsRecordThatDoesNotRead_RemovesNothing_AndSaysWhy()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var w = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", w);
        var stray = Path.Combine(graph.Run.GraphExtractsDirectory, "stray.json");
        File.WriteAllText(stray, "{}");
        File.WriteAllText(graph.Run.GraphViewFile("w"), "{");
        _ = graph.Store.ReadGraphViewOrNull(graph.Run, "w", out var unread);

        await graph.Restarted().SyncAsync();

        graph.Output.Received(1).Warn("graph", $"the codebase graph of 'run' keeps extracts no record names, which were not removed: {unread!.Cause} The next sync tries again.");
        Assert.True(File.Exists(stray));
    }

    /// <summary>
    /// A whole sync whose making of the index of the views whole meets a view's record that does not read takes the index
    /// out, the record left as it stands, and says so itself with why, warned - never that nothing was changed, as the refusal
    /// of the same read says where it ends a command -, and never left to a sweep, which does not follow a whole sync that
    /// changed nothing. Red where the index is taken out without a word, or why is said as the refusal says it.
    /// </summary>
    [Fact]
    public async Task AWholeSync_ThatMeetsAViewsRecordThatDoesNotRead_TakesTheIndexOut_AndSaysWhy()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var w = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", w);
        File.WriteAllText(graph.Run.GraphViewFile("w"), "{");
        _ = graph.Store.ReadGraphViewOrNull(graph.Run, "w", out var unread);
        Assert.True(File.Exists(graph.Run.GraphViewsIndexFile));

        await graph.SyncAsync();

        graph.Output.Received(1).Warn("graph", $"the index of the views of the codebase graph of 'run' could not be kept: {unread!.Cause} It was taken out, and no extract a view names is lost for it: the next that asks what the views name makes it again of every view's record. That view's next sync makes its record again.");
        Assert.Equal($"{unread.Cause} Nothing was changed: a record is never guessed at.", unread.Message);
        Assert.False(File.Exists(graph.Run.GraphViewsIndexFile));
        Assert.Equal("{", File.ReadAllText(graph.Run.GraphViewFile("w")));

        // The sync changed nothing, so no sweep followed it to meet the record: the whole sync alone said it.
        graph.Output.DidNotReceive().Warn("graph", Arg.Is<string>(said => said.Contains("keeps extracts no record names", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The end of the last sync under way whose name among the graph's syncs could not be taken out says so, naming the
    /// file - its lock let go, so the next sweep takes it out - never as extracts left unswept. Red where a name left is
    /// said as extracts the sweep did not remove.
    /// </summary>
    [Fact]
    public async Task AProcesssNameThatCouldNotBeTakenOut_IsSaidAsSuch_NeverAsExtractsLeft()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.DeleteFile) && arguments?[0] is string path && path.StartsWith(graph.Run.GraphSyncsDirectory, StringComparison.Ordinal))
            {
                throw new IOException("the disk is unwell");
            }
        };

        await graph.SyncAsync();

        var name = Assert.Single(Directory.EnumerateFiles(graph.Run.GraphSyncsDirectory));
        graph.Output.Received(1).Warn("graph", $"the codebase graph of 'run' still names this process among its syncs under way by '{name}', which could not be taken out: the disk is unwell. Its lock was let go, so the next sweep takes it out.");
        graph.Output.DidNotReceive().Warn("graph", Arg.Is<string>(said => said.Contains("keeps extracts no record names", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A view whose record could not be read while the base's sync held the views against its new manifest is said - a
    /// warning and a line of the sync log - and left to its next sync: the base's sync stands, every other view is held,
    /// and the process lets go of nothing else it holds, so its next sync of the base reads as many extracts as one before
    /// that, of the same change, did.
    /// </summary>
    [Fact]
    public async Task AViewWhoseRecordCouldNotBeRead_IsSaid_AndNothingElseIsLetGo()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        var v = await graph.WorktreeAsync("v");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        await graph.SyncViewAsync("w", w);
        await graph.SyncViewAsync("v", v);
        var record = graph.Run.GraphViewFile("w");
        var (extractReads, unwell) = (0, false);
        watch.Before = (method, arguments) =>
        {
            if (unwell && method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record)
            {
                throw new IOException("the disk is unwell");
            }

            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && path.StartsWith(graph.Run.GraphExtractsDirectory, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref extractReads);
            }
        };
        graph.Write("a.toy", "class A\nclass First\n");
        await graph.SyncAsync();
        var before = extractReads;
        var stood = graph.View("w").Base;
        unwell = true;
        graph.Write("a.toy", "class A\nclass Moved\n");

        var synced = await graph.SyncAsync();

        Assert.Equal(graph.Manifest().Digest, synced.Base);
        Assert.Equal(synced.Base, graph.View("v").Base);
        Assert.Equal(stood, graph.View("w").Base);
        graph.Output.Received(1).Warn("graph", $"the codebase graph's view 'w' of run 'run' stands as it was (graph#1): it was not held against the base's new manifest: '{record}', {OrchestrationStore.GraphViewKind}, could not be read: the disk is unwell. The base's sync went through; the view's next whole sync makes it again against the base as it stands.");
        graph.Output.Received(1).Warn("graph", OrchestrationStore.ViewsIndexUnkept(graph.Run, new GraphViewsIndexUnkept($"'{record}', {OrchestrationStore.GraphViewKind}, could not be read: the disk is unwell.", Left: null, Unread: false)));
        Assert.Equal("w", (string)System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!["view"]!);

        graph.Write("a.toy", "class A\nclass MovedAgain\n");
        Interlocked.Exchange(ref extractReads, 0);
        await graph.SyncAsync();

        Assert.Equal(before, extractReads);
    }

    /// <summary>
    /// A whole sync of one agent's view stands though another agent's view's record cannot be read, or does not read: the
    /// index of the views it makes whole is taken out and said with why, once, and the view is what its worktree holds. Red
    /// where the sync fails for an index it does not need.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AViewsWholeSync_ThatMeetsAnothersRecordThatCannotBeRead_Stands_AndSaysTheIndexWasTakenOut(bool torn)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        var v = await graph.WorktreeAsync("v");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        await graph.SyncViewAsync("w", w);
        await graph.SyncViewAsync("v", v);
        var record = graph.Run.GraphViewFile("w");
        var why = $"'{record}', {OrchestrationStore.GraphViewKind}, could not be read: the disk is unwell.";

        if (torn)
        {
            File.WriteAllText(record, "{");
            _ = graph.Store.ReadGraphViewOrNull(graph.Run, "w", out var unread);
            why = unread!.Cause;
        }
        else
        {
            watch.Before = (method, arguments) =>
            {
                if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record)
                {
                    throw new IOException("the disk is unwell");
                }
            };
        }

        Graph.WriteIn(v, "a.toy", "class A\nclass Av\n");

        var synced = await graph.SyncViewAsync("v", v);

        Assert.Equal(1, synced.Extracted);
        Assert.Equal(["a.toy"], graph.View("v").Files.Keys);
        Assert.False(File.Exists(graph.Run.GraphViewsIndexFile));
        graph.Output.Received(1).Warn("graph", OrchestrationStore.ViewsIndexUnkept(graph.Run, new GraphViewsIndexUnkept(why, Left: null, Unread: torn)));
    }

    /// <summary>
    /// A whole sync of a view makes the index of the views whole of their records, as the base's does: a view an earlier
    /// release's process wrote beside the index is named by it from then on, and said, once - by the sync itself, for it
    /// changed nothing, so no sweep follows it. Red where a view's whole sync leaves the index as it stood, or takes the
    /// record in without a word.
    /// </summary>
    [Fact]
    public async Task AViewsWholeSync_NamesInTheIndexOfTheViews_AViewAnEarlierReleaseWroteBesideIt_AndSaysSoOnce()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        Graph.WriteIn(w, "a.toy", "class A\nclass Aw\n");
        await graph.SyncViewAsync("w", w);
        JsonStateFile.Write(graph.Harness.FileSystem, graph.Run.GraphViewFile("old"), graph.View("w") with { Agent = "old", Writing = null }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);

        await graph.SyncViewAsync("w", w);

        Assert.NotNull(graph.View("old").Writing);
        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));

        await graph.SyncViewAsync("w", w);

        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));
    }

    /// <summary>
    /// A view's record an earlier release wrote that the sweep of a sync by paths took in before it met one that does not read
    /// is said all the same, once, though that sweep removed nothing: the index holds it from then on, so no later sweep says
    /// it. Red where what a sweep took in is said only where the sweep went through.
    /// </summary>
    [Fact]
    public async Task AViewTakenInByASweepThatThenMetARecordThatDoesNotRead_IsSaidOnce()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var (w, x) = (await graph.WorktreeAsync("w"), await graph.WorktreeAsync("x"));
        Graph.WriteIn(x, "a.toy", "class A\nclass Ax\n");
        await graph.SyncViewAsync("w", w);
        await graph.SyncViewAsync("x", x);

        // In the order the views are listed: one an earlier release wrote, then one that does not read.
        JsonStateFile.Write(graph.Harness.FileSystem, graph.Run.GraphViewFile("old"), graph.View("x") with { Agent = "old", Writing = null }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        File.WriteAllText(graph.Run.GraphViewFile("w"), "{");
        _ = graph.Store.ReadGraphViewOrNull(graph.Run, "w", out var unread);
        var kept = $"the codebase graph of 'run' keeps extracts no record names, which were not removed: {unread!.Cause} The next sync tries again.";
        Graph.WriteIn(x, "a.toy", "class A\nclass Ax2\n");

        _ = await graph.Service.SyncPathsAsync(graph.Request("x", x), ["a.toy"], TestContext.Current.CancellationToken);

        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));
        graph.Output.Received(1).Warn("graph", kept);

        Graph.WriteIn(x, "a.toy", "class A\nclass Ax3\n");
        _ = await graph.Service.SyncPathsAsync(graph.Request("x", x), ["a.toy"], TestContext.Current.CancellationToken);

        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));
        graph.Output.Received(2).Warn("graph", kept);
    }

    /// <summary>
    /// A view's record an earlier release wrote that the sweep of a sync by paths takes in, where the index of the views can be
    /// neither written nor taken out, is said once, as not taken on, with why - never as taken into the index, nor told again
    /// as its writing's; and the next sweep, the index writable again, takes the record in, written by then under a writing of
    /// its own, and says that. Red where the record is said taken in though the index did not take it on.
    /// </summary>
    [Fact]
    public async Task AViewTheIndexCouldNotTakeOnAsASweepTookItIn_IsSaidNotTakenOn_Once()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var x = await graph.WorktreeAsync("x");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        Graph.WriteIn(x, "a.toy", "class A\nclass Ax\n");
        await graph.SyncViewAsync("x", x);
        JsonStateFile.Write(graph.Harness.FileSystem, graph.Run.GraphViewFile("old"), graph.View("x") with { Agent = "old", Writing = null }, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        var (index, journal, old) = (graph.Run.GraphViewsIndexFile, graph.Run.GraphViewsIndexJournalFile, graph.Run.GraphViewFile("old"));
        var held = false;

        // The index is held from the sweep's first look at the old record on: the view's own record was written and taken on before.
        watch.Before = (method, arguments) =>
        {
            held |= arguments?[0] as string == old;

            if (held
                && method is nameof(IFileSystem.WriteAtomic) or nameof(IFileSystem.WriteAtomicIntoExisting) or nameof(IFileSystem.OpenForAppend) or nameof(IFileSystem.DeleteFile)
                && arguments?[0] is string path && (path == index || path == journal))
            {
                throw new IOException("the file is held");
            }
        };
        Graph.WriteIn(x, "a.toy", "class A\nclass Ax2\n");

        _ = await graph.Service.SyncPathsAsync(graph.Request("x", x), ["a.toy"], TestContext.Current.CancellationToken);
        watch.Before = null;

        graph.Output.Received(1).Warn("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true, untaken: "the file is held"));
        graph.Output.DidNotReceive().Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true));
        graph.Output.DidNotReceive().Warn("graph", OrchestrationStore.ViewNotTakenOn(graph.Run, "old", "the file is held"));

        Graph.WriteIn(x, "a.toy", "class A\nclass Ax3\n");
        _ = await graph.Service.SyncPathsAsync(graph.Request("x", x), ["a.toy"], TestContext.Current.CancellationToken);

        graph.Output.Received(1).Info("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: false));
        graph.Output.Received(1).Warn("graph", CodebaseGraphService.ViewUnnamed(graph.Run, "old", earlier: true, untaken: "the file is held"));
    }

    /// <summary>
    /// A view's drop that failed before all of it went leaves the view listed, its record there, so the next that drops the
    /// views gone tries it again and takes all of it out: what its resolvers keep of its tree first, the record last. Red
    /// where the record goes first, and what the resolvers keep stays for good.
    /// </summary>
    [Fact]
    public async Task ADropThatFailed_LeavesTheViewListed_AndIsTriedAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        await graph.SyncViewAsync("w", w);
        var kept = Path.Combine(graph.Run.GraphResolvedDirectory("w"), "toy", "kept.json");
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.WriteAllText(kept, "{}");
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.DeleteDirectory) && arguments?[0] as string == graph.Run.GraphResolvedDirectory("w"))
            {
                throw new IOException("a file there is held");
            }
        };

        var failed = await Assert.ThrowsAsync<IOException>(() => graph.DropAsync("w"));

        Assert.Equal("a file there is held", failed.Message);
        Assert.Equal(["w"], graph.Store.GraphViews(graph.Run));
        Assert.True(File.Exists(kept));

        watch.Before = null;
        await graph.DropAsync("w");

        Assert.Empty(graph.Store.GraphViews(graph.Run));
        Assert.False(Directory.Exists(graph.Run.GraphResolvedDirectory("w")));
    }

    /// <summary>
    /// Views that could not be listed while the base's sync made the index of the views whole, and held them against its new
    /// manifest, are said in a warning at each, and each is left to its next sync: the base's sync stands.
    /// </summary>
    [Fact]
    public async Task ViewsThatCouldNotBeListed_AreSaid_AndTheBasesSyncStands()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var w = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", w);
        var stood = graph.View("w").Base;

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var written = 0;
        watch.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.WriteAtomic) && arguments?[0] as string == graph.Run.GraphManifestFile)
            {
                Interlocked.Exchange(ref written, 1);
            }
        };
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.EnumerateFiles) && arguments?[0] as string == graph.Run.GraphViewsDirectory && Volatile.Read(ref written) == 1)
            {
                throw new IOException("the directory is unwell");
            }
        };
        graph.Write("a.toy", "class A\nclass Moved\n");

        var synced = await graph.WithFiles(files).SyncAsync();

        Assert.Equal(graph.Manifest().Digest, synced.Base);
        Assert.Equal(stood, graph.View("w").Base);
        graph.Output.Received(1).Warn("graph", "the codebase graph's views of run 'run' that this process does not hold stand as they were (graph#1): they could not be listed to be held against the base's new manifest: the directory is unwell. The base's sync went through; each view's next whole sync makes it again against the base as it stands.");
        graph.Output.Received(1).Warn("graph", OrchestrationStore.ViewsIndexUnkept(graph.Run, new GraphViewsIndexUnkept("the directory is unwell", Left: null, Unread: false)));
    }

    /// <summary>
    /// A file git finds clean is read under the blob the index holds, though git would clean what it holds otherwise - a CR
    /// LF file committed before its attributes said text: a read keeps it, every later sync reads nothing, and a check that
    /// asks git of it again - here once it could not be read - holds it to that blob as git does: never a file that changed
    /// while it was read, nor one read under another blob for the next sync to read again.
    /// </summary>
    [Fact]
    public async Task AFileGitFindsClean_IsKeptUnderTheIndexsBlob_ThoughGitWouldCleanItOtherwise()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.WithFiles(files);
        await graph.RunGitAsync("config", "core.autocrlf", "false");
        graph.Write("a.toy", "class A\r\nclass Crlf\r\n");
        File.SetLastWriteTimeUtc(Path.Combine(graph.Tree, "a.toy"), DateTime.UtcNow.AddHours(-1));
        await graph.CommitAsync();
        graph.Write(".gitattributes", "*.toy text eol=lf\n");
        await graph.CommitAsync();
        var indexed = (await graph.RunGitAsync("rev-parse", ":a.toy")).Trim();

        Assert.NotEqual(indexed, (await graph.RunGitAsync("hash-object", "a.toy")).Trim());
        Assert.Equal(string.Empty, await graph.RunGitAsync("status", "--porcelain", "--", "a.toy"));

        await graph.SyncAsync();

        Assert.Equal((CodeFileStates.Parsed, indexed), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Files["a.toy"].Blob));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Crlf");

        var reads = graph.Toy.Reads;
        var again = await graph.SyncAsync();

        Assert.Equal((0, reads), (again.Extracted, graph.Toy.Reads));

        // Read again whole, it could not be read once: the check that names it next asks git of it, and reads it again.
        var armed = 1;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "a.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                throw new IOException("the disk is unwell");
            }
        };
        await graph.SyncAsync(rebuild: true);
        Assert.Equal(CodeFileStates.Unreadable, graph.Manifest().Files["a.toy"].State);

        var check = await graph.CheckAsync(null, null, "a.toy");
        var after = await graph.SyncAsync();

        Assert.Equal((1, 1, 1, 0), (check.Checked, check.Hashed, check.Extracted, check.Removed));
        Assert.Equal((CodeFileStates.Parsed, indexed), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Files["a.toy"].Blob));
        Assert.Equal(0, after.Extracted);
    }

    /// <summary>
    /// A base a person has made again whole leaves each view as it is read, and marks itself: a view's next sync, of the whole tree or of a path, in this
    /// process or another, reads its own files anew and goes by the base's as they were bound again; the one after it reads none. A sync of the base
    /// that is no rebuild marks nothing. Red where a view keeps what it held before the rebuild, or reads its files at every sync after.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ABaseMadeAgainWhole_HasEachViewReadItsOwnFilesAnew_AtItsNextSync(bool paths, bool restarted)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var worktree = await graph.WorktreeAsync("one");
        await File.WriteAllTextAsync(Path.Combine(worktree, "a.toy"), "class A\nclass Own\n", TestContext.Current.CancellationToken);
        await graph.SyncViewAsync("one", worktree);
        Assert.Null(graph.Manifest().MadeAgain);

        await graph.SyncAsync(rebuild: true);
        var mark = graph.Manifest().MadeAgain;
        Assert.NotNull(mark);

        using (var read = (await graph.ReadOnlyAsync("one"))!)
        {
            Assert.Contains(read.Extract("a.toy")!.Nodes, node => node.Name == "Own");
        }

        graph.Write("a.toy", "class A\nclass More\n");
        await graph.SyncAsync();
        Assert.Equal(mark, graph.Manifest().MadeAgain);

        var now = restarted ? graph.Restarted() : graph;
        Assert.Equal(1, await AgainAsync());
        Assert.Equal(0, await AgainAsync());

        async Task<int> AgainAsync()
            => paths ? (await now.Service.SyncPathsAsync(now.Request("one", worktree), ["a.toy"], TestContext.Current.CancellationToken))!.Extracted : (await now.SyncViewAsync("one", worktree)).Extracted;
    }

    /// <summary>
    /// A file written while it was read keeps nothing, though it was put back as it was before git was asked of it again:
    /// its time moved while it was read, and the bytes read were none of what git lists.
    /// </summary>
    [Fact]
    public async Task AFileWrittenWhileItWasRead_KeepsNothing_ThoughItWasPutBackBeforeGitWasAskedAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("x.toy", "class X\n");
        await graph.CommitAsync();
        var path = Path.Combine(graph.Tree, "x.toy");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var armed = 1;

        // Written once it is open to be read; put back as it was once its read is done, before git is asked of it again.
        watch.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == path && Interlocked.Exchange(ref armed, 0) == 1)
            {
                File.WriteAllText(path, "class T\n");
            }
        };
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            File.WriteAllText(path, "class X\n");
            return real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2));
        });

        var synced = await graph.WithFiles(files).WithGit(git).SyncAsync();

        Assert.Equal([("x.toy", "it changed while it was read")], synced.Unreadable.Select(file => (file.Path, file.Why)));
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id is "toy:T" or "toy:X");
        Assert.DoesNotContain(graph.Extracts(), name => name.Contains("toy-1", StringComparison.Ordinal));
    }

    /// <summary>
    /// A file this process may not look at - denied, and its folder with it - ends no check of others: the tree keeps it as
    /// unreadable, saying why, as a sync's own read does, never as gone nor as it was read before, no dirtier for it; checked again
    /// so, nothing changes; and it is read again once it may be. Red where the look's denial ends the check (CheckAsync).
    /// </summary>
    [Fact]
    public async Task AFileACheckMayNotLookAt_IsKeptUnreadable_AndTheCheckGoesOn()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.WithFiles(files).SyncAsync();
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && arguments?[0] is string path && Path.GetFileName(path) == "a.toy")
            {
                throw new UnauthorizedAccessException("it is closed to this user");
            }
        };

        for (var turn = 0; turn < 2; turn++)
        {
            var check = await graph.CheckAsync(null, null, "a.toy", "b.toy");

            Assert.Equal((2, 0), (check.Checked, check.Removed));
            Assert.Null(check.Read.Extract("a.toy"));
            Assert.Equal(["toy:B"], check.Read.Extract("b.toy")!.Nodes.Select(node => node.Id));
            var kept = graph.Manifest();
            Assert.Equal((CodeFileStates.Unreadable, "it could not be read: it is closed to this user", false), (kept.Files["a.toy"].State, kept.Files["a.toy"].Why, kept.Dirty));
        }

        watch.Before = null;
        var read = await graph.CheckAsync(null, null, "a.toy");

        Assert.Equal(["toy:A"], read.Read.Extract("a.toy")!.Nodes.Select(node => node.Id));
        Assert.Equal((CodeFileStates.Parsed, false), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Dirty));
    }

    /// <summary>
    /// A file the tree could not read is read again by the next check that names it, though its blob did not move, as every
    /// sync reads such a file again: the tree takes it, and is no dirtier for it - git finds the file as HEAD holds it.
    /// </summary>
    [Fact]
    public async Task AFileThatCouldNotBeRead_IsReadAgainByACheck()
    {
        using var graph = await Graph.CreateAsync();
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var armed = 1;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "a.toy" && Interlocked.Exchange(ref armed, 0) == 1)
            {
                throw new IOException("the disk is unwell");
            }
        };

        await graph.WithFiles(files).SyncAsync();

        Assert.Equal((CodeFileStates.Unreadable, "it could not be read: the disk is unwell"), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Files["a.toy"].Why));

        var check = await graph.CheckAsync(null, null, "a.toy");

        Assert.Equal((1, 1, 1, 0), (check.Checked, check.Hashed, check.Extracted, check.Removed));
        Assert.Equal((CodeFileStates.Parsed, false), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Dirty));
        Assert.Equal(["toy:A"], check.Read.Extract("a.toy")!.Nodes.Select(node => node.Id));
    }

    /// <summary>
    /// A file a check reads again that still cannot be read, its blob as it was, changes nothing: no manifest, no event -
    /// and the tree is not made dirty - but the check's own line, which names the file it looked at and counts it unread.
    /// </summary>
    [Fact]
    public async Task AFileACheckStillCannotRead_ChangesNothing_ItsLineAloneWritten()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\nboom\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var written = File.ReadAllText(graph.Run.GraphManifestFile);
        var lines = graph.SyncLines().Count;
        var events = graph.Events.Count;
        var reads = graph.Toy.Reads;

        var check = await graph.CheckAsync(null, null, "a.toy");

        Assert.Equal((1, 1, 0, 0), (check.Checked, check.Hashed, check.Extracted, check.Removed));
        Assert.Equal(reads + 1, graph.Toy.Reads);
        Assert.Equal(written, File.ReadAllText(graph.Run.GraphManifestFile));
        Assert.Equal((lines + 1, events), (graph.SyncLines().Count, graph.Events.Count));
        var line = graph.Store.ReadGraphSyncs(graph.Run)[^1];
        Assert.Equal(("a.toy", 1, 0), (Assert.Single(line.Checked!), line.Unreadable, line.Listed));
        Assert.Equal((CodeFileStates.Unreadable, false), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Dirty));
    }

    /// <summary>
    /// A check's line counts the files the tree could not read as the line of the sync that left it did - a name its listing
    /// could not keep, which is no entry, among them: the one count of them is the tree's, which a check that changed
    /// nothing says of the tree as it was, and a check that moved a file carries, since it lists only files the tree keeps.
    /// Red where a check counts the entries alone, or a check's sync its own listing alone.
    /// </summary>
    [Fact]
    public async Task ACheck_CountsTheFilesItsTreeCouldNotRead_AsTheSyncThatLeftItDid_ANameItCouldNotKeepAmongThem()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("boom.toy", "boom\n");
        await graph.CommitAsync();
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var blob = (await graph.RunGitAsync("rev-parse", ":a.toy")).Trim();

        // git holds a file by a name the records cannot hold, as a machine that allows the name would have it.
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
            [.. await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)), new GitIndexEntry('H', "100644", blob, 0, new GitName(@"\Foo.toy", IsUtf8: true))]);

        var synced = await graph.WithGit(git).SyncAsync();
        var whole = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        _ = await graph.CheckAsync(null, null, "a.toy");
        var unchanged = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        graph.Write("b.toy", "class B\nclass Moved\n");
        _ = await graph.CheckAsync(null, null, "b.toy");
        var moved = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        Assert.Equal([@"\Foo.toy", "boom.toy"], synced.Unreadable.Select(file => file.Path));
        Assert.Equal(((bool?)true, (IReadOnlyList<string>?)null, 2), (whole.Whole, whole.Checked, whole.Unreadable));
        Assert.Equal(("a.toy", 2), (Assert.Single(unchanged.Checked!), unchanged.Unreadable));
        Assert.Equal(("b.toy", 2), (Assert.Single(moved.Checked!), moved.Unreadable));
    }

    /// <summary>
    /// A check on an agent's view counts the files its tree could not read as the view's sync did - a name its listing could
    /// not keep among them - as a check of the base does: a check that changed nothing says the view as it was, and one that
    /// moved a file carries the view's count, since it lists only files the view keeps. Red where a check on a view counts
    /// its own listing alone.
    /// </summary>
    [Fact]
    public async Task ACheckOnAView_CountsTheFilesItsTreeCouldNotRead_AsTheViewsSyncDid_ANameItCouldNotKeepAmongThem()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("boom.toy", "boom\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var blob = (await graph.RunGitAsync("rev-parse", ":a.toy")).Trim();

        // git holds a file by a name the records cannot hold, as a machine that allows the name would have it.
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
            [.. await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)), new GitIndexEntry('H', "100644", blob, 0, new GitName(@"\Foo.toy", IsUtf8: true))]);

        var synced = await graph.WithGit(git).SyncViewAsync("w", worktree);
        var whole = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        _ = await graph.CheckAsync("w", worktree, "a.toy");
        var unchanged = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        Graph.WriteIn(worktree, "b.toy", "class B\nclass Moved\n");
        _ = await graph.CheckAsync("w", worktree, "b.toy");
        var moved = graph.Store.ReadGraphSyncs(graph.Run)[^1];

        Assert.Contains(@"\Foo.toy", synced.Unreadable.Select(file => file.Path));
        Assert.Equal((whole.View, "a.toy", whole.Unreadable), (unchanged.View, Assert.Single(unchanged.Checked!), unchanged.Unreadable));
        Assert.Equal((whole.View, "b.toy", whole.Unreadable), (moved.View, Assert.Single(moved.Checked!), moved.Unreadable));
    }

    /// <summary>
    /// A file a check finds changed by a commit made since the view's sync leaves the view dirty, under the head that sync
    /// recorded: the check asks no head, and git finds the file clean against the new one, yet the view now holds what the
    /// head it records does not.
    /// </summary>
    [Fact]
    public async Task AFileACheckFindsCommittedSince_LeavesTheViewDirty_UnderTheHeadItsSyncRecorded()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        await graph.SyncViewAsync("w", worktree);
        var head = graph.View("w").Head;
        Assert.False(graph.View("w").Dirty);
        Graph.WriteIn(worktree, "a.toy", "class A\nclass Aye\n");
        await graph.Harness.CommitAllAsync(worktree, "change", TestContext.Current.CancellationToken);

        var check = await graph.CheckAsync("w", worktree, "a.toy");

        Assert.Equal(1, check.Extracted);
        Assert.Contains(check.Read.Symbols.Nodes, node => node.Id == "toy:Aye");
        Assert.Equal((head, true), (graph.View("w").Head, graph.View("w").Dirty));
    }

    /// <summary>
    /// A tracked file a check finds gone leaves the tree dirty: it lacks a file its HEAD holds, though no other file was
    /// listed to say so.
    /// </summary>
    [Fact]
    public async Task ATrackedFileACheckFindsGone_LeavesTheTreeDirty()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.False(graph.Manifest().Dirty);
        File.Delete(Path.Combine(graph.Tree, "b.toy"));

        var check = await graph.CheckAsync(null, null, "b.toy");

        Assert.Equal(1, check.Removed);
        Assert.DoesNotContain("b.toy", graph.Manifest().Files.Keys);
        Assert.True(graph.Manifest().Dirty);
    }

    /// <summary>
    /// A file truncated and written again whole while it was read, the same as before, keeps nothing: git finds it clean
    /// again and lists the blob it was read under, but what was read of it - the truncated file, which stood still while
    /// it was read - is none of it, and the file stands otherwise after the listing than its read saw.
    /// </summary>
    [Fact]
    public async Task AFileTruncatedAndWrittenAgainAsItWas_WhileItWasRead_KeepsNothing()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("x.toy", "class X\n");
        await graph.CommitAsync();
        var path = Path.Combine(graph.Tree, "x.toy");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var truncated = 1;
        var written = 1;

        // Truncated, and its first bytes written, as its read begins; written whole again, the same, before git is asked of
        // it once more.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && arguments?[0] as string == path && Interlocked.Exchange(ref truncated, 0) == 1)
            {
                File.WriteAllText(path, "cla");
            }
        };
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (Interlocked.Exchange(ref written, 0) == 1)
            {
                File.WriteAllText(path, "class X\n");
            }

            return real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2));
        });

        var synced = await graph.WithFiles(files).WithGit(git).SyncAsync();

        Assert.Equal([("x.toy", "it changed while it was read")], synced.Unreadable.Select(file => (file.Path, file.Why)));
        Assert.DoesNotContain(graph.Extracts(), name => name.Contains("toy-1", StringComparison.Ordinal));

        var again = await graph.SyncAsync();

        Assert.Equal(CodeFileStates.Parsed, graph.Manifest().Files["x.toy"].State);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:X");
        Assert.Equal(1, again.Extracted);
    }

    /// <summary>
    /// A file grown as it was looked at, and back as it was, is not kept as read under the blob git lists of it: it stands
    /// otherwise once the reads are done than when it was looked at.
    /// </summary>
    [Fact]
    public async Task AFileGrownAndBack_WhileItWasLookedAt_IsNotKeptAsRead()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("x.toy", "class X\n");
        await graph.CommitAsync();
        var path = Path.Combine(graph.Tree, "x.toy");
        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var looks = 0;

        // Grown just as it is looked at, and back just after.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && arguments?[0] as string == path && Interlocked.Increment(ref looks) == 1)
            {
                File.WriteAllText(path, new string('x', 200));
            }
        };
        watch.After = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.StandingOf) && arguments?[0] as string == path && Volatile.Read(ref looks) == 1)
            {
                File.WriteAllText(path, "class X\n");
            }
        };

        var synced = await graph.WithFiles(files).SyncAsync();

        Assert.Equal([("x.toy", "it changed while it was read")], synced.Unreadable.Select(file => (file.Path, file.Why)));
        Assert.Equal(CodeFileStates.Unreadable, graph.Manifest().Files["x.toy"].State);
    }

    /// <summary>
    /// Many files read are listed again by one listing of the whole tree, never by their paths a command line's worth at a
    /// time - each of which has git read the whole index - and the listing after the reads asks no HEAD.
    /// </summary>
    [Fact]
    public async Task ManyFilesRead_AreListedAgainByOneListingOfTheTree()
    {
        using var graph = await Graph.CreateAsync();

        for (var at = 0; at < 450; at++)
        {
            graph.Write($"f/{at:D3}.toy", $"class F{at}\n");
        }

        await graph.CommitAsync();
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);

        var synced = await graph.WithGit(git).SyncAsync();

        Assert.Equal(451, synced.Extracted);
        Assert.Equal(2, git.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(IGitClient.ListIndexAsync) && ListsWhole(call)));
        Assert.DoesNotContain(git.ReceivedCalls(), ListsPaths);
        Assert.Equal(1, git.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(IGitClient.ResolveCommitAsync)));
    }

    /// <summary>
    /// Many files read by a sync by paths are listed again by their paths, never by a listing of the tree: a file it was not
    /// given, which git could not hash, fails nothing.
    /// </summary>
    [Fact]
    public async Task ManyFilesReadByASyncByPaths_AreListedAgainByTheirPaths_AndNoFileItWasNotGivenFailsIt()
    {
        using var graph = await Graph.CreateAsync();
        var paths = Enumerable.Range(0, 450).Select(at => $"f/{at:D3}.toy").ToArray();

        foreach (var path in paths)
        {
            graph.Write(path, "class F\n");
        }

        await graph.CommitAsync();
        await graph.SyncAsync();

        foreach (var path in paths)
        {
            graph.Write(path, "class F\nclass G\n");
        }

        graph.Write("locked.toy", "class L\n");
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        git.HashWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
            call.ArgAt<IReadOnlyList<string>>(1).Contains("locked.toy")
                ? Task.FromException<IReadOnlyList<string?>>(new HarnessException(HarnessExit.CommandFailed, "error: unable to open 'locked.toy': Permission denied"))
                : real.HashWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));

        var synced = (await graph.WithGit(git).SyncPathsAsync(paths))!;

        Assert.Equal((450, 450), (synced.Listed, synced.Extracted));
        Assert.DoesNotContain(git.ReceivedCalls(), ListsWhole);
        Assert.DoesNotContain("locked.toy", graph.Manifest().Files.Keys);
    }

    /// <summary>
    /// A sync by paths of a tree whose HEAD moved since its last sync takes every path the commits between changed too: a
    /// commit made in the tree meanwhile that touched no path given leaves no file as the older commit held it under the
    /// newer head - and its line names each as a path it took, after those it was given.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_TakesEveryPathACommitMadeSinceItsLastSyncChanged()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("c.toy", "class C\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Write("b.toy", "class B\nclass Bee\n");
        File.Delete(Path.Combine(graph.Tree, "c.toy"));
        await graph.CommitAsync();
        graph.Write("a.toy", "class A\nclass Aye\n");

        var synced = (await graph.SyncPathsAsync("a.toy"))!;

        Assert.Equal((3, 2, 1), (synced.Listed, synced.Extracted, synced.Removed));
        Assert.Equal(await graph.HeadAsync(), graph.Manifest().Head);
        Assert.Equal(["README.md", "a.toy", "b.toy"], graph.Manifest().Files.Keys.Order(StringComparer.Ordinal));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Bee");
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id == "toy:C");
        Assert.Equal(["a.toy", "b.toy", "c.toy"], graph.Store.ReadGraphSyncs(graph.Run)[^1].Took!);
    }

    /// <summary>
    /// A whole sync asks HEAD before it lists the tree: a commit landing while the tree is listed leaves the older head
    /// recorded, never one newer than what was listed, so the next sync by paths takes what that commit changed.
    /// </summary>
    [Fact]
    public async Task ACommitLandingWhileAWholeSyncLists_IsTakenByTheNextSyncByPaths()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var committed = false;

        // As the whole tree's working files are listed, b.toy is changed and committed.
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var working = await real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));

            if (!committed)
            {
                committed = true;
                graph.Write("b.toy", "class B\nclass Bee\n");
                await graph.CommitAsync();
            }

            return working;
        });

        await graph.WithGit(git).SyncAsync();
        graph.Write("a.toy", "class A\nclass Aye\n");

        await graph.SyncPathsAsync("a.toy");

        Assert.True(committed);
        Assert.Equal(await graph.HeadAsync(), graph.Manifest().Head);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Bee");
    }

    /// <summary>
    /// A sync by paths of a tree whose last sync recorded a commit the repository no longer holds - amended, and pruned -
    /// cannot be told what changed since: the tree is synced whole.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_WhoseRecordedCommitIsNoLongerHeld_SyncsTheTreeWhole()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var recorded = graph.Manifest().Head!;
        graph.Write("b.toy", "class B\nclass Bee\n");
        await graph.RunGitAsync("commit", "--quiet", "--all", "--amend", "--no-edit");
        await graph.RunGitAsync("reflog", "expire", "--expire=now", "--all");
        await graph.RunGitAsync("gc", "--quiet", "--prune=now");
        Assert.Null(await graph.Harness.GitClient.ResolveCommitAsync(graph.Tree, recorded, TestContext.Current.CancellationToken));

        var synced = (await graph.SyncPathsAsync("a.toy"))!;

        Assert.Equal((3, 1), (synced.Listed, synced.Extracted));
        Assert.Equal(await graph.HeadAsync(), graph.Manifest().Head);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:Bee");
    }

    /// <summary>
    /// A sync by paths after a commit asks git what the two commits hold differently, and only that: whether the first is
    /// still held is asked where git failed to compare them, and a failure that is not its loss ends the sync with git's
    /// words. Red where the first is asked for before every comparison, or where any failure is taken for its loss.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsAfterACommit_AsksWhetherTheRecordedOneIsHeld_OnlyWhereGitFailedToCompareThem()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var recorded = graph.Manifest().Head!;
        graph.Write("a.toy", "class A\nclass Bee\n");
        await graph.CommitAsync();
        var git = Forwarding(graph.Harness.GitClient);

        await graph.WithGit(git).SyncPathsAsync("a.toy");

        Assert.Equal(await graph.HeadAsync(), graph.Manifest().Head);
        await git.DidNotReceive().ResolveCommitAsync(Arg.Any<string>(), recorded, Arg.Any<CancellationToken>());

        var held = graph.Manifest().Head!;
        graph.Write("a.toy", "class A\nclass Cee\n");
        await graph.CommitAsync();
        git.ListNamesChangedBetweenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<GitName>>(new HarnessException(HarnessExit.FileFailed, "Could not read what changed: the disk failed")));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.SyncPathsAsync("a.toy"));

        Assert.Equal((HarnessExit.FileFailed, $"git could not list '{graph.Tree}' for the codebase graph: Could not read what changed: the disk failed."), (refused.ExitCode, refused.Message));
        await git.Received(1).ResolveCommitAsync(Arg.Any<string>(), held, Arg.Any<CancellationToken>());
        Assert.Equal(held, graph.Manifest().Head);
    }

    /// <summary>
    /// A view whose record does not read while the process holds it, when the base moves, is let go: no later check of it
    /// stands on a base the process no longer holds - the check syncs it whole first, from its worktree.
    /// </summary>
    [Fact]
    public async Task AViewWhoseRecordDoesNotRead_WhenTheBaseMoves_IsLetGo_AndItsNextCheckMakesItAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\n");
        await graph.SyncViewAsync("w", worktree);
        var record = graph.Run.GraphViewFile("w");
        File.WriteAllText(record, File.ReadAllText(record).Replace($"\"schema\":{CodeGraphManifest.CurrentSchema},", "\"schema\":99,", StringComparison.Ordinal));
        Assert.Contains("\"schema\":99,", File.ReadAllText(record), StringComparison.Ordinal);
        graph.Write("a.toy", "class A\nclass Moved\n");
        await graph.SyncAsync();
        Graph.WriteIn(worktree, "b.toy", "class B\nclass Bee\n");

        var check = await graph.CheckAsync("w", worktree, "b.toy");

        Assert.Equal(graph.Manifest().Digest, graph.View("w").Base);
        Assert.Contains(check.Read.Extract("b.toy")!.Nodes, node => node.Id == "toy:Bee");
    }

    /// <summary>
    /// A file gone between the listing's look at it and git's hash of it fails nothing but its own answer: it is said gone
    /// when it was read, and the sync goes on with every other file of its batch.
    /// </summary>
    [Fact]
    public async Task AFileGoneWhileGitHashedIt_IsSaidGone_AndTheSyncGoesOn()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        graph.Write("c.toy", "class C\n");
        var real = graph.Harness.GitClient;
        var git = Forwarding(real);
        var armed = 1;
        git.HashWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (Interlocked.Exchange(ref armed, 0) == 1)
            {
                File.Delete(Path.Combine(graph.Tree, "b.toy"));
            }

            return real.HashWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2));
        });

        var synced = await graph.WithGit(git).SyncAsync();

        Assert.Equal(["README.md", "a.toy", "c.toy"], graph.Manifest().Files.Keys);
        Assert.Equal([("b.toy", "it was gone when it was read")], synced.Unreadable.Select(file => (file.Path, file.Why)));
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:C");
    }

    /// <summary>
    /// The paths a sparse checkout leaves out are looked at no further than their directory, once a directory: neither
    /// their file nor a link is looked for where their directory is not there - none can be in it - and both are where it
    /// stands.
    /// </summary>
    [Fact]
    public async Task APathASparseCheckoutLeftOut_IsLookedAtNoFurtherThanItsDirectory()
    {
        using var graph = await Graph.CreateAsync();
        string[] gone = ["gone/one.toy", "gone/two.toy", "gone/deep/three.toy"];

        foreach (var path in gone.Append("kept/four.toy").Append("kept/five.toy"))
        {
            graph.Write(path, "class X\n");
        }

        await graph.CommitAsync();
        await graph.RunGitAsync(["update-index", "--skip-worktree", .. gone, "kept/four.toy"]);
        Directory.Delete(Path.Combine(graph.Tree, "gone"), recursive: true);
        File.Delete(Path.Combine(graph.Tree, "kept", "four.toy"));

        var (files, watch) = Watched.Over(graph.Harness.FileSystem);
        var resolved = new ConcurrentQueue<string>();
        var stood = new ConcurrentQueue<string>();
        var looked = new ConcurrentQueue<string>();
        watch.Before = (method, arguments) =>
        {
            if (arguments?[0] is not string path || !path.StartsWith(graph.Tree, StringComparison.Ordinal) || path.Length == graph.Tree.Length)
            {
                return;
            }

            var relative = Path.GetRelativePath(graph.Tree, path).Replace('\\', '/');
            (method switch
            {
                nameof(IFileSystem.ResolveLinks) => resolved,
                nameof(IFileSystem.DirectoryExists) => stood,
                nameof(IFileSystem.FileExists) => looked,
                _ => null,
            })?.Enqueue(relative);
        };

        await graph.WithFiles(files).SyncAsync();

        Assert.Equal(["README.md", "kept/five.toy"], graph.Manifest().Files.Keys);
        Assert.DoesNotContain(resolved, path => path.StartsWith("gone", StringComparison.Ordinal));
        Assert.DoesNotContain(looked, path => path.StartsWith("gone", StringComparison.Ordinal));
        Assert.Contains("kept/four.toy", resolved);
        Assert.Contains("kept/four.toy", looked);
        Assert.Equal(["gone", "gone/deep", "kept"], stood.Where(path => path.StartsWith("gone", StringComparison.Ordinal) || path.StartsWith("kept", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>A path a sparse checkout left out, where a link leading nowhere now stands, is in the graph as a link.</summary>
    [Fact]
    public async Task APathASparseCheckoutLeftOut_WhereALinkLeadingNowhereStands_IsALink()
    {
        using var graph = await Graph.CreateAsync();
        using var outside = new TempDirectory();
        graph.Write("kept/four.toy", "class Four\n");
        await graph.CommitAsync();
        await graph.RunGitAsync("update-index", "--skip-worktree", "kept/four.toy");
        File.Delete(Path.Combine(graph.Tree, "kept", "four.toy"));
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(graph.Tree, "kept", "four.toy"), Path.Combine(outside.Path, "none.toy")));

        await graph.SyncAsync();

        Assert.Equal(CodeFileStates.Link, graph.Manifest().Files["kept/four.toy"].State);
    }

    /// <summary>
    /// Whether <paramref name="call"/> lists the whole tree - the index or its working files - rather than paths it names: told
    /// by what the listing is given second, never by how many arguments it took, which an optional one changes.
    /// </summary>
    private static bool ListsWhole(NSubstitute.Core.ICall call)
        => call.GetMethodInfo() is { Name: nameof(IGitClient.ListIndexAsync) or nameof(IGitClient.ListWorkingFilesAsync) } listing
            && listing.GetParameters()[1].ParameterType == typeof(CancellationToken);

    /// <summary>Whether <paramref name="call"/> lists the paths it names - of the index or of the working files - and not the whole tree.</summary>
    private static bool ListsPaths(NSubstitute.Core.ICall call)
        => call.GetMethodInfo() is { Name: nameof(IGitClient.ListIndexAsync) or nameof(IGitClient.ListWorkingFilesAsync) } listing
            && listing.GetParameters()[1].ParameterType == typeof(IReadOnlyList<string>);

    /// <summary>A git client that hands every call a sync makes to <paramref name="real"/>, for a test to answer otherwise in part.</summary>
    internal static IGitClient Forwarding(IGitClient real)
    {
        var git = Substitute.For<IGitClient>();
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call => real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call => real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));
        git.ResolveCommitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ResolveCommitAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<CancellationToken>(2)));
        git.ListNamesChangedBetweenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListNamesChangedBetweenAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<CancellationToken>(3)));
        git.HashWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call => real.HashWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));

        // The two told by one git, asked of what stands for each here: a test that answers one otherwise answers both.
        git.ListWorkingFilesAtHeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var head = await git.ResolveCommitAsync(call.ArgAt<string>(0), "HEAD", call.ArgAt<CancellationToken>(1));
            return (await git.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)), head);
        });
        return git;
    }

    /// <summary>
    /// A resolver of a language no implementation of the graph reads is wiring that could bind no file: the service refuses
    /// it, naming its language, where it is made - never passing over it in silence at each sync - and takes each of this
    /// build's with this build's implementations, and one that binds several languages with an implementation of one of them.
    /// </summary>
    [Fact]
    public void AResolverOfALanguageNoImplementationReads_IsRefused_NamingItsLanguage()
    {
        var harness = new HarnessFactory();
        var resolvers = CodeGraphResolvers.OfThisBuild(harness.ProcessRunner, harness.FileSystem, harness.OrchestrationStore, TestHost.System);

        var refused = Assert.Throws<ArgumentException>(() => new CodebaseGraphService(harness.GitClient, harness.FileSystem, harness.OrchestrationStore, new CodeGraphExtractors([new ListedExtractor(), new MarkdownExtractor()]), harness.Platform, new RunningToolDouble(), harness.Output, TimeProvider.System, resolvers, harness.GraphToolchains(harness.FileSystem)));

        Assert.StartsWith($"the resolver of the language '{CodeGraphResolvers.LanguagesOfThisBuild[0]}' binds files no implementation of the graph reads", refused.Message, StringComparison.Ordinal);
        Assert.NotNull(new CodebaseGraphService(harness.GitClient, harness.FileSystem, harness.OrchestrationStore, CodeGraphExtractors.OfThisBuild, harness.Platform, new RunningToolDouble(), harness.Output, TimeProvider.System, resolvers, harness.GraphToolchains(harness.FileSystem)));

        var several = new CodeGraphResolvers([resolvers.All.First(resolver => resolver.Languages.Count > 1)], harness.ProcessRunner);
        Assert.NotNull(new CodebaseGraphService(harness.GitClient, harness.FileSystem, harness.OrchestrationStore, new CodeGraphExtractors([new CSharpExtractor(), new ListedExtractor(), new MarkdownExtractor()]), harness.Platform, new RunningToolDouble(), harness.Output, TimeProvider.System, several, harness.GraphToolchains(harness.FileSystem)));
    }

    /// <summary>
    /// The real file system, on which <see cref="Then"/> runs once, just after the next read of <paramref name="path"/>'s
    /// bytes is done - every byte taken and the file let go - so what another process does after a read is scripted by its
    /// place alone.
    /// </summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="path">The file whose next read it follows.</param>
    private sealed class AfterRead(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        private Action? _then;

        /// <summary>What runs after the next read of the file; null once it ran, or where none is to.</summary>
        public Action? Then
        {
            get => Volatile.Read(ref _then);
            set => Volatile.Write(ref _then, value);
        }

        public override Stream OpenRead(string opened)
        {
            if (opened != path || Interlocked.Exchange(ref _then, null) is not { } then)
            {
                return base.OpenRead(opened);
            }

            var bytes = new MemoryStream();

            using (var stream = base.OpenRead(opened))
            {
                stream.CopyTo(bytes);
            }

            bytes.Position = 0;
            then();
            return bytes;
        }
    }

    /// <summary>A file system that hands every call to another, and lets a test act before and after each.</summary>
    public class Watched : System.Reflection.DispatchProxy
    {
        private IFileSystem _inner = null!;

        /// <summary>Called before each call, with its method's name and its arguments.</summary>
        public Action<string, object?[]?>? Before { get; set; }

        /// <summary>Called after each call that returned, with its method's name and its arguments.</summary>
        public Action<string, object?[]?>? After { get; set; }

        public static (IFileSystem Files, Watched Watch) Over(IFileSystem inner)
        {
            var files = Create<IFileSystem, Watched>();
            var watch = (Watched)(object)files;
            watch._inner = inner;
            return (files, watch);
        }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            Before?.Invoke(targetMethod.Name, args);

            try
            {
                var result = targetMethod.Invoke(_inner, args);
                After?.Invoke(targetMethod.Name, args);
                return result;
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }
}
