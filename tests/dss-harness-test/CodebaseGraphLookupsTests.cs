using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using NSubstitute;
using Graph = DssHarness.Tests.CodebaseGraphTree;

namespace DssHarness.Tests;

/// <summary>
/// What becomes of a tree this process answers from the lookups on the disk where their files go, are written again or do not read: a check and a sync answer as over ones that stand, what still reads is
/// kept, and what does not is made again once.
/// </summary>
public sealed class CodebaseGraphLookupsTests
{
    /// <summary>
    /// A view is checked over the lookups its base has now, once those it was laid over are gone: an edit of the base folded their last file into another and the sweep took it. Nothing is said to be unread,
    /// the base's record stands, no file is read again, and the view is linked from no file.
    /// </summary>
    [Fact]
    public async Task AViewCheckedAfterItsBasesLookupsWereFolded_IsLaidOverThePresentOnes()
    {
        using var graph = await Graph.CreateAsync();

        // Enough that the lookups of one edit are never folded into the first file.
        foreach (var at in Enumerable.Range(0, 200))
        {
            graph.Write($"many/c{at}.toy", $"class C{at}\ndef Go{at}\ncall C{(at + 1) % 200}\n");
        }

        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        graph.Write("a.toy", "class A\ncall B\ncall C1\n");
        await graph.SyncAsync();
        var first = Files(graph);
        Assert.Equal(2, first.Count);
        var worktree = await graph.WorktreeAsync("w");
        Graph.WriteIn(worktree, "b.toy", "class B\nclass Bee\n");
        await graph.SyncViewAsync("w", worktree);
        graph.Write("a.toy", "class A\ncall B\ncall C2\n");
        await graph.SyncAsync();
        var second = Files(graph);
        Assert.Equal((first[0], 2), (second[0], second.Count));
        Assert.False(File.Exists(Path.Combine(graph.Run.GraphLookupsDirectory, first[1])));
        var (reads, record, lines) = (graph.Toy.Reads, File.ReadAllBytes(graph.LookupsFile), graph.SyncLines().Count);

        var read = (await graph.CheckAsync("w", worktree, "b.toy")).Read;

        Assert.Equal(["toy:B"], read.Symbols.Edges.Where(edge => edge is { From: "toy:A", Kind: CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates }).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.Contains(read.Symbols.Nodes, node => node.Id == "toy:Bee");
        Assert.Equal([second[0], second[1], null], Assert.IsType<GraphLookupsKept>(read.Kept).Layers.Select(layer => layer.Name));
        Assert.Equal((reads, lines + 1), (graph.Toy.Reads, graph.SyncLines().Count));
        Assert.Equal(record, File.ReadAllBytes(graph.LookupsFile));
        graph.Output.DidNotReceiveWithAnyArgs().Warn(default!, default!);
    }

    /// <summary>
    /// A base is checked over the lookups on the disk now, where another process wrote those of the very manifest again and swept the ones this process holds: read, never said to be unread.
    /// </summary>
    [Fact]
    public async Task ABaseCheckedAfterAnotherProcessWroteItsLookupsAgain_IsReadFromThose()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var held = graph.Service;
        var first = Files(graph);
        graph.LookupsMadeOf(made => made with { Linker = CodeGraphLinker.Revision + 1 });
        await graph.Restarted().SyncAsync();
        var second = Files(graph);
        Assert.False(File.Exists(Path.Combine(graph.Run.GraphLookupsDirectory, Assert.Single(first))));
        var record = File.ReadAllBytes(graph.LookupsFile);

        using var read = (await held.CheckAsync(graph.Request(), ["a.toy"], TestContext.Current.CancellationToken)).Read;

        Assert.Contains(read.Symbols.Edges, edge => edge is { From: "toy:A", To: "toy:B" });
        Assert.Equal(second, Assert.IsType<GraphLookupsKept>(read.Kept).Layers.Select(layer => layer.Name));
        Assert.Equal(record, File.ReadAllBytes(graph.LookupsFile));
        graph.Output.DidNotReceiveWithAnyArgs().Warn(default!, default!);
    }

