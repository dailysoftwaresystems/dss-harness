using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>orient</c> step: what the run's repository is and has, read once at the start of the flow, so later steps
/// decide by its output - the branch and the one its pull request goes to, the commit the run started on, a remote and
/// whether it is on a forge, legs and how each tests, those whose tests the run's workflow runs in shards and nothing says
/// how to split, anchors and how the run's agents change them, CI, mutation arms - with what is dirty, which agents are open, who holds the main tree now, and what the work items of the newest run before it that built any really took. Its checkout is read by the probe the run's start reads (<see cref="FlowCheckout"/>), and each fact by
/// the owner of its rule.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="gitClient">Reads the checkout.</param>
/// <param name="fileSystem">Reads the mutation registry's file, and the files a test runner is told by.</param>
/// <param name="store">Reads the orchestrators and their agents.</param>
/// <param name="worktrees">Lists git's worktrees, which name agents beside their records.</param>
/// <param name="runLock">Spells the request for the main tree, as a hold asks it.</param>
/// <param name="treeHolders">Names who holds the main tree now.</param>
public sealed class OrientRunner(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IGitClient gitClient,
    IFileSystem fileSystem,
    OrchestrationStore store,
    IWorktreeService worktrees,
    RunLock runLock,
    TreeHolders treeHolders) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "orient";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var config = context.Config;
        var root = context.Layout.MainCheckoutRoot;
        var checkout = await FlowCheckout.ReadAsync(gitClient, root, place.Definition, platform, cancellationToken).ConfigureAwait(false);

        // What the output must say is there, or the step says why it is not: a run commits on a branch, and starts from
        // a commit.
        if (checkout.Branch is not { } branch)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.Refused, "the main checkout's HEAD is detached, and a run commits its work on a branch: check out the run's branch again");
        }

        if ((place.StartCommit ?? checkout.Head) is not { } startCommit)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"the main checkout's branch '{branch}' names no commit yet, and a run starts from one: commit first");
        }

        var baseBranch = checkout.BaseBranch(run.Read is { } read && read.TryGetValue("base", out var filled) && !filled.IsMissing ? filled.AsTemplateText() : null);
        var legs = LegSelection.Resolve(config, null).Legs;
        var held = treeHolders.Read(context.Layout, runLock.LocalTreesWhole(Type, RunId.New(), root), [], KeptCopiesAsked.None);

        if (held.Unread is { } unread)
        {
            // In the code the lock's refusal carries: a lock file that does not read is no failure of the step's work.
            return FlowStepResult.Ended(passed: false, unread.ExitCode, $"who holds the main tree could not be read: {unread.Message.TrimEnd('.')}");
        }

        if (held.FirstFailed is { } failed)
        {
            // The lock reads, and who holds could not be told all the same - a tree an entry of it names whose way cannot be
            // walked: in the code the failure carries, its words the one wording of it, a place its way could not be seen past
            // carried on by the one factory of a stop part way (KnownCauses.PartWayOf.Outcome), answered as the step's result,
            // never raised out of it.
            return FlowStepResult.Failed(KnownCauses.PartWay(failed.Failure).Outcome($"who holds the main tree could not be told: {failed.Words}"));
        }

        // The listed worktrees read once, by the run whose agent each is: each run takes its own by its name, never every
        // worktree read again for each run.
        var trees = WorktreeAddress.AgentsByOrchestrator(await worktrees.ListAsync(root, cancellationToken).ConfigureAwait(false), worktree => worktree.Name);

        var output = new JsonObject
        {
            ["branch"] = branch,
            ["baseBranch"] = baseBranch,
            ["startCommit"] = startCommit,
            ["hasRemote"] = checkout.HasRemote,
            ["onForge"] = checkout.OnForge,
            ["hasLegs"] = legs.Count > 0,
            ["legCount"] = legs.Count,
            ["anchors"] = Anchors.AnchorCitationService.RootsOf(config.Anchors).Count > 0,
            ["issueTools"] = KeptIssueWords.Whole(config, place.Definition),

            // CI is read through the forge, on the branch the pull request goes to: with no forge or no base there is
            // nothing it could be read on.
            ["ciConfigured"] = config.Ci.Unset().Count == 0 && baseBranch is not null && checkout.OnForge,
            ["hasMutations"] = MutationService.Declares(context, fileSystem),
            ["legs"] = new JsonArray([.. legs.Select(leg => (JsonNode)LegOf(config, leg))]),
            ["tests"] = new JsonArray([.. legs.Select(leg => TestsOf(config, leg)).OfType<JsonNode>()]),

            // One for each way that is missing, named by the first leg asked for that would use it: what builds one
            // builds it for them all.
            ["unsharded"] = new JsonArray([.. UnshardedLegs.Of(config, root, fileSystem, FlowShards.Asked(place.Definition, config)).Select(alike => (JsonNode)new JsonObject
            {
                ["leg"] = alike.Leg,
                ["legs"] = new JsonArray([.. alike.Legs.Select(leg => (JsonNode)leg.Name)]),
                ["program"] = alike.Invocation.Runner,
                ["shards"] = alike.Shards,
            })]),
            ["dirtyPaths"] = new JsonArray([.. checkout.Dirty.Select(path => (JsonNode)path)]),
            ["openAgents"] = new JsonArray([.. OpenAgents(store, context.Layout, trees)]),
            ["inFlight"] = new JsonArray([.. held.Holders.Select(holder => (JsonNode)holder.Said)]),
            ["itemSizes"] = new JsonArray([.. EarlierSizes(store, context.Layout, place.Run).Select(line => (JsonNode)line)]),
        };

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);
    }

    /// <summary>
    /// The measured sizes (<see cref="FlowItemSizes"/>) of the work items of the newest run before <paramref name="run"/> that
    /// built any, a line each, after a line for each newer run that does not read, for its items' are not known; none where no
    /// run built one. The runs' states are read, and of each run looked at, the newest first, its steps until one built an item.
    /// </summary>
    /// <param name="store">The repository's runs.</param>
    /// <param name="layout">The repository.</param>
    /// <param name="run">The run that asks.</param>
    private static IReadOnlyList<string> EarlierSizes(OrchestrationStore store, HarnessLayout layout, string run)
    {
        var lines = new List<string>();
        var earlier = new List<(OrchestratorLayout Run, DateTimeOffset StartedAt)>();

        foreach (var orchestrator in store.Orchestrators(layout).Where(one => !string.Equals(one.Name, run, StringComparison.Ordinal)))
        {
            if (Read(orchestrator, () => store.ReadFlowState(orchestrator)) is { } state)
            {
                earlier.Add((orchestrator, state.StartedAt));
            }
        }

        foreach (var (orchestrator, _) in earlier.OrderByDescending(one => one.StartedAt).ThenBy(one => one.Run.Name, StringComparer.Ordinal))
        {
            if (Read(orchestrator, () => store.ReadFlow(orchestrator)) is { } flow && FlowItemSizes.Of(flow) is [_, ..] sizes)
            {
                return [.. lines, .. sizes];
            }
        }

        return lines;

        // A run deleted as it is read is none, as for its agents; one that does not read says so.
        T? Read<T>(OrchestratorLayout orchestrator, Func<T?> read)
            where T : class
        {
            try
            {
                return store.RecordsOfTheRun(orchestrator, read).Read;
            }
            catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
            {
                lines.Add($"what run '{orchestrator.Name}' built is not known: {KnownCauses.Words(met)}");
                return null;
            }
        }
    }

    /// <summary>
    /// The open agents of every run of the repository, each run's agents read held to that run
    /// (<see cref="OrchestrationStore.RecordsOfTheRun{T}"/>): a run deleted as they are read - gone from the moment its
    /// deletion begins (<see cref="OrchestrationStore.Gone"/>) - is passed over, never another run's removal failing this
    /// one's step. One whose agents cannot be read is named with why (<c>unreadable</c>) in place of its agents, for one may be
    /// open there.
    /// </summary>
    /// <param name="store">The repository's runs.</param>
    /// <param name="layout">The repository.</param>
    /// <param name="trees">The listed worktrees, by the run whose agent each is.</param>
    private static IEnumerable<JsonNode> OpenAgents(OrchestrationStore store, HarnessLayout layout, ILookup<string, (string Agent, WorktreeListing Listed)> trees)
    {
        foreach (var orchestrator in store.Orchestrators(layout))
        {
            IReadOnlyList<AgentEntry>? agents = null;
            string? unread = null;

            try
            {
                agents = store.RecordsOfTheRun(orchestrator, () => store.Agents(orchestrator)).Read;
            }
            catch (Exception met) when (KnownCauses.UnplacedOrPlace(met))
            {
                unread = KnownCauses.Words(met);
            }

            if (unread is not null)
            {
                yield return new JsonObject { ["run"] = orchestrator.Name, ["unreadable"] = unread };
            }

            if (agents is null)
            {
                continue;
            }

            foreach (var agent in OrchestrationRules.OpenAgents(agents, trees[orchestrator.Name].Select(tree => tree.Agent)))
            {
                yield return new JsonObject { ["run"] = orchestrator.Name, ["agent"] = agent };
            }
        }
    }

    /// <summary>
    /// What <paramref name="leg"/> builds and for what, as the configuration declares it: its system and processor, its
    /// configuration, its sanitizer, null where it names none, its project - the default where it names none, null where there
    /// is none - and the toolchain its variant is keyed by (<see cref="VariantKey.For"/>).
    /// </summary>
    private static JsonObject LegOf(Configuration.HarnessConfig config, SelectedLeg leg)
        => new()
        {
            ["name"] = leg.Name,
            ["os"] = leg.Leg.Os,
            ["processor"] = leg.Leg.Processor,
            ["config"] = leg.Leg.Config,
            ["sanitizer"] = leg.Leg.Sanitizer,
            ["project"] = VariantKey.ProjectFor(config, leg.Leg)?.Name,
            ["toolchain"] = VariantKey.For(config, leg.Leg, leg.Leg.Os).Toolchain,
        };

    /// <summary>
    /// How <paramref name="leg"/> tests, where it does - its test invocation as <see cref="TestInvocationResolver"/>
    /// merges it for the leg's operating system: the program, the option a person's filter is given through, the exclusions
    /// its arguments apply and those a leg on a host leaves out - so a planner knows how each leg runs its tests; the names
    /// it writes are found in the leg's own listing, never given that option. Null for a leg that runs no tests.
    /// </summary>
    private static JsonObject? TestsOf(Configuration.HarnessConfig config, SelectedLeg leg)
    {
        if (TestInvocationResolver.SettingsFor(config, leg.Leg, VariantKey.ProjectFor(config, leg.Leg)) is not { } settings
            || TestInvocationResolver.InvocationFor(settings, leg.Leg.Os) is not { Runner.Length: > 0 } invocation)
        {
            return null;
        }

        return new JsonObject
        {
            ["name"] = leg.Name,
            ["program"] = invocation.Runner,
            ["filterArg"] = invocation.FilterArg,
            ["exclude"] = new JsonArray([.. TestInvocationResolver.ExclusionsOf(invocation).Select(name => (JsonNode)name)]),
            ["remoteExcludes"] = new JsonArray([.. (invocation.RemoteExcludes ?? []).Select(name => (JsonNode)name)]),
        };
    }
}
