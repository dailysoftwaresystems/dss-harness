using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Where an agent's leg tools run, and how their calls are named: what <see cref="FlowLegTools.OfAsync"/> builds them over.</summary>
/// <param name="Context">The repository and its configuration, as the main checkout reads them.</param>
/// <param name="Tree">The tree the agent works in: its own worktree, or the main checkout.</param>
/// <param name="LocalCopy">
/// Whether each leg works in a local copy of <paramref name="Tree"/>, as a leg's local copy is made: for an agent that only
/// reads and has no tree of its own, so no fold in flight changes what it builds and nothing it runs writes the main
/// checkout. A runner that writes the tree is refused there, for it has no tree of its own to write.
/// </param>
/// <param name="Ground">The agent's ground: whether it runs at all, and whether - and where - it writes.</param>
/// <param name="StepDirectory">The step's own directory - a side-task's records' - where what a call's legs start bound is recorded while anything is in it.</param>
/// <param name="CommittedCopies">
/// The run's own place - an orchestrator's, a side-task's - each commit's .harness-config its calls and its offer read is
/// copied into, one copy for each address of it - a digest of what it holds and of the build of the tool that writes it
/// (<see cref="CommittedHarness.AddressOf"/>) - shared by every call whose commit holds it
/// (<see cref="CommittedHarness.MaterializeAsync"/>): never a call's records, so a build
/// handed a path in it is handed one
/// path while the directory is unchanged.
/// </param>
/// <param name="Who">What a refusal of a call names it by beside its id: the step's instance, quoted, or the side-task.</param>
/// <param name="Command">What a line said of a call's legs' work is said as: <c>reason</c>, or <c>side-task</c>.</param>
/// <param name="RedLogs">Whether each red leg's failing log is kept in the call's records: where the agent works in a worktree of its own, which goes when the agent does.</param>
public sealed record FlowLegToolsGround(HarnessContext Context, string Tree, bool LocalCopy, AgentPolicyGround Ground, string StepDirectory, string CommittedCopies, string Who, string Command, bool RedLogs)
{
    /// <summary>
    /// The priority a call's legs ask the machine's dispatch queue at: the run's, as its step's own legs would; the least for
    /// a side-task, which belongs to no run.
    /// </summary>
    public int Priority { get; init; } = DispatchOrder.LeastPriority;

    /// <summary>
    /// Whether the agent's tree is its own scratch, nothing of which is ever folded - an agent's that only reads - so a
    /// program it runs writes there whatever its capabilities are, as its legs' builds do.
    /// </summary>
    public bool Scratch { get; init; }

    /// <summary>The run's own place - an orchestrator's, a side-task's - its legs' listings are kept in, each made once for a tree (<see cref="ListedOnce"/>); null where none is kept.</summary>
    public string? Listings { get; init; }
}

