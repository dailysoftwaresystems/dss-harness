using System.Globalization;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

public sealed partial class ImplementationFlowTests
{
    /// <summary>How many times a whole run of the shipped flow starts git.</summary>
    public sealed class GitStarts
    {
        /// <summary>How many times a whole run of one item starts git, at most, the deletion of the read-only agents its done end finds among them. As many as
        /// on a system that tells the cases of a name apart: git writes nothing of case into a repository's configuration there, so whether it ignores case is asked of git at each
        /// need. Where git writes that it does, as on Windows, that is asked once a tree, and 185 are started.</summary>
        private const int OfOneItem = 190;

        /// <summary>How many times each item more starts git, at most: its agent's tree and its reviewers', its folds and its commit. As <see cref="OfOneItem"/>; 88 on Windows.</summary>
        private const int OfEachMore = 94;

        /// <summary>
        /// A whole run of the shipped flow - each item built in its agent's tree, folded, committed, reviewed and its trees
        /// deleted, by the engine's own steps - starts git no more often than its work needs, and each item more costs the
        /// same again: what is asked of a state nothing can have changed is asked once, what one git tells together is asked
        /// together, and nothing is asked for each agent the run already holds. Counted, never timed.
        /// </summary>
        [Fact]
        public async Task AWholeRun_StartsGitNoOftenerThanItsWorkNeeds_AndEachItemMoreCostsTheSame()
        {
            var (one, answered) = await CountedAsync(1);
            var (three, answeredOfThree) = await CountedAsync(3);

            Assert.True(one.Count <= OfOneItem && three.Count - one.Count <= 2 * OfEachMore, $"a run of one item started git {Said(one, answered)}\na run of three started it {Said(three, answeredOfThree)}");

            // No tree of the run has a scratch as its agent starts, so none is asked what git tracks there.
            Assert.DoesNotContain(three, git => git.Arguments.Contains(".temp"));

            // Where a tree is, and what its making proved of it, is asked once: by the making itself, for every agent's tree.
            foreach (var tree in three.Where(git => git.WorkingDirectory?.Contains(".worktrees", StringComparison.Ordinal) == true).GroupBy(git => git.WorkingDirectory, StringComparer.OrdinalIgnoreCase))
            {
                Assert.Equal((1, 1), (tree.Count(git => git.Arguments.Contains("--absolute-git-dir")), tree.Count(git => git.Arguments.Contains("count-objects"))));
            }

            static string Said(IReadOnlyList<ProcessRequest> gits, CountingProcesses answered)
                => $"{gits.Count.ToString(CultureInfo.InvariantCulture)} times: {string.Join(", ", gits.GroupBy(CountingProcesses.Named, StringComparer.Ordinal).OrderByDescending(asked => asked.Count()).Select(asked => $"{asked.Key} {asked.Count().ToString(CultureInfo.InvariantCulture)}"))}\n{string.Join('\n', gits.Select(git => Line(git, answered)))}";

            // Each start in its order, by the tree it was asked in: a count that is over on one machine alone says there which question it was - and what a status of
            // the main tree found there, for what is found has more asked.
            static string Line(ProcessRequest git, CountingProcesses answered)
                => $"  {(git.WorkingDirectory is { } at && at.LastIndexOf(".worktrees", StringComparison.Ordinal) is > 0 and var from ? at[from..] : "main")}: {string.Join(' ', git.Arguments)}{(git.Arguments.Contains("status") && git.WorkingDirectory?.Contains(".worktrees", StringComparison.Ordinal) != true ? $" => '{answered.AnswerTo(git)?.StandardOutput.Replace('\0', '|')}'" : string.Empty)}";
        }

        /// <summary>
        /// Every git a whole run of <paramref name="count"/> items starts, less the two questions only some systems need: a
        /// commit's files, listed where the machine holds a path to a limit or finds a name in any case, and the index's names,
        /// where it finds one only as it is spelt.
        /// </summary>
        private static async Task<(IReadOnlyList<ProcessRequest> Gits, CountingProcesses Answered)> CountedAsync(int count)
        {
            using var temp = new TempDirectory();
            CountingProcesses counted = null!;
            var items = Enumerable.Range(1, count).Select(item => $"i{item.ToString(CultureInfo.InvariantCulture)}").ToList();
            var kit = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: NoLegs.One,
                processes: inner => counted = new CountingProcesses(inner),
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan([.. items.Select(item => One(item, $"src/{item}/**"))])));
                    agents.Answer = step =>
                    {
                        if (step.AgentDefinition == "implementer" && step.Workspace.Worktree is { } tree)
                        {
                            foreach (var item in items.Where(item => step.Prompt.Contains($"src/{item}/**", StringComparison.Ordinal)))
                            {
                                OrchestrationKit.Write(tree, Path.Combine("src", item, "work.cs"), $"namespace Tool.{item};\n");
                            }
                        }

                        return null;
                    };
                });
            var from = counted.Started.Count;
            var done = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");
            var gits = counted.Started.Skip(from).Where(started => started.FileName == "git").ToList();

            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            // Each item's work was folded and committed, by the engine's own steps.
            Assert.All(items, item => Assert.True(File.Exists(Path.Combine(temp.Path, "src", item, "work.cs"))));
            Assert.Equal(count, gits.Count(git => CountingProcesses.Named(git) == "git commit"));

            return ([.. gits.Where(git => CountingProcesses.Named(git) != "git ls-tree" && !(git.Arguments.Contains("ls-files") && git.Arguments.Contains("--cached")))], counted);
        }
    }
}
