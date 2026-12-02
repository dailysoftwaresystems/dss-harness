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

        var (settings, invocation, cores, command, counter, paths, resultsIn, sharded) = Command(config, request, built: true);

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
        var witness = request.Build is { } build && invocation.Args.Any(LegPathNames.IsBuildArgs)
            ? new MSBuildWitness(_fileSystem, request.TreeRoot, request.BuildDirectory, build.Project)
            : null;

        // The leg's environment, whole: what the witness judges of, never a shard's, which sets the codes the tests pass over.
        IReadOnlyDictionary<string, string?> environment = TestInvocationResolver.EnvironmentFor(request.HostEnvironment, command.Environment);

        // The test applications the leg's build made, as MSBuild said them, where the witness hears it: what each reads beside
        // it is read too as its tests are started - whole, as here, or in shards (DotnetTest.Started).
        var applications = witness?.TestApplications() ?? [];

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

        if (sharded is null)
        {
            command = DotnetTest.Started(command, invocation, _fileSystem, working, request.TreeRoot, applications, Variables(request.HostEnvironment), HarnessExit.CommandFailed);

            // A report each application would write over the one before it: refused where the results are read from it, said
            // on the leg's line where nothing of the harness reads it.
            (var writtenOver, noted) = DotnetTest.OneReportFile(
                command,
                invocation,
                _fileSystem,
                working,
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
                : DotnetTest.ReportsAtOnceOf(starting, invocation, _fileSystem, working, applications.Count, read: sharded is not null || invocation.Results is { Count: > 0 });

            // Where it has its applications write their reports, as its own arguments say it before it starts: what a report
            // their projects name one file for is placed by after it ran.
            witness?.BeginTests(starting.Arguments, atOnce, DotnetTest.ReportsOf(starting, _fileSystem, working));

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
                WorkingDirectory = working,
                Environment = witness?.Saying(startedWith, [], atOnce) ?? startedWith,
                SuccessPattern = invocation.SuccessPattern,
                StallSeconds = config.Defaults.StallSeconds,
                TimingPatterns = TimingPatterns(config, request),
                ClockStepToleranceMilliseconds = config.Defaults.ClockStepToleranceMilliseconds,
            };
        }

        LegShards? split = null;
        IReadOnlyList<ShardRan> shards = [];
        WholeRan? whole = null;
        IReadOnlyList<TestsRan> parts = [];
        IReadOnlyList<TestProcess> processes;
        IReadOnlyList<TestProcess> counted;
        TimeSpan took;

        // Why the tests were not let start, where their machine gave them no process slot in the time its rule allows.
        string? notAdmitted = null;

        if (sharded is { } tests)
        {
            var strategy = ShardedTests.StrategyFor(_strategies, request.Leg, tests, request.Split!);

            shardReports = strategy.Reports;
            (split, shards, whole, took) = await new ShardedTests(_phaseRunner, _fileSystem, _time)
                .RunAsync(
                    new ShardedLeg
                    {
                        Leg = request.Leg,
                        Phase = request.PhaseName,
                        Split = request.Split!,
                        Strategy = strategy,
                        Tests = tests,
                        Applications = applications,
                        Variables = Variables(request.HostEnvironment),
                        Results = paths.ResultsDirectory!,
                        Command = resultsIn,
                        Cores = cores.Value,
                        Starts = Starts,
                        // Why the leg's tests prove nothing of its tree is said of all of them together, once.
                        Verdict = (phase, starting) => Explained(phase, starting, []),
                        Turns = request.Turns,
                        Grant = request.GrantShards,
                        Admit = request.AdmitUnit,
                        Memory = request.Memory,
                        Progress = request.Progress,
                        Costs = new TestCosts(_fileSystem, _output, TestCosts.PathFor(request.RunDirectory)),
                    },
                    cancellationToken)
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
            witness is null || notAdmitted is not null ? null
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
        ];

        // A shard a bound stopped names the leg's verdict ahead of one that merely failed beside it.
        var stoppedFirst = parts.OrderBy(part => !part.Stopped).ToList();
        var tested = notAdmitted is { } unadmitted
            ? ReachedVerdict.Of(LegVerdict.NotAdmitted, unadmitted)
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
        var kept = reached.Verdict == LegVerdict.Passed || notAdmitted is not null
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
                        cancellationToken),
                    process.Shard,
                    process.Phase == failing)),
                parsers,
                new DigestTree(request.TreeRoot, working, _fileSystem, config.Worktrees.Root));
        }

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
            KeptOnFailure = kept,
            Digest = digest,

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

        if (Command(config, request, built: false).Sharded is { } tests)
        {
            _ = ShardedTests.StrategyFor(_strategies, request.Leg, tests, request.Split!);
        }
    }

    /// <summary>
    /// The settings, invocation, core count, command, count pattern and leg paths <paramref name="request"/> runs its
    /// tests with, refused wherever the run could not start as asked - with the command again for a process whose results
    /// go elsewhere, on fewer cores, and, where the tests are split, what they are split as.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg, and what was asked of its tests.</param>
    /// <param name="built">
    /// Whether the leg's build is done, so the compilers it identified can fill their names in. Ahead of it - the check
    /// before the build - a compiler's name stands as written where a build of the leg's project will identify one, and
    /// is refused where none ever does; the command made then is never started.
    /// </param>
    /// <exception cref="HarnessException">The tests could not be run as asked.</exception>
    private (TestConfig Settings, ResolvedTestInvocation Invocation, CoreCount Cores, TestCommand Command, Regex? Counter, LegPaths Paths, Func<string, int, TestCommand> ResultsIn, SplitTests? Sharded) Command(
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
        TestCommand Given(IReadOnlyList<string> excludes, int? on = null, string? results = null)
        {
            var made = TestInvocationResolver.CommandFor(
                invocation,
                on ?? cores.Value,
                request.Filters,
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
                request.Labels,
                _fileSystem);

            return DotnetTest.Started(
                made,
                invocation,
                _fileSystem,
                TestInvocationResolver.StartDirectory(made.WorkingDirectory, request.TreeRoot),
                request.TreeRoot,
                [],
                Variables(request.HostEnvironment),
                HarnessExit.UsageError);
        }

        TestCommand command;

        try
        {
            command = Given([.. request.Excludes, .. remote]);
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

        TestCommand ResultsIn(string results, int on) => Given([.. request.Excludes, .. remote], on, results);

        // What a strategy reads of the tests: their whole command, as a listing of them would give it, its results going to
        // a directory of its own.
        var listing = Path.Combine(paths.ResultsDirectory!, ShardedTests.Listing);
        var environment = TestInvocationResolver.EnvironmentFor(request.HostEnvironment, command.Environment);

        return (settings, invocation, cores, command, counter, paths, ResultsIn, request.Split is null ? null : new SplitTests
        {
            Invocation = invocation,
            Command = ResultsIn(listing, cores.Value),
            Results = listing,
            Start = TestInvocationResolver.StartDirectory(command.WorkingDirectory, request.TreeRoot),
            Tree = request.TreeRoot,
            Platform = request.PlatformKey,
            Files = _fileSystem,
            Variable = name => environment.TryGetValue(name, out var set) ? set : Environment.GetEnvironmentVariable(name),
        });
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
