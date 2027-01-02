using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Space;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// One call of a fold family verb a step makes: the run, the agent it works on, the consents given by name, the paths a
/// refresh leaves out for their merge conflicts, whether it applies, what its apply is held to, and the entry of the run's
/// ledger of its folds it records its write in.
/// </summary>
/// <param name="Run">The step's run, with what the engine read where it started.</param>
/// <param name="Place">The run's place.</param>
/// <param name="Agent">The agent the step works on: its <c>of</c>'s, or its target among <c>others</c>.</param>
/// <param name="Closed">Whether the agent is closed already, its deletion begun: a deletion then folds nothing and takes no allowance.</param>
/// <param name="Grants">Each consent given by name, still naming what the dry run names.</param>
/// <param name="AlsoExcept">The paths a refresh leaves as the agent changed them, beside its <c>except</c>: those whose merges conflict.</param>
/// <param name="Apply">Whether it applies.</param>
/// <param name="Expected">What its dry run named, which a fold's apply and a deletion's are held to; null for a dry run, a refresh and a rebase.</param>
/// <param name="Intent">
/// The entry of the run's ledger of its folds an apply was intended under - one that writes the main tree, or that takes
/// a change of the agent's the main tree holds already - which the verb records its write in under its hold; null for a
/// dry run, a refresh, a rebase, and an apply that does neither.
/// </param>
public sealed record FoldCall(
    FlowStepRun Run,
    FlowRunPlace Place,
    string Agent,
    bool Closed,
    IReadOnlyList<FlowFoldGrant> Grants,
    IReadOnlyList<string> AlsoExcept,
    bool Apply,
    AgentPlanned? Expected = null,
    FoldIntent? Intent = null)
{
    /// <summary>What was told of the agent's own change before a refresh's apply, or a rebase's, takes it in; null for a dry run, a fold and a deletion.</summary>
    internal AgentOwnTold? Told { get; init; }

    /// <summary>The paths, rows or cells the consents of <paramref name="consent"/> were given for, each once, in the order given.</summary>
    /// <param name="consent">The consent, by the question kind it is asked as.</param>
    public IReadOnlyList<string> Granted(ConsentKind consent)
        => [.. Grants.Where(grant => grant.Kind == FlowQuestions.KindOf(consent)).SelectMany(grant => grant.Named).Distinct(StringComparer.Ordinal)];
}

/// <summary>
/// The paths a fold would write that a step's <c>within</c> leaves out: each path its plan writes or removes in the main
/// tree, those it would merge were it asked among them (<see cref="AgentPlanned.WouldWrite"/>), matched against the
/// entries <c>within</c> names, read from the main tree's root as a work item's owned paths are
/// (<see cref="GlobPattern.FromRoot"/>), whether an entry names a directory asked of the run's start tree
/// (<see cref="FlowRunPlace.Directories"/>) - never the registry files its rows change, nor a path handed to the agent.
/// </summary>
public static class FoldWithin
{
    /// <summary>
    /// The paths of <paramref name="paths"/> none of <paramref name="within"/> matches, one no pattern reads among them
    /// (<see cref="GlobPattern.Reads"/>), which no entry can vouch for, its cause said (<see cref="Said"/>); none where the
    /// step names no <c>within</c>.
    /// </summary>
    /// <param name="paths">The paths it would write.</param>
    /// <param name="within">The entries the step's <c>within</c> names, already checked; null where it names none.</param>
    /// <param name="startTree">
    /// The run's start tree, asked whether a path from the root names a directory where the question is what a fold may
    /// carry (<see cref="TreeDirectories.ForWriting"/>): an entry that is a path carries what is beneath it only where it
    /// does, as the plan's check read it.
    /// </param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static IReadOnlyList<string> Outside(IReadOnlyList<string> paths, IReadOnlyList<string>? within, TreeDirectories startTree, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(startTree);

        if (within is null)
        {
            return [];
        }

        var patterns = within.Select(startTree.ForWriting).ToList();

        return [.. paths.Where(path => !GlobPattern.Reads(path) || !patterns.Any(pattern => pattern.Matches(path, comparison)))];
    }

    /// <summary>
    /// Why each path of <paramref name="outside"/> no pattern reads is left out, its cause said
    /// (<see cref="GlobPattern.Cause"/>); then what the entries of <paramref name="within"/> say of how to write what they
    /// once meant, where a path of <paramref name="outside"/> - each one it leaves out (<see cref="Outside"/>) - lies where
    /// an entry would have reached before the reading from the root
    /// (<see cref="GlobPattern.WrittenFor(IEnumerable{ValueTuple{GlobPattern, string}}, IEnumerable{string}, StringComparison)"/>),
    /// each sentence once, and why the start tree could not be read where that made an entry name no directory; null where
    /// they say nothing.
    /// </summary>
    /// <param name="outside">The paths it leaves out.</param>
    /// <param name="within">The entries the step's <c>within</c> names; null where it names none.</param>
    /// <param name="startTree">The run's start tree, as <see cref="Outside"/> was asked.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string? Said(IReadOnlyList<string> outside, IReadOnlyList<string>? within, TreeDirectories startTree, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(outside);
        ArgumentNullException.ThrowIfNull(startTree);

        if (within is null)
        {
            return null;
        }

        IEnumerable<string?> said =
        [
            .. outside.Select(path => GlobPattern.Unread(path) is { } why ? $"'{path}' is no path a pattern reads ({GlobPattern.Cause(why)}), so no entry can take it in" : null),
            GlobPattern.WrittenFor(within.Select(entry => (startTree.ForWriting(entry), entry)), outside, comparison),
        ];

        return said.OfType<string>().ToList() is { Count: > 0 } sentences ? ReportText.Apart(sentences) : null;
    }
}

