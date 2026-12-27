using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

public sealed partial class CodebaseGraphToolTests
{
    /// <summary>A builder edits its own tree through the graph while another item's fold moves the base its view stands on.</summary>
    public sealed class BesideFolds
    {
        /// <summary>The file both the builder and the folds change.</summary>
        private const string Shared = "src/Geometry.cs";

        /// <summary>The method the builder edits, as its <paramref name="at"/>th edit leaves it.</summary>
        private static string TwiceAt(int at) => $"    public static double Twice(IShape shape) => {at};";

        /// <summary>
        /// The base moves, by a fold of the very file the builder edits, at each different look in turn that an edit or the sync after
        /// it takes at the file edited in the builder's tree: every edit is written where the builder's own tree has the lines, never where the fold moved them;
        /// what it is then answered is its own tree - its edit there, the fold's declaration not; and its view is what a whole
        /// sync of its tree makes. Red where a moved base gives a view a file of the base's.
        /// </summary>
        [Fact]
        public async Task AnEdit_BesideAFoldThatMovesTheBase_IsOfTheBuildersOwnTree_WhereverTheFoldComes()
        {
            using var tree = await TreeAsync();
            var worktree = await tree.WorktreeAsync("w");
            var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
            tree.WithFiles(files);
            await tree.SyncAsync();
            await tree.SyncViewAsync("w", worktree);

            using var held = new CodebaseGraphViewHeld();
            async Task<CodebaseGraphQueries> CheckedAsync(IReadOnlyList<string> paths) => new((await tree.CheckAsync("w", worktree, [.. paths])).Read);
            var tool = new CodebaseGraphTool(
                await CheckedAsync([]),
                new AgentFiles(tree.Harness.GitClient, files),
                files,
                CodebaseGraphService.PlacesOf(files, tree.Harness.Platform, worktree, tree.WorktreesRoot, new PlacePolicy(_ => AgentPolicyAnswer.Allow, _ => AgentPolicyAnswer.Allow)),
                new CodebaseGraphCheckAgain((paths, _) => CheckedAsync(paths), held));

            var based = File.ReadAllText(Path.Combine(tree.Tree, "src", "Geometry.cs"));
            var folds = 0;

            // Every different look of an edit and its sync, met in an edit no fold comes beside; then a fold at each.
            var looks = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();
            List<string?> places = [null];

            for (var place = 0; place < places.Count; place++)
            {
                var at = places[place];
                var come = 0;
                var moved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task? fold = null;
                long recorded = 0;

                long Recorded() => new[] { tree.Run.GraphManifestFile, tree.Run.GraphJournalFile }.Select(file => new FileInfo(file)).Sum(file => file.Exists ? file.Length : 0);

                // The base's record written and its views listed, each to be held against it: the base has moved.
                watch.After = (_, arguments) =>
                {
                    if (Volatile.Read(ref recorded) is var before and not 0 && arguments?.FirstOrDefault() as string == tree.Run.GraphViewsDirectory && Recorded() != before)
                    {
                        moved.TrySetResult();
                    }
                };
                watch.Before = (call, arguments) =>
                {
                    if (arguments?.FirstOrDefault() is not string path || path != Path.Combine(worktree, "src", "Geometry.cs"))
                    {
                        return;
                    }

                    if (at is null)
                    {
                        looks.TryAdd(call, 0);
                    }
                    else if (at == call && Interlocked.Exchange(ref come, 1) == 0)
                    {
                        folds++;
                        File.WriteAllText(Path.Combine(tree.Tree, "src", "Geometry.cs"), based.Replace("namespace Demo;\n", $"namespace Demo;\n\npublic static class Folded{folds}\n{{\n}}\n", StringComparison.Ordinal));
                        Volatile.Write(ref recorded, Recorded());
                        fold = Task.Run(() => tree.SyncPathsAsync(Shared), TestContext.Current.CancellationToken);

                        // Until the base has moved, or its sync ended: what is left of it holds the views, once the builder's own sync lets it.
                        Task.WhenAny(moved.Task, fold).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
                    }
                };

                var twice = Assert.IsType<GraphResolve.Found>(tool.Queries.Resolve("Twice")).Card;
                var answer = await tool.RunAsync(
                    new JsonObject { ["op"] = "edit", ["symbol"] = "Twice", ["hash"] = twice.Hash, ["text"] = TwiceAt(place) },
                    CodebaseGraphTool.Operations(write: true, narrow: true),
                    TestContext.Current.CancellationToken);
                var unsynced = await AfterWrites.SyncGraphAsync(
                    tree.Service,
                    tree.Store,
                    tree.Clock,
                    tree.Request("w", worktree),
                    AgentGraphWrite.Of("graph", Path.Combine(worktree, "src", "Geometry.cs")),
                    tree.Harness.Platform.PathComparison,
                    tool,
                    TestContext.Current.CancellationToken);

                (watch.Before, watch.After) = (null, null);

                if (fold is not null)
                {
                    await fold.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
                }

                Assert.True((GraphToolOutcome.Wrote, null) == (answer.Outcome, unsynced), $"at {at}: {answer.Text} | {unsynced}");
                Assert.Equal(1, File.ReadAllLines(Path.Combine(worktree, "src", "Geometry.cs")).Count(line => line == TwiceAt(place)));
                Assert.DoesNotContain("Folded", File.ReadAllText(Path.Combine(worktree, "src", "Geometry.cs")), StringComparison.Ordinal);
                Assert.IsNotType<GraphResolve.Found>(tool.Queries.Resolve($"Folded{folds}"));

                var stood = tree.View("w");
                var whole = stood.Whole(tree.Manifest().Files);

                Assert.Equal(tree.Manifest().Digest, stood.Base);
                await tree.SyncViewAsync("w", worktree);
                Assert.Equal(tree.View("w").Whole(tree.Manifest().Files), whole);

                if (at is null)
                {
                    places.AddRange(looks.Keys.Order(StringComparer.Ordinal));
                }
            }

            Assert.True(folds > 1, $"{folds} folds came beside the builder's work, of {places.Count - 1} looks");
        }
    }
}
