using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Text;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Testing;

/// <summary>One leg's test run, with everything the caller has already decided.</summary>
/// <remarks>
/// Everything a host decides — where the tree is, which build directory this variant uses, how many
/// cores the host offers — arrives here already resolved. A service that measured those itself
/// would measure them again per leg and the legs would stop agreeing about the machine they share.
/// </remarks>
public sealed record TestRequest
{
    /// <inheritdoc cref="Hosts.HostReport.ProgramDirectories"/>
    public ProgramDirectories ProgramDirectories { get; init; } = ProgramDirectories.None;

    /// <summary>The leg, as the configuration names it and as the ledger shows it.</summary>
    public required string Leg { get; init; }

    /// <summary>The tree whose tests run, which every input path is resolved against.</summary>
    public required string TreeRoot { get; init; }

    /// <summary>
    /// This leg's variant-keyed build directory, the one the process table is watched for. Two legs
    /// with their own variant directories legitimately test at the same time; two sharing one do not.
    /// </summary>
    public required string BuildDirectory { get; init; }

    /// <inheritdoc cref="Execution.LegPaths.Build"/>
    public Execution.LegBuild? Build { get; init; }

    /// <inheritdoc cref="Execution.LegPaths.BuildProblem"/>
    public string? BuildProblem { get; init; }

    /// <summary>
    /// Why a pass of these tests would prove nothing of the leg's tree: they run on what a build before this run left
    /// (<see cref="IBuildService.UnprovedAsync"/>), or on what a CMake build makes outside its directory
    /// (<see cref="IBuildService.NotKept"/>); <see langword="null"/> where it would.
    /// </summary>
    public string? Unproved { get; init; }

    /// <summary>Where this run's logs go, already scoped to the run id.</summary>
    public required string RunDirectory { get; init; }

    /// <summary>The leg's configuration, whose <c>test</c> section replaces the project's.</summary>
    public required LegConfig LegSettings { get; init; }

    /// <summary>The project the leg builds, whose <c>test</c> section applies when the leg declares none.</summary>
    public ProjectConfig? Project { get; init; }

    /// <summary>The operating system the tests run on, which selects the platform section.</summary>
    public required string PlatformKey { get; init; }

    /// <summary>
    /// The repository's other trees on the machine that tests, the leg's own left out, as they were listed as its work
    /// began there: whose build directory a process found beside the tests works in is told by them.
    /// </summary>
    public RepositoryTreesFound? Beside { get; init; }

    /// <summary>
    /// Who this leg is, for a test invocation that names <c>{leg}</c>, <c>{os}</c> and the rest, or
    /// <see langword="null"/> for a caller with no leg in hand.
    /// </summary>
    public Execution.LegIdentity? Identity { get; init; }

    /// <summary>The one file this leg's build is declared to produce, when there is exactly one.</summary>
    public string? Product { get; init; }

    /// <summary>Why there is no product, for a refusal that can say which case it is.</summary>
    public string? ProductProblem { get; init; }

    /// <summary>
    /// What a test invocation naming one of the leg's compilers - <c>{compiler_C}</c>, <c>{compiler_CXX}</c> - is filled
    /// in with once the leg is built: what its build identified, read where the invocation first names one - the build
    /// already in its directory, where the run tests without building. Left out, an invocation naming one is refused.
    /// </summary>
    public Execution.LegCompilers? Compilers { get; init; }

    /// <summary>
    /// The host's <c>testCores</c>, when it declares one. A remote host rarely has the same core
    /// count as the machine that wrote the configuration, so its own value outranks the default.
    /// </summary>
    public int? HostTestCores { get; init; }

    /// <summary>
    /// What the host the leg runs on gives it, beneath the test invocation's own environment: what the
    /// host declares under <c>env</c>, with the developer environment the leg's toolchain names set up
    /// over it.
    /// </summary>
    public IReadOnlyDictionary<string, string> HostEnvironment { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The filter units the caller asked for, passed through the invocation's <c>filterArg</c> - joined by its
    /// <c>filterJoin</c>, or by its runner's own where it declares none and the harness knows that runner
    /// (<see cref="FilterUnits.JoinOf"/>); none for every test.
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// Exclusions the caller asked for, passed through the invocation's <c>excludeArg</c>: beside the
    /// invocation's <c>remoteExcludes</c> on a leg in a copy - see <see cref="InCopy"/> - because
    /// a leg reached through a transport legitimately runs a narrower suite than one running here.
    /// </summary>
    public IReadOnlyList<string> Excludes { get; init; } = [];

    /// <summary>
    /// Whether the tree the leg's tests run in is a copy a sync made (<see cref="Runs.PlacedLeg.InCopy"/>) - the copy
    /// of the repository a WSL distribution or an ssh host keeps - where the invocation's <c>remoteExcludes</c> are
    /// left out too: what they leave out is what reads the copy's own git state, which is not the tree's.
    /// </summary>
    public bool InCopy { get; init; }

    /// <summary>Labels the tests to run must carry, as the caller asked for them, passed through the invocation's <c>labelArg</c>.</summary>
    public IReadOnlyList<string> Labels { get; init; } = [];

    /// <summary>
    /// The inputs to fingerprint, already resolved by the caller, or <see langword="null"/> to take
    /// the leg's <c>test.inputs</c> and, failing that, every file git tracks. Supplied by the caller
    /// because <c>test.inputs</c> may glob, and a glob expanded on the host that runs the tests is
    /// the only expansion that names the files those tests actually read.
    /// </summary>
    public IReadOnlyList<string>? Inputs { get; init; }

    /// <summary>
    /// Whether the leg runs under emulation, which decides what its timings are compared with. An
    /// emulated leg is never compared with a native one: the two have no common scale.
    /// </summary>
    public bool Emulated { get; init; }

    /// <summary>The phase's name, which also names its log file under the leg's run directory.</summary>
    public string PhaseName { get; init; } = TestService.DefaultPhaseName;

    /// <summary>How the tests are split into shards; <see langword="null"/> where every one runs in one process.</summary>
    public ShardSplit? Split { get; init; }

    /// <summary>
    /// What a work item's own changes affect, where the leg runs the units they choose of its tests
    /// (<see cref="AffectedTests.Units"/>), with those its runner lists for the units named for the item - and not what
    /// <see cref="Filters"/> name, which is empty then. <see langword="null"/> where the leg runs what its filters choose.
    /// </summary>
    public AffectedAsk? Affected { get; init; }

    /// <summary>
    /// The leg's red tests to run again, to tell who broke them (<see cref="AgainAsk"/>): the leg lists its tests on its own
    /// build and runs only the units that hold them - each red test no unit holds said absent, never given to its runner -
    /// or runs whole where the leg itself is the one red test, or nothing lists its tests; its line says how each came out
    /// (<see cref="LegEntry.Again"/>). <see cref="Filters"/> is empty then, and neither <see cref="Affected"/> nor
    /// <see cref="Together"/> is given. <see langword="null"/> where nothing is run again.
    /// </summary>
    public AgainAsk? Again { get; init; }

    /// <summary>
    /// What the run's work items kept on the leg, where a step runs them together (a <c>test</c> step's <c>filterFrom:
    /// items</c>): the units kept are found by their names in what its runner lists after its build, and run with those its
    /// runner lists for the units every leg is given, all of them given as a shard of them is (<see cref="AffectedTests.Kept"/>)
    /// - never as its filter, which <see cref="Filters"/> is, empty then. Where it runs whole, its command runs as written.
    /// <see langword="null"/> where the leg runs what its filters, or an ask, choose.
    /// </summary>
    public AffectedTogether? Together { get; init; }

    /// <summary>
    /// Keeps what <see cref="Affected"/> chose of the leg's tests, what <see cref="Together"/> found of them, or what a run
    /// again of its red tests chose (<see cref="Again"/>), as it is chosen, before any of them runs
    /// (<see cref="LegWork.Chose"/>): its line says it whatever ends the leg.
    /// </summary>
    public Action<AffectedLeg> Chose { get; init; } = _ => { };

    /// <summary>The turns the shards of every leg of the run take; <see langword="null"/> where the run lets any number run at once.</summary>
    public ShardTurns? Turns { get; init; }

    /// <summary>Asks the machine that dispatched the leg how many of its shards may run at once (<see cref="LegWork.GrantShards"/>).</summary>
    public Func<int, CancellationToken, Task<ShardGrant>>? GrantShards { get; init; }

    /// <summary>Asks the leg's machine to take each shard, and its tests whole where they are not split (<see cref="LegWork.AdmitUnit"/>).</summary>
    public Func<UnitAdmission, CancellationToken, Task<Admission?>> AdmitUnit { get; init; } = (_, _) => Task.FromResult<Admission?>(null);

    /// <summary>How its machine's memory holds back a shard beside another (<see cref="LegWork.Memory"/>).</summary>
    public UnitMemory? Memory { get; init; }

    /// <summary>Says what the leg is doing now.</summary>
    public Action<string> Progress { get; init; } = _ => { };

    /// <summary>
    /// Whether to pull <c>testTimingRegex</c> out of the phase's output, so a timing comes from what
    /// the suite itself reported rather than from the harness guessing which part of the wall clock
    /// was the testing.
    /// </summary>
    public bool Time { get; init; }
}

/// <summary>What one leg's test run established.</summary>
/// <param name="Verdict">The one verdict the leg reached, and the sentence the ledger shows for it.</param>
/// <param name="Entry">
/// The leg's ledger line, test count included, so the ledger is available as data and a leg that
/// silently skipped its emulated arm is visible beside the sibling that did not.
/// </param>
/// <param name="LogFile">
/// Where the whole of the runner's output was kept. Preserved rather than consumed: an emulator
/// witness the suite wrote itself — a line naming the processor it emulated — is evidence only
/// while a regex can still read it. Of tests in shards, the log of <paramref name="Phase"/>.
/// </param>
/// <param name="Phase">
/// What running the invocation produced: of tests in shards, the process that stands for them - the one that decided the
/// verdict where one did not pass, else the first - and <see langword="null"/> where the machine took none of them.
/// </param>
/// <param name="Inputs">
/// Whether the files the tests read held still, moved, or could not be measured, or
/// <see langword="null"/> where there were none to watch. Null rather than a clean comparison,
/// because a leg with nothing to fingerprint has not established that its tree held still.
/// </param>
/// <param name="Contention">What sampling the process table during the leg found.</param>
/// <param name="Cores">How many cores the run was given, and what decided it.</param>
/// <param name="Command">The invocation as it was started, for a reader and for a refusal that quotes it.</param>
public sealed record TestLegResult(
    ReachedVerdict Verdict,
    LegEntry Entry,
    string LogFile,
    PhaseResult? Phase,
    InputComparison? Inputs,
    ContentionReport Contention,
    CoreCount Cores,
    TestCommand Command);

/// <summary>Running one leg's tests.</summary>
public interface ITestService
{
    /// <summary>Runs one leg's tests and reports the single verdict they reached.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's test run.</param>
    /// <param name="cancellationToken">Stops the runner and the sampling with it.</param>
    Task<TestLegResult> RunAsync(
        HarnessConfig config,
        TestRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Refuses <paramref name="request"/> where its tests could not be run as asked - no settings, a
    /// runner or pattern missing, a pattern that is not a regular expression, a filter, an exclusion or
    /// a label the runner would read otherwise, a selection ctest could only find empty - before anything
    /// is built for them: whatever the run refuses before it starts, refused as the run refuses it.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's test run.</param>
    /// <exception cref="HarnessException">The tests could not be run as asked.</exception>
    /// <remarks>
    /// Everything its command is made from is known before the build: refused only after it, a leg
    /// spent its build on a run that was never going to start. A test preset is read from its files as
    /// they stand then, which the build leaves as they were: CMake reads preset files and never writes
    /// them.
    /// </remarks>
    void Check(HarnessConfig config, TestRequest request);
}

/// <inheritdoc cref="ITestService"/>
/// <remarks>
/// One leg, one verdict. The rules a green suite stops meaning anything without are all applied
/// here at once, because each of them was measured passing a suite that had not run: a zero exit
/// code with no witness, a tree edited underneath the run, and another process in the same build
/// directory. None of them is an escape hatch, and the most fundamental of them decides. Tests in shards
/// (<see cref="ShardedTests"/>) are one run like any other: one tree held still and one directory watched from before they
/// are listed until the last shard ends, and one verdict, what their shards come to together
/// (<see cref="ShardRan.Together"/>).
/// </remarks>
/// <param name="phaseRunner">Runs the tests.</param>
/// <param name="inputFingerprint">Watches the files they read.</param>
/// <param name="processSampler">Watches their build directory for other processes.</param>
/// <param name="fileSystem">Keeps their records.</param>
/// <param name="gitClient">Names the files git tracks.</param>
/// <param name="output">Says what a reader of the verdict must know beside it.</param>
/// <param name="strategies">How each runner's tests are split; every one of this build where left out.</param>
/// <param name="time">Says when each shard's processes start; the system's where left out.</param>
public sealed class TestService(
    PhaseRunner phaseRunner,
    InputFingerprint inputFingerprint,
    ProcessSampler processSampler,
    IFileSystem fileSystem,
    IGitClient gitClient,
    IHarnessOutput output,
    IReadOnlyList<ITestShardStrategy>? strategies = null,
    TimeProvider? time = null) : ITestService
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "test";

