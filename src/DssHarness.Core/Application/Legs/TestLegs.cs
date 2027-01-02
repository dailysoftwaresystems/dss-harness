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
    /// What a person asked by <c>--affected [ref]</c>: the tests what the checkout changed affects, asked of the checkout
    /// before any leg is placed (<see cref="AffectedByLeg"/>) and given each leg as an ask (<see cref="AffectedOf"/>). Never
    /// given to a host, which is given its leg's ask. <see langword="null"/> where nobody asked.
    /// </summary>
    public AffectedSince? Since { get; init; }

    /// <summary>
    /// Each leg's ask, by its name, where the legs may act on trees that changed apart (<see cref="AffectedByLeg"/>), or one is given another than the rest;
    /// <see langword="null"/> where every leg takes <see cref="Affected"/>, as a leg does that it gives none.
    /// </summary>
    public Func<string, AffectedAsk?>? AffectedOf { get; init; }

    /// <summary>The ask <paramref name="leg"/> chooses its tests by, whoever gave it; <see langword="null"/> where nothing changed is asked of.</summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    public AffectedAsk? AskOn(string leg) => AffectedOf?.Invoke(leg) ?? Affected;

    /// <summary>
    /// What each leg runs, by its name, where the run's work items are run together (a <c>test</c> step's
    /// <c>filterFrom: items</c>), or the names a test step's expression read (<see cref="AffectedTogether.Given"/>): the units
    /// they kept on it and the names every leg is given, which the test service finds in what its runner lists, and the
    /// filters a person wrote, which its runner lists under as written - each given it as a shard of them is given
    /// (<see cref="TestRequest.Together"/>), never as its filter; every test of it where it runs whole, which its line says with why; none for a leg the items kept nothing on,
    /// which runs no test (<see cref="AffectedTogether"/>). Given to a host for each leg it runs as the bytes it is kept as.
    /// <see cref="Filters"/> is empty then. <see langword="null"/> where every leg is given <see cref="Filters"/>.
    /// </summary>
    public Func<string, AffectedTogether>? Together { get; init; }

    /// <summary>What <paramref name="leg"/> is given by name (<see cref="Together"/>); <see langword="null"/> where nothing is, and where the leg is given an ask of its own in its place (<see cref="AffectedOf"/>).</summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <remarks>One ask given to every leg beside it is no leg's own: both are given to the test service, which refuses them together (<see cref="TestRequest.Together"/>).</remarks>
    public AffectedTogether? TogetherOn(string leg) => AffectedOf?.Invoke(leg) is null ? Together?.Invoke(leg) : null;

    /// <summary>
    /// The red tests of each leg to run again, to tell who broke them, by the leg's name (<see cref="TestRequest.Again"/>):
    /// each leg it gives an ask lists its tests on its own build and runs the units that hold them, or runs whole where it
    /// names none; a leg it gives none runs as <see cref="Filters"/> choose. Given to a host for the leg it runs as the bytes
    /// the ask is kept as. <see langword="null"/> where nothing is run again.
    /// </summary>
    public Func<string, AgainAsk?>? Again { get; init; }

    /// <summary>
    /// The tests to run on each leg it runs, each as the leg's own listing names it (<see cref="TestRequest.Tests"/>): the leg
    /// lists its tests on its own build and runs only the units that hold them, or none where its listing holds a name neither
    /// as a unit's nor as a test's. Given to a host for the leg it runs as the bytes the ask is kept as. <see cref="Filters"/>
    /// is empty then. <see langword="null"/> where no test is named.
    /// </summary>
    public NamedTestsAsk? Tests { get; init; }

    /// <summary>
    /// Whether each leg it runs is asked for its listing (<see cref="TestRequest.ListTests"/>): listed on its own build and
    /// kept on its line, none of its tests run. Given to a host for the leg it runs as the hidden option alone.
    /// </summary>
    public bool ListTests { get; init; }

    /// <summary>
    /// Whether each leg it runs keeps on its line every test its reports named, whatever chooses its tests
    /// (<see cref="TestRequest.EachTest"/>): set by a work item's own run of its test step, whatever it chose. Given to a host
    /// for the leg it runs as the hidden option alone, beside whatever else it is given.
    /// </summary>
    public bool EachTest { get; init; }

    /// <summary>
    /// Whether what it chose of each leg's tests keeps how a reported test is found in the leg's listing
    /// (<see cref="TestRequest.Finds"/>): set by the proof of the choice alone, whose legs run here.
    /// </summary>
    public bool Finds { get; init; }
}

