using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A step that runs legs - <c>build</c>, <c>test</c>, <c>run</c>, <c>check-mutations</c>, <c>shard-form</c> - as a thin
/// adapter over the use case its command runs: the legs run in the tree the step works in (the worktree of the agent its <c>in</c>
/// names, else the main checkout); where each leg works, each copy made and each leg ended are told to the engine as the
/// leg service says them, so the step lets its tree go once no leg reads it; each leg's verdict is read on its own, and
/// <c>red</c> holds the red legs alone. Its legs are run as every step of the engine runs legs (<see cref="FlowStepLegs"/>,
/// a reason step's measure calls' owner too): under a process scope recorded in the step's directory, and the ledger kept
/// there as the legs' run goes, with - for a step in an agent's worktree - the log of each red leg's phase that did not
/// pass, whole, as it is on this machine, a host's brought back by its run: that worktree, and the run directory in it,
/// go when the agent does. Where its legs run in the tree the step works in and the run keeps a graph of that tree, each
/// red leg's digest is joined to the declarations the graph holds at its places before the ledger is kept
/// (<see cref="FlowGraphSyncs.DeclarationsAsync"/>), each place only where its file holds what its leg built
/// (<see cref="WorkedTree.Built"/>).
/// </summary>
/// <remarks>
/// What its legs build, test and run is what the run's agents wrote: the work of each leg this machine runs is held inside
/// the operating system's isolation of the agents' work, the leg's own (<see cref="ExecutionGrounds.OfLeg"/>), and the step
/// answers the isolation under <c>isolation</c>. Where this machine has none, <c>agentPolicy.isolation: required</c> fails
/// the step 14 with nothing run, and <c>preferred</c> runs its legs outside, each leg's line saying so. A leg another
/// machine runs - an ssh host, a WSL distribution - runs there as that machine's tool runs any leg, outside this machine's
/// isolation: a WSL distribution, which reaches this machine's drives, is decided as the isolation's own absence
/// (<see cref="ExecutionIsolation.InDistribution"/>), and an ssh host is taken to be another machine, for one that is
/// this machine or shares its drives cannot be told by its name or its address.
/// </remarks>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Keeps the ledger and the red logs in the step's directory.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run went.</param>
/// <param name="children">Records in its directory the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
public abstract class LegStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IAgentIsolation isolation, FlowGraphSyncs graph) : IFlowStepTypeRunner, IFlowHandoffRunner
{
    private readonly FlowStepLegs _legs = new(fileSystem, output, children, isolation);

    /// <summary>Reads the run's records - the agent a step works in, and the folds and commits its ledger attributes to an item.</summary>
    protected OrchestrationStore Store => store;

    /// <summary>Reads and writes the files of the tree a step works in.</summary>
    protected IFileSystem Files => fileSystem;

    /// <inheritdoc/>
    public abstract string Type { get; }

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await PlaceOfAsync(run, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var tree = place.Repository;

        if (run.Step.In is { } named)
        {
            // The tree is the worktree of the agent the step's create-agent made, which the step waited for: one that
            // is gone, or never had one, has no tree for its legs, and the step is not run.
            if (run.WorksIn is not { } agent)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Instance}' works in the agent '{named}' makes, and the run has made none for it");
            }

