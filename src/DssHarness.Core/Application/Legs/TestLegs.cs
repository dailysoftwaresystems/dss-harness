using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Application.Legs;

/// <summary>
/// Builds and tests every selected leg: the use case the <c>test</c> command runs, and a step of an orchestrator run will
/// call.
/// </summary>
public interface ITestLegs : IUseCase
{
    /// <summary>Builds and tests every selected leg and answers what the run reached.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="run">The run, begun before anything could refuse it.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>What the run reached, in the terms its caller answers in.</returns>
    Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default);
}

/// <summary>What a test run was asked: the legs, and which of their tests.</summary>
public sealed record TestLegsRequest : LegWorkWithSetUpsRequest
{
    /// <summary>
    /// The filter units of the tests to run, each as the runner's own filter takes it - the tests any of them names run;
    /// none for all of them.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>The tests to leave out, by name.</summary>
    public IReadOnlyList<string> Excludes { get; init; } = [];

    /// <summary>Only the tests these labels name.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>Test what is already built, without building first.</summary>
    public bool SkipBuild { get; init; }

    /// <summary>How each leg's tests are split into shards; <see langword="null"/> where each leg's run in one process.</summary>
    public ShardSplit? Split { get; init; }

    /// <summary>
    /// How many shards of all the legs together the run lets run at once, at least one; <see langword="null"/> where it
    /// says nothing, and as many run as each leg's machine takes.
    /// </summary>
    public int? ShardsAtOnce { get; init; }

    /// <summary>
    /// What a work item's own changes affect, where each leg runs the units they choose of its tests and those its runner
    /// lists for each unit named for the item (<see cref="TestRequest.Affected"/>); <see cref="Filters"/> is empty then.
    /// Given to a host for each leg it runs as the bytes it is kept as. <see langword="null"/> where the filters choose.
    /// </summary>
    public AffectedAsk? Affected { get; init; }

    /// <summary>
    /// What each leg runs, by its name, where the run's work items are run together (a <c>test</c> step's
    /// <c>filterFrom: items</c>): the units they kept on it and the units every leg is given, which the test service finds in
    /// what its runner lists and gives it as a shard of them is given (<see cref="TestRequest.Together"/>) - never as its
    /// filter; every test of it where it runs whole, which its line says with why; none for a leg the items kept nothing on,
    /// which runs no test (<see cref="AffectedTogether"/>). Given to a host for each leg it runs as the bytes it is kept as.
    /// <see cref="Filters"/> is empty then. <see langword="null"/> where every leg is given <see cref="Filters"/>.
    /// </summary>
    public Func<string, AffectedTogether>? Together { get; init; }

    /// <summary>
    /// The red tests of each leg to run again, to tell who broke them, by the leg's name (<see cref="TestRequest.Again"/>):
    /// each leg it gives an ask lists its tests on its own build and runs the units that hold them, or runs whole where it
    /// names none; a leg it gives none runs as <see cref="Filters"/> choose. Given to a host for the leg it runs as the bytes
    /// the ask is kept as. <see langword="null"/> where nothing is run again.
    /// </summary>
    public Func<string, AgainAsk?>? Again { get; init; }
}

/// <summary>
/// Builds and tests every selected leg, with a witness for each verdict: a zero exit code with no match, a tree that
/// moved, or another run in the build directory each report as themselves.
/// </summary>
public sealed class TestLegs(IBuildService builds, ITestService tests, CMakeToolchainReader toolchains, LegRunService runs) : ITestLegs
{
    private readonly IBuildService _builds = builds;
    private readonly ITestService _tests = tests;
    private readonly CMakeToolchainReader _toolchains = toolchains;
    private readonly LegRunService _runs = runs;

    /// <inheritdoc/>
    public async Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(run);

        // Read once, for the legs run here and the hosts given theirs alike: which tests run is one
        // choice, and a host told something else would report another suite under the same leg. Where the run's work items
        // run together, no leg is given a filter: each is given what they kept on it, a host carried it (HostArgumentsFor).
        IReadOnlyList<string> filters = request.Together is null ? request.Filters : [];
        var together = request.Together;
        var hostArguments = request.Affected is not null || request.Again is not null || together is not null;

        return await _runs.ExecuteAsync(
            TestService.CommandName,
            run,
            new LegRunRequest(
                request.Directory,
                request.LegNames,
                request.ForceLock,
                request.Json,
                request.UseStaged,
                request.Time,
                request.Here,
                TestService.RemoteArguments(filters, request.Excludes, request.Labels, request.SkipBuild, request.Time, request.Split))
            {
                Split = request.Split,
                ShardsAtOnce = request.ShardsAtOnce,

                // A host's leg chooses its units by the same ask, after its own build, finds its red tests to run again, or
                // finds what was kept on it there - each carried as the bytes it is kept as.
                RemoteArgumentsOf = hostArguments ? leg => HostArgumentsFor(request, leg.Name) : null,
                Together = together is null ? null : leg => together(leg.Name),

                // Built first unless told not to, and tested either way.
                Workload = new LegWorkload(Build: !request.SkipBuild, Test: true, []) { SetUp = request.SetUp },
                LocalTrees = LegTrees.Asked(request.LocalCopy, request.InPlace),
                Watch = request.Watch,
                Isolation = request.Isolation,
                TreeHold = request.TreeHold,
                Priority = request.Priority,
                KeepGoing = request.KeepGoing,
            },
            (work, token) => LegTestRun.RunAsync(_builds, _tests, _toolchains, work, filters, request, token),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What a host that runs <paramref name="leg"/> is given beside the arguments every leg's host is: a work item's ask; the
    /// leg's red tests to run again (<see cref="TestLegsRequest.Again"/>); or, where the run's work items run together, what
    /// they kept on the leg (<see cref="TestLegsRequest.Together"/>) - each carried as the bytes it is kept as, which the
    /// host's leg chooses or finds its units by after its own build; none otherwise. Never a filter: a unit's name is its
    /// listing's key, which a runner reads in another language after its filter option.
    /// </summary>
    /// <param name="request">The test's request.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    internal static IReadOnlyList<HostArgument> HostArgumentsFor(TestLegsRequest request, string leg)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Affected?.Carried() is { } carried ? [AffectedAsk.Option, HostArgument.Carrying(carried)]
            : request.Again?.Invoke(leg)?.Carried() is { } again ? [AgainAsk.Option, HostArgument.Carrying(again)]
            : request.Together is { } together ? [AffectedTogether.Option, HostArgument.Carrying(together(leg).Carried())]
            : [];
    }
}
