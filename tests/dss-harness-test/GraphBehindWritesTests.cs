using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The syncs of a run's graph go on behind its writes (<see cref="GraphBehindWrites"/>): no write and nothing that works in the tree waits for
/// one, and whoever reads the graph finds it holding everything written before.
/// </summary>
public sealed class GraphBehindWritesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Syncs that are held until told to end, and what each was given.</summary>
    private sealed class Held
    {
        private readonly List<TaskCompletionSource> _begun = [];
        private readonly SemaphoreSlim _beginning = new(0);

        public List<AgentGraphWrite> Synced { get; } = [];

        public int GaveWay { get; private set; }

        public async Task<string?> SyncAsync(AgentGraphWrite write, CancellationToken cancellationToken)
        {
            var end = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_begun)
            {
                Synced.Add(write);
                _begun.Add(end);
            }

            _beginning.Release();

            try
            {
                await end.Task.WaitAsync(cancellationToken);
                return null;
            }
            catch (OperationCanceledException)
            {
                GaveWay++;
                throw;
            }
        }

        public Task BeganAsync() => _beginning.WaitAsync(Token).WaitAsync(TestBound.Hang, Token);

        public void End(int at) => _begun[at].SetResult();
    }

    private static string Paths(AgentGraphWrite write) => write.Paths is { } paths ? string.Join(' ', paths) : "anything";

    /// <summary>Writes that come one after another within the quiet time are taken in by one sync, each file once, and none begins before it has passed. Red where each write is synced.</summary>
    [Fact]
    public async Task WritesCloseTogether_AreTakenInByOneSync_OnceTheQuietTimePassed()
    {
        var (clock, held) = (new TimerClock(), new Held());
        using var behind = new GraphBehindWrites(held.SyncAsync, clock);

        behind.Wrote(AgentGraphWrite.Of("create_file", "a"));
        await clock.AdvanceAsync(GraphBehindWrites.Quiet - TimeSpan.FromSeconds(1));
        behind.Wrote(AgentGraphWrite.Of("replace_in_file", "a", "b"));
        await clock.AdvanceAsync(GraphBehindWrites.Quiet - TimeSpan.FromSeconds(1));
        Assert.Empty(held.Synced);

        clock.Advance(TimeSpan.FromSeconds(1));
        await held.BeganAsync();
        held.End(0);
        await behind.UpToDateAsync(Token);

        Assert.Equal(["create_file, replace_in_file: a b"], held.Synced.Select(write => $"{write.Tool}: {Paths(write)}"));
    }

    /// <summary>
    /// Whoever reads the graph waits for no quiet time: with nothing running, the sync begins at once; with one running that began before the last
    /// write, it waits for that one and one more. Red where a question trusts the sync that was running as it was asked.
    /// </summary>
    [Fact]
    public async Task AQuestion_BeginsTheSyncAtOnce_AndTrustsNoneThatBeganBeforeTheLastWrite()
    {
        var held = new Held();
        using var behind = new GraphBehindWrites(held.SyncAsync, new TimerClock());

        behind.Wrote(AgentGraphWrite.Of("create_file", "a"));
        var first = behind.UpToDateAsync(Token);
        await held.BeganAsync();
        behind.Wrote(AgentGraphWrite.Of("create_file", "b"));
        var second = behind.UpToDateAsync(Token);
        held.End(0);
        await held.BeganAsync();

        Assert.False(second.IsCompleted);
        held.End(1);
        await Task.WhenAll(first, second).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(["a", "b"], held.Synced.Select(Paths));
        Assert.False(behind.Owes);
        Assert.Equal(TimeSpan.Zero, await behind.UpToDateAsync(Token));
    }

    /// <summary>
    /// What works in the tree never waits for a sync to end by itself: the one under way gives way, what it was to take in is owed still, none begins
    /// while the work goes on, however long, and the quiet time begins as it ends. Red where the work waits, or a sync begins beside it.
    /// </summary>
    [Fact]
    public async Task WorkInTheTree_NeverWaits_TheSyncUnderWayGivesWay_AndItsWritesAreTakenInAfter()
    {
        var (clock, held) = (new TimerClock(), new Held());
        using var behind = new GraphBehindWrites(held.SyncAsync, clock);

        behind.Wrote(AgentGraphWrite.Of("create_file", "a"));
        clock.Advance(GraphBehindWrites.Quiet);
        await held.BeganAsync();

        using (await behind.StandAsideAsync().WaitAsync(TestBound.Hang, Token))
        {
            Assert.Equal(1, held.GaveWay);
            behind.Wrote(AgentGraphWrite.Command("run_runner"));
            await clock.AdvanceAsync(TimeSpan.FromHours(1));

            // One begun by the hour would run on another thread: more work in the tree waits until it gave way, so it is seen here.
            (await behind.StandAsideAsync().WaitAsync(TestBound.Hang, Token)).Dispose();
            Assert.Equal(["create_file: a"], held.Synced.Select(write => $"{write.Tool}: {Paths(write)}"));
            behind.Wrote(AgentGraphWrite.Of("create_file", "b"));
        }

        clock.Advance(GraphBehindWrites.Quiet);
        await held.BeganAsync();
        held.End(1);
        await behind.UpToDateAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(["create_file: a", "create_file, run_runner: anything"], held.Synced.Select(write => $"{write.Tool}: {Paths(write)}"));
    }

    /// <summary>Works one after another, each cutting the sync of the last, starve nobody: the next reader has every write taken in, by one sync. Red where what a sync that gave way was given is let go.</summary>
    [Fact]
    public async Task WorksOneAfterAnother_StarveNoReader()
    {
        var (clock, held) = (new TimerClock(), new Held());
        using var behind = new GraphBehindWrites(held.SyncAsync, clock);

        foreach (var at in Enumerable.Range(0, 5))
        {
            behind.Wrote(AgentGraphWrite.Of("create_file", $"f{at}"));
            clock.Advance(GraphBehindWrites.Quiet);
            await held.BeganAsync();
            (await behind.StandAsideAsync().WaitAsync(TestBound.Hang, Token)).Dispose();
        }

        var asked = behind.UpToDateAsync(Token);
        await held.BeganAsync();
        held.End(5);
        await asked.WaitAsync(TestBound.Hang, Token);

        Assert.Equal("f0 f1 f2 f3 f4", Paths(held.Synced[^1]));
        Assert.False(behind.Owes);
    }

    /// <summary>A sync that failed is said once and holds no reader back; one that met what is no failure of its own keeps it to be raised, once.</summary>
    [Fact]
    public async Task ASyncThatFailed_IsSaidOnce_AndWhatOneMetIsKeptToBeRaised()
    {
        var met = new InvalidOperationException("met");
        var answers = new Queue<Func<Task<string?>>>([() => Task.FromResult<string?>("owes a"), () => Task.FromException<string?>(met)]);
        using var behind = new GraphBehindWrites((_, _) => answers.Dequeue()(), new TimerClock());

        behind.Wrote(AgentGraphWrite.Of("create_file", "a"));
        await behind.UpToDateAsync(Token);
        behind.Wrote(AgentGraphWrite.Of("create_file", "b"));
        await behind.UpToDateAsync(Token);

        Assert.Equal(["owes a"], behind.TakeSaid());
        Assert.Empty(behind.TakeSaid());
        Assert.Same(met, behind.TakeMet());
        Assert.Null(behind.TakeMet());
    }

    /// <summary>The syncs of a run that ended have ended: one under way gives way before it is let go, and none begins again.</summary>
    [Fact]
    public async Task ARunThatEnded_LeavesNoSyncBehind()
    {
        var (clock, held) = (new TimerClock(), new Held());
        var behind = new GraphBehindWrites(held.SyncAsync, clock);
        behind.Wrote(AgentGraphWrite.Of("create_file", "a"));
        clock.Advance(GraphBehindWrites.Quiet);
        await held.BeganAsync();

        behind.Dispose();
        behind.Wrote(AgentGraphWrite.Of("create_file", "b"));
        await clock.AdvanceAsync(TimeSpan.FromHours(1));

        Assert.Equal(1, held.GaveWay);
        Assert.Single(held.Synced);
    }

    private const string Before = "namespace Demo;\n\npublic static class Shape\n{\n    public static int One()\n    {\n        return 1;\n    }\n\n    public static int Last() => 9;\n}\n";

    /// <summary>
    /// An edit by the graph tool answers from its file read alone, and so does the next one of the same file, by the handle the last answered and the
    /// lines it moved, though no sync took either in: the graph's records stand as they were. Red where an edit checks its file by the graph
    /// (<see cref="CodebaseGraphCheckAgain.Alone"/>).
    /// </summary>
    [Fact]
    public async Task EditsOneAfterAnother_AreAnswered_WhileNoSyncTookThemIn()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Shape.cs", Before));
        var checks = new List<IReadOnlyList<string>>();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), checks: checks, alone: true);
        var synced = File.ReadAllLines(tree.Run.GraphSyncFile).Length;

        async Task<GraphToolAnswer> Edit(string symbol, string hash, string text)
        {
            var answer = await tool.RunAsync(new JsonObject { ["op"] = "edit", ["symbol"] = symbol, ["hash"] = hash, ["text"] = text }, CodebaseGraphTool.Operations(write: true, narrow: true), Token);
            Assert.True(answer.Outcome == GraphToolOutcome.Wrote, answer.Text);
            tool.WrittenOver([tool.FullOf("src/Shape.cs")]);
            return answer;
        }

        var one = Assert.IsType<GraphResolve.Found>(tool.Queries.Resolve("One")).Card;
        var first = await Edit(one.Handle, one.Hash!, "    public static int One()\n    {\n        return 1;\n    }\n\n    public static int Two()\n    {\n        return 2;\n    }");
        Assert.Contains("the file's later declarations moved 5 line(s) down", first.Text, StringComparison.Ordinal);

        var declared = (await tool.DeclarationsAsync("src/Shape.cs", Token))!;
        var two = Assert.Single(declared.Cards, card => card.Name == "Two");
        Assert.Equal((0, "Two"), (declared.Moved, declared.Holding(two.Start + 1)?.Name));

        await Edit(two.Handle, two.Hash!, "    public static int Two() => 2;");
        var last = Assert.Single((await tool.DeclarationsAsync("src/Shape.cs", Token))!.Cards, card => card.Name == "Last");
        await Edit("Last", last.Hash!, "    public static int Last() => 10;");

        Assert.Equal("namespace Demo;\n\npublic static class Shape\n{\n    public static int One()\n    {\n        return 1;\n    }\n\n    public static int Two() => 2;\n\n    public static int Last() => 10;\n}\n", File.ReadAllText(Path.Combine(tree.Tree, "src", "Shape.cs")));
        Assert.Empty(checks);
        Assert.Equal(synced, File.ReadAllLines(tree.Run.GraphSyncFile).Length);
    }

    /// <summary>
    /// While a sync of the tree is under way, however far it came, the declarations of a file written since are answered as the file stands, and the sync ends after: what an agent views and
    /// searches beside its edits waits for no sync. Red where a read of a file takes a turn the sync holds.
    /// </summary>
    /// <param name="after">How many of the sync's looks at the file system it makes before it is held.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(60)]
    public async Task AFileReadBesideASync_IsAnswered_WhileTheSyncIsHeld(int after)
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Shape.cs", Before));
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        await tree.SyncAsync();
        var checks = new List<IReadOnlyList<string>>();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), checks: checks, alone: true);
        tree.Write("src/Shape.cs", Before.Replace("One", "First", StringComparison.Ordinal));
        tool.WrittenOver([tool.FullOf("src/Shape.cs")]);

        var syncs = new AsyncLocal<bool>();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var looks = 0;
        watch.After = (_, _) =>
        {
            if (syncs.Value && Interlocked.Increment(ref looks) == after)
            {
                held.SetResult();
                release.Wait(Token);
            }
        };

        var sync = Task.Run(async () =>
        {
            syncs.Value = true;
            await tree.SyncPathsAsync("src/Shape.cs");
        }, Token);

        try
        {
            Assert.Same(held.Task, await Task.WhenAny(held.Task, sync));
            var declared = await tool.DeclarationsAsync("src/Shape.cs", Token).WaitAsync(TestBound.Hang, Token);
            Assert.Contains(declared!.Cards, card => card.Name == "First");
            Assert.False(sync.IsCompleted);
        }
        finally
        {
            release.Set();
        }

        await sync;
        Assert.Empty(checks);
    }

    /// <summary>
    /// A file is read beside a sync that is held at any of its looks at the compiler's own assemblies, which both ask whether they stand as they were loaded. Red where the
    /// compilers hold what they loaded while they look at the disk (<see cref="CSharpCompilers.Of"/>).
    /// </summary>
    [Fact]
    public async Task AFileReadBesideASync_IsAnswered_WhileTheSyncLooksAtItsCompiler()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Shape.cs", Before));
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        await tree.SyncAsync();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), alone: true);
        tree.Write("src/Shape.cs", Before.Replace("One", "First", StringComparison.Ordinal));
        tool.WrittenOver([tool.FullOf("src/Shape.cs")]);

        var syncs = new AsyncLocal<bool>();
        using var release = new SemaphoreSlim(0);
        using var held = new SemaphoreSlim(0);
        using var over = new CancellationTokenSource();
        watch.After = (_, arguments) =>
        {
            if (syncs.Value && !over.IsCancellationRequested && arguments is [string path, ..] && IsOfACompiler(path))
            {
                held.Release();
                release.Wait(Token);
            }
        };

        var sync = Task.Run(async () =>
        {
            syncs.Value = true;
            await tree.SyncPathsAsync("src/Shape.cs");
        }, Token);
        var reads = 0;

        try
        {
            while (true)
            {
                var looked = held.WaitAsync(Token);

                if (await Task.WhenAny(looked, sync) == sync)
                {
                    break;
                }

                var declared = await tool.DeclarationsAsync("src/Shape.cs", Token).WaitAsync(TestBound.Hang, Token);
                Assert.Contains(declared!.Cards, card => card.Name == "First");
                Assert.False(sync.IsCompleted);
                reads++;
                release.Release();
            }
        }
        finally
        {
            await over.CancelAsync();
            release.Release(1000);
        }

        await sync;
        Assert.NotEqual(0, reads);

        static bool IsOfACompiler(string path)
            => Path.GetDirectoryName(path) is { } folder && Path.GetDirectoryName(folder) is { } targets && CSharpCompilers.CompilerBelow(targets) == folder && CSharpCompilers.AssembliesAt(folder).Contains(path, StringComparer.Ordinal);
    }

    /// <summary>
    /// A sync of the real graph that gives way at any stage leaves the last bound state whole: the view read after it answers as before the write, and
    /// the next sync takes the write in. Red where a sync cut short leaves a record of a part of it.
    /// </summary>
    /// <param name="after">How many of the sync's looks at the file system it is let make before it is told to end.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(300)]
    public async Task ASyncThatGivesWay_LeavesTheLastBoundStateWhole_AndTheNextTakesTheWriteIn(int after)
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Shape.cs", Before));
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        await tree.SyncAsync();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), alone: true);
        tree.Write("src/Shape.cs", Before.Replace("One", "Uno", StringComparison.Ordinal));
        var write = AgentGraphWrite.Of("replace_in_file", Path.Combine(tree.Tree, "src", "Shape.cs"));
        using var way = new CancellationTokenSource();
        var looks = 0;
        watch.Before = (_, _) =>
        {
            if (Interlocked.Increment(ref looks) == after)
            {
                way.Cancel();
            }
        };
        var sync = AfterWrites.SyncGraphAsync(tree.Service, tree.Store, tree.Clock, tree.Request(), write, tree.Harness.Platform.PathComparison, tool, way.Token);
        string? said = null;
        var gaveWay = false;

        try
        {
            said = await sync;
        }
        catch (OperationCanceledException)
        {
            gaveWay = true;
        }

        watch.Before = null;
        Assert.Null(said);

        if (gaveWay)
        {
            Assert.IsType<GraphResolve.Found>(new CodebaseGraphQueries((await tree.Service.ReadOnlyAsync(tree.Run, null, null, Token))!).Resolve("One"));
        }

        Assert.Null(await AfterWrites.SyncGraphAsync(tree.Service, tree.Store, tree.Clock, tree.Request(), write, tree.Harness.Platform.PathComparison, tool, Token));
        Assert.IsType<GraphResolve.Found>(tool.Queries.Resolve("Uno"));
        Assert.IsType<GraphResolve.NotFound>(tool.Queries.Resolve("One"));
    }

    /// <summary>
    /// A sync of the main checkout that gives way once its records are written, before each agent's view was held against them, leaves the views right: one
    /// read then, after the next sync, and by another process answers what its own worktree holds, none of the main checkout's edit. Red where such a view is
    /// answered over the base that moved beneath it.
    /// </summary>
    [Fact]
    public async Task ASyncThatGivesWay_BeforeTheAgentsViewsFollowed_LeavesEachAnsweringItsOwnTree()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Write("a.toy", "class A\n");
        await tree.CommitAsync();
        var worktree = await tree.WorktreeAsync("w");
        CodebaseGraphTree.WriteIn(worktree, "b.toy", "class B\ncall A\n");
        await tree.SyncAsync();
        await tree.SyncViewAsync("w", worktree);
        var before = tree.Manifest().Digest;
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        using var way = new CancellationTokenSource();
        watch.After = (_, _) =>
        {
            if (!way.IsCancellationRequested && tree.Manifest().Digest != before)
            {
                way.Cancel();
            }
        };
        tree.Write("a.toy", "class A\nclass Moved\n");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tree.Service.SyncPathsAsync(tree.Request(), ["a.toy"], way.Token));
        watch.After = null;
        Assert.NotEqual(before, tree.Manifest().Digest);

        await AnswersItsOwnAsync();
        await tree.SyncPathsAsync("a.toy");
        await AnswersItsOwnAsync();
        tree.WithFiles(tree.Harness.FileSystem);
        await AnswersItsOwnAsync();

        async Task AnswersItsOwnAsync()
        {
            var view = new CodebaseGraphQueries((await tree.ReadOnlyAsync("w"))!);
            Assert.IsType<GraphResolve.Found>(view.Resolve("A"));
            Assert.IsType<GraphResolve.Found>(view.Resolve("B"));
            Assert.IsType<GraphResolve.NotFound>(view.Resolve("Moved"));
        }
    }
}
