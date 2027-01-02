using System.Diagnostics;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Application.Legs;

/// <summary>What a command's <c>--force-lock</c> comes to: <see cref="LockForce.Given"/> where it was given, else <see cref="LockForce.Offered"/> - the one way a command that has the option says so.</summary>
public static class LockForces
{
    /// <summary>The force of a command that has <c>--force-lock</c>, <paramref name="given"/> or not.</summary>
    /// <param name="given">Whether the option was given.</param>
    public static LockForce Of(bool given) => given ? LockForce.Given : LockForce.Offered;
}

/// <summary>
/// What every command that runs legs was asked, as its command line gave it: the directory, the legs, the lock, the
/// staging and the host dispatching here - and nothing a command among them does not honour, so no request carries a
/// value its use case would let pass without a word (<see cref="LegWorkRequest"/>, <see cref="LegWorkWithSetUpsRequest"/>).
/// </summary>
public abstract record LegCommandRequest
{
    /// <summary>The directory to act on, absolute and already confirmed to exist.</summary>
    public required string Directory { get; init; }

    /// <summary>Only these legs or leg sets, as they were named; <see langword="null"/> for every declared leg.</summary>
    public IReadOnlyList<string>? LegNames { get; init; }

    /// <summary>
    /// What the command's <c>--force-lock</c> comes to (<see cref="LockForces.Of"/>): a lock another run holds, on this host
    /// or another, taken where given and it stood as the command began - always a human decision. <see cref="LockForce.Unoffered"/> where the asking command
    /// has no such option - a flow's leg step, an agent's <c>build_leg</c> and <c>measure</c> - so its refusals name the
    /// file to remove rather than an option it lacks.
    /// </summary>
    public LockForce ForceLock { get; init; }

    /// <summary>Whether the per-leg ledger is asked for as data.</summary>
    public bool Json { get; init; }

    /// <summary>Run on what a previous sync staged, making nothing.</summary>
    public bool UseStaged { get; init; }

    /// <summary>
    /// The host this machine is to the machine that dispatched a leg here, or <see langword="null"/> where this
    /// machine placed it itself.
    /// </summary>
    public HostId? Here { get; init; }

    /// <summary>
    /// Who is told of the run's legs as it goes - placed, each copy made, each ended - or <see langword="null"/> where
    /// nobody is: no command line gives one, and a step of an orchestrator run lets its tree go by it.
    /// </summary>
    public ILegRunWatch? Watch { get; init; }

    /// <summary>
    /// Whether each leg waits for a lock another run holds, for as long as that run stands, in place of ending
    /// refused-locked: said by a step of an orchestrator run and by an agent's leg tool call, and by no command line.
    /// </summary>
    public bool WaitsForLocks { get; init; }

    /// <summary>
    /// Whether the run, once it is stopped, brings back what it left on its hosts before it answers
    /// (<see cref="LegRunRequest.BringsLeftBack"/>): said by every command line, whose person may end that with a second
    /// interrupt, and by no step of an orchestrator run and no agent's leg tool call, whose stop is waited for so long and no longer.
    /// </summary>
    public bool BringsLeftBack { get; init; }

    /// <summary>
    /// What holds the work of each leg this machine runs inside the operating system's isolation
    /// (<see cref="LegRunRequest.Isolation"/>), or <see langword="null"/> where none does: no command line gives one, and a
    /// step of an orchestrator run holds what its agents wrote in it.
    /// </summary>
    public ILegIsolation? Isolation { get; init; }

    /// <summary>
    /// The run's priority, as a workflow declared it: what multiplies its tenant's share of the dispatch queue's fair
    /// order, the least (<see cref="DispatchOrder.LeastPriority"/>) where nothing declared one. A command line gives none.
    /// </summary>
    public int Priority { get; init; } = DispatchOrder.LeastPriority;
}

/// <summary>
/// What a build, a test run and a run of a runner were asked beyond what every command that runs legs takes: the commit a
/// leg tool's call reads the configuration at, the timing, whether the legs they build go on past failing units, and the
/// two options that say where this run's own legs work,
/// whose rule (<see cref="DssHarness.Core.Legs.LegTrees.Asked(bool, bool)"/>) is asked in the core: by a build and a test
/// before any configuration is read, and by a run of a runner once the runner it names is read, since whether that runner
/// writes the tree is part of where its legs work. A sweep of check-mutations takes none of them, and its request has
/// none: an arm's build is judged by whether, and where, it fails, which going on past its first failure would only
/// make longer.
/// </summary>
public abstract record LegWorkRequest : LegCommandRequest
{
    /// <summary>
    /// Where this run reads the tree's <see cref="Repository.HarnessLayout.DirectoryName"/> from: the commit the tree's HEAD
    /// named as a leg tool's call began, before its check (<see cref="Repository.CommittedHarness"/>), so no write of the tree
    /// after the check is what its legs run
    /// by - the configuration every read of it the run makes, where its legs are placed and where each is run
    /// (<see cref="LegRunRequest.Committed"/>), and each action a runner's legs run (<see cref="Runners.RunnerRunRequest.Committed"/>).
    /// Null where the tree's files are read: a person's command. A leg tool's call builds, tests and runs a runner alone, so a
    /// sweep of check-mutations and a proof of the affected tests, which no call makes, take none.
    /// </summary>
    public Repository.CommittedHarness? Committed { get; init; }

