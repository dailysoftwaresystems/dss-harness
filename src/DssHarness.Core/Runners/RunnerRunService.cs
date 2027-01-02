using System.Buffers;
using System.Diagnostics;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Runners;

/// <summary>One predefined runner on one leg, with everything the caller has already decided.</summary>
public sealed record RunnerRunRequest
{
    /// <inheritdoc cref="Hosts.HostReport.ProgramDirectories"/>
    public ProgramDirectories ProgramDirectories { get; init; } = ProgramDirectories.None;

    /// <summary>
    /// Asks the leg's machine to take a unit of the leg's work (<see cref="Runs.LegWork.AdmitUnit"/>): each step whose program
    /// builds or runs tests holds one of its process slots for its run (<see cref="HeavyCommands.SlotOf"/>). Asks nothing
    /// where none is given.
    /// </summary>
    public Func<Runs.UnitAdmission, CancellationToken, Task<Admission?>> AdmitUnit { get; init; } = (_, _) => Task.FromResult<Admission?>(null);

    /// <summary>
    /// Whether the leg is the run's only one (<see cref="Runs.LegWork.Alone"/>): what its steps are doing is then shown only to
    /// one who watches, for the line the run ends on says what they came to.
    /// </summary>
    public bool Alone { get; init; }

    /// <summary>
    /// What the host the leg runs on gives it, whole (<see cref="Runs.PlacedLeg.LegEnvironment"/>): its environment beneath
    /// the runner's values, its secrets, its own environment and each step's (<see cref="LegEnvironment.Whole"/>), and what of
    /// it is still as configured, which a run given the commit hands each step through it, laid over that environment, as
    /// it hands the runner's env and the step's own (<see cref="LegEnvironment.HeldAsConfigured"/>).
    /// </summary>
    public LegEnvironment LegEnvironment { get; init; } = LegEnvironment.None;

    /// <summary>The runner, as <c>predefinedRunners</c> keys it and a run check names it.</summary>
    public required string RunnerName { get; init; }

    /// <summary>
    /// Where the run reads the tree's <see cref="Repository.HarnessLayout.DirectoryName"/> from: the commit the tree's HEAD
    /// named as a leg tool's call began, before its check, as its copy in the run's own place holds it (<see cref="Repository.CommittedHarness"/>),
    /// handed on from the run's own
    /// (<see cref="Application.Legs.LegWorkRequest.Committed"/>) - the runner's action, and each step's directory and
    /// program that lies there, an action's own directory and each script beside it - so what a leg runs is what the run
    /// was planned by, never a write of the tree after the check. Null where the tree's own are read: a person's
    /// <c>run</c>, and a leg in a copy, which its sync gave the commit's.
    /// </summary>
    public Repository.CommittedHarness? Committed { get; init; }

    /// <summary>The runner's configuration: its steps, its bounds and the failures it is allowed to produce.</summary>
    public required RunnerConfig Runner { get; init; }

    /// <summary>
    /// What the run gave the action's inputs, by name, over the runner's <c>.env</c> values and each input's own default,
    /// with who gave them, which an agent produced and the place tables each path those name is judged by - held to what
    /// their giver may give by the one rule (<see cref="ActionInputs"/>). Only the runner the run named is given values; a
    /// runner a run check starts is given none, by the same giver (<see cref="InputsGiven.GivingNothing"/>), and reads its
    /// own values.
    /// </summary>
    public InputsGiven Inputs { get; init; } = InputsGiven.None;

    /// <summary>
    /// Whether the run named this runner - the command line, or an agent's <c>run_runner</c> call - and so
    /// reaches it with the values its giver gives (<see cref="Inputs"/>): false for a runner a run
    /// check starts, whose refusals then never offer a value that way.
    /// </summary>
    public bool NamedOnCommandLine { get; init; }

    /// <summary>
    /// The manual steps <c>run --manual-step</c> named, which this run runs in place of the ones a run of
    /// the runner runs; empty for that run. Only the runner the command line named is given them: a runner
    /// a run check starts runs its own steps.
    /// </summary>
    public IReadOnlyList<string> ManualSteps { get; init; } = [];

    /// <summary>
    /// The place of each run check that led here, this one last (<see cref="RunCheckCall.Place"/>); empty for the leg's own runner. A run a
    /// check started confirms a failure of the leg's: it runs every step, whatever steps of the same names the leg's run
    /// completed, and is no attempt at that run - it neither reads nor writes the leg's segment record, and its steps' logs
    /// and kept outputs are each in a directory of its own below the leg's (<see cref="LegRecords.OfChecks"/>).
    /// </summary>
    /// <remarks>
    /// Sharing the record, a check whose runner names a step as the leg's own does found it done, skipped it, and confirmed or
    /// refused the failure by the very run it was to measure again; sharing the logs, it wrote over the one the failure is
    /// read from.
    /// </remarks>
    public IReadOnlyList<string> Checks { get; init; } = [];

    /// <summary>The leg, as the configuration names it and as the ledger shows it.</summary>
    public required string Leg { get; init; }

    /// <summary>Resolved paths for this repository, which the action files and the runner's values and secrets live under.</summary>
    public required HarnessLayout Layout { get; init; }

    /// <summary>This run's id, which the segment record names and each step's working space is scoped to.</summary>
    public required string RunId { get; init; }

    /// <summary>
    /// Where this run's records go, already scoped to the run id: each step's log, in the leg's own directory there,
    /// and the leg's segment record beside it. Given, as a build's and a test's are, and never composed from
    /// <see cref="Layout"/>: the records stay with the run whichever tree the runner acts on.
    /// </summary>
    public required string RunDirectory { get; init; }

    /// <summary>
    /// This attempt's id, unique within the run. Supplied rather than generated, so that a caller
    /// resuming a run cannot accidentally reopen the segment it is resuming and record its work into
    /// the attempt that was interrupted.
    /// </summary>
    public required string SegmentId { get; init; }

    /// <summary>The tree the runner acts on, which a program named by path must resolve inside.</summary>
    public required string TreeRoot { get; init; }

    /// <summary>The leg's work directory, which a step's own <c>workingDirectory</c> is relative to.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// The leg's variant-keyed build directory, or <see langword="null"/> where this run reaches no
    /// leg and so has none. What a step's <c>watchContention</c> watches.
    /// </summary>
    public string? BuildDirectory { get; init; }

    /// <summary>
    /// The repository's other trees on the machine that runs the runner, the leg's own left out, as they were listed as
    /// its work began there: whose build directory a process a step's <c>watchContention</c> finds works in is told by them.
    /// </summary>
    public RepositoryTreesFound? Beside { get; init; }

    /// <summary>
    /// The legs this run actually selected, for a runner that leaves its own <c>legs</c> out and so
    /// runs the default set. Left out, an expected exception's scope is the runner alone, which is
    /// wider than the run intended.
    /// </summary>
    public IReadOnlyList<string> ResolvedLegs { get; init; } = [];

    /// <summary>Whether to pull <c>runTimingRegex</c> out of every step's output.</summary>
    public bool Time { get; init; }

    /// <summary>
    /// Who this leg is, for a run line that names <c>{leg}</c>, <c>{os}</c> and the rest, or
    /// <see langword="null"/> where this run reaches no leg.
    /// </summary>
    public Execution.LegIdentity? Identity { get; init; }

    /// <summary>
    /// Whether this run built the leg before starting the runner: where it did not, a runner requiring the build, and a
    /// step or phase naming <c>{product}</c>, <c>{buildDir}</c> or one of the leg's compilers, are refused before the
    /// first step starts. The caller
    /// decides the build - <c>run</c>, from what the runner, the steps it runs and its run checks need - and says here
    /// what it decided, for the runner it names and for each a run check starts.
    /// </summary>
    /// <remarks>
    /// Said rather than assumed. Without it, a caller that did not build the leg - or a file edited between the run's
    /// reading it and the leg's - started such a step on whatever the last build left: a product that was not there, and
    /// the leg passed, or one an older commit built, measured as this one.
    /// </remarks>
    public bool Built { get; init; }

    /// <summary>The one file this leg's build is declared to produce, when there is exactly one.</summary>
    public string? Product { get; init; }

    /// <summary>Why there is no product, for a refusal that can say which case it is.</summary>
    public string? ProductProblem { get; init; }

    /// <summary>
    /// What a run line naming one of the leg's compilers - <c>{compiler_C}</c>, <c>{compiler_CXX}</c> - is filled in
    /// with: what the leg's build identified, read where a line first names one. Left out, a line naming one is refused.
    /// </summary>
    public Execution.LegCompilers? Compilers { get; init; }

    /// <summary>Whether the leg runs under emulation, which decides what its timings are compared with.</summary>
    public bool Emulated { get; init; }

    /// <summary>
    /// Runs the predefined runner a check names, for the checks that confirm an expected exception.
    /// </summary>
    /// <remarks>
    /// Taken from the caller so the gate's re-entry is wired in one place and cannot recurse: a
    /// check names a runner that is never one it confirms for. Left out, a check cannot be run, so it cannot pass, so the failure it
    /// would have excused stays genuine — which is the bias every doubtful case here takes.
    /// </remarks>
    public Func<RunCheckCall, CancellationToken, Task<RunOutcome>>? InvokeRunner { get; init; }
}

/// <summary>What running one predefined runner on one leg established.</summary>
/// <param name="Verdict">The one verdict the leg reached, and the sentence the ledger shows for it.</param>
/// <param name="Outcome">
/// What the run reported, in the four fields an expected exception declares and a run check
/// compares against, so a declared outcome and a genuine one are read the same way round.
/// </param>
/// <param name="Entry">The leg's ledger line, so the ledger is available as data.</param>
/// <param name="Phases">Every step this attempt ran, in order.</param>
/// <param name="Union">
/// The outcome of every step any segment of this run completed. What a resumed run reports: a suite
/// that ran two thirds of its steps, aborted and finished the rest did the whole suite once. None
/// for a run check's run, which is no attempt at the leg's (<see cref="RunnerRunRequest.Checks"/>).
/// </param>
/// <param name="ExpectedException">The entry that matched the failure, when one did.</param>
/// <param name="Gate">
/// What the checks decided about that entry. Unconfirmed, the failure stays genuine, and this says
/// so rather than leaving an excusal that was never re-measured indistinguishable from one that was.
/// </param>
/// <param name="PerformedActions">
/// The predefined actions this run performed before its first program started: reading the action
/// file's inputs, and confirming the tree is the commit the file names. Reported so a reader can
/// see that they happened, rather than inferring it from a run that behaved as though they had.
/// </param>
public sealed record RunnerLegResult(
    ReachedVerdict Verdict,
    RunOutcome Outcome,
    LegEntry Entry,
    IReadOnlyList<PhaseResult> Phases,
    IReadOnlyDictionary<string, RunOutcome> Union,
    ExpectedException? ExpectedException,
    RunCheckGateResult? Gate,
    IReadOnlyList<string> PerformedActions);

