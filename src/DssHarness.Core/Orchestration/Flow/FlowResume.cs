using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The state a killed or stopped run left, as a resume takes it up: the run's state whole, reconciled against
/// every step's own record - a step's own record is written first, so after a crash the two can differ by the step
/// whose record was written last, and the step's own is the truth - with the handoff of every stopped step read from
/// its own directory.
/// </summary>
/// <param name="File">The run's state, reconciled.</param>
/// <param name="Differing">Each instance whose own record the index did not agree with, in the index's order.</param>
/// <param name="Adopted">Each instance a step directory holds that the index did not name, in the order the run makes such instances (<see cref="FlowInstanceTree.PlaceOf"/>), each after the one it stands in where that one is adopted too.</param>
/// <param name="Handoffs">Each stopped step's handoff, by instance id, read from its own directory where it holds one.</param>
/// <param name="Questions">Every question the run raised and every answer it was given, the open ones among them, as the run's one file of them holds it.</param>
/// <param name="Issues">Every pre-existing issue the run listed, proven, as the run's own file of them holds it.</param>
/// <param name="Refused">Every answer handed over through the inbox that the run refused, as its file of questions holds them; null where none was.</param>
/// <param name="AffectedTests">Each key's test units the run kept, as its own record of them holds them; null where the state was read from no record.</param>
/// <param name="NextRound">Every issue the run owes its next round, as its own file of them holds it; none where the run's directory holds no file of them.</param>
/// <param name="AffectedBeganSchema1">Whether a release from 0.6.21 to 0.7.2 began the run, as its record of affected tests says (<see cref="FlowAffectedTestsFile.BeganSchema1"/>).</param>
/// <param name="AffectedUnknownsSaid">Every why the run's record of affected tests has said which tests an entry selects is not known (<see cref="FlowAffectedTestsFile.UnknownsSaid"/>); null where the state was read from no record.</param>
/// <param name="LastRecordAt">
/// When the session before last wrote a record - its last whole event's time, every state change writing one - the
/// time the run is taken to have stood still from: what was open then is closed there, and the time from there to the
/// resume is its pause. Null where the run's events hold none.
/// </param>
public sealed record FlowResumeState(
    FlowFile File,
    IReadOnlyList<string> Differing,
    IReadOnlyList<string> Adopted,
    IReadOnlyDictionary<string, string> Handoffs,
    IReadOnlyList<FlowQuestionEntry>? Questions = null,
    IReadOnlyList<PreExistingIssue>? Issues = null,
    IReadOnlyList<FlowRefusedAnswer>? Refused = null,
    IReadOnlyList<FlowAffectedTests>? AffectedTests = null,
    IReadOnlyList<FlowNextIssue>? NextRound = null,
    DateTimeOffset? LastRecordAt = null,
    bool AffectedBeganSchema1 = false,
    IReadOnlyList<string>? AffectedUnknownsSaid = null)
{
    /// <summary>
    /// What holds the run's steps as one, as its step log's lines come to it (<see cref="FlowWaitsStanding"/>, <see cref="FlowWaitEntry"/>):
    /// the word of each class, the hold, each queue's word, each tree's place, the quiet, and each step taken back.
    /// Each step of <see cref="File"/> says its own words - or, where the walk did not decide it, the queue it waits in, and the tree of
    /// its own it claims there (<see cref="FlowStepRecord.Queue"/>, <see cref="FlowStepRecord.OwnTree"/>) - and the engine that takes the run up splits each open wait by its turns and goes
    /// on from it, so its first write says only what differs. None for a state an earlier release wrote.
    /// </summary>
    internal FlowWaitsStanding Waits { get; init; } = FlowWaitsStanding.None;

    /// <summary>
    /// Each step's tellings by plan updates, by instance id, as its records keep them (<see cref="OrchestrationStore.ReadStepTold"/>):
    /// the lines of its log up to where its record names, or the tellings an earlier build kept inside the record, each a
    /// line added - read before anything is written, so the session's records go on appending where the log stands. A step
    /// told nothing is not among them.
    /// </summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<FlowStepToldLine>> Told { get; init; } = new Dictionary<string, IReadOnlyList<FlowStepToldLine>>(StringComparer.Ordinal);

    /// <summary>
    /// The run's events as the take-up read them through the store's door (<see cref="OrchestrationStore.ReadEvents"/>), each
    /// with what its reader set aside: handed on to the session's records, which open the log on this read
    /// (<see cref="FlowRunRecords"/>), so the session reads its events once. Null where no take-up read them - a state
    /// made otherwise - which the records read then themselves, as they say null: never an empty read standing for a log
    /// that holds events.
    /// </summary>
    internal (IReadOnlyList<FlowEvent> Events, string? Torn)? EventsRead { get; init; }

    /// <summary>
    /// The steps of <see cref="File"/> as the run's step log folds them once the resume's own write is taken
    /// (<see cref="OrchestrationStore.WriteFlowOver"/>): the one measure of the place each record took in the run's records
    /// (<see cref="RecordEntries{T}.PlaceOf"/>) - a place a step taken out left empty, one put again after every other - which
    /// the engine takes each step up by (<see cref="FlowWaitsStanding.TookBack"/>) as a reader of the log tells it. A state
    /// handed in whole, never written as a log, is placed as a log's first line would place it: in its order, from 0.
    /// </summary>
    internal RecordEntries<FlowStepRecord> Steps { get; init; } = RecordEntries<FlowStepRecord>.Over(File.Steps);
}