    /// <summary>Report the profile timing.</summary>
    public bool Time { get; init; }

    /// <summary>
    /// Whether each leg the command builds goes on past the units that fail to build (<see cref="Build.KeepGoing.Option"/>), so
    /// its line names every one: a build, a test that builds first and a run that builds its legs alike.
    /// </summary>
    public bool KeepGoing { get; init; }

    /// <summary>Whether <c>--local-copy</c> was given.</summary>
    public bool LocalCopy { get; init; }

    /// <summary>Whether <c>--in-place</c> was given.</summary>
    public bool InPlace { get; init; }

    /// <summary>
    /// What the run holds of the trees its legs read and work in, once each leg that works in its tree itself is admitted
    /// (<see cref="LegRunRequest.TreeHold"/>), or <see langword="null"/> where it holds nothing of them: no command line
    /// gives one, and a side-task's leg tool call holds the main tree's write lock by it.
    /// </summary>
    public Func<CancellationToken, Task<IDisposable?>>? TreeHold { get; init; }
}

/// <summary>
/// What a test run and a run of a runner were asked beyond a build: whether each leg brings up the set-ups its work names.
/// A build's work names none, and its request has no such question.
/// </summary>
public abstract record LegWorkWithSetUpsRequest : LegWorkRequest
{
    /// <summary>Whether each leg brings up the set-ups its work names before that work, and down after it.</summary>
    public bool SetUp { get; init; }
}

/// <summary>
/// Builds every selected leg: the use case the <c>build</c> command runs, and a step of an orchestrator run will call,
/// over the leg machinery both share.
/// </summary>
public interface IBuildLegs : IUseCase
{
    /// <summary>Builds every selected leg and answers what the run reached.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="run">The run, begun before anything could refuse it.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>What the run reached, in the terms its caller answers in.</returns>
    Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default);
}

/// <summary>What a build was asked: the legs, and nothing beyond what every command whose legs do work in a tree takes.</summary>
public sealed record BuildLegsRequest : LegWorkRequest;

/// <summary>
/// Builds every selected leg, each in its own variant-keyed build directory, and checks that it produced what the
/// project declares.
/// </summary>
public sealed class BuildLegs(IBuildService builds, LegRunService runs) : IBuildLegs
{
    private readonly IBuildService _builds = builds;
    private readonly LegRunService _runs = runs;

    /// <inheritdoc/>
    public async Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(run);

        var forcing = await _runs.ForcingAsync(request.Directory, request.ForceLock, run, cancellationToken).ConfigureAwait(false);

        return await _runs.ExecuteAsync(
            BuildService.CommandName,
            run,
            new LegRunRequest(
                request.Directory,
                request.LegNames,
                forcing,
                request.Json,
                request.UseStaged,
                request.Time,
                request.Here,
                RemoteArguments(request))
            {
                Workload = LegWorkload.BuildOnly,
                Committed = request.Committed,
                LocalTrees = LegTrees.Asked(request.LocalCopy, request.InPlace),
                Watch = request.Watch,
                WaitsForLocks = request.WaitsForLocks,
                BringsLeftBack = request.BringsLeftBack,
                Isolation = request.Isolation,
                TreeHold = request.TreeHold,
                Priority = request.Priority,
                KeepGoing = request.KeepGoing,
            },
            (work, token) => BuildLegAsync(_builds, work, token),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The options a host running one of this run's legs is given, so it runs the command this
    /// machine was asked to run rather than a bare one.
    /// </summary>
    /// <remarks>
    /// <c>--legs</c> and <c>--json</c> are supplied by the dispatch itself, and the lock and the
    /// staging are this machine's decisions about its own state: a host reached for one leg takes
    /// its own lock and acts on the copy sync just wrote.
    /// </remarks>
    private static IReadOnlyList<string> RemoteArguments(BuildLegsRequest request)
        => request.Time ? ["--time"] : [];

    private static async Task<LegEntry> BuildLegAsync(
        IBuildService builds,
        LegWork work,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var leg = work.Leg;

        var result = await builds
            .BuildAsync(work.Context.Config, work.BuildRequest(time: work.Time), cancellationToken)
            .ConfigureAwait(false);

        return result.Line(leg.Name, leg.Emulated, Stopwatch.GetElapsedTime(started)) with
        {
            Detail = Detail(result),
            CommandTime = result.Phases.Aggregate(TimeSpan.Zero, (total, phase) => total + phase.Duration),
            Phases = [.. result.Phases.Select(phase => new PhaseRecord(phase.Phase, phase.Duration, phase.ClockStepped))],
            // Read from each phase's timing record as the ledger asks for them, never gathered here.
            Timings = result.Phases.SelectMany(phase =>
                phase.Timings.Select(timing => new TimingMark(phase.Phase, timing.Text, timing.Value))),
        };
    }

    private static string Detail(BuildResult result)
        => result.Verdict.Detail.Length > 0
            ? result.Verdict.Detail
            : string.Join("; ", new[]
            {
                result.WitnessedSaid,
                result.Dependencies is { } dependencies && dependencies.Excused.Count > 0
                    ? $"{ReportText.Counted(dependencies.ObjectsRead, "object")} read, {dependencies.Excused.Count} excused"
                    : null,
            }.OfType<string>());
}
