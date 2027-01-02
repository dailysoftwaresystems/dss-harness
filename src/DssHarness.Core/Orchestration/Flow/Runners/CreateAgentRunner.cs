using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>create-agent</c> step, and the making of every agent a run makes: the agent the engine named for the step,
/// made through <see cref="IAgentService.CreateAsync(AgentCreateRequest, CancellationToken)"/> for the model written beside its name, with a worktree - or, for
/// a read-only reason step, one that only reads (<see cref="AgentCreateRequest.ReadsOnly"/>), whose tree is made by the same
/// making and brought to the main checkout's HEAD, or to the commit its step names, as each of its steps starts
/// (<see cref="ReadyAsync"/>). A step run again
/// is not simply made again: the agent's record and seed are read first - none, and it is made; whole, it is done; made part
/// way with the commit its worktree was made from recorded, its seeding is finished; made part way with no such commit, it
/// is deleted abandoned, and closed - its removal begun - its removal is finished, and the step fails either way, for
/// the name it was given is then spent, as it is where the agent was deleted.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record and seed.</param>
/// <param name="agents">Makes, seeds, readies and deletes agents.</param>
/// <param name="fileSystem">Finds the made agent's worktree, where the step takes the run's issues.</param>
/// <param name="issues">Files the issues a step that takes them is handed; null where none is filed.</param>
/// <param name="treeRooms">Gives back the room the run claimed for an agent's worktree, once it is made (<see cref="AgentTreeRooms"/>); null where none is claimed.</param>
public sealed class CreateAgentRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IAgentService agents, IFileSystem? fileSystem = null, FlowIssues? issues = null, AgentTreeRooms? treeRooms = null) : IFlowStepTypeRunner
{
    /// <inheritdoc/>
    public string Type => "create-agent";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        var made = await MakeAsync(run, readsOnly: false, cancellationToken).ConfigureAwait(false);