    /// <summary>
    /// The options a host running one of this run's legs is given, so it runs the command this
    /// machine was asked to run rather than a bare one.
    /// </summary>
    /// <param name="filters">The filter units asked for; none for every test.</param>
    /// <param name="excludes">The exclusions asked for.</param>
    /// <param name="labels">The labels asked for.</param>
    /// <param name="skipBuild">Whether the run tests what is already built.</param>
    /// <param name="time">Whether the run reports the profile timing.</param>
    /// <param name="split">How the tests are split into shards; <see langword="null"/> where they are not.</param>
    /// <remarks>
    /// A filter, an exclusion, a label and a shard decide which tests run, so a host that did not get them would
    /// run a different suite and report its result under the same leg's name. <c>--legs</c> and
    /// <c>--json</c> are the dispatch's own; the lock and the staging are this machine's decisions
    /// about its own state.
    /// </remarks>
    public static IReadOnlyList<string> RemoteArguments(
        IReadOnlyList<string> filters,
        IReadOnlyList<string> excludes,
        IReadOnlyList<string> labels,
        bool skipBuild,
        bool time,
        ShardSplit? split = null)
    {
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(excludes);
        ArgumentNullException.ThrowIfNull(labels);

        var remote = new List<string>();

        // Each unit given, an empty one among them: the host refuses it as this machine does, where left out the host
        // would run tests nobody asked for under the leg's name. The host joins them as this machine would.
        foreach (var filter in filters)
        {
            remote.Add("--filter");
            remote.Add(filter);
        }

        foreach (var exclude in excludes)
        {
            remote.Add("--exclude");
            remote.Add(exclude);
        }

        foreach (var label in labels)
        {
            remote.Add("--label");
            remote.Add(label);
        }

        if (skipBuild)
        {
            remote.Add("--no-build");
        }

        if (time)
        {
            remote.Add("--time");
        }

        if (split is not null)
        {
            remote.AddRange([ShardSplit.ShardsOption, split.Shards.ToString(CultureInfo.InvariantCulture)]);

            if (split.Shard is { } shard)
            {
                remote.AddRange([ShardSplit.ShardOption, shard.ToString(CultureInfo.InvariantCulture)]);
            }

            if (split.Proves)
            {
                remote.Add(ShardSplit.ProveOption);
            }
        }

        return remote;
    }

    /// <summary>The phase's name when the caller names none, which also names its log file.</summary>
    public const string DefaultPhaseName = "test";

