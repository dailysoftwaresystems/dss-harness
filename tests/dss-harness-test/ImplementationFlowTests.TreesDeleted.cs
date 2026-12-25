using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

public sealed partial class ImplementationFlowTests
{
    /// <summary>What becomes of a run's trees where commits were made in them.</summary>
    public sealed class TreesDeleted
    {
        /// <summary>
        /// A run of three items, stopped at an account's limit and resumed, one item's verify put right by a remedy the
        /// recovery builds and takes into its tree, another's builder having committed in its tree and put its HEAD back as the
        /// tool's own refusal says to: every builder's tree is deleted by the run itself, none refused for a commit the run's or
        /// its builder's moves of HEAD left behind, those of the agents that read go as unforced, and the work of each item is in
        /// the main tree.
        /// </summary>
        [Fact]
        public async Task ARunOfSeveralItems_WithARemedyAndAResume_DeletesItsTreesUnrefused_WhateverItsMovesOfHeadLeft()
        {
            using var temp = new TempDirectory();
            string[] items = ["i1", "i2", "i3"];
            var trees = new HashSet<string>(StringComparer.Ordinal);
            string? red = null;
            var limited = false;
            Kit? prepared = null;
            var kit = prepared = await PrepareAsync(
                temp,
                ground: new Ground(Legs: true),
                commits: true,
                legs: NoLegs.One,
                script: agents =>
                {
                    agents.Queue("planner", Completed(Plan([.. items.Select(item => One(item, $"src/{item}/**"))])));
                    agents.Queue("diagnostician", Completed(Diagnosis(course: "fix", items: [Remedy("frame", "src/frame/**")], summary: "The first item's test needs the frame, which the tree lacks")));
                    agents.Answer = step =>
                    {
                        if (step.Workspace.Worktree is { } any)
                        {
                            lock (trees)
                            {
                                trees.Add(any);
                            }
                        }

                        if (step.AgentDefinition != "implementer" || step.Workspace.Worktree is not { } tree)
                        {
                            return null;
                        }

                        if (step.Prompt.StartsWith("Build this work item. It puts right a failure of this run", StringComparison.Ordinal))
                        {
                            OrchestrationKit.Write(tree, Path.Combine("src", "frame", "frame.cs"), "namespace Tool;\n");
                            return null;
                        }

                        foreach (var item in items.Where(item => step.Prompt.Contains($"src/{item}/**", StringComparison.Ordinal)))
                        {
                            OrchestrationKit.Write(tree, Path.Combine("src", item, "work.cs"), $"namespace Tool.{item};\n");

                            if (item == "i1")
                            {
                                red ??= tree;
                            }

                            if (item == "i2")
                            {
                                void Git(params string[] arguments) => prepared!.Harness.RunGitAsync(tree, arguments, Token).GetAwaiter().GetResult();
                                var based = prepared!.Harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token).GetAwaiter().GetResult()!;
                                Git("add", "--all");
                                Git("commit", "--quiet", "--allow-empty", "--message", "made inside");
                                Git("commit", "--quiet", "--amend", "--allow-empty", "--message", "made inside, said better");
                                Git("reset", "--quiet", "--soft", based);
                            }

                            if (item == "i3" && !limited)
                            {
                                limited = true;
                                return AgentEndings.AtLimit("the provider", new AgentAccountLimit(BalanceSpent: true, Key: "ANTHROPIC_API_KEY"), "the balance is spent", new Masking());
                            }
                        }

                        return null;
                    };
                },
                machine: steps => steps.Answer = run =>
                    run.Step.Name == "verify" && red is { } tree && !run.Spelling.Contains(".remedies", StringComparison.Ordinal) && run.Spelling.Contains("items[0]", StringComparison.Ordinal)
                        ? File.Exists(Path.Combine(tree, "src", "frame", "frame.cs")) ? MachineSteps.Green() : MachineSteps.Red(HarnessExit.CommandFailed, "the frame is not defined")
                        : null);

            var paused = await StartAsync(kit, "request=Ship the orders report.", "preapproved=yes");
            Assert.True(HarnessExit.Cancelled == paused.ExitCode, $"{paused.Message} | {string.Join(" | ", paused.Details ?? [])} | {Shown(kit)}");

            var done = await ResumeAsync(kit);
            Assert.True(HarnessExit.Success == done.ExitCode, $"{done.Message} | {string.Join(" | ", done.Details ?? [])} | {Shown(kit)}");

            Assert.Single(kit.Agents.Of("diagnostician"));
            Assert.All(items, item => Assert.True(File.Exists(Path.Combine(temp.Path, "src", item, "work.cs")), item));
            Assert.True(File.Exists(Path.Combine(temp.Path, "src", "frame", "frame.cs")));

            // Every builder's tree went as its item was released: the three items' and the remedy's.
            var flow = kit.Harness.OrchestrationStore.ReadSpeltFlow(kit.RunOf())!.Steps;
            var released = flow.Where(step => step.Step.EndsWith("release", StringComparison.Ordinal)).ToList();

            Assert.All(released, step => Assert.True(nameof(FlowInstanceState.Done) == step.State, $"{step.Instance}: {step.State} {step.Error}"));
            Assert.True(released.Count(step => step.Instance.EndsWith("].release", StringComparison.Ordinal)) == items.Length + 1, Shown(kit));
            Assert.All(released, step => Assert.False(Directory.Exists(Path.Combine(temp.Path, ".worktrees", "r1", step.Agent!)), step.Instance));

            // What is left is no refusal's: only the trees of agents that read, which the engine keeps while a step may go on
            // with their work and never asked to be deleted, each of which goes unforced once it is.
            foreach (var agent in trees.Where(Directory.Exists).Select(tree => Path.GetFileName(tree)))
            {
                var log = File.ReadAllText(kit.RunOf().LogFile(agent));
                var maker = Assert.Single(flow, step => step.Agent == agent && step.State == nameof(FlowInstanceState.Done));

                Assert.True(maker.Step.EndsWith("plan", StringComparison.Ordinal) || maker.Step.EndsWith("diagnose", StringComparison.Ordinal), $"{agent} of {maker.Instance} was left: {log}");
                Assert.DoesNotContain("delete-agent", log, StringComparison.Ordinal);

                var deleted = await kit.Harness.AgentService.DeleteAsync(temp.Path, "r1", agent, new FoldAllowances(), apply: true, discardUncommitted: false, Token);
                Assert.True(deleted.Succeeded, $"{agent}: {deleted.Message}");
            }

            Assert.All(trees, tree => Assert.False(Directory.Exists(tree), tree));
        }
    }
}