/// <summary>Running one predefined runner on one leg.</summary>
public interface IRunnerRunService
{
    /// <summary>Runs one predefined runner on one leg and reports the single verdict it reached.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The runner, the leg, and where this run's state lives.</param>
    /// <param name="cancellationToken">Stops the steps and the children with them.</param>
    Task<RunnerLegResult> RunAsync(
        HarnessConfig config,
        RunnerRunRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Refuses what <see cref="RunAsync"/> would refuse of the same request before its first step that does not wait on
    /// the leg's build - by the very checks it makes as it starts, in the same order - and starts, performs and writes
    /// nothing: asked of a leg before it waits for its machine's slot, so a run its own steps refuse is refused before the
    /// wait rather than after it.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The runner and the leg, as <see cref="RunAsync"/> would be given them, the leg not yet built.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <exception cref="HarnessException">The run would be refused, as it would be refused.</exception>
    /// <remarks>
    /// Left to the start: a leg this run did not build whose steps read the build, which waits on the build the run makes
    /// once the leg is admitted; and what a predefined action refuses as it is performed.
    /// </remarks>
    Task VetAsync(
        HarnessConfig config,
        RunnerRunRequest request,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IRunnerRunService"/>
/// <remarks>
/// <para>
/// A predefined runner gets the same isolation, stall bounds, witnesses and reporting every other
/// leg-running command gets, because a procedure that lives in configuration rather than in the tool
/// is still the thing whose green result somebody is going to trust.
/// </para>
/// <para>
/// Two rules decide the order of everything here. Nothing runs until every program the run can start
/// has been vetted, because a file that reaches its fourth step before failing on an undeclared
/// program has already changed the tree. And a failure is genuine until something re-measures it:
/// an entry that matched excuses nothing until its checks pass, since an unconditional excusal hides
/// the regression it was written to explain, on exactly the day that regression appears.
/// </para>
/// </remarks>
public sealed class RunnerRunService(
    PhaseRunner phaseRunner,
    IActionFileParser actionFileParser,
    ActionToolPolicy toolPolicy,
    ActionValuesReader valuesReader,
    ExpectedExceptionMatcher expectedExceptionMatcher,
    RunCheckGate runCheckGate,
    RunSegments runSegments,
    IPredefinedActionRunner predefinedActions,
    InputFingerprint inputFingerprint,
    ProcessSampler processSampler,
    Git.IGitClient gitClient,
    Platform.IHostPlatform platform,
    IFileSystem fileSystem,
    IHarnessOutput output) : IRunnerRunService
{
    private readonly InputFingerprint _inputFingerprint = inputFingerprint;
    private readonly ProcessSampler _processSampler = processSampler;
    private readonly Git.IGitClient _gitClient = gitClient;

    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "run";

    /// <summary>
    /// The type a failure carries when the step that failed named no exception of its own — a step
    /// that merely exited non-zero.
    /// </summary>
    /// <remarks>
    /// Given a name so that an entry can declare it. Left without one, every entry's
    /// <c>exceptionType</c> would be unmatchable against the most common failure a runner produces,
    /// and an author would have to discover that by writing an entry that never fires.
    /// </remarks>
    public const string StepFailureType = "StepFailure";

    /// <summary>
    /// How an exception type is spelled where a child printed one: a dotted name ending in
    /// <c>Exception</c>, which is the form every runtime this tool drives writes it in.
    /// </summary>
    private static readonly Regex ExceptionType = LinearRegex.Compile(@"\b([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*Exception)\b");

    private readonly PhaseRunner _phaseRunner = phaseRunner;
    private readonly IActionFileParser _actionFileParser = actionFileParser;
    private readonly ActionToolPolicy _toolPolicy = toolPolicy;
    private readonly ActionValuesReader _valuesReader = valuesReader;
    private readonly ExpectedExceptionMatcher _expectedExceptionMatcher = expectedExceptionMatcher;
    private readonly RunCheckGate _runCheckGate = runCheckGate;
    private readonly RunSegments _runSegments = runSegments;
    private readonly IPredefinedActionRunner _predefinedActions = predefinedActions;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly Platform.IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;

    /// <inheritdoc/>
    public async Task<RunnerLegResult> RunAsync(
        HarnessConfig config,
        RunnerRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        // Read before the steps, because an action's declared inputs resolve from these and the
        // resolved values have to be the same ones a run line names and the environment carries. Two
        // resolutions of one declaration is how they come to disagree, which is what happened when
        // the refusal knew a name the expansion could not fill in.
        var values = await _valuesReader
            .ReadAsync(request.Layout.RunnerEnvDirectory, request.Layout.RunnerSecretsDirectory, cancellationToken)
            .ConfigureAwait(false);

        var steps = await StepsAsync(config, request, values, cancellationToken).ConfigureAwait(false);

        var scratch = ScratchFor(request, steps.ActionDirectory);

        await RefuseUnstartableAsync(request, steps, values, cancellationToken).ConfigureAwait(false);

        var elapsed = Stopwatch.StartNew();

        // One scope around every step, not one per step: an action of five steps has four gaps
        // between them, and a file changed in a gap is the same moving tree as one changed inside a
        // step. A sampler restarted per step loses a contender that spanned the join.
        //
        // Opened before the run's record of this segment is begun: a span whose inputs cannot be
        // watched runs no step, and a segment begun for it would say an attempt was made.
        var watching = steps.Phases.Any(phase => phase.WatchContention);
        var fingerprinting = steps.Phases.Any(phase => phase.RequireInputsUnmoved);

        if (watching && string.IsNullOrEmpty(request.BuildDirectory))
        {
            // Refused rather than watched-as-nothing. A sample of no directory reports a clean one,
            // which is the "nobody looked read as nothing found" this tool refuses everywhere. It
            // cannot be caught when the file is read: an action file is tracked, and reading it
            // cannot know whether the run that uses it will reach a leg.
            throw new HarnessException(
                HarnessExit.UsageError,
                $"a step of '{request.RunnerName}' asks for watchContention, and this run reaches no "
                + "leg, so there is no build directory to watch. Run it for a leg, or take the key "
                + "off the step.");
        }

        var (guarded, unmeasurable) = fingerprinting
            ? await TrackedAsync(request, cancellationToken).ConfigureAwait(false)
            : ((IReadOnlyList<string>?)null, null);

        await using var guards = await LegGuards
            .OpenAsync(
                _inputFingerprint,
                _processSampler,
                new LegGuardRequest
                {
                    TreeRoot = request.TreeRoot,
                    Inputs = unmeasurable is not null
                        ? LegInputs.Unmeasured(unmeasurable)
                        : LegInputs.Watch(guarded ?? []),
                    Contention = watching
                        ? Build.ContentionRequests.For(
                            config,
                            request.Leg,
                            request.BuildDirectory!,
                            request.TreeRoot,
                            _platform.PlatformKey,
                            request.Beside)
                        : null,
                },
                cancellationToken)
            .ConfigureAwait(false);

        var segment = request.Checks.Count > 0
            ? null
            : _runSegments.Begin(request.RunDirectory, request.RunId, request.Leg, request.SegmentId, DateTimeOffset.UtcNow, cancellationToken);
        var remaining = new HashSet<string>((segment?.Record ?? RunSegmentRecord.Begun(request.RunId)).Remaining(steps.Phases.Select(phase => phase.Name)), StringComparer.OrdinalIgnoreCase);
        var state = new RunState { Leg = request.Leg };

        // Said before the first one starts, naming every step. A parallel run weaves several legs'
        // lines together, so what a leg set out to do is the one thing its output cannot be read
        // backwards to recover.
        Going(request, $"{request.Leg}: starting {ReportText.Counted(steps.Phases.Count, "step")}: "
            + string.Join(", ", steps.Phases.Select(phase => phase.Name)));

        try
        {
            foreach (var phase in steps.Phases)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Ran, whether in this attempt or one it resumes: the step's work began, and the leg's
                // line says so however it ends. A step of several lines is one step.
                state.Ran(phase);

                if (!remaining.Contains(phase.Name))
                {
                    // Already carried to an outcome by an earlier segment. Skipped rather than repeated,
                    // because a suite that aborts near its end otherwise costs its whole duration again.
                    _output.Detail(CommandName, $"{request.Leg}: '{phase.Name}' is already done; skipping it");
                    state.Skipped.Add(phase.Name);
                    continue;
                }

                Going(request, $"{request.Leg}: '{phase.Name}' started");

                var result = await RunPhaseAsync(config, request, phase, values, steps.InputsFor(phase.StepName), steps.DeclaredFor(phase.StepName), steps.Filled, scratch, cancellationToken)
                    .ConfigureAwait(false);

                result = WithDeclaredOutputs(result, phase, scratch);

            // Kept now, not at the end of the run. A later step — here, or on another host after an
            // artifact sync — reads what an earlier one produced, and what it reads has to be there
            // before the run that produced it is over. A step that did not pass persists nothing:
            // carrying evidence from work that failed is the misattribution this tool exists to
            // refuse.
            if (result.Passed)
            {
                PersistOutputs(phase, scratch);
            }
                Record(state, phase, result, values);

                Going(request, $"{request.Leg}: '{phase.Name}' finished "
                    + $"{(result.Passed ? "ok" : "failed")} in {LedgerReport.FormatDuration(result.Duration)}");

                segment?.Completed(phase.Name, state.Outcomes[^1], state.FinishedAt[^1], cancellationToken);

                if (state.Stopped)
                {
                    break;
                }
            }
        }
        finally
        {
            // Whatever the verdict, and whatever stopped the run. What it asked to keep is
            // kept and its working space goes: a failed run's intermediate files are the least
            // useful thing on the machine, and a tree that grew one directory per run on every
            // host is a tree nobody prunes. In a finally because cancellation is the case that
            // would otherwise leave one behind on every host at once.
            RemoveWorkingSpace(scratch);
        }

        Going(request, $"{request.Leg}: finished {state.Outcomes.Count} of {ReportText.Counted(steps.Phases.Count, "step")} in "
            + $"{LedgerReport.FormatDuration(elapsed.Elapsed)}");

        segment?.End(DateTimeOffset.UtcNow, cancellationToken);

        var seen = await guards.CloseAsync(cancellationToken).ConfigureAwait(false);

        // Said as build and test say it. A runner's steps are sampled with the same rules, and what
        // that found beside them was dropped without a word.
        if (seen.Contention is { } contention)
        {
            ContentionWarnings.Write(_output, CommandName, request.Leg, contention, config.Contention);
        }
        var decided = await DecideAsync(request, state, values, PhaseParsers.ForRun(config, request.Runner), config.Worktrees.Root, cancellationToken).ConfigureAwait(false);

        // What the guards saw is folded in the same way every other verb folds it, so a step whose
        // tree moved reports the verdict a test leg would and not a sentence of its own. A fold that
        // changed the verdict drops the failing step's digest with it: something else decided the
        // leg's verdict, and the entry says what did, not what the step printed.
        //
        // Into the outcome as well as the verdict, because the outcome is what a run check reads:
        // RunCheckGate tests Success and ResultCode and nothing else, so a check run whose own tree
        // moved would otherwise confirm an expected failure on the evidence of a run that measured
        // nothing. Carried() a few lines down already updates both; this is the same rule.
        var folded = seen.Decide(request.Leg, [decided.Verdict]);

        decided = folded.Verdict == decided.Verdict.Verdict
            ? decided with { Verdict = folded }
            : decided with
            {
                Verdict = folded,
                Outcome = RunOutcome.Failed(Verdicts.ExitCodeFor(folded.Verdict), folded.Detail),
                Digest = null,
            };
        var union = (segment?.Record ?? RunSegmentRecord.Begun(request.RunId)).Union;

        decided = Carried(decided, state, union);

        var entry = new LegEntry
        {
            Leg = request.Leg,
            Verdict = decided.Verdict.Verdict,
            Detail = decided.Verdict.Detail,
            Named = decided.Verdict.Named,
            Lacks = decided.Verdict.Lacks,
            Mend = decided.Verdict.Mend,
            Duration = elapsed.Elapsed,
            CommandTime = state.CommandTime,
            Emulated = request.Emulated,
            Phases = [.. state.Phases.Select(phase => new PhaseRecord(phase.Phase, phase.Duration, phase.ClockStepped))],
            TimingNotes = [.. state.Phases
                .Where(phase => phase.ClockStepped)
                .Select(phase => $"'{phase.Phase}' spanned a clock step or a host sleep, so its duration is suspect")],

            // Redacted like every other line that leaves a run: a timing pattern matches the phase's
            // own output, and a phase that printed a secret would otherwise have it copied into the
            // ledger and the JSON a script keeps. The phase's name is the step's: configured, never a
            // secret, and redacted by no line that names a step. Read from each phase's timing record each time they are asked for, never
            // gathered here.
            Timings = state.Phases.SelectMany(phase => phase.Timings.Select(timing => new TimingMark(
                phase.Phase,
                values.Redact(timing.Text),
                values.Redact(timing.Value)))),

            // On the leg's own line, so a step this operating system left out is never simply absent.
            SkippedSteps = steps.SkippedSteps,

            // On the leg's own line too: the manual steps that ran, marked so, and every step the run left
            // out, so a plain run is never read as having run the manual work it did not.
            RanSteps = state.RanSteps,
            ManualSteps = [.. steps.ManualSteps.Where(state.RanSteps.Contains)],
            UnselectedSteps = steps.UnselectedSteps,

            // The last step that did not pass, for a leg that did not: one whose failure was excused, or
            // that went on past its failure, is the last only where nothing after it failed.
            LogTail = decided.Verdict.Verdict == LegVerdict.Passed ? [] : PhaseResult.TailOf(state.Phases),
            LogTailEnds = decided.Verdict.Verdict == LegVerdict.Passed ? null : PhaseResult.TailEndOf(state.Phases),
            CutShort = decided.Verdict.Verdict != LegVerdict.Passed && PhaseResult.TailCutShort(state.Phases),
            TailPhase = decided.Verdict.Verdict == LegVerdict.Passed ? null : PhaseResult.TailPhaseOf(state.Phases),

            // What the failing step printed, digested, where the step's own failure is the leg's verdict - as a
            // build's and a test's line carry theirs: an excused failure is the entry's own, and a fold that changed
            // the verdict dropped it with what the verdict rested on.
            Digest = decided.Verdict.Verdict == LegVerdict.Failed ? decided.Digest : null,

            // Named as sync --pull takes them, so a caller brings back what the leg kept without walking the
            // host's tree for it: every attempt of this run, since a resumed run keeps what an earlier one kept.
            KeptOutputs = scratch is null ? [] : KeptOutputs.Under(_fileSystem, request.TreeRoot, scratch.Artifacts),
        };

        return new RunnerLegResult(
            decided.Verdict,
            decided.Outcome,
            entry,
            state.Phases,
            union,
            decided.Entry,
            decided.Gate,
            steps.PerformedActions);
    }

    /// <summary>
    /// What a host running one of a run's legs is given after the command's name, so it runs what
    /// this machine was asked to run rather than a bare runner.
    /// </summary>
    /// <param name="runnerName">The runner, a positional argument rather than an option.</param>
    /// <param name="time">Whether <c>--time</c> was given.</param>
    /// <param name="inputs">What the run was given, each value handed over as it was read, with who gave them (<see cref="CommandLineInputs.GiverArguments"/>).</param>
    /// <param name="manualSteps">What <c>--manual-step</c> named, each handed over by name.</param>
    /// <remarks>
    /// Each option given a value is one word with it (<see cref="ToolCommandLine.Valued"/>), so a value that begins with
    /// <c>-</c> is that value there, never an option. <c>--legs</c> and <c>--json</c> are the dispatch's own; the lock and the staging are this
    /// machine's decisions about its own state. The inputs are not: a leg on another machine running
    /// an input's default where the command line gave a value is a verdict about a run nobody asked
    /// for. Nor are the manual steps: a leg there running the runner's own steps where the command line
    /// named others would report on work nobody asked it to do.
    /// </remarks>
    public static IReadOnlyList<string> RemoteArguments(
        string runnerName,
        bool time,
        InputsGiven inputs,
        IReadOnlyList<string>? manualSteps)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runnerName);
        ArgumentNullException.ThrowIfNull(inputs);

        return
        [
            runnerName,
            .. time ? ["--time"] : Array.Empty<string>(),
            .. CommandLineInputs.Arguments(inputs.Values),

            // Who gave them goes with them: the machine the leg runs on holds an agent's values to more, by its own.
            .. CommandLineInputs.GiverArguments(inputs),
            .. (manualSteps ?? []).SelectMany(step => ToolCommandLine.Valued(StepSelection.Option, step)),
        ];
    }