    /// <summary>
    /// A block of the base's lookups that the link of a change does not ask and the writing over them does, and that does not read, fails no sync: the tree is linked whole, said once, a view's next sync goes
    /// through with nothing more to say, and the base's writes them again. So where the file says something else there as where it can no longer be read.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ABlockOnlyTheWritingReads_ThatDoesNotRead_HasTheTreeLinkedWhole(bool view, bool failing)
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\ncall B\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var worktree = await graph.WorktreeAsync("w");
        var lookups = graph.LookupsFile;
        var file = Path.Combine(graph.Run.GraphLookupsDirectory, Assert.Single(Files(graph)));
        var bytes = File.ReadAllBytes(file);
        var names = BlocksOf(bytes, GraphLookupTables.Names);

        if (failing)
        {
            graph.WithFiles(new Unwell(graph.Harness.FileSystem, file, names));
        }
        else
        {
            foreach (var at in names)
            {
                bytes[at] ^= 0xFF;
            }

            File.WriteAllBytes(file, bytes);
        }

        const string Changed = "class Bee\nclass B\n";
        Graph.WriteIn(view ? worktree : graph.Tree, "b.toy", Changed);
        _ = view ? await graph.SyncViewAsync("w", worktree) : await graph.SyncAsync();

        graph.Output.Received(1).Warn("graph", Arg.Is<string>(said => said.StartsWith($"the codebase graph's lookups '{lookups}' did not read, so the graph is linked again from its files' extracts, and they are written again: '{file}'", StringComparison.Ordinal)));
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);

        if (view)
        {
            Assert.False(File.Exists(lookups));
            Graph.WriteIn(worktree, "b.toy", Changed + "class Cee\n");
            await graph.SyncViewAsync("w", worktree);
            var read = (await graph.CheckAsync("w", worktree, "b.toy")).Read;
            Assert.Contains(read.Symbols.Nodes, node => node.Id == "toy:Cee");
            Assert.Contains(read.Symbols.Edges, edge => edge is { From: "toy:A", To: "toy:B" });
            await graph.SyncAsync();
        }

        Assert.Equal(view ? [] : ["toy:Bee"], graph.Symbols().Nodes.Where(node => node.Id == "toy:Bee").Select(node => node.Id));
        Assert.Contains(graph.Symbols().Edges, edge => edge is { From: "toy:A", To: "toy:B" });
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>
    /// Two views synced side by side, each meeting an extract of its own that does not read, are each done again with every extract read, though the other ended meanwhile: neither ends the other's.
    /// </summary>
    [Fact]
    public async Task TwoViewsSyncedAtOnce_EachMeetingAnExtractThatDoesNotRead_AreBothMadeAgain()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        await graph.CommitAsync();
        var (one, two) = (await graph.WorktreeAsync("one"), await graph.WorktreeAsync("two"));
        await graph.SyncAsync();
        Graph.WriteIn(one, "one.toy", "class One\ncall A\n");
        Graph.WriteIn(two, "two.toy", "class Two\ncall A\n");
        await graph.SyncViewAsync("one", one);
        await graph.SyncViewAsync("two", two);
        string[] extracts = [graph.Run.GraphExtractFile(graph.View("one").Files["one.toy"].Extract!), graph.Run.GraphExtractFile(graph.View("two").Files["two.toy"].Extract!)];
        Assert.All(extracts, extract => Graph.Unread(extract));
        var token = TestContext.Current.CancellationToken;

        // Each is met only once both are: neither sync knows of the other's as it began.
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(graph.Harness.FileSystem);
        var met = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        using var both = new Barrier(2);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && extracts.Contains(path, StringComparer.Ordinal) && met.TryAdd(path, 0))
            {
                both.SignalAndWait(token);
            }
        };
        var real = graph.Harness.GitClient;
        var git = CodebaseGraphServiceTests.Forwarding(real);
        var listed = 0;

        // The first view, begun again, is listed once the other's sync, begun again too, has ended.
        var other = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        git.ListIndexAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            if (call.ArgAt<string>(0) == one && Interlocked.Increment(ref listed) == 2)
            {
                await other.Task.WaitAsync(call.ArgAt<CancellationToken>(1));
            }

            return await real.ListIndexAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1));
        });
        graph.WithFiles(files).WithGit(git);

        await Task.WhenAll(
            Task.Run(() => graph.SyncViewAsync("one", one), token),
            Task.Run(
                async () =>
                {
                    try
                    {
                        await graph.SyncViewAsync("two", two);
                    }
                    finally
                    {
                        other.SetResult();
                    }
                },
                token));

        Assert.Equal(2, listed);
        Assert.Contains((await graph.CheckAsync("one", one, "one.toy")).Read.Symbols.Edges, edge => edge is { From: "toy:One", To: "toy:A" });
        Assert.Contains((await graph.CheckAsync("two", two, "two.toy")).Read.Symbols.Edges, edge => edge is { From: "toy:Two", To: "toy:A" });
    }

    /// <summary>
    /// A view linked whole, for its base has no lookups, answers a file whose extract no longer reads as untold, said by the graph's own read of it, though the check named another: never by an end of the question.
    /// </summary>
    [Fact]
    public async Task AnExtractThatDoesNotRead_OfAViewLinkedWhole_IsUntold_AndSaid()
    {
        using var graph = await Graph.CreateAsync();
        graph.Write("a.toy", "class A\n");
        graph.Write("b.toy", "class B\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var worktree = await graph.WorktreeAsync("w");
        File.Delete(graph.LookupsFile);
        await graph.Restarted().SyncViewAsync("w", worktree);
        var extract = graph.Run.GraphExtractFile(graph.Manifest().Files["b.toy"].Extract!);
        Graph.Unread(extract);

        var read = (await graph.CheckAsync("w", worktree, "a.toy")).Read;

        Assert.Null(read.Kept);
        Assert.Null(read.Extract("b.toy"));
        Assert.NotNull(read.Extract("a.toy"));
        graph.Output.Received(1).Warn("graph", Arg.Is<string>(said => said.Contains(extract, StringComparison.Ordinal)));
        graph.Output.ReceivedWithAnyArgs(1).Warn(default!, default!);
    }

    /// <summary>The files the lookups on the disk are held in, by their names, the oldest first.</summary>
    private static List<string> Files(Graph graph)
        => [.. JsonStateFile.Read<GraphLookupsRecord>(graph.Harness.FileSystem, graph.LookupsFile)!.Files.Select(file => file.Name)];

    /// <summary>Where the blocks of <paramref name="table"/> lie in the lookups' file of <paramref name="bytes"/>.</summary>
    private static HashSet<long> BlocksOf(byte[] bytes, string table)
    {
        var read = new HashSet<long>();
        var tables = new GraphTables(() => new Sought(bytes, at => read.Add(at)), "lookups");
        read.Clear();
        Assert.NotEmpty(tables.Each(table));
        return read;
    }

    /// <summary>The bytes of a file, which tell each place they are read from.</summary>
    private sealed class Sought(byte[] bytes, Action<long> sought) : MemoryStream(bytes, writable: false)
    {
        public override long Position
        {
            get => base.Position;
            set
            {
                sought(value);
                base.Position = value;
            }
        }
    }

    /// <summary>A file system whose disk fails where <paramref name="file"/> is read from one of the places <paramref name="at"/>.</summary>
    private sealed class Unwell(IFileSystem inner, string file, HashSet<long> at) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => path == file ? new Sought(File.ReadAllBytes(path), place => _ = at.Contains(place) ? throw new IOException("the disk is unwell") : place) : base.OpenRead(path);
    }
}