/// <summary>What a fold family step does with its dry run, as <see cref="FoldStandings.Read"/> reads it.</summary>
public enum FoldStanding
{
    /// <summary>The step ends with the dry run's own code: it could not be weighed, or a run holds what the apply takes, or only a copy.</summary>
    Ends,

    /// <summary>The step asks: the question its dry run names, or - refused for anything but conflicts - the coordinator fails it 13.</summary>
    Asks,

    /// <summary>The step applies, with exactly what the dry run named.</summary>
    Applies,
}

/// <summary>
/// How a fold family step reads its dry run - its standing, typed, never its exit code but where the request is sound and
/// the one rule of a dry run (<see cref="DryRuns.Answer"/>) says what stands in the apply's way: in order, a dry run that
/// could not be weighed ends the step with its code; a refused one asks, or fails 13; paths its <c>within</c> leaves out
/// ask; a consent it lacks asks; a sound one a run holds, or holds a copy of, ends with the code that one rule gives it -
/// 13 with the cause of a held lock where that run is the one thing in the way, which the retry table waits out, and, where
/// it holds only a copy a deletion removes, the code that deletion's removal ends it in (<see cref="AgentService.RemovalEnd"/>):
/// 21 for one that has written by then - and a sound one nothing stands in the way of applies.
/// </summary>
public static class FoldStandings
{
    /// <summary>What the step does with <paramref name="dry"/>.</summary>
    /// <param name="dry">The dry run's answer, its facts weighed.</param>
    /// <param name="outside">The paths it would write that the step's <c>within</c> leaves out.</param>
    public static FoldStanding Read(UseCaseResult<AgentVerbFacts> dry, IReadOnlyList<string> outside)
    {
        ArgumentNullException.ThrowIfNull(dry);
        ArgumentNullException.ThrowIfNull(outside);

        return dry.Facts?.Standing switch
        {
            null => FoldStanding.Ends,
            RequestStanding.Refused or RequestStanding.NeedsConsent => FoldStanding.Asks,
            _ when outside.Count > 0 => FoldStanding.Asks,
            _ when dry.Outcome.ExitCode != HarnessExit.Success => FoldStanding.Ends,
            _ => FoldStanding.Applies,
        };
    }
}

/// <summary>
/// A step of the fold family - <c>fold</c>, <c>delete-agent</c>, <c>refresh</c>, <c>rebase</c> - over its verb's typed
/// facts: the dry run made first and read by its standing (<see cref="FoldStandings"/>); a consent it lacks, paths its
/// <c>within</c> leaves out or conflicting merges alone asked as the question they name, with what the dry run showed kept
/// in the step's directory (<c>fold.json</c>); answered, the dry run made again, and the consent given by name only where
/// that names exactly what the question showed - a consent that no longer does is never passed; then the apply - a fold's
/// and a deletion's held to what the dry run named, and written ahead to the run's ledger of its folds, with what its agent
/// changed itself, and settled after; a refresh's and a rebase's held only to what they take in of the agent's own change,
/// which is told first and recorded as they begin to write (<see cref="ItemChanges"/>). An apply its trees moved under is
/// weighed again, pass after pass, until it applies or its trees come back to a state a pass weighed before
/// (<see cref="Fixpoint"/>): ten agents folding into one tree at once each go on until its own fold goes through, and a
/// fold whose trees go round - or stand still under a refusal - fails with what its apply said and how its trees came
/// round. What a fold settled in the main tree - and what a crash left settled by the next attempt - syncs the run's
/// graph's base by those paths; a refresh or a rebase that applied syncs its target's view; a deletion that applied drops
/// its agent's view, and one run again once its agent is deleted is done (<see cref="DoneAlreadyAsync"/>). It begins to
/// write as its verb is asked to apply (<see cref="IFlowStepTypeRunner.TellsItsWrite"/>): a git that did not answer before
/// runs the step again, which settles what this one intended.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, and keeps the step's.</param>
/// <param name="ledger">The run's ledger of its folds; null for a step that folds nothing into the main tree.</param>
/// <param name="graph">The engine's own syncs of the run's codebase graph.</param>
/// <param name="changes">Tells what the agent changed itself, before anything takes it.</param>
public abstract class FoldFamilyStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, FoldLedger? ledger, FlowGraphSyncs graph, ItemChanges changes) : IFlowStepTypeRunner
{
    /// <summary>Reads the run's agents.</summary>
    protected OrchestrationStore Store => store;

    /// <inheritdoc/>
    public abstract string Type { get; }

    /// <inheritdoc/>
    public bool TellsItsWrite => true;

    /// <summary>The verb's words for its keys' spelling, where one is wrong; null where the keys, with the consents given, spell a request.</summary>
    /// <param name="call">The call.</param>
    protected abstract string? ProblemOf(FoldCall call);