    /// <summary>
    /// The exception type <paramref name="output"/> names, or <see cref="StepFailureType"/> when it
    /// names none.
    /// </summary>
    /// <remarks>
    /// A step is a child process, not a call, so the only type a failure can carry is one the child
    /// printed. Reading it out of the output is what lets an entry earned against a typed failure
    /// keep matching the day the same failure arrives from a wrapper that only prints it. The first
    /// line naming one says it, read from the step's log a line at a time, each matched in time linear in its length.
    /// </remarks>
    /// <param name="output">The failing step's own output.</param>
    public static string FailureTypeIn(PhaseOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var match = output.Lines().Select(line => ExceptionType.Match(line)).FirstOrDefault(found => found.Success);
        return match is null ? StepFailureType : match.Groups[1].Value;
    }

    /// <summary>
    /// The thrown error the failing step's digest holds, where its log printed a stack: its type, message, stack and
    /// causes, every frame and every cause kept, read by the parsers chosen for the runner's steps - every runtime's
    /// stack form and the matchers the runner reads - through the one owner of a phase's digest, the one read of the
    /// step's log the entry's digest is read by too. Null where the log printed no stack, or could not be read back.
    /// </summary>
    /// <param name="digest">The failing step's digest (<see cref="PhaseDigest.Of"/>); null where nothing was read.</param>
    private static Results.ExceptionRecord? ExceptionIn(ResultDigest? digest)
        => digest?.Failures.FirstOrDefault(failure => failure.Exception is not null)
            ?.Exception;

    /// <summary>
    /// The runner's steps, with every program it can start already vetted.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The runner declares neither steps nor an action; two steps share a name; no step runs on this
    /// leg's operating system; a required input has no value; a step names an input this run gave no
    /// value, or a name nothing supplies; a program is neither declared under <c>tools</c> nor
    /// shipped by the repository; or the leg was not built and what it runs reads the build. Refused
    /// before the first step runs, because the whole point of the check is that none of them did.
    /// </exception>
    private async Task<RunnerSteps> StepsAsync(
        HarnessConfig config,
        RunnerRunRequest request,
        ActionValues values,
        CancellationToken cancellationToken)
    {
        var runner = request.Runner;
        var vetted = await VetStepsAsync(config, request, values, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RunnerPhase> phases;
        IReadOnlyList<string> performed = [];
        IReadOnlyList<string> skipped = [];
        IReadOnlyList<string> unselected = [];
        IReadOnlyList<string> manual = [];
        string? actionDirectory = null;
        IReadOnlyDictionary<string, string> filled = new Dictionary<string, string>(StringComparer.Ordinal);

        if (vetted.File is { } file)
        {
            // Said as the run goes and on the leg's line, so a step left out is never simply absent - a
            // manual one above all, since a plain run that listed nothing would read as having run it.
            foreach (var name in vetted.Unselected)
            {
                Going(request, vetted.Declared!.Steps.Any(step => step.Manual && string.Equals(step.Name, name, StringComparison.Ordinal))
                        ? $"{request.Leg}: skipped manual step '{name}', which this run did not name"
                        : $"{request.Leg}: skipped '{name}', which this run did not select");
            }

            foreach (var step in vetted.Left)
            {
                Going(request, $"{request.Leg}: skipped '{step.Name}', which runs on {string.Join(", ", step.RunOn)} only");
            }

            unselected = vetted.Unselected;
            skipped = [.. vetted.Left.Select(step => step.Name)];
            manual = [.. file.Steps.Where(step => step.Manual).Select(step => step.Name)];

            // Before anything changes the tree, and over the steps this leg runs alone: the one refusal of the steps that
            // waits on the leg's build, so the one that is not asked before the leg waits for its slot.
            RefuseUnbuilt(request, BuildCause.AllOf(runner, file));

            // Performed before the first program starts: one settles what the steps read, the other
            // settles which tree they read it from, and a run that discovered either halfway through
            // would already have written into the wrong one.
            var actions = await _predefinedActions
                .PerformAsync(file, request.TreeRoot, vetted.Inputs.Action, cancellationToken)
                .ConfigureAwait(false);

            Clean(request);

            performed = actions.Performed;
            actionDirectory = file.DirectoryName;
            phases = [.. file.ToPhases()];
            filled = actions.Environment;
        }
        else
        {
            RefuseUnbuilt(request, BuildCause.AllOf(runner, action: null));

            Clean(request);
            phases = runner.Phases;
        }

        if (phases.Count == 0 && performed.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Runner '{request.RunnerName}' declares no phases and no action, so there is nothing "
                + "to run and nothing to report a verdict on.");
        }

        RefuseRepeatedNames(request.RunnerName, phases.Select(phase => phase.Name));

        foreach (var name in performed)
        {
            _output.Detail(CommandName, $"{request.Leg}: performed '{name}'");
        }

        return new RunnerSteps(phases, performed, vetted.Inputs.Action, actionDirectory)
        {
            Filled = filled,
            SkippedSteps = skipped,
            UnselectedSteps = unselected,
            ManualSteps = manual,
            StepInputs = vetted.Inputs.Steps,
            File = vetted.File,
        };
    }

    /// <inheritdoc/>
    public async Task VetAsync(HarnessConfig config, RunnerRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        var values = await _valuesReader
            .ReadAsync(request.Layout.RunnerEnvDirectory, request.Layout.RunnerSecretsDirectory, cancellationToken)
            .ConfigureAwait(false);

        var vetted = await VetStepsAsync(config, request, values, cancellationToken).ConfigureAwait(false);

        // The steps as they would start, with nothing performed: what a predefined action performs sets what they read in
        // their environment, and never what they start, with what, or from where.
        var steps = vetted.File is { } file
            ? new RunnerSteps([.. file.ToPhases()], [], vetted.Inputs.Action, file.DirectoryName) { StepInputs = vetted.Inputs.Steps, File = file }
            : new RunnerSteps(request.Runner.Phases, [], vetted.Inputs.Action, ActionDirectory: null);

        await RefuseUnstartableAsync(request, steps, values, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The steps a run of <paramref name="request"/>'s runner runs on its leg, with everything refused of them that is known
    /// before the leg's build and before anything is performed or written: the steps this run selects and this leg's system
    /// runs, every input given its value and held to what it declares, every name a line holds given something to fill it
    /// in, and every program a line starts allowed to run.
    /// </summary>
    /// <remarks>
    /// The first part of the checks a run makes as it starts, and the whole of those <see cref="VetAsync"/> makes of the
    /// steps before a leg waits for its slot - one sequence, so the two refuse alike and in the same order. It says
    /// nothing: a step left out is said by the run that leaves it out.
    /// </remarks>
    private async Task<VettedSteps> VetStepsAsync(
        HarnessConfig config,
        RunnerRunRequest request,
        ActionValues values,
        CancellationToken cancellationToken)
    {
        var runner = request.Runner;

        if (runner.Action is not { Length: > 0 } action)
        {
            CommandLineInputs.RequireDeclared(request.RunnerName, file: null, request.Inputs);

            // Refused as 'run' refuses it before anything starts, and here as well, so no leg runs the
            // runner's phases while the command line said to run a step of an action it does not have.
            if (request.ManualSteps.Count > 0)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"Runner '{request.RunnerName}' runs phases of its own, and only an action's steps can be manual, "
                    + $"so {StepSelection.Option} names nothing it could run.");
            }

            return new VettedSteps(Declared: null, File: null, Unselected: [], Left: [], ResolvedInputs.None);
        }

        // As the commit the tree's HEAD named as a leg tool's call began, before its check, holds it - its copy in the run's own
        // place - where a leg tool's run runs it in the tree (RunnerRunRequest.Committed).
        var declared = await _actionFileParser
            .LoadAsync(ActionsAt.Of(request.Layout.RunnerActionsDirectory, request.Committed), action, cancellationToken)
            .ConfigureAwait(false);

        // The steps this run runs, chosen first: every step that is not manual, the runner's own
        // steps, or the manual steps the command line named, each with what it needs. Everything
        // after this reads only those, as everything after the next line reads only the steps
        // this leg's operating system runs.
        var chosen = StepSelection.For(runner, request.ManualSteps).Apply(request.RunnerName, declared);

        // 'run' refuses these before anything starts; refused here as well, so a value given for
        // an input no step this run runs reads cannot reach a leg as though it had been used.
        CommandLineInputs.RequireRead(request.RunnerName, chosen, request.Inputs);

        // The steps this leg's operating system runs, taken before anything else reads the file:
        // the policy vets, the names are demanded and the phases are made from what will run, so
        // a step for another system never refuses this leg over a program it never starts.
        var (file, left) = OnThisLeg(chosen.File, request);

        // The file's lines judged again on their words as they will run, by the judgment the file was read with: the runner's
        // own env reaches every step - one of its variables that hands code makes every line's program read its words as
        // code, as a step's own env does where the file is read - and this machine's .env, as it stands as this leg starts,
        // which may have moved since the run's legs were placed, fills the names a line holds, so a program word its value
        // makes python is python.
        ActionFileParser.RefuseHandedKinds(file, new ActionLineValues(runner.Env, values.Supplied), _platform.PlatformKey);

        // Refused before anything starts by 'run'; refused here as well, as a leg that runs no step is.
        if (request.Identity?.Os is { } os)
        {
            chosen.RequireANamedStepOn(request.RunnerName, [(request.Leg, os)]);
        }

        // Two steps of one name that both run on this leg are refused where the phases are counted;
        // asked here as well, before anything keys the steps by their names, so that the refusal
        // naming them is what the run ends with.
        RefuseRepeatedNames(request.RunnerName, file.Steps.Select(step => step.Name));

        // 'run' refuses both of these before any leg is admitted - before any is placed, by its own machine's values,
        // for a leg it runs, and again before the leg waits for its slot; for a leg a WSL distribution runs, by the
        // distribution's, asked of it before the leg waits; and on an ssh host by the host's, before the host admits it -
        // and refused here as well, as the last line of defence, by the values of the machine this leg runs on.
        var given = ActionInputs.Resolve(file, request.Inputs, values.Supplied, values.SecretNames);
        var (resolved, unheld) = await HeldAsync(given, request.TreeRoot, cancellationToken).ConfigureAwait(false);

        ActionInputs.Require(file.Path, request.Layout.RunnerEnvDirectory, resolved.Missing, [.. resolved.Refused, .. unheld], values.Redact, request.Inputs);

        // What each step's lines can have filled in, and so what every check below judges them
        // by: the one set the expansion fills them from.
        IReadOnlyDictionary<string, string> SuppliedTo(ActionStep step) => ActionInputs.SuppliedTo(values, resolved, step);

        var scratch = ScratchFor(request, file.DirectoryName);

        // Before the tool policy and before RefuseUnknownNames, for the reasons it gives.
        ActionInputs.RefuseUnvalued(file, step => SuppliedTo(step).Keys, values, request.Layout.RunnerEnvDirectory, request.NamedOnCommandLine, request.Inputs);

        // The file's rule for where a step runs, asked of the directory its values fill in - before the tool policy judges
        // a program from there, and before anything starts in it.
        foreach (var step in file.Steps)
        {
            if (step.FilledDirectoryProblem(SuppliedTo(step), request.RunnerName) is { } problem)
            {
                throw new HarnessException(HarnessExit.ConfigInvalid, problem);
            }
        }

        // Before anything starts, and over the whole file rather than step by step: a file whose
        // last step names an undeclared program is refused with its first step not yet run. Each
        // line is judged by what it will start and where from, worked out exactly as the run
        // works them out: read as written, a directory an input names could put a program
        // outside the repository while the text still read as inside it.
        _toolPolicy.Enforce(
            file,
            config,
            request.TreeRoot,
            (step, command) => Started(
                request,
                command.Program,
                step.WorkingPath(file.DirectoryName),
                PathsFor(request, scratch, step.Name),
                SuppliedTo(step),
                step.Name),
            values.Redact);

        // The names the expansion will actually have, not a subset of them. Handed the declared
        // inputs alone this refused a run line naming a runner value directory's own value — the
        // same check-against-a-different-set defect as before, inverted. Each step's own inputs
        // are its alone: a run line naming another step's is refused as naming nothing.
        RefuseUnknownNames(file, step => SuppliedTo(step).Keys, request.Identity);

        return new VettedSteps(declared, file, chosen.Unselected, left, resolved);
    }