    private readonly PhaseRunner _phaseRunner = phaseRunner;
    private readonly InputFingerprint _inputFingerprint = inputFingerprint;
    private readonly ProcessSampler _processSampler = processSampler;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IHarnessOutput _output = output;
    private readonly IReadOnlyList<ITestShardStrategy> _strategies = strategies ?? TestShardStrategies.All;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <inheritdoc/>
    public async Task<TestLegResult> RunAsync(
        HarnessConfig config,
        TestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        var (settings, invocation, cores, command, counter, paths, resultsIn, sharded, named, listed) = Command(config, request, built: true);

        if (request.Build is not null && DotnetTest.IsNotHeld(invocation))
        {
            _output.Warn(CommandName, $"{request.Leg}: {DotnetTest.NotHeld}");
        }

        var records = new LegRecords(request.RunDirectory, request.Leg);
        var logFile = records.PhaseLog(request.PhaseName);
        var (inputs, unmeasurable) = await ResolveInputsAsync(settings, request, cancellationToken).ConfigureAwait(false);

        var elapsed = Stopwatch.StartNew();

        await using var guards = await LegGuards
            .OpenAsync(
                _inputFingerprint,
                _processSampler,
                new LegGuardRequest
                {
                    TreeRoot = request.TreeRoot,
                    Inputs = unmeasurable is null ? LegInputs.Watch(inputs) : LegInputs.Unmeasured(unmeasurable),
                    // As a build's is: the tests of a sibling leg, or of another tree's leg, are theirs, never a stranger's.
                    Contention = ContentionRequests.For(
                        config,
                        request.Leg,
                        request.BuildDirectory,
                        request.TreeRoot,
                        request.PlatformKey,
                        request.Beside),
                },
                cancellationToken)
            .ConfigureAwait(false);

        // Where the invocation said, and the tree root when it said nothing — which is what every
        // test phase written before this ran in. A project that builds out of source has its tests
        // in the build directory, which is derived per leg and so cannot be written down: started at
        // the tree root, ctest reports that it found no tests, in a tree holding thousands. Made
        // whole by the rule a test preset beside it was read by, so both are the same directory.
        var working = TestInvocationResolver.StartDirectory(command.WorkingDirectory, request.TreeRoot);

        // Where its args name the leg's build, what MSBuild says dotnet test runs is held to what it said the build made: of
        // every process of the leg's - its whole command, or each that a shard, a listing or the whole command it is held to
        // starts.
        var witness = WitnessOf(request, invocation);

        // The leg's environment, whole: what the witness judges of, never a shard's, which sets the codes the tests pass over.
        IReadOnlyDictionary<string, string?> environment = TestInvocationResolver.EnvironmentFor(request.HostEnvironment, command.Environment);

        // The test applications the leg's build made, as MSBuild said them, where the witness hears it: what each reads beside
        // it is read too as its tests are started - whole, as here, or in shards (DotnetTest.Started).
        var applications = witness?.TestApplications() ?? [];

        // Where dotnet test starts them, which what they are handed is read from.
        var applicationsStart = ApplicationsStart(witness, working);

        // What each shard's strategy reads of the reports in its own results directory, below the leg's: none in a run whole.
        string? shardReports = null;

        // How names compare in the leg's results directory, asked once of the file system it is, or will be, made on: before
        // a run whole it is not made yet.
        var resultsNames = PathCase.Nearest(_fileSystem, paths.ResultsDirectory!);

        // Whether the leg's results are read from a file, whole: what its results name, and in shards each report a shard's
        // strategy reads below the leg's results directory.
        bool Reads(string file)
            => DeclaredFiles.Names(resultsNames, invocation.Results ?? [], paths, paths.ResultsDirectory!, file, "test.results")
                || (shardReports is { } reports
                    && PathContainment.IsInsideOrSame(paths.ResultsDirectory!, file, PathCase.ComparisonOf(resultsNames))
                    && FileSystemName.MatchesSimpleExpression(reports, Path.GetFileName(file)));

        // Each report file a note before the run named, which is not said again after it.
        IReadOnlyList<string> noted = [];

        // What a work item's changes choose of the leg's tests, where it was given their ask (AffectedTests.Units): listed on the
        // leg's own build by the strategy that serves its runner, before any of them runs - and kept as it is chosen, in the
        // leg's records and for its line, so a leg stopped or ended by an exception while its tests run still shows it.
        var sharding = new ShardedTests(_phaseRunner, _fileSystem, _time);
        var inShards = sharded is not null;
        AffectedLeg? affected = null;
        ShardedLeg? chosen = null;
        string? unchosen = null;
        LegShards? unrun = null;

        if ((request.Affected is not null || ByName(request) is { Whole: false }) && sharded is { } choosing)
        {
            (affected, chosen, unchosen, unrun) = await ChooseAsync(sharding, request, choosing, named, Sharded, cancellationToken).ConfigureAwait(false);
        }
        else if (request.Again is { } rerun && sharded is { } listingAgain)
        {
            // Its red tests run again: listed on its own build by the strategy that serves its runner, each found in the
            // listing by the rule a test a report named is, and only the units that hold them run.
            (affected, chosen, unchosen, unrun) = await AgainAsync(sharding, request, rerun, listingAgain, Sharded, cancellationToken).ConfigureAwait(false);
        }

        if (affected is not null)
        {
            _fileSystem.CreateDirectory(records.Directory);
            JsonStateFile.Write(_fileSystem, records.Affected, affected);
            request.Chose(affected);
        }

        // The leg's tests whole, as written, in one process: where nothing chooses among them, and where a choice left them
        // whole and no shards were asked, or nothing serves their runner to deal them.
        var plain = sharded is null || (affected is { Whole: true } && (request.Split is null || chosen is null));

        inShards = !plain;

        if (plain)
        {
            command = DotnetTest.Started(command, invocation, _fileSystem, working, applicationsStart, request.TreeRoot, applications, Variables(request.HostEnvironment), HarnessExit.CommandFailed);

            // A report each application would write over the one before it: refused where the results are read from it, said
            // on the leg's line where nothing of the harness reads it.
            (var writtenOver, noted) = DotnetTest.OneReportFile(
                command,
                invocation,
                _fileSystem,
                working,
                applicationsStart,
                request.TreeRoot,
                applications,
                Variables(request.HostEnvironment),
                Reads,
                HarnessExit.CommandFailed);

            if (writtenOver is not null)
            {
                _output.Warn(CommandName, $"{request.Leg}: {writtenOver}");
            }
        }

        // One phase of the tests, started as every other is, with what has MSBuild say what dotnet test runs - into a record of
        // this process's own, readied here before anything is started into it, so nothing an earlier run said is read - and
        // with the response files MSBuild will read for it read before it starts.
        PhaseRequest Starts(string named, TestCommand starting)
        {
            // How it meets a project that asks for xUnit v3's own report where nothing reads it before it starts: refused by
            // the targets file, told so here, where the leg's results are read; said after it ran where they are not.
            var atOnce = witness is null
                ? null
                : DotnetTest.ReportsAtOnceOf(starting, invocation, _fileSystem, working, applications.Count, read: inShards || invocation.Results is { Count: > 0 });

            // Where it has its applications write their reports, as its own arguments say it before it starts: what a report
            // their projects name one file for is placed by after it ran.
            witness?.BeginTests(starting.Arguments, atOnce, DotnetTest.ReportsOf(starting, _fileSystem, working, applicationsStart));

            var startedWith = TestInvocationResolver.EnvironmentFor(request.HostEnvironment, starting.Environment);

            // Per process, before it starts: what the response files MSBuild will read hold now is what the witness judges after.
            witness?.Reading(starting.Arguments, working, startedWith);

            return new PhaseRequest
            {
                Leg = request.Leg,
                Phase = named,

                // A runner named by a relative path is read from the directory it starts in, as
                // its arguments are: './unit_tests' with a workingDirectory of '{buildDir}' is
                // the build's own. Left to the start, it would be read against wherever this
                // process began, which for a leg on a worktree is the main checkout.
                FileName = ProcessRunner.Anchored(starting.Program, working),
                Arguments = starting.Arguments,
                LogFile = records.PhaseLog(named),
                ProgramDirectories = request.ProgramDirectories,
                // Where it is told to start, whole from the tree: a test application a listing starts by itself, where dotnet
                // test would start it; every command of the leg's own, where its tests start.
                WorkingDirectory = TestInvocationResolver.StartDirectory(starting.WorkingDirectory, request.TreeRoot),
                Environment = witness?.Saying(startedWith, [], atOnce) ?? startedWith,

                // What its tests write to stderr kept apart, for the strategy that reads how a run of them ended there.
                ErrorsApart = true,
                SuccessPattern = invocation.SuccessPattern,
                StallSeconds = config.Defaults.StallSeconds,
                TimingPatterns = TimingPatterns(config, request),
                ClockStepToleranceMilliseconds = config.Defaults.ClockStepToleranceMilliseconds,
            };
        }

        // The leg's tests as the strategy that serves them runs them, split as asked.
        ShardedLeg Sharded(SplitTests tests, ITestShardStrategy strategy, ShardSplit asked) => new()
        {
            Leg = request.Leg,
            Phase = request.PhaseName,
            Split = asked,
            Strategy = strategy,
            Tests = tests,
            Applications = applications,
            Variables = Variables(request.HostEnvironment),
            Started = witness is null ? _ => null : witness.Applications,
            Results = paths.ResultsDirectory!,
            Command = resultsIn,
            Cores = cores.Value,
            Asked = request.Again?.Names,
            Starts = Starts,

            // Why the leg's tests prove nothing of its tree is said of all of them together, once.
            Verdict = (phase, starting) => Explained(phase, starting, []),
            Turns = request.Turns,
            Grant = request.GrantShards,
            Admit = request.AdmitUnit,
            Memory = request.Memory,
            Progress = request.Progress,
            Costs = new TestCosts(_fileSystem, _output, TestCosts.PathFor(request.RunDirectory)),
        };

        LegShards? split = null;
        IReadOnlyList<ShardRan> shards = [];
        WholeRan? whole = null;
        IReadOnlyList<TestsRan> parts = [];
        IReadOnlyList<TestProcess> processes;
        IReadOnlyList<TestProcess> counted;
        TimeSpan took;

        // Why the tests were not let start, where their machine gave them no process slot in the time its rule allows.
        string? notAdmitted = null;

        if (unchosen is not null)
        {
            // None of the leg's tests runs: its work item's changes chose none that would - or none its one shard asked for
            // alone holds, whose line says the split as any shard's does, to be held to the other jobs' listing.
            processes = [];
            counted = [];
            took = TimeSpan.Zero;
            split = unrun;
        }
        else if (!plain)
        {
            var running = chosen ?? Sharded(sharded!, ShardedTests.StrategyFor(_strategies, request.Leg, sharded!, request.Split!), request.Split!);

            shardReports = running.Strategy.Reports;
            (split, shards, whole, took) = await sharding
                .RunAsync(running, cancellationToken)
                .ConfigureAwait(false);
            parts = [.. shards, .. whole is null ? Array.Empty<TestsRan>() : [whole]];
            processes = [.. parts.SelectMany(part => part.Processes)];

            // What the whole command ran, where the shards were held to it, they ran already.
            counted = [.. shards.SelectMany(shard => shard.Processes)];
        }
        else
        {
            // The run's own results directory, empty before the runner starts: whatever an earlier run of this phase left
            // there is gone, so a results file read after it is this run's.
            TestResults.MakeEmpty(_fileSystem, paths.ResultsDirectory!);

            // The tests whole hold one of their machine's process slots while their runner runs, as each shard holds its own.
            try
            {
                processes =
                [
                    new TestProcess(
                        await _phaseRunner
                            .RunAsync(
                                Starts(request.PhaseName, command) with { ProcessSlot = token => request.AdmitUnit(UnitAdmission.HeavyProgram(request.PhaseName), token) },
                                cancellationToken)
                            .ConfigureAwait(false),
                        paths.ResultsDirectory!),
                ];
                took = processes[0].Phase.Duration;
            }
            catch (ProcessSlotRefusedException refused)
            {
                processes = [];
                took = TimeSpan.Zero;
                notAdmitted = refused.Message;
            }

            counted = processes;
        }

        var seen = await guards.CloseAsync(cancellationToken).ConfigureAwait(false);
        var contention = seen.Contention!;
        var comparison = seen.Inputs;

        ContentionWarnings.Write(_output, CommandName, request.Leg, contention, config.Contention);

        // What asked side-by-side test applications for xUnit v3's own report where nothing read it before they started: where
        // the leg's results are read, why its tests failed - what the targets file read, MSBuild refused before any test ran -
        // or prove nothing; said on its line where nothing reads them.
        var atOnce = witness?.AskedAtOnce() ?? [];

        IReadOnlyList<IReadOnlyList<(string, bool)>> Met(ReportsAtOnce meets) => [.. atOnce.Where(one => one.Meets == meets).Select(one => one.Asked)];

        if (DotnetTest.Lost(Met(ReportsAtOnce.Said), ReportsAtOnce.Said) is { } lost)
        {
            _output.Warn(CommandName, $"{request.Leg}: {lost}");
        }

        // A report the projects of the leg's tests had several applications write to one file, as MSBuild said it as they
        // started, held to the rule a file the leg's args name is: where the leg's results are read from that file, why its
        // tests prove nothing, naming each project, the property and the file; said on its line where they are not. What the
        // leg's own args give a run whole was held to it before the run started.
        var (overwritten, leftThere) = witness is null
            ? default((string?, string?))
            : DotnetTest.OneReportFileHanded(witness.ReportsHanded(), Reads, ResultsRead(), noted, PathCase.In(_fileSystem, request.BuildDirectory));

        // Each file the leg's results read after the run, whole: what its results name, and in shards each report a shard's
        // strategy reads below the leg's results directory - each asked whether a digest the witness holds was made of it.
        IReadOnlyList<string> ResultsRead()
        {
            IReadOnlyList<string> declared = [.. invocation.Results ?? [], .. shardReports is { } reports ? [$"**/{reports}"] : Array.Empty<string>()];

            return [.. DeclaredFiles.Find(_fileSystem, declared, paths, paths.ResultsDirectory!, paths.ResultsDirectory!, "test.results").Files
                .Select(file => Path.GetFullPath(file, paths.ResultsDirectory!))];
        }

        if (leftThere is not null)
        {
            _output.Warn(CommandName, $"{request.Leg}: {leftThere}");
        }

        // Why a pass would prove nothing of the leg's tree - of a split leg as of any other: what MSBuild said of every
        // process of it, held to the leg's own args - of a split leg, as its records are held together: the listing and the
        // whole command each alone, and the shards together where every shard ran here.
        IReadOnlyList<string?> unproved =
        [
            request.Unproved,
            witness is null || notAdmitted is not null || unchosen is not null ? null
                : split is null
                    ? witness.Unproved(request.PhaseName, command.Arguments, environment)
                    : witness.Unproved(
                        request.PhaseName,
                        command.Arguments,
                        environment,
                        shards: [.. shards.SelectMany(shard => shard.Processes).Select(process => ShardedTests.PhaseOf(request.PhaseName, process.Results)).Distinct(StringComparer.Ordinal)],
                        everyShardRan: split.Shard is null),
            DotnetTest.Lost(Met(ReportsAtOnce.Refused), ReportsAtOnce.Refused),
            overwritten,
            // Where they were judged to start before the run, held to where the run's own records say they started.
            witness is null ? null : DotnetTest.Unplaced(command.Arguments, invocation, _fileSystem, working, applicationsStart, witness.StartedElsewhere(working)),
        ];

        // A shard a bound stopped names the leg's verdict ahead of one that merely failed beside it.
        var stoppedFirst = parts.OrderBy(part => !part.Stopped).ToList();
        var tested = notAdmitted is { } unadmitted
            ? ReachedVerdict.Of(LegVerdict.NotAdmitted, unadmitted)
            : unchosen is { } none
            ? ReachedVerdict.Of(LegVerdict.SkippedNotSelected, none)
            : split is null
            ? Explained(processes[0].Phase, command, unproved)
            : Unwitnessed(ShardRan.Together([.. stoppedFirst.Select(part => part.Reached)]), stoppedFirst.Any(part => part.Stopped), unproved);
        var reached = seen.Decide(request.Leg, [tested]);
        var decided = reached.Verdict == tested.Verdict && reached.Detail == tested.Detail && reached.Verdict != LegVerdict.Passed;

        // The process that stands for the tests: of the shard that decided the verdict, its own, and else the last that did
        // not pass, as a run of one process is its own where it did not.
        var failing = (decided ? stoppedFirst.FirstOrDefault(part => part.Reached.Verdict == tested.Verdict)?.Standing : null)
            ?? PhaseResult.LastFailing(processes.Select(process => process.Phase));

        // Evidence beside the verdict, never part of it: what the invocation named is copied out of the build
        // directory, which the next run overwrites, into the run's own directory - whatever the leg came to,
        // short of a pass. A keep that could not happen is said on the line, never raised: the verdict is reached.
        var kept = reached.Verdict == LegVerdict.Passed || notAdmitted is not null || unchosen is not null
            ? null
            : await KeptOnFailure
                .KeepAsync(
                    _fileSystem,
                    invocation.KeepOnFailure,
                    invocation.KeepOnFailureCapBytes ?? KeptOnFailure.DefaultCapBytes,
                    paths,
                    request.BuildDirectory,
                    records.Under(KeptOnFailure.DirectoryName),
                    cancellationToken)
                .ConfigureAwait(false);

        // The digest only where the tests' failure is the verdict, as a build's is: one a moving tree or a shared
        // directory outranked was a run of a tree that never existed. What the invocation named as its structured
        // results is read first, where the runner wrote it - nothing copied, its text masked as the phase's log is - for
        // what a file holds is typed already; the phase's own log is read by the runner's parsers all the same, for a red
        // run's console says what its files never got to - a crash, a host that died - and what it adds is said beside
        // them, each finding once.
        ResultDigest? digest = null;

        if (reached.Verdict == LegVerdict.Failed)
        {
            var parsers = PhaseParsers.ForTests(config, command.Program, invocation.Matchers);

            // Of tests in shards, each that did not pass - every process of it, whichever of them failed - and the ranges
            // of the one log that stands for the leg; and the whole command so, where they were held to it.
            var red = parts.Where(part => part.Reached.Verdict != LegVerdict.Passed).SelectMany(part => part.Processes);

            digest = PhaseDigest.OfAll(
                (split is null ? processes : red).Select(process => new DigestedProcess(
                    process.Phase.Output,
                    process.Phase.ProgramExit,
                    into => TestResults.Read(
                        _fileSystem,
                        invocation.Results,
                        paths with { ResultsDirectory = process.Results },
                        process.Results,
                        parsers,
                        into,
                        mask: null,
                        own: process.Report is { } report ? [report] : null,
                        cancellationToken: cancellationToken),
                    process.Shard,
                    process.Phase == failing)),
                parsers,
                new DigestTree(request.TreeRoot, working, _fileSystem, config.Worktrees.Root));
        }

        // Every test the run reported red, by its name, however many, where its tests failed and that is its verdict - each
        // part's own reports in shards, read as each shard's were; in one process, the reports of each test its results name.
        // And of a run again, whatever it came to, how each red test it asked of came out, read from the same reports.
        var read = split is null && processes.Count > 0 && (reached.Verdict == LegVerdict.Failed || request.Again is not null)
            ? await ReadReportsAsync(
                ResultsRead(),
                paths.ResultsDirectory!,
                working,
                request.Again?.Names,
                TestShardStrategies.Serving(_strategies, listed()) is [var serving] ? serving : null,
                reached.Verdict == LegVerdict.Failed,
                () => new RedRunEnded(processes[0].Phase.ProgramExit, processes[0].Phase.Output, command, listed())
                {
                    Variables = Variables(request.HostEnvironment)(command),
                    Started = witness?.Applications(request.PhaseName),
                },
                cancellationToken).ConfigureAwait(false)
            : ((LegRed Red, IReadOnlyDictionary<string, string> Came)?)null;
        var redTests = reached.Verdict != LegVerdict.Failed ? null
            : split is null ? read?.Red ?? new LegRed([], LegRed.NoReport)
            : LegRed.Of(parts.Select(part => (part.Red, part.RedUnread, part.RedBeyond)));
        var againTests = request.Again is { } askedAgain
            ? LegAgainTest.Of(askedAgain, affected, split is null ? read?.Came ?? new Dictionary<string, string>() : AgainOutcomes.Together(parts.Select(part => part.Came)))
            : null;

        var entry = new LegEntry
        {
            Leg = request.Leg,
            Verdict = reached.Verdict,
            Detail = reached.Detail,
            Named = reached.Named,
            Duration = elapsed.Elapsed,
            CommandTime = took,
            Emulated = request.Emulated,
            TestCount = CountOf(counter, counted),
            Shards = split,
            Affected = affected,
            KeptOnFailure = kept,
            Digest = digest,
            Red = redTests,
            Again = againTests,

            // What the count belongs to, decided here with the invocation that made it: the report
            // compares it only with the other legs of the same project and test set.
            Project = request.Project?.Name,
            TestSet = invocation.TestSet,
            Phases = processes.Count == 0 ? [] : [new PhaseRecord(request.PhaseName, took, processes.Any(process => process.Phase.ClockStepped))],
            TimingNotes = [.. processes.SelectMany(process => TimingNotes(process.Phase))],
            // Read from each phase's timing record each time they are asked for, never gathered here.
            Timings = processes.SelectMany(process => process.Phase.Timings.Select(timing => new TimingMark(process.Phase.Phase, timing.Text, timing.Value))),
            LogTail = failing?.LastLines ?? [],
            TailPhase = failing?.Phase,
        };

        var standing = failing ?? processes.FirstOrDefault()?.Phase;

        return new TestLegResult(reached, entry, standing?.LogFile ?? logFile, standing, comparison, contention, cores, command);
    }