            if (store.ReadAgent(layout, agent) is not { State: AgentStates.Live } record || record.WorktreePath(context.Layout) is not { } worktree)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"'{run.Instance}' works in agent '{agent}' of '{place.Run}', which has no worktree for its legs to run in. Nothing was run.");
            }

            tree = worktree;
        }

        // What a type asks before any leg runs - a work item's test step, what its item's changes affect - is asked once,
        // here, and handed on to its legs.
        run = await AskedAsync(run, place, context, layout, cancellationToken).ConfigureAwait(false);

        // A type with nothing to run - a sweep whose arms expression yielded none, a work item's test step whose ask
        // selects nothing - ends here, saying so: nothing is made and no leg is asked.
        if (NothingToRun(run) is { } nothing)
        {
            return nothing;
        }

        // A type whose legs work on a copy of their own - a sweep of an item's own arms, on the bytes its fold landed
        // as - makes it here, and it goes when the legs are done with it, however they ended: a stop or a pause among
        // them, whose cancellation never reaches the taking away. What could not be taken away is said in the step's
        // output. One that cannot make its copy - no commit of the item's in the ledger, a worktree git refused - is
        // refused, nothing run.
        FlowStepTree? copy;

        try
        {
            copy = await TreeOfAsync(run, place, context, layout, tree, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused)
        {
            return FlowStepResult.Ended(passed: false, refused.ExitCode, refused.Message);
        }

        if (copy is null)
        {
            return await RunLegsInAsync(run, place, graphed: true, context, layout, tree, cancellationToken).ConfigureAwait(false);
        }

        FlowStepResult result;
        string? left;

        try
        {
            result = await RunLegsInAsync(run, place, graphed: false, context, layout, copy.Path, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            left = await copy.TakeAwayAsync().ConfigureAwait(false);
        }

        if (result.Output is JsonObject said)
        {
            said["copy"] = new JsonObject { ["path"] = copy.Path, ["left"] = left };
        }

        return result;
    }

    /// <summary>
    /// Runs the step's legs in <paramref name="tree"/>, as every step of the engine runs legs, and reads what they reached
    /// - proving its red legs first, where its type does (<see cref="ProveAsync"/>).
    /// </summary>
    /// <param name="run">The step, its keys filled.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="graphed">
    /// Whether the legs run in the tree the step works in, whose graph the run may keep - each red leg's digest joined to
    /// its declarations; false for legs on a copy of a commit, which no graph of the run is of.
    /// </param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="tree">The tree the legs work in.</param>
    /// <param name="cancellationToken">Stops the legs.</param>
    private async Task<FlowStepResult> RunLegsInAsync(FlowStepRun run, FlowRunPlace place, bool graphed, HarnessContext context, OrchestratorLayout layout, string tree, CancellationToken cancellationToken)
    {
        // The legs run as every step of the engine runs them: the isolation their work is held inside decided before
        // anything of the step starts - where it is required and this machine has none, no leg runs - under the step's
        // process scope, and the ledger kept in the step's directory, with each red leg's failing log in an agent's worktree
        // and each red leg's digest joined to the declarations of the run's graph of the tree, where it keeps one. A type
        // that proves its red legs holds its tree until its attempt ends: what the proof reads of it is what its legs ran on.
        var watch = new StepWatch(run.Events, letsTheTreeGo: !ProvesItsRed);
        var directory = layout.InstanceDirectory(run.Instance, run.WorksIn);
        var request = new FlowStepLegsRequest(context.Config, context.Layout.MainCheckoutRoot, tree, directory, directory, RedLogs: run.WorksIn is not null, $"'{run.Instance}'", Type)
        {
            WritesBeside = WritesBeside,
            Declarations = !graphed ? null : (files, token) => graph.DeclarationsAsync(run, place, context, files, token),
        };
        var ran = await _legs.RunAsync(
            request,
            watch,
            (legIsolation, kept) => RunLegsAsync(run, context, tree, kept, legIsolation, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (ran.Result is not { } result)
        {
            return Ran(run, FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, ran.Refusal!), []);
        }

        var output = Output(result, arms: Type == "check-mutations", (line, phase) => _legs.LogOf(line, phase, request));
        output["isolation"] = ran.Isolation;
        var lines = result.Report.Lines;

        // What each leg did, for the attempt's measure: however the run ended, every line it kept is the attempt's.
        var account = new FlowStepAttempt(run.Attempt, Legs: [.. lines.Select(FlowStepLeg.Of)]);

        // A run something other than its legs ended - refused, cut off, a leg it placed left with no line - ends the step
        // with the run's own code: its ledger holds only what its legs reached, which says nothing of what ended it. A run
        // its legs ended - none could run, another run owns its records - is read by its legs' verdicts like any other.
        if (FlowStepLegs.EndedOutsideItsLegs(result, watch.PlacedLegs))
        {
            return Ran(run, FlowStepResult.Ended(passed: false, result.ExitCode, result.Message, output) with { Cause = result.Cause, Attempt = account }, lines);
        }

        // The coordinator decides the step by each leg's verdict; what is said beside them is what those verdicts say,
        // never the command's own code, which ranks them otherwise.
        IReadOnlyList<FlowLeg> legs = [.. lines.Select(line => new FlowLeg(line.Leg, line.Verdict))];
        var deciding = legs.Where(leg => FlowLegVerdicts.ClassOf(leg.Verdict) != FlowLegClass.None).ToList();

        // Who broke each red test, proved before the step answers, with the tree still held: a stop while it is proved cuts
        // the attempt as a stop while its legs run does, and the next attempt proves again from the start.
        FlowProof? proof = null;

        if (ProvesItsRed)
        {
            try
            {
                proof = await ProveAsync(run, place, context, layout, tree, lines, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Ran(run, FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, StoppedWhileProving, output) with { Cause = result.Cause, Attempt = account }, lines);
            }

            RedProof.Tell(output, proof, proof is null ? null : Path.Combine(directory, OrchestratorLayout.ProofFileName));
        }

        return Ran(
            run,
            new FlowStepResult
            {
                Asked = null,
                Passed = output["passed"]!.GetValue<bool>(),
                Exit = deciding.Count == 0 ? HarnessExit.Success : FlowLegVerdicts.CodeOf(FlowLegVerdicts.Worst(deciding)!.Value),
                Output = output,
                Legs = legs,
                Cause = result.Cause,
                Attempt = account,
                Proof = proof,
            },
            lines);
    }

    /// <summary>What a step stopped while its red tests were run again says.</summary>
    public const string StoppedWhileProving = "the step was stopped while its red tests were run again to tell who broke them";

    /// <summary>
    /// Whether the step's type proves its red legs (<see cref="ProveAsync"/>): a test step's. Such a step holds its tree until
    /// its attempt ends, every copy its legs work in made or not, for its proof reads the tree its legs ran on.
    /// </summary>
    protected virtual bool ProvesItsRed => false;

    /// <summary>
    /// Who broke each red test of the step's red legs (<see cref="RedProof"/>); null where none is red or nothing proves
    /// them - every type but a test step's.
    /// </summary>
    /// <param name="run">The step, its keys filled.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="tree">The tree the legs worked in.</param>
    /// <param name="lines">Each line the legs' run kept.</param>
    /// <param name="cancellationToken">Stops the proof.</param>
    protected virtual Task<FlowProof?> ProveAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, string tree, IReadOnlyList<LedgerLine> lines, CancellationToken cancellationToken)
        => Task.FromResult<FlowProof?>(null);

    /// <summary>
    /// Runs legs once more for the step's proof, in <paramref name="tree"/>, as its own legs ran: the isolation decided first,
    /// under the step's process scope, admitted by the machine's queue - the engine told what holds them back, never where
    /// they work, for the step holds its tree already - and the ledger kept in <paramref name="records"/>. Answers what they
    /// reached, or null where the isolation refused them and nothing ran.
    /// </summary>
    /// <param name="run">The step, its keys filled.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="tree">The tree the legs work in.</param>
    /// <param name="records">Where the run's ledger is kept.</param>
    /// <param name="legs">Runs the legs through the step's use case, handed the watch and the isolation.</param>
    /// <param name="cancellationToken">Stops the decision of the isolation.</param>
    protected async Task<LegRunResult?> RunAgainAsync(FlowStepRun run, HarnessContext context, OrchestratorLayout layout, string tree, string records, Func<ILegRunWatch, ILegIsolation, Task<LegRunResult>> legs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(legs);

        var directory = layout.InstanceDirectory(run.Instance, run.WorksIn);
        var request = new FlowStepLegsRequest(context.Config, context.Layout.MainCheckoutRoot, tree, directory, records, RedLogs: false, $"'{run.Instance}'", Type)
        {
            WritesBeside = WritesBeside,
        };
        var ran = await _legs.RunAsync(request, new StepWatch(run.Events, letsTheTreeGo: false, tellsPlaces: false), (isolation, kept) => legs(kept, isolation), cancellationToken).ConfigureAwait(false);

        return ran.Result;
    }

    /// <summary>No handoff turn of a machine step: its legs keep no conversation, and the engine writes the handoff itself.</summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    /// <param name="cancellationToken">Cancels the turn.</param>
    Task<string?> IFlowHandoffRunner.HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null);

    /// <summary>No account of a machine step's stored stream: it keeps none, and the handoff stands on its first line alone.</summary>
    /// <param name="run">The step, the instance and its scope, as it was last asked.</param>
    string? IFlowHandoffRunner.Account(FlowStepRun run) => null;

    /// <summary>
    /// The account of the attempt <paramref name="run"/> names, where a crash cut the machine step off before the engine
    /// read its runner's answer: the ledger its legs' run kept in the step's directory as it went, read back as the cut
    /// attempt's own (<see cref="CutAccountOf"/>) - each line a leg the attempt ran to its end, with its verdict, its time,
    /// its phases and its digest's counts - closed where the legs' work stopped: the latest the step's ledger and the run's
    /// own records were written.
    /// </summary>
    /// <param name="run">The step, the instance and the attempt the record says was current.</param>
    /// <param name="cancellationToken">Cancels the reading of the repository.</param>
    async Task<FlowCutAttempt?> IFlowHandoffRunner.AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await PlaceOfAsync(run, cancellationToken).ConfigureAwait(false);

        return CutAccountOf(fileSystem, OrchestratorLayout.Of(context.Layout, place.Run), run);
    }

    /// <summary>
    /// The cut attempt's account out of the ledger a step's directory keeps, <see cref="OrchestratorLayout.StepLedgerFileName"/>
    /// under <paramref name="layout"/>'s directory for the step, as its legs' run wrote it as it went (<see cref="FlowStepLegs"/>):
    /// read by the ledger's own reader (<see cref="LedgerDocument"/>), each line a leg that ended, as its measure keeps it
    /// (<see cref="FlowStepLeg.Of"/>); and the attempt closed where its legs' work stopped - the latest the ledger was written
    /// and any record of the run it names was, each phase's log as it was written among them. Null where the directory holds
    /// no ledger, or one that does not read - a line's digest among it: nothing of the attempt is taken then, and its run
    /// closes where the engine would close it for a step that kept no record of its own - the run's last, as the resume
    /// reads it.
    /// </summary>
    /// <param name="fileSystem">Reads the step's ledger and the run's records.</param>
    /// <param name="layout">The run's layout, which names the step's directory.</param>
    /// <param name="run">The step, the instance and the attempt the record says was current.</param>
    internal static FlowCutAttempt? CutAccountOf(IFileSystem fileSystem, OrchestratorLayout layout, FlowStepRun run)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(run);

        var ledger = Path.Combine(layout.InstanceDirectory(run.Instance, run.WorksIn), OrchestratorLayout.StepLedgerFileName);

        if (fileSystem.KindOf(ledger) != PathKind.File)
        {
            return null;
        }

        try
        {
            // The ledger as the step's legs' run kept it: written as the run began, naming it, again as each leg ended, and
            // whole at its end. A file another attempt's run left there is told from this attempt's by when it was written,
            // which the engine reads from the account it is given.
            var document = LedgerDocument.Read(fileSystem.ReadAllText(ledger)) ?? throw new JsonException("the step's ledger is JSON's null");
            var lines = LedgerReport.From([.. (document.Legs ?? []).Select(line => line.Entry(said => said))], durationWarningFactor: 0).Lines;
            var written = new DateTimeOffset(fileSystem.LastWriteTimeUtc(ledger), TimeSpan.Zero);
            var stopped = document.RunDirectory is { } records && LastWrittenUnder(fileSystem, records) is { } moved && moved > written ? moved : written;

            return new FlowCutAttempt(new FlowStepAttempt(run.Attempt, Legs: lines.Count == 0 ? null : [.. lines.Select(FlowStepLeg.Of)]), [], stopped);
        }
        catch (Exception failed) when (failed is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // A ledger that cannot be read is no account of the attempt: nothing of it is taken, not even its time, and
            // the resume is not stopped by a record the crash tore.
            return null;
        }
    }

    /// <summary>
    /// When anything under <paramref name="directory"/> - a run's records - was last written, in one walk; null where it
    /// holds nothing, or is not there.
    /// </summary>
    private static DateTimeOffset? LastWrittenUnder(IFileSystem fileSystem, string directory)
    {
        if (!fileSystem.DirectoryExists(directory))
        {
            return null;
        }

        DateTime? last = null;

        foreach (var file in fileSystem.EnumerateWrittenFiles(directory))
        {
            last = last is { } held && held >= file.LastWriteTimeUtc ? held : file.LastWriteTimeUtc;
        }

        return last is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc), TimeSpan.Zero) : null;
    }

    /// <summary>Runs the step's legs in <paramref name="tree"/> through its type's use case, telling <paramref name="watch"/> of each.</summary>
    /// <param name="run">The step, its keys filled.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="tree">The tree the legs work in.</param>
    /// <param name="watch">Told of each leg as the leg service says it.</param>
    /// <param name="isolation">Holds the work of each leg this machine runs inside the operating system's isolation.</param>
    /// <param name="cancellationToken">Stops the legs.</param>
    protected abstract Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken);

    /// <summary>
    /// The step as its legs run it, once what its type asks before any of them runs is asked - a work item's test step
    /// whose units are its item's changes' asks what they affect (<see cref="FlowStepRun.Asked"/>); the step as it is for
    /// every other type.
    /// </summary>
    /// <param name="run">The step, its keys filled.</param>
    /// <param name="place">The run and its definition.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="layout">The run's layout, which names the step's directory.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    protected virtual Task<FlowStepRun> AskedAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, CancellationToken cancellationToken)
        => Task.FromResult(run);

    /// <summary>
    /// The step's ending where it has nothing to run - null for every type but a sweep whose <c>arms</c> expression
    /// yielded none, which sweeps nothing: an empty list is no arm, never every arm; and a work item's test step whose ask
    /// selects nothing, which ends skipped.
    /// </summary>
    /// <param name="run">The step, its keys filled and its ask asked (<see cref="AskedAsync"/>).</param>
    protected virtual FlowStepResult? NothingToRun(FlowStepRun run) => null;

    /// <summary>
    /// What the step answers once its legs' run ended, however it ended, with what its type keeps of their lines: a work
    /// item's test step, what each leg chose (<see cref="FlowStepResult.Affected"/>); <paramref name="result"/> as it is for
    /// every other type.
    /// </summary>
    /// <param name="run">The step, its keys filled and its ask asked.</param>
    /// <param name="result">What the step answers of its legs.</param>
    /// <param name="lines">Each line the legs' run kept; none where no leg ran.</param>
    protected virtual FlowStepResult Ran(FlowStepRun run, FlowStepResult result, IReadOnlyList<LedgerLine> lines) => result;

    /// <summary>
    /// The tree of its own a type's legs work on instead of <paramref name="tree"/> - null for every type but a sweep
    /// that names a commit in <c>base</c>, whose arms are driven on a copy of that commit, so other items' folds never
    /// move the bytes under it. The copy goes when the step is done with it, however its legs ended.
    /// </summary>
    /// <param name="run">The step, its keys filled.</param>
    /// <param name="place">The run and its definition.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="tree">The tree the step works in as the engine sees it.</param>
    /// <param name="cancellationToken">Stops the making of the copy.</param>
    protected virtual Task<FlowStepTree?> TreeOfAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, string tree, CancellationToken cancellationToken)
        => Task.FromResult<FlowStepTree?>(null);

    /// <summary>
    /// What a leg's work writes inside the tool's state beside its tree and its records, by the tree the leg works in -
    /// the workers a sweep makes its arms in; nothing for every other step.
    /// </summary>
    /// <param name="legTree">The tree the leg works in.</param>
    protected virtual IReadOnlyList<string> WritesBeside(string legTree) => [];

    /// <summary>The run a step belongs to, and the repository and its configuration, as the main checkout reads them.</summary>
    /// <param name="run">The step's run.</param>
    /// <param name="cancellationToken">Stops the reading of the repository.</param>
    protected Task<(FlowRunPlace Place, HarnessContext Context)> PlaceOfAsync(FlowStepRun run, CancellationToken cancellationToken)
        => FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken);

    /// <summary>The legs a step names, or <see langword="null"/> for every leg its use case runs where it names none.</summary>
    /// <param name="step">The step.</param>
    protected static IReadOnlyList<string>? LegsOf(WorkflowStep step) => step.Legs.Count == 0 ? null : step.Legs;

    /// <summary>
    /// The priority a step's legs ask the machine's dispatch queue at (<see cref="FlowUse.PriorityOf"/>): the governing use's,
    /// else the run's; the least a run has for a step run outside any run's definition.
    /// </summary>
    /// <param name="run">The step's run.</param>
    protected static int PriorityOf(FlowStepRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return run.Place is { } place ? FlowUse.PriorityOf(place.Definition, run.DeclarationPath) : DispatchOrder.LeastPriority;
    }

    /// <summary>
    /// What a leg step answers: whether every leg passed, the command's own code, each leg's verdict, the red legs alone -
    /// each with the phase that did not pass, the ledger's line for it, the digest of what it printed with the raw lines
    /// beside it the digest does not hold, and the log that phase wrote, whose lines the digest's ranges number; or of a
    /// sweep each arm that is not as its registry says - and where the run's records are.
    /// </summary>
    /// <param name="result">What the legs reached.</param>
    /// <param name="arms">Whether the step is a sweep, whose red entries each name their arm.</param>
    /// <param name="logOf">Where a red leg's log of a phase it did not pass is on this machine; null where it is on none. None where not given.</param>
    internal static JsonObject Output(LegRunResult result, bool arms, Func<LedgerLine, string?, string?>? logOf = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        var lines = result.Report.Lines;
        var red = new JsonArray();

        foreach (var line in lines.Where(line => FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.Red))
        {
            var redArms = arms ? line.Arms.Where(arm => FlowLegVerdicts.ClassOf(arm.Verdict) == FlowLegClass.Red).ToList() : [];

            foreach (var arm in redArms)
            {
                red.Add(Red(line.Leg, arm.Verdict, phase: null, arm.Detail, [], arm.Arm, failedUnits: null, digest: null, log: null));
            }

            // The leg's own entry, where its verdict is its own - it failed outside every arm - and not one of its arms':
            // a sweep's leg is red by the worst of its own verdicts and its arms', and neither hides the other.
            if (!redArms.Any(arm => arm.Verdict == line.Verdict))
            {
                var entry = Red(line.Leg, line.Verdict, line.TailPhase, line.Detail, line.LogTail, arm: null, line.FailedUnits, line.Digest, logOf?.Invoke(line, line.TailPhase));

                // The entry's phase, tail and log are one shard's, so each that did not pass is named beside them with its
                // own: a shard whose runner crashed says so nowhere else. No other leg's entry has the key.
                if (line.Shards is { } shards)
                {
                    entry["shards"] = new JsonArray(
                    [
                        .. shards.Ran.Where(shard => shard.Detail is not null).Select(shard => (JsonNode)new JsonObject
                        {
                            ["shard"] = LegShard.NameOf(shard.Index, shard.Count),
                            ["verdict"] = shard.Verdict,
                            ["detail"] = shard.Detail,
                            ["unreported"] = new JsonArray([.. (shard.Unreported ?? []).Select(unit => (JsonNode?)unit)]),
                            ["undealt"] = new JsonArray([.. (shard.Undealt ?? []).Select(test => (JsonNode?)test.Describe())]),
                            ["log"] = logOf?.Invoke(line, shard.Phase),
                        }),
                    ]);

                    // Shards that each passed, and were not shown to run what their whole command does.
                    if (shards.Whole is { Holds: false } whole)
                    {
                        entry[LegWhole.Name] = new JsonObject
                        {
                            ["verdict"] = whole.Verdict,
                            ["detail"] = whole.Detail,
                            ["missed"] = new JsonArray([.. (whole.Missed ?? []).Select(test => (JsonNode?)test)]),
                            ["added"] = new JsonArray([.. (whole.Added ?? []).Select(test => (JsonNode?)test)]),
                            ["log"] = logOf?.Invoke(line, whole.Phase),
                        };
                    }
                }

                red.Add(entry);
            }
        }

        return new JsonObject
        {
            ["passed"] = !result.Stopped && !result.Cancelled && lines.Count > 0 && lines.All(line => FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.None),
            ["exitCode"] = result.ExitCode,
            ["verdicts"] = new JsonArray([.. lines.Select(line => (JsonNode)new JsonObject { ["leg"] = line.Leg, ["verdict"] = Verdicts.Display(line.Verdict) })]),
            ["red"] = red,
            ["runDirectory"] = result.RunDirectory,
        };

        JsonObject Red(string leg, LegVerdict verdict, string? phase, string detail, IReadOnlyList<string> tail, string? arm, FailedUnits? failedUnits, ResultDigest? digest, string? log)
        {
            // What the phase printed, every line once and none out of reach: the digest, and the raw lines it does not say -
            // its last lines beside it too where no log of the phase is here to read.
            var handed = ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, logHere: log is not null);
            var entry = new JsonObject
            {
                ["leg"] = leg,
                ["verdict"] = Verdicts.Display(verdict),
                ["phase"] = phase,
                ["detail"] = detail,
                ["tail"] = new JsonArray([.. handed.Lines.Select(line => (JsonNode?)line)]),
                ["digest"] = handed.Digest,

                // The log the phase wrote, whose lines the digest's ranges number - a host's brought back: one read away
                // from the entry.
                ["log"] = log,
            };

            // A sweep's entry names its arm, or none where the leg failed outside every arm; no other step's has the key.
            if (arms)
            {
                entry["arm"] = arm;
            }
            else
            {
                // The units the leg's build failed, as the ledger's --json says them, where its own tool failed it: the tail
                // holds a build's last lines alone, and a build that went on past its first failure ends far from them.
                entry["failedUnits"] = failedUnits is null ? null : JsonSerializer.SerializeToNode(failedUnits.Document(path => path), ReportJson.Options);
            }

            return entry;
        }
    }

    /// <summary>
    /// Tells the engine what the leg service says of the step's legs, in the engine's words, and keeps the legs placed -
    /// and, from each stage of their admission, whether the machine holds every leg still to run back
    /// (<see cref="StepHold"/>), as the engine counts the step's machine wait by.
    /// </summary>
    /// <param name="events">The step's events.</param>
    /// <param name="letsTheTreeGo">
    /// Whether the engine is told every leg is placed, so it lets the step's tree go once each copy is made and each leg in
    /// the tree has ended; false where the step holds its tree until its attempt ends - a step that proves its red legs.
    /// </param>
    /// <param name="tellsPlaces">
    /// Whether the engine is told where each leg works, each copy made and each leg ended; false for the runs a proof makes,
    /// whose step holds its tree already - only what holds their legs back is told.
    /// </param>
    internal sealed class StepWatch(IFlowRunEvents events, bool letsTheTreeGo = true, bool tellsPlaces = true) : ILegRunWatch
    {
        private readonly Lock _gate = new();
        private readonly StepHold _hold = new();
        private IReadOnlyList<string> _placed = [];
        private IReadOnlyList<string> _told = [];
        private IReadOnlyList<QueueAhead> _toldAhead = [];

        /// <summary>Every leg the run placed, by name; none before it placed them.</summary>
        public IReadOnlyList<string> PlacedLegs => Volatile.Read(ref _placed);

        /// <inheritdoc/>
        public void Placed(IReadOnlyList<LegPlace> legs)
        {
            Volatile.Write(ref _placed, [.. legs.Select(leg => leg.Leg)]);

            lock (_gate)
            {
                _hold.Placed(legs.Select(leg => leg.Leg));
            }

            if (!tellsPlaces)
            {
                return;
            }

            foreach (var leg in legs)
            {
                events.LegPlaced(leg.Leg, leg.InACopy);
            }

            if (letsTheTreeGo)
            {
                events.EveryLegPlaced();
            }
        }

        /// <inheritdoc/>
        /// <remarks>Nothing the engine is told: where the legs' run keeps its records is the step's own to keep (<see cref="FlowStepLegs"/>).</remarks>
        public void Began(RunId run, string runDirectory)
        {
        }

        /// <inheritdoc/>
        public void CopyMade(string leg)
        {
            if (tellsPlaces)
            {
                events.LegCopyMade(leg);
            }
        }

        /// <inheritdoc/>
        public void Ended(LegEntry line)
        {
            ArgumentNullException.ThrowIfNull(line);

            Tell(() => _hold.Ended(line.Leg));

            if (tellsPlaces)
            {
                events.LegEnded(line.Leg);
            }
        }

        /// <inheritdoc/>
        public void Admitting(string leg, string asking, AdmissionTold told) => Tell(() => _hold.Admitting(leg, asking, told));

        // Tells the engine what holds the step's legs back, where a change makes it other than it last said - the causes,
        // or who stands ahead in the machine's queue - under one lock, so two legs' stages said at once are told in the
        // order they changed it.
        private void Tell(Action change)
        {
            lock (_gate)
            {
                change();

                var (on, ahead) = _hold.Held();

                if (!on.SequenceEqual(_told) || !ahead.SequenceEqual(_toldAhead))
                {
                    _told = on;
                    _toldAhead = ahead;
                    events.Held(on, ahead);
                }
            }
        }
    }

    /// <summary>
    /// What holds a machine step's legs back, from each stage of their admission: a leg is held while something of it -
    /// itself, or a unit of its work - waits at its machine and nothing of it that runs holds a slot there. A leg whose
    /// units ask runs by them: the slot of its own it holds meanwhile, for its whole work, runs nothing. The step is held while
    /// every leg it placed that has not ended is held, on what each of them waits on, and - where what they wait on is the
    /// machine's queue - behind who stands ahead there, joined over every unit that waits.
    /// </summary>
    internal sealed class StepHold
    {
        private readonly HashSet<string> _legs = new(StringComparer.Ordinal);
        private readonly HashSet<string> _ended = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string Leg, AdmissionTold Told)> _asking = new(StringComparer.Ordinal);

        /// <summary>The run placed <paramref name="legs"/>.</summary>
        public void Placed(IEnumerable<string> legs) => _legs.UnionWith(legs);

        /// <summary><paramref name="leg"/> ended: nothing of it waits or holds a slot any more.</summary>
        public void Ended(string leg)
        {
            _ = _ended.Add(leg);

            foreach (var asking in _asking.Where(entry => entry.Value.Leg == leg).Select(entry => entry.Key).ToList())
            {
                _ = _asking.Remove(asking);
            }
        }

        /// <summary><paramref name="asking"/>, of <paramref name="leg"/>, reached what <paramref name="told"/> says of its admission.</summary>
        public void Admitting(string leg, string asking, AdmissionTold told)
        {
            _ = _legs.Add(leg);

            if (told.Stage == AdmissionStage.Ended || _ended.Contains(leg))
            {
                _ = _asking.Remove(asking);
            }
            else
            {
                _asking[asking] = (leg, told);
            }
        }

        /// <summary>
        /// What holds the step's legs back now, read in one pass: what the machine holds every leg still to run back for,
        /// as <see cref="FlowWaits"/> names each, in the order of <see cref="AdmissionStage"/>, and who stands ahead in its
        /// queue, joined over every unit of those legs waiting there - each class once, its tenants in the order each first
        /// stands. Both are empty where a leg of the step runs, or a unit of one, or none is left to: nothing holds the step
        /// back then, whoever stands ahead of a unit of it still in line.
        /// </summary>
        public (IReadOnlyList<string> On, IReadOnlyList<QueueAhead> Ahead) Held()
        {
            var waiting = new HashSet<string>(StringComparer.Ordinal);
            var waits = new SortedSet<AdmissionStage>();
            var ahead = new List<QueueAhead>();

            var byUnits = _asking.Where(entry => entry.Key != entry.Value.Leg).Select(entry => entry.Value.Leg).ToHashSet(StringComparer.Ordinal);

            // Every unit asking is of a leg still to run: a leg's units leave as it ends, and a unit as its admission ends.
            foreach (var (asking, (leg, told)) in _asking)
            {
                if (told.Stage == AdmissionStage.Taken)
                {
                    if (asking == leg && byUnits.Contains(leg))
                    {
                        continue;
                    }

                    return ([], []);
                }

                _ = waiting.Add(leg);
                _ = waits.Add(told.Stage);

                if (told is { Stage: AdmissionStage.Queue, Ahead: { } standing })
                {
                    ahead.Add(standing);
                }
            }

            // A leg still to run with nothing of it waiting runs, or has yet to ask, and the step is not held.
            return _legs.Any(leg => !_ended.Contains(leg) && !waiting.Contains(leg))
                ? ([], [])
                : ([.. waits.Select(Words)], QueueAhead.Joined(ahead));
        }

        /// <summary>The words a record says a wait on <paramref name="stage"/> by.</summary>
        private static string Words(AdmissionStage stage) => stage switch
        {
            AdmissionStage.Queue => FlowWaits.MachineQueue,
            AdmissionStage.Memory => FlowWaits.MachineMemory,
            AdmissionStage.Room => FlowWaits.MachineRoom,
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Only a wait's stage is said as a wait."),
        };
    }
}

