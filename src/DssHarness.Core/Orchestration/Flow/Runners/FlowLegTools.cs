using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Where an agent's leg tools run, and how their calls are named: what <see cref="FlowLegTools.Of"/> builds them over.</summary>
/// <param name="Context">The repository and its configuration, as the main checkout reads them.</param>
/// <param name="Tree">The tree the agent works in: its own worktree, or the main checkout.</param>
/// <param name="LocalCopy">
/// Whether each leg works in a local copy of <paramref name="Tree"/>, as a leg's local copy is made: for an agent that only
/// reads and has no tree of its own, so no fold in flight changes what it builds and nothing it runs writes the main
/// checkout. A runner that writes the tree is refused there, for it has no tree of its own to write.
/// </param>
/// <param name="Ground">The agent's ground: whether it runs at all, and whether - and where - it writes.</param>
/// <param name="StepDirectory">The step's own directory - a side-task's records' - where what a call's legs start bound is recorded while anything is in it.</param>
/// <param name="Who">What a refusal of a call names it by beside its id: the step's instance, quoted, or the side-task.</param>
/// <param name="Command">What a line said of a call's legs' work is said as: <c>reason</c>, or <c>side-task</c>.</param>
/// <param name="RedLogs">Whether each red leg's failing log is kept in the call's records: where the agent works in a worktree of its own, which goes when the agent does.</param>
public sealed record FlowLegToolsGround(HarnessContext Context, string Tree, bool LocalCopy, AgentPolicyGround Ground, string StepDirectory, string Who, string Command, bool RedLogs)
{
    /// <summary>
    /// The priority a call's legs ask the machine's dispatch queue at: the run's, as its step's own legs would; the least for
    /// a side-task, which belongs to no run.
    /// </summary>
    public int Priority { get; init; } = DispatchOrder.LeastPriority;
}

/// <summary>
/// The one builder of an agent's leg tools (<see cref="AgentLegs"/>) - a reason step's and a side-task's alike: each call
/// run as every step of the engine runs legs (<see cref="FlowStepLegs"/>) - the isolation decided first, and where
/// <c>agentPolicy.isolation</c> is <c>required</c> and this machine has none, nothing run; under the step's process scope;
/// the ledger kept in the call's own records - and answered as a leg step of the same work is, each red leg's entry by
/// its one owner (<see cref="LegRedEntry"/>), its log named only where the agent may read it. <c>measure</c> tests one
/// cell through the test service; <c>build_leg</c> builds through the build service, as a <c>build</c> step does;
/// <c>run_runner</c> runs a runner the configuration declares through the runner service, as a <c>run</c> step does - one
/// that writes the tree in the agent's tree itself, and only where the agent writes the tree unnarrowed, as the runner
/// service asks it by the declaration the legs run with. What a call's legs hold of the main tree is the call's to hand
/// (<see cref="AgentBuildCall.HoldTree"/>) and the leg run's to take, in its order: once each leg that works in the tree
/// is admitted, never while it waits for its slot.
/// </summary>
/// <param name="fileSystem">Keeps each call's ledger and red logs.</param>
/// <param name="output">Says a write of a call's ledger the file system refused as its legs' run went.</param>
/// <param name="children">Records in the step's directory the group of what a call's legs start bound, while anything is in it.</param>
/// <param name="isolation">Decides the isolation the work of a call's legs is held inside.</param>
/// <param name="tests">Tests a leg, for <c>measure</c>.</param>
/// <param name="builds">Builds legs, for <c>build_leg</c>.</param>
/// <param name="runners">Runs a runner on its legs, for <c>run_runner</c>.</param>
public sealed class FlowLegTools(IFileSystem fileSystem, IHarnessOutput output, ChildSessions children, IAgentIsolation isolation, ITestLegs tests, IBuildLegs builds, IRunnerLegs runners)
{
    private readonly FlowStepLegs _legs = new(fileSystem, output, children, isolation);