    /// <summary>
    /// What the reports of a leg whose tests ran in one process say, from <paramref name="reports"/> - the files its results
    /// name, whole - each read for every test it names (<see cref="ResultFiles.ReadTests"/>), never through a link: every
    /// test one says red, by its name, its source named as its runner names it from where its tests start; and what each
    /// says of each test a run again asks of (<see cref="AgainOutcomes.Tell"/>). A file that names no test - a compiler's
    /// log beside the tests' report - is none of them; one that names tests and could not be read whole says which tests are
    /// red is not known whole, as one that names a failure by no test its runner can be given does; where none names a
    /// test, the leg's tests write no report the harness reads, and which are red is not known (<see cref="LegRed.NoReport"/>);
    /// and where the run failed though those read whole name no red test, its failure is none of theirs, and what failed is
    /// not known (<see cref="LegRed.Unexplained"/>); where it failed and they name red tests, whether its runner says its failure
    /// is theirs alone, by how it ended (<see cref="LegRed.BeyondOfAsync"/>).
    /// </summary>
    /// <param name="reports">The files its results name, whole.</param>
    /// <param name="results">The leg's results directory, which none is read through a link below.</param>
    /// <param name="start">Where the leg's tests start, which a source file a report names is named from.</param>
    /// <param name="asked">The names of the red tests a run again asks of; <see langword="null"/> where none.</param>
    /// <param name="strategy">
    /// The one strategy that serves the leg's runner, which says of a report's red words which are failures named by no test
    /// it can be given (<see cref="LegRed.Unnamed"/>): those are no red test, and leave which are red not known whole.
    /// <see langword="null"/> where none does.
    /// </param>
    /// <param name="failed">Whether the run failed.</param>
    /// <param name="ended">
    /// How its one process ended, and what it was started as, which tests it was dealt not listed: whether its reports hold an
    /// outcome of each test it was to run is told by how many tests they name, each once by its name, beside as many as the
    /// strategy reads that its runner said it collected (<see cref="RedRunEnded.Reported"/>).
    /// </param>
    /// <param name="cancellationToken">Cancels what the strategy reads of the run.</param>
    private async Task<(LegRed Red, IReadOnlyDictionary<string, string> Came)> ReadReportsAsync(
        IReadOnlyList<string> reports,
        string results,
        string start,
        IReadOnlySet<string>? asked,
        ITestShardStrategy? strategy,
        bool failed,
        Func<RedRunEnded> ended,
        CancellationToken cancellationToken)
    {
        var red = new List<LegRedTest>();
        var came = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new SourceFiles(_fileSystem, start);
        var named = false;
        var reported = new HashSet<string>(StringComparer.Ordinal);
        string? unknown = null;
        string? unnamedFirst = null;

        foreach (var report in reports)
        {
            var names = false;
            string? problem;

            try
            {
                problem = ResultFiles.ReadTests(
                    () => UnfollowedFiles.OpenRead(_fileSystem, results, report),
                    test =>
                    {
                        names = true;

                        // Each test once, by its name, however many cases its report holds of it: one failed and torn down
                        // red is two.
                        if (!test.Loaded)
                        {
                            reported.Add(test.Full);
                        }

                        AgainOutcomes.Tell(came, asked, test);

                        if (!test.Red)
                        {
                            return;
                        }

                        var told = test.Source is { } source ? test with { Source = sources.Name(source) } : test;

                        if (LegRed.Unnamed(told, strategy) is { } unnamed)
                        {
                            unnamedFirst ??= unnamed;
                        }
                        else
                        {
                            red.Add(LegRedTest.Of(told));
                        }
                    });
            }
            catch (Exception ex) when (ex is LinkOnTheWayException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                problem = ex.Message.TrimEnd('.');
                names = true;
            }

            named |= names;

            if (names && problem is not null)
            {
                unknown ??= $"its report '{Path.GetRelativePath(results, report).Replace('\\', '/')}' could not be read whole: {problem}";
            }
        }

        return (
            new LegRed(red, named ? unknown ?? unnamedFirst ?? LegRed.Unexplained(null, failed, red.Count > 0) : LegRed.NoReport)
            {
                Beyond = await LegRed.BeyondOfAsync(null, failed, red.Count > 0, strategy, Ended, cancellationToken).ConfigureAwait(false),
            },
            came);

        // How it ended, its reports holding an outcome of each test it was to run where they name as many as its runner said
        // it collected.
        RedRunEnded Ended()
        {
            var run = ended();

            return run with { Reported = strategy?.Collected(run.Output) is { } collected ? collected == reported.Count : null };
        }
    }

