using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Anchors;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>What list-orchestrator reports: each orchestrator, and where each of its agents stands.</summary>
public static class OrchestrationReports
{
    /// <summary>What list-orchestrator reports.</summary>
    /// <param name="orchestrators">The orchestrators listed.</param>
    /// <param name="questions">Whether to list every question a run raised and what became of it.</param>
    /// <param name="json">Whether to answer with one JSON document rather than lines.</param>
    /// <param name="unread">Those a listing of every run could not read, each named with why and the way on, the listing ending in their code (<see cref="ListedUnread"/>); null for none.</param>
    /// <remarks>
    /// Each step instance of a run is listed, with its state, its visit, its attempt, its agent and its own directory, where
    /// the run was read with where each is kept (<see cref="FlowRunInventory.Steps"/>) - one fact, never a flag beside it.
    /// </remarks>
    public static CommandOutcome List(IReadOnlyList<OrchestratorInventory> orchestrators, bool questions, bool json, IReadOnlyList<ListedUnread>? unread = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrators);

        var untold = unread ?? [];
        var message = ListedUnread.Said(orchestrators.Count == 0 ? "no orchestrators" : ReportText.Counted(orchestrators.Count, "orchestrator"), untold, "orchestrator");
        var code = ListedUnread.CodeOf(untold);