/// <summary>
/// Builds and tests every selected leg, with a witness for each verdict: a zero exit code with no match, a tree that
/// moved, or another run in the build directory each report as themselves.
/// </summary>
public sealed class TestLegs(IBuildService builds, ITestService tests, CMakeToolchainReader toolchains, LegRunService runs, AffectedByLeg affected) : ITestLegs
{
    private readonly IBuildService _builds = builds;
    private readonly ITestService _tests = tests;
    private readonly CMakeToolchainReader _toolchains = toolchains;
    private readonly LegRunService _runs = runs;
    private readonly AffectedByLeg _affected = affected;

    /// <summary>What a leg asked by <paramref name="request"/> runs, as the history of its memory names it: which tests, and whether it builds first.</summary>
    internal static string WorkOf(TestLegsRequest request)
    {
        var tests = request.ListTests ? "listed"
            : request.Tests is not null ? "named"
            : request.AffectedOf is not null || request.Affected is not null || request.Together is not null ? "affected"
            : request.Again is not null ? "again"
            : request.Filters.Count > 0 || request.Excludes.Count > 0 || request.Labels.Count > 0 ? "filtered"
            : "whole";

        return request.SkipBuild ? $"{tests}, unbuilt" : tests;
    }

    /// <inheritdoc/>
    public async Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(run);

        // About the command line alone: said before anything is read.
        var localTrees = LegTrees.Asked(request.LocalCopy, request.InPlace);

        var forcing = await _runs.ForcingAsync(request.Directory, request.ForceLock, run, cancellationToken).ConfigureAwait(false);

        if (request.Since is { } since)
        {
            request = await _affected.AskedAsync(request, since, cancellationToken).ConfigureAwait(false);
        }

        // Read once, for the legs run here and the hosts given theirs alike: which tests run is one
        // choice, and a host told something else would report another suite under the same leg. Where the run's work items
        // run together, no leg is given a filter: each is given what they kept on it, a host carried it (HostArgumentsFor).
        IReadOnlyList<string> filters = request.Together is null ? request.Filters : [];