/// <summary>
/// Reads what a killed or stopped run left and hands it to a resume: the run's state whole checked against the
/// step records - the run's (<c>steps/*/step.json</c>) and each agent's (<c>agents/*/steps/*/step.json</c>) - taking
/// the step's own record wherever there is one and adopting what only a step's directory names, then writing the index
/// again in the order the run made its steps. A record that cannot be read, or that the run should hold and does not, is
/// refused, named: a resume is never built on a record guessed at, nor on an empty one put in a missing one's place.
/// </summary>
/// <param name="store">Reads the records, strictly.</param>
/// <param name="layout">The run's layout.</param>
/// <param name="fileSystem">Reads the step directories and writes the index again.</param>
public sealed class FlowResume(OrchestrationStore store, OrchestratorLayout layout, IFileSystem fileSystem)
{
    private readonly OrchestrationStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly OrchestratorLayout _layout = layout ?? throw new ArgumentNullException(nameof(layout));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    /// <summary>
    /// Refuses (13), with a pointer to a new run, a run whose definition the repository's entry no longer says: the run
    /// keeps the definition it began with, and every record it wrote was written under it. A definition is changed only
    /// by what it says, so what each says is compared (<see cref="Said"/>), both as this build reads them - the entry as
    /// the definition's check made it now, and the run's <c>definition.json</c> as this build reads a frozen one
    /// (<see cref="FrozenDefinition"/>) - and both written by this build's one serializer: never against the digest
    /// <c>flow.json</c> holds, the record of what the run began with, which the build that began it made of the same words
    /// written its own way. The one owner of the rule (<see cref="Changed"/>), asked before a session claims the run - so a
    /// session refused over it sweeps nothing - and by the take-up of the definition it reads once it holds the run.
    /// </summary>
    /// <param name="file">The run's state whole, which names the workflow it runs.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="frozen">The definition the run began with, as this build reads its <c>definition.json</c>.</param>
    /// <param name="entry">The repository's entry for the workflow, as the definition's check reads it now.</param>
    /// <exception cref="HarnessException">The two say different things (<see cref="HarnessExit.Refused"/>).</exception>
    public static void RefuseAChangedDefinition(FlowFile file, OrchestratorLayout layout, WorkflowDefinition frozen, WorkflowDefinition entry)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (Changed(file.Definition, layout, frozen, entry) is { } changed)
        {
            throw new HarnessException(HarnessExit.Refused, changed);
        }
    }

    /// <summary>
    /// The refusal of a run whose definition the repository's entry no longer says, in its one wording; null where the two
    /// say the same (<see cref="RefuseAChangedDefinition"/>).
    /// </summary>
    /// <param name="workflow">The workflow the run runs, as its records name it.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="frozen">The definition the run began with, as this build reads its <c>definition.json</c>.</param>
    /// <param name="entry">The repository's entry for the workflow, as the definition's check reads it now.</param>
    internal static string? Changed(string workflow, OrchestratorLayout layout, WorkflowDefinition frozen, WorkflowDefinition entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflow);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(frozen);
        ArgumentNullException.ThrowIfNull(entry);

        return string.Equals(Said(entry), Said(frozen), StringComparison.Ordinal)
            ? null
            : $"workflow '{workflow}', as the repository's config declares it now, has changed since run '{layout.Name}' began, and a run goes on only under the definition it began with; "
                + $"{FlowService.RunCommand} {workflow} starts a new run of it. Nothing of run '{layout.Name}' was changed.";
    }

    /// <summary>
    /// The digest of what <paramref name="definition"/> says, as this build writes it (<see cref="FlowRunContext.DigestOf(WorkflowDefinition)"/>),
    /// each use's fingerprint left out. The use it stands for is in the definition whole - the called workflow's steps,
    /// its inputs, params, outputs and recovery, the settings of its own it carries, its texts and the keys it declares
    /// that nothing applies - and is compared there, as every other step is: the one owner of whether what a used
    /// workflow brings the run changed. A local use's fingerprint is a digest the build that began the run made of the
    /// called file, which no frozen definition holds to make again; a remote one's commit is in its name.
    /// </summary>
    /// <param name="definition">The definition, as this build reads it.</param>
    internal static string Said(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        // Every step an entry of its own (FrozenSteps), so each use is met once, with no nesting recursed through however deep.
        var frozen = FrozenSteps.Of(definition);

        return FlowRunContext.DigestOf((frozen with { Steps = [.. frozen.Steps.Select(entry => entry with { Step = Compared(entry.Step) })] }).Whole());
    }

    /// <summary><paramref name="step"/>, on its own, as <see cref="Said"/> compares it: its use's fingerprint left out.</summary>
    private static WorkflowStep Compared(WorkflowStep step)
        => step.Use is { } use ? step with { Use = use with { Fingerprint = string.Empty } } : step;

    /// <summary>
    /// The state the run left, reconciled: every step's own record read beside the index and taken wherever there is
    /// one, what only a step's directory holds adopted at the end, the stopped steps' handoffs read from their own
    /// directories, and the index written again over what the reconciliation found.
    /// </summary>
    /// <param name="entry">The repository's entry for the workflow, as the caller's definition check reads it now; where what it says differs from what the run's frozen definition says, the resume is refused with a pointer to a new run (<see cref="RefuseAChangedDefinition"/>).</param>
    /// <param name="frozen">
    /// The run's frozen definition, as the resume read it once it claimed the run - its one read after the claim, refused in
    /// its one wording where the run holds none - never read here again.
    /// </param>
    /// <exception cref="HarnessException">
    /// The run holds no state, its questions, its issues or its affected tests; a record does not read; a record names a handoff its
    /// directory does not hold; a record is in a shape only a release older than 0.7.0 wrote
    /// (<see cref="FlowPlaced.RefuseWhatOnlyOlderReleasesWrote"/>);
    /// or the definition differs (<see cref="HarnessExit.Refused"/>); or the run's events could not be
    /// read (<see cref="OrchestrationStore.ReadEvents"/>, <see cref="HarnessExit.FileFailed"/>), nothing of the run written.
    /// </exception>
    public FlowResumeState Load(WorkflowDefinition entry, WorkflowDefinition frozen)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(frozen);

        // Each step's record as it is written, its own words alone - or the queue it waits in, and the tree of its own it
        // claims there - as its own file says them, and what the log says holds the steps as one beside them - classes, the
        // hold, queues, each tree's place, the quiet, take-backs (FlowWaitEntry) - which the engine takes up
        // (FlowWaitsStanding).
        var (read, waits, holds) = _store.ReadFlowAsWritten(_layout);
        var file = read
            ?? throw new HarnessException(HarnessExit.Refused, $"'{_layout.FlowFile}' is not there, so run '{_layout.Name}' holds no state to take up");

        RefuseAChangedDefinition(file, _layout, frozen, entry);
        var tree = FlowPlaced.Of(file, frozen, _layout).Tree;

        // The run's questions, its issues and its affected tests are made with it and never removed: one missing is
        // something that removed it, and an empty one in its place would leave a step waiting on a question nobody can
        // answer, or a gate running none of the tests the run's work affects.
        var questions = _store.ReadFlowQuestions(_layout)
            ?? throw Missing(_layout.QuestionsFile, "its questions and answers", "a step waiting on a question would wait for ever, and answer-orchestrator could not answer it");
        var issues = _store.ReadPreExistingIssues(_layout)
            ?? throw Missing(_layout.PreExistingIssuesFile, "its pre-existing issues", "the issues it listed would be lost from its report");

        // The next round's issues are read as none where the run's directory holds no file of them: a run an older
        // build began never had one, and an empty round in its place loses nothing it owed.
        var next = _store.ReadNextRound(_layout)?.Issues ?? [];

        var (records, misplaced) = StepRecords(tree);
        var steps = new List<FlowStepRecord>();
        var differing = new List<string>();
        var adopted = new List<string>();

        // The index's order is the order the run made its steps - each parent before its children - and it is kept.
        foreach (var step in file.Steps)
        {
            if (records.Remove(step.Instance, out var kept))
            {
                // The step's own record is written first, so it is the truth wherever there is one; where it says
                // anything the index does not - its state, its handoff, its handlers, its answers - the index was
                // behind it, and the instance is said. What a step not started waits on is the index's to say, and so is
                // each hold or let-go of its machine the log said alone since it last put the step, which rewrote no file
                // of the step's own: each one its own record does not hold yet is folded onto it (FlowStepHold.Onto).
                var own = FlowStepHold.Onto(WaitingAsTheIndexSays(step, kept), holds.GetValueOrDefault(step.Instance));

                if (!Same(step, own))
                {
                    differing.Add(step.Instance);
                }

                steps.Add(own);
            }
            else
            {
                steps.Add(step);
            }
        }

        // A step directory the index does not name: the crash's own, between a step's first write and the index's. Each
        // goes after every step the index named, in the order the run makes such instances - a step's visits, a loop's
        // iterations and a list's items by their number, never as their directories' names sort, which is no order of the
        // run's - and after the one it stands in where that one is adopted too, so the run's steps stand each parent before
        // its children, as the index keeps them: each read once, up to the first one placed, then placed down again. One the run
        // took back, and drew no step under its id again since, is no crash's: its directory holds what it was before that still.
        var unplaced = records.Where(pair => !waits.HasTakenBack(pair.Key, pair.Value.DrawnIn ?? 0)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var ids = FlowInstanceTree.Of(file with { Steps = [.. steps, .. unplaced.Values] });

        // A step's own record that names no step of the definition stands there, is refused naming its instance as a person
        // reads it: only the run's every record spells it, the index's and the directories' alike, so the refusal waits for
        // them all - still before anything is written.
        if (misplaced is { } first)
        {
            throw FlowStepRecord.Misplaced(FlowStepRecord.MisplacedIn(first.File, ids.Said(first.Instance), first.Why));
        }

        var asMade = unplaced.Keys
            .Select(instance => (Instance: instance, Place: ids.Reads(instance) ? ids.PlaceOf(instance) : (Number: 0, Mark: instance)))
            .OrderBy(found => found.Place.Number)
            .ThenBy(found => found.Place.Mark, StringComparer.Ordinal)
            .Select(found => found.Instance)
            .ToList();
        var up = new Stack<(string Instance, FlowStepRecord Own)>();

        foreach (var instance in asMade)
        {
            for (string? at = instance; at is not null && unplaced.Remove(at, out var own);)
            {
                up.Push((at, own));
                at = ids.Reads(at) ? ids.LinkOf(at).Parent : own.Parent;
            }

            while (up.TryPop(out var placed))
            {
                adopted.Add(placed.Instance);
                steps.Add(placed.Own);
            }
        }

        // A step's own record is written before the line that says the origins it is the first to name: where the session ended
        // between the two, the number its record names is said by no line, and nothing says any more what that value was read
        // of. It is said so, and the value told to no step (FlowOriginKind.Lost) - the number still none other's.
        var unsaid = FlowStepsLine.NamedIn(steps).Where(number => !file.Origins.ContainsKey(number)).Distinct().Select(FlowOriginKept.Lost).ToList();
        file = file with { Origins = file.Origins.Values.Concat(unsaid).ToDictionary(origin => origin.Number) };

        // What the session before left the state saying of its engine - a stop it ended with, the pause it was left under -
        // stands as written: the claim that began this session marked the run starting (FlowState.Starting), which no reader
        // takes any of it for this engine's, and this session's own first write says what its engine is doing.
        //
        // Every measure read is held by its entries (FlowStepMeasure.HeldByItsEntries): its totals and run time are its
        // attempts' exact sums from here on, whatever its record said - one an earlier release wrote summing dollars as
        // doubles among them - so a step that never changes again says the totals the run's spend is summed by.
        var reconciled = file with { Steps = [.. steps.Select(step => step.Measure is { } measure ? step with { Measure = measure.HeldByItsEntries() } : step)], Next = [] };

        // A question a step's own record holds is one the disk may hold nowhere (FlowStepRecord.Asking): one a running step's
        // attempt asked in the one write before it was on the disk, or one a step waits on - running or paused on it, or
        // ended with the question of its ending - whose writes all failed. Where the run's questions hold none of its id, it is
        // put among them - written once everything is read, below - so the step waits on it as the session that asked would
        // have left it, and its agent is never asked again; and no record of the state says it from here on.
        var asked = TakeUpTheAsking(questions, reconciled);
        questions = asked.Questions;
        reconciled = asked.Reconciled;
        RefuseAQuestionOfNoStep(questions, reconciled);

        // A record in a shape only a release older than 0.7.0 wrote - a triage that names no attempt of what reported its issue, a
        // group that ended and keeps no place of its ending, a visit of the recovery that keeps no thread, or no list of
        // what it sent the run back to once it ended done, a handler's visit that names no attempt of what raised it, or a
        // redirect owed that names no question beside the one its step asked for it, which every release from 0.7.0 on names
        // in the question's own write - is refused, still before anything is written, its own record read as the index's was
        // (FlowPlaced.Of), beside the run's questions as the take-up holds them: this build reads no such record by a path of
        // its own, and never guesses at what such a release left out.
        FlowPlaced.RefuseWhatOnlyOlderReleasesWrote(reconciled.Steps, tree, _layout.Name, file.Definition, ids.Said, reconciled.Redirects ?? [], questions.Questions, ids);

        if (FlowInputs.OnlyOlderReleasesWrote(frozen, file) is { } older)
        {
            throw FlowPlaced.OnlyOlder(_layout.Name, file.Definition, older);
        }

        var handoffs = HandoffsOf(reconciled);

        // Each step's tellings, read from its log by its record before anything is written: a log that does not hold what
        // its record names refuses the resume, naming it.
        var told = new Dictionary<string, IReadOnlyList<FlowStepToldLine>>(StringComparer.Ordinal);

        foreach (var step in reconciled.Steps.Where(step => step.ToldKept is not null || step.Told is { Count: > 0 }))
        {
            told[step.Instance] = _store.ReadStepTold(_layout, step, ids).Lines;
        }

        // Read by the steps as they now stand, before anything is written: an entry a release from 0.6.21 to 0.7.2 kept is
        // of the work item of the step that kept it, as the engine reads each step's item (FlowAffectedTestsFile.AsWritten).
        var affected = _store.ReadAffectedTests(_layout, FlowItems.Of(reconciled))
            ?? throw Missing(_layout.AffectedTestsFile, "its affected tests", "the tests its finished work affects would be lost from every step that reads run.affectedTests");

        // What a step's own record says it kept there that no write of the record held (FlowStepRecord.Keeping) is kept there
        // again, and what a skipped step's says it took out (FlowStepRecord.TookOut) taken out, before anything reads it: written below, and each of those steps' records then without it.
        var keepers = Work.Each(reconciled.Steps).Where(step => step.Keeping is not null).Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);
        (affected, reconciled, var keptAgain) = TakeUpTheKeeping(affected, reconciled);

        // Where the session before stood still: its events' last whole line, every state change writing one after the
        // records that tell of it - read through the store's door, the session's one read of them, handed on to its records
        // (EventsRead), before anything is written: none where the log is not there; one this process could not read fails
        // the resume (16) in the store's words.
        var eventsRead = _store.ReadEvents(_layout);
        var events = eventsRead.Events;

        // The questions a step's record held that the run's log of them did not, written first of all the resume writes: before
        // any write of a step's record, so no record is left without the question it held and the log without it too.
        if (asked.Put)
        {
            _store.WriteFlowQuestions(_layout, questions);
        }

        if (keptAgain)
        {
            _store.WriteAffectedTests(_layout, affected, ids);
        }

        // Only once that record holds it is it taken out of each step's: a process ended between the two finds it there
        // again, and what the record holds the later or the same.
        foreach (var keeper in reconciled.Steps.Where(step => keepers.Contains(step.Instance)))
        {
            _store.WriteStepRecord(Path.Combine(_layout.InstanceDirectory(_fileSystem, keeper.Instance, keeper.Agent), OrchestratorLayout.StepRecordFileName), keeper);
        }

        // An earlier build's tellings, kept inside a step's record, made the step's log whole once - here, at the resume's
        // turn, its own record written naming the log - so the index written next names it too, and no record any write of
        // this session makes holds neither form, whether or not the step is ever written again.
        reconciled = reconciled with { Steps = [.. reconciled.Steps.Select(step => step.ToldKept is null && told.TryGetValue(step.Instance, out var lines) && lines.Count > 0 ? ToldWhole(step, lines) : step)] };

        // Written in the run's own section over the state as it stands there, so a request another command closed or took
        // back since it was read above is kept (FlowState.Over); a state that no longer reads refuses the resume, as it does
        // above. A run an earlier release wrote last is turned here: its steps go to the log of them, and its state names it.
        var written = _store.WriteFlowOver(_layout, reconciled);

        return new FlowResumeState(written.File, differing, adopted, handoffs, questions.Questions, issues.Issues, questions.Refused, affected.Entries, next, events.Count > 0 ? events[^1].At : null, affected.BeganSchema1, affected.UnknownsSaid) { Waits = waits, EventsRead = eventsRead, Steps = written.Steps, Told = told };
    }


    /// <summary>
    /// The record of <paramref name="step"/>, which an earlier build kept its tellings in, once its log is made whole of
    /// <paramref name="lines"/> (<see cref="OrchestrationStore.MakeStepTold"/>): written in its own directory naming the log,
    /// and holding no telling of its own.
    /// </summary>
    private FlowStepRecord ToldWhole(FlowStepRecord step, IReadOnlyList<FlowStepToldLine> lines)
    {
        var directory = _layout.InstanceDirectory(_fileSystem, step.Instance, step.Agent);
        _fileSystem.CreateDirectory(directory);

        var whole = step with { Told = null, ToldKept = _store.MakeStepTold(directory, lines) };
        _store.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), whole);
        return whole;
    }

    /// <summary>
    /// Every step record the run's directories hold - the run's, then each agent's - by instance id, each with any handoff its
    /// record does not name yet taken back; and the first, in that order, that names no step of the run's definition where its
    /// instance stands (<see cref="FlowStepRecord.PlaceProblem"/>): its file, its instance's id and what is wrong, which the
    /// caller refuses once every record can spell that instance; null where none does.
    /// </summary>
    /// <param name="tree">The steps of the run's frozen definition, which each record is held to.</param>
    private (OrderedRecords Records, Misplacement? Misplaced) StepRecords(FlowScope.Tree tree)
    {
        var records = new OrderedRecords();
        Misplacement? misplaced = null;

        // A link among the run's agents hides the records of the steps behind it from the listing, which would take each up
        // again as never run: the resume is refused before anything of the run is read further or written.
        _layout.RefuseAnAgentLink(_fileSystem);

        foreach (var (agent, root) in _layout.StepRoots(_fileSystem))
        {
            var found = ReadStepsUnder(root, records, tree, agent);
            misplaced ??= found;
        }

        return (records, misplaced);
    }

    /// <summary>A step's own record that names no step of the run's definition where its instance stands: its file, the instance's id as the record names it, and what is wrong.</summary>
    /// <param name="File">The record's file.</param>
    /// <param name="Instance">The instance's id.</param>
    /// <param name="Why">What is wrong (<see cref="FlowStepRecord.PlaceProblem"/>).</param>
    private sealed record Misplacement(string File, string Instance, string Why);

    /// <summary>
    /// Reads each step directory under <paramref name="root"/>, in name order, by the instance its record names: whatever
    /// its directory is called - the name this build gives it, or the dotted one an earlier release did
    /// (<see cref="OrchestratorLayout.InstancePlace"/>) - the record holds the instance whole. Answers the first record read
    /// that names no step of the definition where its instance stands; null where none does.
    /// </summary>
    private Misplacement? ReadStepsUnder(string root, OrderedRecords records, FlowScope.Tree tree, string? agent)
    {
        Misplacement? misplaced = null;

        foreach (var directory in OrchestratorLayout.StepDirectoriesIn(_fileSystem, root))
        {
            var recordFile = Path.Combine(directory, OrchestratorLayout.StepRecordFileName);

            if (_fileSystem.KindOf(recordFile) != PathKind.File)
            {
                continue;
            }

            var record = _store.ReadStepRecord(recordFile)
                ?? throw new HarnessException(HarnessExit.Refused, $"'{recordFile}' is not there, so the step kept in '{directory}' of '{_layout.Name}' holds no record to read");

            if (misplaced is null && record.PlaceProblem(tree) is { } why)
            {
                misplaced = new Misplacement(recordFile, record.Instance, why);
            }

            records.Add(record.Instance, WithHandoffTakenBack(record, Path.Combine(directory, OrchestratorLayout.HandoffFileName)));
        }

        return misplaced;
    }

    /// <summary>
    /// A step's record with the handoff its directory holds taken back where the record does not name it yet: a handoff's
    /// file is written before the record that names it, so a crash between the two leaves the file beside a record still
    /// <c>Running</c>, <c>Stopped</c> or <c>Paused</c> - a step paused on a question holds one for the attempt its
    /// answer goes on with. Who wrote it is read from its first line, as the engine marks its own
    /// (<see cref="FlowHandoffRecord.EngineMark"/>).
    /// </summary>
    private FlowStepRecord WithHandoffTakenBack(FlowStepRecord record, string handoffFile)
    {
        if (record.Handoff is not null
            || record.State is not (nameof(FlowInstanceState.Running) or nameof(FlowInstanceState.Stopped) or nameof(FlowInstanceState.Paused))
            || _fileSystem.KindOf(handoffFile) != PathKind.File)
        {
            return record;
        }

        return record with { Handoff = FlowHandoffRecord.Of(_fileSystem.ReadAllText(handoffFile)) };
    }

    /// <summary>
    /// Whether a step whose record stands in <paramref name="state"/> is given back, at a resume, the handoff its record
    /// names: a stopped, cut-off or paused one, for the attempt that goes on with its work; a failed one, whose attempt
    /// ended before a launch took the handoff it was given, for the retry that may follow - asked of a person, answered or
    /// drawn in a later session - as its ending kept it for (<c>FlowCoordinator.End</c>); and one a stop left NotRun after
    /// an earlier attempt of it began, for the attempt it is drawn again as (<c>FlowInstance.TakeTheAttemptsOf</c>). A done
    /// or skipped step, and a NotRun one that never began, holds none: its ending let it go. The one rule of which records
    /// hand theirs on.
    /// </summary>
    /// <param name="state">The state the step's record names.</param>
    internal static bool GivesBackItsHandoff(string state)
        => state is nameof(FlowInstanceState.Stopped) or nameof(FlowInstanceState.Running) or nameof(FlowInstanceState.Paused) or nameof(FlowInstanceState.Failed) or nameof(FlowInstanceState.NotRun);

    /// <summary>
    /// Each stopped, cut-off, paused, failed or redrawn step's handoff, read from its own directory: every one whose record names one (<see cref="GivesBackItsHandoff"/>). A record
    /// that names a handoff its directory does not hold is refused, naming the file - the file is written before the
    /// record that names it, so something removed it, and the engine would otherwise write one of its own in the place
    /// of the agent's account.
    /// </summary>
    private Dictionary<string, string> HandoffsOf(FlowFile file)
    {
        var handoffs = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = FlowInstanceTree.Of(file);

        foreach (var step in file.Steps.Where(step => GivesBackItsHandoff(step.State) && step.Handoff is not null))
        {
            var handoffFile = _layout.InstanceHandoffFile(_fileSystem, step.Instance, step.Agent);

            if (_fileSystem.KindOf(handoffFile) != PathKind.File)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"step '{ids.Said(step.Instance)}' of run '{_layout.Name}' holds a handoff written by the {step.Handoff!.By}, and '{handoffFile}' is not there. "
                    + "Nothing was changed: a handoff is never written again in the place of one that was lost; put the file back to go on with the run, "
                    + $"or delete-orchestrator {_layout.Name} ends it.");
            }

            // The text as it was handed: the one line end the records write after it taken off, and nothing of its own.
            var written = _fileSystem.ReadAllText(handoffFile);
            handoffs[step.Instance] = written.EndsWith('\n') ? written[..^1] : written;
        }

        return handoffs;
    }

    /// <summary>
    /// Refuses, naming it, a question whose record says it was raised by a step the run's state holds none of - an id the
    /// engine never made, a step's spelling written in its id's place: the engine asks only of a step it made, whose record
    /// the run's state keeps from then on (one drawn again keeps its id), so such a record is not the run's, and taken up it
    /// would be raised of no step - an answer to it applied to nothing, and the run waiting on it for ever. The run's own
    /// question, which no step asked, names none (<see cref="FlowQuestions.RunsOwn"/>, as <see cref="FlowQuestion.FromEntry"/>
    /// reads it). One look at each question and each step.
    /// </summary>
    /// <param name="questions">The run's questions, as its file of them holds them.</param>
    /// <param name="reconciled">The run's state, every step's own record taken.</param>
    /// <exception cref="HarnessException">A question names no step of the run (<see cref="HarnessExit.Refused"/>), nothing written.</exception>
    private void RefuseAQuestionOfNoStep(FlowQuestionsFile questions, FlowFile reconciled)
    {
        var made = Work.Each(reconciled.Steps).Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);

        foreach (var question in Work.Each(questions.Questions))
        {
            if (question.RaisedBy?.Step is { } step && step != FlowQuestions.RunsOwn && !made.Contains(step))
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{_layout.QuestionsFile}' says question '{question.Id}' was raised by '{step}', which names no step of run '{_layout.Name}': the run's questions and its state do not agree, and a record is never guessed at; "
                    + $"nothing was changed, for a resume over it would apply its answer to no step and wait on it for ever. Put the file back as the run wrote it to go on with the run, or delete-orchestrator {_layout.Name} ends it.");
            }
        }
    }

    /// <summary>
    /// The run's questions with every question a step's own record holds as one the disk may hold nowhere (<see cref="FlowStepRecord.Asking"/>)
    /// that they hold none of its id put after the last, in the order raised, as the session that asked would have written it - one they hold
    /// already stands as they hold it, for it may have been answered or withdrawn since - and the run's state with no step
    /// saying one; and whether any was put, which the caller writes. One look at each question and each step, and those put
    /// ordered by their ids.
    /// </summary>
    /// <param name="questions">The run's questions, as its file of them holds them.</param>
    /// <param name="reconciled">The run's state, every step's own record taken.</param>
    internal static (FlowQuestionsFile Questions, FlowFile Reconciled, bool Put) TakeUpTheAsking(FlowQuestionsFile questions, FlowFile reconciled)
    {
        if (!Work.Each(reconciled.Steps).Any(step => step.Asking is not null))
        {
            return (questions, reconciled, false);
        }

        var held = Work.Each(questions.Questions).Select(question => question.Id).ToHashSet(StringComparer.Ordinal);
        var put = new List<FlowQuestionEntry>();
        var steps = new List<FlowStepRecord>(reconciled.Steps.Count);

        foreach (var step in Work.Each(reconciled.Steps))
        {
            if (step.Asking is { } asking && held.Add(asking.Id))
            {
                put.Add(asking);
            }

            steps.Add(step.Asking is null ? step : step with { Asking = null });
        }

        // In the order they were raised, which their ids say, never the order the run's steps stand in: the loop, the status
        // and every reader list the open questions so.
        put.Sort((one, other) => Nullable.Compare(FlowQuestionIds.PlaceOf(one.Id), FlowQuestionIds.PlaceOf(other.Id)));

        var written = put.Count == 0
            ? questions
            : questions with
            {
                UpdatedAt = put.Select(question => question.RaisedAt).Append(questions.UpdatedAt).Max(),
                Questions = [.. questions.Questions, .. put],
            };

        return (written, reconciled with { Steps = steps }, put.Count > 0);
    }

    /// <summary>
    /// The run's record of affected tests with what each step's own record says it kept there that no write of it held
    /// (<see cref="FlowStepRecord.Keeping"/>) kept there, by its key, and without each entry a skipped step's own record says
    /// it took out (<see cref="FlowStepRecord.TookOut"/>). Every entry is whole as it was kept - what its key held before
    /// joined in, each leg owed a choice marked so - so nothing is joined here, which would read a leg it holds as chosen anew
    /// and owe it nothing: of all that say anything of one key, what the run did last there, by its own order
    /// (<see cref="FlowAffectedTests.KeptIn"/>), is what stands, whole, or nothing where that was a taking out - the same
    /// however often it is taken up. And the run's state with no step saying one. One look at each step and each entry.
    /// </summary>
    /// <param name="affected">The run's record of affected tests, as it stands.</param>
    /// <param name="reconciled">The run's state, every step's own record taken.</param>
    /// <returns>The two, and whether the record says anything other than it did, which the caller writes.</returns>
    internal static (FlowAffectedTestsFile Affected, FlowFile Reconciled, bool Changed) TakeUpTheKeeping(FlowAffectedTestsFile affected, FlowFile reconciled)
    {
        var takenOut = new Dictionary<string, long>(StringComparer.Ordinal);
        var kept = new Dictionary<string, FlowAffectedTests>(StringComparer.Ordinal);
        var keys = new List<string>();

        foreach (var step in Work.Each(reconciled.Steps))
        {
            if (step.TookOut is var (key, at))
            {
                takenOut[key] = Math.Max(at, takenOut.GetValueOrDefault(key));
            }

            foreach (var entry in step.Keeping ?? [])
            {
                if (!kept.TryGetValue(entry.Key, out var other))
                {
                    keys.Add(entry.Key);
                }

                kept[entry.Key] = other?.KeptIn > entry.KeptIn ? other : entry;
            }
        }

        if (takenOut.Count == 0 && kept.Count == 0)
        {
            return (affected, reconciled, false);
        }

        var entries = new List<FlowAffectedTests>();
        var changed = false;

        foreach (var held in Work.Each(affected.Entries))
        {
            var stands = kept.Remove(held.Key, out var owed) && owed.KeptIn > held.KeptIn ? owed : held;

            if (Stands(stands))
            {
                entries.Add(stands);
            }

            changed |= !ReferenceEquals(stands, held) || !Stands(stands);
        }

        foreach (var key in keys)
        {
            if (kept.TryGetValue(key, out var owed) && Stands(owed))
            {
                entries.Add(owed);
                changed = true;
            }
        }

        var without = reconciled with { Steps = [.. reconciled.Steps.Select(step => step.Keeping is null ? step : step with { Keeping = null })] };

        return changed
            ? ((affected with { UpdatedAt = entries.Select(entry => entry.At).Append(affected.UpdatedAt).Max(), Entries = entries }).AsWritten(FlowItems.Of(reconciled)), without, true)
            : (affected, without, false);

        // Whether the entry was kept after every step that took its key's out.
        bool Stands(FlowAffectedTests entry) => entry.KeptIn > takenOut.GetValueOrDefault(entry.Key, -1);
    }

    /// <summary>
    /// What <paramref name="own"/>, a step's own record, says with what the step waits on as <paramref name="index"/>, the
    /// run's record of it, says it, where both say the same attempt of it not started: a step that waits is told by the run's
    /// records alone as its wait turns - a walk that parks it in a queue, or has it stand behind a claim, writes no file of the
    /// step's own - so its queue's number, the tree it claims there, its words and how long it waited are the index's, and its
    /// own file says what it waited on when something else of it last changed. The step's own record whole for every other.
    /// </summary>
    /// <param name="index">The run's record of the step.</param>
    /// <param name="own">The step's own record.</param>
    private static FlowStepRecord WaitingAsTheIndexSays(FlowStepRecord index, FlowStepRecord own)
        => !own.Group && own.State == nameof(FlowInstanceState.NotStarted) && own.State == index.State && own.Attempt == index.Attempt
            ? own with
            {
                WaitsOn = index.WaitsOn,
                Queue = index.Queue,
                OwnTree = index.OwnTree,
                Measure = index.Measure is { } waited ? (own.Measure ?? new FlowStepMeasure()).WaitedAs(waited) : own.Measure,
            }
            : own;

    /// <summary>Whether the index and the step's own record say the same thing of the instance, whole.</summary>
    private static bool Same(FlowStepRecord index, FlowStepRecord own)
        => string.Equals(JsonSerializer.Serialize(index, JsonStateFile.Options), JsonSerializer.Serialize(own, JsonStateFile.Options), StringComparison.Ordinal);

    /// <summary>The refusal of a record the run is made with that is not there.</summary>
    private HarnessException Missing(string path, string what, string consequence)
        => new(
            HarnessExit.Refused,
            $"'{path}' is not there, so run '{_layout.Name}' holds no record of {what}, which is made with the run and never removed; "
            + $"nothing was changed, for a resume over it would go on without it: {consequence}. Put the file back to go on with the run, or delete-orchestrator {_layout.Name} ends it.");

    /// <summary>
    /// Step records by instance id, kept in the order they were found: each added, taken out and walked in one counted step
    /// (<see cref="Work"/>), so a resume reads a run's records in work linear in them, however many it takes out of the
    /// order, and in whatever order.
    /// </summary>
    internal sealed class OrderedRecords : IEnumerable<KeyValuePair<string, FlowStepRecord>>
    {
        private readonly Dictionary<string, FlowStepRecord> _byId = new(StringComparer.Ordinal);
        private readonly List<string> _order = [];

        /// <summary>Keeps <paramref name="record"/> under <paramref name="instance"/>, after every one kept before it; one kept already under it is replaced where it stands.</summary>
        public void Add(string instance, FlowStepRecord record)
        {
            Work.Step();

            if (_byId.TryAdd(instance, record))
            {
                _order.Add(instance);
            }
            else
            {
                _byId[instance] = record;
            }
        }

        /// <summary>Takes the record kept under <paramref name="instance"/> out, where one is; false where none is.</summary>
        public bool Remove(string instance, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FlowStepRecord? record)
        {
            // Its place in the order is passed over as the records are walked, never searched for here: a removal is one step.
            Work.Step();

            if (_byId.Remove(instance, out record))
            {
                return true;
            }

            return false;
        }

        /// <summary>Every record still kept, in the order kept: one step for each place the order holds.</summary>
        public IEnumerator<KeyValuePair<string, FlowStepRecord>> GetEnumerator()
            => _order
                .Where(instance =>
                {
                    Work.Step();
                    return _byId.ContainsKey(instance);
                })
                .Distinct(StringComparer.Ordinal)
                .Select(instance => new KeyValuePair<string, FlowStepRecord>(instance, _byId[instance]))
                .GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>
/// The run's owner, claimed at the start of every session - a run, a resume and an answer alike, each inside the
/// repository's one section (<see cref="FlowSessions"/>) - and released wherever the session ends, however it ends:
/// a live owner refuses a session, for the engine that holds the run is recording what a pause left running; a dead one
/// is reclaimed and said, and what its steps started is ended at the resume before anything is continued. The one
/// owner of whether a run's engine is live: every command that asks - a session, a pause, a stop, an answer, the
/// deletion of a run - asks it here.
/// </summary>
/// <param name="store">Writes the record, strictly.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="clock">When the owner took the run.</param>
public sealed class FlowRunOwner(OrchestrationStore store, IProcessIdentity identity, TimeProvider? clock = null)
{
    private readonly ProcessOwner _owner = new(store ?? throw new ArgumentNullException(nameof(store)), identity ?? throw new ArgumentNullException(nameof(identity)), clock);

    private readonly OrchestrationStore _store = store;

    private readonly IProcessIdentity _identity = identity;

    /// <summary>
    /// The engine that holds the run, as a wait on it names it (<see cref="Waits.WhileHeldAsync"/>): its process, the stamp
    /// that tells it from a later one, and its name as a line says it; null where none is live (<see cref="Live"/>).
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    public WaitHolder? Holder(OrchestratorLayout layout)
        => Live(layout) is { } held ? new WaitHolder(held.ProcessId, held.Stamp, $"its engine, {Named(held)}") : null;

    /// <summary>
    /// This process's identity as a wait on the run's engine asks it (<see cref="Waits.WhileHeldAsync"/>): a holder lives
    /// while the run's recorded owner is still that process and live as this owner judges one (<see cref="Live"/>) - an
    /// engine of another machine among them, which no process here can tell ended - and every other question is this
    /// process's own.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    public IProcessIdentity Liveness(OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return new OwnerLiveness(this, layout, _identity);
    }

    /// <summary>
    /// The engine that holds the run, where one is live: on this machine while its process runs, and on another until
    /// somebody takes it over - nothing here can ask that machine. Null where none is recorded or the recorded one has
    /// gone.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    public RunOwner? Live(OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return _owner.Live(layout.OwnerFile, OrchestrationStore.OwnerKind);
    }

    /// <summary>
    /// <see cref="Live"/> as a command looks before it asks, answers or hands the engine anything: read once no other program
    /// holds the owner's file (<see cref="ProcessOwner.LiveToChange"/>), so a scanner at it that moment refuses no command.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    public RunOwner? LiveToChange(OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return _owner.LiveToChange(layout.OwnerFile, OrchestrationStore.OwnerKind);
    }

    /// <summary>
    /// Who a wait on the run's engine waits on at this look (<see cref="Waits.WhileHeldAsync"/>): what <paramref name="look"/>
    /// finds - the engine, or nobody - and, where a file it reads is held by another program and nothing else keeps it from
    /// telling (<see cref="FileHeld.Among"/>), that hold, which the wait says and looks past again at its own cadence. Anything
    /// else the look meets is raised as it came. The one owner of that, for every command that waits on a run's engine.
    /// </summary>
    /// <param name="look">The look: whether what is waited for came, and the engine where it did not.</param>
    public static WaitHolder? HolderOrHold(Func<WaitHolder?> look)
    {
        ArgumentNullException.ThrowIfNull(look);

        try
        {
            return look();
        }
        catch (HarnessException met) when (KnownCauses.Unplaced(met) && FileHeld.Among(met) is not null)
        {
            return WaitHolder.OfAFile(FileHeld.Among(met)!);
        }
    }

    /// <summary>Whether an engine holds the run, or that cannot be told: what a line that would offer the run's deletion asks first.</summary>
    /// <param name="layout">The run's layout.</param>
    public bool MayBeLive(OrchestratorLayout layout)
    {
        try
        {
            return Live(layout) is not null;
        }
        catch (Exception met) when (KnownCauses.Unplaced(met))
        {
            return true;
        }
    }

    /// <summary>
    /// A start's look at the owner of the run it is about to make, before anything of it is made: a live engine that still
    /// holds the name - its run's folder removed or emptied by hand while it works - refuses the start in the start's own
    /// words, saying which of the two stands, and an owner that does not read as every claim is refused
    /// (<see cref="ProcessOwner.Looked"/>), so nothing is made for the claim at its end to refuse, and nothing is taken back.
    /// </summary>
    /// <param name="layout">The run about to be made.</param>
    /// <param name="emptied">Whether the run's folder stands empty, as the start found it (<see cref="OrchestrationStore.LeftEmpty"/>); false where it is gone.</param>
    /// <exception cref="HarnessException">A live engine holds the name, or its owner does not read (<see cref="HarnessExit.Refused"/>).</exception>
    /// <exception cref="UntoldPathException">A place the walk to the owner could not see past, raised as it came.</exception>
    public void Unowned(OrchestratorLayout layout, bool emptied)
    {
        ArgumentNullException.ThrowIfNull(layout);

        _ = _owner.Looked(
            layout.OwnerFile,
            OrchestrationStore.OwnerKind,
            Claimed(layout),
            held => $"run '{layout.Name}' is still owned by a live engine ({held}), though its folder {(emptied ? "stands empty" : "is gone")}; wait for that engine to end, or name another run with --run. Nothing was changed. No run was started.");
    }

    /// <summary>Whether the engine <paramref name="held"/> names still holds the run.</summary>
    /// <param name="held">The owner recorded.</param>
    public bool Stands(RunOwner held) => _owner.Stands(held);

    /// <summary>Whether this process is the run's recorded owner: a claim of its own, never another session's.</summary>
    /// <param name="layout">The run's layout.</param>
    public bool Holds(OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return _owner.Holds(layout.OwnerFile, OrchestrationStore.OwnerKind);
    }

    /// <summary>Whether the engine <paramref name="held"/> names runs on this machine.</summary>
    /// <param name="held">The owner recorded.</param>
    public bool IsHere(RunOwner held) => _owner.IsHere(held);

    /// <summary>The engine <paramref name="held"/> names, as a line names it: its process, and that it runs on another machine where it does - never that machine's name.</summary>
    /// <param name="held">The owner recorded.</param>
    public string Named(RunOwner held) => _owner.Named(held);

    /// <summary>A process's liveness as the run's owner is judged, for a wait on the run's engine: see <see cref="Liveness"/>.</summary>
    /// <param name="owner">The run's owner.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="identity">This process.</param>
    private sealed class OwnerLiveness(FlowRunOwner owner, OrchestratorLayout layout, IProcessIdentity identity) : IProcessIdentity
    {
        public int CurrentId => identity.CurrentId;

        public string CurrentMachine => identity.CurrentMachine;

        public string CurrentSystem => identity.CurrentSystem;

        public string? Current => identity.Current;

        public bool IsAlive(int processId, string? stamp)
        {
            try
            {
                return owner.Live(layout) is { } held && held.ProcessId == processId && string.Equals(held.Stamp, stamp, StringComparison.Ordinal);
            }
            catch (HarnessException met) when (KnownCauses.Unplaced(met) && FileHeld.Among(met) is not null)
            {
                // Read live by the look just made, and held by another program since: nothing says it ended, and the next look
                // reads it again, or says the hold (HolderOrHold).
                return true;
            }
        }

        public string? StampOf(int processId) => identity.StampOf(processId);

        public bool IsSame(int processId, string stamp) => identity.IsSame(processId, stamp);
    }

    /// <summary>
    /// Claims the run for this process: refused (13) where a live owner holds it - an engine that paused its run and
    /// is still recording the machine steps the pause left running is a live owner like any other - and a dead one is
    /// reclaimed and said. Called inside the repository's one section, so two sessions can never both claim one run.
    /// Once the owner is found gone, or none is recorded, the run's own section is entered, where every request of its engine
    /// is written and taken (<see cref="IFlowRecords.Hand"/>), and what <c>stop.json</c> asks and the run's state are read -
    /// either refusing the claim, as below - and only then, before this process takes the run, <paramref name="taking"/>
    /// decides what the claim still waits on - a refusal it throws leaves the owner file, the state and <c>stop.json</c> as
    /// they were. Then, before the owner is written, the run's state is marked as this engine's start (<see cref="FlowState.Starting"/>) - the
    /// one owner of when what the session before left the state saying of its engine - a stop it ended with, the pause it was
    /// left under - stops being read as the live owner's, so a reader that finds the owner live - and reads the state after
    /// it, as every reader does (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>) -
    /// reads the engine as starting until the start's own writes say otherwise, or a stop or a pause asked of the start
    /// writes over the mark at once what the start stands on then (<see cref="IFlowRecords.Stand"/>) - and, in the same write,
    /// what <c>stop.json</c> holds is weighed against the state by identity (<see cref="FlowRequestsHeld"/>), to one of three
    /// ends: a pause or a stop an engine that ended left asked there is handed on to this session in the state
    /// (<see cref="FlowState.Handed"/>), joined with one a session before was handed and left (<see cref="FlowStopFile.With"/>),
    /// which is taken up and said (<see cref="FlowStopAsked.TakenUp"/>); over a run that ended done, whose state hands nothing
    /// on, it is closed - written into <see cref="FlowState.Closed"/>, nothing handed to the session - and said closed
    /// (<see cref="FlowStopAsked.Over"/>); and the copy of one that asks nothing - closed, taken back by
    /// <c>stop-orchestrator --now</c> or acted on (<see cref="FlowRequestsHeld.AsksNothing"/>) - is removed and said so
    /// (<see cref="FlowStopAsked.Over"/>), never handed on a second time. Only then is <c>stop.json</c> removed, so a request
    /// is never held by this process alone, and a claim that ends between the two leaves it in both, its copy named by the
    /// state, which the next claim removes as the same request. A run whose state is not there yet -
    /// one no session has written - is left so, a request in <c>stop.json</c> left for its engine's first poll. Everything
    /// else the state says stands as written; a state that does not read refuses the claim, the owner file left as it was;
    /// and a request that cannot be taken - it does not read, or it reads and cannot be removed - refuses it
    /// (<see cref="HarnessExit.Refused"/>) in words that say what holds and what lets the run be claimed again
    /// (<see cref="FlowStopAsked.NotTaken"/>), the owner never written: no session begins over a request it could not take.
    /// One refused at the removal takes back, in the same section, the mark and the hand-on it wrote, so the next claim reads
    /// the state as the session before left it, never a half-claim - and where the state cannot be given back, the refusal
    /// says what it holds beside its own words (<see cref="FlowStopAsked.NotGivenBack"/>). A claim whose own write fails - the
    /// state's as it is marked, or the owner's after it - is refused in the one wording of it
    /// (<see cref="ProcessOwner.NotWritten"/>), by the failure's code; where the owner's is the one that failed, what the claim
    /// had made of a request by then - in the state, handed on, which the next claim takes up (<see cref="FlowStopAsked.LeftByTheClaim"/>),
    /// or closed or removed, which no later claim says again - is said beside the refusal, a place's among them.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="taking">What is decided at the claim itself, once no live owner holds the run; null where nothing is.</param>
    /// <param name="unwritten">
    /// What a start says of its own run's owner that cannot be written (<see cref="FlowSessions.CreateAsync"/>), which is no
    /// claim refused of a run that stands; null where the run stands, for the claim's own words (<see cref="ProcessOwner.NotWritten"/>).
    /// </param>
    /// <returns>
    /// What is said of a dead owner's record reclaimed; what the run's state holds of the requests asked of its engine as the
    /// claim left it, for the session's records to carry (<see cref="FlowRunClaimed.Held"/>); and what is said of what the
    /// claim made of a request - one of three: a request a session before left handed on, taken up; what a done run's claim
    /// closed; or the copy of one that asks nothing - closed, taken back by <c>--now</c> or acted on - removed; null where it
    /// made none.
    /// </returns>
    /// <exception cref="HarnessException">
    /// A live owner holds the run, <paramref name="taking"/> refuses it (<see cref="HarnessExit.Refused"/>), its owner does
    /// not read - refused while it stays so, in words that say what lets the run be claimed again
    /// (<see cref="ProcessOwner.NotClaimed"/>) - the run's state does not read, in its failure's code and words, the failure
    /// kept as <see cref="FlowStateFailedException"/> so the answer says it once, a request left for an engine that ended
    /// cannot be taken (<see cref="FlowStopAsked.NotTaken"/>), or the state or the owner could not be written
    /// (<see cref="ProcessOwner.NotWritten"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk could not see past that the claim met before it made anything of a request, raised as it came.</exception>
    public FlowRunClaimed Claim(OrchestratorLayout layout, Action? taking = null, Func<Exception, HarnessException>? unwritten = null)
    {
        ArgumentNullException.ThrowIfNull(layout);

        FlowRequestsHeld? held = null;
        string? takenUp = null;
        RunOwner? owner = null;
        string? reclaimed;

        try
        {
            reclaimed = _owner.Claim(
                layout.OwnerFile,
                OrchestrationStore.OwnerKind,
                Claimed(layout),
                held => $"run '{layout.Name}' is owned by a live engine ({held}); stop-orchestrator {layout.Name} ends it, or wait for the engine to leave it. Nothing was changed.",
                mine =>
                {
                    (held, takenUp) = _store.Exclusively(layout, () => Marked(layout, mine, taking));
                    owner = mine;
                },
                unwritten);
        }
        catch (Exception unowned) when (owner is not null && KnownCauses.UnplacedOrPlace(unowned))
        {
            // Only the owner's own write is left once the claim marked the state: what that mark made of a request is written
            // by now, so the refusal says it beside its own words - the request the next claim takes up, or one closed or
            // removed, which is in no file any later claim reads.
            if ((held?.Handed is { } handed ? FlowStopAsked.LeftByTheClaim(handed.Asked.What, layout.FlowFile) : takenUp) is not { } made)
            {
                throw;
            }

            throw KnownCauses.BesideFailure(unowned, new HarnessException(HarnessExit.Refused, made));
        }

        // The owner the claim wrote is the one it was handed as it took the run: every claim that returns took it.
        return new FlowRunClaimed(owner ?? throw new InvalidOperationException($"The claim of run '{layout.Name}' returned without the owner it wrote."), reclaimed, held, takenUp);
    }

    /// <summary>
    /// The claim's mark and hand-on, inside the run's own section (<see cref="Claim"/>): the state marked and handed what is
    /// asked of the run - or, over a run that ended done, what is asked anew closed, nothing handed on, as the one owner of the
    /// rule decides it (<see cref="FlowRequestsHeld.Claimed"/>); the copy of one that asks nothing - closed, taken back by
    /// <c>stop-orchestrator --now</c> or acted on (<see cref="FlowRequestsHeld.AsksNothing"/>) - handed on never - in one write,
    /// then <c>stop.json</c> removed where its request is in the state - or, where it cannot be, the state given back what it
    /// said before, in the same section. What the state holds of the requests asked of the run's engine is returned as the
    /// claim left it written (<see cref="FlowRequestsHeld"/>), for the session's records to carry: the request handed on, the
    /// copy of ones acted on that the file held as the state was written, the ones closed and the ones taken back by
    /// <c>--now</c>. Returns, beside it, what is said of the request it took up, closed or removed: one of three - a request a
    /// session before left handed on, taken up (<see cref="FlowStopAsked.TakenUp"/>); what a done run's claim closed; or a
    /// copy of one that asks nothing removed, said for what it is by the same owner (<see cref="FlowStopAsked.Over"/>) - null
    /// where none was. What <c>stop.json</c> asks and the run's state are read before <paramref name="taking"/> decides what
    /// the claim still waits on, so a claim either read refuses has decided nothing - a sweep among it ends nothing.
    /// </summary>
    private (FlowRequestsHeld? Held, string? TakenUp) Marked(OrchestratorLayout layout, RunOwner mine, Action? taking)
    {
        var asked = NotTaken(layout, () => _store.ReadStopFile(layout));
        FlowState? read;

        try
        {
            read = _store.ReadFlowState(layout);
        }
        catch (Exception unread) when (KnownCauses.Unplaced(unread))
        {
            // The state the claim read, which does not read: the refusal's cause, so the refused claim's answer reads it no
            // second time and says its failure once (FlowStateFailedException).
            throw FlowStateFailedException.Raised(unread);
        }

        // Every read that refuses the claim has passed: what is decided at the claim itself comes now, before anything of it
        // is written - a refusal it throws leaves the state, stop.json and the owner file as they were.
        taking?.Invoke();

        if (read is not { } flow)
        {
            return (null, null);
        }

        // What stop.json holds is weighed against the state by its one owner, by identity (FlowRequestsHeld): what the state
        // holds already - the copy of the request handed on, which a claim that ended between its two writes or a poll's take
        // left there, of one acted on, of one closed, or of one --now took back - is removed, never taken a second time;
        // anything else is asked anew. Whether the run's done end closes what is asked anew is the same owner's to decide
        // (FlowRequestsHeld.Claimed), never this claim's: a done run's state hands nothing on, so what it closes is what the
        // file asks anew; otherwise the request a session before left handed on and one asked anew are joined and handed on
        // to this session.
        var requests = flow.Requests.Seen(asked);
        var anew = requests.Anew(asked);
        var left = requests.Handed;
        var closing = requests.DoneCloses(anew);
        var marked = flow.With(requests.Claimed(anew, mine)) with { Starting = true };

        if (marked != flow)
        {
            try
            {
                _store.WriteFlowState(layout, marked);
            }
            catch (Exception unwritten) when (KnownCauses.Unplaced(unwritten))
            {
                // Nothing of the claim is written: the state says what it said, and stop.json still asks what it asked.
                throw ProcessOwner.NotWritten($"its state '{layout.FlowFile}'", Claimed(layout), unwritten);
            }
        }

        if (asked is not null)
        {
            try
            {
                _ = NotTaken(layout, () =>
                {
                    _store.RemoveStopFile(layout);
                    return asked;
                });
            }
            catch (Exception refused)
            {
                // The claim is refused: what it wrote is taken back in the same section - its mark and the request handed to
                // it - so the next claim reads the state as the session before left it, never a half-claim; where it cannot
                // be, the refusal says what the state holds, beside its own words.
                try
                {
                    _store.WriteFlowState(layout, flow);
                }
                catch (Exception unwritten) when (KnownCauses.UnplacedOrPlace(unwritten))
                {
                    throw KnownCauses.BesideFailure(
                        refused,
                        KnownCauses.Unplaced(unwritten) ? KnownCauses.UnplacedInOtherWords(unwritten, why => FlowStopAsked.NotGivenBack((marked.Handed?.Asked ?? asked).What, layout.StopFile, why)) : unwritten);
                }

                throw;
            }
        }

        // What the claim hands on is said, and, where it joined one asked anew with the one left, what became of each; what it
        // closed; or what it removed as the copy of one that asks nothing, for what it is by the state's records. The session's
        // records carry what the state holds of the requests as the claim left it - the copy of ones acted on among it, which
        // the file held as the state was written, until the session's first poll finds the file without it
        // (FlowRequestsHeld.Seen).
        return (marked.Requests, left is not null ? FlowStopAsked.TakenUp(left, Named(left.To), anew)
            : closing is not null ? FlowStopAsked.Over(closing, FlowAskedFate.Closed, layout.StopFile)
            : flow.Weigh(asked) is { } kind && FlowRequestsHeld.AsksNothing(kind) ? FlowStopAsked.Over(asked!, kind, layout.StopFile)
            : null);
    }

    /// <summary>The run as a claim's refusal names it.</summary>
    private static string Claimed(OrchestratorLayout layout) => $"run '{layout.Name}'";

    /// <summary>
    /// What <paramref name="taking"/> takes of <c>stop.json</c> for a claim, a failure no place made refusing the claim in
    /// the one wording of it (<see cref="FlowStopNotTakenException.Raised"/>), the failure kept as its cause - refused
    /// (<see cref="HarnessExit.Refused"/>) whatever the failure's own code, for the claim is refused, not failed: not
    /// <see cref="KnownCauses.UnplacedInOtherWords"/>, which keeps that code. A place, or a refusal carrying one, is raised as
    /// it came.
    /// </summary>
    private static FlowStopFile? NotTaken(OrchestratorLayout layout, Func<FlowStopFile?> taking)
    {
        try
        {
            return taking();
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            throw FlowStopNotTakenException.Raised(layout, ex);
        }
    }

    /// <summary>
    /// Releases the run where this process holds it: its owner removed, so the next session claims it afresh - and then the
    /// mark of its start taken back where the run's state still holds it (<see cref="FlowState.Starting"/>), so a session
    /// that ended before its own writes said what its engine did - refused at its start, or let go at its claim - leaves the
    /// state as it found it. The owner goes first, the claim's mirror: a reader that finds the owner gone reads no engine
    /// whatever the state says, and one that read it live before it went reads it gone once more after the state
    /// (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>), so the past
    /// session's state is never read as this engine's. All of it - the owner, the mark and what is asked again - is done in
    /// one entry of the repository's one section, where every claim of a run, its deletion and an asker's one look at what
    /// the engine it waited on left are made, so none of them comes between: the mark taken back is this session's, never a
    /// new claim's; an asker that finds the owner gone finds its request where it stays; and nothing is written again for a
    /// run deleted as its session ended. The mark is taken back in the run's own section inside it, where every write of the
    /// state is made (<see cref="OrchestrationStore.Rewrite"/>). Only where the repository's section cannot be entered is the
    /// owner let go outside it, so a run is never left owned by a session that ended over it; the mark then stays - a claim
    /// made since may have made it its own - and the state is read there all the same, so what was handed to this session is
    /// said to stay only where the state holds it, and asked again or said lost where it is gone. A state that
    /// cannot be read or written now keeps the mark, which says nothing beside no live owner. An owner that names another
    /// process - one that reclaimed the run after this one was taken for gone - is left as it is, with its mark. What the
    /// letting go meets is never raised past what the caller answers, nor dropped: a place the walk could not see past - at
    /// the owner, which is left as it stands and every claim of the run refused in the place's words while the place keeps
    /// it unread, or at the section or the state after it, which keeps the mark - is handed back, the place itself or an
    /// end that names one (<see cref="KnownCauses.Meaning"/>), apart from what kept the owner, where something did
    /// (<see cref="FlowRunLet"/>): two facts, so neither is ever dropped for the other; and an owner that could not be let go is not raised either,
    /// as a state that could not be read is not, but handed back as an end in its own words that says what holds there and
    /// what to do, for the caller to say after its answer, which stands (<see cref="FlowRunLeaving"/>): a removal the system
    /// refused leaves the owner standing as an engine gone, which the next claim reclaims once this process has ended; a
    /// record that does not read is left as it is, and every claim of the run is refused while it stays so - the claim reads
    /// its owner strictly - in the same words the claim's refusal says (<see cref="ProcessOwner.NotClaimed"/>): removed once
    /// this process has ended, the run is claimed again. Only a defect is raised. A request handed to this session that its
    /// engine never acted on (<see cref="FlowState.Handed"/>) stays in the state as it is - the next claim takes it up - and
    /// is read back as the mark is taken back, for the caller to say it stays (<see cref="FlowStopAsked.Left"/>) - or, where
    /// the state could not be read back, answered from what this process handed (<paramref name="handing"/>), which the state
    /// keeps as its records last wrote it. Only where the run's state is not
    /// there any more - removed while the session held the run, whether before its records were opened, while its start
    /// stood on the request or after - does no file hold it: what this process handed is then asked in <c>stop.json</c>
    /// again, joined with what was asked there since (<see cref="OrchestrationStore.AskStopFile"/>), for a wait on it to take
    /// back; and where that fails too, nothing that outlives the session holds it, and it is handed back lost
    /// (<see cref="FlowStopAsked.Lost"/>). The one owner of it, whichever way the session ended.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="handing">The request the session's records carried handed to it as they closed, or the one its claim handed on where it opened none; null where none.</param>
    /// <returns>What kept the owner, what was met after it, and what became of the request left handed to this session (<see cref="FlowRunLet"/>).</returns>
    public FlowRunLet Release(OrchestratorLayout layout, FlowHanded? handing = null)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var left = LeftHere(handing);
        var entered = false;

        try
        {
            // One entry for all of it: neither a claim, nor the run's deletion, nor the look of an asker whose engine this was
            // comes between the owner's going and where what was handed to this session stands then.
            return _store.AcrossRuns(layout, () =>
            {
                entered = true;
                return LetGo(layout, left, unentered: null);
            });
        }
        catch (Exception unentered) when (!entered && KnownCauses.UnplacedOrPlace(unentered))
        {
            // Nothing is kept out, and the owner goes all the same: a run is never left owned by a session that ended over a
            // section it could not enter.
            return LetGo(layout, left, unentered);
        }
    }

    /// <summary>
    /// The letting go itself (<see cref="Release"/>): the owner first, then the mark it held the run by, then - where the
    /// state that held what was handed to this session (<paramref name="left"/>) is gone - that asked again. Inside the
    /// repository's one section; or outside it, where that could not be entered (<paramref name="unentered"/>): the mark then
    /// stays, for a claim made since the owner went may have made it its own, and the state is read alone.
    /// </summary>
    private FlowRunLet LetGo(OrchestratorLayout layout, FlowHanded? left, Exception? unentered)
    {
        var (kept, free) = OwnerLetGo(layout);
        var met = After(null, unentered);
        var unmarks = free && unentered is null;

        if (!unmarks && left is null)
        {
            // The owner is another process's, or stands, and the mark with it - or the mark stays for the section's sake; and
            // this session was handed nothing to answer for.
            return new FlowRunLet(kept, met, FlowHandedFate.None);
        }

        FlowState? stood;

        try
        {
            // The mark is this letting go's to take back only where it let the owner go. The request left handed to this
            // session is the one the state holds naming this process - never one a claim made since handed to its own.
            stood = unmarks ? _store.Unmark(layout) : _store.ReadFlowState(layout);
        }
        catch (Exception unseen) when (KnownCauses.UnplacedOrPlace(unseen))
        {
            // The mark stays, which, read only beside a live owner, says nothing once this one is let go, and a request left
            // handed stays with it, for the next claim to take up - said from what this process handed, never left unsaid.
            return new FlowRunLet(kept, After(met, unseen), Handed(left));
        }

        return stood is null && left is not null ? AskedAgain(layout, left, kept, met) : new FlowRunLet(kept, met, Handed(LeftHere(stood?.Handed)));
    }

    /// <summary>
    /// What was met after the owner so far (<paramref name="met"/>) with <paramref name="next"/> met after it: both, neither
    /// hiding the other (<see cref="KnownCauses.BesideFailure"/>); a failure no place made not at all, for what it left - a
    /// mark that says nothing, a request said to stay or said lost in its words - is said where it stands.
    /// </summary>
    private static Exception? After(Exception? met, Exception? next)
        => next is null || KnownCauses.Unplaced(next) ? met : KnownCauses.BesideFailure(met, next);

    /// <summary>What became of a request the state holds handed to this session (<paramref name="left"/>): it stays there; none where none is.</summary>
    private static FlowHandedFate Handed(FlowHanded? left) => left is null ? FlowHandedFate.None : FlowHandedFate.InState(left);

    /// <summary>
    /// Removes the run's owner where it is this process: whether it was removed, and what kept it from being - a place the
    /// walk could not see past, as it came, or the failure said with what holds there and what to do; nothing where the
    /// owner is another process's, or is gone.
    /// </summary>
    private (Exception? Kept, bool Free) OwnerLetGo(OrchestratorLayout layout)
    {
        try
        {
            if (!Holds(layout))
            {
                return (null, false);
            }

            _owner.Release(layout.OwnerFile, OrchestrationStore.OwnerKind);
            return (null, true);
        }
        catch (Exception met) when (KnownCauses.Meaning(met) is { Defect: false, Untold: not null })
        {
            return (met, false);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            // What was not done is said, never dropped, with what holds there and what to do. A record that does not read
            // stays as it is, and the next claim, which reads it strictly, is refused while it stays so - said as that
            // refusal says it; a removal the system refused leaves the owner standing, once this process has ended an
            // engine gone, which the next claim of the run reclaims and says.
            return (KnownCauses.UnplacedInOtherWords(
                ex,
                why => KnownCauses.Answerable(ex)
                    ? $"run '{layout.Name}' was not let go: {ProcessOwner.NotClaimed(layout.OwnerFile, $"run '{layout.Name}'", why)}"
                    : $"run '{layout.Name}' was not let go, its owner '{layout.OwnerFile}' left standing - once this process has ended, the next session of the run reclaims it: {why}"), false);
        }
    }

    /// <summary>
    /// What kept the run's owner (<paramref name="kept"/>) in a line of its own, for an answer that says another place: a
    /// failure's words, which name the owner already, or the place's after the owner it left standing.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="kept">What kept the owner from being let go (<see cref="FlowRunLet.Kept"/>).</param>
    internal static string Standing(OrchestratorLayout layout, Exception kept)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(kept);

        return KnownCauses.Unplaced(kept)
            ? kept.Message
            : $"run '{layout.Name}' was not let go, its owner '{layout.OwnerFile}' left standing: {ReportText.Sentence(KnownCauses.Words(kept))}";
    }

    /// <summary>
    /// Asks in <c>stop.json</c> again what was handed to this session (<paramref name="left"/>), where the run's state, which
    /// held it handed on, is not there: the one place left that outlives the session, by the ask's own rule
    /// (<see cref="OrchestrationStore.AskStopFile"/>) - or, where that fails too, hands it back lost
    /// (<see cref="FlowStopAsked.Lost"/>), whatever is no failure of its own to say handed back as what the letting go met.
    /// </summary>
    private FlowRunLet AskedAgain(OrchestratorLayout layout, FlowHanded left, Exception? kept, Exception? met)
    {
        try
        {
            _ = _store.AskStopFile(layout, left.Asked);
            return new FlowRunLet(kept, met, FlowHandedFate.InStopFile(left));
        }
        catch (Exception refused)
        {
            // Whatever kept it from being asked, it is lost no less: a failure no place made is said in the line; anything
            // else - a place, a defect - is what the letting go met after the owner.
            return new FlowRunLet(
                kept,
                After(met, refused),
                FlowHandedFate.Lost(FlowStopAsked.Lost(left.Asked.What, layout.StopFile, layout.FlowFile, KnownCauses.Unplaced(refused) ? refused.Message : null)));
        }
    }

    /// <summary>A request handed on that still stands and names this process: what this session leaves handed; null otherwise.</summary>
    private FlowHanded? LeftHere(FlowHanded? handed) => handed is not null && _owner.IsMine(handed.To) ? handed : null;

    /// <summary>Removes an owner record whose engine has gone, or was ended: what the deletion of a run and <c>stop-orchestrator --now</c> leave of it.</summary>
    /// <param name="layout">The run's layout.</param>
    public void RemoveGone(OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _owner.RemoveGone(layout.OwnerFile, OrchestrationStore.OwnerKind);
    }
}