/// <summary>The <c>build</c> step: its legs built through <see cref="IBuildLegs"/>, as the <c>build</c> command builds them.</summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run went.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="builds">Builds the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
public sealed class BuildStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IBuildLegs builds, IAgentIsolation isolation, FlowGraphSyncs graph)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph)
{
    /// <inheritdoc/>
    public override string Type => "build";

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
        => builds.RunAsync(
            new BuildLegsRequest { Directory = tree, LegNames = LegsOf(run.Step), KeepGoing = run.Step.KeepGoing == true, Watch = watch, Isolation = isolation, Priority = PriorityOf(run) },
            RunId.New(),
            cancellationToken);
}

/// <summary>
/// The <c>test</c> step: its legs built, unless it says <c>skipBuild</c>, and tested through <see cref="ITestLegs"/>, as
/// the <c>test</c> command does - with the filter's units the engine read where the step started (an expression's list in
/// the place of the expression; none where its filterWhen read false), and the exclusions and labels its keys filled to,
/// each left out where it filled to nothing. A step whose units are its work item's changes' (<c>filterFrom: changes</c>
/// or <c>both</c>) asks, before any leg runs, what the item's own changes affect (<see cref="IItemAffected"/>), with the
/// units named for the item, and keeps the ask in its directory (<see cref="OrchestratorLayout.AffectedAskFileName"/>):
/// where it selects nothing (<see cref="AffectedAsk.SelectsNothing"/>, the one rule such a step is skipped by) the step
/// ends skipped, no leg asked; otherwise each leg chooses its units by it after its own build, and what each chose is
/// answered for the run's record (<see cref="FlowStepResult.Affected"/>), however the legs ended. A step of no work item
/// has no changes to ask of, and every test of its legs runs, its output saying why. A step that runs the run's work items
/// together (<c>filterFrom: items</c>) gives each leg what they kept on it (<see cref="FlowStepRun.Together"/>). Each red
/// leg is proved before the step answers - who broke each red test, run again with and without the item's own changes, or
/// at a step of no work item, the gate, again in its tree and without each item that selected it (<see cref="RedProof"/>) -
/// holding the step's tree until its attempt ends; each red entry of its output says each red test's verdict, and a leg
/// whose every red test was red without the item's changes too fails nothing. A work item's step keeps, under its item, how
/// each unit each leg ran came out (<see cref="FlowAffectedTests.Ran"/>): what the gate reads as the item's own result.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run went.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="tests">Tests the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="affected">Asks what a work item's own changes affect, over the view of the tree the step's tests run in.</param>
/// <param name="builds">Builds a leg whose one red test is its build, without the item's changes.</param>
/// <param name="proof">Proves who broke each red test.</param>
public sealed class TestStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, ITestLegs tests, IAgentIsolation isolation, FlowGraphSyncs graph, IItemAffected affected, IBuildLegs builds, RedProof proof)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph)
{
    /// <inheritdoc/>
    protected override bool ProvesItsRed => true;