        return await _runs.ExecuteAsync(
            TestService.CommandName,
            run,
            new LegRunRequest(
                request.Directory,
                request.LegNames,
                forcing,
                request.Json,
                request.UseStaged,
                request.Time,
                request.Here,
                TestService.RemoteArguments(filters, request.Excludes, request.Labels, request.SkipBuild, request.Time, request.Split))
            {
                Split = request.Split,
                ShardsAtOnce = request.ShardsAtOnce,

                // A host's leg chooses its units by the same ask, after its own build, finds its red tests to run again, or
                // finds what was kept on it there - each carried as the bytes it is kept as - and keeps every test its reports
                // named where it is asked to: what it is given beside every leg's arguments is HostArgumentsFor's alone to say.
                RemoteArgumentsOf = leg => HostArgumentsFor(request, leg.Name),
                Together = request.Together is null ? null : leg => request.TogetherOn(leg.Name),

                // Built first unless told not to, and tested either way.
                Workload = new LegWorkload(Build: !request.SkipBuild, Test: true, []) { SetUp = request.SetUp },
                Committed = request.Committed,
                LocalTrees = localTrees,
                Watch = request.Watch,
                WaitsForLocks = request.WaitsForLocks,
                BringsLeftBack = request.BringsLeftBack,
                WorkOf = WorkOf(request),
                CountsMemory = !request.ListTests,
                Isolation = request.Isolation,
                TreeHold = request.TreeHold,
                Priority = request.Priority,
                KeepGoing = request.KeepGoing,
            },
            async (work, token) =>
            {
                var (nothing, builtFor) = request.AskOn(work.Leg.Name) is { } ask ? await SelectsNothingAsync(work, ask, token).ConfigureAwait(false) : (null, null);

                if (nothing is not null)
                {
                    return NothingRuns(work, nothing);
                }

                var entry = await LegTestRun.RunAsync(_builds, _tests, _toolchains, work, filters, request, token).ConfigureAwait(false);

                // Built though none of its tests ran for it: said, so that nobody wonders at the build.
                return builtFor is not null && entry.Verdict == LegVerdict.SkippedNotSelected ? entry with { Detail = $"{entry.Detail}; it was built to tell so, for {builtFor}" } : entry;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary><paramref name="ask"/> where it selects nothing on the leg, so it is not built; else why it is built all the same, where its own build may say otherwise: its last one is asked, which runs none.</summary>
    private async Task<(AffectedAsk? Nothing, string? BuiltFor)> SelectsNothingAsync(LegWork work, AffectedAsk ask, CancellationToken cancellationToken)
    {
        var (config, tree, leg) = (work.Context.Config, work.Leg.HostTreeRoot, work.Leg.Leg);

        if (ask.Builds.Contains(work.Leg.Name, StringComparer.Ordinal))
        {
            return (null, "the failure of its build this work is there to mend");
        }

        if (_affected.SelectsNothing(ask, config, tree, leg))
        {
            return (ask, null);
        }

        return _affected.AsksItsBuild(ask, config, tree, leg)
            ? await _builds.MayMakeOtherwiseAsync(config, work.BuildRequest(), ask.Before, cancellationToken).ConfigureAwait(false) is { } why ? (null, why) : (ask, null)
            : (null, null);
    }

    /// <summary>
    /// The line of a leg whose ask selects nothing, here or on a host: skipped, before it is built, for a build no test runs
    /// of proves nothing the changes reach - as a work item's test step is skipped before any of its legs starts.
    /// </summary>
    private static LegEntry NothingRuns(LegWork work, AffectedAsk ask)
    {
        var chose = AffectedTests.Nothing(work.Leg.Name, ask);
        work.Chose(chose);

        return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.SkippedNotSelected, Detail = "it was not built", Affected = chose, Emulated = work.Leg.Emulated };
    }

    /// <summary>
    /// What a host that runs <paramref name="leg"/> is given beside the arguments every leg's host is: a work item's ask; the
    /// leg's red tests to run again (<see cref="TestLegsRequest.Again"/>); the tests named to run (<see cref="TestLegsRequest.Tests"/>);
    /// that it is asked for its listing (<see cref="TestLegsRequest.ListTests"/>, the option alone);
    /// or, where the run's work items run together, what they kept on the leg (<see cref="TestLegsRequest.Together"/>) - each
    /// carried as the bytes it is kept as, which the host's leg chooses or finds its units by after its own build; none
    /// otherwise. Never a filter: a unit's name is its listing's key, which a runner reads in another language after its
    /// filter option. And beside any of them, that its line keeps every test its reports named
    /// (<see cref="TestLegsRequest.EachTest"/>, the option alone).
    /// </summary>
    /// <param name="request">The test's request.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    internal static IReadOnlyList<HostArgument> HostArgumentsFor(TestLegsRequest request, string leg)
    {
        ArgumentNullException.ThrowIfNull(request);

        List<HostArgument> given = [];

        // Each that is given, never the first of two: what cannot run beside another the host's own check refuses, as a leg's here does.
        Carry(AffectedAsk.Option, request.AskOn(leg)?.Carried());
        Carry(AgainAsk.Option, request.Again?.Invoke(leg)?.Carried());
        Carry(NamedTestsAsk.Option, request.Tests?.Carried());
        Say(LegListedUnit.Option, request.ListTests);
        Carry(AffectedTogether.Option, request.TogetherOn(leg)?.Carried());
        Say(LegReported.Option, request.EachTest);

        return given;

        void Carry(string option, byte[]? carried)
        {
            if (carried is not null)
            {
                given.AddRange([HostArgument.Of(option), HostArgument.Carrying(carried)]);
            }
        }

        void Say(string option, bool asked)
        {
            if (asked)
            {
                given.Add(HostArgument.Of(option));
            }
        }
    }
}