/// <summary>
/// What is asked of the run's engine in <c>stop.json</c> as a claim of the run could not take it, for a failure no place made
/// (<see cref="FlowStopAsked.NotTaken"/>): the cause what is raised over it keeps, marked so where the refusal is made, so a
/// refused claim's answer tells a refusal in the words of the run's own records - said as gone over a run gone since - from
/// every other refusal of a claim by that mark alone (<c>FlowService.Refuse</c>). Never raised alone.
/// </summary>
/// <param name="failed">What the take of <c>stop.json</c> met.</param>
internal sealed class FlowStopNotTakenException(Exception failed) : Exception(failed.Message, failed)
{
    /// <summary>
    /// The claim's refusal over what <c>stop.json</c> asks that it could not take, as <paramref name="failed"/> kept it from
    /// being taken: refused (<see cref="HarnessExit.Refused"/>) in the one wording of it, this its cause. The one maker of it.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="failed">What the take met.</param>
    public static HarnessException Raised(OrchestratorLayout layout, Exception failed)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(failed);
        return new HarnessException(HarnessExit.Refused, FlowStopAsked.NotTaken(layout.Name, layout.StopFile, failed.Message), new FlowStopNotTakenException(failed));
    }
}

/// <summary>
/// The run's state as a reader of it inside the run's own section met it - a claim of the run, or a command's take-back of
/// what it asked (<see cref="OrchestrationStore.TakeBackStopFile"/>) - which could not be read, or written, for a failure no
/// place made: the cause what is raised over it keeps, so its answer tells the state's failure from one of <c>stop.json</c>,
/// says it once, in the state's own words, and reads the state no second time for it (<c>FlowService.Refuse</c>,
/// <c>FlowService.EngineLeft</c>). Never raised alone.
/// </summary>
/// <param name="failed">The failure of the state's read or write.</param>
internal sealed class FlowStateFailedException(Exception failed) : Exception(failed.Message, failed)
{
    /// <summary>
    /// The state's failed read, or its failed write as the store words it (<c>OrchestrationStore.Recorded</c>), no place's
    /// (<paramref name="failed"/>), as whoever met it inside the run's own section raises it: in its own code and words, this
    /// its cause. The one maker of it, for a claim, an ask and a take-back alike.
    /// </summary>
    /// <param name="failed">What the read, or the write, raised.</param>
    public static HarnessException Raised(Exception failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return new HarnessException(KnownCauses.UnplacedCode(failed), failed.Message, new FlowStateFailedException(failed));
    }
}

