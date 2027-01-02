using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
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
    /// The programs the leg's build makes, with the files each is made of, in the configuration given
    /// (<see cref="CMakeToolchainReader.Programs"/>), read once the leg is built and only where a work item's changes choose
    /// among its tests. Left out, nothing says them.
    /// </summary>
    public Func<string?, CMakePrograms>? Programs { get; init; }

    /// <summary>What each compile of the leg's build read (<see cref="IBuildService.CompiledAsync"/>), read as <see cref="Programs"/> is. Left out, nothing says it.</summary>
    public Func<CancellationToken, Task<IReadOnlyList<CompiledSource>?>>? Compiled { get; init; }

    /// <summary>What a change of how the leg's build is made changes of what it makes, by what each changed file was (<see cref="IBuildService.ChangedAsync"/>), read as <see cref="Programs"/> is. Left out, nothing says it.</summary>
    public Func<IReadOnlyList<FileBefore>, Func<IReadOnlyList<string>, IReadOnlyList<string>>, CancellationToken, Task<BuildChanges>>? Changed { get; init; }

    /// <summary>
    /// The host's <c>testCores</c>, when it declares one. A remote host rarely has the same core
    /// count as the machine that wrote the configuration, so its own value outranks the default.
    /// </summary>
    public int? HostTestCores { get; init; }

    /// <summary>
    /// What the host the leg runs on gives it, whole (<see cref="Runs.PlacedLeg.LegEnvironment"/>): its environment beneath
    /// the test invocation's own (<see cref="LegEnvironment.Whole"/>), and what of it is still as configured, which a run
    /// given the commit hands the test runner through it, beneath the invocation's own environment, as it hands the
    /// invocation's own env (<see cref="LegEnvironment.HeldAsConfigured"/>, <see cref="TestInvocationResolver.CommandFor"/>).
    /// </summary>
    public LegEnvironment LegEnvironment { get; init; } = LegEnvironment.None;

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

    /// <summary>
    /// Where a leg tool's run of these tests in the tree reads the tree's <see cref="Repository.HarnessLayout.DirectoryName"/>
    /// from: the commit the tree's HEAD named as a leg tool's call began, before its check, as its copy in the run's own
    /// place holds it (<see cref="Runs.LegRunRequest.Committed"/>) - its
    /// runner, the directory it starts in and each word of its line read so (<see cref="Execution.LegPaths.Committed"/>);
    /// <see langword="null"/> where the tree's own files are read, and for a leg that works in a copy, which a sync gave
    /// the commit's files.
    /// </summary>
    public Repository.CommittedHarness? Committed { get; init; }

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
    /// (<see cref="AffectedTests.Units"/>), with those its listing holds of the names named for the item, each found as
    /// written - and not what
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
    /// The tests a call named to run on the leg, each as its own listing names it (<see cref="NamedTestsAsk"/>): the leg lists
    /// its tests on its own build and runs only the units that hold them - or, where its listing holds any name neither as a
    /// unit's nor as a test's, none of them, its line naming each (<see cref="AffectedTests.Asked"/>). Refused before the build
    /// where no one strategy serves its runner, or it cannot be given a choice of its tests. <see cref="Filters"/> is empty
    /// then, and no other ask is given. <see langword="null"/> where no test is named.
    /// </summary>
    public NamedTestsAsk? Tests { get; init; }

    /// <summary>
    /// Whether a call asked for the leg's listing (<see cref="LegListedUnit.Option"/>): the leg lists its tests on its own
    /// build by the one strategy that serves its runner, as its command runs them, runs none, and its line keeps each unit
    /// listed with the names its tests are listed by (<see cref="Execution.LegEntry.Listed"/>) - the names a call may give
    /// as <see cref="Tests"/>. Refused before the build where no one strategy serves its runner, or it cannot be given a
    /// choice of its tests, and beside anything that chooses among them or splits them.
    /// </summary>
    public bool ListTests { get; init; }

    /// <summary>
    /// What the run's work items kept on the leg, where a step runs them together (a <c>test</c> step's <c>filterFrom:
    /// items</c>): the units kept are found by their names in what its runner lists after its build, and run with those its
    /// listing holds of the names every leg is given, each found as written, all of them given as a shard of them is (<see cref="AffectedTests.Kept"/>)
    /// - never as its filter, which <see cref="Filters"/> is, empty then. Where it runs whole, its command runs as written.
    /// <see langword="null"/> where the leg runs what its filters, or an ask, choose.
    /// </summary>
    public AffectedTogether? Together { get; init; }

    /// <summary>
    /// Whether the leg's line keeps every test its reports named, whatever it came to and whatever chooses its tests - a
    /// work item's changes, units given by name, or none, the leg run whole (<see cref="Execution.LegEntry.Reported"/>): set
    /// by a work item's own run of its test step (<see cref="LegReported.Option"/> to a host), whose gate judges a test of
    /// what passed there by how the test itself came out, read by the readers its red is read by. A run under a filter given
    /// its runner as written keeps them whether or not this is set.
    /// </summary>
    public bool EachTest { get; init; }

    /// <summary>
    /// Whether what <see cref="Affected"/> chose keeps how a reported test is found in the leg's listing
    /// (<see cref="AffectedLeg.Found"/>), which holds the listing as long as the choice is held: set by the proof of the
    /// choice, which holds each for one arm; never by a run, which keeps every item's till it ends.
    /// </summary>
    public bool Finds { get; init; }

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
    /// run a different suite and report its result under the same leg's name. Each is one word with its option
    /// (<see cref="ToolCommandLine.Valued"/>). <c>--legs</c> and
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
        // would run tests nobody asked for under the leg's name. The host joins them as this machine would. Each is one
        // word with its option (ToolCommandLine), so a unit that begins with '-' is the unit there, never an option.
        foreach (var filter in filters)
        {
            remote.AddRange(ToolCommandLine.Valued("--filter", filter));
        }

        foreach (var exclude in excludes)
        {
            remote.AddRange(ToolCommandLine.Valued("--exclude", exclude));
        }

        foreach (var label in labels)
        {
            remote.AddRange(ToolCommandLine.Valued("--label", label));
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
            remote.AddRange(ToolCommandLine.Valued(ShardSplit.ShardsOption, split.Shards.ToString(CultureInfo.InvariantCulture)));

            if (split.Shard is { } shard)
            {
                remote.AddRange(ToolCommandLine.Valued(ShardSplit.ShardOption, shard.ToString(CultureInfo.InvariantCulture)));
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

    /// <summary>
    /// What a leg's runner is given to leave out as it runs inside the operating system's isolation (<see cref="PhaseIsolation"/>): the tests that start an isolation of
    /// their own, which the system makes none of there. Nothing where the leg runs in none. What of its tests they are is asked of its runner
    /// (<see cref="LeftToOwnIsolationAsync"/>).
    /// </summary>
    internal static IReadOnlyList<string> NotRunIsolated(ResolvedTestInvocation invocation) => PhaseIsolation.Current is null ? [] : invocation.OwnIsolation ?? [];

    /// <summary>The legs whose count was said to go unread (<see cref="Ctest.CountUnread"/>): said once a run, however often it runs a leg's tests, as a proof of the affected tests does.</summary>
    private readonly ConcurrentDictionary<string, byte> _countUnread = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public async Task<TestLegResult> RunAsync(
        HarnessConfig config,
        TestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        var (settings, invocation, cores, command, counter, paths, resultsIn, sharded, listed, unisolated, under) = Command(config, request, built: true);

        if (request.Build is not null && DotnetTest.IsNotHeld(invocation))
        {
            _output.Warn(CommandName, $"{request.Leg}: {DotnetTest.NotHeld}");
        }

        var records = new LegRecords(request.RunDirectory, request.Leg);
        var logFile = records.PhaseLog(request.PhaseName);

        // Whatever this phase starts writes its own results directory, and nothing else of the run's records; what an earlier phase started does not.
        using var writes = TestResults.Written(_fileSystem, records.Directory, paths.ResultsDirectory!);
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
        IReadOnlyDictionary<string, string?> environment = TestInvocationResolver.EnvironmentFor(request.LegEnvironment.Whole, command.Environment);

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

        // Whether what a call asked of the leg - the tests it named, or its listing - could not be done: the leg was asked and
        // ran none of what it was asked, which fails it, never a leg nobody chose.
        var undone = false;
        LegShards? unrun = null;
        IReadOnlyList<LegListedUnit>? listedUnits = null;
        TestListing? listing = null;

        // Whether its dotnet test gives each test application a folder of its own, asked once and only where several may write a
        // report the moment alone names on more cores than one; anywhere else they run one at a time.
        var laysOut = cores.Value > 1 && DotnetTest.KeepsReports(command, invocation, _fileSystem, working, applicationsStart, request.TreeRoot, applications, Variables(request.LegEnvironment.Whole), inShards)
            && await DotnetTest.LaysOutAsync(command, (asked, token) => sharding.AnswerAsync($"{request.PhaseName}.sdk", Starts, asked, "said which .NET SDK runs the leg's tests", token), cancellationToken).ConfigureAwait(false);
        Func<string, string?>? folder = laysOut ? DotnetTest.FromItsFolder : null;

        if ((request.Affected is not null || ByName(request) is { Whole: false }) && sharded is { } choosing)
        {
            (affected, chosen, unchosen, unrun) = await ChooseAsync(sharding, request, choosing, under, Sharded, own => listing = own, cancellationToken).ConfigureAwait(false);
        }
        else if (request.Again is { } rerun && sharded is { } listingAgain)
        {
            // Its red tests run again: listed on its own build by the strategy that serves its runner, each found in the
            // listing by the rule a test a report named is, and only the units that hold them run.
            (affected, chosen, unchosen, unrun) = await AgainAsync(sharding, request, rerun, listingAgain, Sharded, cancellationToken).ConfigureAwait(false);
        }
        else if (request.Tests is { } asked && sharded is { } listingNamed)
        {
            // The tests a call named: listed on its own build by the strategy that serves its runner, each name matched as it
            // is written against the listing, and only the units that hold them run.
            (affected, chosen, unchosen, unrun, undone) = await NamedAsync(sharding, request, asked, listingNamed, Sharded, cancellationToken).ConfigureAwait(false);
        }
        else if (request.ListTests && sharded is { } listingAll)
        {
            // Its listing, asked by a call: listed on its own build by the strategy that serves its runner, kept on its line,
            // and none of its tests run.
            (unchosen, listedUnits, undone) = await ListedAsync(sharding, request, listingAll, Sharded, cancellationToken).ConfigureAwait(false);
        }

        if (affected is not null)
        {
            _fileSystem.CreateDirectory(records.Directory);
            JsonStateFile.Write(_fileSystem, records.Affected, affected, cancellationToken);
            request.Chose(affected);
        }

        // Before any test runs, for what it lists is written where their results go.
        var leftIsolated = await LeftToOwnIsolationAsync(sharding, request, invocation, affected, listing ?? chosen?.Listed, listed, unisolated, Sharded, cancellationToken).ConfigureAwait(false);

        // The leg's tests whole, as written, in one process: where nothing chooses among them, and where a choice left them
        // whole and no shards were asked, or nothing serves their runner to deal them.
        var plain = sharded is null || (affected is { Whole: true } && (request.Split is null || chosen is null));

        inShards = !plain;

        if (plain)
        {
            command = DotnetTest.Started(command, invocation, _fileSystem, working, applicationsStart, request.TreeRoot, applications, Variables(request.LegEnvironment.Whole), HarnessExit.CommandFailed, laysOut ? cores.Value : null);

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
                Variables(request.LegEnvironment.Whole),
                Reads,
                HarnessExit.CommandFailed);

            if (writtenOver is not null)
            {
                _output.Warn(CommandName, $"{request.Leg}: {writtenOver}");
            }
        }

        // What the leg's tests print is read by, as they run and once they have.
        IReadOnlyList<IResultParser> Parsers() => PhaseParsers.ForTests(config, command.Program, invocation.Matchers);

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

            var startedWith = TestInvocationResolver.EnvironmentFor(request.LegEnvironment.Whole, starting.Environment);

            // Per process, before it starts: what the response files MSBuild will read hold now is what the witness judges after.
            witness?.Reading(starting.Arguments, working, startedWith);

            // What dotnet prints of the tests is read by line too, whatever the shell sets.
            var printing = ProgramTable.IsNamed(starting.Program, DotnetAdapter.ProgramName) ? DotnetAdapter.WithItsLines(startedWith) : startedWith;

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
                Environment = witness?.Saying(printing, [], atOnce) ?? printing,

                // What its tests write to stderr kept apart, for the strategy that reads how a run of them ended there.
                ErrorsApart = true,
                SuccessPattern = invocation.SuccessPattern,

                // By the runner the leg names, whatever starts a shard of its tests: as a red run's digest reads it.
                Reads = Parsers(),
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
            LaysOut = laysOut,
            Variables = Variables(request.LegEnvironment.Whole),
            Started = witness is null ? _ => null : witness.Applications,
            Results = paths.ResultsDirectory!,
            Root = records.Directory,
            Command = resultsIn,
            Cores = cores.Value,
            Asked = request.Again?.Asked,
            EachTest = request.EachTest,
            Filtered = Filtered(request).Count > 0,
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
            // Listed first where each test of it is asked of, so a name its listing gives is found by what its reports say, as in
            // a leg dealt to shards. One its runner cannot list is told by the names its reports give alone.
            if (request.EachTest && listing is null && TestShardStrategies.Serving(_strategies, listed()) is [_])
            {
                listing = (await OwnListingAsync(sharding, listed(), new ShardSplit(1), Sharded, "it has no listing to give", "to find each test its reports name", string.Empty, cancellationToken).ConfigureAwait(false))
                    .Match((_, own) => own, _ => (TestListing?)null);
            }

            // The run's own results directory, empty before the runner starts: whatever an earlier run of this phase left
            // there is gone, so a results file read after it is this run's.
            TestResults.MakeEmpty(_fileSystem, records.Directory, paths.ResultsDirectory!);

            // The tests whole hold one of their machine's process slots while their runner runs, as each shard holds its own.
            try
            {
                processes =
                [
                    new TestProcess(
                        await _phaseRunner
                            .RunAsync(
                                Starts(request.PhaseName, command) with
                                {
                                    ProcessSlot = token => request.AdmitUnit(UnitAdmission.HeavyProgram(request.PhaseName), token),
                                    Tests = new PhaseTests(LegTestsRun.Whole, ResultsRead),
                                },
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
        // A path no pattern reads is left out here unsaid, safely: the results' own reading leaves it out and says it
        // (DeclaredFiles.Unnamed), so these are the very files read, which is all the witness asks of.
        IReadOnlyList<string> ResultsRead()
        {
            IReadOnlyList<string> declared = [.. invocation.Results ?? [], .. shardReports is { } reports ? [$"**/{reports}"] : Array.Empty<string>()];

            return [.. DeclaredFiles.Find(_fileSystem, declared, paths, paths.ResultsDirectory!, paths.ResultsDirectory!, "test.results", folder).Files
                .Select(file => Path.GetFullPath(file, paths.ResultsDirectory!))];
        }

        if (leftThere is not null)
        {
            _output.Warn(CommandName, $"{request.Leg}: {leftThere}");
        }

        // Why a pass would prove nothing of the leg's tree - of a split leg as of any other: what MSBuild said of every
        // process of it, held to the leg's own args - of a split leg, as its records are held together: the listing and the
        // whole command each alone, and the shards together where every shard ran here.
        var refusedAtOnce = DotnetTest.Lost(Met(ReportsAtOnce.Refused), ReportsAtOnce.Refused);

        // Where dotnet test ended red before it came to any test project, it refused to run, and says why itself: said in the
        // place of what would be read into a run that never was.
        var refusedToRun = witness is not null && refusedAtOnce is null && split is null
            && processes is [{ Phase: { Stopped: PhaseStop.None, ExitCode: not 0 } ended }]
            && witness.NoneCameToRun(request.PhaseName)
                ? RefusedToRun(ended, Parsers(), new DigestTree(request.TreeRoot, working, _fileSystem, config.Worktrees.Root))
                : null;

        IReadOnlyList<string?> unproved =
        [
            request.Unproved,
            refusedToRun is not null ? refusedToRun
                : witness is null || notAdmitted is not null || unchosen is not null ? null
                : split is null
                    ? witness.Unproved(request.PhaseName, command.Arguments, environment)
                    : witness.Unproved(
                        request.PhaseName,
                        command.Arguments,
                        environment,
                        shards: [.. shards.SelectMany(shard => shard.Processes).Select(process => ShardedTests.PhaseOf(request.PhaseName, process.Results)).Distinct(StringComparer.Ordinal)],
                        everyShardRan: split.Shard is null),
            refusedAtOnce,
            overwritten,
            // Where they were judged to start before the run, held to where the run's own records say they started.
            witness is null ? null : DotnetTest.Unplaced(command.Arguments, invocation, _fileSystem, working, applicationsStart, witness.StartedElsewhere(working)),
        ];

        // A shard a bound stopped names the leg's verdict ahead of one that merely failed beside it.
        var stoppedFirst = parts.OrderBy(part => !part.Stopped).ToList();
        var tested = notAdmitted is { } unadmitted
            ? ReachedVerdict.Of(LegVerdict.NotAdmitted, unadmitted)
            : unchosen is { } none
            ? ReachedVerdict.Of(undone ? LegVerdict.Failed : LegVerdict.SkippedNotSelected, none)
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
            var parsers = Parsers();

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
                        records.Directory,
                        process.Results,
                        parsers,
                        into,
                        mask: null,
                        own: process.Report is { } report ? [report] : null,
                        folder: folder,
                        cancellationToken: cancellationToken),
                    process.Shard,
                    process.Phase == failing)),
                parsers,
                new DigestTree(request.TreeRoot, working, _fileSystem, config.Worktrees.Root));
        }

        // Every test the run reported red, by its name, however many, where its tests failed and that is its verdict - each
        // part's own reports in shards, read as each shard's were; in one process, the reports of each test its results name.
        // And of a run again, whatever it came to, how each red test it asked of came out, read from the same reports. And of
        // a run under a filter given its runner as written, whatever it came to, every test its reports named: what that
        // filter selected, known from its own run, for no listing says it (LegReported). And of a work item's own run, whatever
        // it came to and whatever it chose of its tests, every test its reports named, the skipped apart (TestRequest.EachTest):
        // how each test of what it ran came out, for a unit, or the leg whole, that passed says nothing of a test of it its run
        // skipped.
        var eachTest = (Filtered(request).Count > 0 || request.EachTest) && processes.Count > 0;
        var read = split is null && processes.Count > 0 && (reached.Verdict == LegVerdict.Failed || request.Again is not null || eachTest)
            ? await ReadReportsAsync(
                ResultsRead(),
                records.Directory,
                paths.ResultsDirectory!,
                working,
                request.Again?.Asked,
                TestShardStrategies.Serving(_strategies, listed()) is [var serving] ? serving : null,
                reached.Verdict == LegVerdict.Failed,
                request.EachTest,
                listing,
                Filtered(request).Count > 0,
                affected is not { Whole: false },
                (affected?.Units ?? []).Where(unit => unit.Only is not null).Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal),
                () => new RedRunEnded(processes[0].Phase.ProgramExit, processes[0].Phase.Output, command, Asked(listed()))
                {
                    Variables = Variables(request.LegEnvironment.Whole)(command),
                    Started = witness?.Applications(request.PhaseName),
                },
                cancellationToken).ConfigureAwait(false)
            : ((LegRed Red, IReadOnlyDictionary<string, string> Came, LegReported Reported)?)null;

        // The leg's tests for what its strategy says of how they ended: its runner asked, where it is, as each shard's is.
        SplitTests Asked(SplitTests tests)
            => TestShardStrategies.Serving(_strategies, tests) is [var strategy] ? sharding.Asking(Sharded(tests, strategy, new ShardSplit(1)), tests) : tests;

        // A leg that failed because what it was asked could not be done ran none of its tests, and names none red.
        var redTests = reached.Verdict != LegVerdict.Failed || undone ? null
            : split is null ? read?.Red ?? new LegRed([], LegRed.NoReport)
            : LegRed.Of(parts.Select(part => (part.Red, part.RedUnread, part.RedBeyond)));

        // A runner told to write a report that wrote none leaves which tests are red to what it printed: said with what stands there instead, never taken for
        // a runner that writes none.
        if (redTests is { Unknown: LegRed.NoReport } && processes.Count > 0 && refusedToRun is null && invocation.Results is { Count: > 0 } awaited && ResultsRead().Count == 0)
        {
            // A directory of it that cannot be listed - its runner's own, closed - takes nothing from the verdict: what can be is said.
            var unwritten = LegRed.Unwritten(awaited, paths.ResultsDirectory!, _fileSystem.KindOf(paths.ResultsDirectory!) == PathKind.Directory
                ? [.. _fileSystem.EnumerateReachableFiles(paths.ResultsDirectory!, (_, _) => { }).Select(file => PathContainment.Forward(Path.GetRelativePath(paths.ResultsDirectory!, file))).Order(StringComparer.Ordinal)] : null);
            redTests = redTests with { Unknown = unwritten };
            _output.Warn(CommandName, $"{request.Leg}: {unwritten}");
        }

        var came = split is null ? read?.Came ?? new Dictionary<string, string>() : AgainOutcomes.Together(parts.Select(part => part.Came));
        var againTests = request.Again is { } askedAgain ? LegAgainTest.Of(askedAgain, affected, came) : null;

        // Of tests named to run that ran, how each came out, as their reports say it: a name the listing does not hold, or one
        // its runner says it runs none of, ran nothing, which the choice says.
        var askedTests = request.Tests is { } namedTests && unchosen is null ? LegAgainTest.Of(namedTests.Tests.Distinct(StringComparer.Ordinal), affected, came) : null;

        // In shards, each shard's reports name what it ran of the units dealt from the listing under the filter, every one only
        // where each shard ran here and each reported, whole, what it was dealt and failed, if at all, by its red tests alone.
        // Every one only where each process ended on its own: one a bound stopped may have left tests unreported, whatever its
        // reports name, and that cause is said first, from the process's own result.
        var reportedTests = !eachTest ? null
            : split is null ? read?.Reported is { } once ? once with { Unknown = LegReported.Stopped(processes.Select(process => process.Phase)) ?? once.Unknown ?? LegReported.Unfinished(null, reached.Verdict) } : null
            : LegReported.Of(
                shards.SelectMany(shard => shard.Reported),
                split.Shard is { } alone ? $"only {LegShard.NameOf(alone, split.Asked)} of its shards ran here, the others' tests elsewhere"
                    : shards.Select(shard => LegReported.Stopped(shard.Processes.Select(process => process.Phase)) ?? shard.RedUnread ?? shard.RedBeyond?.Describe() ?? LegReported.Unfinished(LegShard.NameOf(shard.Fact.Index, shard.Fact.Count), shard.Reached.Verdict)).FirstOrDefault(why => why is not null))
                .With(request.EachTest ? NamesCame.Together([.. shards.Select(shard => shard.Names).OfType<NamesCame>()], Filtered(request).Count == 0 && split.Shard is null && affected is not { Whole: false }) : null);

        if (reportedTests is not null && Filtered(request).Count > 0)
        {
            reportedTests = reportedTests with { Filtered = true };
        }

        var testCount = CountOf(counter, counted);

        if (testCount is null
            && counted.Any(process => Ctest.LeavesCountUnread(command.Program, invocation.CountPattern, process.Phase.Output))
            && _countUnread.TryAdd(request.Leg, 0))
        {
            _output.Warn(CommandName, $"{request.Leg}: {Ctest.CountUnread}");
        }

        var entry = new LegEntry
        {
            Leg = request.Leg,
            Verdict = reached.Verdict,
            Detail = reached.Detail,
            Named = reached.Named,
            Lacks = reached.Lacks,
            Mend = reached.Mend,
            Duration = elapsed.Elapsed,
            CommandTime = took,
            Emulated = request.Emulated,
            TestCount = testCount,
            Shards = split,
            Affected = affected,
            KeptOnFailure = kept,
            Digest = digest,
            Red = redTests,
            Again = againTests,
            Asked = askedTests,
            Reported = reportedTests,
            NotRunIsolated = leftIsolated,
            Listed = listedUnits,

            // What the count belongs to, decided here with the invocation that made it: the report
            // compares it only with the other legs of the same project and test set.
            Project = request.Project?.Name,
            TestSet = invocation.TestSet,
            Phases = processes.Count == 0 ? [] : [new PhaseRecord(request.PhaseName, took, processes.Any(process => process.Phase.ClockStepped))],
            TimingNotes = [.. processes.SelectMany(process => TimingNotes(process.Phase))],
            // Read from each phase's timing record each time they are asked for, never gathered here.
            Timings = processes.SelectMany(process => process.Phase.Timings.Select(timing => new TimingMark(process.Phase.Phase, timing.Text, timing.Value))),
            LogTail = failing?.LastLines ?? [],
            LogTailEnds = failing?.LastLinesEnd,
            CutShort = failing is not null
                && (failing.CutShort || (failing.ProgramExit is not 0 && !LegRed.FailsWith(TestShardStrategies.Serving(_strategies, listed()) is [var runs] ? runs : null, failing.ProgramExit))),
            TailPhase = failing?.Phase,
        };

        var standing = failing ?? processes.FirstOrDefault()?.Phase;

        return new TestLegResult(reached, entry, standing?.LogFile ?? logFile, standing, comparison, contention, cores, command);
    }

    /// <summary>
    /// What the reports of a leg whose tests ran in one process say, from <paramref name="reports"/> - the files its results
    /// name, whole - each read for every test it names (<see cref="ResultFiles.ReadTests"/>), never through a link: every
    /// test one says red, by its name, its source named as its runner names it from where its tests start; and what each
    /// says of each red test a run again asks of, by the name it gives it (<see cref="AgainOutcomes.Tell"/>). A file that names no test - a compiler's
    /// log beside the tests' report - is none of them; one that names tests and could not be read whole says which tests are
    /// red is not known whole, as one that names a failure by no test its runner can be given does, while one the harness
    /// could not read is raised by the one rule of every reader of a leg's reports (<see cref="ShardReports.Unread"/>); where none names a
    /// test, the leg's tests write no report the harness reads, and which are red is not known (<see cref="LegRed.NoReport"/>);
    /// and where the run failed though those read whole name no red test, its failure is none of theirs, and what failed is
    /// not known (<see cref="LegRed.Unexplained"/>); where it failed and they name red tests, whether its runner says its failure
    /// is theirs alone, by how it ended (<see cref="LegRed.BeyondOfAsync"/>). And every test they named, each once, by its name
    /// (<see cref="LegReported"/>): every one its run ran, unless they are not known whole, its run may have failed beyond
    /// them, or they name another number than its runner said it collected - the one reader of which tests one process's
    /// run covers.
    /// </summary>
    /// <param name="reports">The files its results name, whole.</param>
    /// <param name="root">The leg's records, which each report is read from down, through no link.</param>
    /// <param name="results">The leg's results directory, which none is read through a link below.</param>
    /// <param name="start">Where the leg's tests start, which the source file of a red test a report names is named from.</param>
    /// <param name="asked">The red tests a run again asks of (<see cref="AgainAsk.Asked"/>); <see langword="null"/> where none.</param>
    /// <param name="strategy">
    /// The one strategy that serves the leg's runner, which says of a report's red words which are failures named by no test
    /// it can be given (<see cref="LegRed.Unnamed"/>): those are no red test, and leave which are red not known whole.
    /// <see langword="null"/> where none does.
    /// </param>
    /// <param name="failed">Whether the run failed.</param>
    /// <param name="eachName">Whether how each name its runner lists a test by came out is kept (<see cref="LegReported.Listed"/>).</param>
    /// <param name="listing">What its runner listed of it before it ran; <see langword="null"/> where nothing did.</param>
    /// <param name="filtered">Whether it ran under a filter given as written.</param>
    /// <param name="whole">Whether nothing chose among its tests.</param>
    /// <param name="inPart">The units chosen that ran in part, by name.</param>
    /// <param name="ended">
    /// How its one process ended, and what it was started as, which tests it was dealt not listed: whether its reports hold an
    /// outcome of each test it was to run is told by how many tests they name, each once by its name, beside as many as the
    /// strategy reads that its runner said it collected (<see cref="RedRunEnded.Reported"/>).
    /// </param>
    /// <param name="cancellationToken">Cancels what the strategy reads of the run.</param>
    private async Task<(LegRed Red, IReadOnlyDictionary<string, string> Came, LegReported Reported)> ReadReportsAsync(
        IReadOnlyList<string> reports,
        string root,
        string results,
        string start,
        AskedTests? asked,
        ITestShardStrategy? strategy,
        bool failed,
        bool eachName,
        TestListing? listing,
        bool filtered,
        bool whole,
        IReadOnlySet<string> inPart,
        Func<RedRunEnded> ended,
        CancellationToken cancellationToken)
    {
        var red = new List<LegRedTest>();
        var listed = eachName && strategy is not null ? new NamesCame(strategy, listing is null ? null : ShardedTests.UnitsOf(listing), filtered, inPart) : null;
        var came = new Dictionary<string, string>(StringComparer.Ordinal);
        var sources = new SourceFiles(_fileSystem, start);
        var named = false;
        var reported = new List<KeyValuePair<string, bool>>();
        string? unknown = null;
        string? unnamedFirst = null;

        foreach (var report in reports)
        {
            var names = false;
            string? problem;

            try
            {
                problem = ResultFiles.ReadTests(
                    () => UnfollowedFiles.OpenRead(_fileSystem, root, report),
                    told =>
                    {
                        names = true;

                        // Its source file named from where the leg's tests start, as a listing names the unit that holds it, so
                        // its name is one wherever its tree is, and a run again finds it there (AffectedTests.Again).
                        var test = told.Source is { } source ? told with { Source = sources.Name(source) } : told;

                        // Each test by its name, with whether this case of it ran, however many cases its report holds of
                        // it - one failed and torn down red is two - kept once (LegReported.Of).
                        if (!test.Loaded)
                        {
                            reported.Add(new(test.Full, test.Ran || test.Red));
                        }

                        // A run again's red tests are told by the name the report gives each (AgainAsk.Asked).
                        AgainOutcomes.Tell(came, asked, test);
                        listed?.Tell(test);

                        if (!test.Red)
                        {
                            return;
                        }

                        if (LegRed.Unnamed(test, strategy) is { } unnamed)
                        {
                            unnamedFirst ??= unnamed;
                        }
                        else
                        {
                            red.Add(LegRedTest.Of(test));
                        }
                    });
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw ShardReports.Unread(ex, report);
            }
            catch (NotSupportedException ex)
            {
                problem = ex.Message.TrimEnd('.');
                names = true;
            }

            named |= names;

            if (names && problem is not null)
            {
                unknown ??= $"its report '{PathContainment.Forward(Path.GetRelativePath(results, report))}' could not be read whole: {problem}";
            }
        }

        var reportedOnce = LegReported.Of(reported, null).With(listed is null ? null : NamesCame.Together([listed], whole && !filtered));
        var beyond = await LegRed.BeyondOfAsync(null, failed, red.Count > 0, strategy, Ended, cancellationToken).ConfigureAwait(false);
        var redUnknown = named ? unknown ?? unnamedFirst ?? LegRed.Unexplained(null, failed, red.Count > 0) : null;

        // Each test they named is one its run ran: every one it was to run where they were read whole, its failure, if any,
        // is their red tests' alone, and they name as many as its runner said it collected.
        return (
            new LegRed(red, named ? redUnknown : LegRed.NoReport) { Beyond = beyond },
            came,
            reportedOnce with { Unknown = !named ? LegReported.NoReport : redUnknown ?? beyond?.Describe() ?? LegReported.Uncollected(reportedOnce.Tests.Count, strategy?.Collected(ended().Output)) });

        // How it ended, its reports holding an outcome of each test it was to run where they name as many as its runner said
        // it collected.
        RedRunEnded Ended()
        {
            var run = ended();

            return run with { Reports = () => reports, Reported = strategy?.Collected(run.Output) is { } collected ? collected == reportedOnce.Tests.Count : null };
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

        if (request.Tests is { } named)
        {
            Refuse(request, named);
        }

        if (request.ListTests)
        {
            RefuseBesideAListing(request);
        }

        // A leg given a work item's ask, what the run's work items kept on it, or red tests to run again, is refused nothing
        // where no one strategy serves it: it runs whole, saying so. A leg given tests by name is refused where none does, or
        // its runner cannot be given a choice: it takes no named tests, and runs whole only where none is named.
        if (Command(config, request, built: false).Sharded is not { } tests)
        {
            return;
        }

        if (request.Tests is not null)
        {
            if (Unnamable(tests) is { } why)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"Leg '{request.Leg}' is given tests to run by name ({NamedTestsAsk.Option}), so nothing was run: {why}; it takes no tests by name, and runs whole where none is named.");
            }
        }
        else if (request.ListTests)
        {
            if (Unnamable(tests) is { } why)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"Leg '{request.Leg}' is asked to list its tests ({LegListedUnit.Option}), so nothing was run: {why}; it has no listing to give, takes no tests by name, and runs whole.");
            }
        }
        else if (request.Affected is null && request.Again is null && request.Together is not { Whole: false })
        {
            _ = ShardedTests.StrategyFor(_strategies, request.Leg, tests, request.Split!);
        }
    }

    /// <summary>
    /// Why the tests <paramref name="tests"/> - a leg's, as a strategy reads them - cannot be run by name
    /// (<see cref="NamedTestsAsk"/>): no one strategy of this build serves their runner, so nothing lists them to find a name
    /// in, or the one that does cannot give its runner a choice of them; <see langword="null"/> where they can. The one rule of
    /// it, before the build and after it alike.
    /// </summary>
    private string? Unnamable(SplitTests tests)
    {
        var serving = TestShardStrategies.Serving(_strategies, tests);
        var runner = tests.Invocation.Runner;

        return serving is not [var strategy]
            ? serving.Count == 0
                ? $"no shard strategy of this build lists what '{runner}' runs, so nothing finds a test by its name"
                : $"what it is given says that '{runner}' is each of {string.Join(", ", serving.Select(each => each.Runner).Order(StringComparer.Ordinal))}, so nothing finds a test by its name"
            : strategy.Problem(tests) is { } problem ? $"{strategy.Runner} cannot be given a choice of its tests: {problem}"
            : null;
    }

    /// <summary>
    /// Refuses, before the build, what cannot be asked beside a leg's listing (<see cref="TestRequest.ListTests"/>), which
    /// runs none of its tests: a filter, a work item's ask, red tests to run again, tests named, what the run's work items
    /// kept, and shards - each of which chooses among them or splits them.
    /// </summary>
    private static void RefuseBesideAListing(TestRequest request)
    {
        var beside = request.Filters.Count > 0 ? "--filter"
            : request.Affected is not null ? AffectedAsk.Option
            : request.Again is not null ? AgainAsk.Option
            : request.Tests is not null ? NamedTestsAsk.Option
            : request.Together is not null ? AffectedTogether.Option
            : request.Split is not null ? ShardSplit.ShardsOption
            : null;

        if (beside is not null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is asked to list its tests ({LegListedUnit.Option}) and {beside} beside it, so nothing was run: "
                + "a listing runs none of its tests, and nothing chooses among them or splits them. Give one or the other.");
        }
    }

    /// <summary>
    /// Refuses, before the build, what cannot run beside tests named: a filter, for the tests are named; a work item's ask,
    /// red tests run again or what the run's work items kept, each of which chooses otherwise; a proof of shards, which holds
    /// them to the whole command; and an ask this build cannot read.
    /// </summary>
    private static void Refuse(TestRequest request, NamedTestsAsk named)
    {
        var beside = request.Filters.Count > 0 ? "--filter"
            : request.Affected is not null ? AffectedAsk.Option
            : request.Again is not null ? AgainAsk.Option
            : request.Together is not null ? AffectedTogether.Option
            : request.Split is { Proves: true } ? ShardSplit.ProveOption
            : null;

        if (beside is not null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"Leg '{request.Leg}' is given tests to run by name ({NamedTestsAsk.Option}) and {beside} beside them, so nothing was run: "
                + "the leg runs the units that hold the tests named, and nothing else chooses among them. Give one or the other.");
        }

        if (named.Problem() is { } wrong)
        {
            throw new HarnessException(HarnessExit.UsageError, $"Leg '{request.Leg}' is given tests to run by name this build cannot read, so nothing was run: {wrong}.");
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
            TestResults.MakeEmpty(_fileSystem, leg.Root, leg.Results);

            var listing = await sharding.ListAsync(leg, tests, "to find the red tests it runs again", cancellationToken).ConfigureAwait(false);
            var affected = AffectedTests.Again(request.Leg, again, strategy, listing);
            var names = affected.Names.ToHashSet(StringComparer.Ordinal);
            IReadOnlyList<TestUnit> units = [.. listing.Units.Where(unit => names.Contains(unit.Name))];
            var running = leg with { Listed = listing, Chosen = units };

            return units.Count == 0
                ? (affected, null, "no unit it lists holds a red test it was asked to run again", null)
                : units.All(unit => unit.RunsNone)
                    ? (affected, null, "its runner says it runs none of the red tests it was asked to run again: each is skipped or disabled, or runs only where that is asked for", null)
                    : ShardedTests.HoldsNone(running, "that hold the red tests it was asked to run again") is { } none
                        ? (affected, null, none, ShardedTests.Unrun(running))
                        : (affected, running, null, null);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return (AffectedTests.AgainWhole(request.Leg, $"{strategy.Runner} could not list its tests to find the red tests it runs again: {refused.Message}"), null, null, null);
        }
    }

    /// <summary>
    /// What a run of the tests <paramref name="asked"/> names runs of the leg (<see cref="AffectedTests.Asked"/>), by the one
    /// strategy that serves its runner, on the leg's own build: listed once, as its command runs its tests, each name matched
    /// as it is written against the listing's units and their tests, and only the units that hold them given to the runner,
    /// the run asking how each name came out (<see cref="AskedTests.Listed"/>), as its reports say it. None of the leg's tests
    /// runs, and the leg fails - it was asked, and could not do what it was asked - where its listing holds a name neither as
    /// a unit's nor as a test's, or one whose tests its runner says it runs none of - each such name said, as a measure call
    /// says it - where it could not list them, or where no strategy serves its runner now, as <see cref="Check"/> refused
    /// before the build: never whole, for what was asked is those tests alone, and never skipped as a leg nobody chose. Answers
    /// as <see cref="ChooseAsync"/> does, and whether the leg's asking could not be done (<c>Undone</c>); one shard of a split
    /// that holds none of the units that hold them runs none of its tests, as any shard holding none of what was chosen.
    /// </summary>
    private async Task<(AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun, bool Undone)> NamedAsync(
        ShardedTests sharding,
        TestRequest request,
        NamedTestsAsk asked,
        SplitTests tests,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        CancellationToken cancellationToken)
    {
        var own = await OwnListingAsync(sharding, tests, request.Split ?? new ShardSplit(1), sharded, "it takes no tests by name", "to find the tests it was asked to run", " to find those it was asked to run", cancellationToken).ConfigureAwait(false);

        return own.Match<(AffectedLeg, ShardedLeg?, string?, LegShards?, bool)>(
            (leg, listing) =>
            {
                var affected = AffectedTests.Asked(request.Leg, asked, leg.Strategy, listing);

                if (affected.NamedRanNone)
                {
                    return (affected, null, affected.Describe(), null, true);
                }

                var running = leg with { Listed = listing, Chosen = AffectedTests.Dealt(affected, listing), Asked = AskedTests.Listed(leg.Strategy, listing, asked.Tests) };

                return ShardedTests.HoldsNone(running, "that hold the tests it was asked to run") is { } held
                    ? (affected, null, held, ShardedTests.Unrun(running), false)
                    : (affected, running, null, null, false);
            },
            why => (new AffectedLeg(request.Leg, 0, [], [], false) { Asked = true }, null, why, null, true));
    }

    /// <summary>
    /// The leg's listing, as a call asked for it (<see cref="TestRequest.ListTests"/>): by the one strategy that serves its
    /// runner, on the leg's own build, listed once as its command runs its tests, each unit with the names its tests are
    /// listed by (<see cref="LegListedUnit.Of"/>). None of its tests runs, whatever it lists: answers why, for the leg's
    /// line, and the listing - none where no one strategy serves its runner now, it cannot be given a choice, as
    /// <see cref="Check"/> refused before the build, or it could not list them, each of which fails the leg, for it was asked
    /// and could not do what it was asked (<c>Undone</c>); a listing given is the leg's answer, which fails nothing.
    /// </summary>
    private async Task<(string Unchosen, IReadOnlyList<LegListedUnit>? Listed, bool Undone)> ListedAsync(
        ShardedTests sharding,
        TestRequest request,
        SplitTests tests,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        CancellationToken cancellationToken)
    {
        var own = await OwnListingAsync(sharding, tests, new ShardSplit(1), sharded, "it has no listing to give", "to give a call its listing", string.Empty, cancellationToken).ConfigureAwait(false);

        return own.Match<(string, IReadOnlyList<LegListedUnit>?, bool)>(
            (_, listing) => ($"it was asked for its listing, and ran none of its tests: its runner lists {ReportText.Counted(listing.Units.Count, "unit")}", LegListedUnit.Of(listing), false),
            why => (why, null, true));
    }

    /// <summary>
    /// The leg listed once on its own build, as its command runs its tests, by the one strategy that serves its runner -
    /// the one way the tests a call named and a call's listing are found: the leg as it is dealt
    /// (<paramref name="split"/>), and its listing; or why there is none, which fails a leg so asked, for it could not do
    /// what it was asked: no one strategy serves its runner now, or it cannot be given a choice (<see cref="Unnamable"/>),
    /// said with what it then <paramref name="cannot"/> do, or it could not list its tests, said with what it listed them
    /// for (<paramref name="unlisted"/>) and the listing's own words.
    /// </summary>
    /// <param name="sharding">Lists the leg.</param>
    /// <param name="tests">The leg's tests, as its command runs them.</param>
    /// <param name="split">How the leg is dealt.</param>
    /// <param name="sharded">Makes the leg as its strategy deals it.</param>
    /// <param name="cannot">What a leg that takes no tests by name cannot do: <c>it has no listing to give</c>.</param>
    /// <param name="listedFor">Why it is listed, as its listing's log says: <c>to give a call its listing</c>.</param>
    /// <param name="unlisted">What its listing was for, after "could not list its tests", where it failed; empty for nothing more.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    private async Task<OwnListing> OwnListingAsync(
        ShardedTests sharding,
        SplitTests tests,
        ShardSplit split,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        string cannot,
        string listedFor,
        string unlisted,
        CancellationToken cancellationToken)
    {
        if (Unnamable(tests) is { } why)
        {
            return OwnListing.Unlisted($"{why}: {cannot}");
        }

        var leg = sharded(tests, TestShardStrategies.Serving(_strategies, tests)[0], split);

        try
        {
            // Every listing below the phase's directory, made empty first, so nothing an earlier run left is read as this one's.
            TestResults.MakeEmpty(_fileSystem, leg.Root, leg.Results);

            return OwnListing.Of(leg, await sharding.ListAsync(leg, tests, listedFor, cancellationToken).ConfigureAwait(false));
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return OwnListing.Unlisted($"{leg.Strategy.Runner} could not list its tests{unlisted}: {refused.Message}");
        }
    }

    /// <summary>
    /// The tests <paramref name="request"/>'s leg does not run for the isolation it runs inside (<see cref="NotRunIsolated"/>), by the names its runner lists them by: those it
    /// lists where it is given nothing to leave out for it, and not as its command runs. Of a leg run whole, each; of one that runs a choice of its tests, those the choice
    /// would have run - what the changes reach, and what is named - for no other is owed by it. None where the settings name no test the leg has. A unit left out
    /// whole is named once, by its own name. Where its tests cannot be listed, what the settings name is said instead, as they name it.
    /// </summary>
    /// <param name="sharding">Lists the leg.</param>
    /// <param name="request">The leg.</param>
    /// <param name="invocation">Its tests' settings.</param>
    /// <param name="affected">What is chosen of its tests; null where nothing chooses.</param>
    /// <param name="within">Its listing as its command runs them, where the choice made one.</param>
    /// <param name="listed">Its tests as its command runs them.</param>
    /// <param name="unisolated">Its tests given nothing to leave out for the isolation.</param>
    /// <param name="sharded">Makes the leg as its strategy deals it.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    private async Task<IReadOnlyList<string>> LeftToOwnIsolationAsync(
        ShardedTests sharding,
        TestRequest request,
        ResolvedTestInvocation invocation,
        AffectedLeg? affected,
        TestListing? within,
        Func<SplitTests> listed,
        Func<SplitTests> unisolated,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        CancellationToken cancellationToken)
    {
        // A listing asked for runs nothing, a run again asks of tests that ran, and a choice of nothing leaves nothing out.
        if (NotRunIsolated(invocation) is not { Count: > 0 } named || request.ListTests || request.Again is not null || affected is { ReachedNothing: true })
        {
            return [];
        }

        IReadOnlyList<string> Untold(string why) => [.. named.Select(name => $"what ownIsolation names '{name}' ({why})")];

        var whole = unisolated();

        if (TestShardStrategies.Serving(_strategies, whole) is not [var strategy] || Unnamable(whole) is not null)
        {
            return Untold("its runner's tests cannot be listed");
        }

        TestListing every;

        try
        {
            var leg = sharded(whole, strategy, request.Split ?? new ShardSplit(1));

            async Task<TestListing> ListAsync(SplitTests tests)
            {
                // Its own directory alone: what a choice listed before stays for the shards that run it.
                TestResults.MakeEmpty(_fileSystem, leg.Root, tests.Results);
                return await sharding.ListAsync(leg, tests, "to name those its isolation keeps from running", cancellationToken).ConfigureAwait(false);
            }

            every = await ListAsync(whole).ConfigureAwait(false);
            within ??= await ListAsync(listed()).ConfigureAwait(false);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
        {
            return Untold($"{strategy.Runner} could not list its tests: {refused.Message}");
        }

        var runs = within.Units.SelectMany(unit => unit.Tests.Select(test => (unit.Name, test.Name)).Append((unit.Name, string.Empty))).ToHashSet();
        var left = new List<(TestUnit Unit, IReadOnlyList<string> Tests)>();

        foreach (var unit in every.Units)
        {
            Work.Step();

            if (!runs.Contains((unit.Name, string.Empty)))
            {
                left.Add((unit, [unit.Name]));
            }
            else if (unit.Tests.Select(test => test.Name).Distinct(StringComparer.Ordinal).Where(test => !runs.Contains((unit.Name, test))).ToList() is { Count: > 0 } some)
            {
                left.Add((unit, some));
            }
        }

        if (affected is { Whole: false })
        {
            // By what chose: the changes' tests as the strategy finds each in the listing, and each name given, a unit's or a test's.
            var reached = (request.Affected?.Answer.Tests ?? []).SelectMany(reach => strategy.Holding(every, reach.Test)).ToHashSet<TestUnit>(ReferenceEqualityComparer.Instance);
            var given = (request.Affected?.Named.Select(one => one.Unit) ?? [])
                .Concat(request.Tests?.Tests ?? [])
                .Concat(ByName(request) is { } kept ? [.. kept.Units, .. kept.Named] : [])
                .ToHashSet(StringComparer.Ordinal);

            left = [.. left
                .Select(each => (each.Unit, Tests: reached.Contains(each.Unit) || given.Contains(each.Unit.Name)
                    ? each.Tests
                    : [.. each.Unit.Tests.Select(test => test.Name).Where(test => given.Contains(test) && !runs.Contains((each.Unit.Name, test))).Distinct(StringComparer.Ordinal)]))
                .Where(each => each.Tests.Count > 0)];
        }

        return [.. left.SelectMany(each => each.Tests).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What a leg's own listing came to (<see cref="OwnListingAsync"/>): its listing, with the leg it was listed for, or why it
    /// has none - one or the other, never both and never neither, each read only where it is.
    /// </summary>
    private abstract class OwnListing
    {
        private OwnListing()
        {
        }

        /// <summary>The leg's listing, with the leg it was listed for.</summary>
        public static OwnListing Of(ShardedLeg leg, TestListing listing) => new Listed(leg, listing);

        /// <summary>Why the leg has no listing.</summary>
        public static OwnListing Unlisted(string why) => new Refused(why);

        /// <summary>What <paramref name="listed"/> makes of the listing, or <paramref name="unlisted"/> of why there is none.</summary>
        public abstract T Match<T>(Func<ShardedLeg, TestListing, T> listed, Func<string, T> unlisted);

        private sealed class Listed(ShardedLeg leg, TestListing listing) : OwnListing
        {
            public override T Match<T>(Func<ShardedLeg, TestListing, T> listed, Func<string, T> unlisted) => listed(leg, listing);
        }

        private sealed class Refused(string why) : OwnListing
        {
            public override T Match<T>(Func<ShardedLeg, TestListing, T> listed, Func<string, T> unlisted) => unlisted(why);
        }
    }

    /// <summary>
    /// What the request's work item's ask chooses of the leg's tests (<see cref="AffectedTests.Units"/>), or what of them
    /// the run's work items kept on it (<see cref="AffectedTests.Kept"/>) - or the run that found it red chose, where its one
    /// red test is the leg itself and it runs again so (<see cref="AgainAsk.Ran"/>), which is never run whole: where it
    /// cannot be chosen so, none of the leg's tests runs, saying why - by the one strategy that serves its runner, on the
    /// leg's own build: listed once, as its command runs them - its excludes, its labels and a host's own left out - so what
    /// the choice is matched against, judged by and given is what runs; and the units named for the item, or given every
    /// leg, are found in that listing as they are written (<see cref="AffectedTests.Units"/>), never given to the runner as
    /// its filter or read as a pattern - an agent's text. Filters as a person wrote them in the flow configuration
    /// (<see cref="AffectedAsk.Filters"/>, <see cref="AffectedTogether.Filters"/>) are given to the runner as written, in a
    /// listing of their own (<paramref name="under"/>), and every unit it lists under them is chosen too, one it lists only
    /// under them joined to the leg's listing (<see cref="TestListing.Joined"/>) - read by the runner, never here. What is
    /// chosen runs as a shard of it is given
    /// (<see cref="ITestShardStrategy.Give"/>), never as the runner's filter. An ask that selects nothing at all
    /// (<see cref="AffectedAsk.SelectsNothingOf"/>) lists nothing and runs none of them (<see cref="AffectedTests.Nothing"/>).
    /// Where the ask alone leaves the leg whole (<see cref="AffectedTests.WholeBy"/>) nothing is listed to choose: the leg
    /// is listed only where units are named for the item, to find each in what its whole run runs.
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
        SplitTests? under,
        Func<SplitTests, ITestShardStrategy, ShardSplit, ShardedLeg> sharded,
        Action<TestListing> asListed,
        CancellationToken cancellationToken)
    {
        var ask = request.Affected;
        var kept = ask is null ? ByName(request)! : null;

        // The names a test step's own filter read, an agent's, rather than what the run's work items kept (AffectedTogether.Given).
        var given = kept is { Step: true };

        // What the run that found the leg red chose of it, run again so (AgainAsk.Ran): never run whole, for a red that run
        // found is not told by tests it did not run - where it cannot be chosen so, none of the leg's tests runs, saying why.
        var asRan = ask is null && request.Again is not null;

        var serving = TestShardStrategies.Serving(_strategies, tests);

        // The leg is a program of its build's, which says what of it the changes make otherwise.
        var asksItsBuild = tests.Changed is not null && AffectedRunners.AsksItsBuild(request.Project?.Type, serving);

        // Nothing selected, nothing runs: the one owner of it beneath every caller with an ask.
        if (ask is not null && !asksItsBuild && ask.SelectsNothingOf(serving))
        {
            return (AffectedTests.Nothing(request.Leg, ask), null, AffectedAsk.SelectsNone, null);
        }

        var runner = tests.Invocation.Runner;
        var words = ChoiceWords.Of(asRan, given, ask is null);

        // Whole, saying why - or, for what the run that found it red chose, none of it run, saying why.
        (AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun) Unserved(string why)
            => ask is null ? Whole(AffectedTests.Unserved(request.Leg, kept!, why, asRan)) : (AffectedTests.Unserved(request.Leg, ask, why), null, null, null);

        (AffectedLeg Affected, ShardedLeg? Chosen, string? Unchosen, LegShards? Unrun) Whole(AffectedLeg affected)
            => (affected, null, asRan ? $"the units the run that found it red chose cannot be chosen so now, and it is never run whole for them: {affected.WholeBecause}" : null, null);

        if (serving is not [var strategy])
        {
            return Unserved(serving.Count == 0
                ? $"no shard strategy of this build lists what '{runner}' runs, so nothing says {words.Which}"
                : $"what it is given says that '{runner}' is each of {string.Join(", ", serving.Select(each => each.Runner).Order(StringComparer.Ordinal))}, so nothing says {words.Which}");
        }

        if (strategy.Problem(tests) is { } problem)
        {
            return Unserved($"{strategy.Runner} cannot be given a choice of its tests: {problem}");
        }

        var leg = sharded(tests, strategy, request.Split ?? new ShardSplit(1));

        // What the leg's command has its runner collect by that the graph does not read, as the strategy read it: what the run's
        // work items kept was chosen by the same command, with what it collects so.
        IReadOnlyList<string> collectsBy = ask is null ? [] : strategy.CollectsBy(tests);
        var whole = ask is not null && AffectedTests.WholeBy(ask) is not null;

        try
        {
            // Every listing below the phase's directory, made empty first, so nothing an earlier run left is read as this one's.
            TestResults.MakeEmpty(_fileSystem, leg.Root, leg.Results);

            // A leg the ask leaves whole is listed only to be dealt to the shards asked for, as a leg given no ask is, and where
            // units are named for the item, to find each in what its whole run runs, so one it holds nowhere is said
            // (AffectedTests.Units): one listing at most, and the names are never given to its runner.
            var listing = !whole ? await sharding.ListAsync(leg, tests, words.ListedFor, cancellationToken).ConfigureAwait(false)
                : request.Split is not null ? await sharding.ListAsync(leg, tests, "to deal them to its shards", cancellationToken).ConfigureAwait(false)
                : ask!.Named.Count > 0 ? await sharding.ListAsync(leg, tests, "to find the units named for its work item in what its whole run runs", cancellationToken).ConfigureAwait(false)
                : null;

            // What its runner lists under the filters as a person wrote them, listed by the runner under them as written - never
            // read here - where it chooses: each unit of it chosen, one it lists only so joined to what it chooses among. A leg
            // the ask leaves whole runs every test its command runs, and is listed no more.
            IReadOnlyList<string>? filtered = null;

            if (under is not null && !whole)
            {
                var written = await sharding.ListAsync(leg, under, "to find the units its filter as a person wrote it selects", cancellationToken).ConfigureAwait(false);
                listing = listing!.Joined(written);
                filtered = [.. written.Units.Select(unit => unit.Name).Distinct(StringComparer.Ordinal)];
            }

            if (asksItsBuild && !whole)
            {
                listing = await CtestShards.OfItsBuildAsync(tests, listing!, cancellationToken).ConfigureAwait(false);
            }

            var narrowed = request.Excludes.Count > 0 || request.Labels.Count > 0 || (request.InCopy && tests.Invocation.RemoteExcludes is { Count: > 0 }) || NotRunIsolated(tests.Invocation).Count > 0;
            var affected = ask is null
                ? AffectedTests.Kept(request.Leg, kept!, strategy, listing!, asRan, filtered)
                : AffectedTests.Units(request.Leg, ask, strategy, listing, narrowed, collectsBy, filtered) with
                {
                    Found = listing is null || !request.Finds ? null : ShardedTests.FoundIn(listing, strategy, new SourceFiles(tests.Files, tests.Start)),
                };

            if (affected.Whole)
            {
                // Run in one process, its reports are held to this listing, never to another.
                if (listing is not null)
                {
                    asListed(listing);
                }

                // Where its shards were asked for, every unit its command chooses is dealt to them.
                return asRan ? Whole(affected) : (affected, request.Split is null ? null : leg with { Listed = listing }, null, null);
            }

            var units = AffectedTests.Dealt(affected, listing!);
            var running = leg with { Listed = listing, Chosen = units };

            return units.Count == 0
                ? (affected, null, AffectedTests.UntoldOf(affected) is { } untold ? $"{words.NoneListed}: {untold}" : words.NoneListed, null)
                : units.All(unit => unit.RunsNone)
                    ? (affected, null, $"its runner says it runs none of the tests {words.Those}: each is skipped or disabled, or runs only where that is asked for", null)
                    : ShardedTests.HoldsNone(running, words.Chose) is { } none
                        ? (affected, null, none, ShardedTests.Unrun(running))
                        : (affected, running, null, null);
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused))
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
    /// The words a choice of a leg's tests is told in (<see cref="ChooseAsync"/>), one set for each kind of choice, chosen
    /// once: what the run that found it red chose, run again so (<see cref="AgainAsk.Ran"/>); the names a test step's own
    /// filter gave (<see cref="AffectedTogether.Given"/>); what the run's work items kept on it; and what its work item's
    /// changes reach.
    /// </summary>
    /// <param name="Which">What nothing says where no one strategy serves its runner: <c>which of its tests the changes reach</c>.</param>
    /// <param name="ListedFor">Why it is listed, as its listing's log says: <c>to choose those the changes reach</c>.</param>
    /// <param name="Those">The tests chosen, after "the tests": <c>chosen for the changes</c>.</param>
    /// <param name="NoneListed">Why none of its tests runs, where its runner lists none of what was chosen.</param>
    /// <param name="Chose">What chose the units, after them, where the one shard asked for holds none: <c>the changes chose</c>.</param>
    private sealed record ChoiceWords(string Which, string ListedFor, string Those, string NoneListed, string Chose)
    {
        /// <summary>The words of the kind of choice the flags say.</summary>
        /// <param name="asRan">Whether it is what the run that found the leg red chose, run again so.</param>
        /// <param name="given">Whether it is the names a test step's own filter gave.</param>
        /// <param name="kept">Whether it is what the run's work items kept on it, or one of the two above, rather than an item's changes.</param>
        public static ChoiceWords Of(bool asRan, bool given, bool kept)
            => asRan ? new(
                "which of its tests are the units the run that found it red chose",
                "to find the units the run that found it red chose",
                "the run that found it red chose",
                "its runner lists none of the units the run that found it red chose now, nor any named for its work item",
                "the run that found it red chose")
            : given ? new(
                "which of its tests are the names its step gave",
                "to find the names its step gave",
                "its step gave",
                "its runner lists none of the names its step gave",
                "its step gave")
            : kept ? new(
                "which of its tests are the units the run's work items kept",
                "to find the units the run's work items kept on it",
                "the run's work items kept on it",
                "its runner lists none of the units the run's work items kept on it now, nor any of the names every leg is given",
                "the run's work items kept on it")
            : new(
                "which of its tests the changes reach",
                "to choose those the changes reach",
                "chosen for the changes",
                "none of its tests is chosen for the changes",
                "the changes chose");
    }

    /// <summary>
    /// The filters as a person wrote them in the flow configuration <paramref name="request"/>'s leg is listed under where it
    /// chooses, given its runner as written: its work item's ask's (<see cref="AffectedAsk.Filters"/>), else those given
    /// beside the units it runs by name (<see cref="ByName"/>) - what the run's work items kept, the names its step gave, or
    /// what the run that found it red chose (<see cref="AgainAsk.AsRan"/>); none otherwise.
    /// </summary>
    private static IReadOnlyList<string> PersonsFilters(TestRequest request) => request.Affected?.Filters ?? ByName(request)?.Filters ?? [];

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
    private (TestConfig Settings, ResolvedTestInvocation Invocation, CoreCount Cores, TestCommand Command, Regex? Counter, LegPaths Paths, Func<string, int, TestCommand> ResultsIn, SplitTests? Sharded, Func<SplitTests> Listed, Func<SplitTests> Unisolated, SplitTests? Under) Command(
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
            BuildType = request.Identity is { } leg && request.Project is { } tested ? BuildAdapters.Find(tested.Type)?.BuildTypeOf(config, leg.Config) : null,
            BuiltConfiguration = built ? CMakeCache.BuiltIn(_fileSystem, request.BuildDirectory) : null,
            Compilers = built ? request.Compilers : CMakeToolchainReader.BeforeTheBuild(request.Project),
            ResultsDirectory = TestResults.DirectoryFor(request.RunDirectory, request.Leg, request.PhaseName),
            Committed = request.Committed,
        };
        IReadOnlyList<string> remote = request.InCopy ? invocation.RemoteExcludes ?? [] : [];
        var isolated = NotRunIsolated(invocation);

        // A process whose results go to a directory of their own - a listing's, a shard's, of the whole command's - says what
        // dotnet test ran in a record of its own too (MSBuildWitness), named for where they go. Each as it is started: on
        // Microsoft.Testing.Platform, a number of test applications at once but 1 is refused before the build where xUnit v3
        // writes its own report; how many do run is decided as each process is started, by the SDK that runs it.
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
                _fileSystem,
                request.LegEnvironment);

            var start = TestInvocationResolver.StartDirectory(made.WorkingDirectory, request.TreeRoot);

            _ = DotnetTest.Started(
                made,
                invocation,
                _fileSystem,
                start,
                ApplicationsStart(WitnessOf(request, invocation), start),
                request.TreeRoot,
                [],
                Variables(request.LegEnvironment.Whole),
                HarnessExit.UsageError);

            return made;
        }

        // The leg's command as its tests run - with the step's filters, or those given, and with what the leg's settings leave
        // out: its excludes, a host's own, its labels - its results going where given, on as many cores as given. The one
        // spelling of it: the plain run's, a listing's, a shard's.
        TestCommand AsRun(int? on = null, string? results = null, IReadOnlyList<string>? filters = null) => Given([.. request.Excludes, .. remote, .. isolated], on, results, filters);

        // The same, given nothing to leave out for the isolation the leg runs inside: only ever listed, to tell which tests those are.
        TestCommand Unisolated(int? on, string? results, IReadOnlyList<string>? filters) => Given([.. request.Excludes, .. remote], on, results, filters);

        TestCommand command;

        try
        {
            command = AsRun();
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused) && remote.Count + isolated.Count > 0)
        {
            // Asked here, never in the filter: what making the command again raises - a place it cannot see past among
            // it - would be swallowed there, and the refusal raised in its stead.
            if (!Holds(() => Given(request.Excludes)))
            {
                throw;
            }

            // Refused over what the leg leaves out only as it runs inside an isolation, which nobody typed either.
            if (remote.Count == 0 || Holds(() => Given([.. request.Excludes, .. remote])))
            {
                throw new HarnessException(
                    refused.ExitCode,
                    $"{refused.Message} It is refused over the test settings' ownIsolation - {string.Join(", ", isolated)} - "
                    + $"which leg '{request.Leg}' is given beside what --exclude gives, for it runs inside the operating system's isolation.",
                    refused);
            }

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

        var environment = TestInvocationResolver.EnvironmentFor(request.LegEnvironment.Whole, command.Environment);

        // What a strategy reads of the tests: their command as it runs them, as a listing of them would give it, its results
        // going to a directory of its own, named for what it lists - with the step's filters, or those given.
        SplitTests Listing(string name, IReadOnlyList<string> filters, bool whole = false)
        {
            var results = Path.Combine(paths.ResultsDirectory!, name);
            var start = TestInvocationResolver.StartDirectory(command.WorkingDirectory, request.TreeRoot);

            var tests = new SplitTests
            {
                Invocation = invocation,
                BuildDirectory = request.BuildDirectory,
                Command = whole ? Unisolated(cores.Value, results, filters) : AsRun(cores.Value, results, filters),
                Results = results,
                Root = new LegRecords(request.RunDirectory, request.Leg).Directory,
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

            return tests with
            {
                Programs = request.Programs ?? tests.Programs,
                Compiled = request.Compiled ?? tests.Compiled,
                Reached = request.Affected?.Answer,
                Changed = request is { Affected.Before: { Count: > 0 } before, Changed: { } changed } ? (runs, token) => changed(before, runs, token) : null,
            };
        }

        // A leg split, or given a work item's changes to choose among its tests, lists them as its command runs them, and finds
        // each unit named for the item in that listing as it is written - never given to its runner. The
        // listing a work item's changes choose among is the one the selection asks which units hold a test
        // (SplitTests.ForSelection): a runner whose units start other runners' programs lists those for it alone. A leg given
        // what the run's work items kept on it lists as the steps that kept them listed, so each unit is found by the name it
        // was kept under, and each name every leg is given as a name named for an item is. A leg given red tests to run
        // again lists as its command runs them, to find the units that hold them, one given tests by name to find the units
        // that hold those, and one asked for its listing to give it.
        var choosing = request.Affected is not null || ByName(request) is { Whole: false };
        var sharded = request.Split is null && !choosing && request.Again is null && request.Tests is null && !request.ListTests
            ? null
            : Listing(ShardedTests.Listing, Filtered(request)) with { ForSelection = choosing };

        // Where a choice is given filters as a person wrote them in the flow configuration, its runner lists what they select,
        // given them as written, in a listing of its own: made here, so a filter its runner cannot be given is refused before
        // the build.
        var written = PersonsFilters(request);
        var under = choosing && written.Count > 0 ? Listing(ShardedTests.FilterListing, written) with { ForSelection = true } : null;
        return (settings, invocation, cores, command, counter, paths, ResultsIn, sharded, () => sharded ?? Listing(ShardedTests.Listing, Filtered(request)), () => Listing(ShardedTests.UnisolatedListing, Filtered(request), whole: true), under);
    }

    /// <summary>
    /// The verdict <paramref name="phase"/> gives its leg. It says so where it did not pass and ctest had no test to run:
    /// ctest exits 8 then under --no-tests=error, and 0 otherwise with the success pattern unmatched, and either alone
    /// reads as a suite that failed, or one that ran nothing for a reason of its own. Under --no-tests=ignore ctest says
    /// nothing of it, and nothing here can. It says too where dart test passed in the words of a reporter it chose by
    /// where it ran (<see cref="DartTest.ChosenReporter"/>). And it says why the tests prove nothing of what the leg's tree builds, where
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

        // Asked only of a run that ended well with its pattern unmatched: a red one is told by its exit and its names.
        if (verdict.Verdict == LegVerdict.Unwitnessed && DartTest.ChosenReporter(phase.Output) is { } chosen)
        {
            verdict = verdict with { Detail = $"{verdict.Detail}: {chosen}" };
        }

        return Unwitnessed(verdict, phase.Stopped != PhaseStop.None, unproved);
    }

    /// <summary>
    /// Why <c>dotnet test</c>, which <paramref name="ended"/> red before it came to any test project, says it did: the first
    /// error its log holds, and else what its log opens with, to the first blank line. <see langword="null"/> where it said
    /// nothing, or its log cannot be read back, and nothing better is known than what the leg's build made.
    /// </summary>
    /// <param name="ended">Its phase.</param>
    /// <param name="parsers">What its log is read by.</param>
    /// <param name="tree">The leg's tree, and where the tests start.</param>
    private static string? RefusedToRun(PhaseResult ended, IReadOnlyList<IResultParser> parsers, DigestTree tree)
    {
        string? said;

        try
        {
            said = PhaseDigest.Of(ended.Output, ended.ProgramExit, parsers, tree)?.FirstSaid()
                ?? string.Join(' ', ended.Output.Lines().Select(line => line.Trim()).SkipWhile(line => line.Length == 0).TakeWhile(line => line.Length > 0));
        }
        catch (PhaseOutputUnreadException)
        {
            // It only explains a verdict the phase already reached.
            return null;
        }

        return said.Length == 0 ? null : $"dotnet test ran no test project, and its log says why: {said}";
    }

    /// <summary>
    /// <paramref name="verdict"/>, of tests in one process or in shards, where <paramref name="unproved"/> says why they prove
    /// nothing of what the leg's tree builds: a pass of them is unwitnessed, and any other verdict says it beside its own
    /// reason - but of tests that were <paramref name="stopped"/>, which say nothing of what they had still to run.
    /// </summary>
    private static ReachedVerdict Unwitnessed(ReachedVerdict verdict, bool stopped, IEnumerable<string?> unproved)
    {
        var why = ReportText.Clauses(unproved.OfType<string>());

        return why.Length == 0 || stopped
            ? verdict
            : verdict.Verdict == LegVerdict.Passed
                ? ReachedVerdict.Of(LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: {why}")
                : verdict with { Detail = ReportText.Clauses([verdict.Detail, why]) };
    }

    /// <summary>Whether <paramref name="command"/> can be made, where the one asked for was refused.</summary>
    private static bool Holds(Func<TestCommand> command)
    {
        try
        {
            _ = command();

            return true;
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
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
    /// A pattern is a path whose last name holds a wildcard, or a choice or a class as <see cref="GlobPattern"/> reads them,
    /// matched against the names of the one directory above it, in any case whichever it holds; a path that is there as it is
    /// written is that path, whatever brackets its names hold.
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
            if (!GlobPattern.IsGlob(input) || (!GlobPattern.IsPattern(input) && _fileSystem.KindOf(Path.Combine(treeRoot, input)) is not PathKind.None))
            {
                resolved.Add(input);
                continue;
            }

            var directory = PatternsDirectory(input);
            var root = Path.Combine(treeRoot, directory);

            // One that could not be looked at is listed, and raises what kept it: never said to be no directory of the tree.
            if (!_fileSystem.IsDirectoryOrUnlooked(root))
            {
                return ([], $"test.inputs names '{input}', and '{directory}' is not a directory of this tree");
            }

            var pattern = Path.GetFileName(input);
            var chosen = GlobPattern.IsChoice(pattern) ? GlobPattern.Read(pattern).Read : null;

            var matched = _fileSystem
                .EnumerateFiles(root, recursive: false)
                .Where(path => chosen is null
                    ? FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(path))
                    : GlobPattern.Reads(Path.GetFileName(path)) && chosen.Matches(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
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

    /// <summary>
    /// The directory of the tree a pattern of <c>test.inputs</c> lists, as it names it: this system's separators written
    /// <c>/</c> (<see cref="PathContainment.Forward"/>), so on Linux and macOS a <c>\</c> is a character of a directory's
    /// name - <c>a\b/*.c</c> lists the directory <c>a\b</c>, never <c>a/b</c> - as the files it matches are named.
    /// </summary>
    /// <param name="input">The pattern, relative to the tree.</param>
    internal static string PatternsDirectory(string input) => PathContainment.Forward(Path.GetDirectoryName(input) ?? string.Empty);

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
            return (
                await _gitClient
                    .ListTrackedFilesAsync(_fileSystem, request.TreeRoot, why => _output.Warn(CommandName, $"{request.Leg}: {ReportText.Sentence(why)}"), cancellationToken)
                    .ConfigureAwait(false),
                null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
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