    /// <summary>
    /// How many tests <paramref name="processes"/> report together; <see langword="null"/> where one whose tests ran did
    /// not say, or none did. A runner that says nothing where none of its tests ran counts such tests for nothing, and so
    /// they add nothing.
    /// </summary>
    private static int? CountOf(Regex? counter, IEnumerable<TestProcess> processes)
    {
        int? sum = null;

        foreach (var process in processes)
        {
            if (CountFrom(counter, process.Phase.Output) is { } count)
            {
                sum = (sum ?? 0) + count;
            }
            else if (!process.NoneRan)
            {
                return null;
            }
        }

        return sum;
    }

    /// <inheritdoc/>
    public void Check(HarnessConfig config, TestRequest request)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        if (request.Again is { } again)
        {
            Refuse(request, again);
        }

        if (request.Affected is { } ask)
        {
            Refuse(request, ask);
        }

        if (request.Together is { } kept)
        {
            Refuse(request, kept);
        }

        // A leg given a work item's ask, what the run's work items kept on it, or red tests to run again, is refused nothing
        // where no one strategy serves it: it runs whole, saying so.
        if (Command(config, request, built: false).Sharded is { } tests && request.Affected is null && request.Again is null && request.Together is not { Whole: false })
        {
            _ = ShardedTests.StrategyFor(_strategies, request.Leg, tests, request.Split!);
        }
    }

    /// <summary>
    /// Refuses, before the build, what cannot run beside what the run's work items kept on a leg: a filter, for what the leg
    /// runs is what they kept and the units every leg is given; a work item's ask, which chooses for one item; a proof of
    /// shards, which holds them to the whole command where the leg runs what was kept; and what this build cannot read.
    /// </summary>
    private static void Refuse(TestRequest request, AffectedTogether kept)
    {
        if (request.Filters.Count > 0 || request.Affected is not null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given what the run's work items kept on it ({AffectedTogether.Option}) and "
                + $"{(request.Affected is not null ? AffectedAsk.Option : "--filter")} beside it, so nothing was run: the leg runs what they kept, and the "
                + "units every leg is given are in it. Give one or the other.");
        }