    /// <summary>Calls the verb, as <paramref name="call"/> says.</summary>
    /// <param name="call">The call.</param>
    /// <param name="cancellationToken">Cancels what has not begun writing.</param>
    protected abstract Task<UseCaseResult<AgentVerbFacts>> CallAsync(FoldCall call, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="call"/> folds into the main tree, through the run's ledger of its folds, and holds its paths
    /// to the step's <c>within</c>: where its step does, by the one rule (<see cref="WorkflowStepTypes.Folds"/>).
    /// </summary>
    /// <param name="call">The call.</param>
    protected virtual bool Folds(FoldCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return WorkflowStepTypes.Folds(call.Run.Step);
    }

    /// <summary>
    /// Whether a dry run refused for conflicting merges alone hands every other path first - a refresh's - and asks of those
    /// it left after; otherwise the refusal asks at once.
    /// </summary>
    protected virtual bool HandsAroundConflicts => false;

    /// <summary>
    /// Whether the step, read where it starts, weighs nothing at all - a refresh whose <c>paths</c> expression yielded none -
    /// and is done with no call made.
    /// </summary>
    /// <param name="run">The step's run.</param>
    protected virtual bool WeighsNothing(FlowStepRun run) => false;

    /// <summary>The step's output, from what its apply answered; null for a step that writes none.</summary>
    /// <param name="applied">The apply's facts.</param>
    /// <param name="lines">The lines a fold's own change added and took out; null where they could not be counted.</param>
    protected virtual JsonObject? OutputOf(AgentVerbFacts applied, FlowChangedLines? lines) => null;

    /// <summary>
    /// What an apply that answered <paramref name="applied"/> moves of the run's codebase graph beside what it folded into the
    /// main tree, which the ledger's paths sync: nothing, unless a step says otherwise.
    /// </summary>
    /// <param name="graph">The engine's own syncs of the graph.</param>
    /// <param name="call">The apply's call.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="applied">What the apply answered.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    protected virtual Task GraphAfterAsync(FlowGraphSyncs graph, FoldCall call, HarnessContext context, UseCaseResult<AgentVerbFacts> applied, CancellationToken cancellationToken)
        => Task.CompletedTask;

    /// <summary>
    /// The step's ending where what it does is done already, read before its dry run, once what a crash left is settled:
    /// nothing, unless a step says otherwise.
    /// </summary>
    /// <param name="graph">The engine's own syncs of the graph.</param>
    /// <param name="call">The step's call.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="agent">The record of the agent the step works on; null where it has none.</param>
    /// <param name="record">What the step's directory keeps of it.</param>
    /// <param name="cancellationToken">Stops a sync.</param>
    protected virtual Task<FlowStepResult?> DoneAlreadyAsync(FlowGraphSyncs graph, FoldCall call, HarnessContext context, AgentRecord? agent, FlowFoldRecord record, CancellationToken cancellationToken)
        => Task.FromResult<FlowStepResult?>(null);

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);

