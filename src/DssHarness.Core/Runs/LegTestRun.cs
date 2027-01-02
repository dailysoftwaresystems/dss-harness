using System.Diagnostics;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Runs;

/// <summary>
/// One leg's build and then its tests, as the <c>test</c> command runs a leg: the one owner of it beneath the application
/// layer, so the command and the proof of affected tests run a leg alike.
/// </summary>
internal static class LegTestRun
{
    /// <summary>
    /// <paramref name="request"/> - a leg's tests as its place gives them - with what <paramref name="asked"/> asks of the
    /// tests of <paramref name="leg"/>: what they leave out and their labels, their shards, the work item's ask, what the
    /// run's work items kept on that leg, that leg's red tests to run again, the tests named to run, whether it is asked for
    /// its listing, and whether its line keeps every test its reports named. The one owner of what a leg's tests take of what the test was asked, here as a host is carried it
    /// (<see cref="TestLegs.HostArgumentsFor"/>), so none of it is lost on the way.
    /// </summary>
    /// <param name="request">The leg's tests, as its place gives them.</param>
    /// <param name="asked">What the test was asked.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    internal static TestRequest Asked(TestRequest request, TestLegsRequest asked, string leg)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(asked);

        return request with
        {
            Excludes = asked.Excludes,
            Labels = asked.Labels,
            Split = asked.Split,
            Affected = asked.AskOn(leg),
            Together = asked.TogetherOn(leg),
            Again = asked.Again?.Invoke(leg),
            Tests = asked.Tests,
            ListTests = asked.ListTests,
            EachTest = asked.EachTest,
            Finds = asked.Finds,
        };
    }

    /// <summary>
    /// Builds the leg, then tests it. The order is fixed, and a build that did not pass ends the leg
    /// there: tests run against whatever the build left behind, so testing after a failed build
    /// reports on a binary nobody can name.
    /// </summary>
    /// <param name="builds">The build service.</param>
    /// <param name="tests">The test service.</param>
    /// <param name="toolchains">What a build directory was last configured with.</param>
    /// <param name="work">The leg's work in the run.</param>
    /// <param name="filters">The filter units the leg is given; none where its tests are chosen otherwise or all run.</param>
    /// <param name="asked">What the test was asked.</param>
    /// <param name="cancellationToken">Stops the leg.</param>
    internal static async Task<LegEntry> RunAsync(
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

        var request = Asked(new TestRequest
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

            // Read only once the leg is built, and only where its runner's units start programs a change may come to.
            Programs = configuration => toolchains.Programs(leg.BuildDirectory, configuration),
            Compiled = token => builds.CompiledAsync(config, work.BuildRequest(), token),
            Changed = (before, runs, token) => builds.ChangedAsync(config, work.BuildRequest(), before, runs, token),
            HostTestCores = leg.HostSettings.TestCores,
            LegEnvironment = leg.LegEnvironment,
            Filters = filters,

            // By the host the dispatching machine named, where this machine runs a leg for another: a host
            // reached through a transport runs it in a copy of its own.
            InCopy = leg.InCopy,

            // A leg tool's run reads the commit the tree's HEAD named as its call began, before its check, as its leg's context
            // holds it (HarnessContext.Committed), as a runner's leg and a build do: in the tree, from its copy in the run's own
            // place; in a copy, from the copy, which its sync gave the commit's files, and whose context holds none
            // (IHarnessContextLoader.ForCopy).
            Committed = work.Context.Committed,
            Emulated = leg.Emulated,
            Time = work.Time,
            Turns = work.Turns,
            GrantShards = work.GrantShards,
            AdmitUnit = work.AdmitUnit,
            Memory = work.Memory,
            Progress = work.Progress,
            Chose = work.Chose,
        }, asked, leg.Name);

        // The ask as this leg takes it: which legs run whole for files no project holds, its configuration says.
        if (request.Affected is { } ask)
        {
            request = request with { Affected = AffectedRunners.OnLeg(ask, config, leg.Leg) };
        }

        // Refused before the build rather than after it: everything the command is made from is known now.
        tests.Check(config, request);

        // The compilers the binaries under test were built with: this build's, or - where the leg
        // tests a build it does not make - what its directory was last configured with.
        IReadOnlyList<CompilerFact> compilers;

        // The leg's build, what it says beyond its verdict carried by the leg's line as the build's own does.
        BuildResult? built = null;

        if (!asked.SkipBuild)
        {
            var build = await builds
                .BuildAsync(config, work.BuildRequest(), cancellationToken)
                .ConfigureAwait(false);

            compilers = build.Compilers;
            built = build;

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
                    Lacks = held.Lacks,
                    Mend = held.Mend,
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
            request = request with { Unproved = request.Unproved is { } unproved ? ReportText.Clauses([unproved, notKept]) : notKept };
        }

        // Whose generator CMake or the machine chose, which config.json could not be held to: known only of the directory it configured.
        if (leg.Project is { } cmake && BuildAdapters.Find(cmake.Type) is CMakeAdapter && TestInvocationResolver.SettingsFor(config, leg.Leg, cmake) is { } settings && TestInvocationResolver.InvocationFor(settings, leg.Host.Os ?? string.Empty) is var invocation
            && Ctest.Is(invocation.Runner) && Ctest.ConfigurationIn(invocation.Args) is { } tested && toolchains.TestsOfAnother(leg.BuildDirectory, tested) is { } another)
        {
            request = request with { Unproved = request.Unproved is { } said ? ReportText.Clauses([said, another]) : another };
        }

        var result = await tests.RunAsync(config, request, cancellationToken).ConfigureAwait(false);

        // The leg's whole duration, not the runner's: the build, the fingerprints and the sampling
        // are what the ledger reports as overhead, and leaving them out would hide them.
        return (built?.SaidOn(result.Entry) ?? result.Entry) with
        {
            Duration = Stopwatch.GetElapsedTime(started),
            TimingNotes = [.. built?.Notes ?? [], .. result.Entry.TimingNotes],
            Compilers = compilers,
        };
    }
}