        return json
            ? new CommandOutcome(code, message) { Data = [ListedUnread.Into(Document(orchestrators, questions), untold).ToText(ReportJson.Options)], Quiet = true }
            : new CommandOutcome(code, message, [.. Lines(orchestrators, questions), .. untold.Select(one => one.Line)]);
    }

    /// <summary>
    /// The listing list-orchestrator answers with where it stops before it lists anything - a --directory that does not
    /// exist, a repository not initialised: its own document, listing no orchestrator, after the code it exits with and
    /// the line it ends on.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string ListStopped(int exitCode, string summary) => ReportJson.Stopped(exitCode, summary, Document([], false));

    /// <summary>
    /// The flow document a run verb answers with where it stops before its session - a bad name, a --directory that is
    /// not there, a definition the repository does not declare: the session it would have run, empty, after the code it
    /// exits with and the line it ends on - the document a session's end fills (<see cref="Flow.FlowReports.Document"/>).
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string FlowStopped(int exitCode, string summary)
        => Flow.FlowReports.Document(Flow.FlowRunResult.Empty(exitCode, summary));

    private static IEnumerable<string> Lines(IReadOnlyList<OrchestratorInventory> orchestrators, bool questions)
    {
        foreach (var orchestrator in orchestrators)
        {
            var record = orchestrator.Record;

            // What counts against the limit is each open agent but the paused ones and those a use counts itself, named beside them.
            var (paused, ownPool) = FlowStatus.CountsBeside(orchestrator.Run?.Flow, orchestrator.Open);

            yield return $"{record.Name}  model {record.Model}, {orchestrator.Open.Count - paused.Count - ownPool.Count} of at most {ReportText.Counted(record.Parallel, "agent")} open{(paused.Count > 0 ? $", and paused beside them: {string.Join(", ", paused)}" : string.Empty)}{(ownPool.Count > 0 ? $", and counted by a use's own maxOpenAgents: {string.Join(", ", ownPool)}" : string.Empty)}{Session(record.Session)}";

            foreach (var line in RunLines(orchestrator, questions))
            {
                yield return $"  {line}";
            }

            foreach (var agent in orchestrator.Agents)
            {
                yield return $"  {Line(orchestrator.Layout.Name, agent)}";
            }

            foreach (var worktree in orchestrator.WorktreesWithoutAgent)
            {
                yield return $"  worktree {worktree.Name} at '{worktree.Path}' has no agent of this orchestrator's recording it";
            }

            foreach (var link in orchestrator.AgentLinks ?? [])
            {
                yield return $"  no agent, nothing looked at: {link.Why}";
            }
        }
    }

    /// <summary>A run's own lines, from <c>flow.json</c>, <c>steps.jsonl</c> and <c>questions.jsonl</c>: its definition, its status, what runs next, its open question, the file of each fix plan made - and each step instance where the run was read with them, with <paramref name="questions"/> every question it raised.</summary>
    private static IEnumerable<string> RunLines(OrchestratorInventory orchestrator, bool questions)
    {
        if (orchestrator.Run is not { } run)
        {
            yield break;
        }

        var flow = run.Flow;
        // Every instance the lines name is said by its whole spelling, the run's instances - and what its plan updates
        // link - read once.
        var ids = Flow.FlowInstanceTree.Of(flow, run.Updates);

        yield return $"run of '{flow.Definition}': {run.Status}, {run.Engine.Said}";

        foreach (var blocker in Flow.FlowBlocker.Holding(flow, ids).Concat(Flow.FlowBlocker.Critical(flow)))
        {
            yield return blocker.Whole();
        }

        if (flow.Next.Count > 0)
        {
            yield return $"runs next: {string.Join(", ", flow.Next.Select(ids.Spelt))}";
        }

        if (run.Questions?.Open is { Count: > 0 } open)
        {
            foreach (var question in open)
            {
                yield return $"open question {question.Id} ({question.Kind}): {question.ProblemShown?.Happened ?? question.Kind}";
            }
        }

        // Where every question is listed, each says its own plan.
        foreach (var plan in questions ? [] : Flow.FlowReports.PlansOf(run.Questions, orchestrator.Layout))
        {
            yield return plan.Said;
        }

        foreach (var update in run.Updates?.Updates ?? [])
        {
            foreach (var line in UpdateLines(update, ids))
            {
                yield return line;
            }
        }

        if (run.Steps is { } kept)
        {
            foreach (var (step, directory, behind) in kept)
            {
                yield return $"step {ids.Spelt(step.Instance)}: {step.State.ToLower(CultureInfo.InvariantCulture)} (visit {step.Visit.ToString(CultureInfo.InvariantCulture)}, attempt {step.Attempt.ToString(CultureInfo.InvariantCulture)}){(step.Agent is { } agent ? $", agent {agent}" : string.Empty)}"
                    + (directory is not null ? $" at '{directory}'" : $", nothing looked at: {behind}");
            }
        }

        if (questions && run.Questions is { } held)
        {
            foreach (var line in Flow.QuestionsText.Of(held, orchestrator.Layout))
            {
                yield return line;
            }
        }
    }

    /// <summary>
    /// Where one plan update stands, as the listing says it: what raised it, what became of it - and, of one that is
    /// done, each piece that has not ended yet with the step that carries it, and the iteration it added - each instance by
    /// its spelling (<paramref name="ids"/>).
    /// </summary>
    private static IEnumerable<string> UpdateLines(Flow.FlowUpdateEntry update, Flow.FlowInstanceTree ids)
    {
        yield return $"plan update {update.Id} ({Flow.FlowReports.RaisedSaidOf(ids, update)}): {update.State}{(update.State == Flow.FlowUpdateStates.UnderWay ? $" - {update.HoldSaid(ids)}" : update.Why is { } why ? $" - {why}" : string.Empty)}";

        if (update.State != Flow.FlowUpdateStates.Done)
        {
            yield break;
        }

        foreach (var piece in update.ThePieces.Where(piece => piece.Kind != Flow.FlowUpdatePieceKinds.Told && piece.Ended is null))
        {
            yield return piece.CarriedBy is { } carried
                ? $"  piece {piece.Kind} '{piece.ItemName()}' is carried out by '{ids.Spelt(carried)}'"
                : piece.Placed is { } placed
                    ? $"  piece {piece.Kind} '{piece.ItemName()}' is placed in '{ids.Spelt(placed)}' and not drawn yet"
                    : piece.Withdrawal == true
                        ? $"  piece {piece.Kind} '{piece.ItemName()}' is taken out of the work items of {piece.OwedTo}"
                        : $"  piece {piece.Kind} '{piece.ItemName()}' is owed to {piece.OwedTo}";
        }

        if (update.AddedIteration is { } added)
        {
            yield return update.AddedWithdrawnBy is { } by
                ? $"  {Flow.FlowReports.TakenBackSaidOf(ids, added, update.Id, by)}"
                : $"  {Flow.FlowReports.IterationSaidOf(ids, added)} was added for update {update.Id}";
        }

        if (update.AskedAtBound is { } asked)
        {
            yield return $"  {Flow.FlowReports.AskedAtBoundSaidOf(ids, asked, update.Id)}";
        }

        if (update.CheckedAgain is { } again)
        {
            yield return $"  {Flow.FlowReports.CheckedAgainSaidOf(ids, again, update.Id)}";
        }
    }

    private static string Line(string orchestrator, AgentInventory agent)
    {
        if (agent.Entry.Record is not { } record)
        {
            return agent.Entry.Unrecorded
                ? $"{agent.Entry.Name}  no agent: {agent.Entry.Problem}, so its folder names none; {DeleteAgentLine(orchestrator, agent.Entry.Name)} takes it away"
                : $"{agent.Entry.Name}  unreadable: {agent.Entry.Problem}";
        }

        var kept = agent.Evidence.Count == 0 && agent.Transcripts == 0
            ? string.Empty
            : $"; kept {ReportText.Counted(agent.Evidence.Count, "evidence set")}, {ReportText.Counted(agent.Transcripts, "transcript file")}";

        var abandoned = record.Abandoned is true ? ", abandoned" : string.Empty;

        return record.State switch
        {
            AgentStates.Live when record.Reads && agent.WorktreeExists => $"{record.Name}  live, only reads, in its tree at '{agent.WorktreePath}', base {Base(record.Base)}{kept}",
            AgentStates.Live when record.Reads => $"{record.Name}  live, only reads, and has no tree yet: the start of its next step makes it{kept}",
            AgentStates.Live when !agent.WorktreeExists => $"{record.Name}  live, and its worktree is gone from '{agent.WorktreePath}'{kept}",
            AgentStates.Live when agent.WorktreeProblem is { } problem => $"{record.Name}  live, and its worktree at '{agent.WorktreePath}' cannot be worked on: {problem.TrimEnd('.')}{kept}",
            AgentStates.Live => $"{record.Name}  live at '{agent.WorktreePath}', base {Base(record.Base)}{Session(record.Session)}{kept}",
            AgentStates.Closed => $"{record.Name}  closed at {Moment(record.Closing!.At)}{abandoned}, and its removal did not finish{(agent.WorktreeExists ? $": its worktree is still at '{agent.WorktreePath}'" : string.Empty)}{kept}",
            _ => $"{record.Name}  deleted at {Moment(record.DeletedAt!.Value)}{abandoned}{kept}",
        };
    }

    private static JsonObject Document(IReadOnlyList<OrchestratorInventory> orchestrators, bool questions)
    {
        var list = new JsonArray();

        foreach (var orchestrator in orchestrators)
        {
            var record = orchestrator.Record;
            var agents = new JsonArray();

            foreach (var agent in orchestrator.Agents)
            {
                agents.Add(AgentNode(orchestrator, agent));
            }

            var worktrees = new JsonArray();

            foreach (var worktree in orchestrator.WorktreesWithoutAgent)
            {
                worktrees.Add(new JsonObject { ["name"] = worktree.Name, ["path"] = worktree.Path });
            }

            list.Add(new JsonObject
            {
                ["name"] = record.Name,
                ["model"] = record.Model,
                ["createdAt"] = Moment(record.CreatedAt),
                ["parallel"] = record.Parallel,
                ["open"] = new JsonArray([.. orchestrator.Open.Select(name => (JsonNode?)name)]),
                ["session"] = record.Session,
                ["directory"] = orchestrator.Layout.Directory,
                ["log"] = orchestrator.Layout.LogFile(record.Name),
                ["agents"] = agents,
                ["worktreesWithoutAgent"] = worktrees,
                ["run"] = RunNode(orchestrator.Layout, orchestrator.Run, questions),
            });

            // A link among the run's agents is named where one stands: no agent, nothing looked at through it.
            if (orchestrator.AgentLinks is { Count: > 0 } links)
            {
                ((JsonObject)list[^1]!)["agentLinks"] = new JsonArray([.. links.Select(link => (JsonNode?)new JsonObject { ["path"] = link.Path, ["why"] = link.Why })]);
            }
        }

        return new JsonObject { ["orchestrators"] = list };
    }

    /// <summary>
    /// One step of a run as the listing's document, and its state's, hold it: its instance by its spelling, how it stands and
    /// where it is kept - where it is behind a link, that link's refusal too.
    /// </summary>
    /// <param name="held">The step.</param>
    /// <param name="ids">The run's instances.</param>
    internal static JsonObject StepNode(FlowRunStepKept held, Flow.FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(ids);

        var node = new JsonObject
        {
            ["instance"] = ids.Spelt(held.Step.Instance),
            ["state"] = held.Step.State,
            ["visit"] = held.Step.Visit,
            ["attempt"] = held.Step.Attempt,
            ["agent"] = held.Step.Agent,
            ["directory"] = held.Directory,
        };

        if (held.Behind is { } behind)
        {
            node["behind"] = behind;
        }

        return node;
    }

    /// <summary>What a run's engine is doing, as the listing's document, and its state's, hold it.</summary>
    /// <param name="engine">What it is doing.</param>
    internal static JsonObject EngineNode(FlowEngineState engine)
    {
        ArgumentNullException.ThrowIfNull(engine);

        return new JsonObject
        {
            ["state"] = engine.State,
            ["process"] = engine.Process,
            ["leftRunning"] = new JsonArray([.. engine.LeftRunning.Select(id => (JsonNode?)id)]),
        };
    }

    /// <summary>A run as the listing's document holds it: its definition, its status, its engine, what runs next, its open questions, each fix plan made, its plan updates as its report's document holds them - and each step instance where the run was read with them, and every question where asked for.</summary>
    private static JsonNode? RunNode(OrchestratorLayout layout, FlowRunInventory? run, bool questions)
    {
        if (run is null)
        {
            return null;
        }

        // Every instance the document names is said by its whole spelling, as the lines say it: the run's instances, and
        // what its plan updates link, read once.
        var ids = Flow.FlowInstanceTree.Of(run.Flow, run.Updates);

        return new JsonObject
        {
            ["definition"] = run.Flow.Definition,
            ["status"] = run.Flow.Status,
            ["blocking"] = new JsonArray([.. Flow.FlowBlocker.Holding(run.Flow, ids).Select(blocker => blocker.ToJson())]),
            ["critical"] = new JsonArray([.. Flow.FlowBlocker.Critical(run.Flow).Select(critical => critical.ToJson())]),
            ["engine"] = EngineNode(run.Engine),
            ["next"] = new JsonArray([.. run.Flow.Next.Select(next => (JsonNode?)ids.Spelt(next))]),
            ["openQuestions"] = new JsonArray([.. (run.Questions?.Open ?? []).Select(question => (JsonNode?)question.Id)]),
            ["plans"] = new JsonArray([.. Flow.FlowReports.PlansOf(run.Questions, layout).Select(plan => plan.ToJson())]),
            ["updates"] = new JsonArray([.. (run.Updates?.Updates ?? []).Select(update => Flow.FlowReports.UpdateOf(update, ids))]),
            ["steps"] = run.Steps is { } kept ? new JsonArray([.. kept.Select(held => StepNode(held, ids))]) : null,
            ["questions"] = questions && run.Questions is { } held ? new JsonArray([.. held.Questions.Select(question => new JsonObject
            {
                ["id"] = question.Id,
                ["state"] = question.State,
                ["kind"] = question.Kind,
                ["problem"] = question.ProblemShown?.Happened,
                ["plan"] = Flow.FlowReports.PlanOf(question, layout),
            })]) : null,
        };
    }

    private static JsonObject AgentNode(OrchestratorInventory orchestrator, AgentInventory agent)
    {
        var layout = orchestrator.Layout;
        var name = agent.Entry.Name;

        if (agent.Entry.Record is not { } record)
        {
            return new JsonObject { ["name"] = name, ["unreadable"] = agent.Entry.Problem };
        }

        var evidence = new JsonArray();

        foreach (var directory in agent.Evidence)
        {
            evidence.Add(Path.Combine(agent.Place.Directory, directory));
        }

        var node = new JsonObject
        {
            ["name"] = record.Name,
            ["state"] = record.State,
            ["model"] = record.Model,
            ["createdAt"] = Moment(record.CreatedAt),
            ["worktree"] = record.Worktree,
            ["kind"] = record.Tree,
            ["path"] = agent.WorktreePath,
            ["worktreeExists"] = agent.WorktreeExists,
            ["worktreeProblem"] = agent.WorktreeProblem,
            ["baseCommit"] = record.Base,
            ["session"] = record.Session,
            ["closedAt"] = record.Closing is { } closing ? Moment(closing.At) : null,
            ["deletedAt"] = record.DeletedAt is { } deleted ? Moment(deleted) : null,
            ["abandoned"] = record.Abandoned,
            ["record"] = agent.Place.RecordFile,
            ["seed"] = agent.Place.SeedFile,
            ["shared"] = agent.Place.SharedDirectory,
            ["appliedRows"] = agent.Place.AppliedRowsFile,
            ["log"] = layout.LogFile(name),
            ["plans"] = agent.Place.PlansDirectory,
            ["work"] = agent.Place.WorkDirectory,
            ["evidence"] = evidence,
            ["transcripts"] = agent.Transcripts == 0 ? null : layout.TranscriptsDirectory(name),
        };

        // The kind of agent is named where it is the rarer one, so the node of an agent whose work is folded is what it always was.
        if (record.Reads)
        {
            node["access"] = record.Access;
        }

        return node;
    }

    /// <summary>What a fold would write, merge, remove and leave out - or did - every path it weighed in exactly one list.</summary>
    /// <param name="plan">A fold with no refusal.</param>
    /// <param name="applied">Whether the fold was written, rather than only measured.</param>
    public static IEnumerable<string> FoldLines(FoldPlan plan, bool applied)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Handed.Count > 0)
        {
            var removed = plan.Handed.Deletions.ToHashSet(StringComparer.Ordinal);

            yield return $"{ReportText.Counted(plan.Handed.Count, "path")} declared settled by hand: the main tree's copy "
                + (applied ? "handed to the agent and recorded as shared:" : "to hand to the agent and record as shared:");

            foreach (var path in plan.Handed.Deletions.Concat(plan.Handed.Files).Order(StringComparer.Ordinal))
            {
                yield return removed.Contains(path) ? $"  {path}   (removed: the main tree holds no file there)" : $"  {path}";
            }

            yield return ReadAgain;
        }

        if (plan.Marked.Count > 0)
        {
            yield return $"{Names.All(plan.Marked)}: git was told not to look at {(plan.Marked.Count == 1 ? "it" : "them")} in the main tree, and the uncommitted change there, taken for a "
                + $"person's, {(applied ? "went" : "goes")} to the agent with it";
        }

        if (plan.Floored.Count > 0)
        {
            yield return $"{ReportText.Counted(plan.Floored.Count, "path")} changed in places no fold takes, by any spelling of them, left in the agent's worktree: {Names.All(plan.Floored)}";
        }

        if (plan.LeftOut.Count > 0)
        {
            // Never silent: a path left out without a word is how an agent's work goes missing while its fold succeeds.
            yield return $"{ReportText.Counted(plan.LeftOut.Count, "path")} declared settled by hand that a fold never reads or writes, left out and not handed - "
                + $"the agent's next fold meets {(plan.LeftOut.Count == 1 ? "it" : "them")} again:";

            foreach (var left in plan.LeftOut)
            {
                yield return $"  {left.Path}   ({left.Why})";
            }
        }

        if (plan.Seeded.Count > 0)
        {
            int Of(IReadOnlyList<string> list) => list.Count(plan.Seeded.Contains);

            // A fold that merges nothing says what it always said.
            var merged = plan.Merged.Count == 0 ? string.Empty : $", {Of([.. plan.Merged.Select(merge => merge.Path)])} merged";

            yield return $"{ReportText.Counted(plan.Seeded.Count, "path")} it shares with the main tree, handed to it or folded before: {Of(plan.Written)} its own, "
                + $"{Of(plan.Inherited)} inherited, {Of(plan.AlreadyIn)} already in the main tree, {Of(plan.Deleted)} deleted, "
                + $"{Of([.. plan.Handed.Deletions, .. plan.Handed.Files, .. plan.LeftOut.Select(left => left.Path)])} settled{merged}";
        }

        yield return $"{ReportText.Counted(plan.Inherited.Count, "inherited path")} left out; {ReportText.Counted(plan.Written.Count, "path")} are its own:";

        foreach (var path in plan.Written)
        {
            // Whether it was shared before, not whether the file is new: a file no agent was handed may be tracked all along.
            yield return plan.Seeded.Contains(path) ? $"  {path}" : $"  {path}   (not handed to it, nor folded before)";
        }

        if (plan.Merged.Count > 0)
        {
            // Never silent, and never taken for more than it is: git merged the text, and nobody has built it.
            yield return $"{ReportText.Counted(plan.Merged.Count, "path")} both trees changed, merged three-way, "
                + (applied ? "written into both trees and recorded as shared" : "to write into both trees and record as shared")
                + " - a clean textual merge proves nothing about the program, so build and test the tree before you commit it:";

            foreach (var line in MergedLines(plan.Merged))
            {
                yield return line;
            }
        }

        if (plan.Deleted.Count > 0)
        {
            yield return $"and {ReportText.Counted(plan.Deleted.Count, "path")} it deleted, removed from the main tree:";

            foreach (var path in plan.Deleted)
            {
                yield return $"  {path}";
            }
        }

        if (plan.AlreadyIn.Count > 0)
        {
            yield return $"and {ReportText.Counted(plan.AlreadyIn.Count, "path")} the main tree already holds as it does, with nothing to write:";

            foreach (var path in plan.AlreadyIn)
            {
                yield return $"  {path}";
            }
        }
    }

    /// <summary>
    /// Why a fold is refused, each path with its reason and what a three-way merge of it gives, the conflicts of each that
    /// conflicts, and how a path is let through: merged where its merge is clean, or reconciled by hand.
    /// </summary>
    /// <param name="plan">A fold with refusals.</param>
    /// <param name="merging">The command that names every path whose merge is clean and was not asked for, quoted; null where there is none.</param>
    public static IEnumerable<string> FoldRefusalLines(FoldPlan plan, string? merging)
    {
        ArgumentNullException.ThrowIfNull(plan);

        yield return $"{ReportText.Counted(plan.Refusals.Count, "problem")}, and nothing was written:";

        foreach (var refusal in plan.Refusals)
        {
            yield return $"  {refusal}";
        }

        foreach (var line in plan.Shown)
        {
            yield return line;
        }

        yield return "A path the main tree changed is usually two agents on one file: by an uncommitted edit while the other's fold is in the "
            + $"tree, by a commit once it was committed, and by both where a committed change was edited again. Where a three-way merge of the two is clean, {FoldAllowances.MergeOption} <path> writes it "
            + "into both trees: it is never taken unasked, and a clean textual merge proves nothing about the program. Where it conflicts, or "
            + "none is offered, merge this agent's change into the main tree by hand, then run again naming the path with --settled <path>, "
            + "which hands the agent the main tree's copy and records it as shared, so the rest can go in and its next fold starts from what "
            + "you reconciled. Neither is a --force: each names one path.";

        if (merging is not null)
        {
            yield return MergingLine(plan.Mergeable.Count, merging);
        }
    }

    /// <summary>
    /// Each merged path with what its merge brought, then what the agent's session must do about them: said under every
    /// list of merged paths, whichever command wrote them into the agent's worktree.
    /// </summary>
    /// <param name="merged">The merged paths, at least one.</param>
    internal static IEnumerable<string> MergedLines(IReadOnlyList<MergedPath> merged) => [.. merged.Select(merge => $"  {merge.Path}   {merge.Listed}"), ReadAgain];

    /// <summary>
    /// What the agent's session must do about paths a command wrote into its worktree from the main tree: said under every
    /// list of them - merged, or settled by hand and handed.
    /// </summary>
    private const string ReadAgain = "the agent's session must read these again before it writes them: a write made from what it held before would fold as its "
        + "change, over what the main tree brought";

    /// <summary>The last of a refusal's lines where paths merge clean that nobody named: the command that takes them, with every option given.</summary>
    /// <param name="count">How many paths merge clean and were not named.</param>
    /// <param name="merging">The command that names them, quoted.</param>
    internal static string MergingLine(int count, string merging) => $"to merge the {ReportText.Counted(count, "path")} that merge clean: {merging}";

    /// <summary>
    /// What a fold writes, removes and leaves out - or, where <paramref name="plan"/> is null, nothing of it - then the
    /// rows filed in <paramref name="rowsDirectory"/>: the one report of both, every command that folds an agent giving it.
    /// </summary>
    /// <param name="plan">The fold, with no refusal; null where nothing is folded.</param>
    /// <param name="rows">The rows applied, or planned.</param>
    /// <param name="rowsDirectory">Where the agent files its rows.</param>
    /// <param name="applied">Whether the fold was written, rather than only measured.</param>
    public static IEnumerable<string> FoldAndRowLines(FoldPlan? plan, AgentRowsPlan rows, string rowsDirectory, bool applied)
    {
        ArgumentNullException.ThrowIfNull(rows);

        return (plan is null ? [] : FoldLines(plan, applied)).Concat(RowReport(rows, rowsDirectory));
    }

    /// <summary>Why a fold is refused, and its rows' problems where they have any: the one report of a refused measure.</summary>
    /// <param name="plan">The fold measured.</param>
    /// <param name="rows">The rows planned.</param>
    /// <param name="rowsDirectory">Where the agent files its rows.</param>
    /// <param name="merging">The command that names every path whose merge is clean and was not asked for, quoted; null where there is none.</param>
    public static IEnumerable<string> RefusalLines(FoldPlan plan, AgentRowsPlan rows, string rowsDirectory, string? merging)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(rows);

        return (plan.Refusals.Count > 0 ? FoldRefusalLines(plan, merging) : FoldLines(plan, applied: false)).Concat(rows.Batch.Succeeded ? [] : RowReport(rows, rowsDirectory));
    }

    private static IEnumerable<string> RowReport(AgentRowsPlan rows, string rowsDirectory)
    {
        var batch = rows.Batch;

        if (batch.Rows.Count == 0 && batch.Problems.Count == 0 && batch.Failure is null && rows.Unchanged.Count == 0)
        {
            yield break;
        }

        yield return batch.Rows.Count > 0 && batch.Rows.All(row => rows.Issues.Contains(row.Id)) ? "the issues it filed, changed or closed:"
            : rows.Issues.Count > 0 ? $"rows filed in '{rowsDirectory}', and the issues it filed, changed or closed:"
            : $"rows filed in '{rowsDirectory}':";

        foreach (var line in RowLines(batch))
        {
            yield return line;
        }

        foreach (var id in rows.Unchanged)
        {
            yield return $"  {id}: applied by an earlier fold and not declared anew since, so the registries keep what they hold now";
        }

        // Said once, so the agent's own files do not raise the same cell again: the fold never writes them.
        if (batch.Rows.Any(row => row.Kept.Count > 0))
        {
            yield return "A cell kept is not written into the agent's own file. Before the agent changes that cell again it writes what the registries hold "
                + $"into '{Path.Combine(rowsDirectory, "<ID>", "<cell>" + AgentRows.CellExtension)}' - {Line("read-anchor", "<ID>")} prints the row - or its "
                + $"change, made from the earlier text, is two changes of one cell and is written only with {AnchorBatchRequest.AcceptOverOption}.";
        }
    }

    /// <summary>
    /// What applying an agent's rows does, or did: each row, and where it goes - each prose cell it changes said with what
    /// becomes of its stored text - each cell the registries took since the agent's earlier fold that is kept, each both
    /// changed with the three texts, and each cell that does not keep its stored text shown word by word, what it removes
    /// and what replaces it, with whether that was accepted. A row left untouched is said by the report of the agent's rows.
    /// </summary>
    /// <param name="batch">The rows applied, or planned.</param>
    public static IEnumerable<string> RowLines(AnchorBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        foreach (var row in batch.Rows.Where(row => row.Action != AnchorRowAction.Untouched))
        {
            yield return row.Action switch
            {
                AnchorRowAction.New => $"  {row.Id}: a new row, {row.Change!.StatusAfter}, in the {row.Change.To.Name} registry",
                AnchorRowAction.Changed => $"  {row.Id}: {Changed(row.Change!)}",
                _ when row.Kept.Count > 0 => $"  {row.Id}: the registries hold it as they took it since its earlier fold, and the agent changed none of what they changed: nothing to write",
                _ => $"  {row.Id}: already as it declares, with nothing to write",
            };

            foreach (var kept in row.Kept)
            {
                yield return AnchorCellNames.Text.Contains(kept.Cell, StringComparer.Ordinal)
                    ? $"    its {AnchorCellNames.HeadingOf(kept.Cell)} keeps what the registries took since its earlier fold, which the agent's file does not hold: "
                        + AnchorCellComparison.WordDiff(kept.Agent!, kept.Registries)
                    : kept.Agent is null
                        ? $"    its {AnchorCellNames.HeadingOf(kept.Cell)} keeps what the registries took since its earlier fold: '{kept.Registries}', where the agent's file declares none"
                        : $"    its {AnchorCellNames.HeadingOf(kept.Cell)} keeps what the registries took since its earlier fold: '{kept.Registries}', where the agent's file holds '{kept.Agent}'";
            }

            foreach (var over in row.Over)
            {
                var heading = AnchorCellNames.HeadingOf(over.Cell.Cell);
                var consent = over.Accepted
                    ? $"and the agent's is written over the registries', accepted with {AnchorBatchRequest.AcceptOverOption} {over.Cell}"
                    : $"and the agent's is written only with {AnchorBatchRequest.AcceptOverOption} {over.Cell}";

                // A cell weighed as both changed for the verdict it carries says so, since the agent, or the registries, may
                // not have changed it at all.
                var why = over.Verdict is { } split
                    ? $"carries the row's one verdict with its {AnchorCellNames.HeadingOf(AnchorCellMerge.OtherVerdictCell(over.Cell.Cell))}, and the registries "
                        + $"changed one of the two since its earlier fold and the agent the other, so that, taken one from each, the row would state two verdicts ({split}): it is weighed as both changed"
                    : "was changed by the registries and by the agent since its earlier fold";

                if (!over.Cell.IsProse)
                {
                    yield return $"    its {heading} {why} - then '{over.Earlier}', the registries '{over.Registries}', the agent '{over.Agent}' - {consent}";
                    continue;
                }

                yield return $"    its {heading} {why}, {consent}";
                yield return $"      the registries: {AnchorCellComparison.WordDiff(over.Earlier, over.Registries)}";
                yield return $"      the agent:      {AnchorCellComparison.WordDiff(over.Earlier, over.Agent)}";
                yield return $"      written over the registries': {AnchorCellComparison.WordDiff(over.Registries, over.Agent)}";
            }

            foreach (var lost in row.Lost)
            {
                yield return $"    its {lost.Cell.Cell} does not keep its stored text word for word, {(lost.Accepted ? "accepted" : "written only")} with "
                    + $"{AnchorBatchRequest.AcceptLostOption} {lost.Cell}: {lost.Diff}";
            }
        }

        foreach (var problem in batch.Problems)
        {
            yield return $"  refused: {problem}";
        }

        if (batch.Failure is { } failure)
        {
            yield return $"  {failure}";

            if (batch.Restored.Count > 0)
            {
                yield return $"  put back byte for byte: {string.Join(", ", batch.Restored)}";
            }

            if (batch.RestoreFailed.Count > 0)
            {
                yield return $"  NOT put back, and not as they were: {string.Join(", ", batch.RestoreFailed)}: read them before anything else";
            }

            if (batch.Restored.Count == 0 && batch.RestoreFailed.Count == 0)
            {
                yield return "  nothing was left written";
            }
        }
    }

    /// <summary>What is said of an orchestrator that does not exist, with how to make one.</summary>
    /// <param name="name">The orchestrator's name, as it was asked for.</param>
    internal static string NoOrchestrator(string name)
        => $"No orchestrator named '{name}'. Create it with {Line(OrchestratorService.CreateCommand, name, "--model", "<model>")}.";

    /// <summary>
    /// What is said of an orchestrator whose deletion has begun (<see cref="OrchestratorDeletion"/>): gone to every
    /// reader of its name, with the line that finishes a deletion that stopped part way.
    /// </summary>
    /// <param name="name">The orchestrator's name.</param>
    internal static string BeingDeleted(string name)
        => $"Orchestrator '{name}' is being deleted: its deletion began and removes its record, then the mark beside it ({OrchestratorLayout.DeletionMarkFileName}), last, so {Line(OrchestratorService.DeleteCommand, name)} run again finishes a deletion that stopped part way.";

    /// <summary>
    /// <see cref="BeingDeleted(string)"/>, for the orchestrator whose mark says it so (<see cref="OrchestrationStore.DeletionMark"/>):
    /// where the mark there does not read (<paramref name="unread"/>), its file and why are said with it, and that the
    /// deletion run again decides what of the evidence goes, as the mark cannot say what the deletion that began decided.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="unread">Why its mark does not read as one; null where it reads.</param>
    internal static string BeingDeleted(OrchestratorLayout orchestrator, string? unread)
        => unread is null
            ? BeingDeleted(orchestrator.Name)
            : $"Orchestrator '{orchestrator.Name}' is being deleted: the mark of its deletion begun, '{orchestrator.DeletionMarkFile}', is there and does not read: "
                + $"{ReportText.Sentence(unread)} It is taken as down, so {Line(OrchestratorService.DeleteCommand, orchestrator.Name)} run again finishes the deletion "
                + "once it passes every refusal a first deletion asks, the evidence going as that run's --delete-evidence decides.";

    /// <summary>
    /// What is said of an orchestrator whose record does not read as one, or could not be read at all, where the mark of a
    /// deletion begun is down beside it (<see cref="OrchestrationStore.ReadOrchestrator"/>): the record's own failure
    /// (<paramref name="cause"/>), the mark named - and why, where it does not read either - and that whether the run stands or
    /// is being deleted cannot be told until its record reads, so nothing reads or writes it as either; then the way on that
    /// is not refused in turn: the record mended (or, where it could not be read, this process let read it), so
    /// <c>delete-orchestrator</c> reads the run by its mark and finishes a deletion the mark began for it - or, where the
    /// folder holds nothing but the record and the mark, the record removed, so <c>delete-orchestrator</c> removes the folder
    /// a deletion left holding only the mark. Where this process could not read the mark at all, whether one is down cannot
    /// be told either: the way on that works there lets this process read the mark first, then the record's own. Never said
    /// as being deleted: the one wording of such a record, for every reader.
    /// </summary>
    /// <param name="orchestrator">The orchestrator.</param>
    /// <param name="cause">The record's own failure, as whole sentences.</param>
    /// <param name="asOne">Whether the record is there and does not read as one; false where it could not be read at all.</param>
    /// <param name="markUnread">Why the mark does not read as one; null where it reads, or could not be read at all.</param>
    /// <param name="markUnseen">Whether this process could not read the mark at all, so whether one is down cannot be told.</param>
    internal static string RecordUnreadBesideMark(OrchestratorLayout orchestrator, string cause, bool asOne, string? markUnread, bool markUnseen = false)
        => $"{ReportText.Sentence(cause)} "
            + (markUnseen
                ? $"Whether the mark of a deletion begun is down beside it, '{orchestrator.DeletionMarkFile}', cannot be told: this process could not read it."
                : $"The mark of a deletion begun is down beside it, '{orchestrator.DeletionMarkFile}'"
                    + (markUnread is { } mark ? $", and it does not read either: {ReportText.Sentence(mark)}" : "."))
            + $" Whether the run stands or is being deleted cannot be told until its {(markUnseen ? "mark and its record read" : "record reads")}, so nothing reads or writes it as either: "
            + (markUnseen ? "let this process read the mark, then " : string.Empty)
            + (asOne ? "mend the record so it reads" : "let this process read the record")
            + $", and {Line(OrchestratorService.DeleteCommand, orchestrator.Name)} reads the run by its mark and finishes a deletion the mark began for it; "
            + $"or, where its folder holds nothing but the record and the mark, remove the record, and {Line(OrchestratorService.DeleteCommand, orchestrator.Name)} "
            + "removes the folder a deletion left holding only the mark.";

    /// <summary>What is said of an orchestrator deleted since a command read it, where another was made by its name.</summary>
    /// <param name="name">The name both were made by.</param>
    internal static string AnotherMade(string name)
        => $"Orchestrator '{name}' was deleted since this command read it, and the one by its name now is another.";

    /// <summary>
    /// What is said where a new run - an orchestrator that must be new (<see cref="OrchestratorCreateRequest.MustBeNew"/>)
    /// - is asked by a name a run that stands holds: its record named, the way on with that one, and that nothing was
    /// changed. The one wording, for <c>run-orchestrator --run</c> and the use case alike, said by the one owner of a name
    /// taken (<see cref="OrchestrationStore.NameTaken"/>), which says one being deleted as being deleted.
    /// </summary>
    /// <param name="orchestrator">The run whose name is taken.</param>
    public static string RunExists(OrchestratorLayout orchestrator)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        return $"run '{orchestrator.Name}' exists - '{orchestrator.RecordFile}' is its record; --run names a new run, and "
            + $"resume-orchestrator {orchestrator.Name} goes on with that one. Nothing was changed.";
    }

    /// <summary>The delete-agent command line a message names for an agent, quoted.</summary>
    /// <param name="orchestrator">The agent's orchestrator.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="options">What to run it with.</param>
    internal static string DeleteAgentLine(string orchestrator, string agent, string options = "--apply")
        => Line(AgentService.DeleteCommand, orchestrator, agent, options);

    /// <summary>
    /// <paramref name="argument"/> as a command line takes it: in double quotes where it holds a space, so a path holding one
    /// is still one argument, and as it is otherwise.
    /// </summary>
    /// <param name="argument">One argument, as its command is to receive it.</param>
    internal static string Argument(string argument)
        => argument.Any(char.IsWhiteSpace) ? $"\"{argument}\"" : argument;

    /// <summary>The arguments that name each of <paramref name="paths"/> with <paramref name="option"/>, each path once, as a command line takes them.</summary>
    /// <param name="option">The option, given once for each path.</param>
    /// <param name="paths">The paths it was given.</param>
    internal static IEnumerable<string> PathArguments(string option, IEnumerable<string> paths)
        => paths.Distinct(StringComparer.Ordinal).SelectMany(path => new[] { option, Argument(path) });

    /// <summary>A command line a message names, quoted: the tool, the command, and its arguments as given.</summary>
    /// <param name="command">The command.</param>
    /// <param name="arguments">Its arguments, each already spelt as the line reads.</param>
    internal static string Line(string command, params string[] arguments)
        => $"'{string.Join(' ', [ToolPackage.Command, command, .. arguments.Where(argument => argument.Length > 0)])}'";

    /// <summary>
    /// The outcome of fold-agent, delete-agent, refresh-agent or rebase-agent as one JSON document, the whole of standard
    /// output: its facts serialised member by member - its code, its last line, its lines, with what the code cannot say:
    /// what is wanted of the caller, who holds what its --apply needs, each consent it lacks, why it is refused, what a
    /// fold wrote, and what the plan of a refresh or a move of an agent's base names.
    /// </summary>
    /// <param name="outcome">The outcome as the command answered it, which keeps everything but its document.</param>
    /// <param name="facts">What the answer knows beyond its lines: the document is this, serialised.</param>
    /// <returns>
    /// The same outcome, answering with the document and carrying the facts: its exit code, its cause, its lines and its
    /// failure line are unchanged.
    /// </returns>
    public static CommandOutcome Document(CommandOutcome outcome, AgentVerbFacts facts)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(facts);

        var holders = facts.Holders;

        // Null where nobody is named and not all was asked and told - heldUnread saying why where something could not be - and an
        // empty array only where all was, and nobody held. Who is named is named, whatever else could not be told.
        var heldNow = holders is null or { Holders.Count: 0, Whole: false } ? null : new JsonArray();

        foreach (var holder in heldNow is null ? [] : holders!.Holders)
        {
            // A copy kept in the worktree that a claim of its family's own names the holder of has no entry of the lock: its
            // process, its run and since when are what the claim records, and what only an entry says - the command, the
            // variant and where a leg stands - is null.
            var since = holder.Entry?.Holder.TakenUtc ?? holder.Claim?.TakenUtc;

            heldNow!.Add(new JsonObject
            {
                ["holds"] = holder.Copy ? "copy" : "tree",
                ["path"] = holder.Path,
                ["host"] = holder.Host,
                ["variant"] = holder.Entry?.Variant,
                ["processId"] = holder.Entry?.Holder.ProcessId ?? holder.Claim?.ProcessId,
                ["run"] = holder.Entry?.Holder.RunId ?? holder.Claim?.RunId,
                ["since"] = since is { } moment ? Moment(moment) : null,
                ["command"] = holder.Entry?.Holder.Command,
                ["standing"] = holder.Standing switch
                {
                    HolderStanding.NoSlot => "no-slot",
                    HolderStanding.Waiting => "waiting",
                    HolderStanding.HoldsSlot => "holds-slot",
                    HolderStanding.OnHost => "on-host",
                    null => null,
                    var unknown => throw new ArgumentOutOfRangeException(nameof(facts), unknown, "Not where a holder's leg can stand."),
                },
                ["ahead"] = holder.Ahead,
                ["said"] = holder.Said,
            });
        }

        var lines = new JsonArray();

        foreach (var line in facts.Lines)
        {
            lines.Add(line);
        }

        var document = AgentDocument(
            facts.ExitCode,
            facts.Summary,
            facts.Applied,
            facts.Standing,
            heldNow,
            holders is { Untold: { Count: > 0 } untold } ? ReportText.Apart(untold.Select(each => each.Said)) : null,
            lines,
            facts.Needs,
            facts.Refusals,
            facts.Folded,
            facts.Planned);

        return outcome with { Data = [document], Quiet = true, Facts = facts };
    }

    /// <summary>
    /// The document fold-agent, delete-agent, refresh-agent or rebase-agent answers with where it stops before it weighs
    /// anything - a --directory that does not exist, a repository not initialised, a usage error, an agent that is not
    /// there: the same document, empty - nothing applied, no request weighed, nobody asked who holds anything, no lines,
    /// nothing needed, no reason typed, nothing folded and no plan - with the code it exits with and the line it ends on.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary)
        => AgentDocument(exitCode, summary, applied: false, standing: null, heldNow: null, heldUnread: null, [], needs: [], refusals: [], folded: null, planned: null);

    /// <summary>The name a consent's kind has in the document.</summary>
    /// <param name="kind">The kind.</param>
    public static string Named(ConsentKind kind) => kind switch
    {
        ConsentKind.FoldNewRows => "fold-new-rows",
        ConsentKind.FoldLostRows => "fold-lost-rows",
        ConsentKind.FoldOverCells => "fold-over-cells",
        ConsentKind.FoldTwoChanges => "fold-two-changes",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a consent a request can lack."),
    };

    /// <summary>The name a refusal's kind has in the document.</summary>
    /// <param name="kind">The kind.</param>
    public static string Named(RefusalKind kind) => kind switch
    {
        RefusalKind.Conflict => "conflict",
        RefusalKind.Closure => "closure",
        RefusalKind.Other => "other",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a reason a request is refused for."),
    };

    /// <summary>The one document of the four verbs, member by member, as text.</summary>
    private static string AgentDocument(
        int exitCode,
        string summary,
        bool applied,
        RequestStanding? standing,
        JsonArray? heldNow,
        string? heldUnread,
        JsonArray lines,
        IReadOnlyList<ConsentKind> needs,
        IReadOnlyList<RefusalKind> refusals,
        AgentFolded? folded,
        AgentPlanned? planned)
        => new JsonObject
        {
            ["exitCode"] = exitCode,
            ["summary"] = summary,
            ["applied"] = applied,
            ["request"] = standing switch
            {
                RequestStanding.Sound => "sound",
                RequestStanding.NeedsConsent => "needs-consent",
                RequestStanding.Refused => "refused",
                _ => null,
            },
            ["heldNow"] = heldNow,
            ["heldUnread"] = heldUnread,
            ["lines"] = lines,
            ["needs"] = Texts(needs.Select(Named)),
            ["refusals"] = Texts(refusals.Select(Named)),
            ["folded"] = folded is null
                ? null
                : new JsonObject
                {
                    ["written"] = Texts(folded.Written),
                    ["deleted"] = Texts(folded.Deleted),
                    ["merged"] = Texts(folded.Merged),
                    ["armRegistry"] = folded.ArmRegistry,
                    ["handed"] = new JsonArray([.. folded.Handed.Select(handed => (JsonNode?)new JsonObject { ["path"] = handed.Path, ["digest"] = handed.Digest })]),
                    ["registries"] = Texts(folded.Registries),
                    ["rows"] = Texts(folded.Rows),
                    ["overCells"] = Texts(folded.OverCells),
                },
            ["planned"] = planned is null
                ? null
                : new JsonObject
                {
                    ["taken"] = Texts(planned.Taken),
                    ["kept"] = Texts(planned.Kept),
                    ["handed"] = Texts(planned.Handed),
                    ["merged"] = Texts(planned.Merged),
                    ["armRegistry"] = planned.ArmRegistry,
                    ["written"] = Texts(planned.Written),
                    ["deleted"] = Texts(planned.Deleted),
                    ["registries"] = Texts(planned.Registries),
                    ["rows"] = Texts(planned.Rows),
                    ["mergeable"] = Texts(planned.Mergeable),
                    ["conflicting"] = Texts(planned.Conflicting),
                    ["newRows"] = Texts(planned.NewRows),
                    ["lostCells"] = Texts(planned.LostCells),
                    ["overCells"] = Texts(planned.OverCells),
                },
        }.ToText(ReportJson.Options);

    /// <summary><paramref name="texts"/> as a document's array of strings, in order.</summary>
    private static JsonArray Texts(IEnumerable<string> texts) => new([.. texts.Select(text => (JsonNode?)text)]);

    /// <summary>An agent's base as reports name it, where none may be recorded.</summary>
    /// <param name="commit">The commit, or null where none is recorded.</param>
    internal static string Base(string? commit) => commit is null ? "unrecorded" : ReportText.Commit(commit);

    /// <summary>A moment as orchestration messages and listings spell one: UTC, to the second.</summary>
    /// <param name="moment">The moment.</param>
    internal static string Moment(DateTimeOffset moment) => moment.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Changed(AnchorChange change)
    {
        var fields = change.Fields.Count == 0 ? "its cells" : string.Join(", ", change.Fields.Select(Described));
        return change.Moved ? $"changes {fields}, and moves to the {change.To.Name} registry" : $"changes {fields}";
    }

    /// <summary>A changed cell, as a row's line names it: a prose cell with what becomes of its stored text.</summary>
    private static string Described(AnchorFieldChange field)
        => !AnchorCellNames.Text.Contains(field.Field, StringComparer.Ordinal)
            ? field.Field
            : AnchorCellComparison.Fate(field.Before, field.After) switch
            {
                AnchorCellFate.Respaced => $"{field.Field} (respaced)",
                AnchorCellFate.Kept => $"{field.Field} (its stored text kept whole)",
                AnchorCellFate.Filled => $"{field.Field} (filled)",
                AnchorCellFate.Lost => $"{field.Field} (its stored text not kept)",
                _ => field.Field,
            };

    private static string Session(string? session) => session is null ? string.Empty : $", session {session}";
}