        if ((run.Target ?? run.WorksIn) is not { } agent)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' is a {Type} step, and the engine named no agent for it to work on");
        }

        if (WeighsNothing(run))
        {
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var directory = run.Target is { } target
            ? OrchestratorLayout.TargetDirectory(layout.InstanceDirectory(store.FileSystem, run.Instance, null), target)
            : layout.InstanceDirectory(store.FileSystem, run.Instance, run.WorksIn);
        var worksOn = store.ReadAgent(layout, agent);
        var record = store.ReadFoldRecord(directory) ?? new FlowFoldRecord(run.Instance, run.Attempt, agent, Type, [], []);
        var call = new FoldCall(run, place, agent, worksOn is { State: AgentStates.Closed }, [], [], Apply: false);
        var folds = Folds(call) && ledger is not null;

        if (WithinOf(call, folds) is { Problem: { } typo })
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, $"'{run.Spelling}' takes within: {typo}");
        }

        if (ledger is not null)
        {
            // A fold a crash left unsettled - the verb called, nothing recorded after its answer - is settled before this
            // attempt does anything: by what the fold recorded it left under its hold, where it did; as found, where it
            // never began to write; and from the tree, under the tree's lock, only where it died part way through its
            // write. A deletion whose crash came after its closing folds nothing now, and what its fold wrote is the
            // ledger's all the same - and the graph's base is synced by every path the ledger's folds changed that it has
            // not taken yet. A stop while it waits for the lock leaves the fold for the attempt after.
            _ = await ledger.SettleInterruptedAsync(layout, place.Repository, run.Instance, cancellationToken).ConfigureAwait(false);
            await graph.AfterFoldAsync(run, place, context, cancellationToken).ConfigureAwait(false);
        }

        if (await DoneAlreadyAsync(graph, call, context, worksOn, record, cancellationToken).ConfigureAwait(false) is { } done)
        {
            return done;
        }

        // The answer the question this step asked was given, where it came back with it: it stands where the answers stood
        // when it asked. A retry made a new attempt that carries none, and the question is gone either way.
        var asked = record.Asked;
        var answer = asked is not null && run.Answers.Count > asked.AnswerAt ? run.Answers[asked.AnswerAt] : null;
        var grants = record.Granted.ToList();
        record = record with { Attempt = run.Attempt, Agent = agent, Asked = null };

        // Each pass weighs the dry run again and applies; one its trees moved under is weighed again, until it applies or
        // its trees come back to what a pass weighed before - never at a count of passes.
        async Task<FixpointStep<FoldPass>> PassAsync(FoldPass before, CancellationToken token)
        {
            FixpointStep<FoldPass> Ended(FlowStepResult result) => new(before with { Ended = result }, Done: true);

            // A dry run that ends the step wrote nothing: it is run again where git did not answer it, unless a pass before asked
            // for an apply, whose refusal is no answer of how far it came.
            FlowStepResult Unapplied(CommandOutcome dryRun) => run.Write.Begun ? FlowStepResult.Failed(dryRun) : FlowStepRunners.Ended(dryRun);

            var bare = call with { Grants = [], AlsoExcept = [], Apply = false };

            if (ProblemOf(bare) is { } spelt)
            {
                return Ended(FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, $"'{run.Spelling}' takes {spelt}"));
            }

            // The dry run on the keys alone, which every consent is held to: what it names now is what the trees hold now.
            var first = await CallAsync(bare, token).ConfigureAwait(false);

            if (first.Facts?.Standing is null)
            {
                // Not weighed - nothing it named can be held to the question - so an answer that came back waits on, where
                // it stands, for the attempt that can weigh it.
                store.WriteFoldRecord(directory, record with { Asked = asked, Shown = ShownOf(first, []), Applied = null });
                return Ended(Unapplied(first.Outcome));
            }

            var firstOutside = OutsideOf(first.Facts, call, folds);

            if (asked is not null && answer is not null)
            {
                if (FlowQuestions.GivesConsent(asked.Kind, answer.Answer))
                {
                    grants.Add(new FlowFoldGrant(asked.Kind, asked.Named, answer.Question, answer.Answer));
                }

                answer = null;
            }

            // A consent is given by name only where the dry run names exactly what it was given for, the one just answered
            // among them: where it names anything else the trees moved since, the consent is never passed, and the
            // question is asked again with what the dry run names now.
            grants = [.. grants.Where(grant => Same(NamesFor(grant.Kind, first.Facts, firstOutside), grant.Named))];

            // A refresh refused for conflicting merges alone hands what does not conflict, and asks of the rest after.
            IReadOnlyList<string> leftConflicting = HandsAroundConflicts
                && first.Facts is { Standing: RequestStanding.Refused, Refusals: { Count: > 0 } refusals, Planned: { } firstPlan }
                && refusals.All(reason => reason == RefusalKind.Conflict)
                    ? firstPlan.Conflicting
                    : [];

            var given = call with { Grants = grants, AlsoExcept = leftConflicting };

            if (ProblemOf(given) is { } givenSpelt)
            {
                return Ended(FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, $"'{run.Spelling}' takes {givenSpelt}"));
            }

            var dry = grants.Count == 0 && leftConflicting.Count == 0 ? first : await CallAsync(given, token).ConfigureAwait(false);
            var outside = OutsideOf(dry.Facts, call, folds);

            if (grants.Any(grant => grant.Kind == FlowQuestions.FoldOutside && Same(outside, grant.Named)))
            {
                outside = [];
            }

            record = record with { Granted = grants, LeftConflicting = leftConflicting, Shown = ShownOf(dry, outside), Applied = null };

            switch (FoldStandings.Read(dry, outside))
            {
                case FoldStanding.Ends:
                    store.WriteFoldRecord(directory, record);
                    return Ended(Unapplied(dry.Outcome));

                case FoldStanding.Asks:
                {
                    var dryRun = FlowDryRun.Of(dry.Facts!, outside, agent, run.Target, deletes: Type == "delete-agent") with
                    {
                        OutsideSaid = FoldWithin.Said(outside, WithinOf(call, folds).Patterns, call.Place.Directories, platform.PathComparison),
                    };

                    if (FlowQuestions.FoldQuestionOf(dryRun) is { } question)
                    {
                        record = record with { Asked = new FlowFoldAsked(question.Kind, question.Named, run.Answers.Count) };
                    }

                    store.WriteFoldRecord(directory, record);
                    return Ended(FlowStepResult.Standing(dryRun));
                }
            }

            var expected = folds ? dry.Facts!.Planned : null;
            string? intent = null;

            // A fold that takes nothing changes no line.
            var lines = folds ? new FlowChangedLines(0, 0) : null;

            // What a fold takes of its agent's own change is told from its dry run and recorded with its intent - of one
            // that writes nothing too, for what the main tree holds already is shared from then on, and told from nothing
            // after. Told here, so no file is read and no graph linked under the main tree's lock: the apply is held to
            // the very sides it was told from.
            if (folds && expected is { } planned && (Writes(planned) || planned.Own is { Count: > 0 }))
            {
                var told = await changes.TellAsync(place, context, run.Instance, run.Items, agent, planned, token).ConfigureAwait(false);
                intent = await ledger!.IntendAsync(layout, place.Repository, run.Instance, run.Attempt, Type, agent, planned, told, run.Ids, token).ConfigureAwait(false);
                lines = told.Lines;
            }

            // What a refresh or a rebase takes in is told from what its dry run names too, and recorded by it, as it begins
            // to write: one that is refused takes nothing, so nothing of it is recorded.
            var moving = folds ? null : await changes.TakingInAsync(place, context, run.Instance, agent, dry.Facts?.Planned?.TakenIn ?? [], run.Items, token).ConfigureAwait(false);

            var applying = given with { Apply = true, Expected = expected, Intent = intent is null ? null : new FoldIntent(ledger!, layout, intent), Told = moving };
            UseCaseResult<AgentVerbFacts> applied;
            run.Write.Begins();

            try
            {
                applied = await CallAsync(applying, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested && intent is not null)
            {
                // A stop wrote nothing of the main tree: all an apply writes after its measure is written uncancelled, so
                // a stop that ends it came before its write - while it waited for the tree's lock, a side-task perhaps
                // writing what it plans - and its intent never began one. It is settled as it found each path, the tree
                // unread; where even that cannot be written, it stays for the next attempt to settle, and what goes on is
                // the stop.
                try
                {
                    _ = ledger!.Settle(layout, intent, HarnessExit.Incomplete);
                }
                catch (Exception)
                {
                    // Left intended: the next attempt settles it before it does anything.
                }

                throw;
            }
            catch when (intent is not null)
            {
                // Anything else may have come after its write - a deletion's transcripts, evidence or removal throwing
                // once it let the tree go: it is settled as a crash's is, by what the fold recorded it left under its hold,
                // the tree unread; as found where it never began to write; and from the tree, under the tree's lock, only
                // where its write threw and could not be recorded. Where that read fails as well, or a stop ends its wait
                // for the lock, the intent stays for the next attempt to settle, and what goes on is the apply's own
                // exception, which says what happened, never the read's.
                try
                {
                    _ = await ledger!.SettleInterruptedAsync(layout, place.Repository, run.Instance, token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Left intended: the next attempt settles it before it does anything.
                }

                throw;
            }

            // The step's record first: what the apply answered is kept whatever the ledger's settle meets after - an
            // intent it cannot settle stays for the next attempt to settle - and a stop while the graph is synced leaves
            // the apply recorded, and what the graph was not given stays owed in the ledger. The settle is by what the
            // fold recorded it left under its own hold of the tree, never by the tree now, which a side-task that waited
            // on that hold may have written since.
            record = record with { Applied = AppliedOf(applied, intent) with { Lines = lines } };
            store.WriteFoldRecord(directory, record);

            if (intent is not null)
            {
                _ = ledger!.Settle(layout, intent, applied.Outcome.ExitCode);
            }

            if (ledger is not null)
            {
                await graph.AfterFoldAsync(run, place, context, token).ConfigureAwait(false);
            }

            await GraphAfterAsync(graph, applying, context, applied, token).ConfigureAwait(false);

            if (applied.Outcome.Succeeded)
            {
                // A refresh that handed what did not conflict asks of what it left: a person reconciles each.
                return Ended(leftConflicting.Count > 0
                    ? FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], applied.Outcome.Message)
                    {
                        Conflicting = leftConflicting,
                        Lines = applied.Facts?.Lines ?? [],
                        Agent = agent,
                        Target = run.Target,
                    })
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: applied.Facts is { } facts ? MainTreeWriteLock.WaitedFor(facts.Waited, OutputOf(facts, record.Applied?.Lines)) : null));
            }

            // Refused under its hold for what it was not refused for a moment before - its trees moved between the two -
            // it is weighed again, the trees as this pass found them its state; what ends by itself - a run holding its trees,
            // another program its files - is waited out by the retry table.
            if (applied.Outcome.ExitCode == HarnessExit.Refused && !applied.Outcome.Cause.IsWaited())
            {
                return new FixpointStep<FoldPass>(new FoldPass(StateOf(dry, moving, applied), applied.Outcome, Ended: null), Done: false);
            }

            return Ended(FlowStepResult.Failed(applied.Outcome));
        }

        var passes = await Fixpoint.RunAsync(new FoldPass(State: string.Empty, Refused: null, Ended: null), PassAsync, pass => pass.State, cancellationToken).ConfigureAwait(false);

        if (passes.Done)
        {
            return passes.State.Ended!;
        }

        // The trees came back to a state a pass weighed before, or stood as the pass before found them: weighed again, the
        // apply would be refused the same, so it fails with what it said and how its trees came round.
        var refused = passes.State.Refused!;
        var said = refused.Message.TrimEnd();
        var round = passes.Cycled
            ? $"Weighed {ReportText.Times(passes.Steps)}, its trees came back to what an earlier pass weighed: weighed again, they would go round for ever."
            : $"Weighed {ReportText.Times(passes.Steps)}, its trees held what the pass before weighed: weighed again, the apply would be refused the same.";

        return FlowStepResult.Failed(refused with { Message = $"{said}{(said.EndsWith('.') ? string.Empty : ".")} {round}" });
    }

    /// <summary>
    /// One pass of an attempt as the passes are told apart: the state of its trees - what its dry run named, what its apply
    /// measured under its hold and how it was refused, as one digest - the refusal it ended on, and the step's ending
    /// where the pass ended it.
    /// </summary>
    /// <param name="State">The digest of the trees as the pass found them; empty before the first.</param>
    /// <param name="Refused">How the pass's apply was refused, where its trees moved under it.</param>
    /// <param name="Ended">The step's ending, where the pass ended it.</param>
    private sealed record FoldPass(string State, CommandOutcome? Refused, FlowStepResult? Ended);

    /// <summary>
    /// The state of the trees a pass found, as one digest: what its dry run named and stood, with both sides of everything
    /// it takes of what its agent changed, and what its apply measured under its hold and was refused for, by kind - each
    /// what the trees hold, and nothing a clock or a process puts in a line. Two passes of one digest found the trees
    /// alike, and a third would too.
    /// </summary>
    private static string StateOf(UseCaseResult<AgentVerbFacts> dry, AgentOwnTold? told, UseCaseResult<AgentVerbFacts> applied)
    {
        // No answer says the sides - the agent's paths' and its registries' - nor what is taken in, so they are added here,
        // each as its record says every member of it: an apply is refused where they moved alone.
        static JsonArray Own(UseCaseResult<AgentVerbFacts> weighed) =>
        [
            .. (weighed.Facts?.Planned?.Own ?? []).Select(path => (JsonNode?)path.ToString()),
            .. (weighed.Facts?.Planned?.OwnRegistries ?? []).Select(registry => (JsonNode?)registry.ToString()),
            .. (weighed.Facts?.Planned?.TakenIn ?? []).Select(path => (JsonNode?)path),
        ];

        var state = new JsonObject
        {
            ["dry"] = JsonDepth.ToNode(dry.Facts?.Planned, JsonStateFile.Options),
            ["dryOwn"] = Own(dry),
            ["dryTold"] = new JsonArray([.. (told?.Own ?? []).Select(path => (JsonNode?)path.ToString())]),
            ["dryStanding"] = dry.Facts?.Standing?.ToString(),
            ["applied"] = JsonDepth.ToNode(applied.Facts?.Planned, JsonStateFile.Options),
            ["appliedOwn"] = Own(applied),
            ["appliedStanding"] = applied.Facts?.Standing?.ToString(),
            ["refusals"] = new JsonArray([.. (applied.Facts?.Refusals ?? []).Select(reason => (JsonNode?)reason.ToString())]),
        };

        return FileContentHash.OfText(state.ToText());
    }

    /// <summary>Whether <paramref name="planned"/> writes anything into the main tree, or applies a row.</summary>
    private static bool Writes(AgentPlanned planned)
        => planned.Written.Count + planned.Deleted.Count + planned.Merged.Count + planned.Registries.Count + planned.Rows.Count > 0 || planned.ArmRegistry is not null;

    /// <summary>The patterns of the step's <c>within</c> where it folds - none where it does not, or names none - or why one is no pattern.</summary>
    private static (IReadOnlyList<string>? Patterns, string? Problem) WithinOf(FoldCall call, bool folds)
    {
        if (!folds || FlowStepKeys.NamesOf(call.Run.Step.Within, call.Run, "within") is not { } within)
        {
            return (null, null);
        }

        return within.Select(pattern => (pattern, GlobPattern.Problem(pattern))).FirstOrDefault(pair => pair.Item2 is not null) is { Item2: { } typo } wrong
            ? (null, $"the pattern '{wrong.pattern}' {typo}")
            : (within, null);
    }

    /// <summary>The paths a dry run would write that the step's <c>within</c> leaves out; none for a step that does not fold, and where nothing was planned.</summary>
    private IReadOnlyList<string> OutsideOf(AgentVerbFacts? facts, FoldCall call, bool folds)
        => facts?.Planned is { } planned
            ? FoldWithin.Outside(planned.WouldWrite, WithinOf(call, folds).Patterns, call.Place.Directories, platform.PathComparison)
            : [];

    /// <summary>What a question of <paramref name="kind"/> is about in a dry run: its paths outside <c>within</c>, or what its plan names for the consent.</summary>
    private static IReadOnlyList<string> NamesFor(string kind, AgentVerbFacts? facts, IReadOnlyList<string> outside)
        => kind == FlowQuestions.FoldOutside
            ? outside
            : Enum.GetValues<ConsentKind>().Where(consent => FlowQuestions.KindOf(consent) == kind).Select(consent => facts?.Planned?.Named(consent) ?? []).FirstOrDefault() ?? [];

    /// <summary>Whether two lists name the same things, as sets.</summary>
    private static bool Same(IReadOnlyList<string> one, IReadOnlyList<string> other)
        => one.Count > 0 && one.ToHashSet(StringComparer.Ordinal).SetEquals(other);

    /// <summary>What a dry run named and stood, as the step's record keeps it.</summary>
    private static FlowFoldShown ShownOf(UseCaseResult<AgentVerbFacts> dry, IReadOnlyList<string> outside)
        => new(
            dry.Outcome.ExitCode,
            dry.Outcome.Message,
            [.. (dry.Facts?.Needs ?? []).Select(need => need.ToString())],
            [.. (dry.Facts?.Refusals ?? []).Select(reason => reason.ToString())],
            outside,
            dry.Facts?.Standing?.ToString(),
            dry.Facts?.Planned);

    /// <summary>How an apply ended, as the step's record keeps it.</summary>
    private static FlowFoldApplied AppliedOf(UseCaseResult<AgentVerbFacts> applied, string? intent)
        => new(applied.Outcome.ExitCode, applied.Outcome.Message, applied.Facts?.Standing?.ToString(), applied.Facts?.Folded, applied.Facts?.Planned, intent, applied.Facts?.Waited ?? default);

    /// <summary>The allowances a fold or a deletion's fold is given: its <c>allow</c>, each list as written or read where it started, and each consent given by name.</summary>
    /// <param name="call">The call.</param>
    protected static FoldAllowances AllowancesOf(FoldCall call)
    {
        ArgumentNullException.ThrowIfNull(call);

        var allow = call.Run.Step.Allow;

        return new FoldAllowances
        {
            Settled = allow?.Settled ?? [],
            New = Union(FlowStepKeys.NamesOf(allow?.New, call.Run, "allow.new"), call.Granted(ConsentKind.FoldNewRows)),
            AcceptLost = Union(allow?.AcceptLost, call.Granted(ConsentKind.FoldLostRows)),
            Merge = Union(FlowStepKeys.NamesOf(allow?.Merge, call.Run, "allow.merge"), call.Granted(ConsentKind.FoldTwoChanges)),
            AcceptOver = Union(allow?.AcceptOver, call.Granted(ConsentKind.FoldOverCells)),
        };
    }

    /// <summary>
    /// The view of the agent whose worktree a refresh or a rebase wrote, synced where the apply wrote anything - it applied,
    /// or stopped part way; the main tree is only read by either, so the base does not move.
    /// </summary>
    /// <param name="graph">The engine's own syncs of the graph.</param>
    /// <param name="call">The apply's call.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="applied">What the apply answered.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    protected static Task Moved(FlowGraphSyncs graph, FoldCall call, HarnessContext context, UseCaseResult<AgentVerbFacts> applied, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(applied);

        return applied.Outcome.ExitCode is HarnessExit.Success or HarnessExit.Incomplete
            ? graph.AfterMoveAsync(call.Run, call.Place, context, call.Agent, cancellationToken)
            : Task.CompletedTask;
    }

    /// <summary><paramref name="first"/>'s names, then each of <paramref name="second"/>'s not among them.</summary>
    /// <param name="first">The names a key gives; null where it gives none.</param>
    /// <param name="second">The names given by consent.</param>
    protected static IReadOnlyList<string> Union(IReadOnlyList<string>? first, IReadOnlyList<string> second)
        => [.. (first ?? []).Concat(second).Distinct(StringComparer.Ordinal)];

    /// <summary>What a fold or a deletion's fold did, as the step's output: the paths written - those merged among them - removed, the registry files its rows changed, the rows it applied and the lines of its agent's own change.</summary>
    /// <param name="folded">What it did; null where it did nothing.</param>
    /// <param name="lines">The lines its agent's own change added and took out; null where they could not be counted.</param>
    protected static JsonObject FoldOutputOf(AgentFolded? folded, FlowChangedLines? lines)
        => new()
        {
            ["written"] = Texts([.. (folded?.Written ?? []).Concat(folded?.Merged ?? []).Concat(folded?.ArmRegistry is { } arms ? [arms] : []).Distinct(StringComparer.Ordinal)]),
            ["deleted"] = Texts(folded?.Deleted ?? []),
            ["registries"] = Texts(folded?.Registries ?? []),
            ["rows"] = Texts(folded?.Rows ?? []),
            ["lines"] = lines is null ? null : new JsonObject { ["added"] = lines.Added, ["removed"] = lines.Removed },
        };

    private static JsonArray Texts(IEnumerable<string> texts) => [.. texts.Select(text => (JsonNode?)text)];
}