    /// <summary>
    /// The leg tools an agent on <paramref name="at"/> is given: each one whose row of the registry gives it to the agent's
    /// ground (<see cref="Agents.Runtime.AgentTools.GivenOn(AgentPolicyGround, string)"/>, the one rule of where a tool is offered) -
    /// <c>measure</c> and <c>build_leg</c> where the repository declares a leg, and <c>run_runner</c> where it declares a
    /// runner too; none where the repository declares no leg, for there is nothing to build or run on.
    /// </summary>
    /// <param name="at">Where the agent works, and how its calls are named.</param>
    public AgentLegs? Of(FlowLegToolsGround at)
    {
        ArgumentNullException.ThrowIfNull(at);

        var config = at.Context.Config;
        var measures = Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentMeasureSupport.ToolName);
        var builds = Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentLegCalls.BuildToolName);
        var runs = config.PredefinedRunners.Count > 0 && Agents.Runtime.AgentTools.GivenOn(at.Ground, AgentLegCalls.RunRunnerToolName);

        if (config.Legs.Count == 0 || !(measures || builds || runs))
        {
            return null;
        }

        return new AgentLegs
        {
            Measure = measures ? (call, token) => MeasuredAsync(at, call, token) : null,
            Build = builds ? (call, token) => BuiltAsync(at, call, token) : null,
            RunRunner = runs ? (call, token) => RanAsync(at, call, token) : null,
            Runners = [.. config.PredefinedRunners.Keys.Order(StringComparer.Ordinal)],
        };
    }

    /// <summary>
    /// One measure call answered: the leg it names, built as the variant it names - the build configuration the leg's own
    /// configuration declares, the only one a measurement of the leg runs - tested with the filter it names through the
    /// test service. What it showed is read by the one owner of what a leg's verdict means
    /// (<see cref="FlowLegVerdicts.ClassOf"/>): a red leg - its build or its tests failed - is measured and failed, with its
    /// entry as a leg step hands it; a leg that passed is measured and passed; and every other verdict - a leg that reached
    /// none of its own (refused by a lock, skipped, not admitted, stopped, its inputs moved) or a failure that is no finding
    /// about the code (a filter that matched no test, a log another run's, no verdict reached) - measured nothing of the
    /// cell, and is answered unmeasured with the leg's own words as why and what it showed, by the owner of a red leg's
    /// entry (<see cref="LegRedEntry.Unpassed"/>): its last lines and its log. A leg that is not declared, a configuration the leg
    /// does not build, a run its isolation or its use case refused, or one that ended before its leg said anything, is
    /// answered unmeasured too, with the reason. The leg is named, after the door, as the configuration declares it - the
    /// one spelling the selection resolves a typed name to (<see cref="DeclaredName.In"/>) - so a leg asked in another case
    /// is run, and its line found, by the name its ledger gives it.
    /// </summary>
    private async Task<AgentMeasureAnswer> MeasuredAsync(FlowLegToolsGround at, AgentMeasureCall call, CancellationToken cancellationToken)
    {
        var config = at.Context.Config;

        if (DeclaredName.In(config.Legs.Keys, call.Leg) is not { } declared)
        {
            return Unmeasured($"no leg '{call.Leg}' is declared: the run's legs are {string.Join(", ", config.Legs.Keys.Order(StringComparer.Ordinal))}");
        }

        var leg = config.Legs[declared];

        if (!string.Equals(call.Variant, leg.Config, StringComparison.Ordinal))
        {
            return Unmeasured($"the leg '{declared}' builds the configuration '{leg.Config}'");
        }

        var request = RequestOf(at, call.Records, $"the {AgentMeasureSupport.ToolName} call '{call.Id}' of {at.Who}");
        FlowStepLegsRan ran;

        try
        {
            ran = await _legs.RunAsync(
                request,
                watch: null,
                (legIsolation, kept) => tests.RunAsync(
                    new TestLegsRequest
                    {
                        Directory = at.Tree,
                        LegNames = [declared],
                        Filters = call.Filter.Length > 0 ? [call.Filter] : [],
                        LocalCopy = at.LocalCopy,
                        Watch = kept,
                        Isolation = legIsolation,
                        TreeHold = call.HoldTree,
                        Priority = at.Priority,
                    },
                    RunId.New(),
                    cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused)
        {
            return Unmeasured(refused.Message);
        }

        if (ran.Result is not { } result)
        {
            return Unmeasured(ran.Refusal!);
        }

        var line = result.Report.Lines.FirstOrDefault(one => one.Leg == declared);

        if (FlowStepLegs.EndedOutsideItsLegs(result, [declared]) || line is null)
        {
            return Unmeasured(result.Message) with { RunDirectory = result.RunDirectory };
        }

        var verdict = Verdicts.Display(line.Verdict);

        return (FlowLegVerdicts.ClassOf(line.Verdict) switch
        {
            FlowLegClass.Red => new AgentMeasureAnswer(Measured: true, Passed: false, verdict, line.Detail, Reason: null)
            {
                Red = LegRedEntry.Of(line, arms: false, LogsFor(request, call.Reads))[0],
            },
            FlowLegClass.None when line.Verdict == LegVerdict.Passed => new AgentMeasureAnswer(Measured: true, Passed: true, verdict, line.Detail, Reason: null),
            _ => new AgentMeasureAnswer(
                Measured: false,
                Passed: false,
                verdict,
                line.Detail,
                $"the leg '{declared}' came to {verdict}, which measures nothing of the cell{(line.Detail is { Length: > 0 } said ? $": {said}" : string.Empty)}")
            {
                Unpassed = LegRedEntry.Unpassed(line, LogsFor(request, call.Reads)),
            },
        }) with { RunDirectory = result.RunDirectory };

        static AgentMeasureAnswer Unmeasured(string why) => new(Measured: false, Passed: false, Verdict: string.Empty, Detail: null, Reason: why);
    }

    /// <summary>One <c>build_leg</c> call answered: the legs it names built through the build service, as a <c>build</c> step builds them, tested nothing.</summary>
    private Task<AgentLegRun> BuiltAsync(FlowLegToolsGround at, AgentBuildCall call, CancellationToken cancellationToken)
        => LegsAsync(
            RequestOf(at, call.Records, $"the {AgentLegCalls.BuildToolName} call '{call.Id}' of {at.Who}"),
            call.Reads,
            (legIsolation, kept) => builds.RunAsync(
                new BuildLegsRequest
                {
                    Directory = at.Tree,
                    LegNames = call.Legs,
                    KeepGoing = call.KeepGoing,
                    LocalCopy = at.LocalCopy,
                    Watch = kept,
                    Isolation = legIsolation,
                    TreeHold = call.HoldTree,
                    Priority = at.Priority,
                },
                RunId.New(),
                cancellationToken),
            cancellationToken);

    /// <summary>
    /// One <c>run_runner</c> call answered: the runner it names - one the configuration declares - run through the runner
    /// service on the legs it names, the runner's own where it names none, as a <c>run</c> step runs it, its inputs held
    /// to what an agent's call may give (<see cref="InputsGivenBy.Agent"/>). Whether it writes the tree is the runner
    /// service's to decide, by the configuration the legs run with (<see cref="RunnerLegsRequest.WritesTheTree"/>), and the
    /// agent's rule is what it asks: a runner that writes the tree - or a run check of it that does - works in the agent's
    /// tree itself, as a run step's does in its, and is refused, nothing run, where the agent writes no file, where its step
    /// narrows what it writes, for a runner's writes cannot be held to the paths it names, and where the agent has no tree
    /// of its own.
    /// </summary>
    private async Task<AgentLegRun> RanAsync(FlowLegToolsGround at, AgentRunnerCall call, CancellationToken cancellationToken)
    {
        string runner;

        try
        {
            runner = RunnerSelection.NameOf(at.Context.Config, call.Runner);
        }
        catch (HarnessException refused)
        {
            return AgentLegRun.Refused(refused.Message);
        }

        // What follows a runner's writes of the tree is the call's - the run's graph synced - run inside what the legs hold
        // of the tree as the last that worked in it leaves, where the runner writes it as the declaration the legs run with
        // says (RunnerLegsRequest.TreeWritten).
        return await LegsAsync(
            RequestOf(at, call.Records, $"the {AgentLegCalls.RunRunnerToolName} call '{call.Id}' of {at.Who}"),
            call.Reads,
            (legIsolation, kept) => runners.RunAsync(
                new RunnerLegsRequest
                {
                    Directory = at.Tree,
                    LegNames = call.Legs.Count == 0 ? null : call.Legs,
                    Runner = runner,
                    Inputs = call.Inputs,
                    InputsGivenBy = InputsGivenBy.Agent,
                    LocalCopy = at.LocalCopy,
                    WritesTheTree = who => WhyItMayNotWrite(at, who),
                    Watch = kept,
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
    /// leg's log named only where <paramref name="reads"/> says the agent may read it - with the isolation they were
    /// decided under and the run's own summary; or why nothing ran: the isolation's refusal, or the use case's.
    /// </summary>
    private async Task<AgentLegRun> LegsAsync(FlowStepLegsRequest request, Func<string, bool> reads, Func<ILegIsolation, ILegRunWatch, Task<LegRunResult>> legs, CancellationToken cancellationToken)
    {
        FlowStepLegsRan ran;

        try
        {
            ran = await _legs.RunAsync(request, watch: null, legs, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException refused)
        {
            return AgentLegRun.Refused(refused.Message);
        }

        if (ran.Result is not { } result)
        {
            return AgentLegRun.Refused(ran.Refusal!);
        }

        var output = LegStepRunner.Output(result, arms: false, LogsFor(request, reads));
        output["summary"] = result.Message;
        output["isolation"] = ran.Isolation;

        return new AgentLegRun(output, Refusal: null);
    }

    /// <summary>What a call asks of the one way the engine runs legs: the agent's tree, the call's records, and how a refusal names it.</summary>
    private static FlowStepLegsRequest RequestOf(FlowLegToolsGround at, string records, string refused)
        => new(at.Context.Config, at.Context.Layout.MainCheckoutRoot, at.Tree, at.StepDirectory, records, at.RedLogs, refused, at.Command);

    /// <summary>Where a red leg's log of a phase it did not pass is, as the call's records keep it, named only where the agent may read it.</summary>
    private Func<LedgerLine, string?, string?> LogsFor(FlowStepLegsRequest request, Func<string, bool> reads)
        => (line, phase) => _legs.LogOf(line, phase, request) is { } log && reads(log) ? log : null;
}