    /// <inheritdoc/>
    /// <remarks>
    /// Each run of the proof runs the step's legs as it ran them - its exclusions and labels, its keep-going - with their red
    /// tests to run again (<see cref="TestLegsRequest.Again"/>), on the build there or building first; a leg whose one red
    /// test is its build is built alone (<see cref="IBuildLegs"/>).
    /// </remarks>
    protected override Task<FlowProof?> ProveAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, string tree, IReadOnlyList<LedgerLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(layout);

        return proof.ProveAsync(
            new RedProofAsk(place, context, run.Instance, run.Attempt, run.WorksIn, run.Step.Affected is { Length: > 0 } name ? name : null, tree, layout.InstanceDirectory(run.Instance, run.WorksIn), lines),
            (again, token) => RunAgainAsync(
                run,
                context,
                layout,
                again.Tree,
                again.Records,
                (watch, isolation) => again.Build
                    ? builds.RunAsync(
                        new BuildLegsRequest { Directory = again.Tree, LegNames = [.. again.Asks.Keys], KeepGoing = run.Step.KeepGoing == true, Watch = watch, Isolation = isolation, Priority = PriorityOf(run) },
                        RunId.New(),
                        token)
                    : tests.RunAsync(
                        new TestLegsRequest
                        {
                            Directory = again.Tree,
                            LegNames = [.. again.Asks.Keys],
                            Again = leg => again.Asks.GetValueOrDefault(leg),
                            Excludes = run.Step.Exclude,
                            Labels = run.Step.Labels,
                            SkipBuild = again.SkipBuild,
                            KeepGoing = run.Step.KeepGoing == true,
                            Watch = watch,
                            Isolation = isolation,
                            Priority = PriorityOf(run),
                        },
                        RunId.New(),
                        token),
                token),
            cancellationToken);
    }

    /// <summary>What the output of a step whose units are its work item's changes', and that is of no work item, says under <see cref="NotAskedKey"/>.</summary>
    public const string NotAsked = "it is a step of no work item, so no changes of one were asked of: every test of its legs ran";

    /// <summary>The key of a test step's output that says why it asked no work item's changes, where its units are such changes' and it could not.</summary>
    public const string NotAskedKey = "notAsked";

    /// <inheritdoc/>
    public override string Type => "test";

    /// <inheritdoc/>
    /// <remarks>
    /// Asked only of a step whose units are its work item's changes', and kept whole in the step's directory before any of
    /// its legs runs, so a reader, a check and the report read what was asked even where the step is then skipped.
    /// </remarks>
    protected override async Task<FlowStepRun> AskedAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(layout);

        if (!run.Step.FiltersByChanges)
        {
            return run;
        }

        var ask = await affected.AskAsync(place, context, run.Instance, run.WorksIn, run.Step.Affected ?? string.Empty, run.Named, cancellationToken).ConfigureAwait(false);

        if (ask is not null)
        {
            var directory = layout.InstanceDirectory(run.Instance, run.WorksIn);
            Files.CreateDirectory(directory);
            JsonStateFile.Write(Files, Path.Combine(directory, OrchestratorLayout.AffectedAskFileName), ask);
        }

        return run with { Asked = ask };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A work item's test step whose ask selects nothing - its item's changes reach no test and leave none in doubt, and no
    /// unit is named for it - ends skipped, saying why (its <c>noTests</c>, where it gives one), and what it asked is the
    /// item's choice: no leg owes one.
    /// </remarks>
    protected override FlowStepResult? NothingToRun(FlowStepRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return run.Asked is { SelectsNothing: true } ask
            ? FlowStepResult.SkippedFor(FlowStepResult.NoTestsReason(AffectedAsk.SelectsNone, run.Step.NoTests), Chosen(run, ask, lines: null, proof: null))
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A work item's test step answers what each of its legs chose, as each line kept it; a leg that ended before it chose
    /// keeps nothing, and the run's record reads that leg as owed (<see cref="FlowAffectedTogether.Of"/>). A step whose
    /// units are its item's changes' and that is of no item says, in its output, why every test of its legs ran.
    /// </remarks>
    protected override FlowStepResult Ran(FlowStepRun run, FlowStepResult result, IReadOnlyList<LedgerLine> lines)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(result);

        if (run.Asked is { } ask)
        {
            return result with { Affected = Chosen(run, ask, lines, result.Proof) };
        }

        if (run.Step.FiltersByChanges && result.Output is JsonObject said)
        {
            said[NotAskedKey] = NotAsked;
        }

        return result;
    }

    /// <summary>
    /// What a work item's test step chose, for the run's record: under the item, its name as the step's <c>affected</c>
    /// filled it, the units named for it, what its changes reach no test of, and each leg's choice as its line kept it -
    /// none owed where the ask selects nothing (<paramref name="lines"/> null) - with each named unit every leg's runner
    /// lists nothing for, where every leg chose; and how each unit each leg ran came out, each red test with what
    /// <paramref name="proof"/> made of it (<see cref="FlowAffectedRan.Of(LedgerLine, FlowProof, string)"/>). Its keeper and
    /// time are the engine's to say.
    /// </summary>
    private static FlowAffectedTests Chosen(FlowStepRun run, AffectedAsk ask, IReadOnlyList<LedgerLine>? lines, FlowProof? proof)
    {
        IReadOnlyList<AffectedLeg>? legs = lines is null ? null : [.. lines.Select(line => line.Affected).OfType<AffectedLeg>()];
        IReadOnlyList<string> nowhere = [];

        // A named unit ran nowhere only where every leg chose, and each leg's runner lists nothing for it: a leg that ended
        // before it chose may have run it.
        if (lines is not null && legs is { Count: > 0 } chosen && chosen.Count == lines.Count)
        {
            nowhere = [.. ask.Named.Select(named => named.Unit).Where(unit => chosen.All(leg => leg.Unlisted.Contains(unit, StringComparer.Ordinal)))];
        }

        return new FlowAffectedTests(ask.Item, [], run.Instance, default)
        {
            Item = ask.Item,
            Name = run.Step.Affected is { Length: > 0 } name ? name : null,
            Named = ask.Named,
            Legs = legs,
            Untested = ask.Answer.Untested,
            Nowhere = nowhere,
            Ran = [.. (lines ?? []).SelectMany(line => FlowAffectedRan.Of(line, proof, run.Instance))],
        };
    }

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
    {
        var split = ShardSplit.Of(run.Step.Shards, shard: null, isolated: false);

        return tests.RunAsync(
            new TestLegsRequest
            {
                Directory = tree,
                LegNames = LegsOf(run.Step),

                // The engine hands a step whose units are its work item's changes', or the run's work items', no filter: each
                // leg chooses by the ask after its own build - every test of it where there was no item to ask of - or is
                // given what the items kept on it.
                Filters = run.Step.Filter?.Written ?? [],
                Affected = run.Asked,
                Together = run.Together is { } together ? together.Of : null,
                Excludes = run.Step.Exclude,
                Labels = run.Step.Labels,
                SkipBuild = run.Step.SkipBuild == true,
                Split = split,
                ShardsAtOnce = split is null ? null : run.Processes,
                KeepGoing = run.Step.KeepGoing == true,
                Watch = watch,
                Isolation = isolation,
                Priority = PriorityOf(run),
            },
            RunId.New(),
            cancellationToken);
    }
}

