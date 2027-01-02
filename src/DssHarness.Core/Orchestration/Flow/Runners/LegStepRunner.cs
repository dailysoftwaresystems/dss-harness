using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Runners;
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
/// an agent's leg tool calls' owner too): under a process scope recorded in the step's directory, and the ledger kept
/// there as the legs' run begins and as it ends, with - for a step in an agent's worktree - the log of each red leg's phase that did not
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
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records in its directory the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="outputs">Fills in what a project's build makes where the configuration does not say it; null for a type that leaves it to its person.</param>
/// <param name="git">Reads what the tree its legs test holds; null for a type that keeps none of it.</param>
/// <param name="changes">Tells whether the step's work item changed the file a refusal names (<see cref="LegStepRunner.MendInAsync"/>); null where nothing is asked of it.</param>
public abstract class LegStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IAgentIsolation isolation, FlowGraphSyncs graph, BuildOutputsFill? outputs = null, Git.IGitClient? git = null, ItemChanges? changes = null) : IFlowStepTypeRunner, IFlowHandoffRunner
{
    private readonly FlowStepLegs _legs = new(fileSystem, output, children, isolation, git);

    /// <summary>Reads the run's records - the agent a step works in, and the folds and commits its ledger attributes to an item.</summary>
    protected OrchestrationStore Store => store;

    /// <summary>Says what the step cannot say in its own output.</summary>
    protected IHarnessOutput Says => output;

    /// <summary>Reads and writes the files of the tree a step works in.</summary>
    protected IFileSystem Files => fileSystem;

    /// <summary>
    /// The judgment of the places a value an agent produced names in <paramref name="tree"/> (<see cref="Agents.Runtime.AgentValuePlaces"/>),
    /// on the ground of such values (<see cref="Agents.Policy.AgentStepGround.OfAgentValues"/>) under the configuration and
    /// this machine's places no agent reaches, read as the isolation reads them - built once, where a path is first asked.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="tree">The tree the step's legs run in.</param>
    /// <param name="cancellationToken">Stops what building it asks.</param>
    protected Func<string, PathAccess, string?> AgentValuePlacesIn(HarnessContext context, string tree, CancellationToken cancellationToken)
        => Agents.Runtime.AgentValuePlaces.In(fileSystem, platform, isolation, context, tree, cancellationToken).Refusal;

    /// <inheritdoc/>
    public abstract string Type { get; }

    /// <inheritdoc/>
    /// <remarks>
    /// What the step asks for itself around its legs - what its item changed, a copy for them - and git gave no answer to, or
    /// the system had no room to start, ends it unmeasured, to be run again (<see cref="Unanswered.Ending"/>): never as a
    /// red leg, whose code git's failure may share and whose mending would be asked of an agent. Only until its legs have told
    /// what they reached: from then on the step ends by that, and what the machine does not answer after is said beside it.
    /// </remarks>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var told = new LegsTold();

        try
        {
            return await RunAskedAsync(run, told, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception raised) when (!told.Any && (KnownCauses.Answerable(raised) || raised is ProgramStartException) && Unanswered.Ending(raised) is { } ending)
        {
            throw ending;
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            if (run.Ids.ItemOrNone(run.Instance) is null || EndMends.Of(refused) is not { File: not null } mend)
            {
                throw;
            }

            // Refused before a leg ran for a file of the tree: whether the step's own work item broke it is asked here, where its changes are told.
            var (place, context) = await PlaceOfAsync(run, cancellationToken).ConfigureAwait(false);

            return FlowStepResult.Refused(refused) with { Cause = EndMends.CauseOf(await MendInAsync(run, place, context, mend, cancellationToken).ConfigureAwait(false)) };
        }
    }

    /// <summary>Whether a leg of the step has told what it reached.</summary>
    private sealed class LegsTold
    {
        /// <summary>One has: nothing the step meets after is read as none of it having run.</summary>
        public bool Any { get; set; }
    }

    /// <summary>
    /// What <paramref name="asked"/> answers once the step's legs have told what they reached, or why the machine did not
    /// answer it (<see cref="Unanswered"/>): their results stand whatever is not known after them. Anything else is raised.
    /// </summary>
    private static async Task<(T? Answer, string? Untold)> AfterTheLegsAsync<T>(Func<Task<T?>> asked)
        where T : class
    {
        try
        {
            return (await asked().ConfigureAwait(false), null);
        }
        catch (Exception raised) when ((KnownCauses.Answerable(raised) || raised is ProgramStartException) && Unanswered.Ending(raised) is not null)
        {
            return (null, HarnessException.CauseOf(raised));
        }
    }

    /// <summary>The step, from its place to its legs' end (<see cref="RunAsync"/>).</summary>
    private async Task<FlowStepResult> RunAskedAsync(FlowStepRun run, LegsTold told, CancellationToken cancellationToken)
    {
        var (place, context) = await PlaceOfAsync(run, cancellationToken).ConfigureAwait(false);
        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var tree = place.Repository;

        if (run.Step.In is { } named)
        {
            // The tree is the worktree of the agent the step's create-agent made, which the step waited for: one that
            // is gone, or never had one, has no tree for its legs, and the step is not run.
            if (run.WorksIn is not { } agent)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.InternalError, $"'{run.Spelling}' works in the agent '{named}' makes, and the run has made none for it");
            }