/// <summary>
/// What became of the request handed to a session as its run is let go (<see cref="FlowRunOwner.Release"/>): one fate, each
/// made by its one maker - none was left, it stays in the run's state, it stays in <c>stop.json</c> alone, or it is lost - so
/// a request said to stay is never one said lost, nor one that stays nowhere.
/// </summary>
public sealed record FlowHandedFate
{
    private FlowHandedFate(FlowHanded? stays, bool stateless, string? lostAs)
    {
        Stays = stays;
        Stateless = stateless;
        LostAs = lostAs;
    }

    /// <summary>The request that stays asked, its engine never having acted on it; null where none was left, or it is lost.</summary>
    public FlowHanded? Stays { get; }

    /// <summary>Whether it stays in <c>stop.json</c> alone (<see cref="InStopFile"/>); in the run's state, where it stays, otherwise.</summary>
    public bool Stateless { get; }

    /// <summary>The line that says it lost (<see cref="Lost"/>); null where it is not.</summary>
    public string? LostAs { get; }

    /// <summary>No request was left: none was handed to the session, or its engine acted on it, or a write closed it.</summary>
    public static FlowHandedFate None { get; } = new(stays: null, stateless: false, lostAs: null);

    /// <summary>It stays handed on in the run's state, for the run's next session to take up.</summary>
    /// <param name="left">The request.</param>
    public static FlowHandedFate InState(FlowHanded left)
    {
        ArgumentNullException.ThrowIfNull(left);
        return new(left, stateless: false, lostAs: null);
    }