    /// <summary>
    /// <paramref name="resolved"/> with each <see cref="InputKind.Commit"/>'s value - each item of a list of them - the full
    /// id of the one commit of the tree at <paramref name="root"/> it names (<see cref="InputCommits.HeldAsync"/>, the one
    /// resolution of every commit an input names), which the steps' words, their environment and the run's record all hold;
    /// and each value that names what that tree does not hold, as a refusal says it: a commit none or more than one of whose
    /// ids it begins, and a <see cref="InputKind.Path"/> that declares <see cref="ActionInput.Exists"/> - or an item of a
    /// list of them - that names no file or directory there. Asked on the machine the steps run on, of the tree they run in,
    /// whoever gave the value: a value the run was given reaches every leg as the full id the run resolved once
    /// (<see cref="InputCommits.GivenAsync"/>), which this tree holds or refuses, never as a start it could read otherwise.
    /// </summary>
    private async Task<(ResolvedInputs Held, IReadOnlyList<string> Unheld)> HeldAsync(ResolvedInputs resolved, string root, CancellationToken cancellationToken)
    {
        var unheld = new List<string>();
        Dictionary<string, string>? action = null;
        var steps = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        foreach (var taken in resolved.Taken)
        {
            var (input, value, step) = taken;
            var named = taken.Named;

            if (input.FormKind == InputKind.Commit)
            {
                var (full, refused) = await InputCommits.HeldAsync(_gitClient, root, input, value, named, cancellationToken).ConfigureAwait(false);

                unheld.AddRange(refused);

                if (full is not null)
                {
                    // Each copied once, the first time one of its values is filled.
                    var own = step is null
                        ? (action ??= new(resolved.Action, StringComparer.Ordinal))
                        : steps.TryGetValue(step, out var copied) ? copied : (steps[step] = new(resolved.Steps[step], StringComparer.Ordinal));

                    own[input.Name] = full;
                }
            }

            if (input.Exists)
            {
                foreach (var path in input.PathsIn(value))
                {
                    var whole = ActionInput.Absolute(root, path);

                    if (!_fileSystem.IsFileOrRaise(whole) && !_fileSystem.IsDirectoryOrRaise(whole))
                    {
                        unheld.Add($"{named} names '{path}', which the tree at '{root}' does not hold, and it declares that it exists");
                    }
                }
            }
        }

        if (action is null && steps.Count == 0)
        {
            return (resolved, unheld);
        }

        var held = new Dictionary<string, IReadOnlyDictionary<string, string>>(resolved.Steps, StringComparer.Ordinal);

        foreach (var (step, own) in steps)
        {
            held[step] = own;
        }

        return (resolved with { Action = action ?? resolved.Action, Steps = held }, unheld);
    }

    /// <summary>
    /// Refuses a step that cannot start as it would start - its action's working space or kept output not ignored by git
    /// in the leg's tree, or a step that names no program, starts nothing once its names are filled in, names something
    /// this leg has nothing for, or puts a secret in its argument list - over every step, before the first one starts:
    /// asked as the run starts, and by <see cref="VetAsync"/> before the leg waits for its slot.
    /// </summary>
    private async Task RefuseUnstartableAsync(RunnerRunRequest request, RunnerSteps steps, ActionValues values, CancellationToken cancellationToken)
    {
        if (steps.ActionDirectory is { Length: > 0 } action)
        {
            await RefuseUnignoredScratchAsync(request, action, cancellationToken).ConfigureAwait(false);
        }

        Refuse(request, steps, values, ScratchFor(request, steps.ActionDirectory));
        RefuseMixed(request, steps, values, ScratchFor(request, steps.ActionDirectory));
    }