/// <summary>
/// The <c>fold</c> step: <see cref="IAgentService.FoldAsync(FoldAgentRequest, CancellationToken)"/> held to its dry run,
/// through the run's ledger of its folds, its paths held to its <c>within</c>.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, and keeps the step's.</param>
/// <param name="agents">Folds the agent.</param>
/// <param name="ledger">The run's ledger of its folds.</param>
/// <param name="graph">The engine's own syncs of the run's codebase graph.</param>
/// <param name="changes">Tells what the agent changed itself, before anything takes it.</param>
public sealed class FoldStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IAgentService agents, FoldLedger ledger, FlowGraphSyncs graph, ItemChanges changes)
    : FoldFamilyStepRunner(contextLoader, platform, store, ledger, graph, changes)
{
    /// <inheritdoc/>
    public override string Type => "fold";

    /// <inheritdoc/>
    protected override string? ProblemOf(FoldCall call) => AllowancesOf(call).Problem(OptionSpelling.Key) is { } problem ? $"allow: {problem}" : null;

    /// <inheritdoc/>
    protected override Task<UseCaseResult<AgentVerbFacts>> CallAsync(FoldCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        return agents.FoldAsync(
            new FoldAgentRequest(call.Place.Repository, call.Place.Run, call.Agent, AllowancesOf(call), call.Apply) { Expected = call.Expected, Intent = call.Intent, ByRun = true },
            cancellationToken);
    }

    /// <inheritdoc/>
    protected override JsonObject? OutputOf(AgentVerbFacts applied, FlowChangedLines? lines) => FoldOutputOf(applied?.Folded, lines);
}