    /// <summary>
    /// It stays in <c>stop.json</c> alone, where the letting go asked it again, for the run's state, which held it, is not
    /// there: a wait on it takes it back, and no session takes it up.
    /// </summary>
    /// <param name="left">The request.</param>
    public static FlowHandedFate InStopFile(FlowHanded left)
    {
        ArgumentNullException.ThrowIfNull(left);
        return new(left, stateless: true, lostAs: null);
    }

    /// <summary>It is lost: no file that outlives the session holds it.</summary>
    /// <param name="said">The line that says so (<see cref="FlowStopAsked.Lost"/>).</param>
    public static FlowHandedFate Lost(string said)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(said);
        return new(stays: null, stateless: false, said);
    }
}

/// <summary>
/// What letting a run go met, and what became of the request left handed to the session (<see cref="FlowRunOwner.Release"/>).
/// What kept the owner and what was met after it are two facts, each said: an answer in order says them apart
/// (<c>FlowService.Released</c>), and whatever leaves past every answer is raised with both beside it, by the one join
/// (<see cref="KnownCauses.BesideFailure"/>).
/// </summary>
/// <param name="Kept">What kept the owner from being let go: a place the walk could not see past, as it came, or the failure as an end in its own words; null where the owner went, or was none of this process's.</param>
/// <param name="Met">
/// What was met after the owner: a place the walk could not see past, at the section, the state or <c>stop.json</c>, a
/// failure no place made that the letting go let through - a full disk - or a defect - the place or the defect the
/// session's records met as they closed first among them (<see cref="FlowRunLeaving.Closing"/>); null where none was.
/// </param>
/// <param name="Handed">What became of the request handed to this session.</param>
public sealed record FlowRunLet(Exception? Kept, Exception? Met, FlowHandedFate Handed);

