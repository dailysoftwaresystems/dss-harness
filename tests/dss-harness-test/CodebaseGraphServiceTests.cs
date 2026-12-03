using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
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
        Assert.Equal("9.9.9", manifest.Tool);
        Assert.Equal(graph.Tree, manifest.Tree);
        Assert.Equal(manifest.Digest, symbols.Graph);
        Assert.Contains(symbols.Edges, edge => edge is { From: "toy:A", To: "toy:B", Kind: CodeEdgeKinds.Instantiates, Confidence: CodeConfidences.Unique });
        Assert.Equal(4, graph.Extracts().Count);

        var line = Assert.Single(graph.SyncLines());
        Assert.Contains("\"why\":\"graph#1\"", line, StringComparison.Ordinal);
        Assert.Contains("\"extracted\":4", line, StringComparison.Ordinal);
        var told = Assert.Single(graph.Events.OfType<GraphSynced>());
        Assert.Equal((graph.Run.GraphDirectory, CodebaseGraphService.BaseView, "graph#1", 5, 4, 0, 0), (told.Graph, told.View, told.Why, told.Listed, told.Extracted, told.Reused, told.Removed));
    }

    /// <summary>A sync of a tree that has not changed reads no file, and keeps the link result it has.</summary>
    [Fact]
    public async Task ASyncOfAnUnchangedTree_ReadsNoFile()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var reads = graph.Toy.Reads;
        var symbols = File.ReadAllText(graph.Run.GraphSymbolsFile);

        var synced = await graph.SyncAsync();

        Assert.Equal((0, 2, 0), (synced.Extracted, synced.Reused, synced.Hashed));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal(symbols, File.ReadAllText(graph.Run.GraphSymbolsFile));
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
        Assert.DoesNotContain(graph.Extracts(), name => name.EndsWith(".toy-1.json", StringComparison.Ordinal));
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
        graph.Over(new PythonExtractor(), new PyprojectExtractor(), new ListedExtractor(), new MarkdownExtractor());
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
    /// no file, and an agent's view is linked under the policies its base was synced by.
    /// </summary>
    [Fact]
    public async Task AChangedKeyNaming_LinksAgainReadingNoFile_AndAViewJoinsUnderItsBases()
    {
        const string Key = "json:app.json#calling_convention";
        const string Property = "csharp:Reader.CallingConvention";

        using var graph = await Graph.CreateAsync();
        graph.Write("app.json", "{ \"calling_convention\": \"cdecl\" }\n");
        graph.Write("Reader.cs", "class Reader\n{\n}\n");
        graph.Write("Other.cs", "class Other\n{\n    public string CallingConvention { get; set; }\n}\n");
        await graph.CommitAsync();
        await graph.Over(new CSharpExtractor(), new JsonExtractor(), new ListedExtractor(), new MarkdownExtractor()).SyncAsync();

        Assert.DoesNotContain(graph.Symbols().Edges, edge => edge is { To: Key, Kind: CodeEdgeKinds.Uses });

        var snake = await graph.Shaped(CodebaseGraphShape.Of(null, null, null, null, null, keyNaming: [CodebaseGraphShape.SnakeCase])).SyncAsync();

        Assert.Equal(0, snake.Extracted);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "csharp:Other.CallingConvention", To: Key, Kind: CodeEdgeKinds.Uses });

        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "Reader.cs", "class Reader\n{\n    public string CallingConvention { get; set; }\n}\n");
        await graph.SyncViewAsync("w", worktree);
        var read = (await graph.CheckAsync("w", worktree, "Reader.cs")).Read;

        Assert.Contains(read.Symbols.Edges, edge => edge is { From: Property, To: Key, Kind: CodeEdgeKinds.Uses, Confidence: CodeConfidences.Candidates });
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
    /// A link result another linker's revision made is linked again by the next process, though no file changed, and no
    /// file is read again: the manifest still reads, and only the link result names the linker.
    /// </summary>
    [Fact]
    public async Task ALinkResultOfAnotherLinker_IsLinkedAgain_AndNoFileIsReadAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\ncall B\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Store.WriteGraphSymbols(graph.Run, graph.Symbols() with { Linker = CodeGraphLinker.Revision + 1, Edges = [] });
        var reads = graph.Toy.Reads;

        var synced = await graph.Restarted().SyncAsync();

        Assert.Equal((0, 3, null), (synced.Extracted, synced.Reused, synced.Rebuilt));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Equal(CodeGraphLinker.Revision, graph.Symbols().Linker);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:B", Kind: CodeEdgeKinds.Instantiates });
        Assert.Equal(graph.Manifest().Digest, graph.Symbols().Graph);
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
        File.SetLastWriteTimeUtc(graph.Run.GraphSymbolsFile, DateTime.UnixEpoch);
        await graph.SyncAsync(rebuild: true);

        Assert.NotEqual(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(graph.Run.GraphSymbolsFile));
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

        var side = new OrchestratorLayout("t1", Path.Combine(graph.Layout.SideTasksDirectory, "t1"));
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
        graph.Write(".mutations/former/b.toy", "class FormerWorker\n");
        graph.Write("debug.log", "noise\n");

        var synced = await graph.SyncAsync();

        Assert.Equal([".gitignore", ".harness-config/runner/actions/corpus/run.toy", "README.md"], graph.Manifest().Files.Keys);
        Assert.False(synced.Dirty);
        Assert.DoesNotContain(graph.Symbols().Nodes, node => node.Id is "toy:Worker" or "toy:FormerWorker" or "toy:Prompted");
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
    /// An extract that does not read is made again from its file while linking, never linked as it is, by a process that
    /// holds no link of the graph: one that does links from what it holds, and reads no extract back.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_IsMadeAgainWhileLinking()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var name = graph.Manifest().Files["src/a.toy"].Extract!;
        File.WriteAllText(graph.Run.GraphExtractFile(name), "not json");

        graph.Write("src/b.toy", "class B\nclass C\n");
        var held = await graph.SyncAsync();

        Assert.Equal((1, 2, 3), (held.Extracted, held.Reused, held.Files));

        graph.Write("src/b.toy", "class B\nclass D\n");
        var synced = await graph.Restarted().SyncAsync();

        // The file made again is counted read, and no longer kept: every file is counted once.
        Assert.Equal((2, 1, 3), (synced.Extracted, synced.Reused, synced.Files));
        Assert.Contains("\"extracted\":2,\"reused\":1", graph.SyncLines()[^1], StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
        Assert.NotNull(graph.Store.ReadGraphExtract(graph.Run.GraphExtractFile(name)));
    }

    /// <summary>
    /// An extract that reads, but as another file's - its path or its blob not the ones its name is made of - is made again
    /// from its file while linking, never linked as the file's.
    /// </summary>
    [Fact]
    public async Task AnExtractThatIsAnotherFiles_IsMadeAgainWhileLinking()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("src/a.toy", "class A\n");
        graph.Write("src/b.toy", "class B\n");
        graph.Write("src/c.toy", "class C\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var files = graph.Manifest().Files;
        File.Copy(graph.Run.GraphExtractFile(files["src/a.toy"].Extract!), graph.Run.GraphExtractFile(files["src/b.toy"].Extract!), overwrite: true);
        graph.Write("src/c.toy", "class C\nclass Cee\n");
        var reads = graph.Toy.Reads;

        var synced = await graph.Restarted().SyncAsync();

        Assert.Equal((2, 2), (synced.Extracted, synced.Reused));
        Assert.Equal(reads + 2, graph.Toy.Reads);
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

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.StartsWith($"git could not list '{graph.Tree}' for the codebase graph: Could not resolve 'HEAD': ", refused.Message, StringComparison.Ordinal);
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
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<GitIndexEntry>>(new DssHarness.Core.Processes.ExecutableNotFoundException("git")));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => graph.WithGit(git).SyncAsync());

        Assert.Equal(HarnessExit.ToolMissing, refused.ExitCode);
        Assert.Equal($"git did not answer while the codebase graph listed '{graph.Tree}': Executable 'git' was not found on PATH.", refused.Message);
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

        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            lock (gate)
            {
                most = Math.Max(most, ++listing);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(150), call.ArgAt<CancellationToken>(1));
            return await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));
        });
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var working = await real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));

            lock (gate)
            {
                listing--;
            }

            return working;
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
        graph.Store.WriteGraphManifest(graph.Run, manifest with { Files = files, Digest = CodeGraphManifest.DigestOf(manifest.Extractors, files) });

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

            if (!seen.TryAdd(CodeGraphIds.Sha256(path)[..8], path))
            {
                colliding = (seen[CodeGraphIds.Sha256(path)[..8]], path);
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
        Assert.Equal(CodeGraphIds.Sha256(first)[..8], CodeGraphIds.Sha256(second)[..8]);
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
    /// A manifest an earlier build wrote, naming each extract by the first eight characters of its path's digest, still
    /// reads - its extracts served as they are - and its next sync reads each file again, naming its extract by the whole
    /// digest. Red with an extract name other than the one made now refused.
    /// </summary>
    [Fact]
    public async Task AManifestThatNamesItsExtractsAsAnEarlierBuildDid_StillReads_AndItsNextSyncNamesThemWhole()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        // The manifest as an earlier build wrote it: the extract under the name it gave.
        var manifest = graph.Manifest();
        var entry = manifest.Files["a.toy"];
        var earlier = CodeGraphIds.EarlierExtractName(entry.Blob!, "a.toy", "toy", graph.Toy.Version);
        Directory.CreateDirectory(Path.GetDirectoryName(graph.Run.GraphExtractFile(earlier))!);
        File.Copy(graph.Run.GraphExtractFile(entry.Extract!), graph.Run.GraphExtractFile(earlier));
        var files = new SortedDictionary<string, CodeGraphFileEntry>(manifest.Files.ToDictionary(), StringComparer.Ordinal) { ["a.toy"] = entry with { Extract = earlier } };
        graph.Store.WriteGraphManifest(graph.Run, manifest with { Files = files, Digest = CodeGraphManifest.DigestOf(manifest.Extractors, files) });

        Assert.NotNull(await graph.Restarted().ReadOnlyAsync());

        var synced = await graph.SyncAsync();

        Assert.Equal(1, synced.Extracted);
        Assert.Equal(CodeGraphIds.ExtractName(entry.Blob!, "a.toy", "toy", graph.Toy.Version), graph.Manifest().Files["a.toy"].Extract);
        Assert.Contains(graph.Symbols().Nodes, node => node.Id == "toy:A");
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
        Assert.Equal(["base", "w", "w"], graph.SyncLines().Select(line => (string)System.Text.Json.Nodes.JsonNode.Parse(line)!["view"]!));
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

        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var tree = call.ArgAt<string>(0);

            lock (gate)
            {
                listing[tree] = listing.GetValueOrDefault(tree) + 1;
                mostOfOne = Math.Max(mostOfOne, listing[tree]);
                most = Math.Max(most, listing.Values.Sum());
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), call.ArgAt<CancellationToken>(1));
            return await real.ListIndexAsync(tree, call.ArgAt<CancellationToken>(1));
        });

        // A whole listing ends with its working files.
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            var working = await real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));

            lock (gate)
            {
                listing[call.ArgAt<string>(0)]--;
            }

            return working;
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
    /// sync takes the tree as its records say and links it whole.
    /// </summary>
    [Fact]
    public async Task WhatASyncThatDidNotEndRead_IsRemovedAtItsEnd_AndTheNextTakesTheRecords()
    {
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
                throw new IOException("the disk is full");
            }
        };
        graph.Write("a.toy", "class A\nclass Aye\n");
        graph.Write("b.toy", "class B\nclass Bee\n");

        await Assert.ThrowsAsync<IOException>(() => graph.SyncAsync());

        Assert.Equal(held, graph.Extracts());

        watch.Before = null;
        var again = await graph.SyncAsync();

        Assert.True(first.Resolved > 0);
        Assert.Equal(first.Resolved, again.Resolved);
    }

    /// <summary>
    /// A sync links again only what its change could have changed, in the process that linked the tree before: the first
    /// finds every reference; one of a file whose calls alone changed finds its own again; one that adds a name finds again
    /// the reference naming it - each as its sync line says; and a process begun again over a tree that did not change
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

        Assert.Equal((5, 1, 1), (whole.Resolved, own.Resolved, named.Resolved));
        Assert.Null(restarted.Resolved);
        Assert.Contains("\"resolved\":5", graph.SyncLines()[0], StringComparison.Ordinal);
        Assert.Contains("\"resolved\":1", graph.SyncLines()[1], StringComparison.Ordinal);
        Assert.DoesNotContain("\"resolved\"", graph.SyncLines()[3], StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:Fresh" });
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
                Assert.True(moved.Wait(TimeSpan.FromSeconds(30)));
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
        Assert.True(read.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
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
                await listed.Task.WaitAsync(TimeSpan.FromSeconds(30), call.ArgAt<CancellationToken>(1));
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
                await looked.Task.WaitAsync(TimeSpan.FromSeconds(30), call.ArgAt<CancellationToken>(2));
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
        Graph.WriteIn(worktree, "y.toy", "class Y\nhold\n");
        await graph.SyncAsync();
        var held = graph.Extracts().Count;

        using var gate = new ManualResetEventSlim();
        graph.Toy.Gate = gate;
        var view = Task.Run(() => graph.SyncViewAsync("w", worktree), TestContext.Current.CancellationToken);
        Assert.True(graph.Toy.Holding.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        // x's extract is written before y is read, which waits: the first sync of another view ends meanwhile - one that
        // replaced a record it did not hold, after which a sweep is owed, and that waits for no other view's gate.
        var deadline = DateTime.UtcNow.AddSeconds(30);

        while (graph.Extracts().Count <= held && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await graph.SyncViewAsync("v", other);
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
    /// held up until the newer has held every view against its own manifest, holds none.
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

        // The first base sync, once it has moved the base, is held where it looks for the views to hold against it.
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.DirectoryExists) && arguments?[0] as string == graph.Run.GraphViewsDirectory && Interlocked.Exchange(ref armed, 0) == 1)
            {
                holding.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(30)));
            }
        };

        graph.WithFiles(files);
        graph.Write("a.toy", "class A\nclass One\n");
        var older = Task.Run(() => graph.SyncAsync(), TestContext.Current.CancellationToken);
        Assert.True(holding.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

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
                await started.Task.WaitAsync(TimeSpan.FromSeconds(30), call.ArgAt<CancellationToken>(1));
                graph.Write("main.toy", $"class Main{Interlocked.Increment(ref listings)}\n");
            }

            return await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));
        });

        graph.WithGit(git);
        var syncs = trees.Select(tree => graph.SyncViewAsync(tree.Key, tree.Value)).ToList();
        started.SetResult();
        await Task.WhenAll(syncs).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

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
    /// names the manifest and what is wrong with it - and changes nothing.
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
        Assert.Equal($"'{graph.Run.GraphManifestFile}' is {OrchestrationStore.GraphManifestKind}, and does not read as one: its schema is 99, and this build reads {CodeGraphManifest.CurrentSchema}. Nothing was changed: a record is never guessed at.", refused.Message);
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
        graph.Write("a.toy", "class A\n");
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

        Assert.Equal(HarnessExit.CommandFailed, failed.ExitCode);
        Assert.Equal($"'{extract}', {OrchestrationStore.GraphExtractKind}, could not be read: the disk is unwell. Nothing was changed.", failed.Message);
        Assert.Equal(reads + 1, graph.Toy.Reads);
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
    /// A link result an older linker wrote - its head counting what references named ambiguously, those counts after the
    /// others - is no link result this build reads: the next process links the graph again, though no file changed, reading
    /// no file again, and what it writes counts nothing of the kind.
    /// </summary>
    [Fact]
    public async Task ALinkResultAnOlderLinkerWrote_IsLinkedAgain_ByTheNextProcess()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var lines = File.ReadAllText(graph.Run.GraphSymbolsFile).TrimEnd('\n').Split('\n');
        lines[0] = lines[0][..^1] + ",\"unresolved\":1}";
        File.WriteAllText(graph.Run.GraphSymbolsFile, string.Concat(lines.Append("{\"node\":\"toy:A\",\"count\":1}").Select(line => line + "\n")));
        var reads = graph.Toy.Reads;

        var synced = await graph.Restarted().SyncAsync();

        Assert.Equal((0, null), (synced.Extracted, synced.Rebuilt));
        Assert.Equal(reads, graph.Toy.Reads);
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:B" });
        Assert.DoesNotContain("unresolved", File.ReadAllText(graph.Run.GraphSymbolsFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// A link result a crash left of an earlier manifest - the manifest written, its link result not - is linked again by
    /// the next process, though no file changed, and no file is read again.
    /// </summary>
    [Fact]
    public async Task ALinkResultOfAnEarlierManifest_IsLinkedAgain_ByTheNextProcess()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var earlier = File.ReadAllText(graph.Run.GraphSymbolsFile);
        graph.Write("c.toy", "class C\ncall A\n");
        await graph.SyncAsync();
        File.WriteAllText(graph.Run.GraphSymbolsFile, earlier);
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
            Assert.DoesNotContain("Outside", File.ReadAllText(file), StringComparison.Ordinal);
            Assert.DoesNotContain("Inner", File.ReadAllText(file), StringComparison.Ordinal);
        });
        Assert.DoesNotContain(synced.Unreadable, file => links.Contains(file.Path));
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
    /// graph builds; a sync by paths given one says it too, and never asks git of it.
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
    }

    /// <summary>Why the graph says a file whose name its records cannot hold is not in it.</summary>
    private const string NoRecordedName = "its name is no path relative to the tree that every machine reads alike - a drive, a leading "
        + "slash or backslash, or a part empty, '.' or '..', by either slash - and the graph's records name a file only by one";

    /// <summary>
    /// A view whose record could not be read while the base's sync held the views against its new manifest is said - a
    /// warning and a line of the sync log - and left to its next sync: the base's sync stands, every other view is held,
    /// and the process lets go of nothing else it holds, so its next sync of the base reads no extract back.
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
        var stood = graph.View("w").Base;
        var record = graph.Run.GraphViewFile("w");
        var extractReads = 0;
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] as string == record)
            {
                throw new IOException("the disk is unwell");
            }

            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && path.StartsWith(graph.Run.GraphExtractsDirectory, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref extractReads);
            }
        };
        graph.Write("a.toy", "class A\nclass Moved\n");

        var synced = await graph.SyncAsync();

        Assert.Equal(graph.Manifest().Digest, synced.Base);
        Assert.Equal(synced.Base, graph.View("v").Base);
        Assert.Equal(stood, graph.View("w").Base);
        graph.Output.Received(1).Warn("graph", $"the codebase graph's view 'w' of run 'run' stands as it was (graph#1): it was not held against the base's new manifest: '{record}', {OrchestrationStore.GraphViewKind}, could not be read: the disk is unwell. Nothing was changed. The base's sync went through; the view's next whole sync makes it again against the base as it stands.");
        Assert.Equal("w", (string)System.Text.Json.Nodes.JsonNode.Parse(graph.SyncLines()[^1])!["view"]!);

        graph.Write("a.toy", "class A\nclass MovedAgain\n");
        Interlocked.Exchange(ref extractReads, 0);
        await graph.SyncAsync();

        Assert.Equal(0, extractReads);
    }

    /// <summary>
    /// Views that could not be listed while the base's sync held them against its new manifest are said in a warning, and
    /// each is left to its next sync: the base's sync stands.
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
    /// A file a check reads again that still cannot be read, its blob as it was, changes nothing and writes nothing: no
    /// manifest, no line of the sync log, no event - and the tree is not made dirty.
    /// </summary>
    [Fact]
    public async Task AFileACheckStillCannotRead_ChangesNothing_AndWritesNothing()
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
        Assert.Equal((lines, events), (graph.SyncLines().Count, graph.Events.Count));
        Assert.Equal((CodeFileStates.Unreadable, false), (graph.Manifest().Files["a.toy"].State, graph.Manifest().Dirty));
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
    /// newer head.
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
    private static IGitClient Forwarding(IGitClient real)
    {
        var git = Substitute.For<IGitClient>();
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call => real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        git.ListWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call => real.ListWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));
        git.ResolveCommitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ResolveCommitAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<CancellationToken>(2)));
        git.ListNamesChangedBetweenAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => real.ListNamesChangedBetweenAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<CancellationToken>(3)));
        git.HashWorkingFilesAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call => real.HashWorkingFilesAsync(call.ArgAt<string>(0), call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<CancellationToken>(2)));
        return git;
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