        return made.Passed && run.ToFile.Count > 0
            ? await FileAsync(run, made, cancellationToken).ConfigureAwait(false)
            : made;
    }

    /// <summary>
    /// Files each issue <paramref name="run"/> is handed (<see cref="FlowStepRun.ToFile"/>) as the made agent's own, to go in
    /// as its work is folded: a new one, or what this run knows of it added to the one the repository keeps of that title.
    /// The step's output says each under <c>filed</c>, by its issue and the id it is filed under. A step run again files none
    /// twice: the same call again changes nothing.
    /// </summary>
    private async Task<FlowStepResult> FileAsync(FlowStepRun run, FlowStepResult made, CancellationToken cancellationToken)
    {
        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var agent = run.Made!.Name;

        if (fileSystem is null
            || store.ReadAgent(layout, agent) is not { } record
            || AgentWorktrees.WorkedIn(fileSystem, record, context.Layout) is not { } worktree
            || issues?.Of(context, layout, agent, worktree) is not { } kept)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' is handed issues to file, and agent '{agent}' of '{place.Run}' has nowhere to file them");
        }

        var filed = new JsonArray();

        foreach (var issue in run.ToFile)
        {
            var (id, refused) = await FiledAsync(kept, issue, cancellationToken).ConfigureAwait(false);

            if (refused is not null)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"what the workaround built of '{issue.Title}' leaves open is not filed: {refused}");
            }

            filed.Add(new JsonObject { ["issue"] = issue.Issue, ["id"] = id });
        }

        return made with { Output = new JsonObject { ["agent"] = agent, ["filed"] = filed } };
    }

    /// <summary>The id <paramref name="issue"/> is filed under, or why it is not.</summary>
    private static async Task<(string? Id, string? Refused)> FiledAsync(IAgentIssues kept, FlowIssueToFile issue, CancellationToken cancellationToken)
    {
        var answer = await kept.FileAsync(issue.Filed, cancellationToken).ConfigureAwait(false);

        if (answer is { Ok: false, Id: { } there })
        {
            // It is there already as that id: what this run knows of it is added to what it says, and one that is closed is
            // opened again, for the triage showed it on the commit the run began on.
            answer = await kept.AmendAsync(there, issue.Added(closed: false), cancellationToken).ConfigureAwait(false);

            if (!answer.Ok)
            {
                answer = await kept.AmendAsync(there, issue.Added(closed: true), cancellationToken).ConfigureAwait(false);
            }

            answer = answer with { Id = there };
        }

        return answer is { Ok: true, Id: { } id } ? (id, null) : (null, answer.Text);
    }

    /// <summary>
    /// Brings the tree of <paramref name="agent"/>, an agent that only reads, to the main checkout's HEAD - or to the commit
    /// the step's <c>commit</c> names, as the engine filled it where the step started - as a step that works as it starts:
    /// its first, and every one that goes on with its work - made where it is not there, its earlier writes discarded where
    /// it is (<see cref="IAgentService.ReadyAsync"/>), so the tree the step reads is exactly what that commit holds - the
    /// main checkout's at that moment, where the step names none - and the agent's record names the attempt it was brought
    /// for (<see cref="ReadiedFor"/>). Null where it is; the step's ending, failed with why, where it is not - a commit the
    /// repository does not hold among them, nothing of the tree changed.
    /// </summary>
    /// <param name="run">The step that starts, its templates filled.</param>
    /// <param name="agent">The agent it works as.</param>
    /// <param name="named">Whether the agent's record names the attempt once the tree stands there; false for one that goes on in its conversation, whose runner names it once its agent is told.</param>
    /// <param name="cancellationToken">Cancels what has not begun writing; the service sees a making or a bringing through once it has.</param>
    public async Task<FlowStepResult?> ReadyAsync(FlowStepRun run, string agent, bool named, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, _) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var commit = run.Step.Commit;
        var ready = await agents.ReadyAsync(new AgentReadyRequest(place.Repository, place.Run, agent, commit, named ? ReadiedFor(run) : null), cancellationToken).ConfigureAwait(false);
        var target = commit is null ? "the main checkout's HEAD" : "the commit its step names";

        return ready.Outcome.Succeeded
            ? null
            : Ended(run, agent, ready.Outcome, $"the tree of agent '{agent}' of '{place.Run}', which only reads, was not brought to {target}: {ready.Outcome.Message}");
    }

    /// <summary>
    /// The step attempt <paramref name="run"/> is, as a read-only agent's record names the attempt its tree was last brought
    /// for (<see cref="AgentRecord.ReadiedFor"/>): its instance and its attempt, the same for every run of one attempt -
    /// its start and each answer it goes on with - and for one that took over an answer, the attempt whose conversation it goes on with.
    /// </summary>
    /// <param name="run">The step that starts.</param>
    public static AgentReadiedFor ReadiedFor(FlowStepRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return new(run.Instance, run.GoesOnFrom ?? run.Attempt);
    }

    /// <summary>
    /// Makes the agent <paramref name="run"/>'s step was named (<see cref="FlowStepRun.Made"/>), or finishes making it:
    /// with a worktree, handed nothing where the step says <c>empty</c>, or to only read where <paramref name="readsOnly"/>.
    /// Its output names the agent.
    /// </summary>
    /// <param name="run">The step, with the agent the engine named for it.</param>
    /// <param name="readsOnly">Whether the agent only reads, its tree never folded, as a read-only reason step's does.</param>
    /// <param name="cancellationToken">Cancels what has not begun writing; the service sees a making through once it has.</param>
    public async Task<FlowStepResult> MakeAsync(FlowStepRun run, bool readsOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        try
        {
            return await MakeNowAsync(run, readsOnly, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Made or not, the room read from here on shows what of it the disk holds.
            if (run.Place is { } place)
            {
                treeRooms?.GiveBack(place.Run, run.Instance);
            }
        }
    }

    /// <summary>As <see cref="MakeAsync"/>, the room claimed for the agent's worktree still held.</summary>
    private async Task<FlowStepResult> MakeNowAsync(FlowStepRun run, bool readsOnly, CancellationToken cancellationToken)
    {
        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);

        if (run.Made is not { } made)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' makes an agent, and the engine named none for it");
        }

        if (made.Model is not { } model)
        {
            return FlowStepResult.Ended(
                passed: false,
                HarnessExit.ConfigInvalid,
                $"'{run.Spelling}' makes agent '{made.Name}', and no model resolves for it: it is made for the model of the first reason step that works in it, or the default tier's first, or that of the first reason step that names its definition; name a tier under defaults.agentTier, or a model on one of those steps");
        }

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var empty = run.Step.Empty == true;
        var record = store.ReadAgent(layout, made.Name);
        var unfinished = record is { State: AgentStates.Live, Reads: false }
            && AgentService.MakingUnfinished(record, store.ReadSeed(layout, made.Name)) is not null;

        if (unfinished && record!.Base is not null)
        {
            // Its worktree is there and its base recorded: its seeding is what did not finish, and is finished now -
            // over whatever of it the cut-off making wrote.
            var seeded = await agents.SeedAsync(new AgentSeedRequest(place.Repository, place.Run, made.Name, empty, Force: true) { Mends = run.Mends }, cancellationToken).ConfigureAwait(false);

            return seeded.Outcome.Succeeded
                ? Made(made.Name, seeded.Facts?.Waited)
                : FlowStepRunners.Ended(seeded.Outcome, $"agent '{made.Name}' of '{place.Run}' was made part way, and finishing its seeding did not succeed: {seeded.Outcome.Message}");
        }

        if (record is { State: AgentStates.Deleted })
        {
            return Spent($"agent '{made.Name}' of '{place.Run}' was deleted, and an agent's name is never given twice; the step's next attempt makes a new agent");
        }

        if (unfinished || record is { State: AgentStates.Closed })
        {
            // Made part way with nothing of it measurable, it cannot be finished and is dropped; closed, its removal began
            // and is what is finished. Either way it is never the step's agent, and its name is spent with it.
            var why = unfinished
                ? "was made part way and recorded no commit its worktree was made from"
                : "was closed, its worktree's removal begun";
            var deleted = await agents.DeleteAsync(
                new DeleteAgentRequest(place.Repository, place.Run, made.Name, new FoldAllowances(), Apply: true, DiscardUncommitted: true) { ByRun = true },
                cancellationToken).ConfigureAwait(false);

            return deleted.Outcome.Succeeded
                ? Spent($"agent '{made.Name}' of '{place.Run}' {why}, so it was deleted{(unfinished ? ", its work abandoned" : string.Empty)}; its name is spent, and the step's next attempt makes a new agent")
                : FlowStepRunners.Ended(deleted.Outcome, $"agent '{made.Name}' of '{place.Run}' {why}, and deleting it did not finish: {deleted.Outcome.Message}");
        }

        // None, and it is made; one there, whole, is answered as already made where it is what the step asked for, and
        // refused, saying what it is, where it is not. A whole one is never handed anything again. A reader's tree is made
        // where its step reads for the attempt that makes it - at the commit its step names, else at the main checkout's
        // HEAD - so the attempt's start finds it brought there already (ReadyAsync), and brings it nowhere again.
        var created = await agents.CreateAsync(
            new AgentCreateRequest(place.Repository, place.Run, made.Name, model, Empty: record is null && empty, Session: null, ReadsOnly: readsOnly)
            {
                ReadiedFor = readsOnly ? ReadiedFor(run) : null,
                Commit = readsOnly ? run.Step.Commit : null,
                ByRun = true,
                Mends = run.Mends,
            },
            cancellationToken).ConfigureAwait(false);

        return created.Outcome.Succeeded
            ? Made(made.Name, created.Facts?.Waited)
            : Ended(run, made.Name, created.Outcome, created.Outcome.Message);
    }

    /// <summary>
    /// The step's ending where <paramref name="agent"/>'s worktree was not made: its failure, <paramref name="error"/> - or the question its person is asked, where a path in it would be too long for
    /// this machine: no step's work is at fault and none mends it, so the run waits for them and the step runs again.
    /// </summary>
    private static FlowStepResult Ended(FlowStepRun run, string agent, CommandOutcome outcome, string error)
        => outcome.Cause != OutcomeCause.PathTooLong
            ? FlowStepRunners.Ended(outcome, error)
            : FlowStepRunners.TooLong(run, $"the worktree of agent '{agent}' cannot be made", outcome.Message, also: null, underRoot: true);

    /// <summary>The step's ending where the agent it was named can never be its agent: it fails, and the name is spent.</summary>
    private static FlowStepResult Spent(string why)
        => new()
        {
            Asked = null,
            Passed = false,
            Exit = HarnessExit.Refused,
            Error = why,
            NameSpent = true,
        };

    /// <summary>The step's ending where its agent is made: its output names it, and says how long it waited for the main tree's lock where it did.</summary>
    private static FlowStepResult Made(string agent, TimeSpan? waited)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: MainTreeWriteLock.WaitedFor(waited ?? TimeSpan.Zero, new JsonObject { ["agent"] = agent }));
}