/// <summary>
/// The one order a command leaves a run it claimed in, whichever way it leaves it - every exit of a session
/// (<c>FlowService.SessionAsync</c>), the answer command from its claim on, as it settles an answer a session weighed
/// before it or drives a session of its own, and a session refused at its start - a claim refused lets nothing go, for it is
/// refused before it writes its owner (<see cref="FlowSessions.ClaimAsync"/>):
/// the run's records closed first, by whoever holds them, then the run let go (<see cref="FlowRunOwner.Release"/>) - once,
/// whichever exit does it - and only then the answer and its line in the run's log, so a command that claims the run as
/// the answer is made never meets its records still held. What the letting go met is kept, and handed back on every later
/// ask until an exit has said it, so one that comes after the first still says it, and none says it twice: a place, or an
/// owner left standing, said after an answer in order, which stands (<see cref="Answer{T}"/>); a defect of the letting go
/// raised once that answer is written; and whatever it met where something else leaves - an end before any answer, or
/// what an answer met as it was made - raised beside what leaves (<see cref="Beside"/>, <see cref="HoldAsync{T}"/>),
/// neither hiding the other. The rule is this type's whole: an answer that raises in place of its exit leaves with every
/// place it would have said beside what it raised, the command's own and the letting go's, so no caller keeps any of it.
/// A pause or a stop handed to the session in the run's state - by its claim, or taken by its engine's poll
/// (<see cref="FlowState.Handed"/>) - that its engine
/// never acted on stays there for the run's next session, which takes it up - or, where the run's state is gone, stays asked
/// in <c>stop.json</c>, where the letting go asks it again, for a wait on it to take back
/// (<see cref="FlowRunOwner.Release"/>) - and the answer in order says it stays (<see cref="FlowStopAsked.Left"/>); one lost,
/// for neither file could hold it, is warned of on every exit, in order or raised. The one the claim handed on that a write
/// of the session's closed, for the run ended done as it was made (<see cref="FlowRequestsHeld.Ended"/>), is said closed by
/// every answer in order (<see cref="FlowStopAsked.Closed"/>) - a refusal of the command's own answer after that write too -
/// and nowhere else, so it is said once.
/// </summary>
/// <param name="owner">The run's owner.</param>
/// <param name="layout">The run's layout.</param>
/// <param name="handed">
/// The request the command's claim handed on to it (<see cref="FlowRunClaimed.Handed"/>): what its letting go answers for
/// where no records of the session's say otherwise as they close (<see cref="Closing"/>) - a session refused before it opened
/// them, or none begun; null where none was.
/// </param>
/// <param name="warn">Says a request the letting go left lost; nothing says it where none is given.</param>
internal sealed class FlowRunLeaving(FlowRunOwner owner, OrchestratorLayout layout, FlowHanded? handed = null, Action<string>? warn = null)
{
    /// <summary>
    /// The lines that say what became of what was handed to the session: the request its claim handed on, where the session's
    /// records closed it (<see cref="Closing"/>), told by identity; and the one left handed to the session, where it stays -
    /// none where none was left, or it is lost, which is warned of.
    /// </summary>
    private IEnumerable<string> OfWhatWasHanded()
    {
        if (_claimed is { } claimed && claimed.Asked.Within(_closed))
        {
            yield return FlowStopAsked.Closed(claimed.Asked);
        }

        if (_let?.Handed is { Stays: { } left } fate)
        {
            yield return FlowStopAsked.Left(left.Asked.What, owner.Named(left.To), left.Polled == true, fate.Stateless);
        }
    }