/// <summary>
/// The <c>delete-agent</c> step: <see cref="IAgentService.DeleteAsync(DeleteAgentRequest, CancellationToken)"/>, the fold
/// it makes held to its dry run through the run's ledger of its folds and to its <c>within</c> - or, discarding, or of an
/// agent whose deletion began, folding nothing and taking no allowance. Once the agent is deleted, the copy its red tests
/// were run again in goes as its worktree went (<see cref="RerunTree.TakeAwayAsync(OrchestratorLayout, HarnessContext, string?, CancellationToken)"/>): one that cannot is said, never a
/// deletion left unfinished, and the run's deletion takes it away.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, and keeps the step's.</param>
/// <param name="agents">Deletes the agent.</param>
/// <param name="ledger">The run's ledger of its folds.</param>
/// <param name="graph">The engine's own syncs of the run's codebase graph.</param>
/// <param name="changes">Tells what the agent changed itself, before anything takes it.</param>
/// <param name="rerun">Takes away the copy the agent's red tests were run again in.</param>
/// <param name="fileSystem">Reads what the builds in the agent's tree came to, for the run's end to say what its slices freed; <see langword="null"/> where that is not to be said.</param>
public sealed class DeleteAgentStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IAgentService agents, FoldLedger ledger, FlowGraphSyncs graph, ItemChanges changes, RerunTree rerun, IFileSystem? fileSystem = null)
    : FoldFamilyStepRunner(contextLoader, platform, store, ledger, graph, changes)
{
    /// <inheritdoc/>
    public override string Type => "delete-agent";

    /// <inheritdoc/>
    /// <remarks>An agent whose deletion already began has nothing more folded: the deletion goes on with the rest.</remarks>
    protected override bool Folds(FoldCall call) => base.Folds(call) && !call.Closed;

    /// <inheritdoc/>
    protected override string? ProblemOf(FoldCall call)
        => Folds(call) && AllowancesOf(call).Problem(OptionSpelling.Key) is { } problem ? $"allow: {problem}" : null;

    /// <inheritdoc/>
    protected override async Task<UseCaseResult<AgentVerbFacts>> CallAsync(FoldCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);

        var layout = new HarnessLayout(call.Place.Repository, call.Place.Repository);
        var run = OrchestratorLayout.Of(layout, call.Place.Run);
        var built = call.Apply && fileSystem is not null ? AgentsFreed.Built(fileSystem, Store, layout, run, call.Agent) : null;
        var deleted = await agents.DeleteAsync(
            new DeleteAgentRequest(call.Place.Repository, call.Place.Run, call.Agent, Folds(call) ? AllowancesOf(call) : new FoldAllowances(), call.Apply, Discards(call))
            {
                Expected = call.Expected,
                Intent = call.Intent,
                ByRun = true,
            },
            cancellationToken).ConfigureAwait(false);

        if (built is { } bytes && deleted.Outcome.Succeeded)
        {
            AgentsFreed.Keep(fileSystem!, run, call.Agent, bytes);
        }

        return deleted;
    }

    /// <inheritdoc/>
    protected override JsonObject? OutputOf(AgentVerbFacts applied, FlowChangedLines? lines) => FoldOutputOf(applied?.Folded, lines);

    /// <inheritdoc/>
    /// <remarks>
    /// A deletion leaves the agent no longer live, whatever it answered: the view of each such agent leaves the graph. One
    /// that deleted it takes away the copy its red tests were run again in.
    /// </remarks>
    protected override async Task GraphAfterAsync(FlowGraphSyncs graph, FoldCall call, HarnessContext context, UseCaseResult<AgentVerbFacts> applied, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(applied);

        await graph.AfterDeleteAsync(call.Run, call.Place, context, cancellationToken).ConfigureAwait(false);

        if (applied.Outcome.Succeeded)
        {
            _ = await rerun.TakeAwayAsync(OrchestratorLayout.Of(context.Layout, call.Place.Run), context, call.Agent, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// An agent its record says was deleted was deleted by this step's apply - its ending cut off before it was recorded,
    /// by a stop that drained the step, a time limit that made it a retried 21, or a crash - or by hand: the step is done,
    /// and its output what its directory kept of the apply, none where the apply's end was never recorded. Its view leaves
    /// the graph, where it had not, and the copy its red tests were run again in goes, where it had not.
    /// </remarks>
    protected override async Task<FlowStepResult?> DoneAlreadyAsync(FlowGraphSyncs graph, FoldCall call, HarnessContext context, AgentRecord? agent, FlowFoldRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(record);

        if (agent is not { State: AgentStates.Deleted })
        {
            return null;
        }

        await graph.AfterDeleteAsync(call.Run, call.Place, context, cancellationToken).ConfigureAwait(false);
        _ = await rerun.TakeAwayAsync(OrchestratorLayout.Of(context.Layout, call.Place.Run), context, call.Agent, cancellationToken).ConfigureAwait(false);
        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: record.Applied is { } applied ? MainTreeWriteLock.WaitedFor(applied.Waited, FoldOutputOf(applied.Folded, applied.Lines)) : null);
    }

    private static bool Discards(FoldCall call) => call.Run.Step.DiscardUncommitted is true;
}

/// <summary>
/// The <c>refresh</c> step: <see cref="IAgentService.RefreshAsync(RefreshAgentRequest, CancellationToken)"/> - of its
/// <c>of</c>, or of each target of its <c>others</c> in turn - handing what does not conflict where only conflicting
/// merges refuse it, and asking of those after.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, and keeps the step's.</param>
/// <param name="agents">Refreshes the agent.</param>
/// <param name="graph">The engine's own syncs of the run's codebase graph.</param>
/// <param name="changes">Tells what the agent changed itself, before anything takes it.</param>
public sealed class RefreshStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IAgentService agents, FlowGraphSyncs graph, ItemChanges changes)
    : FoldFamilyStepRunner(contextLoader, platform, store, ledger: null, graph, changes)
{
    /// <inheritdoc/>
    public override string Type => "refresh";

    /// <inheritdoc/>
    protected override Task GraphAfterAsync(FlowGraphSyncs graph, FoldCall call, HarnessContext context, UseCaseResult<AgentVerbFacts> applied, CancellationToken cancellationToken)
        => Moved(graph, call, context, applied, cancellationToken);

    /// <inheritdoc/>
    protected override bool HandsAroundConflicts => true;

    /// <inheritdoc/>
    protected override bool WeighsNothing(FlowStepRun run)
        => run?.Step.Paths?.Expression is not null && FlowStepKeys.NamesOf(run.Step.Paths, run, "paths") is { Count: 0 };

    /// <inheritdoc/>
    protected override string? ProblemOf(FoldCall call) => RequestOf(call).Problem(OptionSpelling.Key) is { } problem ? $"refresh: {problem}" : null;

    /// <inheritdoc/>
    protected override Task<UseCaseResult<AgentVerbFacts>> CallAsync(FoldCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        return agents.RefreshAsync(new RefreshAgentRequest(call.Place.Repository, call.Place.Run, call.Agent, RequestOf(call), call.Apply) { Told = call.Told }, cancellationToken);
    }

    /// <summary>
    /// The refresh the step's keys ask for, with each consent given by name and the paths left for their merge conflicts -
    /// left, never merged, whatever its merge names: a merge that conflicts is no merge to take.
    /// </summary>
    private static RefreshRequest RequestOf(FoldCall call)
    {
        var (step, run) = (call.Run.Step, call.Run);
        var left = call.AlsoExcept.ToHashSet(StringComparer.Ordinal);

        return new RefreshRequest
        {
            Paths = FlowStepKeys.NamesOf(step.Paths, run, "paths") ?? [],
            All = step.All is true,
            Except = Union(FlowStepKeys.NamesOf(step.Except, run, "except"), call.AlsoExcept),
            Stale = FlowStepKeys.NamesOf(step.Stale, run, "stale") ?? [],
            Merge = [.. Union(FlowStepKeys.NamesOf(step.Merge, run, "merge"), call.Granted(ConsentKind.FoldTwoChanges)).Where(path => !left.Contains(path))],
        };
    }
}