        if (request.Split is { Proves: true } && !kept.Whole)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given what the run's work items kept on it and {ShardSplit.ProveOption}, so nothing was run: "
                + $"{ShardSplit.ProveOption} holds a leg's shards to what its whole command runs, and the leg runs what they kept. Give one or the other.");
        }

        if (kept.Problem() is { } wrong)
        {
            throw new HarnessException(HarnessExit.UsageError, $"Leg '{request.Leg}' is given what the run's work items kept on it in a form this build cannot read, so nothing was run: {wrong}.");
        }
    }

    /// <summary>
    /// Refuses, before the build, what cannot run beside a work item's ask: a filter, for the units named for the item are
    /// the ask's; a proof of shards, which holds them to the whole command where the ask runs what its changes choose; and
    /// an ask this build cannot read.
    /// </summary>
    private static void Refuse(TestRequest request, AffectedAsk ask)
    {
        if (request.Filters.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given a work item's ask and --filter beside it, so nothing was run: the units named for the "
                + $"item are in the ask ({AffectedAsk.Option}), and its changes choose the rest. Give no --filter beside it.");
        }

        if (request.Split is { Proves: true })
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given a work item's ask and {ShardSplit.ProveOption}, so nothing was run: {ShardSplit.ProveOption} holds "
                + "a leg's shards to what its whole command runs, and a leg given an ask runs what its changes choose. Give one or the other.");
        }

        if (ask.Problem() is { } wrong)
        {
            throw new HarnessException(HarnessExit.UsageError, $"Leg '{request.Leg}' is given a work item's ask this build cannot read, so nothing was run: {wrong}.");
        }
    }

    /// <summary>
    /// Refuses, before the build, what cannot run beside red tests run again: a filter, for the units that hold them are the
    /// run's to find; a work item's ask, which chooses by its changes instead, and what the run's work items kept, which runs
    /// what they kept; a proof of shards, which holds them to the whole command; and an ask this build cannot read.
    /// </summary>
    private static void Refuse(TestRequest request, AgainAsk again)
    {
        if (request.Filters.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given red tests to run again and --filter beside them, so nothing was run: the units that hold "
                + $"them are found in its listing ({AgainAsk.Option}). Give no --filter beside it.");
        }

        if (request.Affected is not null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given red tests to run again and a work item's ask beside them, so nothing was run: "
                + $"{AgainAsk.Option} runs the units that hold its red tests, and {AffectedAsk.Option} those its changes choose. Give one or the other.");
        }

        if (request.Together is not null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given red tests to run again and what the run's work items kept on it beside them, so nothing "
                + $"was run: {AgainAsk.Option} runs the units that hold its red tests, and {AffectedTogether.Option} what they kept. Give one or the other.");
        }

        if (request.Split is { Proves: true })
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given red tests to run again and {ShardSplit.ProveOption}, so nothing was run: {ShardSplit.ProveOption} "
                + "holds a leg's shards to what its whole command runs, and a run again runs the units that hold its red tests. Give one or the other.");
        }

        if (again.Problem() is { } wrong)
        {
            throw new HarnessException(HarnessExit.UsageError, $"Leg '{request.Leg}' is given red tests to run again this build cannot read, so nothing was run: {wrong}.");
        }
    }

    /// <summary>
    /// What a run again of <paramref name="again"/>'s red tests runs of the leg (<see cref="AffectedTests.Again"/>), by the one
    /// strategy that serves its runner, on the leg's own build: listed once, as its command runs its tests, each red test found
    /// in the listing by the rule a test a report named is, and only the units that hold them given to the runner, each red
    /// test no unit holds said absent. Where the leg itself is the one red test (<see cref="AgainAsk.Whole"/>), no one
    /// strategy serves its runner, the runner cannot be given a choice, or it could not list its tests, it runs whole, saying
    /// why, and its reports say how each red test came out. Answers as <see cref="ChooseAsync"/> does: the choice; the leg's
    /// tests as they run it, or <see langword="null"/> where they run whole; why none of them runs, where no unit holds a red
    /// test or none of those would run, or the one shard asked for alone holds none; and then the split as that shard's line
    /// says it, none run.
    /// </summary>
    private async Task<(AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun)> AgainAsync(
        ShardedTests sharding,
        TestRequest request,
        AgainAsk again,
        SplitTests tests,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        CancellationToken cancellationToken)
    {
        if (again.Whole)
        {
            return (AffectedTests.AgainWhole(request.Leg, again.Why), null, null, null);
        }

        var serving = TestShardStrategies.Serving(_strategies, tests);
        var runner = tests.Invocation.Runner;

        if (serving is not [var strategy])
        {
            return (
                AffectedTests.AgainWhole(
                    request.Leg,
                    serving.Count == 0
                        ? $"no shard strategy of this build lists what '{runner}' runs, so nothing says which unit holds each red test"
                        : $"what it is given says that '{runner}' is each of {string.Join(", ", serving.Select(each => each.Runner).Order(StringComparer.Ordinal))}, so nothing says which unit holds each red test"),
                null,
                null,
                null);
        }

        if (strategy.Problem(tests) is { } problem)
        {
            return (AffectedTests.AgainWhole(request.Leg, $"{strategy.Runner} cannot be given a choice of its tests: {problem}"), null, null, null);
        }

        var leg = sharded(tests, strategy, request.Split ?? new ShardSplit(1));

        try
        {
            // Every listing below the phase's directory, made empty first, so nothing an earlier run left is read as this one's.
            TestResults.MakeEmpty(_fileSystem, leg.Results);

            var listing = await sharding.ListAsync(leg, tests, "to find the red tests it runs again", cancellationToken).ConfigureAwait(false);
            var affected = AffectedTests.Again(request.Leg, again, strategy, listing);
            var names = affected.Names.ToHashSet(StringComparer.Ordinal);
            IReadOnlyList<TestUnit> units = [.. listing.Units.Where(unit => names.Contains(unit.Name))];
            var running = leg with { Listed = listing, Chosen = units };

            return units.Count == 0
                ? (affected, null, "no unit it lists holds a red test it was asked to run again", null)
                : units.All(unit => unit.RunsNone)
                    ? (affected, null, "its runner says it runs none of the red tests it was asked to run again: each is skipped or disabled, or runs only where that is asked for", null)
                    : ShardedTests.HoldsNone(running) is { } none
                        ? (affected, null, none, ShardedTests.Unrun(running))
                        : (affected, running, null, null);
        }
        catch (HarnessException refused)
        {
            return (AffectedTests.AgainWhole(request.Leg, $"{strategy.Runner} could not list its tests to find the red tests it runs again: {refused.Message}"), null, null, null);
        }
    }

    /// <summary>
    /// What the request's work item's ask chooses of the leg's tests (<see cref="AffectedTests.Units"/>), or what of them
    /// the run's work items kept on it (<see cref="AffectedTests.Kept"/>) - or the run that found it red chose, where its one
    /// red test is the leg itself and it runs again so (<see cref="AgainAsk.Ran"/>), which is never run whole: where it
    /// cannot be chosen so, none of the leg's tests runs, saying why - by the one strategy that serves its runner, on the
    /// leg's own build: listed once, as its command runs them - its excludes, its labels and a host's own left out - so what
    /// the choice is matched against, judged by and given is what runs; and the units named for the item, or given every
    /// leg, listed once more, together, given as the step's filter is. What is chosen runs as a shard of it is given
    /// (<see cref="ITestShardStrategy.Give"/>), never as the runner's filter. An ask that selects nothing at all
    /// (<see cref="AffectedAsk.SelectsNothing"/>) lists nothing and runs none of them (<see cref="AffectedTests.Nothing"/>).
    /// Where the ask alone leaves the leg whole (<see cref="AffectedTests.WholeBy"/>) nothing is listed to choose: only the
    /// named units are, where there are any. Where its runner cannot be given the named units as its filter - it takes none,
    /// its arguments give one already, or a name would change what the joined filter means to it - nothing refuses the leg:
    /// it runs whole, each name said not known with why, so every named unit runs.
    /// Answers the choice; the leg's tests as they run it - those chosen, or, where it is whole and shards were asked, every
    /// unit its command chooses, listed as they are dealt - or <see langword="null"/> where they run as written; why none
    /// of them runs, where nothing chosen would, or the one shard asked for alone holds none of what was chosen; and then the
    /// split as that shard's line says it, none run (<see cref="ShardedTests.Unrun"/>). Where no one
    /// strategy serves the runner, the runner cannot be given a choice, or it could not list its tests, the leg runs whole,
    /// saying why: more tests, never fewer.
    /// </summary>
    private async Task<(AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun)> ChooseAsync(
        ShardedTests sharding,
        TestRequest request,
        SplitTests tests,
        Func<SplitTests>? named,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        CancellationToken cancellationToken)
    {
        var ask = request.Affected;
        var kept = ask is null ? ByName(request)! : null;

        // What the run that found the leg red chose of it, run again so (AgainAsk.Ran): never run whole, for a red that run
        // found is not told by tests it did not run - where it cannot be chosen so, none of the leg's tests runs, saying why.
        var asRan = ask is null && request.Again is not null;

        // Nothing selected, nothing runs: the one owner of it beneath every caller with an ask.
        if (ask is { SelectsNothing: true })
        {
            return (AffectedTests.Nothing(request.Leg, ask), null, AffectedAsk.SelectsNone, null);
        }

        var serving = TestShardStrategies.Serving(_strategies, tests);
        var runner = tests.Invocation.Runner;
        var which = asRan ? "which of its tests are the units the run that found it red chose"
            : ask is null ? "which of its tests are the units the run's work items kept"
            : "which of its tests the changes reach";

        // Whole, saying why - or, for what the run that found it red chose, none of it run, saying why.
        (AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun) Unserved(string why)
            => ask is null ? Whole(AffectedTests.Unserved(request.Leg, kept!, why, asRan)) : (AffectedTests.Unserved(request.Leg, ask, why), null, null, null);

        (AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun) Whole(AffectedLeg affected)
            => (affected, null, asRan ? $"the units the run that found it red chose cannot be chosen so now, and it is never run whole for them: {affected.WholeBecause}" : null, null);

        if (serving is not [var strategy])
        {
            return Unserved(serving.Count == 0
                ? $"no shard strategy of this build lists what '{runner}' runs, so nothing says {which}"
                : $"what it is given says that '{runner}' is each of {string.Join(", ", serving.Select(each => each.Runner).Order(StringComparer.Ordinal))}, so nothing says {which}");
        }

        if (strategy.Problem(tests) is { } problem)
        {
            return Unserved($"{strategy.Runner} cannot be given a choice of its tests: {problem}");
        }

        var leg = sharded(tests, strategy, request.Split ?? new ShardSplit(1));

        // The named units as its runner is given them, made here, on the leg's own build: a runner that cannot be given them
        // as its filter leaves the leg whole, never refused for what it was not asked to run alone.
        SplitTests? namedAs = null;
        string? unnamed = null;

        try
        {
            namedAs = named?.Invoke();
        }
        catch (HarnessException refused)
        {
            unnamed = refused.Message;
        }

        // What the leg's command has its runner collect by that the graph does not read, as the strategy read it: what the run's
        // work items kept was chosen by the same command, which left its leg whole where it collects so.
        IReadOnlyList<string> collectsBy = ask is null ? [] : strategy.CollectsBy(tests);
        var whole = (ask is not null && AffectedTests.WholeBy(ask, strategy, collectsBy) is not null) || unnamed is not null;

        try
        {
            // Every listing below the phase's directory, made empty first, so nothing an earlier run left is read as this one's.
            TestResults.MakeEmpty(_fileSystem, leg.Results);

            // A leg the ask leaves whole is listed only to be dealt to the shards asked for, as a leg given no ask is, and where
            // units are named for the item, to tell which of them its command runs only where it is named - which its whole run
            // does not run, and its line says so (AffectedTests.Units): one listing, and at most one more for the names.
            var listing = !whole ? await sharding.ListAsync(leg, tests, asRan ? "to find the units the run that found it red chose" : ask is null ? "to find the units the run's work items kept on it" : "to choose those its work item's changes reach", cancellationToken).ConfigureAwait(false)
                : request.Split is not null ? await sharding.ListAsync(leg, tests, "to deal them to its shards", cancellationToken).ConfigureAwait(false)
                : namedAs is not null ? await sharding.ListAsync(leg, tests, "to tell which units named for its work item its whole run runs", cancellationToken).ConfigureAwait(false)
                : null;
            // The units named for the item: where the runner's own filter is read here and the names are given as it, what they
            // choose together - and each alone, where the strategy reads a name (ITestShardStrategy.Named) - is read of its
            // program's whole listing, listed once with no name (ShardedTests.ProgramAsync) - every strategy that reads its
            // runner's filter: GoogleTest's, doctest's, Catch2's, Boost.Test's and xUnit v3's own runner's - for Boost.Test's
            // tree no listing of a filter holds; otherwise they are listed as the runner lists them, given together, and each is
            // read of that.
            var (nameless, _) = namedAs is not null && strategy is IReadsItsFilter own ? NamedByFilter.Unnamed(own, namedAs) : (null, null);
            var program = nameless is null ? null : await sharding.ProgramAsync(leg, nameless, "for the units named for its work item", cancellationToken).ConfigureAwait(false);
            var together = program is null ? null : NamedByFilter.Together((IReadsItsFilter)strategy, namedAs!, program);
            var listed = namedAs is null ? null
                : together is not null ? new TestListing(together) { StartsIn = program!.StartsIn }
                : await sharding.ListAsync(leg, namedAs, "for the units named for its work item", cancellationToken).ConfigureAwait(false);
            var readOf = together is not null ? program : listed;
            var narrowed = request.Excludes.Count > 0 || request.Labels.Count > 0 || (request.InCopy && tests.Invocation.RemoteExcludes is { Count: > 0 });
            Func<string, NamedChoice>? namedBy = listed is null ? null : name => strategy.Named(namedAs!, readOf!, name);
            var affected = ask is null
                ? AffectedTests.Kept(request.Leg, kept!, strategy, listing, listed, namedBy, unnamed, asRan)
                : AffectedTests.Units(request.Leg, ask, strategy, listing, listed, namedBy, unnamed, narrowed, collectsBy);

            if (affected.Whole)
            {
                // Where its shards were asked for, every unit its command chooses is dealt to them.
                return asRan ? Whole(affected) : (affected, request.Split is null ? null : leg with { Listed = listing }, null, null);
            }

            var units = AffectedTests.Dealt(affected, listing!, listed);
            var running = leg with { Listed = listing, Chosen = units };

            var those = asRan ? "the run that found it red chose" : ask is null ? "the run's work items kept on it" : "chosen for its work item's changes";

            return units.Count == 0
                ? (affected, null, asRan ? "its runner lists none of the units the run that found it red chose now, nor any for the units named for its work item" : ask is null ? "its runner lists none of the units the run's work items kept on it now, nor any for the units every leg is given" : "none of its tests is chosen for its work item's changes", null)
                : units.All(unit => unit.RunsNone)
                    ? (affected, null, $"its runner says it runs none of the tests {those}: each is skipped or disabled, or runs only where that is asked for", null)
                    : ShardedTests.HoldsNone(running) is { } none
                        ? (affected, null, none, ShardedTests.Unrun(running))
                        : (affected, running, null, null);
        }
        catch (HarnessException refused)
        {
            return Unserved($"{strategy.Runner} could not list its tests to choose among them: {refused.Message}");
        }
    }

    /// <summary>
    /// The units <paramref name="request"/>'s leg runs by their names (<see cref="AffectedTests.Kept"/>): what the run's work
    /// items kept on it (<see cref="TestRequest.Together"/>), or what the run that found it red chose of a leg whose one red
    /// test is the leg itself, run again so (<see cref="AgainAsk.Ran"/>); <see langword="null"/> where neither is given.
    /// </summary>
    private static AffectedTogether? ByName(TestRequest request) => request.Together ?? request.Again?.Ran;

    /// <summary>
    /// The filter <paramref name="request"/>'s leg's command runs under: that of a run again - the one the run that found it
    /// red was given, where its one red test is the leg itself (<see cref="AgainAsk.Filters"/>), none otherwise, for a
    /// filter is refused beside it - or the caller's (<see cref="TestRequest.Filters"/>).
    /// </summary>
    private static IReadOnlyList<string> Filtered(TestRequest request) => request.Again is { } again ? again.Filters : request.Filters;

    /// <summary>
    /// The settings, invocation, core count, command, count pattern and leg paths <paramref name="request"/> runs its
    /// tests with, refused wherever the run could not start as asked - with the command again for a process whose results
    /// go elsewhere, on fewer cores; where the tests are split or chosen among, what they are listed as; and, where a work
    /// item's changes choose among them and units are named for it, what those units are listed as; and the tests as a
    /// strategy reads them however they run, which says what strategy serves their runner. Every one of them is the leg's
    /// command as its tests run (<c>AsRun</c>): with what its settings leave out - its excludes, a host's own, its labels -
    /// so the tests are listed, judged, given units and run by the one command.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg, and what was asked of its tests.</param>
    /// <param name="built">
    /// Whether the leg's build is done, so the compilers it identified can fill their names in. Ahead of it - the check
    /// before the build - a compiler's name stands as written where a build of the leg's project will identify one, and
    /// is refused where none ever does; the command made then is never started.
    /// </param>
    /// <exception cref="HarnessException">The tests could not be run as asked.</exception>
    private (TestConfig Settings, ResolvedTestInvocation Invocation, CoreCount Cores, TestCommand Command, Regex? Counter, LegPaths Paths, Func<string, int, TestCommand> ResultsIn, SplitTests? Sharded, Func<SplitTests>? Named, Func<SplitTests> Listed) Command(
        HarnessConfig config,
        TestRequest request,
        bool built)
    {
        var settings = TestInvocationResolver.SettingsFor(config, request.LegSettings, request.Project)
            ?? throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Leg '{request.Leg}' declares no test settings and neither does its project, so there "
                + "is nothing to run and nothing to report a verdict on.");

        var invocation = TestInvocationResolver.Resolve(settings, request.PlatformKey);
        var cores = CoreCounts.Resolve(invocation.Cores, request.HostTestCores, config.Defaults.TestCores);
        var paths = new LegPaths(request.TreeRoot, request.BuildDirectory)
        {
            Identity = request.Identity,
            Product = request.Product,
            ProductProblem = request.ProductProblem,
            Build = request.Build is { } build
                ? build with { Arguments = [.. build.Arguments, MSBuildWitness.TestedArgument(build.Project, request.PhaseName)] }
                : null,
            BuildProblem = request.BuildProblem,
            Compilers = built ? request.Compilers : CMakeToolchainReader.BeforeTheBuild(request.Project),
            ResultsDirectory = TestResults.DirectoryFor(request.RunDirectory, request.Leg, request.PhaseName),
        };
        IReadOnlyList<string> remote = request.InCopy ? invocation.RemoteExcludes ?? [] : [];

        // A process whose results go to a directory of their own - a listing's, a shard's, of the whole command's - says what
        // dotnet test ran in a record of its own too (MSBuildWitness), named for where they go. Each as it is started: on
        // Microsoft.Testing.Platform, one test application at a time where xUnit v3 writes its own report - another number
        // refused before the build.
        TestCommand Given(IReadOnlyList<string> excludes, int? on = null, string? results = null, IReadOnlyList<string>? filters = null, IReadOnlyList<string>? labels = null)
        {
            var made = TestInvocationResolver.CommandFor(
                invocation,
                on ?? cores.Value,
                filters ?? Filtered(request),
                excludes,
                results is null
                    ? paths
                    : paths with
                    {
                        ResultsDirectory = results,
                        Build = request.Build is { } given
                            ? given with { Arguments = [.. given.Arguments, MSBuildWitness.TestedArgument(given.Project, ShardedTests.PhaseOf(request.PhaseName, results))] }
                            : null,
                    },
                labels ?? request.Labels,
                _fileSystem);

            var start = TestInvocationResolver.StartDirectory(made.WorkingDirectory, request.TreeRoot);

            return DotnetTest.Started(
                made,
                invocation,
                _fileSystem,
                start,
                ApplicationsStart(WitnessOf(request, invocation), start),
                request.TreeRoot,
                [],
                Variables(request.HostEnvironment),
                HarnessExit.UsageError);
        }

        // The leg's command as its tests run - with the step's filters, or those given, and with what the leg's settings leave
        // out: its excludes, a host's own, its labels - its results going where given, on as many cores as given. The one
        // spelling of it: the plain run's, a listing's, a shard's.
        TestCommand AsRun(int? on = null, string? results = null, IReadOnlyList<string>? filters = null) => Given([.. request.Excludes, .. remote], on, results, filters);

        TestCommand command;

        try
        {
            command = AsRun();
        }
        catch (HarnessException refused) when (remote.Count > 0 && Holds(() => Given(request.Excludes)))
        {
            // Refused over what a host's leg leaves out beside what was asked, which nobody typed: said so, and of
            // which leg, since the legs this machine runs are not given them.
            throw new HarnessException(
                refused.ExitCode,
                $"{refused.Message} It is refused over the test settings' remoteExcludes - {string.Join(", ", remote)} - "
                + $"which leg '{request.Leg}' is given beside what --exclude gives, as every leg a host runs is.",
                refused);
        }

        // As no process of a split leg's tests is, nothing cmd.exe would read again as its own is started: refused before
        // the build, as what the filter joins for a runner fvm starts on Windows may hold.
        RunnerStart.RefuseReread(command, request.PlatformKey, HarnessExit.UsageError);

        // Compiled before anything starts, with what starting the phase compiles first: a pattern that is
        // not a regular expression is a mistake in tracked configuration, and finding it after the build or
        // the suite would turn a leg that finished into one that reached no verdict.
        var counter = CompileCountPattern(invocation.CountPattern);

        _ = PhaseRunner.Patterns(request.Leg, request.PhaseName, invocation.SuccessPattern, TimingPatterns(config, request));

        TestCommand ResultsIn(string results, int on) => AsRun(on, results);

        var environment = TestInvocationResolver.EnvironmentFor(request.HostEnvironment, command.Environment);

        // What a strategy reads of the tests: their command as it runs them, as a listing of them would give it, its results
        // going to a directory of its own, named for what it lists - with the step's filters, or those given.
        SplitTests Listing(string name, IReadOnlyList<string> filters)
        {
            var results = Path.Combine(paths.ResultsDirectory!, name);
            var start = TestInvocationResolver.StartDirectory(command.WorkingDirectory, request.TreeRoot);

            return new SplitTests
            {
                Invocation = invocation,
                Command = AsRun(cores.Value, results, filters),
                Results = results,
                Start = start,
                ApplicationsStart = ApplicationsStart(WitnessOf(request, invocation), start),
                ApplicationStarts = WitnessOf(request, invocation)?.ApplicationStarts(start),
                Tree = request.TreeRoot,
                Platform = request.PlatformKey,
                Files = _fileSystem,
                Variable = name => environment.TryGetValue(name, out var set) ? set : Environment.GetEnvironmentVariable(name),
                Variables = () => ProcessRunner.Sees(environment),
                Listed = token => _gitClient.ListTreeFilesAsync(request.TreeRoot, cancellationToken: token, ignoredToo: true),
            };
        }

        // A leg split, or given a work item's changes to choose among its tests, lists them as its command runs them; one given
        // units named for the item lists those once more, together, given as the step's filter is - made where they are
        // listed, on the leg's own build, so a runner that cannot be given them as its filter refuses nothing before it. The
        // listing a work item's changes choose among is the one the selection asks which units hold a test
        // (SplitTests.ForSelection): a runner whose units start other runners' programs lists those for it alone. A leg given
        // what the run's work items kept on it lists as the steps that kept them listed, so each unit is found by the name it
        // was kept under, and the units every leg is given as the units named for an item are. A leg given red tests to run
        // again lists as its command runs them, to find the units that hold them.
        var choosing = request.Affected is not null || ByName(request) is { Whole: false };
        var sharded = request.Split is null && !choosing && request.Again is null
            ? null
            : Listing(ShardedTests.Listing, Filtered(request)) with { ForSelection = choosing };
        IReadOnlyList<string> names = request.Affected is { } ask ? [.. ask.Named.Select(one => one.Unit)]
            : ByName(request) is { Whole: false } kept ? kept.Named
            : [];
        Func<SplitTests>? named = names.Count > 0 ? () => Listing($"{ShardedTests.Listing}-named", names) : null;

        return (settings, invocation, cores, command, counter, paths, ResultsIn, sharded, named, () => sharded ?? Listing(ShardedTests.Listing, Filtered(request)));
    }

    /// <summary>
    /// The verdict <paramref name="phase"/> gives its leg. It says so where it did not pass and ctest had no test to run:
    /// ctest exits 8 then under --no-tests=error, and 0 otherwise with the success pattern unmatched, and either alone
    /// reads as a suite that failed, or one that ran nothing for a reason of its own. Under --no-tests=ignore ctest says
    /// nothing of it, and nothing here can. And it says why the tests prove nothing of what the leg's tree builds, where
    /// <paramref name="unproved"/> does (<see cref="Unwitnessed"/>).
    /// </summary>
    private static ReachedVerdict Explained(PhaseResult phase, TestCommand command, IEnumerable<string?> unproved)
    {
        var verdict = phase.Verdict();

        if (!phase.Passed && Ctest.FoundNone(command.Program, phase.Output))
        {
            verdict = verdict with
            {
                Detail = $"{verdict.Detail}: ctest found no test to run - what chose its tests chose none, or it looked "
                    + "where there are none",
            };
        }

        return Unwitnessed(verdict, phase.Stopped != PhaseStop.None, unproved);
    }

    /// <summary>
    /// <paramref name="verdict"/>, of tests in one process or in shards, where <paramref name="unproved"/> says why they prove
    /// nothing of what the leg's tree builds: a pass of them is unwitnessed, and any other verdict says it beside its own
    /// reason - but of tests that were <paramref name="stopped"/>, which say nothing of what they had still to run.
    /// </summary>
    private static ReachedVerdict Unwitnessed(ReachedVerdict verdict, bool stopped, IEnumerable<string?> unproved)
    {
        var why = string.Join("; and ", unproved.OfType<string>());

        return why.Length == 0 || stopped
            ? verdict
            : verdict.Verdict == LegVerdict.Passed
                ? ReachedVerdict.Of(LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: {why}")
                : verdict with { Detail = $"{verdict.Detail}; and {why}" };
    }

    /// <summary>Whether <paramref name="command"/> can be made, where the one asked for was refused.</summary>
    private static bool Holds(Func<TestCommand> command)
    {
        try
        {
            _ = command();

            return true;
        }
        catch (HarnessException)
        {
            return false;
        }
    }

    /// <summary>
    /// What holds what <c>dotnet test</c> runs of the leg to what its build made: a witness of the leg's build
    /// (<see cref="MSBuildWitness"/>), where its args name it; none where they do not.
    /// </summary>
    private MSBuildWitness? WitnessOf(TestRequest request, ResolvedTestInvocation invocation)
        => request.Build is { } build && invocation.Args.Any(LegPathNames.IsBuildArgs)
            ? new MSBuildWitness(_fileSystem, request.TreeRoot, request.BuildDirectory, build.Project)
            : null;

    /// <summary>
    /// Where the test applications of the leg's tests start, whole: what the last build of the leg said
    /// (<see cref="MSBuildWitness.ApplicationsStart"/>) - <see langword="null"/> where it does not say one directory for
    /// them all - or, where nothing holds the tests to that build, where its tests start (<paramref name="start"/>), the one
    /// directory known.
    /// </summary>
    private static string? ApplicationsStart(MSBuildWitness? witness, string start)
        => witness is null ? start : witness.ApplicationsStart(start);

    /// <summary>
    /// The variables a command of the leg's tests starts its applications with, all of them: <paramref name="host"/>'s and
    /// the command's own over what the runner gives every program it starts - this process's, the shell's or the CI job's,
    /// here or on the host whose own harness runs the leg (<see cref="PhaseRunner.Sees"/>). The one reading of them, for an
    /// option a variable turns on (<see cref="DotnetTest.Started"/>).
    /// </summary>
    /// <param name="host">What the leg's host gives it.</param>
    private Func<TestCommand, IReadOnlyDictionary<string, string?>> Variables(IReadOnlyDictionary<string, string> host)
        => command => _phaseRunner.Sees(TestInvocationResolver.EnvironmentFor(host, command.Environment));

    /// <summary>The patterns the suite's own timings are read by, where the run was asked for them.</summary>
    private static IReadOnlyList<string> TimingPatterns(HarnessConfig config, TestRequest request)
        => request.Time ? config.TestTimingRegex : [];

    /// <summary>
    /// The regular expression <paramref name="countPattern"/> spells, or <see langword="null"/> when
    /// the invocation declares none.
    /// </summary>
    /// <param name="countPattern">The invocation's <c>countPattern</c>.</param>
    /// <exception cref="HarnessException">
    /// The pattern is not a regular expression the linear matcher reads. Refused when it is read rather than ignored when
    /// it fails to match: a count nobody can extract is indistinguishable from a leg that ran no tests, and it is precisely
    /// a leg running fewer tests than its siblings that this exists to catch.
    /// </exception>
    /// <remarks>Matched in time linear in each line, however the pattern nests: no clock cuts a count off.</remarks>
    public static Regex? CompileCountPattern(string? countPattern)
    {
        if (string.IsNullOrWhiteSpace(countPattern))
        {
            return null;
        }

        return LinearRegex.TryCompile(countPattern, RegexOptions.Multiline, out var pattern, out var refusal)
            ? pattern
            : throw new HarnessException(HarnessExit.ConfigInvalid, $"'{countPattern}' is not a count pattern: {refusal}");
    }

    /// <summary>The group of a count pattern that captures how many tests ran, from the first line it matches.</summary>
    internal const string TotalGroup = "total";

    /// <summary>The group of a count pattern that captures how many tests of one part ran, each time it matches.</summary>
    internal const string PartGroup = "part";

    /// <summary>
    /// How many tests <paramref name="output"/> reports, or <see langword="null"/> when nothing said.
    /// </summary>
    /// <remarks>
    /// The named group <see cref="TotalGroup"/> where the pattern declares one, from the first line it
    /// matches. Otherwise the named group <see cref="PartGroup"/> where it declares that, added up each
    /// time it matches: VSTest counts each project's tests apart, in whatever order they end, so any one
    /// of them is part of the leg's, and two that end at once can have their counts on one line. And
    /// otherwise its first capturing group, or the whole match where it has none, from the first line it
    /// matches. Legs of the same project and test set are compared
    /// by this number, and one reporting a different count is marked on its line: a platform that
    /// quietly skips a group of tests passes on less evidence than its siblings and looks exactly as green.
    /// The pattern is matched against each line as the log keeps it, as every pattern read from a
    /// phase's output is: read from the log a line at a time, since a suite's output can be larger than
    /// any text the harness could hold.
    /// </remarks>
    /// <param name="countPattern">The compiled pattern, or null when the invocation declares none.</param>
    /// <param name="output">The runner's own output, never anything the harness wrote.</param>
    public static int? CountFrom(Regex? countPattern, PhaseOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (countPattern is null)
        {
            return null;
        }

        try
        {
            var matches = output.Lines().SelectMany(line => countPattern.Matches(line));

            var groups = countPattern.GetGroupNames();

            if (groups.Contains(PartGroup, StringComparer.Ordinal) && !groups.Contains(TotalGroup, StringComparer.Ordinal))
            {
                int? sum = null;

                foreach (var match in matches)
                {
                    // One part that cannot be read leaves what the rest come to no count of the leg's tests.
                    if (Counted(match.Groups[PartGroup].Value) is not { } part || part > int.MaxValue - (sum ?? 0))
                    {
                        return null;
                    }

                    sum = (sum ?? 0) + part;
                }

                return sum;
            }

            return matches.FirstOrDefault() is not { } first ? null
                : first.Groups[TotalGroup] is { Success: true } named ? Counted(named.Value)
                : first.Groups.Count > 1 && first.Groups[1].Success ? Counted(first.Groups[1].Value)
                : Counted(first.Value);
        }
        catch (PhaseOutputUnreadException)
        {
            // A count never changes a verdict, so output that could not be read back leaves the count unknown rather
            // than failing the leg it was only ever measuring.
            return null;
        }

        static int? Counted(string captured)
            => int.TryParse(captured.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : null;
    }

    /// <summary>
    /// Declared inputs with their glob patterns replaced by the files they match.
    /// </summary>
    /// <param name="declared">What <c>test.inputs</c> names: paths, patterns, or both.</param>
    /// <param name="treeRoot">The tree the patterns are relative to.</param>
    /// <remarks>
    /// A pattern is not a file. Left unexpanded it is fingerprinted as absent before the suite and
    /// absent after, the two compare equal, and the leg reports that its inputs held still — which
    /// switches the whole inputs-moved contract off for any repository that declares one, silently,
    /// in exactly the configuration its author wrote to switch it on.
    /// A pattern matching nothing makes the leg unmeasured rather than clean: the declaration says
    /// these files are read while the tests run, and if none of them exists the thing that was
    /// supposed to be watched was not watched.
    /// </remarks>
    private (IReadOnlyList<string> Inputs, string? Unmeasurable) Expand(IReadOnlyList<string> declared, string treeRoot)
    {
        var resolved = new List<string>();

        foreach (var input in declared)
        {
            if (!input.Contains('*', StringComparison.Ordinal) && !input.Contains('?', StringComparison.Ordinal))
            {
                resolved.Add(input);
                continue;
            }

            var directory = Path.GetDirectoryName(input)?.Replace('\\', '/') ?? string.Empty;
            var root = Path.Combine(treeRoot, directory);

            if (!_fileSystem.DirectoryExists(root))
            {
                return ([], $"test.inputs names '{input}', and '{directory}' is not a directory of this tree");
            }

            var pattern = Path.GetFileName(input);

            var matched = _fileSystem
                .EnumerateFiles(root, recursive: false)
                .Where(path => FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(path)))
                .Select(path => ManifestBuilder.Relative(treeRoot, path))
                .Order(StringComparer.Ordinal)
                .ToList();

            if (matched.Count == 0)
            {
                return ([], $"test.inputs names '{input}', which matches no file in this tree");
            }

            resolved.AddRange(matched);
        }

        return (resolved, null);
    }

    private async Task<(IReadOnlyList<string> Inputs, string? Unmeasurable)> ResolveInputsAsync(
        TestConfig settings,
        TestRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Inputs is { Count: > 0 })
        {
            return (request.Inputs, null);
        }

        // Every file git tracks where test.inputs says nothing: a file giving it empty was refused when it
        // was read, and one a caller builds empty watches every file git tracks.
        if (settings.Inputs is { Count: > 0 } declared)
        {
            return Expand(declared, request.TreeRoot);
        }

        try
        {
            var index = await _gitClient.ListIndexAsync(request.TreeRoot, cancellationToken).ConfigureAwait(false);

            return (
                [.. index
                    .Where(entry => entry.IsRegularFile)
                    .Select(entry => entry.Path)
                    .Distinct(StringComparer.Ordinal)],
                null);
        }
        catch (HarnessException ex)
        {
            return ([], $"the files git tracks in '{request.TreeRoot}' could not be listed: {ex.Message}");
        }
    }

    /// <summary>
    /// Whatever is already known to make this leg's timings meaningless. A timing mark never changes
    /// a verdict, so this is reported beside the verdict and never inside it.
    /// </summary>
    private static IReadOnlyList<string> TimingNotes(PhaseResult phase)
        => phase.ClockStepped
            ? [$"'{phase.Phase}' spanned a clock step or a host sleep (wall and monotonic time "
                + $"disagreed by {phase.ClockDrift}), so its duration and every mtime it stamped are suspect"]
            : [];
}