    /// <summary>What the letting go came to, kept for every later ask - a defect that ended it what it met; null before it.</summary>
    private FlowRunLet? _let;

    /// <summary>The request handed to the session as its records closed, or as its claim handed it on where it opened none; null where none.</summary>
    private FlowHanded? _handing = handed;

    /// <summary>The request the command's claim handed on, whatever became of it since; null where none.</summary>
    private readonly FlowHanded? _claimed = handed;

    /// <summary>The requests the session's records held closed as they closed; null before, and where none was.</summary>
    private FlowStopFile? _closed;

    /// <summary>The place or the defect the session's records met as they closed, which the letting go says as what it met; null where none.</summary>
    private Exception? _closeMet;

    /// <summary>
    /// Takes note of the requests the session's records hold as they close (<see cref="FlowRunRecords"/>): the one handed to
    /// the session - what the letting go answers it left where it cannot read the state back, and asks again where the state
    /// is not there (<see cref="FlowRunOwner.Release"/>) - in the place of what the claim handed on, which the records began
    /// with; and the ones closed, which the answer says the claim's own by. A defect the close met - its every log closed all
    /// the same - or a place the walk could not see past that its write of the plan or the status met, is kept as what the
    /// letting go met (<see cref="FlowRunLet.Met"/>, first), so every exit says it as it says what the letting go met: a
    /// defect raised beside whatever leaves the command, or once an answer in order is written, a place said after that
    /// answer or raised beside what leaves - never thrown by the close over the failure in flight.
    /// </summary>
    /// <param name="carried">The requests, as the records hold them.</param>
    /// <param name="met">The place or the defect the close met; null where it met none.</param>
    public void Closing(FlowRequestsHeld carried, Exception? met)
    {
        ArgumentNullException.ThrowIfNull(carried);
        (_handing, _closed, _closeMet) = (carried.Handed, carried.Closed, met);
    }