    /// <summary>
    /// Refuses a step that runs this tool's own command beside a program that builds or runs tests, over every step, before
    /// the first one starts: this tool takes its own slots and is never run in one, and the other holds one of its machine's
    /// process slots for its run (<see cref="HeavyCommands"/>), so the two are run as steps of their own.
    /// </summary>
    /// <exception cref="HarnessException">A step runs both.</exception>
    private void RefuseMixed(RunnerRunRequest request, RunnerSteps steps, ActionValues values, ActionScratch? scratch)
    {
        foreach (var phase in steps.Phases)
        {
            var (program, arguments, working, variables, host) = Starting(
                request,
                phase,
                PathsFor(request, scratch, phase.StepName),
                ActionInputs.Supplied(values, steps.InputsFor(phase.StepName)),
                steps.DeclaredFor(phase.StepName),
                steps.Filled);

            if (HeavyCommands.Read([program, .. arguments], Place(request, working, EnvironmentFor(request, values, host, variables), variables)).Mixed is { } mixed)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"Step '{phase.Name}' of runner '{request.RunnerName}' {values.Redact(mixed)}: run each as a step of its own.");
            }
        }
    }

    /// <summary>
    /// Where a step starts, read as <see cref="HeavyCommands"/> reads a command: in <paramref name="working"/>, in the leg's
    /// tree, with <paramref name="environment"/>, and <paramref name="variables"/> assigned it (<see cref="CommandPlace.Assigned"/>)
    /// - what <see cref="Starting"/> answers the step starts with, its runner's env, what its action's predefined steps fill
    /// and its own, as it is handed them: the one reading of them, so the check before the first step and the start's slot
    /// read what the step starts with.
    /// </summary>
    private CommandPlace Place(
        RunnerRunRequest request,
        string working,
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyList<KeyValuePair<string, string>> variables)
        => new(
            working,
            request.TreeRoot,
            _platform.PlatformKey,
            _fileSystem,
            name => environment.GetValueOrDefault(name),
            () => environment,
            PhaseEnvironment.Layered(variables))
        {
            AccountHome = _platform.AccountHome,
        };

    /// <summary>What <see cref="VetStepsAsync"/> found of a runner's steps on one leg.</summary>
    /// <param name="Declared">The action file as read, every step in it; <see langword="null"/> for a runner of phases.</param>
    /// <param name="File">The steps this run selects and this leg's system runs; <see langword="null"/> for a runner of phases.</param>
    /// <param name="Unselected">The steps this run did not select, by name, in declared order.</param>
    /// <param name="Left">The selected steps this leg's system does not run, in declared order.</param>
    /// <param name="Inputs">The action's inputs and each step's own, given their values.</param>
    private sealed record VettedSteps(
        ActionFile? Declared,
        ActionFile? File,
        IReadOnlyList<string> Unselected,
        IReadOnlyList<ActionStep> Left,
        ResolvedInputs Inputs);

    /// <summary>
    /// Refuses <paramref name="names"/> where two of them are one step's name, or are kept as one log
    /// (<see cref="PhaseLogs.NameFor"/>).
    /// </summary>
    /// <param name="runnerName">The runner, as the refusal names it.</param>
    /// <param name="names">The names of the steps one leg runs.</param>
    /// <exception cref="HarnessException">A name is given more than once, or two names are one file's.</exception>
    private static void RefuseRepeatedNames(string runnerName, IEnumerable<string> names)
    {
        var given = names.ToList();
        var repeated = given
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        if (repeated.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Runner '{runnerName}' names step(s) {string.Join(", ", repeated)} more than "
                + "once. Two steps sharing a name write one log, and a resumed run cannot tell which "
                + "of them it already did.");
        }

        var sharing = given
            .GroupBy(PhaseLogs.NameFor, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => $"{ReportText.Listed(group.Select(name => $"'{name}'"), "and")} as '{group.Key}.log'")
            .ToList();

        if (sharing.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Runner '{runnerName}' names steps that would keep one log between them: {string.Join("; ", sharing)}. "
                + "A character a file name cannot carry is kept as '-', and a file's name is told apart whatever its case, "
                + "so each would write the other's log over, and what one printed be read as the other's. Rename one.");
        }
    }

    /// <summary>
    /// <paramref name="file"/> with only the steps this leg's operating system runs, and the steps it
    /// leaves out, in the order they are declared.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A step names <c>runOn</c>, and this run reaches no leg whose operating system could choose; or
    /// no step runs on this leg's. <c>run</c> refuses the second before anything starts, and it is
    /// refused here as well, so no leg reaches a verdict having run nothing.
    /// </exception>
    private static (ActionFile File, IReadOnlyList<ActionStep> Skipped) OnThisLeg(ActionFile file, RunnerRunRequest request)
    {
        if (file.Steps.All(step => step.RunOn.Count == 0))
        {
            return (file, []);
        }

        var os = request.Identity?.Os ?? throw new HarnessException(
            HarnessExit.UsageError,
            $"A step of runner '{request.RunnerName}' names runOn, and this run reaches no leg, so there is no "
            + "operating system to choose its steps by.");

        file.RequireAStepOn(request.RunnerName, [(request.Leg, os)]);

        var runs = file.StepsOn(os);

        return runs.Count == file.Steps.Count
            ? (file, [])
            : (file with { Steps = runs }, [.. file.Steps.Where(step => !step.RunsOn(os))]);
    }

    /// <summary>
    /// Refuses a step naming something nothing can fill in, over the whole file and before its
    /// first program starts.
    /// </summary>
    /// <param name="file">The steps this leg runs.</param>
    /// <param name="fillable">
    /// The names this run can supply a step beyond the built-in vocabulary: the runner's <c>.env</c>
    /// values, the action's declared inputs and the step's own, already resolved, so the check refuses
    /// exactly what the expansion would not fill in.
    /// </param>
    /// <param name="identity">Which leg the steps run for, whose distributions a step may name; <see langword="null"/> where the run reaches no leg.</param>
    /// <exception cref="HarnessException">A step names a placeholder nothing supplies.</exception>
    /// <remarks>
    /// Over the whole file and before the first program starts, so a file whose last step names
    /// something nothing can fill in is refused with its first step not yet run.
    /// <para>
    /// A name nothing supplies is refused rather than passed through. Passed through it reaches the
    /// program as the literal text it was written as and the step exits zero having done something
    /// nobody asked for: a consumer measured a run line naming <c>{greeting}</c> arriving as those
    /// nine characters, with the leg reporting passed. <c>${HOME}</c> is another expander's syntax
    /// and is never touched, and a brace meant literally is written <c>{{</c>.
    /// </para>
    /// </remarks>
    private static void RefuseUnknownNames(ActionFile file, Func<ActionStep, IEnumerable<string>> fillable, LegIdentity? identity)
    {
        foreach (var step in file.Steps)
        {
            var declared = fillable(step).ToList();
            var unvalued = ActionInputs.Unvalued(file, step, declared);

            foreach (var (text, setting) in step.Written)
            {
                LegPathNames.RefuseUnknown(text, setting, extra: declared, unvalued: unvalued);

                // A distribution the leg has nothing for - {distribution} on a leg in no WSL distribution, an item not
                // declared or not read - is refused here too, over the whole file, rather than at the step that names it.
                if (identity is not null)
                {
                    LegPathNames.RefuseAbsentDistributions(text, setting, identity);
                }
            }
        }
    }

    /// <summary>
    /// The tracked files a guarded run watches, and why they could not be listed when they could
    /// not.
    /// </summary>
    /// <param name="request">The run, carrying the tree.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    private async Task<(IReadOnlyList<string>? Inputs, string? Unmeasurable)> TrackedAsync(
        RunnerRunRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var tracked = await _gitClient
                .ListTrackedFilesAsync(_fileSystem, request.TreeRoot, why => _output.Warn(CommandName, $"{request.Leg}: {ReportText.Sentence(why)}"), cancellationToken)
                .ConfigureAwait(false);

            // Said rather than passed over: a step asked for its inputs to be held still, and a guard with
            // nothing to watch is off. A copy a sync made was exactly such a tree, until each sync staged
            // what it carried.
            if (tracked.Count == 0)
            {
                _output.Warn(
                    CommandName,
                    $"{request.Leg}: git tracks no file in '{request.TreeRoot}', so requireInputsUnmoved watches "
                    + "nothing: nothing here can say the tree held still. A host's copy has what each sync "
                    + "carries staged by that sync.");
            }

            return (tracked, null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Unmeasured rather than clean: a step asked for its inputs to be held still, and
            // nothing here can say whether they were.
            return ([], $"the files git tracks in '{request.TreeRoot}' could not be listed: {ex.Message}");
        }
    }

    /// <summary>Runs one step, with the runner's bounds and the values it reads.</summary>
    private async Task<PhaseResult> RunPhaseAsync(
        HarnessConfig config,
        RunnerRunRequest request,
        RunnerPhase phase,
        ActionValues values,
        IReadOnlyDictionary<string, string> inputs,
        IReadOnlyDictionary<string, ActionInput> declared,
        IReadOnlyDictionary<string, string> filled,
        ActionScratch? scratch,
        CancellationToken cancellationToken)
    {
        var paths = PathsFor(request, scratch, phase.StepName);

        // Created before the step runs, not lazily by whatever the step happens to do. A program
        // told to write into a directory that is not there fails in its own words, which is a worse
        // message than the one this would have given. Made from the tree's root down through no link
        // (UnfollowedFiles): an earlier step writes the run's build directory, and the tool makes
        // this one outside every isolation, so a link put where it goes fails the leg, nothing made.
        if (paths.StepBuild is { } stepBuild)
        {
            if (UnfollowedFiles.LinkOnTheWay(_fileSystem, request.TreeRoot, stepBuild, itself: true) is { } link)
            {
                // The leg's own work, in the code the one owner of a failure in a leg's place gives it.
                throw KnownCauses.InALegsPlace(
                    new LinkOnTheWayException(link, stepBuild),
                    _ => $"'{phase.Name}' was not run: its own directory '{stepBuild}' is reached through the link '{link}', which the tool "
                        + "never follows in a place an isolated process writes, so nothing was made through it; an earlier step put the link "
                        + "there - write each step's work in its own {stepBuild}");
            }

            UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, stepBuild);
        }

        var (program, arguments, working, variables, host) = Starting(request, phase, paths, ActionInputs.Supplied(values, inputs), declared, filled);
        var environment = EnvironmentFor(request, values, host, variables);

        var records = new LegRecords(request.RunDirectory, request.Leg);
        var kept = LegRecords.OfChecks(request.Checks);

        var result = await _phaseRunner
            .RunAsync(
                new PhaseRequest
                {
                    Leg = records.Named(kept),
                    Phase = phase.Name,
                    FileName = program,
                    Arguments = arguments,
                    LogFile = PhaseLogs.In(records.Under(kept), PhaseLogs.NameFor(phase.Name)),
                    WorkingDirectory = working,
                    Environment = environment,
                    ProgramDirectories = request.ProgramDirectories,
                    SuccessPattern = phase.SuccessPattern,
                    Reads = PhaseParsers.ForRun(config, request.Runner),

                    // A step whose program builds or runs tests holds one of its machine's process slots for its run, as a
                    // phase of the leg's build does.
                    ProcessSlot = HeavyCommands.SlotOf([program, .. arguments], Place(request, working, environment, variables), phase.Name, request.AdmitUnit),

                    // The step's own bound, else the runner's, else the repository's. A stall bound
                    // rather than a budget: output cadence stays stable even when duration does not.
                    StallSeconds = phase.StallSeconds ?? request.Runner.StallSeconds ?? config.Defaults.StallSeconds,
                    TimingPatterns = request.Time ? config.RunTimingRegex : [],
                    ClockStepToleranceMilliseconds = config.Defaults.ClockStepToleranceMilliseconds,

                    // Masked as each line arrives, not once the phase has finished. The verbose echo
                    // reaches the terminal while the child is still writing, so a secret a step
                    // prints would be in front of the reader long before a finished log could be
                    // rewritten. And a line too long to keep whole is cut where the values say no
                    // secret is parted.
                    Mask = values,
                },
                cancellationToken)
            .ConfigureAwait(false);

        return result;
    }

    /// <summary>
    /// The environment a step runs with: the host's own, with <paramref name="host"/> over it - what its host's env declares,
    /// as the step is handed it - the values it reads and the secrets among them over that, then <paramref name="variables"/>
    /// over the top - the runner's own environment, the variables its action's predefined steps fill and the step's own, in
    /// that order, as the step is handed them (<see cref="Starting"/>).
    /// </summary>
    /// <remarks>
    /// <see cref="ActionValues.RevealSecrets"/> is called here and in no other place. This is the
    /// one caller that needs the real values, because a child handed a masked credential fails
    /// later and somewhere else, where the failure says nothing about what was wrong.
    /// </remarks>
    private static IReadOnlyDictionary<string, string?> EnvironmentFor(
        RunnerRunRequest request,
        ActionValues values,
        IReadOnlyList<KeyValuePair<string, string>> host,
        IReadOnlyList<KeyValuePair<string, string>> variables)
        => PhaseEnvironment.Layered(request.LegEnvironment.Whole, host, values.Values, values.RevealSecrets(), variables);

    /// <summary>Records what one step did, and whether the run goes on.</summary>
    private void Record(RunState state, RunnerPhase phase, PhaseResult result, ActionValues values)
    {
        var finishedAt = DateTimeOffset.UtcNow;
        var startedAt = finishedAt - result.Duration;
        var verdict = result.Verdict();

        state.Phases.Add(result);
        state.CommandTime += result.Duration;
        state.FinishedAt.Add(finishedAt);

        // The edges of this step's own window, and the step's lines between them. A run check counts
        // steps inside this window and nowhere else: a once-per-run sample says nothing about what
        // the machine was doing while the unit that failed was running, and was measured excusing
        // and charging the same failure on the same day.
        state.Lines.Add(new RunOutputLine(startedAt, phase.Name, RunOutputKind.Start, $"{phase.Name} started"));

        foreach (var line in result.LastLines)
        {
            // The runner does not stamp a child's lines one by one, so they carry the step's own end
            // time. Only the two edges decide the window; these are here so a reader of the window
            // sees how the step ended inside it. Its last lines and no more: kept for every step of
            // the run, the whole of what each printed would be the whole run's output held at once,
            // and that is in each step's log.
            state.Lines.Add(new RunOutputLine(finishedAt, phase.Name, RunOutputKind.Output, values.Redact(line)));
        }

        state.Lines.Add(new RunOutputLine(
            finishedAt,
            phase.Name,
            RunOutputKind.Verdict,
            $"{phase.Name} {Verdicts.Display(verdict.Verdict)}"));

        state.Steps.Add(new RunStep(finishedAt, result.Duration, phase.Name));

        if (result.Passed)
        {
            state.Outcomes.Add(RunOutcome.Ok($"'{phase.Name}' passed"));
            return;
        }

        var detail = values.Redact(verdict.Detail);
        state.Outcomes.Add(RunOutcome.Failed(Verdicts.ExitCodeFor(verdict.Verdict), detail));

        if (phase.ContinueOnError)
        {
            // Recorded and passed over, which is what the step asked for. Reported all the same: a
            // failure nobody is told about is a failure nobody fixes.
            _output.Warn(CommandName, $"{state.Leg}: {ReportText.Clause(detail)}; the runner declared continueOnError, so the run goes on.");
            state.PassedOver.Add(detail);
            return;
        }

        // Its output as its log keeps it, masked as each line was kept: read from there by whatever looks
        // for an exception in it, never held; the directory it ran in, which a relative path it printed is read from; and
        // how its program ended, which its digest is read knowing.
        state.Failure = new FailedStep(phase.Name, verdict, result.Output, result.WorkingDirectory, result.ProgramExit);
        state.Stopped = true;
    }

    /// <summary>
    /// What this run's passing steps printed, in the order they ran, with every secret masked.
    /// </summary>
    /// <remarks>
    /// Carried on the outcome so a run check can be satisfied by a marker a step emits, which is
    /// what an author asking for one plainly means. Masked as each step's lines were kept, by the
    /// values this run masks with, rather than where it is compared: the outcome reaches a ledger
    /// and a report, and a value that escaped once has escaped. Read from the steps' logs a line at
    /// a time, never held: what a run's steps print together can be larger than any text could be.
    /// <para>
    /// Only what passed. A step that failed and was passed over under <c>continueOnError</c> still
    /// printed, and a run check confirming an excused failure would otherwise be satisfiable by
    /// something a dying step said on its way out — which is the opposite of the evidence an
    /// excusal is supposed to rest on.
    /// </para>
    /// </remarks>
    /// <param name="state">The run so far.</param>
    private static PhaseOutput StepOutput(RunState state)
        => PhaseOutput.Joined(state.Phases.Where(phase => phase.Passed).Select(phase => phase.Output));

    /// <summary>
    /// The verdict and the outcome the leg reached, an expected exception applied only where its
    /// checks confirmed it.
    /// </summary>
    /// <param name="request">The run.</param>
    /// <param name="state">The run so far.</param>
    /// <param name="values">What the run's lines are masked by.</param>
    /// <param name="parsers">The parsers a failing step's output is digested by.</param>
    /// <param name="worktreesRoot">The configured worktrees root, which with the rest of the tool's own state the digest's placing never reads a declaration from.</param>
    /// <param name="cancellationToken">Stops the run checks.</param>
    private async Task<Decision> DecideAsync(
        RunnerRunRequest request,
        RunState state,
        ActionValues values,
        IReadOnlyList<IResultParser> parsers,
        string worktreesRoot,
        CancellationToken cancellationToken)
    {
        if (state.Failure is not { } failed)
        {
            var detail = state.PassedOver.Count == 0
                ? string.Empty
                : $"{ReportText.Counted(state.PassedOver.Count, "step")} failed and were passed over: {ReportText.Apart(state.PassedOver)}";

            return new Decision(
                ReachedVerdict.Of(LegVerdict.Passed, detail),
                RunOutcome.Ok(
                    detail.Length > 0 ? detail : $"{ReportText.Counted(state.Phases.Count, "step")} passed",
                    StepOutput(state)),
                null,
                null);
        }

        // The failing step's own output digested once, through the one owner of a phase's digest: the thrown error the
        // entry is matched against is read from it, and where the step's own failure is the leg's verdict the leg's
        // entry carries it, as a build's and a test's carry theirs - its places read from the directory the step ran in,
        // as theirs are from where their tools ran.
        var digest = PhaseDigest.Of(failed.Output, failed.Exit, parsers, new DigestTree(request.TreeRoot, failed.WorkingDirectory, _fileSystem, worktreesRoot));

        var genuine = new Decision(
            failed.Verdict with { Detail = values.Redact(failed.Verdict.Detail) },
            RunOutcome.Failed(Verdicts.ExitCodeFor(failed.Verdict.Verdict), values.Redact(failed.Verdict.Detail)),
            null,
            null,
            digest);

        var scope = RunnerScope.From(request.RunnerName, request.Runner, request.ResolvedLegs);

        // The thrown error as the log printed it, where it printed a stack: its type, message, whole stack and causes,
        // the record an entry is matched against - and the type name a first *Exception line gave, where it did not.
        var thrown = ExceptionIn(digest);
        var entry = _expectedExceptionMatcher.Find(
            scope,
            request.Leg,
            new RunFailure(thrown?.Type ?? FailureTypeIn(failed.Output), values.Redact(failed.Verdict.Detail), failed.Output, thrown));

        if (entry is null)
        {
            return genuine;
        }

        // The failing step's own execution window, never a once-per-run sample, and the steps
        // recorded inside it. A window that could not be established excuses nothing: an unfinished
        // window is the absence of evidence, and it is honoured as ABSENT.
        var window = FailureWindow.Extract(state.Lines, failed.Phase);

        var gate = await _runCheckGate
            .ConfirmAsync(
                scope,
                entry,
                window,
                state.Steps,
                request.InvokeRunner ?? Unwired,
                cancellationToken)
            .ConfigureAwait(false);

        if (!gate.Confirmed)
        {
            // The entry and the gate are both reported although neither changed the verdict. An
            // unconfirmed excusal that left no trace is indistinguishable from no entry at all, and
            // the author who wrote it would never learn that what it claims stopped being true.
            return genuine with { Entry = entry, Gate = gate };
        }

        var declared = RunOutcome.From(entry);

        return new Decision(
            ReachedVerdict.Of(
                declared.Success ? LegVerdict.Passed : LegVerdict.Failed,
                values.Redact(declared.Message)),
            declared with { Message = values.Redact(declared.Message) },
            entry,
            gate);
    }

    /// <summary>
    /// The decision with what earlier segments already measured folded in.
    /// </summary>
    /// <remarks>
    /// A resumed run reports the union, not the invocation. The steps this attempt skipped are
    /// steps an earlier attempt carried to an outcome, and a resumed run that reported only its own
    /// green steps would report the whole suite green on the strength of the third of it that
    /// happened to run last. Only skipped steps are folded in: a step this attempt ran has a verdict
    /// of its own here, entry and gate included, and that verdict is the later measurement.
    /// </remarks>
    private static Decision Carried(
        Decision decided,
        RunState state,
        IReadOnlyDictionary<string, RunOutcome> union)
    {
        if (decided.Verdict.Verdict != LegVerdict.Passed || state.Skipped.Count == 0)
        {
            return decided;
        }

        var failed = state.Skipped
            .Where(unit => union.TryGetValue(unit, out var outcome) && !outcome.Success)
            .ToList();

        if (failed.Count == 0)
        {
            return decided;
        }

        var detail = $"{ReportText.Counted(failed.Count, "step")} failed in an earlier segment of this run: {string.Join(", ", failed)}";

        return decided with
        {
            Verdict = ReachedVerdict.Of(LegVerdict.Failed, detail),
            Outcome = RunOutcome.Failed(HarnessExit.CommandFailed, detail),
        };
    }

    /// <summary>
    /// What a check does when nothing wired the re-entry: it cannot be run, so it cannot confirm,
    /// so the failure it would have excused stays genuine.
    /// </summary>
    private static Task<RunOutcome> Unwired(RunCheckCall check, CancellationToken cancellationToken)
        => throw new HarnessException(
            HarnessExit.Refused,
            $"nothing here can invoke predefined runner '{check.Runner}', so this check confirms nothing");

    /// <summary>
    /// Refuses every step that cannot be run, before the first one starts.
    /// </summary>
    /// <remarks>
    /// Checked over the whole runner rather than step by step, for the reason the tool policy is: a
    /// run that reaches its fourth step and then refuses has already changed the tree, and what it
    /// did has to be understood before it can be repeated. So each step is worked out exactly as it
    /// will start, arguments and all: a name this leg has nothing for - <c>{product}</c> on a leg
    /// without exactly one - was refused only when its own step began, after the ones before it ran.
    /// </remarks>
    /// <exception cref="HarnessException">
    /// A step names no program, starts nothing once its names are filled in, names something this
    /// leg has nothing for, or puts a secret in its argument list. The argument list reaches the log
    /// header, the machine's process table and every error that quotes the command; a secret leaks
    /// by being convenient, and the leak that costs a credential is a failed command echoing what it
    /// was asked to run.
    /// </exception>
    private void Refuse(RunnerRunRequest request, RunnerSteps steps, ActionValues values, ActionScratch? scratch)
    {
        foreach (var phase in steps.Phases)
        {
            if (phase.Command.Count == 0)
            {
                throw new HarnessException(
                    HarnessExit.ConfigInvalid,
                    $"Step '{phase.Name}' of runner '{request.RunnerName}' names no program.");
            }

            var (program, arguments, _, _, _) = Starting(
                request,
                phase,
                PathsFor(request, scratch, phase.StepName),
                ActionInputs.Supplied(values, steps.InputsFor(phase.StepName)),
                steps.DeclaredFor(phase.StepName),
                steps.Filled);

            // A program filled in to nothing - an empty value in the runner's .env - starts nothing,
            // and is refused before the first step rather than reaching the start as a program with
            // no name, which read as a defect in this tool.
            if (string.IsNullOrWhiteSpace(program))
            {
                throw new HarnessException(
                    HarnessExit.ConfigInvalid,
                    $"Step '{phase.Name}' of runner '{request.RunnerName}' starts nothing once its names are filled in.");
            }

            // Judged as it will start rather than as written: a secret a name fills in - a value
            // given with --input, or held in the runner's .env too - reaches the argument list all
            // the same.
            if (values.HoldsASecret([program, .. arguments]))
            {
                // Deliberately without quoting the argument: a refusal that named the value would
                // be the leak it exists to prevent.
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"Step '{phase.Name}' of runner '{request.RunnerName}' puts a secret in its "
                    + "argument list, where the log header, the process table and any error quoting "
                    + "the command would all carry it. Hand it over through the environment instead.");
            }
        }
    }

    /// <summary>
    /// Refuses a run on a leg this run did not build first, where what it runs reads the build.
    /// </summary>
    /// <param name="request">The run, saying whether it built the leg.</param>
    /// <param name="building">
    /// What, of what this leg runs, reads the build: the runner requiring it, and each step or phase naming what it makes.
    /// </param>
    /// <exception cref="HarnessException">The leg was not built, and something it runs reads the build; each is named.</exception>
    /// <remarks>
    /// The rule <see cref="BuildCause.AllOf"/> holds, asked again of the steps this leg actually runs, so a caller that
    /// did not build the leg - or a file edited between the run's reading it and this one - is refused rather than
    /// started on whatever the last build left. A run check's runner is asked as any other: the run carrying the check
    /// built the leg where the check needs it.
    /// </remarks>
    private static void RefuseUnbuilt(RunnerRunRequest request, IReadOnlyList<BuildCause> building)
    {
        if (request.Built || building.Count == 0)
        {
            return;
        }

        throw new HarnessException(
            HarnessExit.Refused,
            $"Leg '{request.Leg}' was not built by this run, and runner '{request.RunnerName}' reads the build - "
            + $"{string.Join("; ", building.Select(cause => cause.Reason))} - so nothing was run: unbuilt, it would read "
            + "whatever the last build left there.");
    }

    /// <summary>
    /// Wipes the directories a runner declares as its own, before any step runs.
    /// </summary>
    /// <remarks>
    /// Scratch and run directories are wiped before every leg; build directories are deliberately
    /// not among them, because they stay incremental. A run directory that carries over holds the
    /// previous run's output, and a runner that produces nothing this time then reports the last
    /// run's results as its own. A directory resolving outside the leg's tree is skipped rather than
    /// deleted: the one recursive delete here is bounded by the tree it was given.
    /// </remarks>
    private void Clean(RunnerRunRequest request)
    {
        foreach (var declared in request.Runner.CleanDirectories)
        {
            // Read as the configuration reads every path it writes, as the check of it at load reads it: either slash parts
            // its names on every system.
            var path = Path.GetFullPath(Path.Combine(request.TreeRoot, PathPatterns.Slashed(declared)));

            // This machine's own comparison, and only it. A path inside under Ordinal is inside
            // under OrdinalIgnoreCase too, so testing both reduces to the looser of the two — and
            // this guard stands in front of a recursive directory deletion.
            if (!PathContainment.IsStrictlyInside(request.TreeRoot, path, _platform.PathComparison))
            {
                _output.Warn(
                    CommandName,
                    $"{request.Leg}: cleanDirectories names '{declared}', which resolves outside "
                    + $"'{request.TreeRoot}'; it was not deleted.");

                continue;
            }

            // A link in its place is removed as itself wherever it leads: one to nothing would fail the runner's own making of it.
            if (_fileSystem.KindAtName(path) is not (PathKind.Directory or PathKind.Link))
            {
                continue;
            }

            // Held from the tree, never from the directory's own place: a link the leg's isolated work put on the way to
            // it is refused, as one resolving outside is skipped, and nothing of the tree deleted through it.
            try
            {
                UnfollowedFiles.DeleteDirectory(_fileSystem, request.TreeRoot, path);
            }
            catch (LinkOnTheWayException link)
            {
                _output.Warn(
                    CommandName,
                    $"{request.Leg}: cleanDirectories names '{declared}', which is reached through the link '{link.Link}', "
                    + "which the tool never follows; it was not deleted.");

                continue;
            }

            _output.Detail(CommandName, $"{request.Leg}: cleaned '{declared}'");
        }
    }

    /// <summary>
    /// The phase's result, with any output it declared and did not produce named on it.
    /// </summary>
    /// <param name="result">What the phase reported.</param>
    /// <param name="phase">The phase, carrying what it said it would produce.</param>
    /// <param name="scratch">The action's directories, or null outside an action.</param>
    /// <remarks>
    /// Checked only where the phase otherwise passed. A step that failed has already said so, and
    /// adding "and it produced nothing" to a program that crashed names a consequence as though it
    /// were a second cause.
    /// </remarks>
    private PhaseResult WithDeclaredOutputs(PhaseResult result, RunnerPhase phase, ActionScratch? scratch)
    {
        if (phase.Outputs.Count == 0 || scratch is null || !result.Passed)
        {
            return result;
        }

        var directory = Path.Combine(scratch.Build, PhaseLogs.NameFor(phase.StepName));

        var missing = phase.Outputs
            .Where(output => !_fileSystem.IsFileOrRaise(Path.Combine(directory, output))
                && !_fileSystem.IsDirectoryOrRaise(Path.Combine(directory, output)))
            .ToList();

        return missing.Count == 0 ? result : result with { MissingOutputs = missing };
    }

    /// <summary>
    /// Refuses a run whose action's working space or kept output git would not ignore in this tree.
    /// </summary>
    /// <param name="request">The run.</param>
    /// <param name="action">The action's own directory, relative to the actions directory.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    /// <exception cref="HarnessException">
    /// Either directory would not be ignored, a refusal naming the rule; or git could not say whether
    /// it would, which leaves this leg unable to run in this tree. Nothing has run.
    /// </exception>
    /// <remarks>
    /// Asked before anything is written, of the paths this very run would write: a file under each,
    /// because git answers a directory rule for a directory that does not exist yet only when asked
    /// about something inside it. The rules were written by init and nothing checked they were still
    /// in effect, so a repository whose .gitignore predates them wrote a run's kept output where git
    /// status shows it and the next 'git add -A' commits it - output committed beside the thing that
    /// produced it is a measurement nobody can reproduce.
    /// <para>
    /// A sync does not carry these either way: each action's build and artifacts are withheld by name,
    /// whatever .gitignore says. What the rule protects is the repository's own history.
    /// </para>
    /// </remarks>
    private async Task RefuseUnignoredScratchAsync(RunnerRunRequest request, string action, CancellationToken cancellationToken)
    {
        var uncovered = new List<string>();

        foreach (var (kind, relative) in new[]
        {
            (HarnessLayout.ActionBuildDirectoryName, HarnessLayout.ActionBuildRelative(action, request.RunId, request.Leg)),
            (HarnessLayout.ActionArtifactsDirectoryName, HarnessLayout.ActionArtifactsRelative(action, request.RunId, request.Leg)),
        })
        {
            var probe = PathContainment.Forward(Path.Combine(relative, "probe"));

            // A question git cannot answer leaves this leg unable to run in its tree, as every such question does.
            if (!await SlotIgnored.IsIgnoredAsync(_gitClient, request.TreeRoot, probe, $"what this run writes in this action's '{kind}/'", cancellationToken).ConfigureAwait(false))
            {
                uncovered.Add(kind);
            }
        }

        if (uncovered.Count == 0)
        {
            return;
        }

        var directories = ReportText.Listed(uncovered.Select(kind => $"'{kind}/'"), "and");
        var rules = string.Join(", ", uncovered.Select(kind => $"'{HarnessLayout.ActionScratchIgnoreRule(kind)}'"));

        throw new HarnessException(
            HarnessExit.Refused,
            $"git does not ignore this action's {directories} in '{request.TreeRoot}', so what this run "
            + "writes there would show in git status and be committed by the next 'git add -A'. "
            + $"'{Hosts.ToolPackage.Command} init' writes the rule{(uncovered.Count == 1 ? string.Empty : "s")} "
            + $"into the managed block of .gitignore, or add {rules} by hand. Nothing has run.")
        {
            Mend = EndMend.OfFile(".gitignore"),
        };
    }

    /// <summary>Says what the leg's steps are doing: to every reader where the run has other legs, and of its only one to one who watches.</summary>
    private void Going(RunnerRunRequest request, string line)
        => _output.Publish(new TextLine(LineKind.Info, CommandName, line, WatchedOnly: request.Alone));

    /// <summary>
    /// Copies what a step asked to keep into the action's artifacts, as soon as it has passed.
    /// </summary>
    /// <param name="phase">The step that finished, carrying what it declared and whether it persists.</param>
    /// <param name="scratch">The action's directories, or null outside an action.</param>
    /// <remarks>
    /// Per step rather than per run, because a later step reads what an earlier one produced. On
    /// another host that reading happens after an artifact sync, and a sync cannot carry what the
    /// run has not written yet.
    /// </remarks>
    private void PersistOutputs(RunnerPhase phase, ActionScratch? scratch)
    {
        if (scratch is null || !phase.Persist || phase.Outputs.Count == 0)
        {
            return;
        }

        {
            var from = Path.Combine(scratch.Build, PhaseLogs.NameFor(phase.StepName));
            var into = Path.Combine(scratch.Artifacts, PhaseLogs.NameFor(phase.StepName));

            foreach (var output in phase.Outputs)
            {
                var source = Path.Combine(from, output);
                var destination = Path.Combine(into, output);

                try
                {
                    // An output reached through a link - the step's directory, or the output itself, put in place as one
                    // by an earlier step - is kept from nowhere and listed nowhere: what it leads to may be anything of the
                    // machine's, which the step's work could not read, and whose names alone would carry it out.
                    if (UnfollowedFiles.LinkOnTheWay(_fileSystem, scratch.Root, source, itself: true) is { } link)
                    {
                        _output.Warn(
                            CommandName,
                            $"'{phase.StepName}' asked to keep '{output}', which is reached through the link '{link}', which the tool never "
                            + "follows in a place an isolated process writes, so nothing of it was kept");

                        continue;
                    }

                    if (_fileSystem.IsDirectoryOrUnlooked(source))
                    {
                        // A directory is as ordinary an output as a file: a step that emits a run of
                        // samples emits a directory of them. Skipped here — which is what this did —
                        // it passed the witness, was never copied, and went with the build directory,
                        // leaving a passed run and no measurements.
                        var unfollowed = KeepDirectory(_fileSystem, scratch.Root, source, destination);

                        if (unfollowed.Count > 0)
                        {
                            // A kept copy missing what its links led to is an incomplete copy, and one
                            // a later sync carries to every host as though it were the whole output.
                            _output.Warn(
                                CommandName,
                                $"'{phase.StepName}' asked to keep '{output}', which holds {ReportText.Counted(unfollowed.Count, "link")} "
                                + "that were not followed, so what they lead to is not in "
                                + $"the kept copy: {string.Join(", ", unfollowed.Select(link => $"'{link}'"))}");
                        }

                        continue;
                    }

                    if (!_fileSystem.IsFileOrUnlooked(source))
                    {
                        continue;
                    }

                    // What the step's work wrote is read, and the copy written, from the tree's root down, never through a
                    // link the work put on the way (UnfollowedFiles): the tool copies outside every isolation.
                    UnfollowedFiles.CreateDirectory(_fileSystem, scratch.Root, Path.GetDirectoryName(destination) ?? into);
                    UnfollowedFiles.Copy(_fileSystem, scratch.Root, source, scratch.Root, destination);
                }
                catch (Exception exception) when (KnownCauses.FileFailure(exception))
                {
                    // Said rather than swallowed. What a later run will not find is worth a line
                    // now, while somebody can still see which step produced it.
                    _output.Warn(
                        CommandName,
                        $"'{phase.StepName}' asked to keep '{output}', which could not be copied to "
                        + $"'{destination}': {ReportText.Sentence(exception.Message)}");
                }
            }
        }
    }

    /// <summary>Removes this run's working space, whatever the verdict was.</summary>
    /// <param name="scratch">The action's directories, or null outside an action.</param>
    /// <remarks>
    /// What the run asked to keep has already been copied out, step by step, as each one passed. So
    /// this only removes: a failed run's intermediate files are the least useful thing on the
    /// machine, and a tree that grew one directory per run on every host is a tree nobody prunes.
    /// </remarks>
    private void RemoveWorkingSpace(ActionScratch? scratch)
    {
        if (scratch is null)
        {
            return;
        }

        try
        {
            if (_fileSystem.StandsAtNameOrUnlooked(scratch.Build))
            {
                _fileSystem.DeleteDirectory(scratch.Build);
            }

            // And the run's own directory once its last leg has gone. Left behind it is a husk:
            // empty, gitignored, and one per run for ever on every host that ran the action.
            if (Path.GetDirectoryName(scratch.Build) is { Length: > 0 } run
                && _fileSystem.IsDirectoryOrUnlooked(run)
                && _fileSystem.IsEmpty(run))
            {
                _fileSystem.DeleteDirectory(run);
            }
        }
        catch (Exception exception) when (KnownCauses.FileFailureOrUntoldPlace(exception))
        {
            _output.Warn(
                CommandName,
                $"this run's working directory '{scratch.Build}' could not be removed: {ReportText.Sentence(exception.Message)}");
        }
    }

    /// <summary>Copies a directory output, with everything under it.</summary>
    /// <param name="fileSystem">The file system the tree is on.</param>
    /// <param name="root">The tree the action's directories are in, which the step's work writes.</param>
    /// <param name="source">The directory the step produced.</param>
    /// <param name="destination">Where it is kept.</param>
    /// <returns>
    /// The links under it, relative to it, which were not followed: a link can lead out of the output - to a place the
    /// step's work may not read - or back into it and round again, so what it leads to is not copied, and is named
    /// rather than left out without a word. An output reached through a link is never handed here.
    /// </returns>
    internal static List<string> KeepDirectory(IFileSystem fileSystem, string root, string source, string destination)
    {
        UnfollowedFiles.CreateDirectory(fileSystem, root, destination);
        var unfollowed = new List<string>();

        foreach (var file in fileSystem.EnumerateFiles(source, recursive: true))
        {
            var relative = Path.GetRelativePath(source, file);
            var into = Path.Combine(destination, relative);

            if (UnfollowedFiles.LinkOnTheWay(fileSystem, root, file, itself: true) is not null)
            {
                unfollowed.Add(PathContainment.Forward(relative));
                continue;
            }

            UnfollowedFiles.CreateDirectory(fileSystem, root, Path.GetDirectoryName(into) ?? destination);
            UnfollowedFiles.Copy(fileSystem, root, file, root, into);
        }

        unfollowed.AddRange(fileSystem.EnumerateDirectoryLinks(source).Select(link => PathContainment.Forward(Path.GetRelativePath(source, link))));
        return unfollowed;
    }

    /// <summary>
    /// The two run-keyed directories an action owns: where its steps write, and what survives.
    /// </summary>
    /// <param name="Root">The tree both are in, which the steps' work writes: what is copied between them is read and written from it down.</param>
    /// <param name="Build">Where this run's steps write. Emptied when the action finishes.</param>
    /// <param name="Artifacts">Where this run's persisted outputs are kept: the leg's, or a run check's own below them.</param>
    /// <param name="RunArtifacts">The run's persisted outputs, of every leg.</param>
    /// <remarks>
    /// Both are gitignored and neither is written into directly: everything goes under a directory
    /// named for the run, and below that for the step that produced it. An action that wrote into
    /// the roots would have two runs of itself sharing one directory, and the second would measure
    /// what the first left behind.
    /// </remarks>
    private sealed record ActionScratch(string Root, string Build, string Artifacts, string RunArtifacts);

    /// <summary>The steps a runner declares, and the predefined actions performed before they ran.</summary>
    private sealed record RunnerSteps(
        IReadOnlyList<RunnerPhase> Phases,
        IReadOnlyList<string> PerformedActions,
        IReadOnlyDictionary<string, string> Inputs,
        string? ActionDirectory)
    {
        /// <summary>
        /// The variables the action's predefined steps fill for every step after them - harness/read-inputs' one for each
        /// input, <c>INPUT_&lt;NAME&gt;</c> - over the runner's own env and beneath a step's own, for a step that names a
        /// variable says what it is for that step, and a file-wide input overriding it would make the file's own text wrong;
        /// none before anything is performed. An input's value, handed as given (<see cref="Starting"/>).
        /// </summary>
        public IReadOnlyDictionary<string, string> Filled { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The steps this leg's operating system does not run, by name, in declared order.</summary>
        public IReadOnlyList<string> SkippedSteps { get; init; } = [];

        /// <summary>The steps the run did not select, by name, in declared order.</summary>
        public IReadOnlyList<string> UnselectedSteps { get; init; } = [];

        /// <summary>The manual steps this leg runs, by name, in declared order.</summary>
        public IReadOnlyList<string> ManualSteps { get; init; } = [];

        /// <summary>Each step's own inputs, resolved, by step name; a step that declares none is absent.</summary>
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> StepInputs { get; init; } =
            new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);

        /// <summary>What the step <paramref name="stepName"/> can name: the action's inputs, and its own.</summary>
        public IReadOnlyDictionary<string, string> InputsFor(string stepName)
            => ActionInputs.ForStep(Inputs, StepInputs, stepName);

        private readonly ActionFile? _file;
        private readonly Dictionary<string, ActionStep> _steps = new(StringComparer.Ordinal);

        /// <summary>The steps this leg runs, as declared; null for a runner of phases of its own, which declares no input.</summary>
        public ActionFile? File
        {
            get => _file;
            init
            {
                _file = value;

                foreach (var step in value?.Steps ?? [])
                {
                    _steps.TryAdd(step.Name, step);
                }
            }
        }

        /// <summary>
        /// The inputs the step <paramref name="stepName"/> can name, declared, by name: the action's, and its own - what says
        /// how a value fills a run line's word that names one alone (<see cref="ActionInput.Words"/>).
        /// </summary>
        public IReadOnlyDictionary<string, ActionInput> DeclaredFor(string stepName)
            => (_file?.Inputs ?? [])
                .Concat(_steps.TryGetValue(stepName, out var step) ? step.Inputs : [])
                .ToDictionary(input => input.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// The action's working space for this run, or <see langword="null"/> for a runner that declares
    /// phases of its own. Keyed by the run, under the action's own directory: two runs of one action
    /// on one machine - two legs, or a retry - would otherwise write over each other's files. A run check keeps its
    /// outputs in a place of its own below the leg's (<see cref="LegRecords.OfChecks"/>), as its logs: a runner of the
    /// leg's own action would else keep them over the ones the leg's steps kept, which the failure it judges is read beside.
    /// </summary>
    private static ActionScratch? ScratchFor(RunnerRunRequest request, string? actionDirectory)
    {
        if (actionDirectory is not { Length: > 0 } owned)
        {
            return null;
        }

        var kept = Path.Combine(request.TreeRoot, HarnessLayout.ActionArtifactsRelative(owned, request.RunId, request.Leg));

        return new ActionScratch(
            request.TreeRoot,
            Path.Combine(request.TreeRoot, HarnessLayout.ActionBuildRelative(owned, request.RunId, request.Leg)),
            Path.Combine([kept, .. LegRecords.OfChecks(request.Checks)]),
            Path.GetDirectoryName(kept)!);
    }

    /// <summary>
    /// The directories a step's placeholders name: the leg's own, and the action's working space with
    /// the step's own directory in it, through the one expander a project's test invocation uses. A
    /// step that builds out of source has no other way to name where its build went: the directory is
    /// derived per leg and no tracked file can spell it.
    /// </summary>
    /// <param name="request">The leg's run.</param>
    /// <param name="scratch">The action's working space, when the runner uses an action.</param>
    /// <param name="stepName">The step's own name, which names its directory in that space.</param>
    private static LegPaths PathsFor(RunnerRunRequest request, ActionScratch? scratch, string? stepName) => new(request.TreeRoot, request.BuildDirectory)
    {
        Identity = request.Identity,
        Product = request.Product,
        ProductProblem = request.ProductProblem,

        // Read only on a leg this run built: on any other, a step naming one of them is refused as every step reading
        // the build is (RefuseUnbuilt), and nothing an earlier build left there is read to fill the name in meanwhile.
        Compilers = request.Built ? request.Compilers : LegCompilers.AheadOfTheBuild,
        ActionBuild = scratch?.Build,
        ActionArtifacts = scratch?.Artifacts,
        RunArtifacts = scratch?.RunArtifacts,
        StepBuild = scratch is not null && stepName is { Length: > 0 } ? Path.Combine(scratch.Build, PhaseLogs.NameFor(stepName)) : null,
    };

    /// <summary>
    /// What a line starts, and the directory it starts in, with their placeholders filled in: the
    /// one reading both the start and the policy that allowed it use, so the program a policy judged
    /// is the program that starts, from where it starts.
    /// </summary>
    /// <remarks>
    /// A program named by a relative path is made whole against the directory its step starts in -
    /// './probe.py' in a step that runs in its action's directory is the script beside the action
    /// file. Left to the start, it would be read against wherever this process began, which for a
    /// leg on a worktree is the main checkout.
    /// </remarks>
    /// <param name="request">The leg's run.</param>
    /// <param name="program">The line's program, as written.</param>
    /// <param name="workingDirectory">
    /// The directory its step runs in, as written, relative to the directory the leg's run works in -
    /// its tree root; that directory itself when absent.
    /// </param>
    /// <param name="paths">The directories the placeholders name.</param>
    /// <param name="supplied">The values the placeholders are filled from.</param>
    /// <param name="name">The step, as refusals name it.</param>
    private static (string Program, string WorkingDirectory) Started(
        RunnerRunRequest request,
        string program,
        string? workingDirectory,
        LegPaths paths,
        IReadOnlyDictionary<string, string> supplied,
        string name)
    {
        var directory = workingDirectory is { Length: > 0 } declared
            ? LegPathNames.Expand(declared, paths, $"'{name}' workingDirectory", PlaceholderPolicy.LeaveAsWritten, supplied)
            : ".";

        var filled = LegPathNames.Expand(program, paths, $"'{name}' run line", PlaceholderPolicy.LeaveAsWritten, supplied);

        // Refused naming the step, before anything runs, rather than reaching a path function that
        // cannot read them, which read as a defect in this tool: a directory filled in to nothing -
        // an empty value in the runner's .env - names none, and a NUL is a character no path or
        // program name can hold.
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Step '{name}' of runner '{request.RunnerName}' runs in no directory once its names are filled in.");
        }

        if (directory.Contains('\0', StringComparison.Ordinal) || filled.Contains('\0', StringComparison.Ordinal))
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Step '{name}' of runner '{request.RunnerName}' names a program or a directory holding a NUL character, which no path can hold.");
        }

        var working = Path.GetFullPath(directory, request.WorkingDirectory ?? request.TreeRoot);

        // A line filled in to nothing starts nothing, and is refused before anything runs: by the
        // policy for an action's lines, naming the line, and by Refuse for a runner's own phases.
        return (string.IsNullOrWhiteSpace(filled) ? filled : ProcessRunner.Anchored(filled, working), working);
    }

    /// <summary>
    /// What <paramref name="phase"/> starts (<see cref="StepStart"/>): its program and the directory it starts in, as
    /// <see cref="Started"/> works them out, its arguments with their names filled in, the variables its configuration
    /// and its action assign it - its runner's env, those <paramref name="filled"/> holds over it and its own over both, in
    /// that order - and what its host's env declares, each as the step is handed it. The one reading both the start and the
    /// check before the first step use - and what each reads as heavy (<see cref="Place"/>) - so a step that check passed is
    /// the step that starts, and a step read light is one that starts with what was read.
    /// </summary>
    /// <param name="request">The leg's run.</param>
    /// <param name="phase">The step, its command as written.</param>
    /// <param name="paths">The directories the placeholders name.</param>
    /// <param name="supplied">The values the placeholders are filled from.</param>
    /// <param name="declared">
    /// The inputs the step can name, declared: an argument that is one's name alone (<c>{name}</c>) is filled with the
    /// words its kind gives its value (<see cref="ActionInput.Words"/>) - a list's items each a word, a boolean's word or
    /// none, a path's whole absolute path in the leg's tree - and every other with its text.
    /// </param>
    /// <param name="filled">The variables the action's predefined steps fill for it (<see cref="RunnerSteps.Filled"/>).</param>
    private StepStart Starting(
        RunnerRunRequest request,
        RunnerPhase phase,
        LegPaths paths,
        IReadOnlyDictionary<string, string> supplied,
        IReadOnlyDictionary<string, ActionInput> declared,
        IReadOnlyDictionary<string, string> filled)
    {
        // Each word as what it is: an input's own - the words its kind gives its value, or its value, where the word is its
        // name alone - a value handed as it is given; every other a word of the line as configured, filled in, with where in
        // it a directory's name begins a path.
        IReadOnlyList<LineWord> words =
        [
            .. phase.Command
                .Skip(1)
                .SelectMany(argument => LegPathNames.NameAlone(argument) is { } name
                    && declared.TryGetValue(name, out var input)
                    && supplied.TryGetValue(name, out var value)
                        ? (input.Words(value, request.TreeRoot) ?? [value]).Select(LineWord.Given)
                        : [LegPathNames.ExpandWord(
                            argument,
                            paths,
                            $"'{phase.Name}' run line",
                            PlaceholderPolicy.LeaveAsWritten,
                            supplied)]),
        ];

        var (program, working) = Started(request, phase.Command[0], phase.WorkingDirectory, paths, supplied, phase.Name);

        // A leg tool's run in the tree starts, and hands each place its program, its start, its line, its host's, its runner's
        // and its own env name in the tree's .harness-config - a path a directory's name begins in a word, or a configured
        // word or value naming one from where the step starts in the tree - as the commit its call's HEAD named before its
        // check holds it (RunnerRunRequest.Committed), in the call's own copy of it, so what a step writes there - beside its
        // program among it - reaches no other call, nor the copy every call reads, which no step is handed; and a place the
        // tool writes or keeps there - {stepBuild} and its siblings - the tree's: by the one reading of a step's start
        // (CommittedHarness.Started) and of its configured environment (CommittedHarness.HandedVariables) - a refusal naming
        // the step, and which word or variable of it. An input's value -
        // its words, and the variable its action fills for it - is handed as given, as a person's run hands it. Judged before
        // in the tree's terms, as every step is, the same names.
        var committed = request.Committed;
        var who = $"Step '{phase.Name}' of runner '{request.RunnerName}'";
        var started = committed?.Started(program, words, working, who);

        // A configured layer of its variables - whose env it is - as the step is handed it: through the commit where the run
        // is given one, as configured where not.
        IEnumerable<KeyValuePair<string, string>> Configured(IReadOnlyDictionary<string, string> layer, string env)
            => committed is null ? layer : committed.HandedVariables(layer, working, who, env);

        // The variables its configuration and its action assign it, in the one order they are laid in: its runner's env,
        // those its action's predefined steps fill over it, and its own over both.
        IReadOnlyList<KeyValuePair<string, string>> variables =
            [.. Configured(request.Runner.Env, "its runner's env"), .. filled, .. Configured(phase.Env, "its own env")];

        // What its host's env declares, as the step is handed it over the leg's environment, which holds it as configured:
        // through the commit where the run is given one; nothing over it where not.
        IReadOnlyList<KeyValuePair<string, string>> host = committed is null ? [] : [.. Configured(request.LegEnvironment.HeldAsConfigured, "its host's env")];

        if (started is { } handed)
        {
            return new(handed.Program, handed.Words, handed.WorkingDirectory, variables, host);
        }

        return new(program, [.. words.Select(word => word.Text)], working, variables, host);
    }

    /// <summary>What a step starts, as <see cref="Starting"/> reads it.</summary>
    /// <param name="Program">Its program.</param>
    /// <param name="Arguments">Its arguments, their names filled in.</param>
    /// <param name="WorkingDirectory">The directory it starts in.</param>
    /// <param name="Variables">
    /// The variables its configuration and its action assign it - its runner's env, those its action's predefined steps
    /// fill and its own, in that order - as it is handed them: what it starts with over the rest, and what it is read heavy
    /// by (<see cref="CommandPlace.Assigned"/>).
    /// </param>
    /// <param name="Host">
    /// What its host's env declares, as it is handed it, laid over the leg's environment, which holds it as configured: the
    /// commit's where the run is given one (<see cref="LegEnvironment.HeldAsConfigured"/>); none where not.
    /// </param>
    private sealed record StepStart(
        string Program,
        IReadOnlyList<string> Arguments,
        string WorkingDirectory,
        IReadOnlyList<KeyValuePair<string, string>> Variables,
        IReadOnlyList<KeyValuePair<string, string>> Host);

    /// <summary>
    /// The step whose failure ended the run, with what it reported, the directory it ran in
    /// (<see cref="PhaseResult.WorkingDirectory"/>) and the code its program ended with (<see cref="PhaseResult.ProgramExit"/>).
    /// </summary>
    private sealed record FailedStep(string Phase, ReachedVerdict Verdict, PhaseOutput Output, string? WorkingDirectory, int? Exit);

    /// <summary>
    /// The verdict and outcome one attempt reached, with the entry and the gate behind it and the failing step's digest
    /// (<see cref="PhaseDigest.Of"/>), which the leg's entry carries where the step's own failure is its verdict.
    /// </summary>
    private sealed record Decision(
        ReachedVerdict Verdict,
        RunOutcome Outcome,
        ExpectedException? Entry,
        RunCheckGateResult? Gate,
        ResultDigest? Digest = null);

    /// <summary>Everything one attempt accumulates while its steps run.</summary>
    private sealed class RunState
    {
        public string Leg { get; init; } = string.Empty;

        public List<PhaseResult> Phases { get; } = [];

        public List<RunOutcome> Outcomes { get; } = [];

        public List<DateTimeOffset> FinishedAt { get; } = [];

        public List<RunOutputLine> Lines { get; } = [];

        public List<RunStep> Steps { get; } = [];

        public List<string> PassedOver { get; } = [];

        public List<string> Skipped { get; } = [];

        /// <summary>The steps whose work began, by name, each once, in the order they began.</summary>
        public List<string> RanSteps { get; } = [];

        /// <summary>Records <paramref name="phase"/>'s step as one whose work began: its step name, or the phase itself where it names none.</summary>
        public void Ran(RunnerPhase phase)
        {
            var step = phase.StepName.Length > 0 ? phase.StepName : phase.Name;

            if (!RanSteps.Contains(step, StringComparer.Ordinal))
            {
                RanSteps.Add(step);
            }
        }

        public TimeSpan CommandTime { get; set; }

        public FailedStep? Failure { get; set; }

        public bool Stopped { get; set; }
    }
}
