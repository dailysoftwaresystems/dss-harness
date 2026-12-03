using System.Diagnostics;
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
    /// <c>filterFrom: items</c>): its own units as its filter - none where it runs whole, which its line says with why, and
    /// none for a leg the items kept nothing on, which runs no test (<see cref="AffectedTogether"/>). <see cref="Filters"/>
    /// is empty then. <see langword="null"/> where every leg is given <see cref="Filters"/>.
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
        // run together, each leg's own units are its filter, given to a host as its own arguments (FiltersOf).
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

                // A host's leg chooses its units by the same ask, after its own build, finds its red tests to run again
                // (each carried as the bytes it is kept as), or is given its own units.
                RemoteArgumentsOf = hostArguments ? leg => HostArgumentsFor(request, leg.Name) : null,
                Together = together is null ? null : leg => together(leg.Name),

                // Built first unless told not to, and tested either way.
                Workload = new LegWorkload(Build: !request.SkipBuild, Test: true, []) { SetUp = request.SetUp },
                LocalTrees = LegTrees.Asked(request.LocalCopy, request.InPlace),
                Watch = request.Watch,
                Isolation = request.Isolation,
                Priority = request.Priority,
                KeepGoing = request.KeepGoing,
            },
            (work, token) => RunLegAsync(_builds, _tests, _toolchains, work, together is null ? filters : FiltersOf(request, work.Leg.Name), request, token),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The units <paramref name="leg"/> is given as its filter: where the run's work items run together, its own
    /// (<see cref="TestLegsRequest.Together"/>) - none where it runs whole, which its line says - and otherwise the
    /// request's filters, every leg's alike.
    /// </summary>
    /// <param name="request">The test's request.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    internal static IReadOnlyList<string> FiltersOf(TestLegsRequest request, string leg)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Together is { } together ? together(leg).Units : request.Filters;
    }

    /// <summary>
    /// What a host that runs <paramref name="leg"/> is given beside the arguments every leg's host is: a work item's ask,
    /// carried as the bytes it is kept as, which the host's leg chooses its units by after its own build; or the leg's red
    /// tests to run again (<see cref="TestLegsRequest.Again"/>), carried alike; or, where the run's work items run together,
    /// the leg's own units as its filter (<see cref="FiltersOf"/>); none otherwise.
    /// </summary>
    /// <param name="request">The test's request.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    internal static IReadOnlyList<HostArgument> HostArgumentsFor(TestLegsRequest request, string leg)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Affected?.Carried() is { } carried ? [AffectedAsk.Option, HostArgument.Carrying(carried)]
            : request.Again?.Invoke(leg)?.Carried() is { } again ? [AgainAsk.Option, HostArgument.Carrying(again)]
            : request.Together is not null ? [.. TestService.RemoteArguments(FiltersOf(request, leg), [], [], skipBuild: false, time: false).Select(HostArgument.Of)]
            : [];
    }

    /// <summary>
    /// Builds the leg, then tests it. The order is fixed, and a build that did not pass ends the leg
    /// there: tests run against whatever the build left behind, so testing after a failed build
    /// reports on a binary nobody can name.
    /// </summary>
    private static async Task<LegEntry> RunLegAsync(
        IBuildService builds,
        ITestService tests,
        CMakeToolchainReader toolchains,
        LegWork work,
        IReadOnlyList<string> filters,
        TestLegsRequest asked,
        CancellationToken cancellationToken)
    {
        var leg = work.Leg;
        var config = work.Context.Config;
        var started = Stopwatch.GetTimestamp();

        // Derived once from the placed leg, the same way the runner derives it.
        var (testProduct, testProductProblem) = leg.ProductFor(leg.BuildDirectory);
        var (given, givenProblem) = leg.BuildGivenTests(config);

        var request = new TestRequest
        {
            Leg = leg.Name,
            ProgramDirectories = leg.Host.ProgramDirectories,
            TreeRoot = leg.HostTreeRoot,
            BuildDirectory = leg.BuildDirectory,
            RunDirectory = work.RunDirectory,
            LegSettings = leg.Leg,
            Project = leg.Project,
            PlatformKey = leg.Host.Os ?? string.Empty,
            Beside = leg.Beside,
            Identity = leg.IdentityFor(work.RunId.Value),
            Product = testProduct,
            ProductProblem = testProductProblem,
            Build = given,
            BuildProblem = givenProblem,

            // Read only once the leg is built, and only where the invocation names a compiler: under --no-build, from
            // the build already in its directory, which is what made the binaries it tests.
            Compilers = toolchains.NamedFor(leg.Project, leg.BuildDirectory),
            HostTestCores = leg.HostSettings.TestCores,
            HostEnvironment = leg.Environment,
            Filters = filters,
            Excludes = asked.Excludes,

            // By the host the dispatching machine named, where this machine runs a leg for another: a host
            // reached through a transport runs it in a copy of its own.
            InCopy = leg.InCopy,
            Labels = asked.Labels,
            Emulated = leg.Emulated,
            Time = work.Time,
            Split = asked.Split,
            Affected = asked.Affected,
            Again = asked.Again?.Invoke(leg.Name),
            Turns = work.Turns,
            GrantShards = work.GrantShards,
            AdmitUnit = work.AdmitUnit,
            Memory = work.Memory,
            Progress = work.Progress,
            Chose = work.Chose,
        };

        // Refused before the build rather than after it: everything the command is made from is known now.
        tests.Check(config, request);

        // The compilers the binaries under test were built with: this build's, or - where the leg
        // tests a build it does not make - what its directory was last configured with.
        IReadOnlyList<CompilerFact> compilers;

        // What the build says beyond its verdict, which the leg's line carries as the build's own does.
        IReadOnlyList<string> built = [];

        if (!asked.SkipBuild)
        {
            var build = await builds
                .BuildAsync(config, work.BuildRequest(), cancellationToken)
                .ConfigureAwait(false);

            compilers = build.Compilers;
            built = build.Notes;

            if (build.Verdict.Verdict != LegVerdict.Passed)
            {
                return build.Line(leg.Name, leg.Emulated, Stopwatch.GetElapsedTime(started));
            }
        }
        else
        {
            // Held to the toolchain as the build that made the directory is: binaries a compiler nobody
            // chose produced are no more tested than they would have been built, and a declared compiler
            // nothing established is unwitnessed here as there.
            var reading = toolchains.Configured(leg.Project, leg.BuildDirectory);
            compilers = reading?.Compilers ?? [];

            if (reading is not null && CompilerFacts.HeldTo(config, leg.Variant.Toolchain, reading) is { } held)
            {
                return new LegEntry
                {
                    Leg = leg.Name,
                    Verdict = held.Verdict,
                    Detail = held.Detail,
                    Named = held.Named,
                    Duration = Stopwatch.GetElapsedTime(started),
                    Emulated = leg.Emulated,
                    Compilers = compilers,
                };
            }

            // Run all the same, so what fails is said, and a pass of them is no proof of the tree.
            if (leg.Variant.CanBuild(leg.Name, leg.Project, leg.Os, out _))
            {
                request = request with { Unproved = await builds.UnprovedAsync(config, work.BuildRequest(), cancellationToken).ConfigureAwait(false) };
            }
        }

        // Whoever built it: what it made outside its directory, any other build can have made again since.
        if (leg.Variant.CanBuild(leg.Name, leg.Project, leg.Os, out _) && builds.NotKept(work.BuildRequest()) is { } notKept)
        {
            request = request with { Unproved = request.Unproved is { } unproved ? $"{unproved}; and {notKept}" : notKept };
        }

        var result = await tests.RunAsync(config, request, cancellationToken).ConfigureAwait(false);

        // The leg's whole duration, not the runner's: the build, the fingerprints and the sampling
        // are what the ledger reports as overhead, and leaving them out would hide them.
        return result.Entry with
        {
            Duration = Stopwatch.GetElapsedTime(started),
            TimingNotes = [.. built, .. result.Entry.TimingNotes],
            Compilers = compilers,
        };
    }
}