            if (store.ReadAgent(layout, agent) is not { State: AgentStates.Live } record || AgentWorktrees.WorkedIn(fileSystem, record, context.Layout) is not { } worktree)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"'{run.Spelling}' works in agent '{agent}' of '{place.Run}', which has no worktree for its legs to run in. Nothing was run.");
            }

            tree = worktree;
        }

        // What config.json is to hold is written, and a person's answer to it taken, before any leg runs again.
        if (outputs is not null && run.Step.In is null
            && (await outputs.BeganAsync(run, place, context, layout, cancellationToken).ConfigureAwait(false)
                ?? await outputs.Compilers.AnsweredAsync(run, place, context, layout, cancellationToken).ConfigureAwait(false)) is { } answered)
        {
            return answered;
        }

        // What a type asks before any leg runs - a work item's test step, what its item's changes affect - is asked once,
        // here, and handed on to its legs.
        run = await AskedAsync(run, place, context, layout, cancellationToken).ConfigureAwait(false);

        // A type with nothing to run - a sweep whose arms expression yielded none, a work item's test step whose ask
        // selects nothing - ends here, saying so: nothing is made and no leg is asked.
        if (NothingToRun(run, context, tree) is { } nothing)
        {
            return nothing;
        }

        // A type whose legs work on a copy of their own - a sweep of an item's own arms, on the bytes its fold landed
        // as - makes it here, and it goes when the legs are done with it, however they ended: a stop or a pause among
        // them, which ends only a wait for the main tree's lock, never the taking away once held. What could not be taken
        // away is said in the step's output. One that cannot make its copy - no commit of the item's in the ledger, a worktree git refused - is
        // refused, nothing run.
        FlowStepTree? copy;

        try
        {
            copy = await TreeOfAsync(run, place, context, layout, tree, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return FlowStepResult.Refused(Unanswered.Ending(refused) ?? refused);
        }

        if (copy is null)
        {
            return await RunLegsInAsync(run, place, graphed: true, told, context, layout, tree, cancellationToken).ConfigureAwait(false);
        }

        FlowStepResult result;

        try
        {
            result = await RunLegsInAsync(run, place, graphed: false, told, context, layout, copy.Path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ending)
        {
            // Taken away however the legs ended; what its taking away raises is raised beside what ended them, neither
            // hiding the other - a place it stopped at, or any other failure - save the step's stop ending its wait for
            // the main tree's lock, which says nothing what ended the legs does not.
            try
            {
                _ = await copy.TakeAwayAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (UntoldPathException untold)
            {
                throw KnownCauses.Beside(ending, untold);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The step's stop ended the wait for the lock: the copy is left for the next attempt, and what ended
                // the legs stands.
            }
            catch (Exception failed)
            {
                throw KnownCauses.BesideFailure(ending, failed);
            }

            throw;
        }

        var (left, unleft) = await AfterTheLegsAsync(() => copy.TakeAwayAsync(cancellationToken)).ConfigureAwait(false);

        if (result.Output is JsonObject said)
        {
            said["copy"] = new JsonObject { ["path"] = copy.Path, ["left"] = left ?? unleft };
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
    /// <param name="told">Told once a leg has said what it reached.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="tree">The tree the legs work in.</param>
    /// <param name="cancellationToken">Stops the legs.</param>
    private async Task<FlowStepResult> RunLegsInAsync(FlowStepRun run, FlowRunPlace place, bool graphed, LegsTold told, HarnessContext context, OrchestratorLayout layout, string tree, CancellationToken cancellationToken)
    {
        // The legs run as every step of the engine runs them: the isolation their work is held inside decided before
        // anything of the step starts - where it is required and this machine has none, no leg runs - under the step's
        // process scope, and the ledger kept in the step's directory, with each red leg's failing log in an agent's worktree
        // and each red leg's digest joined to the declarations of the run's graph of the tree, where it keeps one. A type
        // that proves its red legs holds its tree until its attempt ends: what the proof reads of it is what its legs ran on.
        var watch = new StepWatch(run.Events, letsTheTreeGo: !ProvesItsRed);
        var directory = layout.InstanceDirectory(fileSystem, run.Instance, run.WorksIn);
        var request = new FlowStepLegsRequest(context.Config, context.Layout.MainCheckoutRoot, tree, directory, directory, RedLogs: run.WorksIn is not null, $"'{run.Spelling}'", Type)
        {
            Attempt = run.Attempt,
            KeepsTree = ProvesItsRed && run.WorksIn is not null,
            WritesBeside = WritesBeside,
            Declarations = !graphed ? null : (files, token) => graph.DeclarationsAsync(run, place, context, files, token),
        };
        FlowStepLegsRan ran;

        try
        {
            ran = await _legs.RunAsync(
                request,
                watch,
                async (legIsolation, kept) =>
                {
                    var reached = await RunLegsAsync(run, context, tree, kept, legIsolation, cancellationToken).ConfigureAwait(false);
                    told.Any = reached.Report.Lines.Count > 0;
                    return reached;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException deep) when (KnownCauses.Answerable(deep) && deep.PathTooLong)
        {
            // A leg's own copy a path in which is too long for this machine: found before any leg ran, and no fault of what the step is to show.
            return Ran(run, FlowStepRunners.TooLong(run, "a leg's copy of its tree cannot be made", deep.Message, "have the leg work in the tree itself, as --in-place does for a command, by its localCopy, or defaults.localCopy, false", run.WorksIn is not null), []);
        }

        if (ran.Result is not { } result)
        {
            return Ran(run, FlowStepResult.Ended(passed: false, HarnessExit.ToolMissing, ran.Refusal!), []);
        }

        RedLog? LogOf(LedgerLine line, string? phase) => _legs.RedLogOf(line, phase, request, log => log, (_, _) => Agents.Runtime.KeptResults.EntryId(run.Instance, line.Leg));

        var (output, digests) = Answered(result, arms: Type == "check-mutations", LogOf);
        output["isolation"] = ran.Isolation;
        var lines = result.Report.Lines;

        // What each leg did, for the attempt's measure: however the run ended, every line it kept is the attempt's.
        var account = new FlowStepAttempt(run.Attempt, Legs: [.. lines.Select(FlowStepLeg.Of)]);

        // A run something other than its legs ended - refused, cut off, a leg it placed left with no line - ends the step
        // with the run's own code: its ledger holds only what its legs reached, which says nothing of what ended it. One an
        // end raised ended is handed on as every refusal raised is (FlowStepResult.Refused): what that end carries - a place,
        // what a stop left, what was met beside a stop - read off it, never dropped with words the step's end may replace. A
        // run its legs ended - none could run, another run owns its records - is read by its legs' verdicts like any other.
        if (FlowStepLegs.EndedOutsideItsLegs(result, watch.PlacedLegs))
        {
            var ended = result.EndedBy is { } raised
                ? FlowStepResult.Refused(lines.Count == 0 ? Unanswered.Ending(raised) ?? raised : raised, output: output)
                : FlowStepResult.Ended(passed: false, result.ExitCode, result.Message, output);

            var refused = result.EndedBy is { } by ? await MendInAsync(run, place, context, EndMends.Of(by), cancellationToken).ConfigureAwait(false) : null;

            return Ran(run, ended with { Cause = result.Cause is not OutcomeCause.None ? result.Cause : refused is not null ? EndMends.CauseOf(refused) : ended.Cause, Attempt = account, RedDigests = digests }, lines);
        }

        // The coordinator decides the step by each leg's verdict; what is said beside them is what those verdicts say,
        // never the command's own code, which ranks them otherwise.
        var other = outputs?.Compilers.LegsOf(context, tree, lines);
        var legs = new List<FlowLeg>(lines.Count);

        foreach (var line in lines)
        {
            legs.Add(new FlowLeg(line.Leg, line.Verdict)
            {
                Lacks = line.Lacks,
                OtherCompiler = other?.Contains(line.Leg) == true,
                Mend = await MendInAsync(run, place, context, line.Mend, cancellationToken).ConfigureAwait(false),
                Said = line.Detail is { Length: > 0 } detail ? detail : null,
            });
        }

        var deciding = legs.Where(leg => FlowLegVerdicts.ClassOf(leg.Verdict) != FlowLegClass.None).ToList();

        // Red for the compiler alone, which no work on the code mends: a person is asked, in the main checkout, whose configuration it is.
        if (graphed && run.Step.In is null && WorkflowStepTypes.FailsOnRed(run.Step)
            && FlowLegVerdicts.OfClass(legs, FlowLegClass.Red) is [_, ..] reds && reds.All(leg => leg.OtherCompiler))
        {
            return Ran(run, CompilerIdFill.Asked(run, context, lines) with { Output = output, RedDigests = digests, Legs = legs, Attempt = account }, lines);
        }

        // A sweep none of whose workers can be made for the machine's path limit, which no time and no step of the run frees: a person is asked, once nothing red is to be put right first.
        if (lines.FirstOrDefault(line => line.PathTooLong) is { } shut && FlowLegVerdicts.OfClass(legs, FlowLegClass.Red).Count == 0)
        {
            return Ran(
                run,
                FlowStepRunners.TooLong(run, $"no mutation worker of leg '{shut.Leg}' can be made", shut.Detail, also: null, run.WorksIn is not null) with { Output = output, RedDigests = digests, Legs = legs, Attempt = account },
                lines);
        }

        // Who broke each red test, proved before the step answers, with the tree still held: a stop while it is proved cuts
        // the attempt as a stop while its legs run does, and the next attempt proves again from the start.
        FlowProof? proof = null;
        IReadOnlyList<FlowPreExistingReport> older = [];

        if (ProvesItsRed)
        {
            try
            {
                (proof, var unproved) = await AfterTheLegsAsync(() => ProveAsync(run, place, context, layout, tree, lines, cancellationToken)).ConfigureAwait(false);

                if (unproved is not null)
                {
                    Says.Warn(Type, $"'{run.Spelling}': who broke its red tests could not be told: {unproved}");
                }
            }
            catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
            {
                // What the stop left of the proof's making is said after the step's own words, and carried on as every
                // step's stop is, never dropped with it.
                return Ran(
                    run,
                    FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, StoppedLeavingException.Told(StoppedWhileProving, stopped), output) with
                    {
                        Cause = result.Cause,
                        Attempt = account,
                        RedDigests = digests,
                        StopLeft = StoppedLeavingException.SaidOf(stopped),
                    },
                    lines);
            }

            if (proof is { Ended: true, Item: not null } && proof.Counted[FlowProofVerdicts.Before] > 0)
            {
                // What was red before the item's work is counted and not handed: who mends the item's reds starts from those.
                output["red"] = RedOf(lines.Select(line => RedProof.WithOlder(line, proof)), arms: false, LogOf).Red;
            }

            RedProof.Tell(output, proof, proof is null ? null : Path.Combine(directory, OrchestratorLayout.ProofFileName), run.Ids);
            older = proof is null || run.Step.OnPreExisting is null ? [] : OlderReds.Of(proof, lines, Path.Combine(directory, OrchestratorLayout.ProofFileName));
            OlderReds.Tell(output, older);
        }

        // A leg whose project declares nothing its build makes, where nothing red is to be put right first: the run fills it
        // in, or asks. Only in the main checkout, whose configuration it is: an agent's tree has the one it was made with.
        if (outputs is not null && graphed && run.Step.In is null && result.RunDirectory is { } records
            && lines.Any(line => line.Lacks == BuildLacks.Undeclared) && FlowLegVerdicts.OfClass(legs, FlowLegClass.Red).Count == 0)
        {
            FlowStepResult? filled;

            try
            {
                filled = await outputs.FillAsync(run, place, context, layout, lines, records, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception raised) when ((KnownCauses.Answerable(raised) || raised is ProgramStartException) && Unanswered.Ending(raised) is { } ending)
            {
                // No leg is red, and what the run was about to put right itself is asked of nobody: the step runs again, and
                // what it met - a commit made whose id could not be read among it - is said and settled then.
                filled = FlowStepResult.Refused(ending);
            }

            if (filled is not null)
            {
                return Ran(run, filled with { Output = output, RedDigests = digests, Legs = legs, Attempt = account }, lines);
            }
        }

        return Ran(
            run,
            new FlowStepResult
            {
                Asked = null,
                Passed = output["passed"]!.GetValue<bool>(),
                Exit = deciding.Count == 0 ? HarnessExit.Success : FlowLegVerdicts.CodeOf(FlowLegVerdicts.Worst(deciding)!.Value),
                Output = output,
                RedDigests = digests,
                Legs = legs,
                Cause = result.Cause,
                HeldBy = legs.Select(leg => leg.Mend?.Hold).FirstOrDefault(hold => hold is not null),
                Attempt = account,
                Proof = proof,
                PreExisting = older,
            },
            lines);
    }

    /// <summary>
    /// <paramref name="said"/>, as it stands for this step: a refusal a file of the tree caused is the code's where the step's work item changed that
    /// file itself, and a person's where it was so before. As it was where no file is named, where the step is of no work item, and where what the
    /// item changed cannot be told: then a person is asked, never an agent paid.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="said">The mark of the leg's line, or of what ended the whole run.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    internal async Task<EndMend?> MendInAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, EndMend? said, CancellationToken cancellationToken)
    {
        if (said is not { By: EndMendedBy.Person, File: { } file } || changes is null || run.Ids.ItemOrNone(run.Instance) is not { } item)
        {
            return said;
        }

        try
        {
            var changed = (await changes.PathsAsync(place, context, [item], run.Items, cancellationToken).ConfigureAwait(false))[item].Files;

            return changed.Any(path => string.Equals(path.Path, file, StringComparison.Ordinal)) ? said with { By = EndMendedBy.Code } : said;
        }
        catch (Exception raised) when (KnownCauses.Answerable(raised) || KnownCauses.FileFailure(raised) || raised is ProgramStartException)
        {
            Says.Warn(Type, $"'{run.Spelling}': whether its work item changed '{file}' could not be told, so a person is asked: {ReportText.Sentence(raised.Message)}");
            return said;
        }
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

        var directory = layout.InstanceDirectory(fileSystem, run.Instance, run.WorksIn);
        var request = new FlowStepLegsRequest(context.Config, context.Layout.MainCheckoutRoot, tree, directory, records, RedLogs: false, $"'{run.Spelling}'", Type)
        {
            Attempt = run.Attempt,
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
    /// read its runner's answer: the run the ledger in the step's directory names, read back as the cut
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
    /// under <paramref name="layout"/>'s directory for the step: the lines it holds, where its legs' run wrote it whole - and where it holds none, as it is
    /// written as the run begins (<see cref="FlowStepLegs"/>), those the record of the run it names holds (<see cref="RunLog"/>),
    /// one as each leg ended. All are read by the ledger's own reader (<see cref="LedgerDocument"/>), each a leg that ended, as
    /// its measure keeps it (<see cref="FlowStepLeg.Of"/>); and the attempt closed where its legs' work stopped - the latest the ledger was written
    /// and any record of the run it names was, each phase's log as it was written among them. Null where the directory holds
    /// no ledger, one that does not name the attempt (<see cref="FlowStepLedgers"/>), or one that does not read, or the run's record does not - a line's digest among them: nothing of the attempt is taken then, and its run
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

        var ledger = LedgerOf(fileSystem, layout, run.Instance, run.WorksIn);

        if (fileSystem.KindOf(ledger) != PathKind.File)
        {
            return null;
        }

        try
        {
            // The ledger as the step's legs' run kept it: written as the run began, naming it, and whole at its end. One that does
            // not name this attempt is not its own, and nothing its run kept is looked at.
            var document = LedgerDocument.Read(fileSystem.ReadAllText(ledger)) ?? throw new JsonException("the step's ledger is JSON's null");

            if (!FlowStepLedgers.IsOf(document.Attempt, run.Attempt))
            {
                return null;
            }

            if (document is { Legs: null or { Count: 0 }, RunDirectory: { } kept })
            {
                document = document with { Legs = [.. RunLog.Read(fileSystem, kept).Lines.Where(line => line.Kind == RunLogKind.Ended).Select(line => LedgerDocument.ReadLeg(line.Line!))] };
            }

            var lines = document.Report(said => said, durationWarningFactor: 0).Lines;
            var written = new DateTimeOffset(fileSystem.LastWriteTimeUtc(ledger), TimeSpan.Zero);
            var stopped = document.RunDirectory is { } records && LastWrittenUnder(fileSystem, records) is { } moved && moved > written ? moved : written;

            return new FlowCutAttempt(new FlowStepAttempt(run.Attempt, Legs: lines.Count == 0 ? null : [.. lines.Select(FlowStepLeg.Of)]), [], stopped) { NamesItsAttempt = true };
        }
        catch (Exception failed) when (KnownCauses.FileFailure(failed) || failed is JsonException or InvalidOperationException || KnownCauses.Answerable(failed))
        {
            // A ledger that cannot be read, or its run's record, is no account of the attempt: nothing of it is taken, not even its time, and
            // the resume is not stopped by a record the crash tore.
            return null;
        }
    }

    /// <summary>
    /// The ledger the step <paramref name="instance"/> keeps in its directory under <paramref name="layout"/>
    /// (<see cref="OrchestratorLayout.StepLedgerFileName"/>), its legs' run writing it as it begins and whole at its end: the one
    /// place every reader of a leg step's ledger finds it.
    /// </summary>
    /// <param name="fileSystem">Tells which directory is the step's.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="worksIn">The agent it works in; null where it names none.</param>
    internal static string LedgerOf(IFileSystem fileSystem, OrchestratorLayout layout, string instance, string? worksIn)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return Path.Combine(layout.InstanceDirectory(fileSystem, instance, worksIn), OrchestratorLayout.StepLedgerFileName);
    }

    /// <summary>
    /// The digest of each leg of the step <paramref name="instance"/>, whole, by the leg's name, as the ledger it keeps
    /// (<see cref="LedgerOf"/>) holds it - read by the ledger's own reader (<see cref="LedgerDocument"/>): the digests whose
    /// roots the step's output's red entries hand (<see cref="LegRedEntry"/>), for a conversation handed those entries to keep
    /// whole where its <c>read_result</c> reads an item of them by id. Where the ledger is not there or does not read - a crash
    /// tore it - none, and why (<see cref="LedgerDigests"/>), for the conversation to be told beside the entries.
    /// </summary>
    /// <param name="fileSystem">Reads the ledger.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="instance">The step's instance.</param>
    /// <param name="worksIn">The agent it works in; null where it names none.</param>
    internal static LedgerDigests DigestsOf(IFileSystem fileSystem, OrchestratorLayout layout, string instance, string? worksIn)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var ledger = LedgerOf(fileSystem, layout, instance, worksIn);
        var digests = new Dictionary<string, (ResultDigest? Digest, IReadOnlyList<string> Lines)>(StringComparer.Ordinal);

        if (fileSystem.KindOf(ledger) != PathKind.File)
        {
            return LedgerDigests.Unread("its step's ledger is there no more");
        }

        try
        {
            foreach (var line in (LedgerDocument.Read(fileSystem.ReadAllText(ledger))?.Report(said => said, durationWarningFactor: 0).Lines ?? []))
            {
                digests[line.Leg] = (line.Digest, line.LogTail);
            }
        }
        catch (Exception failed) when (KnownCauses.FileFailure(failed) || failed is JsonException or InvalidOperationException)
        {
            // A ledger that cannot be read hands no digest whole: the entries' roots stand, their items read by no id.
            return LedgerDigests.Unread($"its step's ledger does not read: {DigestKept.WhyUnread(failed)}");
        }

        return LedgerDigests.Held(digests);
    }

    /// <summary>
    /// When anything under <paramref name="directory"/> - a run's records - was last written, in one walk; null where it
    /// holds nothing, or is not there.
    /// </summary>
    private static DateTimeOffset? LastWrittenUnder(IFileSystem fileSystem, string directory)
    {
        if (!fileSystem.IsDirectoryOrUnlooked(directory))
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
    /// <param name="context">The repository and its configuration, as the main checkout reads them.</param>
    /// <param name="tree">The tree the step's legs run in.</param>
    protected virtual FlowStepResult? NothingToRun(FlowStepRun run, HarnessContext context, string tree) => null;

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

        return run.Place is { } place ? FlowUse.PriorityOf(place.Definition, run.DeclaredIn(place.Definition)) : DispatchOrder.LeastPriority;
    }

    /// <summary>
    /// What a leg step answers: whether every leg passed, the command's own code, each leg's verdict, the red legs alone -
    /// each with the phase that did not pass, the ledger's line for it, the digest of what it printed with the raw lines
    /// beside it the digest does not hold, and the log that phase wrote, whose lines the digest's ranges number; or of a
    /// sweep each arm that is not as its registry says - and where the run's records are.
    /// </summary>
    /// <param name="result">What the legs reached.</param>
    /// <param name="arms">Whether the step is a sweep, whose red entries each name their arm.</param>
    /// <param name="logOf">A red leg's log of a phase it did not pass, as it is on this machine; null where it is on none. None where not given.</param>
    internal static JsonObject Output(LegRunResult result, bool arms, Func<LedgerLine, string?, RedLog?>? logOf = null)
        => Answered(result, arms, logOf).Output;

    /// <summary>
    /// What a leg step answers (<see cref="Output"/>), with the typed digest of each of its red entries, one for each in
    /// their order (<see cref="FlowStepResult.RedDigests"/>).
    /// </summary>
    private static (JsonObject Output, IReadOnlyList<ResultDigest?> RedDigests) Answered(LegRunResult result, bool arms, Func<LedgerLine, string?, RedLog?>? logOf)
    {
        ArgumentNullException.ThrowIfNull(result);

        var lines = result.Report.Lines;
        var (red, digests) = RedOf(lines, arms, logOf);

        return (new JsonObject
        {
            ["passed"] = !result.Stopped && !result.Cancelled && lines.Count > 0 && lines.All(line => FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.None),
            ["exitCode"] = result.ExitCode,
            ["verdicts"] = new JsonArray([.. lines.Select(line => (JsonNode)new JsonObject { ["leg"] = line.Leg, ["verdict"] = Verdicts.Display(line.Verdict) })]),
            ["red"] = red,
            ["runDirectory"] = result.RunDirectory,
        }, digests);
    }

    /// <summary>The red entries of <paramref name="lines"/>, in their order, and the digest each was made from.</summary>
    private static (JsonArray Red, IReadOnlyList<ResultDigest?> Digests) RedOf(IEnumerable<LedgerLine> lines, bool arms, Func<LedgerLine, string?, RedLog?>? logOf)
    {
        var red = new JsonArray();
        var digests = new List<ResultDigest?>();

        foreach (var line in lines.Where(line => FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.Red))
        {
            foreach (var (entry, digest) in LegRedEntry.Digested(line, arms, logOf))
            {
                red.Add(entry);
                digests.Add(digest);
            }
        }

        return (red, digests);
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
        /// <remarks>Nothing the engine is told: where a leg's tries are kept is the run's own record's to say (<see cref="RunLog"/>).</remarks>
        public void OutagesKept(string leg, string record)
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
    /// What holds a machine step's legs back, from each stage of their admission: when one leg is held is
    /// <see cref="LegHold"/>'s to say. The step is held while
    /// every leg it placed that has not ended is held, on what each of them waits on, and - where what they wait on is the
    /// machine's queue - behind who stands ahead there, joined over every unit that waits.
    /// </summary>
    internal sealed class StepHold
    {
        private readonly Dictionary<string, LegHold> _legs = new(StringComparer.Ordinal);

        /// <summary>Where each thing that asks first stood among all of them: the order those ahead of it are said in.</summary>
        private readonly Dictionary<string, int> _order = new(StringComparer.Ordinal);

        /// <summary>The run placed <paramref name="legs"/>.</summary>
        public void Placed(IEnumerable<string> legs)
        {
            foreach (var leg in legs)
            {
                _ = Of(leg);
            }
        }

        /// <summary><paramref name="leg"/> ended: nothing of it waits or holds a slot any more.</summary>
        public void Ended(string leg) => Of(leg).End();

        /// <summary><paramref name="asking"/>, of <paramref name="leg"/>, reached what <paramref name="told"/> says of its admission.</summary>
        public void Admitting(string leg, string asking, AdmissionTold told)
        {
            _ = _order.TryAdd(asking, _order.Count);
            Of(leg).Tell(asking, told);
        }

        /// <summary>
        /// What holds the step's legs back now: what the machine holds every leg still to run back for (<see cref="LegHold"/>),
        /// as <see cref="FlowWaits"/> names each, in the order of <see cref="AdmissionStage"/>, and who stands ahead in its
        /// queue, joined over every unit of those legs waiting there - each class once, its tenants in the order each first
        /// stands. Both are empty where a leg of the step runs, or a unit of one, or none is left to: nothing holds the step
        /// back then, whoever stands ahead of a unit of it still in line.
        /// </summary>
        public (IReadOnlyList<string> On, IReadOnlyList<QueueAhead> Ahead) Held()
        {
            var left = _legs.Values.Where(leg => !leg.Ended).ToList();

            // A leg still to run with nothing of it waiting runs, or has yet to ask, and the step is not held.
            if (left.Count == 0 || left.Any(leg => !leg.Held))
            {
                return ([], []);
            }

            var ahead = left.SelectMany(leg => leg.Asking)
                .Where(asking => asking.Value is { Stage: AdmissionStage.Queue, Ahead: not null })
                .OrderBy(asking => _order[asking.Key])
                .Select(asking => asking.Value.Ahead!);

            return ([.. left.SelectMany(leg => leg.Stages).Distinct().Order().Select(Words)], QueueAhead.Joined([.. ahead]));
        }

        private LegHold Of(string leg)
        {
            if (!_legs.TryGetValue(leg, out var hold))
            {
                _legs.Add(leg, hold = new LegHold(leg));
            }

            return hold;
        }

        /// <summary>The words a record says a wait on <paramref name="stage"/> by.</summary>
        private static string Words(AdmissionStage stage) => stage switch
        {
            AdmissionStage.Queue => FlowWaits.MachineQueue,
            AdmissionStage.Memory => FlowWaits.MachineMemory,
            AdmissionStage.Room => FlowWaits.MachineRoom,
            AdmissionStage.Lock => FlowWaits.AnotherRun,
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Only a wait's stage is said as a wait."),
        };
    }
}

/// <summary>The <c>build</c> step: its legs built through <see cref="IBuildLegs"/>, as the <c>build</c> command builds them.</summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="builds">Builds the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="outputs">Fills in what a project's build makes where the configuration does not say it.</param>
/// <param name="changes">Tells whether the step's work item changed the file a refusal names (<see cref="LegStepRunner.MendInAsync"/>); null where nothing is asked of it.</param>
public sealed class BuildStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IBuildLegs builds, IAgentIsolation isolation, FlowGraphSyncs graph, BuildOutputsFill? outputs = null, ItemChanges? changes = null)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph, outputs, changes: changes)
{
    /// <inheritdoc/>
    public override string Type => "build";

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
        => builds.RunAsync(
            new BuildLegsRequest { Directory = tree, LegNames = LegsOf(run.Step), KeepGoing = run.Step.KeepGoing == true, Watch = watch, WaitsForLocks = true, Isolation = isolation, Priority = PriorityOf(run) },
            RunId.New(),
            cancellationToken);
}

/// <summary>
/// The <c>test</c> step: its legs built, unless it says <c>skipBuild</c>, and tested through <see cref="ITestLegs"/>, as
/// the <c>test</c> command does - with its filter as a person wrote it out as a list, given each leg's runner as written,
/// or the names its expression read where the step started, an agent's, found in each leg's listing and never given to
/// its runner as text (<see cref="FlowStepRun.Names"/>) - none where its filterWhen read false - and the exclusions and
/// labels its keys filled to, each left out where it filled to nothing. A step whose units are its work item's changes'
/// (<c>filterFrom: changes</c> or <c>both</c>) asks, before any leg runs, what the item's own changes affect
/// (<see cref="IItemAffected"/>), with the units named for the item and a list its filter wrote out, given each leg's
/// runner as written (<see cref="AffectedAsk.Filters"/>), and keeps the ask in its directory (<see cref="OrchestratorLayout.AffectedAskFileName"/>):
/// where it selects nothing on any leg (<see cref="AffectedRunners.SelectsNothing"/>, the one rule such a step is skipped by) the step
/// ends skipped, no leg asked; otherwise each leg chooses its units by it after its own build, and what each chose is
/// answered for the run's record (<see cref="FlowStepResult.Affected"/>), however the legs ended. A step of no work item
/// has no changes to ask of, and every test of its legs runs, its output saying why. A step that runs the run's work items
/// together (<c>filterFrom: items</c>) gives each leg what they kept on it (<see cref="FlowStepRun.Together"/>), and so does
/// one whose filter read what is not known: each leg whole for it,
/// saying why (<see cref="FlowAffectedTestsFile.WholeFor"/>). Each red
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
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="tests">Tests the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="affected">Asks what a work item's own changes affect, over the view of the tree the step's tests run in.</param>
/// <param name="builds">Builds a leg whose one red test is its build, without the item's changes.</param>
/// <param name="proof">Proves who broke each red test.</param>
/// <param name="outputs">Fills in what a project's build makes where the configuration does not say it.</param>
/// <param name="git">Reads what an agent's worktree holds as its tests run (<see cref="LegTreeStand"/>).</param>
/// <param name="treeRooms">The room on the disk the copy red tests are run again in takes; null asks for none.</param>
/// <param name="clock">What a wait for that room is spaced by.</param>
/// <param name="changes">Tells whether the step's work item changed the file a refusal names (<see cref="LegStepRunner.MendInAsync"/>); null where nothing is asked of it.</param>
public sealed class TestStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, ITestLegs tests, IAgentIsolation isolation, FlowGraphSyncs graph, IItemAffected affected, IBuildLegs builds, RedProof proof, BuildOutputsFill? outputs = null, Git.IGitClient? git = null, AgentTreeRooms? treeRooms = null, TimeProvider? clock = null, ItemChanges? changes = null)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph, outputs, git, changes)
{
    /// <inheritdoc/>
    protected override bool ProvesItsRed => true;

    /// <inheritdoc/>
    /// <remarks>
    /// Each run of the proof runs the step's legs as it ran them - its exclusions and labels, its keep-going - with their red
    /// tests to run again (<see cref="TestLegsRequest.Again"/>), on the build there or building first: a leg whose one red
    /// test is the leg itself as the step's run ran it - the units it chose, or under the filter it was given
    /// (<see cref="FiltersOf"/>) - and one whose one red test is its build built alone (<see cref="IBuildLegs"/>).
    /// </remarks>
    protected override Task<FlowProof?> ProveAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, string tree, IReadOnlyList<LedgerLine> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(layout);

        return proof.ProveAsync(
            new RedProofAsk(place, context, run.Instance, run.Attempt, run.WorksIn, run.Step.Affected is { Length: > 0 } name ? name : null, tree, layout.InstanceDirectory(Files, run.Instance, run.WorksIn), lines) { Room = StepCopyRoom.Of(treeRooms, run, place, context, Type, Says, clock), Filters = FiltersOf(run), Held = run.Held },
            (again, token) => RunAgainAsync(
                run,
                context,
                layout,
                again.Tree,
                again.Records,
                (watch, isolation) => again.Build
                    ? builds.RunAsync(
                        new BuildLegsRequest { Directory = again.Tree, LegNames = [.. again.Asks.Keys], KeepGoing = run.Step.KeepGoing == true, Watch = watch, WaitsForLocks = true, Isolation = isolation, Priority = PriorityOf(run) },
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
                            WaitsForLocks = true,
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
    /// Asked only of a work item's step whose units are its item's changes' (<see cref="FlowStepRun.AsksItsChanges"/>, the
    /// one rule the engine tells what its answer keeps by), and kept whole in the step's directory before any of its legs
    /// runs, so a reader, a check and the report read what was asked even where the step is then skipped.
    /// </remarks>
    protected override async Task<FlowStepRun> AskedAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(context);
        run = run with { MendsBeside = LeftOutOf(run, context.Config) };

        if (!run.AsksItsChanges)
        {
            return run;
        }

        // The step's filter as a person wrote it, under both: given each leg's runner as written to list what it selects, beside
        // what the changes choose and the names given for the item - the one route of a person's filter beside an ask.
        var ask = await affected.AskAsync(place, context, run.Instance, run.Items, run.WorksIn, run.Step.Affected ?? string.Empty, run.Named, cancellationToken).ConfigureAwait(false) is { } asked
            ? asked with { Filters = run.Step.Filter?.Written ?? [], Builds = [.. run.ToMend.Where(red => red.Build).Select(red => red.Leg).Distinct(StringComparer.Ordinal)] }
            : null;

        if (ask is not null)
        {
            var directory = layout.InstanceDirectory(Files, run.Instance, run.WorksIn);
            Files.CreateDirectory(directory);
            JsonStateFile.Write(Files, Path.Combine(directory, OrchestratorLayout.AffectedAskFileName), ask, cancellationToken);
        }

        return run with { Asked = ask };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A work item's test step whose ask selects nothing on any of its legs - its item's changes reach no test, no
    /// unit is named for it, and no leg's runner is to be asked first (<see cref="AffectedRunners.SelectsNothing"/>) - ends
    /// skipped, saying why (its <c>noTests</c>, where it gives one), and what it asked is the item's choice: no leg owes one.
    /// </remarks>
    protected override FlowStepResult? NothingToRun(FlowStepRun run, HarnessContext context, string tree)
    {
        ArgumentNullException.ThrowIfNull(run);

        ArgumentNullException.ThrowIfNull(context);

        return run.Asked is { SelectsNothing: true, Builds.Count: 0 } ask
            && !run.ToMend.Any(red => red.RunsWhole)
            && (ask.Answer.Changes.Count == 0
                || LegSelection.Resolve(context.Config, LegsOf(run.Step)).Legs.All(leg => AffectedRunners.SelectsNothing(ask, context.Config, tree, Files, leg.Leg)))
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

        if (run.ToMend.Count > 0 && result.Output is JsonObject telling)
        {
            telling[FlowOlderFailure.Mended] = FlowRedToMend.Told(run.ToMend, red => red.CameIn(lines.FirstOrDefault(line => line.Leg == red.Leg)));
        }

        // A leg that ran for what the step is there to mend alone chose nothing for its item: kept as its choice, the run's gate would run no more there than that.
        lines = run.MendsBeside.Count == 0 ? lines : [.. lines.Where(line => !run.MendsBeside.Contains(line.Leg, StringComparer.Ordinal))];

        if (run.Asked is { } ask)
        {
            return result with { Affected = Chosen(run, ask, lines, result.Proof) };
        }

        if (run.KeptUnder is { } key)
        {
            return result with { Affected = Given(run, key, lines, result.Proof) };
        }

        // The gate: how what a check named, and no item's change chose, came out.
        if (run.Together is { Entries: [_, ..] entries })
        {
            return result with { NamedRan = FlowNamedRan.Of(
                [.. lines.Select(line => line.Affected).OfType<AffectedLeg>()],
                lines.SelectMany(line => FlowAffectedRan.Of(line, result.Proof, run.Instance).Ran),
                entries.SelectMany(entry => entry.ByChecks)) };
        }

        if (run.Step.FiltersByChanges && result.Output is JsonObject said)
        {
            said[NotAskedKey] = NotAsked;
        }

        return result;
    }

    /// <summary>
    /// What a work item's test step chose, for the run's record: under the item, its name as the step's <c>affected</c>
    /// filled it, the units named for it, what its changes reach no test of - nor any program a unit chosen runs - and each leg's choice as its line kept it -
    /// none owed where the ask selects nothing (<paramref name="lines"/> null) - with each named unit every leg's runner
    /// lists nothing for, where every leg chose; and how each unit each leg ran came out, each red test with what
    /// <paramref name="proof"/> made of it, and each red test no unit it ran holds, once a leg
    /// (<see cref="FlowAffectedRan.Of(LedgerLine, FlowProof, string)"/>), and what each leg's run's reports said of each
    /// test, once a leg (<see cref="FlowAffectedReported.Of"/>). Its keeper and time are the engine's to say.
    /// </summary>
    private static FlowAffectedTests Chosen(FlowStepRun run, AffectedAsk ask, IReadOnlyList<LedgerLine>? lines, FlowProof? proof)
    {
        IReadOnlyList<AffectedLeg>? legs = lines is null ? null : [.. lines.Select(line => line.Affected).OfType<AffectedLeg>()];
        var told = (lines ?? []).Select(line => FlowAffectedRan.Of(line, proof, run.Instance)).ToList();
        IReadOnlyList<string> nowhere = [];

        // A named unit ran nowhere only where every leg chose, and each leg's runner lists nothing for it: a leg that ended
        // before it chose may have run it.
        if (lines is not null && legs is { Count: > 0 } chosen && chosen.Count == lines.Count)
        {
            var beside = run.ToMend.Where(red => run.MendsBeside.Contains(red.Leg, StringComparer.Ordinal)).Select(red => red.Named).ToHashSet(StringComparer.Ordinal);
            nowhere = [.. ask.Named.Select(named => named.Unit).Where(unit => !beside.Contains(unit) && chosen.All(leg => leg.Unlisted.Contains(unit, StringComparer.Ordinal)))];
        }

        return new FlowAffectedTests(ask.Item, [], run.Instance, default)
        {
            Item = ask.Item,
            Name = run.Step.Affected is { Length: > 0 } name ? name : null,
            Named = ask.Named,
            Filters = ask.Filters,
            Legs = legs,
            Untested = Untested(ask, legs),
            Nowhere = nowhere,
            Ran = [.. told.SelectMany(line => line.Ran)],
            Reported = [.. (lines ?? []).Select(FlowAffectedReported.Of).OfType<FlowAffectedReported>()],
            Unplaced = [.. told.Select(line => line.Unplaced).OfType<FlowAffectedUnplaced>()],
        };
    }

    /// <summary>
    /// The changes of <paramref name="ask"/> that reach no test, but those a unit <paramref name="legs"/> chose was chosen
    /// for: it runs a program they come to, which is no test the graph knows. A step for each unit's change.
    /// </summary>
    private static IReadOnlyList<AffectedUntested> Untested(AffectedAsk ask, IReadOnlyList<AffectedLeg>? legs)
    {
        var tested = Work.Each((legs ?? []).SelectMany(leg => leg.Units).SelectMany(unit => unit.Changes)).ToHashSet();

        return tested.Count == 0 ? ask.Answer.Untested : [.. ask.Answer.Untested.Where(untested => !tested.Contains(untested.Change))];
    }

    /// <summary>
    /// Whether the step's run is its work item's own - one whose results the run's record keeps under the item, its choice
    /// (<see cref="Chosen"/>) or what its filter gave it (<see cref="Given"/>), as <see cref="Ran"/> keeps them - whatever it
    /// chose of its tests: each leg it runs keeps every test its reports named (<see cref="TestLegsRequest.EachTest"/>), for
    /// the gate judges a test of what passed there by how the test itself came out.
    /// </summary>
    private static bool ItemsOwn(FlowStepRun run) => run.Asked is not null || run.KeptUnder is not null;

    /// <summary>
    /// What a work item's test step was given by its filter, for the run's record, under <paramref name="key"/>, the key its
    /// units are kept under - in the shape a work item's choice is kept in (<see cref="Chosen"/>), so the gate reads what it
    /// selected and the item's own result of each test as it reads them of a choice: where each leg listed what it was given
    /// - the names its filter's expression read (<see cref="FlowStepRun.Names"/>), and the filter as a person wrote it beside
    /// them - each leg's listing of them as its line kept it (<see cref="FlowAffectedTests.Legs"/>), and how each unit it
    /// held came out, with each red test no unit it ran holds once a leg (<see cref="FlowAffectedRan.Of(LedgerLine, FlowProof, string)"/>);
    /// where it was given its filter as a person wrote it alone, given its runner as written and listed by nothing, the leg
    /// as it came out under it, which tells of no unit (<see cref="FlowAffectedRan.UnderFilter"/>) - never a result keyed by
    /// the filter's text; or, where it ran every test of its legs - given no filter, or every leg whole for what its filter
    /// read as not known (<see cref="FlowStepRun.Together"/>) - each leg as that leg's whole choice (<see cref="WholeLeg"/>),
    /// so the gate reads it as having selected every test of each (<see cref="FlowAffectedTests.RanWhole"/>),
    /// and the result of each leg run whole. And, whatever it was given, what each leg's run's reports said of each test, once
    /// a leg, as a choice keeps it (<see cref="FlowAffectedReported.Of"/>): what such a filter selected is the tests its run
    /// reported there. Its item, keeper and time are the engine's to say.
    /// </summary>
    private static FlowAffectedTests Given(FlowStepRun run, string key, IReadOnlyList<LedgerLine> lines, FlowProof? proof)
    {
        var apart = GivenApart(run);
        var whole = !apart && FiltersOf(run).Count == 0;
        var told = lines.Select<LedgerLine, (IReadOnlyList<FlowAffectedRan> Ran, FlowAffectedUnplaced? Unplaced)>(
            line => apart ? FlowAffectedRan.Of(line, proof, run.Instance)
                : !whole ? ([FlowAffectedRan.UnderFilter(line, proof, run.Instance)], null)
                : FlowAffectedRan.Of(line, null, proof, run.Instance)).ToList();

        return new(key, [], run.Instance, default)
        {
            Legs = apart ? [.. lines.Select(line => line.Affected).OfType<AffectedLeg>()]
                : whole ? [.. lines.Select(line => WholeLeg(run, line))]
                : null,
            Ran = [.. told.SelectMany(line => line.Ran)],
            Reported = [.. lines.Select(FlowAffectedReported.Of).OfType<FlowAffectedReported>()],
            Unplaced = [.. told.Select(line => line.Unplaced).OfType<FlowAffectedUnplaced>()],
        };
    }

    /// <summary>Why a leg of a step given no filter and no names ran whole, where its line says nothing of it.</summary>
    internal const string GivenNoFilter = "its step was given no filter, so every test of it ran";

    /// <summary>
    /// <paramref name="line"/>'s leg as the whole choice of a step that ran every test of its legs (<see cref="Given"/>): the
    /// leg whole for what <see cref="FlowStepRun.Together"/> gives it - every leg whole for what its filter read as not
    /// known - or, given nothing, for the step was given no filter (<see cref="GivenNoFilter"/>).
    /// </summary>
    private static AffectedLeg WholeLeg(FlowStepRun run, LedgerLine line)
        => run.Together?.Of(line.Leg).Line(line.Leg) ?? new AffectedLeg(line.Leg, 0, [], [], Whole: true) { WholeBecause = GivenNoFilter };

    /// <summary>
    /// The filter the step's legs are given - the one owner of it, read by their run and by the proof that runs a leg whose
    /// one red test is the leg itself again as that run ran it: the step's own as a person wrote it, where its units are its
    /// filter's (<c>filterFrom: named</c>); none where it runs the run's work items together, for each leg is given what they
    /// kept on it instead (<see cref="TestLegsRequest.Together"/>), and none where its units are its work item's changes',
    /// whose ask carries it (<see cref="AffectedAsk.Filters"/>), and none where it is given names beside it, for each leg is
    /// given the two together then (<see cref="TogetherOf"/>). Never an agent's names, which are found in each leg's listing
    /// (<see cref="FlowStepRun.Names"/>).
    /// </summary>
    private static IReadOnlyList<string> FiltersOf(FlowStepRun run) => run.Together is null && !GivenApart(run) && !run.Step.FiltersByChanges ? run.Step.Filter?.Written ?? [] : [];

    /// <summary>Whether each leg is given its own of the step's names and filters (<see cref="TogetherOf"/>): it is given names, or one of its legs runs otherwise than by them.</summary>
    private static bool GivenApart(FlowStepRun run)
        => run.Names.Count > 0 || (!run.Step.FiltersByChanges && run.Step.Filter?.Written is { Count: > 0 } && (run.MendsBeside.Count > 0 || run.ToMend.Any(red => red.RunsWhole)));

    /// <summary>The legs of what <paramref name="run"/> is there to mend that its step does not name, though the configuration declares them (<see cref="FlowStepRun.MendsBeside"/>).</summary>
    private static IReadOnlyList<string> LeftOutOf(FlowStepRun run, HarnessConfig config)
    {
        if (run.ToMend.Count == 0 || LegsOf(run.Step) is not { } named)
        {
            return [];
        }

        var own = LegSelection.Resolve(config, named).Legs.Select(leg => leg.Name).ToHashSet(StringComparer.Ordinal);
        return [.. run.ToMend.Select(red => red.Leg).Distinct(StringComparer.Ordinal).Where(leg => !own.Contains(leg) && config.Legs.ContainsKey(leg))];
    }

    /// <summary>Why a leg whose run failed as a whole runs whole in the test step of its remedy.</summary>
    internal const string MendsItsRun = "its run as a whole is what failed, naming no test, and this work is there to mend it";

    /// <summary>Why a leg nothing is kept for runs in the test step of the remedy of its build.</summary>
    internal const string MendsItsBuild = "its build is what failed, and this work is there to mend it";

    /// <summary>The legs <paramref name="run"/>, a remedy's test step, runs whole, for only that shows whether their failure is gone.</summary>
    private static HashSet<string> WholeOf(FlowStepRun run) => run.ToMend.Where(red => red.RunsWhole).Select(red => red.Leg).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The ask of each leg, where one of them runs whole whatever the changes choose (<see cref="WholeOf"/>), or is none the step names (<see cref="BesideAsk"/>); null where every leg
    /// takes the step's.
    /// </summary>
    private static Func<string, AffectedAsk?>? AffectedOf(FlowStepRun run)
    {
        var whole = WholeOf(run);

        if (run.MendsBeside.Count == 0 && (run.Asked is null || whole.Count == 0))
        {
            return null;
        }

        var all = run.Asked is { } ask ? ask with { Answer = ask.Answer with { Doubts = [ForItsRun, .. ask.Answer.Doubts] } } : null;
        var beside = run.MendsBeside.ToDictionary(leg => leg, leg => BesideAsk(run, leg), StringComparer.Ordinal);
        return leg => beside.GetValueOrDefault(leg) ?? (whole.Contains(leg) ? all : run.Asked);
    }

    /// <summary>What leaves a leg whole whose run failed as a whole.</summary>
    private static AffectedDoubt ForItsRun { get; } = new(AffectedDoubtKinds.Mended, string.Empty, MendsItsRun) { Unbounded = true };

    /// <summary>
    /// The ask of a leg the step's own <c>legs</c> leave out (<see cref="FlowStepRun.MendsBeside"/>): the red tests <paramref name="run"/> is there to mend there, the leg whole where its run
    /// named none, or its build alone, and nothing its changes, its filter or its names choose. The leg's line says why it ran.
    /// </summary>
    private static AffectedAsk BesideAsk(FlowStepRun run, string leg)
    {
        var reds = run.ToMend.Where(red => string.Equals(red.Leg, leg, StringComparison.Ordinal)).ToList();
        var named = reds.Where(red => red.Named is not null).ToList();
        List<string> what =
        [
            .. named.Select(red => $"the test '{red.Test}'"),
            .. reds.Any(red => red.RunsWhole) ? ["its run"] : Array.Empty<string>(),
            .. reds.Any(red => red.Build) ? ["its build"] : Array.Empty<string>(),
        ];
        var why = new AffectedDoubt(AffectedDoubtKinds.Mended, string.Empty, $"its step names other legs, and this one ran only for what this work is there to mend there: {string.Join(", ", what)}");

        return new AffectedAsk(
            run.Instance,
            run.Spelling,
            [.. named.Select(red => new AffectedNamed(red.Named!, AffectedNamers.Plan)).DistinctBy(one => one.Unit, StringComparer.Ordinal)],
            AffectedAnswer.None with { Doubts = reds.Any(red => red.RunsWhole) ? [ForItsRun, why] : [why] })
        {
            Builds = reds.Any(red => red.Build) ? [leg] : [],
        };
    }

    /// <summary>
    /// What each leg is given by name: what the run's work items kept on it, for a step that runs them together, or every
    /// test of it for units of no known giver, for one whose filter read <c>run.affectedTests</c> (<see cref="FlowStepRun.Together"/>); the names
    /// its filter's expression read, an agent's, found in its listing as the gate finds them, with the filters as a person
    /// wrote them it read beside them, listed under as written (<see cref="AffectedTogether.Given"/>); <see langword="null"/>
    /// where neither is.
    /// </summary>
    private static Func<string, AffectedTogether>? TogetherOf(FlowStepRun run)
    {
        Func<string, AffectedTogether> each;

        if (run.Together is { } together)
        {
            each = together.Of;
        }
        else if (GivenApart(run))
        {
            var given = AffectedTogether.Given(run.Names, run.Step.Filter?.Written ?? []);
            each = _ => given;
        }
        else
        {
            return null;
        }

        var whole = WholeOf(run);
        var builds = run.ToMend.Where(red => red.Build).Select(red => red.Leg).ToHashSet(StringComparer.Ordinal);

        // Named to every leg already where the step is given names: here to a leg of what the run's work items kept, beside it.
        var tests = run.Together is null ? null : run.ToMend.Where(red => red.Named is not null).ToLookup(red => red.Leg, red => red.Named!, StringComparer.Ordinal);

        if (whole.Count + builds.Count + (tests?.Count ?? 0) == 0)
        {
            return each;
        }

        // A leg nothing is kept for is never built, so one whose build is to be seen runs too.
        return leg => whole.Contains(leg) ? new AffectedTogether([], [], MendsItsRun) { Step = true }
            : each(leg) is var own && !own.Whole && tests?[leg].ToList() is { Count: > 0 } named ? own with { Named = [.. own.Named.Concat(named).Distinct(StringComparer.Ordinal)] }
            : own.RunsNothing && builds.Contains(leg) ? new AffectedTogether([], [], MendsItsBuild) { Step = true }
            : own;
    }

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
    {
        var split = ShardSplit.Of(run.Place is { } place ? FlowUse.ShardsOf(place.Definition, run.DeclaredIn(place.Definition), run.Step) : run.Step.Shards, shard: null, isolated: false);

        return tests.RunAsync(
            new TestLegsRequest
            {
                Directory = tree,
                LegNames = run.MendsBeside.Count == 0 ? LegsOf(run.Step) : [.. run.Step.Legs, .. run.MendsBeside],

                // The engine hands a step whose units are its work item's changes', or the run's work items', no filter: each
                // leg chooses by the ask after its own build - every test of it where there was no item to ask of - or is
                // given what the items kept on it.
                Filters = FiltersOf(run),
                Affected = run.Asked,
                AffectedOf = AffectedOf(run),
                Together = TogetherOf(run),

                // A work item's own run keeps how each test came out, whatever it chose - the leg whole among them - for its
                // gate judges a test of what passed there by its own outcome.
                EachTest = ItemsOwn(run) || run.ToMend.Count > 0,
                Excludes = run.Step.Exclude,
                Labels = run.Step.Labels,

                // What built the legs a step tests unbuilt built none it does not name: where one of those runs too, each is built first, which makes nothing of one that is.
                SkipBuild = run.Step.SkipBuild == true && run.MendsBeside.Count == 0,
                Split = split,
                ShardsAtOnce = split is null ? null : run.Processes,
                KeepGoing = run.Step.KeepGoing == true,
                Watch = watch,
                WaitsForLocks = true,
                Isolation = isolation,
                Priority = PriorityOf(run),
            },
            RunId.New(),
            cancellationToken);
    }
}

/// <summary>
/// The <c>run</c> step: its runner run on its legs through <see cref="IRunnerLegs"/>, as the <c>run</c> command runs it,
/// with the inputs its keys filled to. Whether it writes the tree is the runner service's to decide, by the configuration
/// the legs run with (<see cref="RunnerLegsRequest.WritesTheTree"/>), and the step's claim is what it asks: a run that
/// writes the tree works in the tree itself where the run read its runner as one that does, which the step's claim of
/// write on the tree was taken by (<see cref="FlowClaims.Of"/>), and is refused, nothing run, where the run read it as one
/// that does not, whose claim holds no write; the command's refusals of where it would write are the step's too.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of the agent the step works in.</param>
/// <param name="fileSystem">Keeps the step's records.</param>
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="runners">Runs the runner on the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="outputs">Fills in what a project's build makes where the configuration does not say it.</param>
/// <param name="changes">Tells whether the step's work item changed the file a refusal names (<see cref="LegStepRunner.MendInAsync"/>); null where nothing is asked of it.</param>
public sealed class RunStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IRunnerLegs runners, IAgentIsolation isolation, FlowGraphSyncs graph, BuildOutputsFill? outputs = null, ItemChanges? changes = null)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph, outputs, changes: changes)
{
    /// <inheritdoc/>
    public override string Type => "run";

    /// <inheritdoc/>
    protected override Task<LegRunResult> RunLegsAsync(FlowStepRun run, HarnessContext context, string tree, ILegRunWatch watch, ILegIsolation isolation, CancellationToken cancellationToken)
    {
        var runner = run.Step.Runner
            ?? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{run.Spelling}' is a run step that names no runner");

        // Who gives each of the step's inputs is what its template reads, as the run's definition says
        // (WorkflowValidator.AgentMadeInputs): one read from what an agent produced is held as an agent's call's value is -
        // each path it names to the place tables an agent's own call's is, in the tree the legs run in, built only once a
        // path is asked of them - and every input of a step no definition the run holds declares as one, for nothing says
        // what it read.
        IReadOnlyList<string> agentMade = run.Place is { } place && WorkflowValidator.AgentMadeInputs(place.Definition, run.DeclaredIn(place.Definition)) is { } read
            ? read
            : [.. run.Step.Inputs.Keys];

        return runners.RunAsync(
            new RunnerLegsRequest
            {
                Directory = tree,
                LegNames = LegsOf(run.Step),
                Runner = runner,
                Inputs = InputsGiven.Step(run.Step.Inputs, agentMade, AgentValuePlacesIn(context, tree, cancellationToken)),
                WritesTheTree = who => context.Config.WritingRunners(runner).Count > 0
                    ? null
                    : $"{who} writes the tree (writesTree) as the tree its legs run in declares it, and the run read it as one that does not, "
                        + $"so '{run.Spelling}' holds no write on the tree. Nothing was run.",
                KeepGoing = run.Step.KeepGoing == true,
                Watch = watch,
                WaitsForLocks = true,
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
/// <param name="output">Says a write of the step's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records the group of what the step's legs start bound, while anything is in it.</param>
/// <param name="mutations">Sweeps the arms on the legs.</param>
/// <param name="isolation">Decides the isolation the work of the step's legs is held inside.</param>
/// <param name="worktrees">Makes and takes away the copy of the commit the sweep runs on.</param>
/// <param name="graph">The engine's own reads of the run's codebase graph: the declarations at the places a red leg's digest names.</param>
/// <param name="treeRooms">The room on the disk the copy takes; null asks for none.</param>
/// <param name="clock">What a wait for that room is spaced by.</param>
/// <param name="changes">Tells whether the step's work item changed the file a refusal names (<see cref="LegStepRunner.MendInAsync"/>); null where nothing is asked of it.</param>
public sealed class SweepStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IMutationLegs mutations, IAgentIsolation isolation, IWorktreeService worktrees, FlowGraphSyncs graph, AgentTreeRooms? treeRooms = null, TimeProvider? clock = null, ItemChanges? changes = null)
    : LegStepRunner(contextLoader, platform, store, fileSystem, output, children, isolation, graph, changes: changes)
{
    /// <inheritdoc/>
    public override string Type => "check-mutations";

    /// <summary>The word a sweep's <c>base</c> names the item's own newest commit by: the newest commit the run's ledger attributes to the item the step is one of.</summary>
    public const string ItemBase = "item";

    /// <summary>
    /// What the name of every copy a sweep runs on begins with, under the run's temporary directory: one per instance,
    /// every attempt's, named after it as the step's own directory is - where <see cref="OrchestratorLayout.InstancePlace"/>
    /// finds it, the one an earlier release left under the dotted instance id where it is there, so it is taken away as
    /// the attempt makes its own.
    /// </summary>
    public const string CopyPrefix = "sweep-";

    /// <inheritdoc/>
    /// <remarks>
    /// An <c>arms</c> expression that yielded none names no arm - the record arms nothing, or the repository keeps no
    /// registry - and the step ends done, saying so, nothing made and no leg asked: an empty list is never every arm,
    /// which only a step that names no <c>arms</c> sweeps.
    /// </remarks>
    protected override FlowStepResult? NothingToRun(FlowStepRun run, HarnessContext context, string tree)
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
                $"'{run.Spelling}' sweeps a copy of the commit its base names, and its base named none as it started: it was blank. Nothing was swept.");
        }

        var named = written.Trim();

        // The item's own newest commit, as the run's ledger attributes its commits to the item the step is one of: a
        // rearm's refold and its commit are the bytes a re-run sweeps, never the first checkpoint alone.
        var (item, newest) = string.Equals(named, ItemBase, StringComparison.Ordinal)
            ? NewestCommitOfItem(layout, run.Instance, run.Items)
            : (string.Empty, named);

        if (newest is not { } commit)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{run.Spelling}' sweeps the arms of the item's own newest commit, and the run's ledger holds no commit of item '{run.Ids.Said(item)}' that was made. Nothing was swept.");
        }

        var main = context.Layout.MainCheckoutRoot;
        var path = OrchestratorLayout.InstancePlace(Files, layout.TempDirectory, CopyPrefix, run.Instance);

        // The copy is made and taken away under the main tree's lock, for its making writes into the repository's git
        // directory as a fold's commit does; the sweep itself runs on the frozen bytes, holding nothing. The one owner
        // makes it, taking away first a copy an earlier attempt of this instance left - a stop, a pause or a crash.
        // Its room is waited for before the lock, for a fold frees some too, and claimed until it is made - with the copy of the
        // earlier attempt gone first, whose room is this one's: one that cannot be taken away is said by the making, which tries it too,
        // or where the room is short without it.
        string? stays = null;

        if (Files.StandsAtNameOrUnlooked(path))
        {
            using (await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false))
            {
                var removed = await worktrees.RemoveCopyAsync(main, path).ConfigureAwait(false);
                stays = removed.Succeeded ? null : $" The copy an earlier attempt of it left at '{path}' holds room there, and could not be taken away: {ReportText.Sentence(removed.Outcome.Message)}";
            }
        }

        using var claimed = await RoomAsync(StepCopyRoom.Of(treeRooms, run, place, context, Type, Says, clock)).ConfigureAwait(false);

        using (await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false))
        {
            var made = await KeptCopy.ToldAsync(Says, Type, $"make the copy '{path}' '{run.Spelling}' sweeps on, of commit {ReportText.Commit(commit)}", stop => worktrees.CreateCopyAsync(main, path, commit, stop), clock, cancellationToken).ConfigureAwait(false);

            if (!made.Succeeded)
            {
                throw KnownCauses.RefusalOf(
                    made.Outcome,
                    $"'{run.Spelling}' could not make its copy of commit '{commit}' to sweep on: {ReportText.Sentence(made.Outcome.Message)} Nothing was swept.");
            }
        }

        return new FlowStepTree(
            path,
            async stop =>
            {
                string? left;

                // Taken away whatever ended the legs - a stop or a pause among them: the step's stop ends only a wait for
                // the lock, nothing taken away, and once held the removal is never interrupted.
                using (await MainTreeWriteLock.TakeAsync(main, stop).ConfigureAwait(false))
                {
                    var removed = await worktrees.RemoveCopyAsync(main, path).ConfigureAwait(false);

                    // A place the walk could not see past that stopped it part way is raised in the removal's own words, the
                    // place carried on - never said as a copy left.
                    removed.Outcome.RaiseUntold();

                    left = removed.Succeeded ? null : removed.Outcome.Message;
                }

                // What the sweep left of the copy on hosts goes with it, the lock let go: every attempt makes its own.
                if (left is null)
                {
                    foreach (var line in await worktrees.RemoveCopiesOnHostsAsync(context, path, new RemovalRecords(), stop).ConfigureAwait(false))
                    {
                        Says.Info(Type, line);
                    }
                }

                return left;
            });

        async Task<IDisposable?> RoomAsync(StepCopyRoom? room)
        {
            if (room is null)
            {
                return null;
            }

            using var waits = room.Waits();

            while (true)
            {
                var (lacks, claim) = await room.ClaimAsync(path, commit, "the copy its arms are swept on", cancellationToken).ConfigureAwait(false);

                if (lacks is null)
                {
                    return claim;
                }

                claim.Dispose();

                if (!await waits.AgainAsync(lacks, cancellationToken).ConfigureAwait(false))
                {
                    throw new HarnessException(
                        HarnessExit.Refused,
                        $"'{run.Spelling}' has no room on the disk for its copy of commit '{commit}' to sweep on, and nothing at work frees any: {ReportText.Sentence(lacks.Said)}{stays} Nothing was swept.");
                }
            }
        }
    }

    /// <summary>
    /// The work item <paramref name="instance"/> is a step of, whichever instances carry it (<see cref="FlowItems"/>), and
    /// the newest commit that took a fold the run's ledger attributes to a step of it: null where it holds none.
    /// </summary>
    private (string Item, string? Commit) NewestCommitOfItem(OrchestratorLayout layout, string instance, FlowItems items)
        => (items.ItemOf(instance) ?? instance, FoldLedger.CommitsOf(Store.ReadFolds(layout), items, instance, known: false).LastOrDefault());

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
                WaitsForLocks = true,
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
/// taken away is said in the step's output; an attempt that never took it away - a crash, or a stop that ended its wait
/// for the main tree's lock - leaves it for the next attempt's making, which takes it away first, or for the run's deletion.
/// </summary>
/// <param name="Path">The copy's directory, a repository of its own at the commit it was made of.</param>
/// <param name="takeAway">
/// Takes the copy away, called once the step is done with it, however its legs ended, with the step's stop, which ends
/// only its wait for the main tree's lock; answers what was left, or null.
/// </param>
public sealed class FlowStepTree(string Path, Func<CancellationToken, Task<string?>> takeAway)
{
    /// <summary>The copy's directory.</summary>
    public string Path { get; } = Path;

    /// <summary>
    /// Takes the copy away, never interrupted once the main tree's lock is held; why it could not be, or null where it was.
    /// </summary>
    /// <param name="cancellationToken">The step's stop, which ends the wait for the lock alone.</param>
    /// <exception cref="OperationCanceledException">The stop ended the wait, and nothing was taken away.</exception>
    /// <exception cref="HarnessException">
    /// The taking away stopped part way at a place the walk could not see past: raised in the removal's own code and words,
    /// the place carried on (<see cref="KnownCauses.RefusalOf"/>), to end the step naming it.
    /// </exception>
    public Task<string?> TakeAwayAsync(CancellationToken cancellationToken) => takeAway(cancellationToken);
}