/// <summary>
/// The <c>rebase</c> step: <see cref="IAgentService.RebaseAsync(RebaseAgentRequest, CancellationToken)"/> - of its
/// <c>of</c>, or of each target of its <c>others</c> in turn - which moves the base whole or not at all.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the agent's record, and keeps the step's.</param>
/// <param name="agents">Moves the agent's base.</param>
/// <param name="graph">The engine's own syncs of the run's codebase graph.</param>
/// <param name="changes">Tells what the agent changed itself, before anything takes it.</param>
public sealed class RebaseStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IAgentService agents, FlowGraphSyncs graph, ItemChanges changes)
    : FoldFamilyStepRunner(contextLoader, platform, store, ledger: null, graph, changes)
{
    /// <inheritdoc/>
    public override string Type => "rebase";

    /// <inheritdoc/>
    protected override Task GraphAfterAsync(FlowGraphSyncs graph, FoldCall call, HarnessContext context, UseCaseResult<AgentVerbFacts> applied, CancellationToken cancellationToken)
        => Moved(graph, call, context, applied, cancellationToken);

    /// <inheritdoc/>
    protected override string? ProblemOf(FoldCall call) => RequestOf(call).Problem(OptionSpelling.Key) is { } problem ? $"a rebase: {problem}" : null;

    /// <inheritdoc/>
    protected override Task<UseCaseResult<AgentVerbFacts>> CallAsync(FoldCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        return agents.RebaseAsync(new RebaseAgentRequest(call.Place.Repository, call.Place.Run, call.Agent, RequestOf(call), call.Apply) { Told = call.Told }, cancellationToken);
    }

    /// <summary>The move the step's keys ask for, with each consent given by name.</summary>
    private static RebaseRequest RequestOf(FoldCall call)
        => new()
        {
            Merge = Union(FlowStepKeys.NamesOf(call.Run.Step.Merge, call.Run, "merge"), call.Granted(ConsentKind.FoldTwoChanges)),
            Settled = call.Run.Step.Settled,
        };
}