/// <summary>
/// The <c>run</c> step: its runner run on its legs through <see cref="IRunnerLegs"/>, as the <c>run</c> command runs it,
/// with the inputs its keys filled to. A run that writes the tree (<see cref="Configuration.HarnessConfig.WritingRunners"/> names any) works in
/// the tree itself, as the step's claim of write on it says; the command's refusals of where it would write are the
/// step's too.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run went.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="runners">Runs the runner on the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
public sealed class RunStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IRunnerLegs runners, IAgentIsolation isolation, FlowGraphSyncs graph)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph)
{
    /// <inheritdoc/>
    public override string Type => "run";

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
    {
        var runner = run.Step.Runner
            ?? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{run.Instance}' is a run step that names no runner");

        return runners.RunAsync(
            new RunnerLegsRequest
            {
                Directory = tree,
                LegNames = LegsOf(run.Step),
                Runner = runner,
                Inputs = run.Step.Inputs,
                InPlace = context.Config.WritingRunners(runner).Count > 0,
                KeepGoing = run.Step.KeepGoing == true,
                Watch = watch,
                Isolation = isolation,
                Priority = PriorityOf(run),
            },
            RunId.New(),
            cancellationToken);
    }
}

/// <summary>
/// The <c>check-mutations</c> step: the arms it names - every arm the registry declares where it names none, or those
/// its <c>arms</c> expression yields, the item's own from the record its builder answered, and none where it yields none
/// - swept on its legs through <see cref="IMutationLegs"/>, as <c>check-mutations</c> sweeps them; with <c>pending</c>,
/// on each leg only the arms with no recorded pass that still holds; and on a copy of the commit its <c>base</c> names
/// where it names one - 'item' is the newest commit the run's ledger gives the item the step is one of - made and taken
/// away by the one owner of such a copy (<see cref="IWorktreeService.CreateCopyAsync"/>) under the main tree's lock, so
/// other items' folds never move the bytes under it. Each red entry names its arm.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in, and the run's ledger of its folds and commits.</param>
/// <param name="fileSystem">Keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run went.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="mutations">Sweeps the arms on the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="worktrees">Makes and takes away the copy of the commit the sweep runs on.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
public sealed class SweepStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IMutationLegs mutations, IAgentIsolation isolation, IWorktreeService worktrees, FlowGraphSyncs graph)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph)
{
    /// <inheritdoc/>
    public override string Type => "check-mutations";