/// <summary>
/// The one builder of an agent's leg tools (<see cref="AgentLegs"/>) - a reason step's and a side-task's alike: each call
/// run as every step of the engine runs legs (<see cref="FlowStepLegs"/>) - the isolation decided first, and where
/// <c>agentPolicy.isolation</c> is <c>required</c> and this machine has none, nothing run; under the step's process scope;
/// the ledger kept in the call's own records - and answered as a leg step of the same work is, each red leg's entry by
/// its one owner (<see cref="LegRedEntry"/>), its log named as the agent is told where a file is (<see cref="Agents.Runtime.HandedPlaces.Named"/>). <c>measure</c> tests one
/// cell through the test service; <c>list_tests</c> builds one leg as a <c>measure</c> does and asks the test service for
/// its listing, running none of its tests (<see cref="TestLegsRequest.ListTests"/>); <c>build_leg</c> builds through the
/// build service, as a <c>build</c> step does;
/// <c>run_runner</c> runs a runner the configuration declares through the runner service, as a <c>run</c> step does - one
/// that writes the tree in the agent's tree itself, and only where the agent writes the tree unnarrowed, as the runner
/// service, as it asks it by the declaration the legs run with. What a call's legs hold of the main tree is the call's to hand
/// (<see cref="AgentBuildCall.HoldTree"/>) and the leg run's to take, in its order: once each leg that works in the tree
/// is admitted, never while it waits for its slot. Every call reads the tree's .harness-config as its HEAD holds it
/// (<see cref="HarnessConfigAtHead"/>): while the working copy there differs from HEAD - an action file the agent wrote, a
/// configuration it changed - the call runs nothing, and is answered naming each file, to be committed or reverted. Every call's run
/// reads the directory from the commit the tree's HEAD named as the call began, before its check - whatever HEAD the check
/// then compares, what runs is a commit's - its copy, kept in the run's own place at its address
/// (<see cref="CommittedHarness.AddressOf"/>), written
/// once and read by every call whose commit holds it (<see cref="CommittedHarness.MaterializeAsync"/>), never into
/// the tree, by the one member its request says it by
/// (<see cref="LegWorkRequest.Committed"/>): the configuration, a <c>run_runner</c> call's each action and each file
/// beside it, and what each copy of the tree is given of the directory - never the working tree, so no write of the tree
/// between the check and the read - another agent's, in the main tree - is run. What <c>run_runner</c> offers is read so
/// too, from the commit the tree's HEAD names as the tools are given.
/// </summary>
/// <param name="fileSystem">Keeps each call's ledger and red logs.</param>
/// <param name="output">Says a write of a call's ledger the file system refused as its legs' run began.</param>
/// <param name="children">Records in the step's directory the group of what a call's legs start bound, while anything is in it.</param>
/// <param name="isolation">Decides the isolation the work of a call's legs is held inside.</param>
/// <param name="tests">Tests a leg, for <c>measure</c>.</param>
/// <param name="builds">Builds legs, for <c>build_leg</c>.</param>
/// <param name="runners">Runs a runner on its legs, for <c>run_runner</c>.</param>
/// <param name="actionFiles">Reads each runner's action file: for the inputs <c>run_runner</c>'s schema types, and for a call's run as the commit the tree's HEAD named as the call began, before its check, holds it, as its copy holds it (<see cref="CommittedHarness"/>).</param>
/// <param name="values">Reads this machine's runner values, which fill each action file's lines as its runs here fill them.</param>
/// <param name="git">Tells whether the tree's .harness-config is what its HEAD holds, before each call runs anything, and reads the commit.</param>
/// <param name="permissions">Writes each file of the commit that can be run as one, where the platform keeps the bit; and says which file a program's name starts.</param>
/// <param name="slots">Takes one of this machine's process slots for a heavy program of a <c>run_program</c> call; none is taken where left out.</param>
public sealed class FlowLegTools(
    IFileSystem fileSystem,
    IHarnessOutput output,
    ChildSessions children,
    IAgentIsolation isolation,
    ITestLegs tests,
    IBuildLegs builds,
    IRunnerLegs runners,
    IActionFileParser actionFiles,
    ActionValuesReader values,
    IGitClient git,
    IFilePermissions permissions,
    CommandSlots? slots = null)
{
    private readonly FlowStepLegs _legs = new(fileSystem, output, children, isolation, git);
    private readonly ListedOnce _listed = new(fileSystem, git);
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;

    /// <summary>
    /// The leg tools an agent on <paramref name="at"/> is given: each one whose row of the registry gives it to the agent's
    /// ground (<see cref="Agents.Runtime.AgentTools.GivenOn(AgentPolicyGround, string)"/>, the one rule of where a tool is offered) -
    /// <c>measure</c>, <c>list_tests</c> and <c>build_leg</c> where the repository declares a leg, and <c>run_runner</c> where
    /// it declares a runner too; and what its <c>run_program</c> and <c>run_programs</c> run inside, whatever the repository
    /// declares. None where it is given none of them.
    /// </summary>
    /// <param name="at">Where the agent works, and how its calls are named.</param>
    /// <param name="cancellationToken">Stops the reading of what <c>run_runner</c> offers.</param>
    public async Task<AgentLegs?> OfAsync(FlowLegToolsGround at, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(at);

        var config = at.Context.Config;
        var measures = Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentMeasureSupport.ToolName);
        var lists = Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentLegCalls.ListTestsToolName);
        var builds = Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentLegCalls.BuildToolName);
        var runs = config.PredefinedRunners.Count > 0 && Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentLegCalls.RunRunnerToolName);

        var programs = Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentProgramCalls.ToolName) ? await ProgramsOfAsync(at, cancellationToken).ConfigureAwait(false) : null;

        if (config.Legs.Count == 0 || !(measures || lists || builds || runs))
        {
            return programs is null ? null : new AgentLegs { Programs = programs };
        }

        var (inputs, refused) = runs ? await GivableInputsAsync(at, cancellationToken).ConfigureAwait(false) : (AgentLegs.Unread, AgentLegs.NoneRefused);

        return new AgentLegs
        {
            Programs = programs,
            Measure = measures ? (call, token) => MeasuredAsync(at, call, token) : null,
            ListTests = lists ? (call, token) => ListedAsync(at, call, token) : null,
            Build = builds ? (call, token) => BuiltAsync(at, call, token) : null,
            RunRunner = runs ? (call, token) => RanAsync(at, call, token) : null,
            Runners = [.. config.PredefinedRunners.Keys.Order(StringComparer.Ordinal)],
            Legs = [.. config.Legs.Keys],
            LegSets = [.. config.LegSets.Keys],
            RunnerInputs = inputs,
            RunnersRefused = refused,
        };
    }

    /// <summary>
    /// What a program the agent on <paramref name="at"/> runs is run inside: the isolation of its own ground
    /// (<see cref="ExecutionGrounds.OfProgram"/>) - what the agent itself may write, but its tree where it writes no file of
    /// it that is folded or its step narrows its writes to named paths, which only what is looked at after it can tell of where
    /// nothing isolates it (<see cref="AgentPrograms.WritesNamed"/>) - and one of the
    /// machine's process slots where it is heavy, charged to the repository as a set-up's command is. Null where the agent
    /// writes nothing of its tree and this machine has no isolation to hold a program to that: every call would be refused, so
    /// it is not offered the tools.
    /// </summary>
    private async Task<AgentPrograms?> ProgramsOfAsync(FlowLegToolsGround at, CancellationToken cancellationToken)
    {
        var main = at.Context.Layout.MainCheckoutRoot;
        var writes = !at.LocalCopy && (at.Scratch
            || (at.Ground.Writes is null && at.Ground.Given.Contains(AgentCapability.Write) && at.Ground.WritableRoots.Contains(at.Tree, PathCase.Comparer)));

        // The record of the step's start is made for a step that writes named paths of its own worktree, and for no other: with an isolation its programs write its scratch alone of that tree.
        var named = !writes && !at.LocalCopy && at.Ground.StepStart is not null;
        IReadOnlyList<string> writable = writes ? [at.Tree, .. at.Ground.WritableRoots] : [.. at.Ground.WritableRoots.Where(root => !PathCase.Comparer.Equals(root, at.Tree)), .. named ? [AgentScratch.Of(at.Tree)] : Array.Empty<string>()];

        Func<string?, CancellationToken, Task<ExecutionIsolation>> isolate = (program, token) => isolation.ForExecutionAsync(at.Context.Config, ExecutionGrounds.OfProgram(at.Context.Config, main, at.Tree, writable, program), main, token);

        if (!writes && !named)
        {
            using var held = await isolate(null, cancellationToken).ConfigureAwait(false);

            if (held.ForProcess is null)
            {
                return null;
            }
        }

        return new AgentPrograms(
            at.Tree,
            writes,
            [main, Path.Combine(main, at.Context.Config.Worktrees?.Root ?? WorktreeSettings.DefaultRoot), at.Tree, .. at.Ground.WritableRoots],
            isolate,
            permissions.IsExecutable)
        {
            WritesNamed = named,
            StandsIn = permissions.StandsIn,
            TakeSlot = slots is null
                ? null
                : (start, why, progress, token) => slots.TakeAsync(RunId.New().Value, at.Command, AgentProgramCalls.ToolName, start, main, waits: true, why, progress, token),
        };
    }

    /// <summary>
    /// The inputs each runner's call may give a value (<see cref="AgentRunnerInputs.Givable"/>), by the runner's name: of
    /// the steps a call's run runs - the runner's own <c>steps</c> where it declares them, else every step that is not
    /// manual (<see cref="StepSelection.For"/>) - as the runner and its action file are declared by the commit the tree's
    /// HEAD names, its copy kept in the run's own place by the one writer a call's run reads it from
    /// (<see cref="OfferedAsync"/>), so the offer and a call's run read a runner and its action by the one rule - the
    /// tree's own files, where no work tree of git's holds it - each line judged on its words as a run of it here fills
    /// them - the runner's env, and this machine's <c>.env</c> as it stands now (<see cref="ActionLineValues"/>) - so no
    /// runner is offered a value its run would refuse there. A runner of phases has none. One the commit declares no
    /// longer, or whose action cannot be read now - the parser's refusal of it, a file it could not open among them - or
    /// whose lines so filled place a value where it runs as code, has none either, and is refused with why
    /// (<see cref="AgentLegs.RunnersRefused"/>), in the words its run would be: only that runner's call, never the offer of
    /// the step's other tools. Where this machine's runner values, or the commit's .harness-config, cannot be read or
    /// written out, what any runner's lines will run cannot be told: every runner with an action is refused so, with why.
    /// </summary>
    /// <param name="at">Where the agent works.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<(Dictionary<string, IReadOnlyList<ActionInput>> Inputs, Dictionary<string, string> Refused)> GivableInputsAsync(FlowLegToolsGround at, CancellationToken cancellationToken)
    {
        var layout = new HarnessLayout(at.Tree, at.Context.Layout.MainCheckoutRoot);
        var inputs = new Dictionary<string, IReadOnlyList<ActionInput>>(StringComparer.Ordinal);
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, string> given = new Dictionary<string, string>(StringComparer.Ordinal);
        CommittedHarness? offered = null;
        string? why;

        try
        {
            given = values.Read(layout.RunnerEnvDirectory, layout.RunnerSecretsDirectory).Supplied;
            why = null;
        }
        catch (Exception unread) when (KnownCauses.Answerable(unread) || KnownCauses.FileFailure(unread))
        {
            why = KnownCauses.Answerable(unread) ? unread.Message : $"this machine's runner values could not be read: {ReportText.Sentence(unread.Message)}";
        }

        if (why is null)
        {
            (offered, why) = await OfferedAsync(at, cancellationToken).ConfigureAwait(false);
        }

        if (why is not null)
        {
            foreach (var (name, runner) in at.Context.Config.PredefinedRunners)
            {
                if (runner.Action is { Length: > 0 })
                {
                    refused[name] = why;
                }
            }

            return (inputs, refused);
        }

        // Each runner offered by name, as the commit a call's run reads declares it (IHarnessContextLoader.LoadAtAsync).
        var declared = offered?.Config ?? at.Context.Config;
        var actions = ActionsAt.Of(layout.RunnerActionsDirectory, offered);

        foreach (var name in at.Context.Config.PredefinedRunners.Keys)
        {
            try
            {
                var runner = RunnerSelection.Resolve(declared, name);

                if (runner.Action is not { Length: > 0 } action)
                {
                    continue;
                }

                inputs[name] = AgentRunnerInputs.Givable(StepSelection.For(runner, []).Apply(name, actionFiles.Load(actions, action, new ActionLineValues(runner.Env, given))).File);
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                refused[name] = unread.Message;
            }
        }

        return (inputs, refused);
    }

    /// <summary>
    /// The commit the agent's tree's HEAD names as the leg tools are given (<see cref="HarnessConfigAtHead.HeadAsync"/>), its
    /// <see cref="HarnessLayout.DirectoryName"/> as its copy in the run's own place holds it (<see cref="FlowLegToolsGround.CommittedCopies"/>),
    /// by the one writing out a call's run reads it from (<see cref="CommittedHarness.WrittenOutAsync"/>): what <c>run_runner</c>
    /// offers is read from - or why no runner with an action is offered, in the words that writing out says it; neither for
    /// a tree no work tree of git's holds, or whose HEAD names no commit yet, whose own files are read.
    /// </summary>
    private async Task<(CommittedHarness? Offered, string? Refusal)> OfferedAsync(FlowLegToolsGround at, CancellationToken cancellationToken)
    {
        HarnessHead? head;

        try
        {
            head = await HarnessConfigAtHead.HeadAsync(git, at.Tree, HeadTaken.AsTheToolsWereGiven, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return (null, unread.Message);
        }

        return head is null
            ? (null, null)
            : await CommittedHarness
                .WrittenOutAsync(git, _fileSystem, permissions, head, at.Context.Config.Worktrees.Root, at.CommittedCopies, own: null, $"the run_runner offer of {at.Who}", Left(at), cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// One measure call answered: the leg it names, built as its own configuration declares - the only build a measurement
    /// of the leg runs - tested through the test service, the tests it names given as tests named to run
    /// (<see cref="Testing.Affected.NamedTestsAsk"/>: each exactly as the leg's own listing names it, never a runner's filter)
    /// and every test of the leg where it names none. A name the leg's listing does not hold, or one whose tests it says its
    /// runner runs none of, measures nothing: answered unmeasured, the leg's choice saying each such name once, as its
    /// detail, in the one wording of it (<see cref="Testing.Affected.AffectedLeg.NamedRanNone"/>), and the reason where the
    /// names are listed (<see cref="Unran"/>). What it showed is read by the one owner of what a leg's verdict means
    /// (<see cref="FlowLegVerdicts.ClassOf"/>), and the cell by how each name the call gave came out itself, as the run's
    /// reports say of each (<see cref="LegEntry.Asked"/>; <see cref="Unproven"/>): a red leg - its build or its tests failed -
    /// is measured and failed, with its entry as a leg step hands it, where it failed at its build or a name came out red,
    /// and is answered unmeasured with that entry where its reports name no name red, naming each that passed, did not run or no report named,
    /// and the tests they name red - and where it failed having chosen none of the tests named - it could not list its tests to
    /// find them, or its runner takes no tests by name now - for it ran none; a leg that passed is measured and passed where
    /// every name ran, and else unmeasured, naming each that did not run and each of which that is not known, with why; and
    /// every other verdict - a leg that reached
    /// none of its own (refused by a lock, skipped, not admitted, stopped, its inputs moved) or a failure that is no finding
    /// about the code (a log another run's, no verdict reached) - measured nothing of the
    /// cell, and is answered unmeasured with the leg's own words as why and what it showed, by the owner of a red leg's
    /// entry (<see cref="LegRedEntry.Unpassed"/>): its last lines and its log. A leg that is not declared, tests named by
    /// nothing, a run its isolation or its use case refused - a leg whose runner takes no tests by name among them - or one
    /// that ended before its leg said anything, is
    /// answered unmeasured too, with the reason. The leg is named, after the door, as the configuration declares it - the
    /// one spelling the selection resolves a typed name to (<see cref="DeclaredName.In"/>) - so a leg asked in another case
    /// is run, and its line found, by the name its ledger gives it.
    /// </summary>
    private async Task<AgentMeasureAnswer> MeasuredAsync(FlowLegToolsGround at, AgentMeasureCall call, CancellationToken cancellationToken)
    {
        var who = CallOf(at, AgentMeasureSupport.ToolName, call.Id);
        var named = call.Tests.Count > 0 ? new Testing.Affected.NamedTestsAsk(call.Tests) : null;

        // The call's own names are judged at its door, before the commit's directory is written out in its records: a call
        // that names a test by nothing leaves nothing behind.
        if (named?.Problem() is { } wrong)
        {
            return Unmeasured($"the tests the call names cannot be run: {wrong}");
        }

        var leg = await DeclaredAsync(at, call.Leg, who, call.Records, cancellationToken).ConfigureAwait(false);

        if (leg.Declared is not { } declared)
        {
            return Unmeasured(leg.Refused!);
        }

        var tested = await TestedAsync(
            at,
            RequestOf(at, call.Records, who),
            declared,
            leg.Committed,
            call.HoldTree,
            asked => asked with { Tests = named, EachTest = true },
            cancellationToken).ConfigureAwait(false);

        return Recorded(
            tested.Unkept,
            logs => tested.Line?.ForAModel() is { } line ? Of(line, logs) with { RunDirectory = tested.Result!.RunDirectory, Waited = WaitedIn(tested.Result), Mend = tested.Mend, Built = AgentLegCalls.BuiltIn(at.Tree, [line]) }
                : Unmeasured(tested.Refusal!) with { RunDirectory = tested.Result?.RunDirectory, Waited = WaitedIn(tested.Result), Mend = tested.Mend },
            LogsFor(tested.Request, call.LogNamed, call.DigestRead),
            static answer => answer.Done);

        // What the leg's line says of the cell, each log it names named by logs.
        AgentMeasureAnswer Of(LedgerLine line, Func<LedgerLine, string?, RedLog?> logs)
        {
            var verdict = Verdicts.Display(line.Verdict);

            return FlowLegVerdicts.ClassOf(line.Verdict) switch
            {
                // A leg asked for tests by name that failed having chosen none of them ran none, and so measured nothing: a name
                // its listing does not hold, or one whose tests its runner runs none of, said once, as its detail, with where the
                // names are listed (Unran), or a listing that failed, or a runner that takes no tests by name, in the leg's own
                // words. Its failure is its own - it was asked, and could not do what it was asked - said as a red leg's entry is.
                FlowLegClass.Red when line.Affected is { NamedRanNone: true } choice => new AgentMeasureAnswer(Measured: false, Passed: false, verdict, choice.Describe(), Unran(declared))
                {
                    Red = RedOf(line, logs),
                },
                FlowLegClass.Red when line.Affected is { Asked: true, Whole: false, Units: [] } => new AgentMeasureAnswer(
                    Measured: false,
                    Passed: false,
                    verdict,
                    line.Detail,
                    $"the leg '{declared}' came to {verdict} and ran none of the tests named, so nothing of the cell was measured{(line.Detail is { Length: > 0 } why ? $": {why}" : string.Empty)}")
                {
                    Red = RedOf(line, logs),
                },

                // A name the leg's listing does not hold, or one whose tests its runner runs none of, ran nothing, whatever the
                // verdict says of the rest - a host's line of an earlier release skipped the leg for it: the cell is measured by
                // the tests named, and a name that runs none of them measures nothing of it, said once as above.
                _ when line.Affected is { NamedRanNone: true } choice => new AgentMeasureAnswer(Measured: false, Passed: false, verdict, choice.Describe(), Unran(declared))
                {
                    Unpassed = LegRedEntry.Unpassed(line, logs),
                },

                // A leg's verdict is that of every unit that ran, so the cell is judged by how each name the call gave came out
                // itself - one reading of it for a leg that failed and one that passed (Unproven): a red leg measured the cell
                // failed only where a name came out red, and a leg that passed measured it only where each name ran.
                FlowLegClass.Red when Unproven(declared, named, line, failed: true) is { } unproven => new AgentMeasureAnswer(Measured: false, Passed: false, verdict, line.Detail, unproven)
                {
                    Red = RedOf(line, logs),
                },
                FlowLegClass.Red => new AgentMeasureAnswer(Measured: true, Passed: false, verdict, line.Detail, Reason: null)
                {
                    Red = RedOf(line, logs),
                },
                FlowLegClass.None when line.Verdict == LegVerdict.Passed && Unproven(declared, named, line, failed: false) is { } unproven
                    => new AgentMeasureAnswer(Measured: false, Passed: false, verdict, line.Detail, unproven),
                FlowLegClass.None when line.Verdict == LegVerdict.Passed => new AgentMeasureAnswer(Measured: true, Passed: true, verdict, line.Detail, Reason: null),
                _ => new AgentMeasureAnswer(
                    Measured: false,
                    Passed: false,
                    verdict,
                    line.Detail,
                    $"the leg '{declared}' came to {verdict}, which measures nothing of the cell{(line.Detail is { Length: > 0 } said ? $": {said}" : string.Empty)}")
                {
                    Unpassed = LegRedEntry.Unpassed(line, logs),
                },
            };
        }

        static AgentMeasureAnswer Unmeasured(string why) => new(Measured: false, Passed: false, Verdict: string.Empty, Detail: null, Reason: why);

        // The leg's red entry, as every red answer carries it.
        static JsonObject RedOf(LedgerLine line, Func<LedgerLine, string?, RedLog?> logs) => LegRedEntry.Of(line, arms: false, logs)[0];
    }

    /// <summary>
    /// Why the cell is unmeasured where the names a call gave ran nothing (<see cref="Testing.Affected.AffectedLeg.NamedRanNone"/>):
    /// the leg ran none of them, and where the names are listed. Which names, and why each ran nothing, the answer says once,
    /// as its detail, in the one wording of it (<see cref="Testing.Affected.AffectedLeg.Describe"/>).
    /// </summary>
    /// <param name="leg">The leg, as the configuration declares it.</param>
    private static string Unran(string leg)
        => $"the leg '{leg}' ran none of the tests named, as its detail says, so nothing of the cell was measured: "
            + $"{AgentLegCalls.ListTestsToolName} gives each name as the leg's listing names it, and says each its runner runs none of";

    /// <summary>
    /// Why a leg measured nothing of the cell the names a call gave are, judged by how each came out itself, as the run's
    /// reports say (<see cref="LegEntry.Asked"/>) - the one reading of them for a leg that failed and one that passed, for a
    /// leg's verdict is that of every unit that ran, the tests named beside the rest of their units. Of a leg that passed:
    /// each name that did not run - skipped, disabled, or left for a run that asks for it, or absent from its listing - and
    /// each no report of its run named, of which whether it ran is not known. Of a leg that failed, where its reports name no
    /// name red - a unit's name is red where a test of it is - each name that passed, each that did not run and each no report
    /// named as well, the tests they name red, none of those named, and why which are red is not known whole, where it is
    /// not (<see cref="Testing.LegRed.Unknown"/>). And where its line says nothing of each - a host of an
    /// earlier release ran it - that whether any ran is not known. <see langword="null"/> where the cell was measured: the
    /// call named none, so every test of the leg ran; of a leg that passed, each name ran; of one that failed, a name came
    /// out red, or the leg failed at its build - its run named no test and read no report - which failed every test of it,
    /// the named among them, before any ran.
    /// </summary>
    /// <param name="leg">The leg, as the configuration declares it.</param>
    /// <param name="named">The tests the call named; <see langword="null"/> where it named none.</param>
    /// <param name="line">The leg's line.</param>
    /// <param name="failed">Whether the leg failed: a red leg's (<see cref="FlowLegClass.Red"/>), else one that passed.</param>
    private static string? Unproven(string leg, Testing.Affected.NamedTestsAsk? named, LedgerLine line, bool failed)
    {
        var ended = failed ? "failed" : "passed";

        if (named is null || (failed && line.Red is null))
        {
            return null;
        }

        if (line.Asked is not { } came)
        {
            return $"the leg '{leg}' {ended}, and its line says nothing of how each test named came out - its run was of a release that "
                + "does not say it - so whether they ran, and so whether the cell was measured, is not known";
        }

        if (failed && came.Any(test => test.Came == Testing.Affected.AgainOutcomes.Red))
        {
            return null;
        }

        var passed = failed ? came.Where(test => test.Came == Testing.Affected.AgainOutcomes.Passed).Select(test => test.Name).ToList() : [];
        var unrun = came.Where(test => test.Came is Testing.Affected.AgainOutcomes.Skipped or Testing.Affected.AgainOutcomes.Absent).Select(test => test.Name).ToList();
        var unknown = came.Where(test => test.Came == Testing.Affected.AgainOutcomes.Unreported).Select(test => test.Name).ToList();

        if (passed.Count == 0 && unrun.Count == 0 && unknown.Count == 0)
        {
            return null;
        }

        IEnumerable<string> why =
        [
            .. passed.Count == 0 ? [] : (IEnumerable<string>)[$"its reports say {Testing.Affected.AffectedLeg.Quoted(passed)} passed"],
            .. unrun.Count == 0 ? [] : (IEnumerable<string>)[$"its reports say {Testing.Affected.AffectedLeg.Quoted(unrun)} did not run - each was skipped or disabled, or left for a run that asks for it"],
            .. unknown.Count == 0 ? [] : (IEnumerable<string>)[$"no report of its run names {Testing.Affected.AffectedLeg.Quoted(unknown)}, so whether each ran is not known"],
            .. failed && line.Red is { Tests: [_, ..] reds } ? (IEnumerable<string>)[$"they name {Testing.Affected.AffectedLeg.Quoted(reds.Select(red => red.Name))} red"] : [],
            .. failed && line.Red is { Unknown: { } notKnown } ? (IEnumerable<string>)[notKnown] : [],
        ];

        return $"the leg '{leg}' {ended}, but {(failed ? "its reports name none of the tests named red: " : string.Empty)}{ReportText.Apart(why)}: nothing of the cell was measured";
    }

    /// <summary>
    /// One <c>list_tests</c> call answered: the leg it names - by its declared name, as a measure call's is - built as a
    /// measure builds it and asked for its listing through the test service (<see cref="TestLegsRequest.ListTests"/>), on its
    /// own machine, none of its tests run; each unit its runner lists is answered with the names its tests are listed by, as
    /// the leg's line carries them (<see cref="LedgerLine.Listed"/>, a host's leg's among them). A leg that listed nothing is
    /// answered why: a red leg - its build failed - with its entry as a leg step hands it, any other verdict with the leg's
    /// own words and what it showed (<see cref="LegRedEntry.Unpassed"/>); and a leg that is not declared, a run its
    /// isolation or the test service refused - a runner no strategy lists, among them - or one that ended before its leg said
    /// anything, with the reason. A leg the run listed on a tree that held the same is answered from that listing, and
    /// nothing is built (<see cref="ListedOnce"/>).
    /// </summary>
    private async Task<AgentTestListing> ListedAsync(FlowLegToolsGround at, AgentListTestsCall call, CancellationToken cancellationToken)
    {
        var who = CallOf(at, AgentLegCalls.ListTestsToolName, call.Id);
        var leg = await DeclaredAsync(at, call.Leg, who, call.Records, cancellationToken).ConfigureAwait(false);

        if (leg.Declared is not { } declared)
        {
            return AgentTestListing.Refused(leg.Refused!);
        }

        return await _listed.OfAsync(at.Listings, declared, at.Tree, ListAsync, cancellationToken).ConfigureAwait(false);

        async Task<AgentTestListing> ListAsync()
        {
            var tested = await TestedAsync(
                at,
                RequestOf(at, call.Records, who),
                declared,
                leg.Committed,
                call.HoldTree,
                asked => asked with { ListTests = true },
                cancellationToken).ConfigureAwait(false);

            return Recorded(
                tested.Unkept,
                logs => tested.Line?.ForAModel() is { } line ? Of(tested, line, logs) : AgentTestListing.Refused(tested.Refusal!) with { RunDirectory = tested.Result?.RunDirectory, Waited = WaitedIn(tested.Result), Mend = tested.Mend },
                LogsFor(tested.Request, call.LogNamed, call.DigestRead),
                static listing => listing.Done);
        }

        AgentTestListing Of(LegTested tested, LedgerLine line, Func<LedgerLine, string?, RedLog?> logs)
        {
            var verdict = Verdicts.Display(line.Verdict);
            var said = line.Detail is { Length: > 0 } detail ? $": {detail}" : string.Empty;

            return (line.Listed is { } units ? new AgentTestListing(units, Reason: null)
                : FlowLegVerdicts.ClassOf(line.Verdict) == FlowLegClass.Red
                    ? AgentTestListing.Refused($"the leg '{declared}' came to {verdict}, so nothing listed its tests{said}") with
                    {
                        Red = LegRedEntry.Of(line, arms: false, logs)[0],
                    }
                : AgentTestListing.Refused($"the leg '{declared}' came to {verdict}, and listed none of its tests{said}") with
                {
                    Unpassed = LegRedEntry.Unpassed(line, logs),
                }) with { Verdict = verdict, Detail = line.Detail, RunDirectory = tested.Result!.RunDirectory, Waited = WaitedIn(tested.Result), Mend = tested.Mend };
        }
    }

    /// <summary>
    /// Runs the red tests <paramref name="asks"/> names again in the tree <paramref name="request"/> names, for the engine and no call of the agent's (<see cref="ReportedReds"/>):
    /// under the isolation and the process scope each call's legs run under. Null where the isolation refused them and nothing ran.
    /// </summary>
    /// <param name="request">Where they run, and where the run's ledger is kept.</param>
    /// <param name="priority">The run's priority in the machine's queue.</param>
    /// <param name="asks">The tests, by their leg.</param>
    /// <param name="skipBuild">Whether they run on the build that is there.</param>
    /// <param name="watch">Told what holds the legs back.</param>
    /// <param name="cancellationToken">Stops them.</param>
    internal async Task<LegRunResult?> AgainAsync(FlowStepLegsRequest request, int priority, IReadOnlyDictionary<string, Testing.Affected.AgainAsk> asks, bool skipBuild, ILegRunWatch watch, CancellationToken cancellationToken)
        => (await _legs.RunAsync(
                request,
                watch,
                (isolated, kept) => tests.RunAsync(
                    new TestLegsRequest
                    {
                        Directory = request.Tree,
                        LegNames = [.. asks.Keys],
                        Again = leg => asks.GetValueOrDefault(leg),
                        SkipBuild = skipBuild,
                        KeepGoing = true,
                        Watch = kept,
                        WaitsForLocks = true,
                        Isolation = isolated,
                        Priority = priority,
                    },
                    RunId.New(),
                    cancellationToken),
                cancellationToken).ConfigureAwait(false)).Result;

    /// <summary>
    /// The leg a <c>measure</c> or a <c>list_tests</c> call names, as the configuration declares it - the one spelling the
    /// selection resolves a typed name to (<see cref="DeclaredName.In"/>) - once the tree's
    /// <see cref="HarnessLayout.DirectoryName"/> is found as its HEAD holds it, with what the commit the call's run reads it
    /// at holds (<see cref="CheckedAsync"/>); or why the call runs nothing: the directory differs, or no leg of that name is
    /// declared, naming the run's legs.
    /// </summary>
    /// <param name="at">Where the agent works.</param>
    /// <param name="leg">The leg, as the call names it.</param>
    /// <param name="who">What a refusal names as reading the directory: the call.</param>
    /// <param name="records">The call's records, where its own copy of the commit's directory is written.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    private async Task<(string? Declared, string? Refused, CommittedHarness? Committed)> DeclaredAsync(FlowLegToolsGround at, string leg, string who, string records, CancellationToken cancellationToken)
    {
        var (committed, changed) = await CheckedAsync(at, who, records, cancellationToken).ConfigureAwait(false);

        if (changed is not null)
        {
            return (null, changed, null);
        }

        var legs = at.Context.Config.Legs.Keys;

        return DeclaredName.In(legs, leg) is { } declared
            ? (declared, null, committed)
            : (null, $"no leg '{leg}' is declared: the run's legs are {string.Join(", ", legs.Order(StringComparer.Ordinal))}", null);
    }

    /// <summary>
    /// The one run of a leg's tests a <c>measure</c> or a <c>list_tests</c> call makes: the leg <paramref name="declared"/>
    /// tested through the test service as every step of the engine runs legs (<see cref="FlowStepLegs"/>) - in the agent's
    /// tree, or a local copy of it, under the leg's isolation, with what the call's legs hold of the main tree
    /// (<paramref name="hold"/>), at the run's priority - and asked what the call asks of it (<paramref name="asking"/>: the
    /// tests it names to run, or its listing) - its configuration read as <paramref name="committed"/> holds it, the commit the
    /// tree's HEAD named as the call began, before its check (<see cref="LegWorkRequest.Committed"/>). Answers the leg run and the leg's own line; or why there is no line: the isolation's or
    /// the use case's refusal, or the run's own words where it ended before its leg said anything.
    /// </summary>
    private async Task<LegTested> TestedAsync(
        FlowLegToolsGround at,
        FlowStepLegsRequest request,
        string declared,
        CommittedHarness? committed,
        Func<CancellationToken, Task<IDisposable?>>? hold,
        Func<TestLegsRequest, TestLegsRequest> asking,
        CancellationToken cancellationToken)
    {
        FlowStepLegsRan ran;
        Exception? unkept;
        request = request with { Committed = committed };

        try
        {
            (ran, unkept) = await EndedAsync(
                request,
                (legIsolation, kept) => tests.RunAsync(
                    asking(new TestLegsRequest
                    {
                        Directory = at.Tree,
                        Committed = committed,
                        LegNames = [declared],
                        LocalCopy = at.LocalCopy,
                        Watch = kept,
                        WaitsForLocks = true,
                        Isolation = legIsolation,
                        TreeHold = hold,
                        Priority = at.Priority,
                    }),
                    RunId.New(),
                    cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return new LegTested(request, Result: null, Line: null, refused.Message, Unkept: null) { Mend = MendOf(refused) };
        }

        if (ran.Result is not { } result)
        {
            return new LegTested(request, Result: null, Line: null, ran.Refusal!, unkept) { Mend = new(EndMendedBy.Person) };
        }

        var line = result.Report.Lines.FirstOrDefault(one => one.Leg == declared);

        return FlowStepLegs.EndedOutsideItsLegs(result, [declared]) || line is null
            ? new LegTested(request, result, Line: null, result.Message, unkept) { Mend = MendOf(result) }
            : new LegTested(request, result, line, Refusal: null, unkept) { Mend = MendOf(result) };
    }

    /// <summary>What a <c>measure</c> or <c>list_tests</c> call's one test run came to (<see cref="TestedAsync"/>).</summary>
    /// <param name="Request">What the run was asked of the one way the engine runs legs.</param>
    /// <param name="Result">The leg run; null where nothing was run.</param>
    /// <param name="Line">The leg's own line; null where it has none.</param>
    /// <param name="Refusal">Why it has no line; null where it has one.</param>
    /// <param name="Unkept">What the file system failed of the run's records once its legs had ended (<see cref="EndedAsync"/>); null where they are kept.</param>
    private sealed record LegTested(FlowStepLegsRequest Request, LegRunResult? Result, LedgerLine? Line, string? Refusal, Exception? Unkept)
    {
        /// <summary>Who mends what ended it, where no change of the code does.</summary>
        public EndMend? Mend { get; init; }
    }

    /// <summary>
    /// Who mends what ended a call's legs, where no change of the code does: of a run that ended outside its legs by what ended it, and of any other by its legs' lines together
    /// (<see cref="EndMends.OfSeveral"/>). Null where the code mends one of them, and where nothing is to be mended.
    /// </summary>
    private static EndMend? MendOf(LegRunResult result)
    {
        if (result.EndedBy is { } ended)
        {
            return MendOf(ended);
        }

        var each = result.Report.Lines.Select(line => (By: EndMends.Of(line.Verdict, line.Mend, line.Lacks), Said: line.Mend)).ToList();
        var by = each.Count == 0 ? EndMends.Of(result.ExitCode, result.Cause) : EndMends.OfSeveral(each.Select(line => line.By));

        return by is null or EndMendedBy.Code ? null : each.FirstOrDefault(line => line.By == by && line.Said?.By == by).Said ?? new EndMend(by.Value);
    }

    /// <summary>Who mends the refusal <paramref name="refused"/>, where no change of the code does: none for a call that asked for what there is not, which the agent asks otherwise.</summary>
    private static EndMend? MendOf(HarnessException refused)
    {
        if (refused.ExitCode == HarnessExit.UsageError)
        {
            return null;
        }

        var said = EndMends.Of(refused);
        var by = said?.By ?? EndMends.Of(refused.ExitCode, OutcomeCause.None);

        return by is null or EndMendedBy.Code ? null : said ?? new EndMend(by.Value);
    }

    /// <summary>
    /// The legs a call runs, run by <paramref name="legs"/> as every step of the engine runs them, with what the file system
    /// failed of their records - the ledger whole, a red leg's log copied - once they had ended: handed back beside what they
    /// came to, for the call says how they ended before it says its record is lost (<see cref="Recorded"/>). What fails before
    /// they end goes on as it came.
    /// </summary>
    private async Task<(FlowStepLegsRan Ran, Exception? Unkept)> EndedAsync(FlowStepLegsRequest request, Func<ILegIsolation, ILegRunWatch, Task<LegRunResult>> legs, CancellationToken cancellationToken)
    {
        LegRunResult? ended = null;

        try
        {
            return (await _legs.RunAsync(request, LegsProgress.OfCall(), async (isolated, kept) => ended = await legs(isolated, kept).ConfigureAwait(false), cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception unkept) when (ended is not null && KnownCauses.FileFailure(unkept))
        {
            return (new FlowStepLegsRan(ended, Refusal: null, Isolation: []), unkept);
        }
    }

    /// <summary>
    /// What a call whose legs ended answers: <paramref name="said"/> of <paramref name="logs"/>, which keeps what its red legs'
    /// logs and digests are read by as it names them. Every write made once the legs have ended is the call's record, so where
    /// the file system failed one - <paramref name="unkept"/>, or a keeping of a log or a digest the answer makes
    /// (<see cref="RecordUnkeptException"/>) - the answer is raised as that write's failure (<see cref="StoreWriteFailure"/>), with
    /// whether the call did what it was asked as <paramref name="done"/> reads it of the answer its legs came to, so the agent is
    /// told that it ran and how it ended, never that it failed. A log that does not read is no write of the record: its entry
    /// is answered with the root and the last lines (<see cref="ResultDigest.Handed"/>).
    /// </summary>
    private static T Recorded<T>(Exception? unkept, Func<Func<LedgerLine, string?, RedLog?>, T> said, Func<LedgerLine, string?, RedLog?> logs, Func<T, bool> done)
    {
        if (unkept is null)
        {
            try
            {
                return said(logs);
            }
            catch (RecordUnkeptException failed)
            {
                unkept = failed.InnerException!;
            }
        }

        // No log is named, so nothing is written again to tell how the legs ended.
        throw new StoreWriteFailure(unkept, "keeping the call's record") { Done = done(said(static (_, _) => null)) };
    }

    /// <summary>One <c>build_leg</c> call answered: the legs it names built through the build service, as a <c>build</c> step builds them, tested nothing.</summary>
    private async Task<AgentLegRun> BuiltAsync(FlowLegToolsGround at, AgentBuildCall call, CancellationToken cancellationToken)
    {
        var who = CallOf(at, AgentLegCalls.BuildToolName, call.Id);
        var (committed, changed) = await CheckedAsync(at, who, call.Records, cancellationToken).ConfigureAwait(false);

        if (changed is not null)
        {
            return AgentLegRun.Refused(changed);
        }

        return await LegsAsync(
            RequestOf(at, call.Records, who) with { Committed = committed },
            call.LogNamed,
            call.DigestRead,
            (legIsolation, kept) => builds.RunAsync(
                new BuildLegsRequest
                {
                    Directory = at.Tree,
                    Committed = committed,
                    LegNames = call.Legs,
                    KeepGoing = call.KeepGoing,
                    LocalCopy = at.LocalCopy,
                    Watch = kept,
                    WaitsForLocks = true,
                    Isolation = legIsolation,
                    TreeHold = call.HoldTree,
                    Priority = at.Priority,
                },
                RunId.New(),
                cancellationToken),
            cancellationToken,
            saysBuilt: at.Tree).ConfigureAwait(false);
    }

    /// <summary>
    /// One <c>run_runner</c> call answered: the runner it names - one the configuration declares - run through the runner
    /// service on the legs it names, the runner's own where it names none, as a <c>run</c> step runs it, its inputs held
    /// to what an agent's call may give (<see cref="InputsGiven.Agent"/>). Whether it writes the tree is the runner
    /// service's to decide, by the configuration the legs run with (<see cref="RunnerLegsRequest.WritesTheTree"/>), and the
    /// agent's rule is what it asks: a runner that writes the tree - or a run check of it that does - works in the agent's
    /// tree itself, as a run step's does in its, and is refused, nothing run, where the agent writes no file, where its step
    /// narrows what it writes, for a runner's writes cannot be held to the paths it names, and where the agent has no tree
    /// of its own.
    /// </summary>
    private async Task<AgentLegRun> RanAsync(FlowLegToolsGround at, AgentRunnerCall call, CancellationToken cancellationToken)
    {
        var who = CallOf(at, AgentLegCalls.RunRunnerToolName, call.Id);

        // The commit whose configuration and actions the run reads, taken before the check (HarnessConfigAtHead.CheckedAsync).
        var (committed, changed) = await CheckedAsync(at, who, call.Records, cancellationToken).ConfigureAwait(false);

        if (changed is not null)
        {
            return AgentLegRun.Refused(changed);
        }

        string runner;

        try
        {
            runner = RunnerSelection.NameOf(at.Context.Config, call.Runner);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return AgentLegRun.Refused(refused.Message);
        }

        // What follows a runner's writes of the tree is the call's - the run's graph synced - run inside what the legs hold
        // of the tree as the last that worked in it leaves, where the runner writes it as the declaration the legs run with
        // says (RunnerLegsRequest.TreeWritten).
        return await LegsAsync(
            RequestOf(at, call.Records, who) with { Committed = committed },
            call.LogNamed,
            call.DigestRead,
            (legIsolation, kept) => runners.RunAsync(
                new RunnerLegsRequest
                {
                    Directory = at.Tree,
                    Committed = committed,
                    LegNames = call.Legs.Count == 0 ? null : call.Legs,
                    Runner = runner,
                    Inputs = call.Inputs,
                    LocalCopy = at.LocalCopy,
                    WritesTheTree = who => WhyItMayNotWrite(at, who),
                    Watch = kept,
                    WaitsForLocks = true,
                    Isolation = legIsolation,
                    TreeHold = call.HoldTree,
                    TreeWritten = call.TreeWritten,
                    Priority = at.Priority,
                },
                RunId.New(),
                cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Why the agent on <paramref name="at"/> may not let <paramref name="who"/> - a runner, or a run check of it, as the
    /// runner service names it - write the tree: it writes no file, its step narrows what it writes, or it has no tree of its
    /// own; null where it may.
    /// </summary>
    private static string? WhyItMayNotWrite(FlowLegToolsGround at, string who)
    {
        var writes = $"{who} writes the tree (writesTree)";

        return !at.Ground.Given.Contains(AgentCapability.Write) ? $"{writes}, and this agent writes no file. Nothing was run."
            : at.Ground.Writes is { } narrowed ? $"{writes}, and this step writes {string.Join(", ", narrowed)} alone, which a runner's writes cannot be held to. Nothing was run."
            : at.LocalCopy ? $"{writes}, and this agent has no tree of its own to write: it reads the main checkout. Nothing was run."
            : null;
    }

    /// <summary>
    /// A <c>build_leg</c> or <c>run_runner</c> call's legs run by <paramref name="legs"/>, as every step of the engine runs
    /// them, and answered with what a leg step of the same work answers (<see cref="LegStepRunner.Output"/>) - each red
    /// leg's log named by what <paramref name="named"/> names it by - with the isolation they were
    /// decided under and the run's own summary, and where each leg builds, to an agent whose tree is
    /// <paramref name="saysBuilt"/> where it is given; or why nothing ran: the isolation's refusal, or the use case's.
    /// </summary>
    private async Task<AgentLegRun> LegsAsync(
        FlowStepLegsRequest request,
        Func<string, string?> named,
        Func<string?, ResultDigest, string?> read,
        Func<ILegIsolation, ILegRunWatch, Task<LegRunResult>> legs,
        CancellationToken cancellationToken,
        string? saysBuilt = null)
    {
        FlowStepLegsRan ran;
        Exception? unkept;

        try
        {
            (ran, unkept) = await EndedAsync(request, legs, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return AgentLegRun.Refused(refused.Message) with { Mend = MendOf(refused) };
        }

        if (ran.Result is not { } result)
        {
            return AgentLegRun.Refused(ran.Refusal!) with { Mend = new(EndMendedBy.Person) };
        }

        var output = Recorded(unkept, logs => LegStepRunner.Output(result, arms: false, logs), LogsFor(request, named, read), AgentLegCalls.Passed);

        if (saysBuilt is not null && AgentLegCalls.BuiltIn(saysBuilt, result.Report.Lines) is { } built)
        {
            output["built"] = built;
        }

        output["summary"] = result.Message;
        output["isolation"] = ran.Isolation;
        WaitedIn(result).SaidIn(output);

        return new AgentLegRun(output, Refusal: null) { Mend = MendOf(result) };
    }

    /// <summary>What the legs of a call's run waited to be let start, as the run's own record tells it; no wait where the call made no run.</summary>
    private LegsWaited WaitedIn(LegRunResult? result) => result?.RunDirectory is { Length: > 0 } run ? LegWaits.Read(_fileSystem, run) : LegsWaited.None;

    /// <summary>How a refusal names a call of <paramref name="tool"/>: by its id, and the step's instance or the side-task it is of.</summary>
    private static string CallOf(FlowLegToolsGround at, string tool, string id) => $"the {tool} call '{id}' of {at.Who}";

    /// <summary>
    /// What the commit the call <paramref name="who"/>'s run reads the agent's tree's .harness-config at holds - the commit
    /// taken before the check (<see cref="HarnessConfigAtHead.CheckedAsync"/>), its directory as its copy in the run's own
    /// place holds it, written by the first call whose commit holds that directory alike, and a copy of the call's own in its
    /// records, which each step is started at, in and handed where it lies in the directory
    /// (<see cref="CommittedHarness.WrittenOutAsync"/>) - or why it runs nothing:
    /// the directory differs from HEAD, git could not say whether it does, the configuration the commit holds is none,
    /// refused or held as a link, or the directory could not be written out, each in its own words. A link the commit holds
    /// elsewhere, or a name of it not in UTF-8, refuses no call: only the runner whose action it reaches or whose action's
    /// directory holds it, as that runner is read (<see cref="CommittedHarness.ActionAt"/>). Neither for a tree no work tree
    /// of git's holds, nor one whose HEAD names no commit yet, whose own files its run reads.
    /// </summary>
    private async Task<(CommittedHarness? Committed, string? Refusal)> CheckedAsync(FlowLegToolsGround at, string who, string records, CancellationToken cancellationToken)
    {
        var (head, refusal) = await HarnessConfigAtHead.CheckedAsync(git, at.Tree, at.Context.Config.Worktrees.Root, who, cancellationToken).ConfigureAwait(false);

        return head is null
            ? (null, refusal)
            : await CommittedHarness
                .WrittenOutAsync(git, _fileSystem, permissions, head, at.Context.Config.Worktrees.Root, at.CommittedCopies, Path.Combine(records, CommittedHarness.DirectoryName), who, Left(at), cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// Says, as the command's warning, what a call's write-out of the commit left that could not be removed - the part of a
    /// call whose move came second (<see cref="CommittedHarness.MaterializeAsync"/>): the call goes on, and it is never dropped.
    /// </summary>
    private Action<string> Left(FlowLegToolsGround at) => left => _output.Warn(at.Command, left);

    /// <summary>
    /// What a call asks of the one way the engine runs legs: the agent's tree, the call's records, and how a refusal names it -
    /// what it changed of the tree kept beside its records, a build's as a measure's, so what it left is never taken for an edit.
    /// </summary>
    private static FlowStepLegsRequest RequestOf(FlowLegToolsGround at, string records, string refused)
        => new(at.Context.Config, at.Context.Layout.MainCheckoutRoot, at.Tree, at.StepDirectory, records, at.RedLogs, refused, at.Command) { KeepsTree = at.RedLogs };

    /// <summary>
    /// A red leg's log of a phase it did not pass, as the call's records keep it, named as the agent is told where a file is
    /// (the call's <c>LogNamed</c>), and read by the id its <c>read_result</c> reads it and its digest's items by (the
    /// call's <c>DigestRead</c>); none where it names it by nothing.
    /// </summary>
    private Func<LedgerLine, string?, RedLog?> LogsFor(FlowStepLegsRequest request, Func<string, string?> named, Func<string?, ResultDigest, string?> read)
        => (line, phase) => _legs.RedLogOf(line, phase, request, log => Kept(() => named(log)), (log, digest) => Kept(() => read(log, digest)));

    /// <summary>
    /// What <paramref name="keep"/> keeps of the call's record - a red leg's log handed, a digest kept whole for its id - a file
    /// failure of it raised as the record's (<see cref="RecordUnkeptException"/>), so <see cref="Recorded"/> takes that alone for one.
    /// </summary>
    private static string? Kept(Func<string?> keep)
    {
        try
        {
            return keep();
        }
        catch (Exception failed) when (KnownCauses.FileFailure(failed))
        {
            throw new RecordUnkeptException(failed);
        }
    }

    /// <summary>A file failure of a keeping of a call's record, as <see cref="Kept"/> raises it for <see cref="Recorded"/>, which alone catches it.</summary>
    /// <param name="failed">What the file system failed.</param>
    private sealed class RecordUnkeptException(Exception failed) : Exception(failed.Message, failed);
}