    /// <summary>Whether the run was let go.</summary>
    private bool _gone;

    /// <summary>Whether an exit has said what the letting go met: answered after, or raised beside what left.</summary>
    private bool _said;

    /// <summary>
    /// The command's hold of the run from its claim on (<paramref name="held"/>): whatever leaves it past an answer of its
    /// own - a refusal before any answer, a cancellation that ends it where it stands, a defect - lets the run go as it
    /// leaves, where no exit let it go before, what the letting go met raised beside it (<see cref="Beside"/>); so no exit of
    /// the command, early or late, leaves the run held, or what letting it go met unsaid.
    /// </summary>
    /// <typeparam name="T">The command's answer.</typeparam>
    /// <param name="held">Everything the command does while it holds the run, its answer among it.</param>
    public async Task<T> HoldAsync<T>(Func<Task<T>> held)
    {
        ArgumentNullException.ThrowIfNull(held);

        try
        {
            return await held().ConfigureAwait(false);
        }
        catch (Exception left)
        {
            if (Beside(left) is { } raised)
            {
                throw raised;
            }

            throw;
        }
    }

    /// <summary>
    /// The answer of an exit in order - the command's records closed by now - made once the run is let go: the run let go,
    /// where no exit let it go before, and <paramref name="answer"/> made with what the letting go met and has not said yet,
    /// to say after its answer, which stands - a place, an owner left standing - or to raise once the answer is written, a
    /// defect; null where there is nothing to say. Whatever making the answer raises in its place - a defect the run's log
    /// meets taking its line, the letting go's own defect raised once that line is written - is raised with every place the
    /// answer would have said beside it, neither hiding the other (<see cref="KnownCauses.BesideFailure"/>):
    /// <paramref name="before"/>, met by the command before its answer, then what the letting go met, where it is not what
    /// leaves.
    /// </summary>
    /// <typeparam name="T">The answer.</typeparam>
    /// <param name="answer">
    /// Makes the answer, given what the letting go came to, null where an exit said it already, and the lines that say what became of a request handed to
    /// the session - closed by the run's done end (<see cref="FlowStopAsked.Closed"/>), or staying for the next session
    /// (<see cref="FlowStopAsked.Left"/>) - which it says after its own.
    /// </param>
    /// <param name="before">
    /// What the command met before its answer that the answer says - the first place it met, or an end that names one; null
    /// where it met none.
    /// </param>
    public T Answer<T>(Func<FlowRunLet?, IReadOnlyList<string>, T> answer, Exception? before)
    {
        ArgumentNullException.ThrowIfNull(answer);

        T answered;

        try
        {
            var let = Go();
            answered = answer(_said ? null : let, [.. OfWhatWasHanded()]);
        }
        catch (Exception left)
        {
            var raised = With(left, left, before);

            if (ReferenceEquals(raised, left))
            {
                throw;
            }

            throw raised;
        }

        _said = true;
        return answered;
    }

    /// <summary>
    /// Lets the run go the first time it is asked, and answers, on that ask and on every later one, what that letting go
    /// came to: what kept the owner, what was met after it (<see cref="FlowRunOwner.Release"/>), or a defect it raised, kept
    /// for the exit to say.
    /// </summary>
    private FlowRunLet? Go()
    {
        if (!_gone)
        {
            _gone = true;

            try
            {
                _let = owner.Release(layout, _handing);

                if (_let.Handed.LostAs is { } lost)
                {
                    warn?.Invoke(lost);
                }
            }
            catch (Exception met)
            {
                // Whatever the letting go let through is kept as what else it met is, never thrown over the end that leaves: a
                // defect for the exit to raise beside what it ends with, its own answer and its line in the run's log written all the
                // same; and what is no defect - a full disk, a place, memory that ran out (KnownCauses.EndsTheWork) - for the
                // exit to say after its answer in its own words and code (KnownCauses.MetOnTheWayOut).
                _let = new FlowRunLet(_let?.Kept, met, _let?.Handed ?? FlowHandedFate.None);
            }

            // What the records' close met came before the letting go, and is said first of what it met.
            if (_closeMet is { } closed)
            {
                _let = _let is null
                    ? new FlowRunLet(null, closed, FlowHandedFate.None)
                    : _let with { Met = KnownCauses.BesideFailure(closed, _let.Met) };
            }
        }

        return _let;
    }

    /// <summary>
    /// What a command that holds the run raises in place of <paramref name="leaving"/> - a refusal of its start, a
    /// cancellation, a defect, whatever leaves it past its own answer: the run let go as it leaves, where no exit let it go
    /// before, and what the letting go met raised beside <paramref name="leaving"/> (<see cref="KnownCauses.BesideFailure"/>)
    /// - a defect among the two together with the other, any other end in its own code and words with what was met after
    /// them - neither hiding the other. Null where the letting go met nothing beside it that is unsaid - or met only what
    /// leaves - so <paramref name="leaving"/> is raised as it came.
    /// </summary>
    /// <param name="leaving">What leaves the command.</param>
    public Exception? Beside(Exception leaving)
    {
        ArgumentNullException.ThrowIfNull(leaving);

        var raised = With(leaving, leaving, before: null);
        return ReferenceEquals(raised, leaving) ? null : raised;
    }

    /// <summary>
    /// <paramref name="raised"/>, raised in place of <paramref name="leaving"/>, with <paramref name="before"/> and each of
    /// what the letting go met beside it, in the order met - what the command met before its answer, what kept the owner,
    /// then what came after it - each where it is and is not what leaves, the letting go's only where no exit said it - the
    /// letting go's own defect, raised once an answer's line is written - all gathered first and raised together once
    /// (<see cref="KnownCauses.Together"/>), never each beside all before it; as it came where none is. Either way what the
    /// letting go met is said from here on, and never again.
    /// </summary>
    /// <param name="raised">What the command raises.</param>
    /// <param name="leaving">What left the command, which <paramref name="raised"/> holds.</param>
    /// <param name="before">What the command met before its answer that the answer says; null where it met none.</param>
    private Exception With(Exception raised, Exception leaving, Exception? before)
    {
        var let = Go();
        Exception?[] met = !_said && let is not null ? [before, let.Kept, let.Met] : [before];

        _said = true;
        return KnownCauses.Together([raised, .. met.OfType<Exception>().Where(each => !ReferenceEquals(each, leaving))]);
    }
}