    /// <summary>The word a sweep's <c>base</c> names the item's own newest commit by: the newest commit the run's ledger attributes to the item the step is one of.</summary>
    public const string ItemBase = "item";

    /// <summary>The name of the copy a sweep of <paramref name="instance"/> runs on, under the run's temporary directory: one per instance, every attempt's.</summary>
    /// <param name="instance">The sweep's instance.</param>
    public static string CopyNameOf(string instance) => $"sweep-{FlowInstanceId.DirectoryOf(instance)}";

    /// <inheritdoc/>
    /// <remarks>
    /// An <c>arms</c> expression that yielded none names no arm - the record arms nothing, or the repository keeps no
    /// registry - and the step ends done, saying so, nothing made and no leg asked: an empty list is never every arm,
    /// which only a step that names no <c>arms</c> sweeps.
    /// </remarks>
    protected override FlowStepResult? NothingToRun(FlowStepRun run)
        => FlowStepKeys.NamesOf(run.Step.Arms, run, "arms") is { Count: 0 }
            ? FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: new JsonObject
                {
                    ["passed"] = true,
                    ["exitCode"] = HarnessExit.Success,
                    ["verdicts"] = new JsonArray(),
                    ["red"] = new JsonArray(),
                    ["runDirectory"] = null,
                    ["swept"] = NothingSwept(run.Step.Arms!.Expression),
                })
            : null;

    /// <summary>What a sweep whose arms named none says in its output, its arms as the step wrote them.</summary>
    /// <param name="expression">The step's arms expression; null where it wrote an empty list out.</param>
    public static string NothingSwept(string? expression)
        => $"no arm: its arms {(expression is null ? "list is empty" : $"'{expression}' yielded none")}, so nothing was swept";

    /// <inheritdoc/>
    protected override async Task<FlowStepTree?> TreeOfAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, string tree, CancellationToken cancellationToken)
    {
        if (run.Step.Base is not { } written)
        {
            return null;
        }

        // A base the step writes and that names nothing as it starts - a template whose value is blank - is refused, never
        // read as no base at all: that would sweep the main tree as other items' folds move it, not the bytes it names.
        if (string.IsNullOrWhiteSpace(written))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{run.Instance}' sweeps a copy of the commit its base names, and its base named none as it started: it was blank. Nothing was swept.");
        }

        var named = written.Trim();

        // The item's own newest commit, as the run's ledger attributes its commits to the item the step is one of: a
        // rearm's refold and its commit are the bytes a re-run sweeps, never the first checkpoint alone.
        var (item, newest) = string.Equals(named, ItemBase, StringComparison.Ordinal)
            ? NewestCommitOfItem(layout, run.Instance)
            : (string.Empty, named);

        if (newest is not { } commit)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{run.Instance}' sweeps the arms of the item's own newest commit, and the run's ledger holds no commit of item '{item}' that was made. Nothing was swept.");
        }

        var main = context.Layout.MainCheckoutRoot;
        var path = Path.Combine(layout.TempDirectory, CopyNameOf(run.Instance));

        // The copy is made and taken away under the main tree's lock, for its making writes into the repository's git
        // directory as a fold's commit does; the sweep itself runs on the frozen bytes, holding nothing. The one owner
        // makes it, taking away first a copy an earlier attempt of this instance left - a stop, a pause or a crash.
        using (await MainTreeWriteLock.HoldAsync(main, cancellationToken).ConfigureAwait(false) ?? throw new OperationCanceledException(cancellationToken))
        {
            var made = await worktrees.CreateCopyAsync(main, path, commit, cancellationToken).ConfigureAwait(false);

            if (!made.Succeeded)
            {
                throw new HarnessException(
                    made.Outcome.ExitCode,
                    $"'{run.Instance}' could not make its copy of commit '{commit}' to sweep on: {made.Outcome.Message.TrimEnd('.')}. Nothing was swept.");
            }
        }

        return new FlowStepTree(
            path,
            async () =>
            {
                // Taken away whatever ended the legs - a stop or a pause among them - so nothing of the step's own token
                // reaches it: the lock is waited for, and the removal is never interrupted.
                using (await MainTreeWriteLock.HoldAsync(main, CancellationToken.None).ConfigureAwait(false))
                {
                    var removed = await worktrees.RemoveCopyAsync(main, path).ConfigureAwait(false);

                    return removed.Succeeded ? null : removed.Outcome.Message;
                }
            });
    }

    /// <summary>
    /// The work item <paramref name="instance"/> is a step of, whichever instances carry it (<see cref="FlowItems"/>), and
    /// the newest commit that took a fold the run's ledger attributes to a step of it: null where it holds none.
    /// </summary>
    private (string Item, string? Commit) NewestCommitOfItem(OrchestratorLayout layout, string instance)
    {
        var items = FlowItems.Of(Store.ReadFlow(layout));
        var item = items.ItemOf(instance) ?? instance;

        return (item, FoldLedger.CommitsOf(Store.ReadFolds(layout), step => (items.ItemOf(step) ?? step) == item).LastOrDefault());
    }

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
        => mutations.RunAsync(
            new MutationLegsRequest
            {
                Directory = tree,
                LegNames = LegsOf(run.Step),
                ArmNames = FlowStepKeys.NamesOf(run.Step.Arms, run, "arms"),
                Pending = run.Step.Pending == true,
                Watch = watch,
                Isolation = isolation,
                Priority = PriorityOf(run),
            },
            RunId.New(),
            cancellationToken);

    /// <inheritdoc/>
    /// <remarks>The workers its arms are swept in, kept in the slot for them of the tree the leg works in.</remarks>
    protected override IReadOnlyList<string> WritesBeside(string legTree) => [Path.Combine(legTree, HarnessLayout.MutationsDirectoryName)];
}

/// <summary>
/// A tree of its own that a step's legs work on, made where they start and taken away when they are done with it: the
/// copy of a commit an item's own sweep runs on, so other items' folds never move the bytes under it. What could not be
/// taken away is said in the step's output; an attempt that never took it away - a crash - leaves it for the next
/// attempt's making, which takes it away first, or for the run's deletion.
/// </summary>
/// <param name="Path">The copy's directory, a detached worktree of the commit it was made of.</param>
/// <param name="takeAway">Takes the copy away, called once the step is done with it, however its legs ended; answers what was left, or null.</param>
public sealed class FlowStepTree(string Path, Func<Task<string?>> takeAway)
{
    /// <summary>The copy's directory.</summary>
    public string Path { get; } = Path;

    /// <summary>Takes the copy away, never interrupted; why it could not be, or null where it was.</summary>
    public Task<string?> TakeAwayAsync() => takeAway();
}
