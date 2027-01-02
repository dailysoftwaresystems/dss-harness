using System.Text;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;

namespace DssHarness.Core.Build;

/// <summary>One leg's build, with everything it needs already decided.</summary>
/// <param name="Leg">The leg's name, as the ledger shows it.</param>
/// <param name="TreeRoot">The tree this leg builds, which every path derives from.</param>
/// <param name="Project">The project to build.</param>
/// <param name="Variant">What makes this build different from every other leg's.</param>
/// <param name="PlatformKey">The operating system the build runs on.</param>
/// <param name="Cores">How many cores the build may use.</param>
/// <param name="RunDirectory">Where this run's logs go.</param>
/// <param name="Time">Whether to report the profile timing.</param>
public sealed record BuildRequest(
    string Leg,
    string TreeRoot,
    ProjectConfig Project,
    VariantKey Variant,
    string PlatformKey,
    int Cores,
    string RunDirectory,
    bool Time = false)
{
    /// <summary>The directory given to <see cref="BuildDirectory"/>, or <see langword="null"/> for the variant's own.</summary>
    private readonly string? _buildDirectory;

    /// <summary>
    /// The directory the build is made in: the variant's own below the tree (<see cref="VariantKey.DirectoryUnder"/>), unless
    /// whoever asks gives another - a mutation worker builds in one named by its variant's key
    /// (<see cref="Mutations.WorkerFamily.BuildDirectoryOf"/>), where the build's record says which variant built there.
    /// Read after <see cref="TreeRoot"/>, so a request made for one tree and given another builds in the other's.
    /// </summary>
    public string BuildDirectory
    {
        get => _buildDirectory ?? Variant.DirectoryUnder(TreeRoot);
        init => _buildDirectory = value;
    }

    /// <summary>Whether its project is a Dart package that takes the Flutter SDK (<see cref="Pubspec.TakesFlutter"/>), as the build reads it of the tree it builds.</summary>
    public bool TakesFlutter { get; init; }

    /// <inheritdoc cref="Hosts.HostReport.ProgramDirectories"/>
    public ProgramDirectories ProgramDirectories { get; init; } = ProgramDirectories.None;

    /// <summary>
    /// What the host the leg runs on gives it, whole (<see cref="Runs.PlacedLeg.LegEnvironment"/>): its environment beneath
    /// the variant's own (<see cref="LegEnvironment.Whole"/>), what of it is still as configured, which a leg tool's build in
    /// its tree is handed through the commit (<see cref="LegEnvironment.HeldAsConfigured"/>), and what the configuration
    /// sets, which the build records it was given (<see cref="LegEnvironment.Configured"/>).
    /// </summary>
    public LegEnvironment LegEnvironment { get; init; } = LegEnvironment.None;

    /// <summary>
    /// Which developer environment set up the rest of <see cref="LegEnvironment"/>; <see langword="null"/> where the
    /// toolchain names none.
    /// </summary>
    public DeveloperEnvironmentFact? DeveloperEnvironment { get; init; }

    /// <summary>
    /// The cache entries the configure removes before it sets its own, each a pattern as the build system matches one:
    /// what whoever asks for this build gave an earlier configure of the directory and may no longer give, which the
    /// cache would otherwise go on holding. Removed, each is the project's own default again.
    /// </summary>
    public IReadOnlyList<string> UnsetFirst { get; init; } = [];

    /// <summary>
    /// The least room the build leaves free on each filesystem it fills, below which it is stopped: where the leg is heavy
    /// and its machine declares admission; <see langword="null"/> where it is not, and nothing stops the build for room.
    /// </summary>
    public RoomFloor? Floor { get; init; }

    /// <summary>
    /// Takes one of its machine's process slots for a phase of the build, by the phase's name, as the phase is about to
    /// start (<see cref="PhaseRequest.ProcessSlot"/>): what the leg's work asks its machine for each unit of it;
    /// <see langword="null"/> where no phase takes one.
    /// </summary>
    public Func<string, CancellationToken, Task<Admission?>>? ProcessSlot { get; init; }

    /// <summary>
    /// The repository's other trees on the machine that builds, the leg's own left out, as they were listed as its work
    /// began there: whose build directory a process found beside the build works in is told by them.
    /// </summary>
    public RepositoryTreesFound? Beside { get; init; }

    /// <summary>
    /// The tree this build's tree is a copy of - a leg working in one, whose first build starts from nothing - or
    /// <see langword="null"/> where the leg builds in its tree itself.
    /// </summary>
    public string? CopyOf { get; init; }

    /// <summary>
    /// Where a leg tool's build in its tree reads the tree's .harness-config from - the commit its call's HEAD named as the
    /// call began, before its check, as its copy in the run's own place holds it (<see cref="CommittedHarness"/>) - for each value of the build
    /// the tool knows names a file its build system reads as it builds, a CMake toolchain's file
    /// (<see cref="CMakeAdapter.ToolchainFile"/>); <see langword="null"/> for every other build, a leg's in a copy among
    /// them, whose .harness-config is the commit's already.
    /// </summary>
    public CommittedHarness? Committed { get; init; }

    /// <summary>
    /// Whether the build goes on past the units that fail to build (<see cref="Build.KeepGoing.Option"/>), its tool told so as its
    /// adapter says (<see cref="IBuildAdapter.KeepGoingFor"/>), so a build that fails names every unit it failed and not
    /// only its first.
    /// </summary>
    public bool KeepGoing { get; init; }
}

/// <summary>What one leg's build did.</summary>
/// <param name="Verdict">The verdict, and the sentence the ledger shows for it.</param>
/// <param name="BuildDirectory">The directory it built in.</param>
/// <param name="Phases">Each phase that ran, in order.</param>
/// <param name="RebuiltFromClean">Why the variant was rebuilt from clean, or null when it was not.</param>
/// <param name="Dependencies">What the build's dependency records say, or null when they were not read.</param>
public sealed record BuildResult(
    ReachedVerdict Verdict,
    string BuildDirectory,
    IReadOnlyList<PhaseResult> Phases,
    string? RebuiltFromClean,
    NinjaDependencyReport? Dependencies)
{
    /// <summary>
    /// The compilers CMake configured the build with, by language, as it reported them after
    /// configuring; none for a build CMake does not configure, or where it reported nothing.
    /// </summary>
    public IReadOnlyList<CompilerFact> Compilers { get; init; } = [];

    /// <summary>
    /// The files CMake named for what the build makes, each there after it, where its project declares no
    /// <c>buildOutputs</c> and they witnessed it in their place (<see cref="BuildMakes"/>); empty for every other build.
    /// </summary>
    public IReadOnlyList<string> Witnessed { get; init; } = [];

    /// <summary>What names <see cref="Witnessed"/>, as a sentence names it (<see cref="BuildMakes.By"/>).</summary>
    public string WitnessedBy { get; init; } = string.Empty;

    /// <summary>What a build that had nothing to compile says of it (<see cref="BuildMakes.Uncompiled"/>); null of every other.</summary>
    public string? Uncompiled { get; init; }

    /// <summary>
    /// What <see cref="Witnessed"/> says on a leg's line, so no pass reads as one taken on an exit code, or that nothing was
    /// compiled, so none reads as a program's; null where it says nothing.
    /// </summary>
    public string? WitnessedSaid
        => Uncompiled is not null ? Uncompiled
            : Witnessed.Count > 0 ? $"witnessed by {ReportText.Counted(Witnessed.Count, "file")} {WitnessedBy} names for what it builds" : null;

    /// <summary>
    /// <paramref name="entry"/>, the line of a leg this build was made for - its tests', a runner's - saying what witnessed the
    /// build too, where the leg passed. Its detail, never one of <see cref="Notes"/>, which mark a leg's timings as suspect.
    /// </summary>
    /// <param name="entry">The leg's line.</param>
    public LegEntry SaidOn(LegEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Verdict == LegVerdict.Passed && WitnessedSaid is { } said
            ? entry with { Detail = LedgerReport.DetailOf(entry) is { Length: > 0 } detail ? $"{detail}; its build {said}" : $"its build {said}" }
            : entry;
    }

    /// <summary>
    /// Why a phase of the build was not let start, where its machine gave it no process slot in the time its rule allows -
    /// the build then not admitted (<see cref="LegVerdict.NotAdmitted"/>), nothing of that phase run; <see langword="null"/>
    /// where every phase it ran was let start. What a sweep raises for the arm whose build it was, which ends the arm not
    /// admitted rather than judged on a build that never ran.
    /// </summary>
    public ProcessSlotRefusedException? NotLetStart { get; init; }

    /// <summary>
    /// The refusal of the run a place the walk could not see past, met beside the floor's stop of a phase, comes to
    /// (<see cref="KnownCauses.RefusalAmong"/>): the build is <c>stopped</c>, with the floor's why, and the place refuses the
    /// run once the leg's line is kept (<see cref="LegEntry.EndsTheRun"/>, carried by <see cref="Line"/>) - or, in a sweep,
    /// once the line of the arm or worker it was built for is. <see langword="null"/> where none was met.
    /// </summary>
    public HarnessException? EndsTheRun { get; init; }

    /// <summary>
    /// What a leg's line says about this build beyond its verdict: why it started from clean, and each
    /// phase that spanned a clock step.
    /// </summary>
    /// <remarks>
    /// The same lines whichever command built: a test run or a runner that builds first reported its
    /// verdict and dropped these, so a leg rebuilt from clean on the way to its tests said so only in
    /// the progress lines, and never in its ledger or its JSON.
    /// </remarks>
    public IReadOnlyList<string> Notes =>
    [
        .. RebuiltFromClean is { } reason ? ["rebuilt from clean: " + reason] : Array.Empty<string>(),
        .. Phases
            .Where(phase => phase.ClockStepped)
            .Select(phase => $"{phase.Phase} spanned a clock step, so its duration and every mtime it wrote are suspect"),
    ];

    /// <summary>The last lines the phase the build stopped at printed, as <see cref="PhaseResult.TailOf"/> picks them.</summary>
    public IReadOnlyList<string> Tail => PhaseResult.TailOf(Phases);

    /// <summary>The phase <see cref="Tail"/>'s lines are of, as <see cref="PhaseResult.TailPhaseOf"/> names it.</summary>
    public string? TailPhase => PhaseResult.TailPhaseOf(Phases);

    /// <summary>
    /// What the build says of the units it failed to build, where its build phase was failed by its own tool - never one
    /// a bound of the harness's, or something from outside, stopped - as its adapter reads it
    /// (<see cref="IBuildAdapter.FailedUnitsOf"/>); <see langword="null"/> for every other build.
    /// </summary>
    public FailedUnits? FailedUnits { get; init; }

    /// <summary>
    /// The failing phase's log digested by the parsers its toolchain chose, where the build's failure is its verdict:
    /// the typed diagnostics with the first error in the order the tool met it. <see langword="null"/> where it passed,
    /// where something else decided its verdict - a moving tree, a shared directory - and where nothing the parsers chose
    /// read anything in what the phase printed.
    /// </summary>
    public ResultDigest? Digest { get; init; }

    /// <summary>
    /// The line of the leg <paramref name="leg"/> whose build this is, where the build is what its line says: its verdict and
    /// why, the notes and compilers it names, the last lines of the phase it stopped at, and the units it failed to build.
    /// Made here, once, for every command that builds a leg, so none of them leaves out what another says.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="emulated">Whether the leg runs under emulation.</param>
    /// <param name="duration">The whole leg's time, from the monotonic clock.</param>
    public LegEntry Line(string leg, bool emulated, TimeSpan duration) => new()
    {
        Leg = leg,
        Verdict = Verdict.Verdict,
        Detail = Verdict.Detail,
        Named = Verdict.Named,
        Lacks = Verdict.Lacks,
        Mend = Verdict.Mend,
        Duration = duration,
        Emulated = emulated,
        TimingNotes = Notes,
        Compilers = Compilers,
        LogTail = Tail,
        LogTailEnds = PhaseResult.TailEndOf(Phases),
        CutShort = PhaseResult.TailCutShort(Phases),
        TailPhase = TailPhase,
        FailedUnits = FailedUnits,
        Digest = Digest,
        EndsTheRun = EndsTheRun,
    };
}

/// <summary>Building one leg.</summary>
public interface IBuildService
{
    /// <summary>Configures and builds one leg, and checks what it produced.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    /// <exception cref="UntoldPathException">
    /// Where a path of the tree or the build directory leads could not be told: no build decides on it - none goes on
    /// from what is there, none starts from clean through it, no link is recorded as leading nowhere - and the leg refuses
    /// the run naming the place (<see cref="KnownCauses.RefusalOfTheRun"/>).
    /// </exception>
    Task<BuildResult> BuildAsync(
        HarnessConfig config,
        BuildRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Why tests run on what <paramref name="request"/>'s directory holds, without building it, prove nothing of its tree -
    /// as a sentence that follows another - or <see langword="null"/> where the last build of its project there
    /// (<see cref="BuildProof"/>) says nothing against them. Nothing says what that build came to, for none is recorded; or
    /// it did not pass, so what it did not make is what an earlier one left; or it was given otherwise than one would be
    /// now; or what says which tests there are to build is not what it was for it
    /// (<see cref="IBuildAdapter.DefinitionKinds"/>, and what those bring in). What a test or the code is written in is no part of it: those tests
    /// are asked for as they were built. Where nothing is built there is nothing to doubt, nor for a project whose tests
    /// need no build.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build, which is not made.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    Task<string?> UnprovedAsync(HarnessConfig config, BuildRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Why what the last build of <paramref name="request"/>'s project in its directory made is not its leg's alone, as a
    /// sentence that follows another, where it is built with CMake: some of it, or what says that a project of
    /// ExternalProject's is built, is outside that directory, where any other build can have made it again since.
    /// <see langword="null"/> where none is, and where nothing says what that build made.
    /// </summary>
    /// <param name="request">The leg's build, which is not made.</param>
    string? NotKept(BuildRequest request);

    /// <summary>
    /// What each compile of the last build of <paramref name="request"/>'s project in its directory read, as ninja or make kept
    /// it; <see langword="null"/> where the project is not built with CMake or neither builds it, for nothing says it then.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build, which is not made.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">The build tool could not say what it built.</exception>
    Task<IReadOnlyList<CompiledSource>?> CompiledAsync(HarnessConfig config, BuildRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// What a change of how the leg's build is made changes of what it makes: the build as it stands, made, held against one configured, and never built, of the tree as it was before the change.
    /// Asked only of a leg that is built.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build, as it was made.</param>
    /// <param name="before">What each changed file of the tree was.</param>
    /// <param name="runs">Answers which of the programs of the build it is given, each whole, run what changed: asked of those a step of the project's own takes in, where there are any.</param>
    /// <param name="cancellationToken">Stops the configure and the reads.</param>
    Task<BuildChanges> ChangedAsync(
        HarnessConfig config,
        BuildRequest request,
        IReadOnlyList<FileBefore> before,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> runs,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Why the leg has to be built, as a clause, for what a changed file makes otherwise of its programs by more than a compile of it to be told, asked of the last build in its directory and running none: a command of
    /// the build may take one in, or run a program that one may be compiled into; one may say how the build is made; what the commands take in is not read; or that build is not one of the tree's as it says now
    /// what there is to build (<see cref="UnprovedAsync"/>), or there is none. <see langword="null"/> where that build tells of nothing a changed file makes otherwise so.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build, which is not made.</param>
    /// <param name="before">What each changed file of the tree was.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    Task<string?> MayMakeOtherwiseAsync(HarnessConfig config, BuildRequest request, IReadOnlyList<FileBefore> before, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IBuildService"/>
public sealed partial class BuildService(
    PhaseRunner phaseRunner,
    BuildDirectoryGuard buildDirectoryGuard,
    CMakeToolchainReader toolchainReader,
    NinjaDependencyCheck dependencyCheck,
    NinjaDeadOutputCheck deadOutputCheck,
    CMakeGlobCheck globCheck,
    CompilerVersionProbe compilerVersions,
    InputFingerprint fingerprints,
    ProcessSampler processSampler,
    Git.IGitClient gitClient,
    IFileSystem fileSystem,
    Platform.IWindowsPlaces windows,
    IHostPlatform platform,
    IProcessIdentity identity,
    IHarnessOutput output,
    TimeProvider? wallClock = null,
    Func<TimeSpan, CancellationToken, Task>? floorWait = null) : IBuildService
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "build";

    private readonly PhaseRunner _phaseRunner = phaseRunner;
    private readonly BuildDirectoryGuard _buildDirectoryGuard = buildDirectoryGuard;
    private readonly CMakeToolchainReader _toolchainReader = toolchainReader;
    private readonly NinjaDependencyCheck _dependencyCheck = dependencyCheck;
    private readonly NinjaDeadOutputCheck _deadOutputCheck = deadOutputCheck;
    private readonly CMakeGlobCheck _globCheck = globCheck;
    private readonly CompilerVersionProbe _compilerVersions = compilerVersions;
    private readonly InputFingerprint _fingerprints = fingerprints;
    private readonly ProcessSampler _processSampler = processSampler;
    private readonly Git.IGitClient _gitClient = gitClient;

    /// <summary>The clock this build dates its own work by, so that what it wrote is told from what it found.</summary>
    private readonly TimeProvider _wallClock = wallClock ?? TimeProvider.System;
    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>Says the system a build runs on, which its manifest's commands are read for (<see cref="NinjaManifest.Read"/>).</summary>
    private readonly IHostPlatform _platform = platform;

    /// <summary>Tells whether a process an earlier build's stop could not end still runs.</summary>
    private readonly IProcessIdentity _identity = identity;
    private readonly IHarnessOutput _output = output;

    /// <summary>Waits between readings of the room a heavy leg's build leaves: the real time, unless a test needs its own.</summary>
    private readonly Func<TimeSpan, CancellationToken, Task> _floorWait = floorWait ?? Task.Delay;

    /// <inheritdoc/>
    public async Task<BuildResult> BuildAsync(
        HarnessConfig config,
        BuildRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        var fromClean = new FromClean();
        var left = new LeftRunning(_fileSystem, _identity, request.TreeRoot, request.BuildDirectory);

        // Whatever builds it, and before anything here is touched: removed under such a process, the directory would hold what
        // that one writes next, and nothing would say so.
        if (left.Standing() is { } standing)
        {
            return new BuildResult(ReachedVerdict.Of(LegVerdict.Contended, standing), request.BuildDirectory, [], null, null);
        }

        try
        {
            // From clean, there is nothing that an earlier build made to start again for.
            return await BuildAsync(config, request, fromClean, cancellationToken).ConfigureAwait(false)
                ?? await BuildAsync(config, request, fromClean, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"A build from clean was to start from clean again, because {fromClean.Why}.");
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested && KnownCauses.StoppedWithoutDefect(ex))
        {
            // Stopped by its caller: a person, a time limit, a run that ends. One that ends any other way, as in a defect, stays
            // one that began and did not end.
            ExceptionDispatchInfo.Throw(EachPart.Met(
                ex,
                () => EndUnfinished(request, fromClean.Witness, cut: true),
                () => KeepLeft(request, (KnownCauses.FirstEnd(ex) as ProcessStoppedException)?.Unended ?? []))!);
            throw;
        }
        catch (ProgramStartException ex) when (ex.InnerException is null || !KnownCauses.FileFailure(ex.InnerException))
        {
            // Never started, so it made nothing. Where a file failed instead - the record of its session, what said how it
            // started - it can have been, and ended: that one stays one that began and did not end.
            ExceptionDispatchInfo.Throw(EachPart.Met(ex, () => EndUnfinished(request, fromClean.Witness, cut: false))!);
            throw;
        }
    }

    /// <summary>
    /// Has a build that ended without finishing say so (<see cref="MSBuildWitness.Ended"/>), before anything reads what it
    /// made; where that cannot be kept, it stays one that began and did not end, whose making cannot be told until the
    /// directory starts from clean. Nothing of one that finished, or never began.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="witness">What MSBuild said of it; <see langword="null"/> of another build system.</param>
    /// <param name="cut">Whether it was stopped, or ran out of room, rather than ended itself.</param>
    private void EndUnfinished(BuildRequest request, MSBuildWitness? witness, bool cut)
    {
        try
        {
            witness?.Ended(cut);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(CommandName, $"{request.Leg}: which project each thing its build made was made of could not be kept, so what it made cannot be told until the directory starts from clean: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Whether a project of the build had said what it makes (<see cref="MSBuildWitness.Making"/>); where that cannot be
    /// looked for, said so, and what dotnet said tells alone whether MSBuild had begun: the build's result is never lost for it.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="witness">What MSBuild said of it.</param>
    private bool HadBegun(BuildRequest request, MSBuildWitness witness)
    {
        try
        {
            return witness.Making();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(CommandName, $"{request.Leg}: whether a project of its build had begun could not be looked for, so what it printed alone says whether it was stopped or failed: {ex.Message.TrimEnd('.')}");
            return false;
        }
    }

    /// <summary>Has the next build here know that this one, from clean, was stopped by its bound (<see cref="MSBuildWitness.SayCleanStopped"/>).</summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="witness">What MSBuild said of it.</param>
    private void SayCleanStopped(BuildRequest request, MSBuildWitness witness)
    {
        try
        {
            witness.SayCleanStopped();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(CommandName, $"{request.Leg}: that its bound stopped it from clean could not be kept, so the next build here cannot say that it was so twice: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>Has the next build here know of what the stop of this one could not end (<see cref="LeftRunning"/>).</summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="processes">The id of each.</param>
    private void KeepLeft(BuildRequest request, IReadOnlyList<int> processes)
    {
        try
        {
            new LeftRunning(_fileSystem, _identity, request.TreeRoot, request.BuildDirectory).Keep(processes);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(CommandName, $"{request.Leg}: which processes the stop of its build could not end could not be kept, so the next build here will not wait for them: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>Why a build starts from clean, whatever else would say that it goes on from the last one.</summary>
    private sealed class FromClean
    {
        /// <summary>Why, as one that went on found as it ran; <see langword="null"/> until one does.</summary>
        public string? Why { get; set; }

        /// <summary>What MSBuild says of the build, once it is to begin; <see langword="null"/> before, and of another build system.</summary>
        public MSBuildWitness? Witness { get; set; }
    }

    /// <summary>
    /// Builds as <paramref name="fromClean"/> says: <see langword="null"/> where what this build went on from turned out to
    /// be nothing it can, which that then says.
    /// </summary>
    private async Task<BuildResult?> BuildAsync(
        HarnessConfig config,
        BuildRequest request,
        FromClean fromClean,
        CancellationToken cancellationToken)
    {
        var adapter = BuildAdapters.For(request.Project.Type);

        // By the configuration the leg builds by, which for a leg in a copy is the copy's: the run was refused by the tree's
        // before anything ran, and a copy's can give its tool no way the tree's gave it.
        KeepGoing.RequireFor(config, request, adapter);

        if (adapter is DartAdapter)
        {
            request = request with { TakesFlutter = DartAdapter.TakesFlutter(_fileSystem, request.TreeRoot, request.Project) };
        }

        var buildDirectory = request.BuildDirectory;
        var overlay = request.Variant.Overlay(config, request.Project);

        // Made once, and read by everything that asks which compiler this build uses: the guard, every
        // phase and the dependency check. A compiler the host's env names is the one the build starts
        // wherever the variant names none, and a guard reading the variant alone let a directory CMake
        // had configured with another be reused, the leg passing on a compiler nobody chose.
        var environment = BuildAdapters.EnvironmentFor(overlay, request);

        // A directory another variant last built in is that variant's, whatever else it holds: a mutation worker builds in
        // one named by its variant's key, which two variants' names can come to alike. Started from clean, and asked before
        // the guard, which would otherwise refuse it for the compiler or the build type the other variant chose - or keep
        // it, and judge this variant on the other's objects.
        var another = AnotherVariant(request, buildDirectory);

        // Before configuring, not after: a directory configured from another worktree watches that
        // tree's sources, which produced both a false refusal and a silent wrong answer. Compared
        // against the directory the build is actually configured from, which is the project's own
        // path below the tree root and not the tree root itself.
        if (another is null)
        {
            _buildDirectoryGuard.Check(
                buildDirectory,
                Path.Combine(request.TreeRoot, request.Project.Path),
                CompilerValue.For(CompilerValue.C, overlay.CacheVars, environment),
                CompilerValue.For(CompilerValue.Cxx, overlay.CacheVars, environment),
                adapter.BuildTypeOf(config, request.Variant.Config),
                PathSearch.For(environment, request.ProgramDirectories));
        }

        // Listed once, for the decision below and for the guards after it: the tracked files that can
        // affect this build, or why they could not be listed.
        var (watched, unmeasurable) = await TrackedInputsAsync(request, cancellationToken).ConfigureAwait(false);

        // Another variant's directory comes first, and then a compiler changed since CMake identified it:
        // no record of the tree can answer for it, since CMake never identifies a cached compiler again.
        var replaced = fromClean.Why
            ?? another
            ?? (adapter is CMakeAdapter
                ? await CompilerReplacedAsync(request, buildDirectory, environment, cancellationToken).ConfigureAwait(false)
                : null);

        // What the build system does not wholly work out again, and what says which tests there are: read here, before
        // anything decides by them or is built from them, and recorded as they were read, so a change of one while this
        // builds is one the next build sees.
        var (given, says, untracked, tree) = await GivenAsync(config, request, adapter, environment, cancellationToken).ConfigureAwait(false);

        foreach (var read in untracked)
        {
            _output.Info(CommandName, $"{request.Leg}: which variable {read} reads cannot all be told, so one that changes starts no build from clean by it");
        }

        var (rebuilt, taken) = replaced is not null
            ? (replaced, null)
            : await DecideCleanRebuildAsync(request, buildDirectory, adapter, given, tree, watched, unmeasurable, cancellationToken).ConfigureAwait(false);

        // Read before this build's record takes its place, and before its configure reads what the last one did.
        var last = BuildRecord.In(_fileSystem, buildDirectory);
        var reads = await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, last?.Configured?.Keys ?? [], cancellationToken).ConfigureAwait(false);
        (string Why, bool Changed)? outdated = null;
        IReadOnlyList<string> caches = [];

        // What this build finds of those it goes on from, and what of that it has had made again.
        FilesFound? found = null;
        var making = new Making(PathCase.In(_fileSystem, request.TreeRoot));

        if (rebuilt is null && adapter is CMakeAdapter && last is not null && tree is not null)
        {
            rebuilt = await GeneratedOtherwiseAsync(request, last, cancellationToken).ConfigureAwait(false);
            outdated = Outdated(last, tree, reads);

            if (rebuilt is null)
            {
                (rebuilt, caches, found) = await GoOnAsync(request, buildDirectory, environment, says, last, tree, outdated, making, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // From clean too: what it makes is the next one's to judge, where this one does not run all its phases.
        if (adapter is CMakeAdapter)
        {
            found ??= FilesFound.Nothing;
        }

        // What is there after each phase: what it did not hold after the one before is what that phase made.
        var seen = found;
        Taken? holds = null;

        // Why what is made is not this leg's alone, where CMake says what that is.
        string? shared = null;

        // What another tree's leg left where it removed this build directory to make room, taken before anything here
        // removes the directory, so a note of a removal since built over is never read as one of this build's.
        var reclaimed = ReclaimedBuildNote.Take(_fileSystem, buildDirectory);

        if (rebuilt is not null)
        {
            _output.Info(CommandName, $"{request.Leg}: rebuilding from clean, because {rebuilt}");

            // Its record first: a removal stopped part way leaves files in any order, and what is left is then of no build
            // that is known, for the next build and for tests that run without one.
            UnfollowedFiles.Delete(_fileSystem, request.TreeRoot, Path.Combine(buildDirectory, BuildRecord.FileName));
            last = null;
        }

        // A build from clean that its bound stopped, and this one from clean after it: asked before that is forgotten.
        var stoppedClean = last is null && WitnessOf(request, adapter)?.WasCleanStopped() == true;

        // Before anything else that goes: with no record there, what says which project each thing was made of is of things
        // that are going, or that a removal which was stopped took.
        if (last is null)
        {
            MSBuildWitness.Forget(_fileSystem, request.TreeRoot, buildDirectory);
        }

        if (rebuilt is not null)
        {
            UnfollowedFiles.DeleteDirectory(_fileSystem, request.TreeRoot, buildDirectory);
        }

        // What an option's default, a find or a check came to stays in CMake's cache, whatever its files say since. Removed
        // alone, which CMake provides for by identifying the compilers again: the next configure works out all of it, and
        // what was compiled stands wherever that comes to the same. So with the cache of each project ExternalProject
        // builds there, and what says that one was configured, so that it is again. Measured with CMake 4.3.2, with ninja
        // and with make, to come to what a build from clean does, and to compile again only what it changes. What else a
        // configure keeps there, as a file it makes only where there is none, is its project's to make again.
        else if (caches.Count > 0)
        {
            _output.Info(
                CommandName,
                $"{request.Leg}: configuring without CMake's cache, because {outdated!.Value.Why}, and a cache holds what an "
                + "option, a find or a check came to before");

            foreach (var file in caches)
            {
                UnfollowedFiles.Delete(_fileSystem, request.TreeRoot, file);
            }

            making.Removed.UnionWith(caches);
        }

        // A build directory another tree's leg removed to make room is said once, as the build that starts it again from
        // nothing begins: a build of hours, run again where one stood, is never left for its reader to wonder at.
        if (reclaimed is not null)
        {
            _output.Info(CommandName, $"{request.Leg}: {reclaimed}, so this build starts from nothing");
        }

        // Nothing is built in a copy that holds no build directory yet: said, because a copy is expected to keep a warm
        // build, and this one starts cold - every path of it made new.
        else if (rebuilt is null && request.CopyOf is not null && !_fileSystem.IsDirectoryOrUnlooked(buildDirectory))
        {
            _output.Info(CommandName, $"{request.Leg}: nothing is built in its copy yet, so this build starts from nothing");
        }

        // Held from the tree, never from the directory's own place: a link the leg's isolated work put at build, or below
        // it, would else be followed outside, and the build directory made or deleted wherever it points.
        UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, buildDirectory);

        IReadOnlyList<CompilerFact> compilers = [];

        var phases = new List<PhaseResult>();

        // Opened around the whole span, not around each phase. A build is configure and then build:
        // guards on each separately would fingerprint around one, fingerprint around the other, and
        // miss a file changed in the gap between them — the same moving tree, reported as a pass.
        //
        // Until now nothing watched a build at all. The tree was fingerprinted once, afterwards, to
        // record what the directory had been built from; nothing asked whether it had held still
        // while the compiler read it. A source edited mid-build produced a binary from a tree that
        // never existed, and the leg said passed.
        //
        // Opened on the snapshot the decision took where it kept the directory, rather than on another
        // taken moments later: a file changed between the two would be what this build records it was
        // given, and no reading would ever have compared or dated it. Where the directory was discarded
        // there is nothing to compare, and the guards read the tree afresh once the delete is done: on the
        // decision's reading, a file edited while a large directory was deleted would count as moving under
        // a build that had not begun, and one unreadable only as the decision read it would leave a clean
        // build unmeasured and its record marked, for the next build to start from clean again.
        await using var guards = await LegGuards
            .OpenAsync(
                _fingerprints,
                _processSampler,
                new LegGuardRequest
                {
                    TreeRoot = request.TreeRoot,
                    Inputs = unmeasurable is null ? LegInputs.Watch(watched) : LegInputs.Unmeasured(unmeasurable),
                    Opening = rebuilt is null ? taken : null,
                    Contention = ContentionRequests.For(
                        config,
                        request.Leg,
                        buildDirectory,
                        request.TreeRoot,
                        request.PlatformKey,
                        request.Beside),
                },
                cancellationToken)
            .ConfigureAwait(false);

        // Recorded before the build system runs, from the tree it is about to read and with when each
        // input had last been written, and again as the build ends. A build that fails, or is stopped
        // by its caller's time limit, still leaves objects compiled from this tree: dated against an
        // earlier record, every change made before it would look like one a build system could miss,
        // and a build stopped for running long would start from clean every time and never finish.
        var recorded = Began(request, given, tree, last, guards.Opening) with { Configuration = (adapter as CMakeAdapter)?.ConfigurationTold(config, request.Variant) };

        // And, for tests that run without building, what this build of this project is of: others can be built there too.
        var proof = adapter.DefinitionKinds is null ? null : new BuildProof(request.Project.Name, Asked(request, given)) { Defined = tree?.Defined };

        // What the directory came to when a build last ran all its phases, read before this build's record
        // replaces it: a build that stops part way leaves only part of what the next build from clean needs.
        var ranThrough = false;
        var recordWritten = false;
        var cameTo = BuildRecord.BytesIn(_fileSystem, buildDirectory);
        var wentTo = BuildRecord.DeepestIn(_fileSystem, buildDirectory);

        // When this build began touching the directory, so that what it wrote there can be told from what
        // it found. A directory kept between builds can hold objects of targets that no longer exist - a test
        // renamed shorter, by a configure run outside this tool, leaves the old name's object behind, where one
        // of this tool's has the build start from clean instead - and the deepest path in it can be one of
        // those, which this build did not produce and raising a reserve would not affect.
        var began = _wallClock.GetUtcNow().UtcDateTime;

        // While a heavy leg builds, each filesystem its build fills is held to the room its machine keeps free - read as it
        // starts, before anything is written, and again every RoomFloorWatch.Every - and the build is stopped once one has
        // less: a consumer's build, placed where nothing said what it needed, filled a disk to 79 MiB under two other legs.
        // Stopped, it says nothing about the code, and what it built is left as any build stopped part way leaves it, for
        // clean.
        await using var floor = request.Floor is { } least
            ? await RoomFloorWatch.StartAsync(
                _fileSystem,
                least,
                buildDirectory,
                _floorWait,
                message => _output.Warn(CommandName, $"{request.Leg}: {message}"),
                cancellationToken).ConfigureAwait(false)
            : null;
        using var building = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, floor?.Stopping ?? CancellationToken.None);
        CompilerQuestion? asked = null;

        // What MSBuild says it makes, which its tests are then held to.
        var witness = fromClean.Witness = WitnessOf(request, adapter);

        // Written only with room for it: a build under its floor as it starts writes nothing - not its record, which would
        // say its directory was built from a tree no phase of it read - and is stopped before its first phase.
        if (floor?.Why is null)
        {
            // Where the floor's readings stood as the record began: a failure to write it is judged by every reading since.
            var recording = floor?.Mark ?? 0;

            try
            {
                // Before the record, which the one that was there stands in for: where this is stopped between them, the
                // next build finds what is in doubt by the two again.
                found?.Keep(_fileSystem, request.TreeRoot, buildDirectory);

                Record(buildDirectory, recorded);
                proof?.Write(_fileSystem, request.TreeRoot, buildDirectory);
                recordWritten = true;

                // Asked of every configure, so the compilers a verdict names are the ones this build's
                // configure resolved, never the ones an earlier one did. Asked once the record is written, so
                // the record is the first thing a build puts in its directory: a build stopped before writing it
                // leaves nothing else behind to be read as a build nobody recorded.
                asked = adapter is CMakeAdapter ? _toolchainReader.Ask(buildDirectory) : null;
            }
            catch (Exception ex) when (floor is not null && Filled(ex))
            {
                // Filled since the room was read: the floor has stopped the build, and its first turn below ends it.
                _ = floor.Explains(ex, recording);
            }
        }

        // How the phase MSBuild ran ended, where it did not pass.
        MSBuildEnd? ended = null;

        // What the stop of a phase for want of room could not end: that phase has no result to say it.
        IReadOnlyList<int> unended = [];

        // What the build recorded that its objects read, once it has run for the last time.
        (NinjaDependencyReport? Report, string? Unreadable) recordedReads = (null, null);

        var toRun = new Queue<PhaseRequest>(adapter.Phases(config, request, buildDirectory, overlay, environment));

        while (toRun.TryDequeue(out var made))
        {
            var phase = witness is null
                ? made
                : made with
                {
                    Arguments = [.. made.Arguments, witness.MadeArgument],
                    Environment = witness.Saying(made.Environment, LegsBuilds(config, request)),
                };
            PhaseResult result;

            // Where the floor's readings stood as the phase began: a failure of it is judged by every reading since, so one
            // that found a filesystem under the floor while it ran says it failed for want of room, though room was made
            // there since.
            var readings = floor?.Mark ?? 0;

            try
            {
                building.Token.ThrowIfCancellationRequested();

                result = await _phaseRunner
                    .RunAsync(
                        phase with
                        {
                            TimingPatterns = request.Time ? config.BuildTimingRegex : [],
                            Reads = PhaseParsers.ForBuild(config, request.Project.Type, request.Variant.Toolchain),
                            ClockStepToleranceMilliseconds = config.Defaults.ClockStepToleranceMilliseconds,
                            StallSeconds = config.Defaults.StallSeconds,

                            // Each phase holds one of its machine's process slots for its run alone, as a shard does.
                            ProcessSlot = request.ProcessSlot is { } slotOf ? token => slotOf(phase.Phase, token) : null,

                            // Only then does the build begin: one that is stopped as it waits for its slot made nothing.
                            Starting = witness is null ? null : (_, _) =>
                            {
                                witness.BeginBuild();
                                return Task.CompletedTask;
                            },
                        },
                        building.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception stopped) when (building.IsCancellationRequested && !cancellationToken.IsCancellationRequested && floor?.Why is { } why
                && KnownCauses.StoppedWithoutDefect(stopped))
            {
                // The floor stopped the phase - read as every stop is, however it was raised (KnownCauses.Stopped), alone or
                // kept beside what the phase met on its way out - and said as every stop's end is: why, then what was met
                // beside it (KnownCauses.StopWords), then what the stop left of the phase's making
                // (StoppedLeavingException.Told), none of it dropped with the stop. A place the walk could not see past among
                // it is taken beside the stop, as an arm's bound's stop takes one (ArmRunResult.EndsTheRun): the leg's line is
                // kept stopped, with the floor's why, and the place then refuses the run (BuildResult.EndsTheRun). A defect
                // among it is no stop of the floor's (KnownCauses.StoppedWithoutDefect): raised as it came, for the leg's end to
                // say it.
                unended = (KnownCauses.FirstEnd(stopped) as ProcessStoppedException)?.Unended ?? [];

                return (await FinishAsync(UnderItsFloor(StoppedLeavingException.Told(KnownCauses.StopWords(why, stopped), stopped)), null).ConfigureAwait(false))
                    with { EndsTheRun = KnownCauses.RefusalAmong(stopped) };
            }
            catch (Exception ex) when (floor is not null && Filled(ex))
            {
                // What the phase wrote - its log - failing on a filesystem under its floor, filled between two readings,
                // failed for want of room: stopped, as the next reading would have stopped it.
                return await FinishAsync(UnderItsFloor(floor.Explains(ex, readings)), null).ConfigureAwait(false);
            }
            catch (ProcessSlotRefusedException refused)
            {
                // Not given its process slot in the time its machine's rule allows: the leg is not admitted, the phase never run.
                return (await FinishAsync(ReachedVerdict.Of(LegVerdict.NotAdmitted, refused.Message), null).ConfigureAwait(false)) with { NotLetStart = refused };
            }

            phases.Add(result);

            // Recorded the moment a phase says its clock stepped, or a configure which files it read, not only
            // as the build ends: a build stopped after this phase would otherwise leave a record that says
            // nothing of it, and one whose configure is not known to have finished is configured whole again.
            var known = recorded;

            if (recorded.Unordered is null && Stepped(phases) is { } stepped)
            {
                recorded = recorded with { Unordered = stepped };
            }

            if (asked is not null && result.Passed && string.Equals(phase.Phase, CMakeAdapter.ConfigurePhase, StringComparison.Ordinal))
            {
                recorded = recorded with
                {
                    Configured = await ConfiguredAsync(request, buildDirectory, asked, reads, tree, cancellationToken).ConfigureAwait(false),
                    Resolved = CMakeAdapter.Resolved(config, request.Variant, request.Project, request.LegEnvironment.Configured),
                };
            }

            if (!ReferenceEquals(known, recorded))
            {
                try
                {
                    Record(buildDirectory, recorded);
                }
                catch (Exception ex) when (floor is not null && Filled(ex))
                {
                    return await FinishAsync(UnderItsFloor(floor.Explains(ex, readings)), null).ConfigureAwait(false);
                }
            }

            if (asked is not null && string.Equals(phase.Phase, CMakeAdapter.ConfigurePhase, StringComparison.Ordinal))
            {
                // Read whether or not configure passed, and only what this configure answered: one that
                // failed names no compiler rather than the one before it. Held to the toolchain before
                // anything is built with it, so no object comes from a compiler nobody chose.
                var reading = _toolchainReader.Read(buildDirectory, asked);
                compilers = reading.Compilers;

                if (result.Passed && CompilerFacts.HeldTo(config, request.Variant.Toolchain, reading) is { } contradicted)
                {
                    return await FinishAsync(contradicted, null).ConfigureAwait(false);
                }
            }

            if (!result.Passed)
            {
                // A phase that failed while a filesystem the build fills stood under its floor - filled between two readings,
                // as one stopped it, or at one that made room there since - failed for want of room: stopped, as the next
                // reading would have stopped it.
                if (floor?.Now(readings) is { } full)
                {
                    return await FinishAsync(UnderItsFloor(full), null).ConfigureAwait(false);
                }

                var buildPhase = string.Equals(phase.Phase, BuildAdapters.BuildPhase, StringComparison.Ordinal);
                var configured = buildPhase && adapter is CMakeAdapter ? _buildDirectoryGuard.Read(buildDirectory) : null;

                // A build ninja did not end itself, or ended only because it was interrupted, was stopped from outside,
                // which says nothing about the code - and one it was told to go on past failing steps ended itself only
                // where it said it had, as what the phase ran with says it was told.
                ReachedVerdict? stopped = null;

                if (configured is not null && Ninja.Generates(configured.Generator))
                {
                    // By its words alone: its exit code can be that of the step that failed.
                    stopped = Ninja.Stopped(result, configured.MakeProgram, CMakeAdapter.KeptGoing(configured.Generator, phase.Arguments));
                }
                else if (result.Stopped == PhaseStop.None)
                {
                    // So was one of any other tool whose exit says it was killed, or that MSBuild never said it had ended.
                    ended = witness is null ? null : MSBuildEnd.Of(result, HadBegun(request, witness));
                    stopped = ended?.Killed ?? ChildEnd.Killed(result.ExitCode)
                        ? ReachedVerdict.Of(LegVerdict.Stopped, $"{phase.Phase} exited {result.ExitCode}: something stopped it from outside before it finished")
                        : null;
                }

                // A build its own tool failed names the units it failed to build, and where its tool stops at its first
                // failures, how far it got: a unit it never reached is not one that built.
                var units = buildPhase && stopped is null && result.Stopped == PhaseStop.None && result.ExitCode != 0
                    ? adapter.FailedUnitsOf(new FailedBuild(result, phase.Arguments, request, buildDirectory, configured, _fileSystem, _platform.Current))
                    : null;

                var reached = stopped ?? result.Verdict();

                // Inside the isolation a feed's sign-in is hidden, and NuGet says a bare refusal of it.
                if (units is not null && adapter is DotnetAdapter && PhaseIsolation.Current is not null && PrivateFeed.SignInHidden(result) is { } hidden)
                {
                    reached = reached with { Detail = $"{reached.Detail}; {hidden}" };
                }

                return await FinishAsync(reached, null, units).ConfigureAwait(false);
            }

            // What an earlier build made is held to what this one has made since, and to what its rules make now: made
            // again for that, as a build from clean would have after it, or removed.
            if (found is { Files.Count: > 0 } && seen is not null)
            {
                var built = string.Equals(phase.Phase, BuildAdapters.BuildPhase, StringComparison.Ordinal);

                (holds, var again, var clean) = await SettleAsync(
                        request, buildDirectory, environment, says, found, seen, making, built, cancellationToken)
                    .ConfigureAwait(false);

                if (clean is not null)
                {
                    try
                    {
                        // Where this is stopped before it does, the next build starts from clean for it.
                        Record(buildDirectory, recorded with { Unordered = recorded.Unordered ?? clean });
                    }
                    catch (Exception ex) when (floor is not null && Filled(ex))
                    {
                        return await FinishAsync(UnderItsFloor(floor.Explains(ex, readings)), null).ConfigureAwait(false);
                    }

                    fromClean.Why = clean;

                    return null;
                }

                seen = holds?.Files;

                if (again && built)
                {
                    toRun.Enqueue(made);
                }
            }

            // What an assembler takes in is told by nothing the build recorded: asked once the build has settled, and what is not known to be of it is made again.
            if (toRun.Count == 0 && string.Equals(phase.Phase, BuildAdapters.BuildPhase, StringComparison.Ordinal))
            {
                (recordedReads, var assembledAgain) = await SettleAssembledAsync(request, buildDirectory, environment, making, cancellationToken).ConfigureAwait(false);

                if (assembledAgain)
                {
                    toRun.Enqueue(made);
                }
            }
        }

        ranThrough = true;

        var ending = floor?.Mark ?? 0;

        try
        {
            witness?.EndBuild();
        }
        catch (Exception ex) when (floor is not null && Filled(ex))
        {
            return await FinishAsync(UnderItsFloor(floor.Explains(ex, ending)), null).ConfigureAwait(false);
        }

        // Said of every build that passes, and never its verdict: what it left to is its own only where nothing else made
        // it since, which its tests are held to where they run on it.
        shared = adapter is CMakeAdapter ? NotKept(request, buildDirectory, holds) : null;

        if ((witness?.NotKept() ?? shared) is { } notKept)
        {
            _output.Warn(CommandName, $"{request.Leg}: {notKept}");
        }

        // Built: nothing it does from here on fills a disk.
        if (floor is not null)
        {
            await floor.DisposeAsync().ConfigureAwait(false);
        }

        // Nothing declared is nothing witnessed by itself: a build tool exits 0 having produced nothing often enough - a target
        // filtered out, a generator writing somewhere else - that the exit code alone is not evidence, and an empty list
        // makes the check below vacuously true rather than absent, which reads as a pass nobody performed. What the build tool itself
        // names of what this very build makes is evidence, and the build is held to that; anything else is said, never passed.
        var told = request.Project.BuildOutputs.Count > 0 ? null
            : adapter switch
            {
                CMakeAdapter => _toolchainReader.Makes(request.Project, buildDirectory, asked),
                DotnetAdapter when witness is not null => witness.Makes(),
                DartAdapter => DartAdapter.Makes(request),
                _ => BuildMakes.Untold($"{adapter.Program} names none of what it makes"),
            };

        if (told is { Why: { } untold })
        {
            BuildOutputsList.Keep(
                _fileSystem,
                new LegRecords(request.RunDirectory, request.Leg),
                buildDirectory,
                began,
                adapter switch
                {
                    CMakeAdapter => _toolchainReader.KindsIn(request.Project, buildDirectory),
                    DotnetAdapter => DotnetAdapter.KindOf,
                    _ => _ => BuiltFileKind.Unsaid,
                });

            return await FinishAsync(
                ReachedVerdict.Of(
                    LegVerdict.Unwitnessed,
                    $"project '{request.Project.Name}' declares no buildOutputs, and {untold}, so nothing established that this build "
                    + "produced anything; a zero exit code is not that evidence. Declare a file it makes, by its path in the build "
                    + "directory, in that project's entry of config.json: \"buildOutputs\": [\"bin/app\"]") with { Lacks = BuildLacks.Undeclared },
                null)
                .ConfigureAwait(false);
        }

        var unresolved = request.Project.BuildOutputs
            .Where(output => string.IsNullOrWhiteSpace(output.For(request.PlatformKey)))
            .ToList();

        if (unresolved.Count > 0)
        {
            // Every declared output must name a path here, not merely some of them. An entry that
            // resolves to nothing is dropped from the list this build is held to, so a project
            // declaring three and resolving two passes having checked two thirds of its own evidence
            // with nothing saying so, and one resolving none passes having checked nothing at all.
            // The configuration reader refuses an entry naming no path for a platform some leg
            // builds on, and a leg only runs on a host whose system it matches, so reaching here
            // means one of those two stopped holding. Refused anyway: the cost of being wrong is a
            // green build nobody witnessed, which is the whole of what buildOutputs is for.
            return await FinishAsync(
                ReachedVerdict.Of(
                    LegVerdict.Unwitnessed,
                    $"project '{request.Project.Name}' declares {ReportText.Counted(unresolved.Count, "buildOutput")} naming no "
                    + $"path for '{request.PlatformKey}', so this build would be held to fewer files than "
                    + $"the configuration declares: {string.Join("; ", unresolved)}"),
                null)
                .ConfigureAwait(false);
        }

        var expected = told?.Files.Select(path => SpeltPath.WholeOrThrow(path, buildDirectory)) ?? ExpectedOutputs(request, buildDirectory);

        if (told is null && adapter is CMakeAdapter && AnothersOutputs(config, request, buildDirectory) is { } anothers)
        {
            return await FinishAsync(ReachedVerdict.Of(LegVerdict.Unwitnessed, anothers), null).ConfigureAwait(false);
        }

        var missing = expected.Where(path => !_fileSystem.IsFileOrRaise(path)).ToList();

        if (missing.Count > 0)
        {
            // A build tool can exit 0 having produced nothing, and the tests then run against a
            // binary left over from an earlier build. Reported as unwitnessed rather than failed:
            // the build reported success, and what is missing is the evidence, not the exit code.
            return await FinishAsync(
                ReachedVerdict.Of(
                    LegVerdict.Unwitnessed,
                    told is null
                        ? $"the build exited 0 and produced none of: {string.Join(", ", missing)}"
                        : $"the build exited 0 and {missing.Count} of the {ReportText.Counted(told.Files.Count, "file")} {told.By} names for what it "
                            + $"builds are not there: {string.Join(", ", missing)}") with { Lacks = BuildLacks.Missing },
                null)
                .ConfigureAwait(false);
        }

        var (dependencies, unreadable) = recordedReads;

        if (unreadable is not null)
        {
            // Not a pass. The check exists because an object with no recorded headers is never
            // rebuilt when a header changes, and a check that could not run has established nothing
            // about that — which is what unmeasured means, and is a different fact from "clean".
            return await FinishAsync(
                ReachedVerdict.Of(
                    LegVerdict.Unmeasured,
                    $"the build succeeded and its dependency records could not be read, so nothing "
                    + $"established that its objects record the headers they include: {unreadable}"),
                null)
                .ConfigureAwait(false);
        }

        if (dependencies is { IsClean: false })
        {
            // An object with no recorded header dependencies is never rebuilt when a header it
            // includes changes, so the next build links yesterday's object and reports success.
            return await FinishAsync(
                ReachedVerdict.Of(
                    LegVerdict.Failed,
                    dependencies.Said),
                dependencies)
                .ConfigureAwait(false);
        }

        return (await FinishAsync(ReachedVerdict.Of(LegVerdict.Passed), dependencies).ConfigureAwait(false)) with
        {
            Witnessed = told?.Files ?? [],
            WitnessedBy = told?.By ?? string.Empty,

            // Said whatever the project declares: what stands there was made by no compile of this build.
            Uncompiled = adapter is DartAdapter ? DartAdapter.Makes(request).Uncompiled : null,
        };

        // Closes the guards, folds what they saw into the verdict, and records what this build was
        // built from. Local because every exit from this method has to do all three: a build that
        // returned early without closing them would leave a sampler running and report a verdict
        // nothing watched.
        async Task<BuildResult> FinishAsync(ReachedVerdict reached, NinjaDependencyReport? dependencies, FailedUnits? failedUnits = null)
        {
            // Each directory met at the name of what a build makes is said here alone, where the build has gone on from what it
            // found to its end: any of its phases can have it start from clean, which removes the build directory and makes
            // all again, and what was said before that would be false. And only where one stands there still, asked again now:
            // a rule of the build can have put a file in its place since.
            if (rebuilt is null)
            {
                foreach (var directory in making.Directories.Where(directory => _fileSystem.KindAtNameOrUnlooked(directory) == PathKind.Directory))
                {
                    SayDirectory(request, directory);
                }
            }

            var bounded = phases.Any(phase => phase.Stopped != PhaseStop.None);

            EndUnfinished(request, witness, cut: bounded || reached.Verdict == LegVerdict.Stopped || ended is { Cut: true });
            KeepLeft(request, [.. phases.SelectMany(phase => phase.Unended), .. unended]);

            // One that its bound stops from clean starts from clean again: the second in a row is said for what it is, or a
            // person would run it for ever.
            if (bounded && witness is not null && last is null)
            {
                if (stoppedClean)
                {
                    reached = reached with
                    {
                        Detail = $"{reached.Detail}; the build before it, from clean too, was stopped so as well, and the next will be: where it "
                            + $"is not hung, it needs more than {config.Defaults.StallSeconds}s from clean, so raise defaults.stallSeconds",
                    };
                }

                SayCleanStopped(request, witness);
            }

            var finishing = floor?.Mark ?? 0;
            var seen = await guards.CloseAsync(cancellationToken).ConfigureAwait(false);
            var verdict = seen.Decide(request.Leg, [reached]);
            var dead = await ReadDeadOutputsAsync(request, buildDirectory, environment, cancellationToken).ConfigureAwait(false);
            var left = Survey(buildDirectory, began, dead);

            ContentionWarnings.Write(_output, CommandName, request.Leg, seen.Contention!, config.Contention);

            // Where none is declared there is no number to hold the build to: what it left is what the next check of a path counts.
            if (config.Worktrees.PathBudgetReserve is { } declared)
            {
                WarnWhenDeeperThanTheReserve(request, left, declared, phases);
            }


            // Recorded again whatever the verdict, with the newest file the build left: the next build
            // dates its changes against that, not against the directory as it stands by then, which
            // holds whatever a test run wrote there since - ctest's own logs among it - and an edit made
            // while the tests ran would be dated behind them. A failed build leaves what it compiled as
            // surely as a passing one. Marked as unordered, with why, where anything doubted it, so the
            // next build starts from clean rather than build on objects nobody can match to a tree.
            // Contention is doubt too: a build that shared its directory once wrote no record at all, so
            // the previous build's clean one survived it, and running it again with nothing changed
            // built on top of objects this tool had just called untrustworthy.
            //
            // With what the directory came to, which is the room its next build from clean needs, and the
            // room a first build of this variant in another copy on this machine needs: see LegRoom. Only a
            // build that ran all its phases says that; one stopped part way says no more than the larger of
            // what it left and what the last whole build came to, and nothing where none did. Never where it
            // wrote none as it began: under its floor from the start, it read no tree for a record to name.
            if (recordWritten)
            {
                try
                {
                    recorded = recorded with
                    {
                        Generated = adapter is CMakeAdapter
                            ? await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, _toolchainReader.GeneratedOutside(request.Project, buildDirectory), cancellationToken).ConfigureAwait(false)
                            : recorded.Generated,
                    };

                    // Which variables its files read can be told only now, by what its own restore wrote.
                    if (tree?.Again is { } again)
                    {
                        recorded = recorded with { Given = BuildAdapters.Retold(given, Hashes(GivenBy(config, request, adapter, environment, tree, again()).Unkept)) };
                        proof = proof! with { Given = Asked(request, recorded.Given) };
                    }

                    Record(buildDirectory, recorded with
                    {
                        Unordered = recorded.Unordered ?? Unordered(phases, seen, guards.Opening) ?? witness?.MadeOfAnother(),
                        Newest = left.Newest,
                        Bytes = ranThrough ? left.Bytes : cameTo is { } whole && left.Bytes is { } part ? Math.Max(whole, part) : null,

                        // As long as the names are now, once the build ran through: a longer one an earlier build recorded is no measure of this one.
                        Deepest = left.Unreadable is not null ? null
                            : Math.Max(left.Deepest.Length, left.Leftover.Length) is var longest && ranThrough ? longest
                            : wentTo is { } before ? Math.Max(before, longest) : null,
                        Unsaid = holds is null ? making.Unsaid : Kept(making.Unsaid, holds.Files).ToDictionary(StringComparer.Ordinal),
                    });
                    (proof is null ? null : proof with { Verdict = Verdicts.Display(verdict.Verdict), Configured = recorded.Configured, NotKept = shared })
                        ?.Write(_fileSystem, request.TreeRoot, buildDirectory);

                    // Only now: until the record says that this build finished, the next one takes it for one that did not,
                    // and looks for what it found.
                    if (ranThrough && found is not null)
                    {
                        FilesFound.Forget(_fileSystem, request.TreeRoot, buildDirectory);
                    }
                }
                catch (Exception ex) when (floor is not null && Filled(ex))
                {
                    // A build stopped for want of room may have none left for its record: the one it wrote as it began
                    // stands, as it does for a build stopped part way any other way.
                    _ = floor.Explains(ex, finishing);
                    _output.Warn(
                        CommandName,
                        $"{request.Leg}: the record of what it built could not be written with this little room, so the one it wrote as it began "
                        + $"stands: {KnownCauses.Words(ex).TrimEnd('.')}");
                }
            }

            // The units and the digest only where the build's failure is the verdict: one a moving tree or a shared
            // directory outranked was a build of a tree that never existed, and what it failed says nothing of the code.
            // The digest is the failing phase's log read by the parsers its toolchain chose, so a red build's line starts
            // from what the compiler already said instead of a tail searched for it.
            var failing = verdict.Verdict == LegVerdict.Failed ? PhaseResult.LastFailing(phases) : null;

            return new BuildResult(verdict, buildDirectory, phases, rebuilt, dependencies)
            {
                Compilers = compilers,
                FailedUnits = failing is null ? null : failedUnits,
                Digest = failing is null
                    ? null
                    : PhaseDigest.Of(
                        failing.Output,
                        failing.ProgramExit,
                        PhaseParsers.ForBuild(config, request.Project.Type, request.Variant.Toolchain),
                        new DigestTree(request.TreeRoot, failing.WorkingDirectory, _fileSystem, config.Worktrees.Root)),
            };
        }
    }

    /// <summary>
    /// Warns when this build produced a path deeper below its build directory than
    /// worktrees.pathBudgetReserve declares, naming both numbers.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="left">What it left in its build directory.</param>
    /// <param name="reserve">What worktrees.pathBudgetReserve declares.</param>
    /// <param name="phases">The phases it ran, which say whether its dates can be ordered at all.</param>
    /// <remarks>
    /// What keeps the reserve honest. It is a number somebody measured once, against whatever the
    /// build produced then; headers grow deeper and generators rename what they write, and nothing
    /// else would notice until a worktree's build failed with compile errors in files it never
    /// touched. A check of a path counts the longer of the two (<see cref="Worktrees.PathReserves"/>), but on this machine
    /// alone, where the build was made: the number declared is what every other goes by. Measured after every build, from the files the build itself left, and said when it
    /// could not be measured rather than taken as fine.
    /// </remarks>
    private void WarnWhenDeeperThanTheReserve(BuildRequest request, Left left, int reserve, IReadOnlyList<PhaseResult> phases)
    {
        if (left.Unreadable is { } unreadable)
        {
            _output.Warn(
                CommandName,
                $"{request.Leg}: the deepest path this build produced could not be measured, so "
                + $"worktrees.pathBudgetReserve was not checked against it: {unreadable}");

            return;
        }

        // Left out of the check, and noted rather than warned about: a new worktree's build directory starts
        // from clean and never holds an output no target produces any more, so the reserve has nothing to answer
        // for it. Said only where one is deeper than the reserve - where the check would have warned - so a
        // directory whose dead outputs harm nothing stays quiet. What a phase of this build left no rule making is
        // gone by now (SettleAsync), so one here was dead as the build began: left by a configure run outside this
        // tool, as the user's own in this directory, which nothing says a rule ever made. Of those the harness
        // removes nothing: ninja does, asked.
        if (left.DeadDeepest.Length > reserve)
        {
            _output.Info(
                CommandName,
                $"{request.Leg}: {ReportText.Counted(left.DeadCount, "output")} below this build directory are ones no target of this build "
                + $"produces any more, the deepest {left.DeadDeepest.Length} characters long ('{left.DeadDeepest}'), past the "
                + $"{reserve} worktrees.pathBudgetReserve declares; they were left out of that check, since a new "
                + "worktree's build never holds them, and 'ninja -t cleandead' in this build directory removes them.");
        }

        // Which build wrote a file is read from its date, and a clock that stepped during this one puts
        // that beyond saying: an object stamped inside the step can date before a build that preceded it.
        // Said as not checked, rather than guessed at, because both readings are actionable and wrong.
        if (phases.FirstOrDefault(phase => phase.ClockStepped) is { } stepped)
        {
            var longest = left.Deepest.Length >= left.Leftover.Length ? left.Deepest : left.Leftover;

            if (longest.Length > reserve)
            {
                _output.Warn(
                    CommandName,
                    $"{request.Leg}: the deepest path below this build directory is {longest.Length} characters "
                    + $"long ('{longest}'), and worktrees.pathBudgetReserve declares {reserve}. This build's "
                    + $"'{stepped.Phase}' phase spanned a clock step, so whether this build wrote it cannot be told "
                    + "from its date.");
            }

            return;
        }

        // The budget is about what a build directory can come to hold, so the deepest path in it is the
        // measure whether this build wrote it or an earlier one did: an object no longer recompiled is
        // still there, and still as long, when a worktree is created against the reserve.
        var deepest = left.Deepest.Length >= left.Leftover.Length ? left.Deepest : left.Leftover;

        if (deepest.Length <= reserve)
        {
            return;
        }

        // Whether this build wrote it is said, and nothing more is claimed. An incremental build recompiles
        // almost nothing, so most of what is there is older than it every time; a date cannot tell an object
        // of a target that still exists from one of a target renamed away, and a consumer was told to raise
        // the reserve for an object that no target owned - which their own budget arithmetic had no room for.
        //
        // Where ninja has said which outputs no target produces any more, this is none of them: a target this
        // build had no reason to rebuild wrote it, or something that is no target's output - configure, a test.
        var whose = left.Deepest.Length >= left.Leftover.Length
            ? "this build wrote it"
            : left.NinjaAnswered
                ? "this build did not write it, and ninja counts it among no target's dead outputs, so it is a target "
                    + "this build had no reason to rebuild, or a file something other than a target wrote, such as "
                    + "configure or a test"
                : "this build did not write it, so it is either a target this build had no reason to rebuild, or "
                    + "one that no longer exists - if no target owns it, start this variant's build directory from "
                    + "clean instead";

        _output.Warn(
            CommandName,
            $"{request.Leg}: the deepest path below this build directory is {deepest.Length} characters long "
            + $"('{deepest}'), and worktrees.pathBudgetReserve declares {reserve}. {char.ToUpperInvariant(whose[0])}{whose[1..]}. "
            + $"Raise the reserve to at least {deepest.Length} where a target owns that path, or a worktree "
            + "created against it may not leave its build room.");
    }

    /// <summary>What a build left in its directory, as one walk of it found.</summary>
    /// <param name="Deepest">
    /// The longest path below the directory that this build wrote, as the host spells it; empty where it
    /// wrote none. Where the walk was not given when the build began, every path counts as its own.
    /// </param>
    /// <param name="Newest">
    /// The newest file in it, relative to it with forward slashes, and when it was written;
    /// <see langword="null"/> where it holds nothing or could not be read.
    /// </param>
    /// <param name="Unreadable">Why the directory could not all be read, where it could not.</param>
    /// <param name="Leftover">
    /// The longest path below the directory that this build did not write, as the host spells it; empty
    /// where every path is this build's, or where the walk was not given when the build began.
    /// </param>
    /// <param name="Bytes">
    /// What the files in it hold, together; <see langword="null"/> where it could not all be read.
    /// </param>
    /// <param name="DeadDeepest">
    /// The longest path below the directory that ninja says no target of this build produces any more, as the
    /// host spells it; empty where it says of none. Counted in neither <paramref name="Deepest"/> nor
    /// <paramref name="Leftover"/>.
    /// </param>
    /// <param name="DeadCount">How many such outputs are there.</param>
    /// <param name="NinjaAnswered">
    /// Whether ninja said which outputs no target produces any more, so a leftover it did not name is one a
    /// target of this build, or something other than a target, wrote.
    /// </param>
    private sealed record Left(
        string Deepest,
        WrittenFile? Newest,
        string? Unreadable,
        string Leftover = "",
        long? Bytes = 0,
        string DeadDeepest = "",
        int DeadCount = 0,
        bool NinjaAnswered = false);

    /// <summary>
    /// Walks <paramref name="buildDirectory"/> once for what is in it: the deepest path below it and the
    /// newest file.
    /// </summary>
    /// <remarks>
    /// Every file, rather than the declared outputs or the record written last. A host whose clock
    /// steps forward for a moment and back - measured, 25 seconds for 200 milliseconds - stamps what
    /// it writes in that moment ahead of what it writes after, and a phase that starts and ends
    /// outside the step measures no drift: an object compiled in one is dated after the binary linked
    /// from it and after the record. An input is newer than every output only if it is newer than
    /// this. Each file is dated by when it was written there, and a link as itself, never as what it
    /// points at: a build that links its test data in from the source tree would otherwise date every
    /// edit to that data against the edit itself. A directory reached through a link is never walked.
    /// </remarks>
    /// <param name="buildDirectory">The directory to walk.</param>
    /// <param name="began">
    /// When this build began touching the directory, which sorts what it wrote from what it found, or
    /// <see langword="null"/> to take every path as this build's - for a walk made for the newest file
    /// alone, where nothing asks which build wrote it.
    /// </param>
    /// <param name="dead">
    /// What ninja says no target of this build produces any more, counted apart from both; or
    /// <see langword="null"/> where nothing was asked.
    /// </param>
    private Left Survey(string buildDirectory, DateTime? began = null, NinjaDeadOutputs? dead = null)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(buildDirectory))
        {
            return new Left(string.Empty, null, null);
        }

        // A filesystem that dates coarsely - FAT to two seconds - can stamp a file this build wrote just
        // before the instant recorded. Counted as this build's, because "raise the reserve" is the
        // actionable warning of the two and the one that must not be missed.
        var mine = began?.AddSeconds(-2);
        var deepest = string.Empty;
        var leftover = string.Empty;
        var deadDeepest = string.Empty;
        var deadCount = 0;
        var bytes = 0L;
        WrittenFile? newest = null;

        // As ninja canonicalizes a path, and compared as this file system compares names: ninja names an output
        // as its manifest does, below the build directory or absolute.
        var paths = dead is { Answered: true, Paths.Count: > 0 } ? PathCase.In(_fileSystem, buildDirectory) : null;
        var deadPaths = paths is null
            ? null
            : dead!.Paths
                .Select(path => Path.IsPathRooted(path) && SpeltPath.Whole(path, buildDirectory) is { } whole
                    ? SpeltPath.Relative(buildDirectory, whole, PathCase.ComparisonOf(paths))
                    : path)
                .Select(NinjaManifest.Normalize)
                .ToHashSet(paths);

        try
        {
            foreach (var file in _fileSystem.EnumerateWrittenFiles(buildDirectory))
            {
                var below = SpeltPath.Relative(buildDirectory, file.Path, StringComparison.Ordinal);

                if (BuildRecord.Holds(below))
                {
                    continue;
                }

                bytes += file.Length;

                if (deadPaths?.Contains(NinjaManifest.Normalize(below)) == true)
                {
                    deadCount++;

                    if (below.Length > deadDeepest.Length)
                    {
                        deadDeepest = below;
                    }
                }
                else if (mine is null || file.LastWriteTimeUtc >= mine)
                {
                    if (below.Length > deepest.Length)
                    {
                        deepest = below;
                    }
                }
                else if (below.Length > leftover.Length)
                {
                    leftover = below;
                }

                if (newest is null || file.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                {
                    newest = new WrittenFile(PathContainment.Forward(below), file.LastWriteTimeUtc);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new Left(string.Empty, null, ex.Message, Bytes: null);
        }

        return new Left(deepest, newest, null, leftover, bytes, deadDeepest, deadCount, dead?.Answered ?? false);
    }

    /// <summary>
    /// Why this variant must start from clean because a compiler CMake identified for it is not what is
    /// at its path now, or <see langword="null"/> where each is as CMake identified it or could not be
    /// asked.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">Where it builds.</param>
    /// <param name="environment">The environment its phases start in, a developer environment's among it.</param>
    /// <param name="cancellationToken">Stops a compiler being asked.</param>
    /// <remarks>
    /// CMake identifies a cached compiler once, when the directory is first configured, and loads that
    /// record on every configure after; a build system has no edge on the compiler itself. So a compiler
    /// updated in place - the same path, another version, as a Visual Studio update rewrites cl.exe where
    /// it stands - builds in a directory still recorded as the old one's, and a consumer's first build
    /// after one failed every precompiled header it had with C1853, "from a different version of the
    /// compiler". Only a directory configured afresh identifies it again. A compiler that cannot be asked
    /// is said and passed over: the question exists to name the cause of a failure the build would show
    /// anyway, and one that cannot be put is no reason to discard a warm directory.
    /// </remarks>
    private async Task<string?> CompilerReplacedAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        var (identified, unread) = _toolchainReader.Identified(buildDirectory);

        foreach (var why in unread)
        {
            _output.Warn(CommandName, $"{request.Leg}: whether a compiler changed since CMake identified it could not be asked: {why}");
        }

        foreach (var compiler in identified)
        {
            var answer = await _compilerVersions
                .AskAsync(compiler, new LegRecords(request.RunDirectory, request.Leg).Directory, environment, request.ProgramDirectories, Said(request), Told(request), cancellationToken)
                .ConfigureAwait(false);

            // An id whose version this build does not know how to put together, as CMake's own formula does,
            // or no id at all, as CMake records a compiler it could not identify.
            if (answer is null)
            {
                continue;
            }

            // The id and the version, where CMake recorded one: a record may identify a kind and leave its version out.
            var identity = string.Join(' ', new[] { compiler.Id, compiler.Version }.Where(part => part.Length > 0));
            var identifiedAs = $"CMake identified {compiler.Language}'s compiler, '{compiler.Program}', as {identity}";

            if (answer.Replaced is { } replaced)
            {
                return $"a changed compiler: {identifiedAs}, and {replaced}; CMake identifies a cached compiler once, so "
                    + "only a directory configured afresh builds with what is there now";
            }

            if (answer.Unanswered is { } unanswered)
            {
                _output.Warn(
                    CommandName,
                    $"{request.Leg}: whether {compiler.Language}'s compiler is still the {identity} CMake identified could not "
                    + $"be asked: {unanswered}");

                continue;
            }

            if (!string.Equals(answer.Version, compiler.Version, StringComparison.Ordinal))
            {
                return $"a changed compiler: {identifiedAs}, and it is {answer.Version} now; CMake identifies a cached "
                    + "compiler once, so only a directory configured afresh builds with it";
            }
        }

        return null;
    }

    /// <summary>
    /// Why <paramref name="buildDirectory"/> starts from clean because the build that last ran there recorded another
    /// variant than <paramref name="request"/>'s (<see cref="BuildRecord.Variant"/>), or <see langword="null"/> where it
    /// recorded this one, or none.
    /// </summary>
    /// <remarks>
    /// A tree's own build directory is named by its variant, and its record names that variant always. A mutation
    /// worker's is named by the variant's key (<see cref="Mutations.WorkerFamily.BuildDirectoryOf"/>), which two variants
    /// of one tree whose names come to one key share: the record is then what says whose its objects are.
    /// </remarks>
    private string? AnotherVariant(BuildRequest request, string buildDirectory)
        => BuildRecord.VariantIn(_fileSystem, buildDirectory) is { } built
            && !string.Equals(built, request.Variant.DirectoryName, StringComparison.Ordinal)
            ? $"another variant's build: the last build here was of '{built}', and this one is of '{request.Variant.DirectoryName}'"
            : null;

    /// <summary>
    /// Whether this variant must be rebuilt from clean, and why; with the snapshot of its inputs the
    /// decision took, where it took one, for the guards to open with where the directory is kept.
    /// </summary>
    /// <remarks>
    /// Ninja, Make and MSBuild decide what is stale by ordering timestamps, which a stepped clock
    /// defeats without a word: an object stamped during a forward step looks newer than a source
    /// edited just after it. Twelve conditions rebuild the variant from clean here, and the ledger
    /// names which. Two more are asked before this is, and this is not asked where either holds, since
    /// no record of the tree answers for them: the last build in the directory was of another variant
    /// (<see cref="AnotherVariant"/>), whose objects are that variant's whatever the tree did; and a
    /// compiler CMake identified is not what is at its path now (<see cref="CompilerReplacedAsync"/>).
    /// And three more of a CMake build after it, where nothing here does: a source it generates outside
    /// its directory is not as it left it (<see cref="GeneratedOtherwiseAsync"/>); a file it is
    /// configured by changed, and a build that this one runs keeps a cache that nothing makes again, or
    /// what it no longer makes is not told (<see cref="CachesIn"/>); and a file came, or is gone, and
    /// what that leaves in doubt is not told, or this build would not make all of it again
    /// (<see cref="GoOnAsync"/>). And what a build that goes on makes, or no longer makes, can have it
    /// start from clean as it runs (<see cref="SettleAsync"/>).
    /// <para>
    /// Six are answers. The previous build was marked unordered: a phase spanned a clock step, an
    /// input could not be read as it began, its inputs moved while it ran, something else may have
    /// used its directory, or MSBuild made one thing there of more than one project
    /// (<see cref="MSBuildWitness.MadeOfAnother"/>). Or it was given otherwise than this one is, in something its build system
    /// does not wholly work out again (<see cref="GivenOtherwise"/>). Or what there is to build is said
    /// otherwise, and the build system keeps what it made by what was said before
    /// (<see cref="IBuildAdapter.KeepsWhatDefinitionsMade"/>). Or an input that changed since that
    /// build began is dated no later than the newest file it left, which is what a stepped clock
    /// leaves, and a tool that keeps a file's old time, and what a build system comparing timestamps
    /// could miss; or a link leads elsewhere, of which it asks the same date. Or a file is gone, and
    /// the directory holds one with its name and a size it had (<see cref="StillThere"/>).
    /// </para>
    /// <para>
    /// Six are the absence of an answer, and rebuild for that reason alone: a .NET build there was cut, so
    /// what it made cannot be told (<see cref="MSBuildWitness.WhyUntold"/>); there is no record to
    /// compare - one that holds no fingerprint or says nothing of what its build was given, or none at
    /// all beside files a build left, or what this build is given cannot all be told - there is no
    /// set to compare because the tracked files could not be listed, or the last build recorded no
    /// list of the tree's; an input could not be read, a changed input could not be dated, or the
    /// directory could not be read: for its newest file, after a build that never finished, for a
    /// file that is gone, or for whether it holds anything, where it holds no record.
    /// None of them says the tree held still, and a stale binary reported as a pass is the one price
    /// an incremental build must never pay. A directory that holds nothing, or is not there, has
    /// nothing to discard.
    /// </para>
    /// <para>
    /// An input changed since, and dated since, is the build system's to act on, and nothing here
    /// rebuilds for it. Dated after everything that build left, it is newer than every output that
    /// reads it, which is the question the build system asks; and a CMake project is configured on
    /// every build, so what its configure reads is read again. An output made from a file its rule
    /// does not name - a custom command reading a file it lists in no DEPENDS - is outside that
    /// question, and is remade when its rule is; and what its cache holds of what its files said
    /// before goes as they change, with nothing else. Rebuilding from clean for every change was the first
    /// answer, and it put a consumer through 1,186 steps from nothing for one edit to one input - a
    /// build that ran past its caller's time limit and left the directory half built for whatever
    /// read it next.
    /// </para>
    /// <para>
    /// A build that finished recorded the newest file it left, and its guards vouched for the tree
    /// while it ran. One that never finished - failed hard, or stopped - recorded neither, so its
    /// directory is read for its newest file, and an input written again since it began counts as
    /// changed, its content though it held: a stash and its pop leave one exactly as it was, having
    /// let the compiler read something else in between. An input deleted since is the build
    /// system's, which sees an input gone without asking its date; and one the record never held -
    /// new to the set since, as a file first committed after the build that compiled it is - is judged
    /// by the build system alone, as every file outside the set is. Neither is said of those that say
    /// what there is to build, where it keeps what it made by them.
    /// </para>
    /// <para>
    /// The order matters and is the reason the input set can be narrowed at all. The unordered mark
    /// is read first, so a host whose clock moves rebuilds from clean whatever the set says; what is
    /// left is builds where no step occurred, and there the build system's own dependency graph is
    /// authoritative.
    /// </para>
    /// </remarks>
    private async Task<(string? Rebuilt, InputSnapshot? Taken)> DecideCleanRebuildAsync(
        BuildRequest request,
        string buildDirectory,
        IBuildAdapter adapter,
        IReadOnlyDictionary<string, string> given,
        TreeSays? tree,
        IReadOnlyList<string> inputs,
        string? unlistable,
        CancellationToken cancellationToken)
    {
        if (BuildRecord.In(_fileSystem, buildDirectory) is not { } previous)
        {
            return (Unaccounted(buildDirectory), null);
        }

        if (previous.Unordered is { } unordered)
        {
            return (unordered, null);
        }

        // A build killed part way marked nothing as it went: found now, before this one is built on what it left.
        if (WitnessOf(request, adapter)?.WhyUntold() is { } untold)
        {
            return (untold, null);
        }

        if (GivenOtherwise(previous.Given, given) is { } otherwise)
        {
            return (otherwise, null);
        }

        if (previous.Contents.Count == 0)
        {
            // Either the record predates fingerprinting or nothing could be fingerprinted when it
            // was written. Neither says the tree held still, and reading it as though it did is how
            // a stepped clock gets to hand the tests yesterday's object.
            return ("no record to compare: the previous build recorded no input fingerprint - git tracked "
                + "none of its inputs, or it predates fingerprinting - so nothing here can say the tree held "
                + "still", null);
        }

        if (unlistable is not null)
        {
            return ($"no set to compare: {unlistable}", null);
        }

        var current = await _fingerprints.TakeAsync(request.TreeRoot, inputs, cancellationToken).ConfigureAwait(false);

        if (current.Unreadable.Count > 0)
        {
            return ($"an unreadable input: '{current.Unreadable[0].Path}' could not be read, so "
                + "nothing here can say the tree held still", current);
        }

        // Content decides what changed, which holds whatever the clock did; a date decides whether the
        // build system can see it.
        return (ChangedSinceRecord(request, previous, current, tree, adapter.KeepsWhatDefinitionsMade, buildDirectory), current);
    }

    /// <summary>What MSBuild says of the build <paramref name="request"/> asks for; <see langword="null"/> where <paramref name="adapter"/> is another build system's.</summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="adapter">What builds it.</param>
    private MSBuildWitness? WitnessOf(BuildRequest request, IBuildAdapter adapter)
        => adapter is DotnetAdapter
            ? new MSBuildWitness(_fileSystem, request.TreeRoot, request.BuildDirectory, DotnetAdapter.Built(request.TreeRoot, request.Project))
            : null;

    /// <summary>What a build has had made again that a build tool can miss.</summary>
    /// <param name="paths">How paths compare where it builds.</param>
    private sealed class Making(StringComparer paths)
    {
        /// <summary>What it has removed, whole: each once at most.</summary>
        public HashSet<string> Removed { get; } = new(paths);

        /// <summary>
        /// Each file that changed as its build phase ran and that all which reads it has been made again for, whole: each
        /// once at most. The build directory, for what changed there at all.
        /// </summary>
        public HashSet<string> MadeFor { get; } = new(paths);

        /// <summary>Each object of an assembler's source it has had made again once its build had run, whole, with what each file its assembler takes in held right before.</summary>
        public Dictionary<string, IReadOnlyDictionary<string, string>> Assembled { get; } = new(paths);

        /// <summary>What <see cref="BuildRecord.Unsaid"/> is now.</summary>
        public Dictionary<string, HeldContent> Unsaid { get; } = new(StringComparer.Ordinal);

        private readonly HashSet<string> _met = new(paths);
        private readonly List<string> _directories = [];

        /// <summary>
        /// Each directory it has met at the name of what a build makes, whole, once, in the order met: held until the build
        /// ends, which says each there still, only where it went on from what it found all the way (<see cref="Meet"/>).
        /// </summary>
        public IReadOnlyList<string> Directories => _directories;

        /// <summary>Holds <paramref name="directory"/>, met at the name of what a build makes, once however often it is met.</summary>
        /// <param name="directory">The directory, whole.</param>
        public void Meet(string directory)
        {
            if (_met.Add(directory))
            {
                _directories.Add(directory);
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="output"/>, which a build here makes, stands at its name, for what is decided by it - whether it
    /// is in doubt, removed to be made again, or dated: a file, or a link wherever it leads, to nothing too, which goes as
    /// itself and is dated as itself (<see cref="LookedFiles.WrittenAtName"/>); or may, where the look failed, never taken for
    /// one that is gone (<see cref="LookedFiles.KindAtNameOrUnlooked"/>). A directory there is no output that stands: it is
    /// never removed, dated, nor said to be made again, and is held (<see cref="Making.Meet"/>) until the build ends, which
    /// says it once where it went on from what it found all the way, left as it stands. Every filter of what a build made
    /// asks it, or its judgement alone (<see cref="LookedFiles.IsAnOutputThatStands"/>), so one output is judged one way in one build.
    /// </summary>
    /// <param name="making">What this build has had made again, and the directories it has met.</param>
    /// <param name="output">What a build makes, whole.</param>
    private bool OutputStands(Making making, string output)
    {
        var kind = _fileSystem.KindAtNameOrUnlooked(output);

        if (kind == PathKind.Directory)
        {
            making.Meet(output);
        }

        return LookedFiles.IsAnOutputThatStands(kind);
    }

    /// <summary>Says a directory met at the name of what a build makes, and there still, as a build that went on from what it found ends.</summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="output">The directory, whole.</param>
    private void SayDirectory(BuildRequest request, string output)
        => _output.Info(
            CommandName,
            $"{request.Leg}: '{Below(request.BuildDirectory, output)}', which a build here makes, is a directory as the build ends: the harness left it as it stands, and removed nothing of it to have it made again");

    /// <summary>
    /// What of <paramref name="unsaid"/> is kept beside <paramref name="files"/> (<see cref="BuildRecord.Unsaid"/>): of each file
    /// that is there, and that a step there reads. Nothing is made of one that is gone, or that nothing reads any more.
    /// </summary>
    private static IEnumerable<KeyValuePair<string, HeldContent>> Kept(IReadOnlyDictionary<string, HeldContent> unsaid, FilesFound files)
        => unsaid.Where(file => files.Held.ContainsKey(file.Key));

    /// <summary>What a build directory of CMake's holds, and the builds that are in it.</summary>
    /// <param name="Files">What it holds.</param>
    /// <param name="Builds">The builds there.</param>
    /// <param name="Paths">How paths compare there.</param>
    /// <param name="Real">Where they lead.</param>
    private sealed record Taken(FilesFound Files, CMakeBuilds Builds, StringComparer Paths, RealPaths Real)
    {
        /// <summary>Each file there, as it is listed, by any spelling of it.</summary>
        public ILookup<string, string> Listed { get; } = Files.Files.Keys.ToLookup(file => file, Paths);

        /// <summary>What each build has compiled, by its directory, where it has been asked.</summary>
        public Dictionary<string, IReadOnlyList<CompileRead>?> Compiled { get; } = new(Paths);

        /// <summary>Whether <paramref name="file"/> is there as <paramref name="then"/> says it was (<see cref="FilesFound.IsAsIn"/>).</summary>
        public bool IsAsIn(FilesFound then, string file) => Listed[file].Any(listed => Files.IsAsIn(then, listed));
    }

    /// <summary>
    /// What says that builds below the leg's own were run, or configured first, which is removed so that what runs them does
    /// so again: their own build tools see to the rest.
    /// </summary>
    /// <param name="Says">Each that says so, whole, there or not.</param>
    /// <param name="Why">What changed, as it is said.</param>
    private sealed record RunAgain(IReadOnlyCollection<string> Says, string Why);

    /// <summary>
    /// What a build that goes on from the last ones here finds of them, with what they made that this one is to make again
    /// removed, and the caches that are to be; or why to start from clean: what there is cannot be told, or this build would
    /// not make all of it again.
    /// </summary>
    private async Task<(string? Rebuilt, IReadOnlyList<string> Caches, FilesFound? Found)> GoOnAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyCollection<string> says,
        BuildRecord last,
        TreeSays tree,
        (string Why, bool Changed)? outdated,
        Making making,
        CancellationToken cancellationToken)
    {
        Taken now;

        try
        {
            now = Take(request, buildDirectory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ($"an unreadable build directory: what it holds, and what its rules make there, could not be read: {ex.Message.TrimEnd('.')}", [], null);
        }

        // As a link, or as something that is none.
        if (Differing(DirectoryLinks(last.Links), DirectoryLinks(tree.Links)).FirstOrDefault() is { } linked)
        {
            return ($"a link to a directory that came, or is gone: '{linked}', and nothing lists what can be found below one", [], null);
        }

        try
        {
            var caches = outdated is { } kept ? CachesIn(request, buildDirectory, now.Builds, kept, making) : (null, []);

            if (caches.Rebuilt is not null)
            {
                return (caches.Rebuilt, [], null);
            }

            now = await HeldInAsync(request, environment, now, cancellationToken).ConfigureAwait(false);

            var found = now.Files;
            var unfinished = FilesFound.In(_fileSystem, request.TreeRoot, buildDirectory);
            var (came, gone, edited) = Since(request, last, tree, unfinished is not null);

            if (await InDoubtAsync(request, buildDirectory, environment, says, now, came, gone, _ => true, making, cancellationToken).ConfigureAwait(false) is not { } doubted)
            {
                return ($"what its compiles read is not told: {HowChanged(request, now.Paths, came.Concat(gone).Min(StringComparer.Ordinal)!, came, gone)}, which one "
                    + "of them may include or ask for, and what they read is told where ninja or make built it, and CMake's cache "
                    + "says so", [], null);
            }

            doubted = [.. doubted.Concat(await AssembledOtherwiseAsync(request, buildDirectory, making, cancellationToken).ConfigureAwait(false)).DistinctBy(one => one.Output, StringComparer.Ordinal)];

            var (clean, again) = await OutdatedByTreeAsync(request, environment, now, tree, came, gone, edited, making, cancellationToken).ConfigureAwait(false);
            RunAgain? since = null;

            if (clean is null && unfinished is not null)
            {
                (clean, var doubtedSince, since) = await DoubtedSinceAsync(
                        request, buildDirectory, environment, says, unfinished, unfinished, now, making, built: false, cancellationToken)
                    .ConfigureAwait(false);
                doubted = [.. doubted.Concat(doubtedSince).DistinctBy(one => one.Output, StringComparer.Ordinal)];
                found = found with { Made = [.. found.Made.Union(unfinished.Made, StringComparer.Ordinal)] };
            }

            if ((clean ?? NotMadeAgain(buildDirectory, doubted)) is { } rebuilt)
            {
                return (rebuilt, [], null);
            }

            // Before this build's record says what is in the tree now: one that is stopped first leaves the last one's, by
            // which the next finds them again.
            Remove(request, buildDirectory, doubted, making);
            Remove(request, again);
            Remove(request, since);

            // What one that did not finish wrote can be what was made since is of, or not. Nothing is made of one that is gone,
            // or that nothing reads any more, and one that comes back can be read by what was not.
            foreach (var (file, held) in Kept(last.Unsaid, found).Where(_ => unfinished is null))
            {
                making.Unsaid[file] = held;
            }

            return (null, caches.Removed, found);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return ($"what was built here could not be told, or what is to be made again removed: {ex.Message.TrimEnd('.')}", [], null);
        }
    }

    /// <summary>Each of <paramref name="links"/> that leads to a directory: one to a file is a file of the tree, and one to nothing leads to none.</summary>
    private static Dictionary<string, string> DirectoryLinks(IReadOnlyDictionary<string, string> links)
        => links
            .Where(link => link.Value.EndsWith(BuildRecord.ToDirectory, StringComparison.Ordinal))
            .ToDictionary(link => link.Key, _ => string.Empty, StringComparer.Ordinal);

    /// <summary>
    /// Holds what earlier builds made, as <paramref name="found"/> says this one found it, to what is there after a phase
    /// that passed: what is there now, and whether any of what they made was removed, for this build to make again; or why
    /// to start from clean instead.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="environment">What its phases are given.</param>
    /// <param name="says">What it was given that names directories.</param>
    /// <param name="found">What this build found as it began.</param>
    /// <param name="seen">What was there before the phase.</param>
    /// <param name="making">What this build has had made again, which this adds to.</param>
    /// <param name="built">Whether the phase ran the leg's own build tool, and not only its configure.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <remarks>
    /// What no rule makes any more stands, as no build tool removes it: an object that nothing is made of now is removed, as
    /// its source could come back; and anything else can be read, run or asked for by name, so what was made beside it, or
    /// configured by it, can be of it.
    /// </remarks>
    private async Task<(Taken? Now, bool Again, string? Clean)> SettleAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyCollection<string> says,
        FilesFound found,
        FilesFound seen,
        Making making,
        bool built,
        CancellationToken cancellationToken)
    {
        try
        {
            var now = Take(request, buildDirectory);
            var made = now.Files.Made.ToHashSet(now.Paths);
            var before = found.Made.ToHashSet(now.Paths);
            var unmade = now.Files.Files.Keys.Where(file => before.Contains(file) && !made.Contains(file)).Order(StringComparer.Ordinal).ToList();

            if (unmade.Find(file => !CMakeBuilds.IsCMakesOwn(buildDirectory, file)) is { } stands)
            {
                return (now, false, $"what no rule makes any more: '{Below(buildDirectory, stands)}' is there as an earlier build made it, for "
                    + "whatever reads, runs or looks for it");
            }

            now = await HeldInAsync(request, environment, now, cancellationToken).ConfigureAwait(false);

            var (clean, doubted, again) = await DoubtedSinceAsync(
                    request, buildDirectory, environment, says, found, seen, now, making, built, cancellationToken)
                .ConfigureAwait(false);

            if ((clean ?? NotMadeAgain(buildDirectory, doubted)) is { } why)
            {
                return (now, false, why);
            }

            Remove(request, buildDirectory, doubted, making);
            Remove(request, again);

            foreach (var file in unmade)
            {
                UnfollowedFiles.Delete(_fileSystem, request.TreeRoot, file);
            }

            return (now, doubted.Count > 0 || again is not null, null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return (null, false, $"what this build made could not be told, nor whether what was compiled before would include it: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// What was made before <paramref name="now"/> was taken, and may come to something else for what is not as it was
    /// <paramref name="seen"/>: what may find what came since, or asked for what is gone, where it was made before
    /// <paramref name="found"/> was taken (<see cref="InDoubtAsync"/>); and what is made of what changed
    /// (<see cref="OutdatedSinceAsync"/>). Nothing where what was made is not told, of what neither ninja nor make built. Or
    /// why to start from clean. What is made since <paramref name="found"/> is as a build from clean makes it, where what it
    /// can find is made before it: where nothing says which comes first, either can.
    /// </summary>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    private async Task<(string? Clean, IReadOnlyList<Doubt> Doubted, RunAgain? Again)> DoubtedSinceAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyCollection<string> says,
        FilesFound found,
        FilesFound seen,
        Taken now,
        Making making,
        bool built,
        CancellationToken cancellationToken)
    {
        if (found.Files.Count == 0)
        {
            return (null, [], null);
        }

        if (Differing(seen.Links, now.Files.Links).FirstOrDefault() is { } link)
        {
            return ($"a link to a directory that came, is gone or leads elsewhere: '{Below(buildDirectory, link)}' is not as it was "
                + "while what is there was made, and nothing lists what can be found below one", [], null);
        }

        var doubted = await InDoubtAsync(
                request,
                buildDirectory,
                environment,
                says,
                now,
                In(now.Files, notIn: seen),
                In(seen, notIn: now.Files),
                IsEarlier,
                making,
                cancellationToken)
            .ConfigureAwait(false) ?? [];
        var (clean, outdated, again) = await OutdatedSinceAsync(request, environment, found, seen, now, making, built, cancellationToken).ConfigureAwait(false);

        return (clean, [.. doubted.Concat(outdated).DistinctBy(one => one.Output, StringComparer.Ordinal)], again);

        HashSet<string> In(FilesFound one, FilesFound notIn)
            => one.Files.Keys
                .Where(file => !notIn.Files.ContainsKey(file) && !CMakeBuilds.IsCMakesOwn(buildDirectory, file) && !making.Removed.Contains(file))
                .ToHashSet(StringComparer.Ordinal);

        // One that is not listed, as it is outside the directory or below a link, can be any build's.
        bool IsEarlier(string output) => !now.Listed.Contains(output) || (!making.Removed.Contains(output) && now.IsAsIn(found, output));
    }

    /// <summary>
    /// What <paramref name="buildDirectory"/> holds, but for what is the harness's, and each source its build generates
    /// elsewhere, with how long each is, a link as itself wherever it leads, to nothing too, in both; where each link to a
    /// directory there leads; and the builds in it, with what their rules make. Not what each holds
    /// (<see cref="HeldInAsync"/>).
    /// </summary>
    /// <exception cref="IOException">Something there could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read something there.</exception>
    private Taken Take(BuildRequest request, string buildDirectory)
    {
        var paths = PathCase.In(_fileSystem, request.TreeRoot);
        var files = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        var lengths = new Dictionary<string, long>(StringComparer.Ordinal);
        var links = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in _fileSystem.EnumerateWrittenFiles(buildDirectory).Where(file => !BuildRecord.Holds(Below(buildDirectory, file.Path))))
        {
            var named = SpeltPath.ByName(file.Path, buildDirectory);

            files[named] = file.LastWriteTimeUtc;
            lengths[named] = file.Length;
        }

        foreach (var file in _toolchainReader.GeneratedOutside(request.Project, buildDirectory).Where(_fileSystem.OutputStandsAtName))
        {
            files[file] = _fileSystem.WrittenAtName(file);
            lengths[file] = _fileSystem.StandingOf(file)?.Length ?? 0;
        }

        // Windows has one that leads to no directory be such a link too.
        foreach (var link in _fileSystem.EnumerateDirectoryLinks(buildDirectory))
        {
            if (_fileSystem.ResolveLinks(link) is var to && _fileSystem.IsDirectoryOrUnlooked(to))
            {
                links[SpeltPath.ByName(link, buildDirectory)] = to;
            }
        }

        var builds = new CMakeBuilds(_fileSystem, _buildDirectoryGuard, buildDirectory, files.Keys, paths, _platform.Current);

        return new(
            new(files, links, [.. builds.All.SelectMany(builds.MadeBy).Distinct(StringComparer.Ordinal)], lengths, new Dictionary<string, string>()),
            builds,
            paths,
            new RealPaths(_fileSystem));
    }

    /// <summary>
    /// <paramref name="now"/>, with what each file there holds that a step of a build there reads, as its rules say or as it
    /// recorded, by where it really is (<see cref="FilesFound.Held"/>); but none of CMake's own, as an object, as what
    /// changed there is never asked of (<see cref="OutdatedSinceAsync"/>). Taken before what is there is judged, and before
    /// a phase runs that it is to be held to: once that has written a file again, what it held before is not there to read.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="environment">What its phases are given.</param>
    /// <param name="now">What its directory holds.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    private async Task<Taken> HeldInAsync(
        BuildRequest request,
        IReadOnlyDictionary<string, string?> environment,
        Taken now,
        CancellationToken cancellationToken)
    {
        var own = now.Builds.All[0].Directory;
        var reads = new HashSet<string>(StringComparer.Ordinal);

        foreach (var build in now.Builds.All)
        {
            reads.UnionWith(now.Builds.StepsOf(build).SelectMany(step => step.From));
            reads.UnionWith((await CompiledAsync(request, environment, now, build, cancellationToken).ConfigureAwait(false) ?? []).SelectMany(compile => compile.Texts));
        }

        // Each by where it is, which asks nothing of each file itself, only of the directories on the way to it.
        var places = new Dictionary<string, string>(now.Paths);

        foreach (var file in now.Files.Files.Keys.Where(file => !CMakeBuilds.IsCMakesOwn(own, file)))
        {
            places.TryAdd(now.Real.PlaceOf(file), file);
        }

        var held = await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, reads.Select(read => At(now, places, read)).OfType<string>().Distinct(StringComparer.Ordinal), cancellationToken)
            .ConfigureAwait(false);

        return now with
        {
            Files = now.Files with
            {
                Held = held.Where(file => file.Value is not (BuildRecord.Untold or BuildRecord.Absent)).ToDictionary(StringComparer.Ordinal),
            },
        };
    }

    /// <summary>Each of <paramref name="files"/>, whole, by where it is and where it leads (<see cref="RealPaths"/>): the first of two at one place.</summary>
    private static Dictionary<string, string> Places(Taken now, IEnumerable<string> files)
    {
        var places = new Dictionary<string, string>(now.Paths);

        foreach (var file in files)
        {
            places.TryAdd(now.Real.PlaceOf(file), file);
            places.TryAdd(now.Real.Of(file), file);
        }

        return places;
    }

    /// <summary>The one of <paramref name="places"/> that <paramref name="read"/> is, by where it is, or else by where it leads; <see langword="null"/> where it is none.</summary>
    private static string? At(Taken now, IReadOnlyDictionary<string, string> places, string read)
        => places.GetValueOrDefault(now.Real.PlaceOf(read)) ?? places.GetValueOrDefault(now.Real.Of(read));

    /// <summary>
    /// The files to remove so that what <paramref name="outdated"/> says of CMake's cache holds of no cache there: its own,
    /// and that of each project ExternalProject builds there (<see cref="ExternalProject"/>), with what says that one was
    /// configured. Or why to start from clean: another build there keeps a cache, and nothing says what makes that again; or
    /// nothing says what one of them makes, and so what it no longer does.
    /// </summary>
    /// <remarks>
    /// A build that runs another keeps what it did of it, and configures it again only where its own rule says.
    /// </remarks>
    /// <exception cref="IOException">What ExternalProject writes there could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    private (string? Rebuilt, IReadOnlyList<string> Removed) CachesIn(
        BuildRequest request,
        string buildDirectory,
        CMakeBuilds builds,
        (string Why, bool Changed) outdated,
        Making making)
    {
        var removed = new List<string> { Path.Combine(buildDirectory, BuildDirectoryGuard.CMakeCacheFileName) };

        foreach (var (at, build) in builds.All.Index())
        {
            if (outdated.Changed && build.Generator is { } generator && !Ninja.Generates(generator) && !MakeCompiles.Generates(generator))
            {
                return ($"what its rules make is not told: {outdated.Why}, and what they no longer make would stand; what they make "
                    + $"is told where ninja or make builds it, and {generator} is neither", []);
            }

            if (at == 0)
            {
                continue;
            }

            if (builds.ConfiguredBy(build) is { Count: > 0 } configured)
            {
                removed.AddRange(configured);
            }
            else if (outdated.Changed && OutputStands(making, Path.Combine(build.Directory, BuildDirectoryGuard.CMakeCacheFileName)))
            {
                return (KeepsACache(buildDirectory, build, outdated.Why), []);
            }
        }

        return (null, [.. removed.Distinct(PathCase.In(_fileSystem, buildDirectory)).Where(cache => OutputStands(making, cache))]);
    }

    /// <summary>Why to start from clean where <paramref name="why"/> says what a build that nothing is known to configure again was configured by.</summary>
    private static string KeepsACache(string buildDirectory, CMakeBuild build, string why)
        => $"another CMake build that this one runs: {why}, and the build in '{Below(buildDirectory, build.Directory)}' keeps a cache of "
            + "its own, which holds what an option, a find or a check came to before";

    /// <summary>
    /// What a build made that may come to something else now, which a build tool can miss (<see cref="IncludeSearch"/>,
    /// <see cref="OutdatedSinceAsync"/>).
    /// </summary>
    /// <param name="Output">What was made, whole.</param>
    /// <param name="How">What changed, came or is gone, by a name that what was made can be made of, as it is said.</param>
    /// <param name="Again">
    /// What is to be removed with it for the leg's own build to make it again: nothing, where that made it, and what says
    /// that each project ExternalProject builds on the way to it is built. <see langword="null"/> where nothing is known to:
    /// it is not in the leg's build directory, or another step runs the build that made it.
    /// </param>
    private sealed record Doubt(string Output, string How, IReadOnlyList<string>? Again)
    {
        /// <summary>What would have its build tool see to it, as a clause; null where nothing is known to.</summary>
        public string? Remedy { get; init; }
    }

    /// <summary>Removes each of <paramref name="doubted"/>, for its build to make again, and adds it to what <paramref name="making"/> says was.</summary>
    private void Remove(BuildRequest request, string buildDirectory, IReadOnlyList<Doubt> doubted, Making making)
    {
        if (doubted.Count == 0)
        {
            return;
        }

        _output.Info(
            CommandName,
            $"{request.Leg}: making {ReportText.Counted(doubted.Count, "output")} again that a build tool can miss, "
            + $"'{Below(buildDirectory, doubted[0].Output)}' among them: {doubted[0].How}, which it may be made otherwise by"
            + (doubted.FirstOrDefault(one => one.Remedy is not null) is { } told ? $"; {told.Remedy}" : string.Empty));

        // What says that something stands goes first: where this is stopped, what is left is in doubt for the next build too.
        BuildProof.Remove(_fileSystem, request.TreeRoot, buildDirectory);

        foreach (var stamp in doubted.SelectMany(one => one.Again ?? []).Distinct(StringComparer.Ordinal))
        {
            UnfollowedFiles.Delete(_fileSystem, request.TreeRoot, stamp);
        }

        foreach (var one in doubted)
        {
            UnfollowedFiles.Delete(_fileSystem, request.TreeRoot, one.Output);
            making.Removed.Add(one.Output);
        }
    }

    /// <summary>Removes what <paramref name="again"/> says, for the builds it speaks of to be run again.</summary>
    private void Remove(BuildRequest request, RunAgain? again)
    {
        if (again is null)
        {
            return;
        }

        _output.Info(CommandName, $"{request.Leg}: building again what ExternalProject built, because {again.Why}, and nothing else has it look");

        foreach (var file in again.Says)
        {
            UnfollowedFiles.Delete(_fileSystem, request.TreeRoot, file);
        }
    }

    /// <summary>Why to start from clean for the first of <paramref name="doubted"/> that this build would not make again; <see langword="null"/> where it makes each.</summary>
    private static string? NotMadeAgain(string buildDirectory, IReadOnlyList<Doubt> doubted)
        => doubted.FirstOrDefault(one => one.Again is null) is { } elsewhere
            ? $"what this build would not make again: {elsewhere.How}, which '{Below(buildDirectory, elsewhere.Output)}' may be made "
                + "otherwise by, and that is outside the build directory, or reached through a link, or of a build that something "
                + "other than ExternalProject runs"
            : null;

    /// <summary>
    /// What is to be removed with <paramref name="output"/> for the leg's own build to make it again
    /// (<see cref="Doubt.Again"/>), by the way that a removal takes to it, which goes through no link.
    /// </summary>
    private IReadOnlyList<string>? MadeAgainWith(BuildRequest request, Taken now, CMakeBuild build, string output)
        => PathContainment.IsBelow(now.Builds.All[0].Directory, output, PathCase.ComparisonOf(now.Paths))
            && UnfollowedFiles.LinkOnTheWay(_fileSystem, request.TreeRoot, output, itself: false) is null
            && now.Builds.StampsTo(build.Directory) is (var stamps, true)
            ? stamps
            : null;

    /// <summary>How <paramref name="file"/> came, or is gone, or both, or neither and changed, where paths compare as <paramref name="paths"/> does.</summary>
    private static string HowChanged(BuildRequest request, StringComparer paths, string file, IReadOnlySet<string> came, IReadOnlySet<string> gone)
    {
        var comparison = PathCase.ComparisonOf(paths);
        var named = SpeltPath.Holds(request.TreeRoot, file, comparison) ? Below(request.TreeRoot, file, comparison) : file;

        return (came.Contains(file), gone.Contains(file)) switch
        {
            (true, false) => $"'{named}' came",
            (false, true) => $"'{named}' is gone",
            (true, true) => $"'{named}' was written again after the last build began, which never finished and may not have found it",
            (false, false) => $"'{named}' is not as it was",
        };
    }

    /// <summary>
    /// The files of the tree that came since the last build here began, those that are gone, and those that were written
    /// again or may have been, whole. One that was since one that is <paramref name="unfinished"/> began is all three: it
    /// can have been away for some of that.
    /// </summary>
    private (IReadOnlySet<string> Came, IReadOnlySet<string> Gone, IReadOnlySet<string> Edited) Since(
        BuildRequest request,
        BuildRecord last,
        TreeSays tree,
        bool unfinished)
    {
        var before = last.Tree ?? new Dictionary<string, IReadOnlyList<long>>();
        var edited = tree.Files
            .Where(file => before.TryGetValue(file.Key, out var lengths)
                && !(lengths.Contains(file.Value)
                    && last.Dated.TryGetValue(file.Key, out var then)
                    && tree.Dated.TryGetValue(file.Key, out var now)
                    && then == now))
            .Select(file => Whole(file.Key))
            .ToHashSet(StringComparer.Ordinal);
        var away = unfinished ? edited : [];

        return (
            tree.Files.Keys.Where(path => !before.ContainsKey(path)).Select(Whole).Concat(away).ToHashSet(StringComparer.Ordinal),
            before.Keys
                .Where(path => !tree.Files.ContainsKey(path))
                .Select(Whole)
                .Where(path => !_fileSystem.IsFileOrRaise(path))
                .Concat(away)
                .ToHashSet(StringComparer.Ordinal),
            edited);

        string Whole(string path) => SpeltPath.ByName(path, request.TreeRoot);
    }

    /// <summary>
    /// What <paramref name="build"/> has compiled, and each other step of it that says what it read; <see langword="null"/>
    /// where that is not told, as neither ninja nor make builds it.
    /// </summary>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    private async Task<IReadOnlyList<CompileRead>?> CompiledAsync(
        BuildRequest request,
        IReadOnlyDictionary<string, string?> environment,
        Taken now,
        CMakeBuild build,
        CancellationToken cancellationToken)
    {
        if (!now.Compiled.TryGetValue(build.Directory, out var compiled))
        {
            now.Compiled[build.Directory] = compiled = await CompiledAsync(request, environment, build, cancellationToken).ConfigureAwait(false);
        }

        return compiled;
    }

    private async Task<IReadOnlyList<CompileRead>?> CompiledAsync(BuildRequest request, IReadOnlyDictionary<string, string?> environment, CMakeBuild build, CancellationToken cancellationToken)
        => Ninja.Generates(build.Generator)
            ? await _dependencyCheck
                .CompilesAsync(build.Directory, request.ProgramDirectories, Said(request), build.MakeProgram, environment, Told(request), cancellationToken)
                .ConfigureAwait(false)
            : MakeCompiles.Generates(build.Generator) ? MakeCompiles.In(_fileSystem, build.Directory, TextOf) : null;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CompiledSource>?> CompiledAsync(HarnessConfig config, BuildRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        if (BuildAdapters.For(request.Project.Type) is not CMakeAdapter || _buildDirectoryGuard.Read(request.BuildDirectory) is not { } configured)
        {
            return null;
        }

        var environment = BuildAdapters.EnvironmentFor(request.Variant.Overlay(config, request.Project), request);
        var build = new CMakeBuild(Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory)), configured.Generator, configured.MakeProgram);
        var compiles = await CompiledAsync(request, environment, build, cancellationToken).ConfigureAwait(false);

        return compiles is null ? null
            : CompiledSource.Of(
                compiles,
                MakeCompiles.Generates(build.Generator) ? MakeCompiles.StepsIn(_fileSystem, build.Directory) : [],
                PathCase.In(_fileSystem, build.Directory));
    }

    /// <summary>
    /// What a file holds, where that is text: what is not, as an object that is linked, names nothing, and its start says so.
    /// <see langword="null"/> where it is not there, or cannot be read.
    /// </summary>
    private string? TextOf(string file)
    {
        try
        {
            using var reader = new StreamReader(_fileSystem.OpenRead(file));
            var start = new char[4096];
            var read = reader.ReadBlock(start);

            return start.AsSpan(0, read).Contains('\0') ? string.Empty : string.Concat(start.AsSpan(0, read), reader.ReadToEnd());
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// What the builds in <paramref name="buildDirectory"/> made that <paramref name="counts"/>, and may come to something
    /// else for <paramref name="came"/>, or for <paramref name="gone"/>; <see langword="null"/> where what one of them
    /// compiled, and by what, is not told.
    /// </summary>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    private async Task<IReadOnlyList<Doubt>?> InDoubtAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyCollection<string> says,
        Taken now,
        IReadOnlySet<string> came,
        IReadOnlySet<string> gone,
        Func<string, bool> counts,
        Making making,
        CancellationToken cancellationToken)
    {
        if (came.Count + gone.Count == 0)
        {
            return [];
        }

        var compiles = new List<CompileRead>();
        var madeBy = new Dictionary<string, CMakeBuild>(now.Paths);
        var everywhere = says.SelectMany(IncludeSearch.WordsIn).ToHashSet(StringComparer.Ordinal);

        foreach (var build in now.Builds.All)
        {
            if (await CompiledAsync(request, environment, now, build, cancellationToken).ConfigureAwait(false) is not { } compiled)
            {
                return null;
            }

            foreach (var compile in compiled.Where(compile => counts(compile.Output)))
            {
                compiles.Add(compile);
                madeBy[compile.Output] = build;
            }

            everywhere.UnionWith(_toolchainReader.LooksIn(build.Directory));
        }

        var systems = ProcessRunner.Sees(environment).TryGetValue("INCLUDE", out var include) ? include ?? string.Empty : string.Empty;
        var search = new IncludeSearch(
            _fileSystem,
            now.Paths,
            file => TextOf(file) ?? string.Empty,
            everywhere,
            systems.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            windows);

        return [.. search.InDoubt(compiles, came, gone, cancellationToken)
            .Where(one => OutputStands(making, one.Output))
            .Select(one => new Doubt(one.Output, HowChanged(request, now.Paths, one.File, came, gone), MadeAgainWith(request, now, madeBy[one.Output], one.Output)))];
    }

    /// <summary>
    /// Each step of <paramref name="build"/> that is made of one of <paramref name="changed"/>, as its rules say or as it
    /// recorded, with which of them; <see langword="null"/> where what it compiled is not told.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="environment">What its phases are given.</param>
    /// <param name="now">What its directory holds.</param>
    /// <param name="build">One of the builds there.</param>
    /// <param name="changed">
    /// Files that are not as they were, whole, by whatever name: there or not; by where each is (<see cref="Places"/>), which
    /// is worked out once for every build that is asked.
    /// </param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <remarks>
    /// Not one whose reads nothing says: no build tool makes that again for what it read either.
    /// </remarks>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    private async Task<IReadOnlyList<(BuildStep Step, string File)>?> MadeOfAsync(
        BuildRequest request,
        IReadOnlyDictionary<string, string?> environment,
        Taken now,
        CMakeBuild build,
        IReadOnlyDictionary<string, string> changed,
        CancellationToken cancellationToken)
    {
        if (changed.Count == 0)
        {
            return [];
        }

        if (await CompiledAsync(request, environment, now, build, cancellationToken).ConfigureAwait(false) is not { } compiled)
        {
            return null;
        }

        var known = new Dictionary<string, string?>(StringComparer.Ordinal);

        return [.. now.Builds.StepsOf(build)
            .Concat(compiled.Select(compile => new BuildStep([compile.Output], [.. compile.Texts], Configures: false)))
            .SelectMany(step => step.From.Select(Changed).OfType<string>().Distinct(StringComparer.Ordinal).Select(file => (step, file)))];

        string? Changed(string read)
        {
            if (!known.TryGetValue(read, out var file))
            {
                known[read] = file = At(now, changed, read);
            }

            return file;
        }
    }

    /// <summary>
    /// What is to be run again below the leg's own build for what changed in the tree, as nothing has a build that another
    /// runs look: each project of ExternalProject's whose sources are where one changed, or can be, as where it does not say
    /// where they are, or a link below them leads to others; and each build one of them reads, as its rules or its compiles
    /// say, or that says neither. Configured as from nothing first, where its configure read one. Configured again over its
    /// cache, where it is a CMake build that ExternalProject configures, and one came or is gone below its sources, or in a
    /// directory that holds what its configure read: CMake records nothing of a plain glob, which only a configure takes
    /// again. So too each whose own cmake says that a glob of its with <c>CONFIGURE_DEPENDS</c> finds otherwise now,
    /// wherever it looks (<see cref="CMakeGlobCheck"/>): its own tool globs again only as it runs; and as from nothing,
    /// where that could not be told. Or why to start from clean, as that is one which nothing is known to configure again.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="environment">What its phases are given.</param>
    /// <param name="now">What its directory holds.</param>
    /// <param name="tree">What the tree's files say.</param>
    /// <param name="came">Those that came, whole.</param>
    /// <param name="gone">Those that are gone, whole.</param>
    /// <param name="edited">Those that were written again, or may have been, whole.</param>
    /// <param name="making">What this build has had made again, and the directories it has met (<see cref="OutputStands"/>).</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    /// <exception cref="IOException">What says that a glob of a build found otherwise could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    private async Task<(string? Clean, RunAgain? Again)> OutdatedByTreeAsync(
        BuildRequest request,
        IReadOnlyDictionary<string, string?> environment,
        Taken now,
        TreeSays tree,
        IReadOnlySet<string> came,
        IReadOnlySet<string> gone,
        IReadOnlySet<string> edited,
        Making making,
        CancellationToken cancellationToken)
    {
        var builds = now.Builds;
        var changed = came.Union(gone).Union(edited).Order(StringComparer.Ordinal).ToList();
        var says = new HashSet<string>(now.Paths);
        var why = new SortedSet<string>(StringComparer.Ordinal);

        // What a glob with CONFIGURE_DEPENDS finds, wherever it looks and whatever the tree says, as each build's own cmake says.
        foreach (var build in builds.All.Skip(1))
        {
            var globbed = await GlobbedAsync(request, environment, now, build, making, cancellationToken).ConfigureAwait(false);

            if (globbed.Clean is not null)
            {
                return (globbed.Clean, null);
            }

            if (globbed.Why is { } how)
            {
                says.UnionWith(globbed.Says);
                why.Add(how);
            }
        }

        if (changed.Count == 0 || (builds.All.Count == 1 && builds.Projects.Count == 0))
        {
            return (null, Again(making, says, why));
        }

        // What a directory holds is changed by one that came, or is gone, which a glob takes, and nothing records: a plain
        // file(GLOB) is taken again only as its project is configured.
        var listed = came.Union(gone).Order(StringComparer.Ordinal).ToList();

        // Each directory that one of them is below, with one of them; and that one of those that came or are gone is.
        var holders = Holders(changed);
        var holding = Holders(listed);

        // Each directory that holds one that came or is gone, with one of them, by where it is.
        var beside = new Dictionary<string, string>(now.Paths);

        foreach (var file in listed)
        {
            if (Path.GetDirectoryName(now.Real.PlaceOf(file)) is { } directory)
            {
                beside.TryAdd(directory, file);
            }
        }

        foreach (var project in builds.Projects)
        {
            var source = project.Source is { } named ? now.Real.Of(named) : null;

            if ((source is null ? changed[0] : holders.GetValueOrDefault(source)) is { } of)
            {
                Add(builds.StampsOf(project), of);
            }

            // Configured again over its cache, as the leg's own is by each build: where it is built again for a file that
            // came or is gone below its sources, its own tool would have it take its glob as it was.
            if (listed.Count > 0
                && builds.BuildOf(project) is { } built
                && (source is null ? listed[0] : holding.GetValueOrDefault(source)) is { } globbed)
            {
                Add(builds.ConfiguredAgain(built), globbed);
            }
        }

        // One that came, or is gone, changes what a directory holds, which can be read itself.
        var read = Places(now, [.. changed, .. listed.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.Ordinal)]);

        foreach (var build in builds.All.Skip(1))
        {
            var madeOf = await MadeOfAsync(request, environment, now, build, read, cancellationToken).ConfigureAwait(false);

            if (madeOf is not { Count: 0 })
            {
                Add(builds.StampsTo(build.Directory).Stamps, madeOf?[0].File ?? changed[0]);
            }

            if ((madeOf ?? []).Where(one => one.Step.Configures).Select(one => one.File).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } configuredOf)
            {
                if (builds.ConfiguredBy(build) is not { Count: > 0 } configured)
                {
                    return (KeepsACache(request.BuildDirectory, build, HowChanged(request, now.Paths, configuredOf[0], came, gone)), null);
                }

                says.UnionWith(configured);
                why.UnionWith(configuredOf.Select(file => HowChanged(request, now.Paths, file, came, gone)));
            }

            // And where one came, or is gone, in a directory that holds what its configure read, as a glob there can take it.
            if (listed.Count > 0
                && builds.ConfiguredAgain(build) is { Count: > 0 } again
                && builds.StepsOf(build).Where(step => step.Configures).SelectMany(step => step.From)
                    .Select(file => Path.GetDirectoryName(file) is { } directory ? beside.GetValueOrDefault(now.Real.Of(directory)) : null)
                    .FirstOrDefault(file => file is not null) is { } near)
            {
                Add([.. builds.StampsTo(build.Directory).Stamps, .. again], near);
            }
        }

        return (null, Again(making, says, why));

        void Add(IEnumerable<string> stamps, string of)
        {
            says.UnionWith(stamps);
            why.Add(HowChanged(request, now.Paths, of, came, gone));
        }

        // Each directory that one of files is below, by where it is, with one of them: with the first, each that one of the
        // tree's links to a directory is below, as what that leads to can be any.
        Dictionary<string, string> Holders(IReadOnlyList<string> files)
        {
            var below = new Dictionary<string, string>(now.Paths);

            if (files.Count == 0)
            {
                return below;
            }

            foreach (var (file, of) in files.Select(file => (file, file))
                .Concat(DirectoryLinks(tree.Links).Keys.Select(link => (SpeltPath.ByName(link, request.TreeRoot), files[0]))))
            {
                var above = Path.GetDirectoryName(now.Real.PlaceOf(file));

                while (above is not null && below.TryAdd(above, of))
                {
                    above = Path.GetDirectoryName(above);
                }
            }

            return below;
        }
    }

    /// <summary>
    /// What has <paramref name="build"/>, one below the leg's own, configured again over its cache, and run, where its own
    /// cmake says that a glob of its with <c>CONFIGURE_DEPENDS</c> finds otherwise now (<see cref="CMakeGlobCheck"/>),
    /// wherever it looks: its own tool globs again only as it runs, and nothing runs it for that. What has it configured as
    /// from nothing, where that could not be told, which is never taken for nothing found otherwise; or why to start from
    /// clean, where nothing is known to configure it so. With why, as it is said; nothing where neither is to be done, or
    /// nothing that runs it says so to remove.
    /// </summary>
    /// <exception cref="IOException">What says that a glob found otherwise could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    private async Task<(string? Clean, IReadOnlyList<string> Says, string? Why)> GlobbedAsync(
        BuildRequest request,
        IReadOnlyDictionary<string, string?> environment,
        Taken now,
        CMakeBuild build,
        Making making,
        CancellationToken cancellationToken)
    {
        var builds = now.Builds;
        var stamps = builds.StampsTo(build.Directory).Stamps;

        // CMake writes the script only for a build that has such a glob.
        if (!_fileSystem.IsFileOrUnlooked(Path.Combine(build.Directory, CMakeBuilds.OwnDirectoryName, CMakeGlobCheck.ScriptFileName))
            || !stamps.Concat(builds.ConfiguredAgain(build)).Any(stamp => OutputStands(making, stamp)))
        {
            return (null, [], null);
        }

        var said = await _globCheck
            .CheckAsync(build.Directory, _buildDirectoryGuard.Read(build.Directory)?.Command, request.ProgramDirectories, environment, Said(request), Told(request), cancellationToken)
            .ConfigureAwait(false);
        var named = Below(request.BuildDirectory, build.Directory);

        if (said is { Untold: { } untold })
        {
            var why = $"what the build in '{named}' globs with CONFIGURE_DEPENDS could not be told: {untold}";

            return builds.ConfiguredBy(build) is { Count: > 0 } configured ? (null, [.. stamps, .. configured], why) : (KeepsACache(request.BuildDirectory, build, why), [], null);
        }

        return said is { Otherwise: true }
            ? (null, [.. stamps, .. builds.ConfiguredAgain(build)], $"a glob with CONFIGURE_DEPENDS of the build in '{named}' finds otherwise now, as its own cmake says")
            : (null, [], null);
    }

    /// <summary>
    /// <paramref name="says"/> as what to remove, for the first of <paramref name="why"/>, where any of it stands at its name
    /// (<see cref="OutputStands"/>), a link to nothing among it, which goes as itself.
    /// </summary>
    private RunAgain? Again(Making making, IEnumerable<string> says, IEnumerable<string> why)
        => says.Where(stamp => OutputStands(making, stamp)).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } there ? new(there, why.First()) : null;

    /// <summary>
    /// What is made of a file in the build directory that is not as it was <paramref name="seen"/>, where some of that
    /// stands and its tool can miss it; with what has each build below that reads it run again, and configured, where its
    /// configure read it. Or why to start from clean: one changes each time what reads it is made again.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="environment">What its phases are given.</param>
    /// <param name="found">What this build found as it began.</param>
    /// <param name="seen">What was there before.</param>
    /// <param name="now">What its directory holds.</param>
    /// <param name="making">What this build has had made again, which this adds to.</param>
    /// <param name="built">Whether the leg's own build tool ran in between.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <remarks>
    /// <para>
    /// ninja asks of a file that none of its rules makes when it was written before it runs any, and so takes one that a
    /// step writes beside what its rule says, as an install does or a script a target runs each time, for what it was until
    /// the next build. Measured with a header that ExternalProject installs, and one a target writes each time: the app that
    /// includes them was not compiled again by the build that wrote them, and was by the next. make asks as it comes to each
    /// target. So of one that no rule of the build that reads it makes, which changed as that ran, or before a build below
    /// is asked, each that reads it is made again where one stands, so that all are of the same, though it is written each
    /// time: of a build below that ran in that phase too, as a step of its own can have written it after its tool looked,
    /// and nothing runs it again for that. One written again as it was, as a step that copies it does, changes nothing
    /// (<see cref="BuildRecord.Unsaid"/>).
    /// </para>
    /// <para>
    /// Any other change its tool sees, but only where the file is dated later than what was made of it, which is all that
    /// either asks. Where it comes with an earlier date, neither ever does, whatever wrote it: CMake's <c>file(COPY)</c> and
    /// its installs give a copy the date of what it is copied from, and a file that is unpacked has the one in its archive.
    /// Nor with the date it had, as one unpacked from an archive whose entries keep theirs: a file is not as it was where its
    /// length is not, or what it holds, where a step reads it (<see cref="FilesFound.IsAsIn"/>).
    /// </para>
    /// <para>
    /// Each step is asked once, however many of the files it is made of changed, and what it makes once: whether one of
    /// that stands, and what of it is in doubt.
    /// </para>
    /// </remarks>
    /// <exception cref="HarnessException">A build tool could not say what it built.</exception>
    private async Task<(string? Clean, IReadOnlyList<Doubt> Doubted, RunAgain? Again)> OutdatedSinceAsync(
        BuildRequest request,
        IReadOnlyDictionary<string, string?> environment,
        FilesFound found,
        FilesFound seen,
        Taken now,
        Making making,
        bool built,
        CancellationToken cancellationToken)
    {
        var builds = now.Builds;
        var own = builds.All[0];

        // What this build removed has yet to be made again, until it is there: what reads it is asked again then.
        var changed = seen.Files.Keys.Union(now.Files.Files.Keys, StringComparer.Ordinal)
            .Where(file => !now.IsAsIn(seen, file)
                && !CMakeBuilds.IsCMakesOwn(own.Directory, file)
                && (now.Files.Files.ContainsKey(file) || !making.Removed.Contains(file))
                && Path.GetFileName(file) is not (Mutations.NinjaLog.FileName or NinjaDependencyCheck.RecordsFileName or BuildRecord.FileName))
            .Order(StringComparer.Ordinal)
            .ToList();

        // All that stands was made before this build, and is dated no later than this: what is dated later any tool sees.
        // But once this build has had something made again, what it made itself can stand too.
        var newest = making.Removed.Count + making.MadeFor.Count > 0
            ? DateTime.MaxValue
            : now.Files.Files.Where(file => now.IsAsIn(found, file.Key)).Select(file => file.Value).Append(DateTime.MinValue).Max();
        var dated = changed.Where(file => IsNoLater(file, newest)).ToHashSet(StringComparer.Ordinal);

        // By where each is, once for all the builds.
        var places = Places(now, changed);
        var madeOf = new List<Reader>();
        var untold = new List<CMakeBuild>();

        foreach (var build in changed.Count == 0 ? [] : builds.All)
        {
            // What its tool can miss whatever its date: none of the leg's own until its tool has run.
            var misses = build != own || built;

            if (!misses && dated.Count == 0)
            {
                continue;
            }

            var made = builds.MadeBy(build).ToHashSet(now.Paths);

            if (await MadeOfAsync(request, environment, now, build, places, cancellationToken).ConfigureAwait(false) is { } steps)
            {
                // The harness has the leg's own configure run by each build.
                madeOf.AddRange(steps
                    .Where(one => build != own || !one.Step.Configures)
                    .Select(one => new Reader(build, one.Step, one.File, misses && !made.Contains(one.File), !made.Contains(one.File)))
                    .Where(one => one.Missed || dated.Contains(one.File)));
            }
            else if (build != own)
            {
                untold.Add(build);
            }
        }

        var doubted = new List<Doubt>();
        var says = new HashSet<string>(now.Paths);
        var why = new List<string>();

        // Each step once, whatever number of the files it is made of changed: whether what it makes stands, and what of it is
        // made of one that stands, and is to be made again.
        var standing = new Dictionary<BuildStep, (bool Any, DateTime Latest)>(ReferenceEqualityComparer.Instance);
        var marked = new Dictionary<BuildStep, Marked>(ReferenceEqualityComparer.Instance);
        var notRun = new Dictionary<string, bool>(now.Paths);

        foreach (var readers in madeOf.GroupBy(one => one.File, StringComparer.Ordinal))
        {
            if (IsAsItWas(readers.Key, readers.Any(one => one.Unsaid)) || !readers.Any(Stands))
            {
                continue;
            }

            if (built && !making.MadeFor.Add(readers.Key))
            {
                return ($"a file that changes each time what reads it is made again: '{Below(own.Directory, readers.Key)}' is not as it was once "
                    + "more, so what reads it is not all made of the same", [], null);
            }

            var how = HowChanged(request, now.Paths, readers.Key, new HashSet<string>(), new HashSet<string>());

            foreach (var (build, configures) in readers.Select(one => (one.Build, one.Step.Configures)).Distinct())
            {
                Add(builds.StampsTo(build.Directory).Stamps.Concat(configures ? builds.ConfiguredBy(build) : []), how);
            }

            foreach (var one in readers.Where(one => !one.Step.Configures))
            {
                Mark(one, how);
            }
        }

        var doubting = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (step, mark) in marked.OrderBy(one => one.Value.At))
        {
            // What all of a step makes is in doubt where its tool missed a file it is made of; else what is made of one dated
            // no later than it, which is what the earliest of them is; and nothing where each is gone.
            if ((mark.All ? mark.Missed : mark.Dated) is not { } how)
            {
                continue;
            }

            foreach (var output in OutputsOf(mark.Build, step))
            {
                var doubt = mark.All
                    ? OutputStands(making, output)
                    : IsAsItStood(output) && mark.Earliest - Coarsest <= DateOf(output);

                if (doubt && doubting.Add(output))
                {
                    doubted.Add(new Doubt(output, how, MadeAgainWith(request, now, mark.Build, output)));
                }
            }
        }

        if (untold.Exists(HasNotRun))
        {
            if (built && !making.MadeFor.Add(own.Directory))
            {
                return ($"a build that does not say what it reads: the one in '{Below(own.Directory, untold[0].Directory)}' was run again, and "
                    + "what it can be made of has changed once more", [], null);
            }

            var how = HowChanged(request, now.Paths, changed[0], new HashSet<string>(), new HashSet<string>());

            foreach (var build in untold)
            {
                Add(builds.StampsTo(build.Directory).Stamps, how);
            }
        }

        return (null, doubted, Again(making, says, why));

        // Whether it was written again with what it held as what reads it was made, where no rule of a build that reads it
        // makes it. What it holds now is kept for the next.
        bool IsAsItWas(string file, bool unsaid)
        {
            var hash = unsaid ? now.Files.Held.GetValueOrDefault(file) : null;
            var same = hash is not null
                && seen.Files.TryGetValue(file, out var was)
                && making.Unsaid.TryGetValue(file, out var before)
                && before == new HeldContent(hash, was);

            making.Unsaid.Remove(file);

            if (hash is not null && now.Files.Files.TryGetValue(file, out var written))
            {
                making.Unsaid[file] = new(hash, written);
            }

            return same;
        }

        // Of a file its tool misses whatever its date: where a build below has not run since the phase began, which then runs
        // again, or where one of what is made of it stands as it was, which that tool did not make again, though it ran, as a
        // build below that ran can have before a step of its own wrote the file. Of any other: where one stands that is
        // dated no earlier than it.
        bool Stands(Reader one)
            => Standing(one) is var (any, latest)
                && ((one.Missed && (HasNotRun(one.Build) || any))
                    || (any && now.Files.Files.TryGetValue(one.File, out var date) && date - Coarsest <= latest));

        // Whether one of what it makes stands as it did before the phase, and the latest such date: for each step once.
        (bool Any, DateTime Latest) Standing(Reader one)
        {
            if (!standing.TryGetValue(one.Step, out var known))
            {
                known = (false, DateTime.MinValue);

                foreach (var output in OutputsOf(one.Build, one.Step).Where(IsAsItStood))
                {
                    var date = DateOf(output);

                    known = (true, date > known.Latest ? date : known.Latest);
                }

                standing[one.Step] = known;
            }

            return known;
        }

        // What of a step is to be made again for a file that stands: all of it where its tool missed that, as the leg's own
        // does, and a build below that ran with it there; else what is made of the earliest such file.
        void Mark(Reader one, string how)
        {
            if (!marked.TryGetValue(one.Step, out var mark))
            {
                marked[one.Step] = mark = new Marked(one.Build, marked.Count);
            }

            if (one.Missed && !HasNotRun(one.Build))
            {
                mark.All = true;
                mark.Missed ??= how;
            }
            else if (now.Files.Files.TryGetValue(one.File, out var date) && (mark.Dated is null || date < mark.Earliest))
            {
                (mark.Earliest, mark.Dated) = (date, how);
            }
        }

        // What else runs a build sees to what that makes.
        IEnumerable<string> OutputsOf(CMakeBuild build, BuildStep step)
            => step.Configures
                ? builds.ConfiguredBy(build).Count > 0
                    ? [ConfiguredOf(build)]
                    : []
                : builds.StampsTo(build.Directory).All ? step.Makes : [];

        // One that is not listed, as it is outside the directory or below a link, can be as it was.
        bool IsAsItStood(string output) => now.Listed.Contains(output) ? now.IsAsIn(seen, output) : OutputStands(making, output);

        DateTime DateOf(string output) => now.Listed[output].FirstOrDefault() is { } listed ? now.Files.Files[listed] : _fileSystem.WrittenAtName(output);

        static string ConfiguredOf(CMakeBuild build) => Path.Combine(build.Directory, CMakeBuilds.OwnDirectoryName, CMakeBuilds.ConfiguredFileName);

        bool IsNoLater(string file, DateTime than) => now.Files.Files.TryGetValue(file, out var date) && date - Coarsest <= than;

        bool HasNotRun(CMakeBuild build)
        {
            if (!notRun.TryGetValue(build.Directory, out var not))
            {
                notRun[build.Directory] = not = builds.StampsTo(build.Directory).Stamps.Any(stamp => now.IsAsIn(seen, stamp));
            }

            return not;
        }

        void Add(IEnumerable<string> stamps, string how)
        {
            if (stamps.ToList() is { Count: > 0 } all)
            {
                says.UnionWith(all);
                why.Add(how);
            }
        }
    }

    /// <summary>What of a step that reads a file which stands is to be made again (<see cref="OutdatedSinceAsync"/>).</summary>
    /// <param name="build">The build it is of.</param>
    /// <param name="at">How many steps were marked before it.</param>
    private sealed class Marked(CMakeBuild build, int at)
    {
        /// <summary>The build it is of.</summary>
        public CMakeBuild Build { get; } = build;

        /// <summary>How many steps were marked before it.</summary>
        public int At { get; } = at;

        /// <summary>Whether all it makes is, as its tool missed a file it is made of.</summary>
        public bool All { get; set; }

        /// <summary>How the first such file changed, as it is said.</summary>
        public string? Missed { get; set; }

        /// <summary>When the earliest other file it is made of, that stands, was written: what is dated no later than that is.</summary>
        public DateTime Earliest { get; set; }

        /// <summary>How that one changed, as it is said; <see langword="null"/> where there is none.</summary>
        public string? Dated { get; set; }
    }

    /// <summary>A step that a file which changed is read by.</summary>
    /// <param name="Build">The build it is of.</param>
    /// <param name="Step">The step.</param>
    /// <param name="File">The file, as it is listed.</param>
    /// <param name="Missed">Whether the tool of that build can miss the change whatever the file's date is.</param>
    /// <param name="Unsaid">Whether no rule of that build makes the file.</param>
    private sealed record Reader(CMakeBuild Build, BuildStep Step, string File, bool Missed, bool Unsaid);

    /// <summary>
    /// How much later than something a file can be dated and be taken for no later: some file systems, and some makes, keep
    /// whole seconds, or every second one.
    /// </summary>
    private static readonly TimeSpan Coarsest = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Why what a CMake build made is not its leg's alone (<see cref="IBuildService.NotKept"/>): what its own targets make,
    /// what the builds below it do, and the directories that each project of ExternalProject's is built, installed and
    /// recorded in, be it through a link. Where its sources are is none of them, as what is built there is in another's too.
    /// What a build below makes inside the tree counts where it stands, judged as every filter of what a build made judges it
    /// (<see cref="LookedFiles.OutputStandsAtName"/>): a link to nothing among it too, which goes as itself.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="now">What it holds; <see langword="null"/> where that has not been taken since it was built.</param>
    private string? NotKept(BuildRequest request, string buildDirectory, Taken? now)
    {
        try
        {
            now ??= Take(request, buildDirectory);

            var builds = now.Builds;
            var comparison = PathCase.ComparisonOf(now.Paths);
            var own = now.Real.Of(buildDirectory);

            // As of what its own targets make, whether one is there is told of one in the tree alone.
            var others = builds.Projects.SelectMany(project => project.Kept).Select(directory => (Path: directory, Real: now.Real.Of(directory)))
                .Concat(builds.All.Skip(1)
                    .SelectMany(builds.MadeBy)
                    .Where(file => !SpeltPath.Holds(request.TreeRoot, file, comparison) || _fileSystem.OutputStandsAtName(file))
                    .Select(file => (Path: file, Real: now.Real.PlaceOf(file))))
                .Where(one => !SpeltPath.Holds(own, one.Real, comparison))
                .Select(one => one.Path)
                .Distinct(now.Paths)
                .Order(StringComparer.Ordinal)
                .ToList();

            return _toolchainReader.NotKept(request.Project, request.TreeRoot, buildDirectory, others);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"what the builds its build runs make could not be read: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <inheritdoc/>
    public string? NotKept(BuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return BuildProof.Of(_fileSystem, request.TreeRoot, request.BuildDirectory, request.Project.Name)?.NotKept;
    }

    /// <summary>
    /// Why what another build made can be taken for what the last one here did: a source it generates outside its directory
    /// is not as it left it (<see cref="BuildRecord.Generated"/>). A build tool makes one again only for what it is made of.
    /// </summary>
    private async Task<string?> GeneratedOtherwiseAsync(BuildRequest request, BuildRecord last, CancellationToken cancellationToken)
    {
        if (last.Generated.Count == 0)
        {
            return null;
        }

        var now = await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, last.Generated.Keys, cancellationToken).ConfigureAwait(false);

        return Changed(last.Generated, now) is { } generated
            ? $"a source that another build can have generated: '{generated}' is outside the build directory, and is not as the "
                + "last build here left it"
            : null;
    }

    /// <summary>
    /// Why CMake's cache can hold what no configure from nothing would come to now, and whether that is as something it was
    /// made by is not as it was; <see langword="null"/> where each file that says what there is to build, and each one the
    /// last configure read, is as it was for that.
    /// </summary>
    /// <param name="last">What the last build there recorded.</param>
    /// <param name="tree">What the tree's files say now.</param>
    /// <param name="reads">What each file the last configure read holds now, by its hash.</param>
    private static (string Why, bool Changed)? Outdated(BuildRecord last, TreeSays tree, IReadOnlyDictionary<string, string> reads)
        => (Changed(last.Defined, tree.Defined) ?? (last.Configured is { } configured ? Changed(configured, reads) : null)) is { } redefined
            ? ($"'{redefined}' is not as the last build here read it", true)
            : last.Configured is null ? ("nothing says which files the last configure here read, as of one that did not finish", false) : null;

    /// <summary>
    /// What each file the configure <paramref name="asked"/> asked read held when it did, by its hash, as the tree names it
    /// or whole; <see langword="null"/> where it did not say which they are (<see cref="CMakeToolchainReader.ConfiguredFrom"/>).
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="asked">What was asked of the configure.</param>
    /// <param name="before">What each file the configure before it read held as this build began.</param>
    /// <param name="tree">What the tree's files said as this build began.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <remarks>
    /// Which they are is known once it has read them, and one can be written while it runs. So one that the configure
    /// before it read too is said as it was when this build began: changed since, it is not what it was for the next build.
    /// Any other is read afterwards, and one of the tree's own written since this build began is untold, which is never
    /// what it was: the next build, which knows it by then, configures without the cache and says it as that begins. Since
    /// is no earlier than the record this build wrote as it began, as the file system dates both: this process's own clock
    /// is finer than that, and was ahead of the date of a file written after it was read. A file that is none of the
    /// tree's is what the configure itself fetched or made, as one it has put outside the build directory.
    /// </remarks>
    /// <exception cref="UntoldPathException">
    /// Where one of the tree's that is a link leads could not be told past a place: never taken for one written since, by
    /// which the next build would configure without its cache through it.
    /// </exception>
    private async Task<IReadOnlyDictionary<string, string>?> ConfiguredAsync(
        BuildRequest request,
        string buildDirectory,
        CompilerQuestion asked,
        IReadOnlyDictionary<string, string> before,
        TreeSays? tree,
        CancellationToken cancellationToken)
    {
        if (_toolchainReader.ConfiguredFrom(buildDirectory, asked) is not { } files)
        {
            return null;
        }

        var comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, request.TreeRoot));
        var names = files
            .Select(file => SpeltPath.Holds(request.TreeRoot, file, comparison) ? Below(request.TreeRoot, file, comparison) : file)
            .ToHashSet(StringComparer.Ordinal);
        var now = await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, names.Where(name => !before.ContainsKey(name)), cancellationToken).ConfigureAwait(false);

        return names.ToDictionary(
            name => name,
            name => before.GetValueOrDefault(name) ?? (IsTheTrees(name) && WrittenSince(name) ? BuildRecord.Untold : now[name]),
            StringComparer.Ordinal);

        // A directory in the tree is one a person can add to, wherever git lists none of what it holds.
        bool IsTheTrees(string name)
            => !Path.IsPathRooted(name)
                && (tree is null || tree.Files.ContainsKey(name) || _fileSystem.IsDirectoryOrUnlooked(Path.Combine(request.TreeRoot, name)));

        bool WrittenSince(string name)
        {
            try
            {
                return WrittenAt(request, name) >= _fileSystem.LastWriteTimeUtc(Path.Combine(buildDirectory, BuildRecord.FileName));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return true;
            }
        }
    }

    /// <summary><paramref name="path"/> from <paramref name="directory"/>, as a sentence spells it.</summary>
    /// <param name="directory">The directory, whole.</param>
    /// <param name="path">The path, whole.</param>
    /// <param name="comparison">How paths are compared there, for one that what is there was not found by.</param>
    private static string Below(string directory, string path, StringComparison comparison = StringComparison.Ordinal)
        => PathContainment.Forward(SpeltPath.Relative(directory, path, comparison));

    /// <summary>
    /// Why what the last build here was given is not what this one is, in what its build system does not wholly work out
    /// again (<see cref="IBuildAdapter.GivenUnkept"/>), or nothing says that it is; <see langword="null"/> where it is the same,
    /// or there is none of it.
    /// </summary>
    /// <param name="before">What the last build recorded, by its hash.</param>
    /// <param name="now">What this one is given, by its hash.</param>
    private static string? GivenOtherwise(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> now)
    {
        if (now.Count == 0)
        {
            return null;
        }

        if (before.Count == 0)
        {
            return "no record of what the last build here was given: an earlier version wrote none, so nothing here can say "
                + "that what it made is what this build would make";
        }

        if (Untold(now) is { } untold)
        {
            return $"a build given what cannot all be told: {untold}, so nothing here can say it is what the last build here was given";
        }

        return Changed(before, now) is { } changed
            ? $"a build given otherwise: {changed} is not as the last build here recorded it, and the build system does not "
                + $"work out again all that came of it, so it would take what that build made for this one's{EveryRead(now, changed)}"
            : null;
    }

    /// <summary>
    /// Why a variable counts that no file of the tree names, after a sentence that says another value of <paramref name="changed"/>
    /// is why a build is not gone on from: the read of every variable the files make (<see cref="BuildAdapters.EveryRead"/>);
    /// nothing where they make none, or <paramref name="changed"/> is no variable.
    /// </summary>
    /// <param name="given">What the build is given.</param>
    /// <param name="changed">What of it is another, as a sentence names it.</param>
    private static string EveryRead(IReadOnlyDictionary<string, string> given, string changed)
        => changed.StartsWith(BuildAdapters.VariableGiven, StringComparison.Ordinal)
            && given.Keys.FirstOrDefault(name => name.StartsWith(BuildAdapters.EveryRead, StringComparison.Ordinal)) is { } every
                ? $" - its files read every variable, by {every[BuildAdapters.EveryRead.Length..]}, so another value of any one counts"
                : string.Empty;

    /// <summary>What of <paramref name="given"/> cannot all be told, and why; <see langword="null"/> where all of it is.</summary>
    private static string? Untold(IReadOnlyDictionary<string, string> given)
        => given.Where(pair => pair.Value == BuildRecord.Untold).Select(pair => pair.Key).Order(StringComparer.Ordinal).FirstOrDefault() is { } untold
            ? $"{untold}, as a file that says it cannot be read"
            : null;

    /// <summary>The first by name that one of the two holds and the other holds otherwise, or not at all; <see langword="null"/> where none is.</summary>
    private static string? Changed(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> now)
        => Differing(before, now).FirstOrDefault();

    /// <summary>
    /// Each name that one of the two holds and the other holds otherwise, or not at all, in order. What could not be told is
    /// never what it was.
    /// </summary>
    private static IEnumerable<string> Differing(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> now)
        => now.Keys.Union(before.Keys, StringComparer.Ordinal)
            .Where(name => before.GetValueOrDefault(name) is var was
                && (was == BuildRecord.Untold || !string.Equals(was, now.GetValueOrDefault(name), StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);

    /// <inheritdoc/>
    public async Task<string?> UnprovedAsync(HarnessConfig config, BuildRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);

        var adapter = BuildAdapters.For(request.Project.Type);
        var directory = request.BuildDirectory;

        var record = BuildRecord.In(_fileSystem, directory);

        if (adapter.DefinitionKinds is null || (record is null && Unaccounted(directory) is null))
        {
            return null;
        }

        const string Rebuild = "; build the leg";
        var lastBuild = $"the last build of project '{request.Project.Name}' where they run";

        // With no record of the directory, as where its removal was stopped, what a build there proved says nothing of it.
        if (record is null || BuildProof.Of(_fileSystem, request.TreeRoot, directory, request.Project.Name) is not { } last)
        {
            return $"nothing says what {lastBuild} came to or was given, as no build of it this version made is recorded "
                + "there, so what they run can be of any tree" + Rebuild;
        }

        if (last.Verdict is not { } verdict)
        {
            return $"{lastBuild} never finished, so what they run can be what an earlier one left{Rebuild}";
        }

        if (verdict != Verdicts.Display(LegVerdict.Passed))
        {
            return $"{lastBuild} came to '{verdict}', so what they run can be what an earlier one left{Rebuild}";
        }

        if (last.Removed)
        {
            return "another project's build there has removed something to make it again, which what they run can need, and can "
                + "be nothing that one makes" + Rebuild;
        }

        var environment = BuildAdapters.EnvironmentFor(request.Variant.Overlay(config, request.Project), request);
        var (given, _, _, tree) = await GivenAsync(config, request, adapter, environment, cancellationToken).ConfigureAwait(false);

        if (Untold(given) is { } untold)
        {
            return $"what a build would be given cannot all be told: {untold}, so nothing says it is what {lastBuild} was given";
        }

        if (Changed(last.Given, Asked(request, given)) is { } otherwise)
        {
            return $"{otherwise} is not as {lastBuild} recorded it, so a build would make other than what they run{EveryRead(given, otherwise)}{Rebuild}";
        }

        if (last.Defined is not { } then || tree?.Defined is not { } now)
        {
            return $"the files that say which tests there are could not be told, for {lastBuild} or now, so nothing says "
                + "that build made them all" + Rebuild;
        }

        // Which tests there are can come of any file a configure read, wherever it is: this project's, and the last there,
        // which can be another's.
        var held = await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, (last.Configured?.Keys ?? []).Union(record.Configured?.Keys ?? [], StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);

        IEnumerable<string> Reread(IReadOnlyDictionary<string, string>? configured)
            => configured is null ? [] : Differing(configured, configured.Keys.ToDictionary(name => name, name => held[name], StringComparer.Ordinal));

        if (Differing(then, now).Union(Reread(last.Configured), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } changed)
        {
            return $"what says which tests there are has changed since {lastBuild}, and a test added since is in no build: "
                + Names.All(changed) + Rebuild;
        }

        // Another project can have been built there since, of files that said otherwise: it configures the same directory,
        // or makes some of the same things.
        return Differing(record.Defined, now).Union(Reread(record.Configured), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } since
            ? "what says which tests there are said otherwise when another project was last built where they run, which can have "
                + $"made what they run: {Names.All(since)}{Rebuild}"
            : null;
    }

    /// <summary>What a build is given, by its hash (<see cref="IBuildAdapter.GivenUnkept"/>), with what it is asked to build.</summary>
    private static Dictionary<string, string> Asked(BuildRequest request, IReadOnlyDictionary<string, string> given)
        => new(given, StringComparer.Ordinal)
        {
            [BuildProof.Asked] = Hashed(string.Join('\n', [request.Project.Type.ToLowerInvariant(), request.Project.Path, .. request.Project.Targets ?? []])),
        };

    private static string Hashed(string text) => FileContentHash.OfText(text);

    /// <summary>A build stopped for the room it left: a person's to free, though its verdict is that of one stopped from outside.</summary>
    private static ReachedVerdict UnderItsFloor(string why) => ReachedVerdict.Of(LegVerdict.Stopped, why) with { Mend = new EndMend(EndMendedBy.Person) };

    /// <summary>
    /// Whether <paramref name="raised"/>, met by the work of a build under a floor, is what want of room may explain, asked of
    /// the room (<see cref="RoomFloorWatch.Explains"/>): a write that failed - or several raised together, each one, as a
    /// phase raises the lines it could not tell beside the write that ended it (<see cref="KnownCauses.EachIs"/>). A denial
    /// and the system's abort of a call are no want of room, nor is anything met beside them: each passes, said as what it is.
    /// </summary>
    private static bool Filled(Exception raised) => KnownCauses.EachIs(raised, static part => part is IOException);

    /// <summary>
    /// What <paramref name="request"/>'s build is given that its build system does not wholly work out again
    /// (<see cref="IBuildAdapter.GivenUnkept"/>), each by its hash, and as it stands; each read of its tree's files that can be
    /// of a variable none of it is (<see cref="BuildGiven.Untracked"/>); and what those files say of it.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, string> Given, IReadOnlyCollection<string> Says, IReadOnlyList<string> Untracked, TreeSays? Tree)> GivenAsync(
        HarnessConfig config,
        BuildRequest request,
        IBuildAdapter adapter,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        var tree = await TreeSaysAsync(config, request, adapter, cancellationToken).ConfigureAwait(false);
        var (given, untracked) = GivenBy(config, request, adapter, environment, tree, tree?.Made ?? adapter.NoReads());

        return (Hashes(given), [.. given.Values.OfType<string>()], untracked, tree);
    }

    /// <summary>What <paramref name="request"/>'s build is given, by what the files of its tree say of it and <paramref name="made"/>, their reads no one text of them tells.</summary>
    private BuildGiven GivenBy(
        HarnessConfig config,
        BuildRequest request,
        IBuildAdapter adapter,
        IReadOnlyDictionary<string, string?> environment,
        TreeSays? tree,
        MadeVariables made)
        => adapter.GivenUnkept(
            config,
            request,
            ProcessRunner.Sees(environment),
            tree?.Variables,
            made,
            _fileSystem,
            program => _buildDirectoryGuard.Starts(program, PathSearch.For(environment, request.ProgramDirectories)));

    /// <summary>What a build is given, each by its hash.</summary>
    private static Dictionary<string, string> Hashes(IReadOnlyDictionary<string, string?> given)
        => given.ToDictionary(pair => pair.Key, pair => pair.Value is { } value ? Hashed(value) : BuildRecord.Untold, StringComparer.Ordinal);

    /// <summary>What the files of a tree say of its build, whatever it makes of them.</summary>
    /// <param name="Files">How many bytes each of them holds, by path: of a link, the file it leads to.</param>
    /// <param name="Dated">When each of them that says was last written, likewise.</param>
    /// <param name="Links">Where each link leads, by path, as <see cref="BuildRecord.Links"/> says it.</param>
    /// <param name="Defined">The content hash, by path, of each file that says what there is to build (<see cref="IBuildAdapter.DefinitionKinds"/>), what one of them brings in (<see cref="MadeImports"/>) among them.</param>
    /// <param name="Variables">The variables those files name (<see cref="IBuildAdapter.VariablesNamedIn"/>), in any case.</param>
    /// <param name="Made">Their reads of the environment whose variable no one text of them tells.</param>
    /// <param name="Again">
    /// Reads those anew, of the same texts, for a build whose restore can have told more of them by its end
    /// (<see cref="BuildAdapters.Retold"/>); <see langword="null"/> where nothing beyond the files is asked of them.
    /// </param>
    private sealed record TreeSays(
        IReadOnlyDictionary<string, long> Files,
        IReadOnlyDictionary<string, DateTime> Dated,
        IReadOnlyDictionary<string, string> Links,
        IReadOnlyDictionary<string, string> Defined,
        IReadOnlySet<string> Variables,
        MadeVariables Made,
        Func<MadeVariables>? Again);

    /// <summary>
    /// What the files of <paramref name="request"/>'s tree say of its build - those git tracks; those it would add, as a
    /// test is added before its files are; those it is told to ignore one by one, as a person's own settings are; and the
    /// same of each repository in it, as a submodule is (<see cref="NestedRepository"/>), but for another worktree of the
    /// tree's own or an agent's repository made from it, whose files are that one's - or <see langword="null"/> where nothing
    /// is asked of them, or they could not all be listed and read. One that is not there says nothing, though git tracks it, nor does a link to
    /// nothing; and what is in a leg's build, or the harness's own directory, comes and goes with each build and run, as
    /// does what a build makes beside a project (<see cref="IBuildAdapter.MakesWhileItBuilds"/>), and is none of the
    /// tree's, whatever git is told to ignore. No more is a link that leads there, or one git is told to ignore that
    /// leads to a directory, as it lists nothing of a directory it is told to.
    /// </summary>
    private async Task<TreeSays?> TreeSaysAsync(
        HarnessConfig config,
        BuildRequest request,
        IBuildAdapter adapter,
        CancellationToken cancellationToken)
    {
        if (adapter.DefinitionKinds is not { } kinds)
        {
            return null;
        }

        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        var dated = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        var links = new Dictionary<string, string>(StringComparer.Ordinal);
        var ways = new Dictionary<string, bool>(StringComparer.Ordinal);
        var repositories = new NestedRepositoryFiles(_gitClient, _fileSystem, request.TreeRoot, why => _output.Warn(CommandName, why));
        string? shared = null;
        (string Checkout, string Objects)? lends = null;
        StringComparison comparison;

        try
        {
            comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, request.TreeRoot));

            string[] made = [HarnessLayout.DirectoryName + "/", .. LegsBuilds(config, request).Select(build => Below(request.TreeRoot, build, comparison) + "/")];

            await AddFilesAsync(
                null,
                path => !adapter.MakesWhileItBuilds(path) && !made.Any(directory => path.StartsWith(directory, comparison))).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            // Which variables they name cannot be told either, and no build goes on from one given what cannot all be told.
            return null;
        }

        var defined = new Dictionary<string, string>(StringComparer.Ordinal);
        var variables = new HashSet<string>(EnvironmentVariables.ConfiguredNames);
        var reads = Reads();
        var texts = new List<(string Path, string Whole, string Text)>();
        var open = new Queue<string>(files.Keys.Where(kinds.Names));

        while (open.TryDequeue(out var path) || reads.Take(out path))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var content = new MemoryStream();

                var whole = SpeltPath.ByName(path, request.TreeRoot);

                using (var stream = _fileSystem.OpenRead(whole))
                {
                    await stream.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
                }

                defined[path] = FileContentHash.Of(content.GetBuffer().AsSpan(0, (int)content.Length));
                content.Position = 0;

                using var reader = new StreamReader(content, Encoding.UTF8);
                var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);

                texts.Add((path, whole, text));
                reads.In(path, whole);
                variables.UnionWith(adapter.VariablesNamedIn(text, reads));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // Gone since it was listed, or a link to nothing, which its build system can read no more of.
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return null;
            }
        }

        return new TreeSays(files, dated, links, defined, variables, reads, adapter is DotnetAdapter && reads.Asks ? Again : null);

        MadeVariables Reads()
        {
            var made = adapter.NoReads();

            made.Among(files.Keys, kinds.Names);
            return made;
        }

        MadeVariables Again()
        {
            var made = Reads();

            foreach (var (path, whole, text) in texts)
            {
                made.In(path, whole);
                _ = adapter.VariablesNamedIn(text, made);

                while (made.Take(out _))
                {
                    // Read in its turn: the texts hold each file found so.
                }
            }

            return made;
        }

        // Adds each file that counts, of the tree's own repository or of one nested in it, and of every repository git lists
        // in that as one name: each submodule, and any other that has a .git directory of its own. The checkout of a repository
        // that stands elsewhere (OtherCheckouts) is no part of the tree, and git says one no index records by a separator after it.
        async Task AddFilesAsync(NestedRepository? nested, Func<string, bool> counts)
        {
            var below = nested is null ? string.Empty : Below(request.TreeRoot, nested.WorkTree) + "/";
            var (listed, ignored) = nested is null
                ? (await _gitClient.ListTreeFilesAsync(request.TreeRoot, cancellationToken: cancellationToken).ConfigureAwait(false),
                    await _gitClient.ListIgnoredFilesAsync(request.TreeRoot, cancellationToken).ConfigureAwait(false))
                : await repositories.ListAsync(nested, cancellationToken).ConfigureAwait(false);

            foreach (var (path, ignores) in GitName.PathsOf(listed).Select(name => (below + name, false))
                .Concat(GitName.PathsOf(ignored).Select(name => (below + name, true)))
                .Where(one => counts(one.Item1)))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!Counts(Path.GetDirectoryName(path.TrimEnd('/'))!, counts))
                {
                    continue;
                }

                var whole = Path.Combine(request.TreeRoot, path.TrimEnd('/'));
                var standing = _fileSystem.StandingOf(whole);

                if (standing?.Link ?? _fileSystem.IsLink(whole))
                {
                    if (LeadsTo(path.TrimEnd('/'), counts, ignores) is not { } to)
                    {
                        continue;
                    }

                    standing = _fileSystem.StandingOf(to);
                }

                if (standing is not null)
                {
                    files[path] = standing.Length;

                    if (standing.Written is { } written)
                    {
                        dated[path] = written;
                    }
                }
                else if (WorktreeInspector.HoldsOwnGitOrUnlooked(_fileSystem, whole)
                    && UnfollowedFiles.LinkOnTheWay(_fileSystem, request.TreeRoot, whole, itself: true) is null
                    && await NestedRepository.AtAsync(_fileSystem, whole, cancellationToken).ConfigureAwait(false) is var found
                    && !await IsTheTreesAsync(found).ConfigureAwait(false)
                    && !(path.EndsWith('/') && found.IsNamedByAFile && OtherCheckouts.Is(_fileSystem, _gitClient.Pins, request.TreeRoot, await SharedAsync().ConfigureAwait(false), found)))
                {
                    await AddFilesAsync(found, counts).ConfigureAwait(false);
                }
            }
        }

        // Whether it is another tree of the repository this one is of: a worktree, whose git directory they share, or an
        // agent's repository, which is told by its mark.
        async Task<bool> IsTheTreesAsync(NestedRepository nested)
        {
            if (NestedRepository.SharedBy(nested.GitDirectory) == nested.GitDirectory)
            {
                // Git is asked of this tree's repository, once however many agents' there are, and only where one is marked.
                if (AgentRepositoryMark.OfMet(_fileSystem, nested.WorkTree) is not { } mark)
                {
                    return false;
                }

                lends ??= await _gitClient.GetMainWorktreeAsync(request.TreeRoot, cancellationToken).ConfigureAwait(false) is { IsBare: false } main
                    ? (main.Path, await AgentRepositoryMark.ObjectsOfAsync(_gitClient, _fileSystem, main.Path, cancellationToken).ConfigureAwait(false))
                    : (string.Empty, string.Empty);

                return lends is var (checkout, objects) && checkout.Length > 0 && mark.IsMadeFrom(_fileSystem, nested.WorkTree, checkout, objects);
            }

            return nested.IsLinkedWorktreeOf(_fileSystem, _gitClient.Pins, await SharedAsync().ConfigureAwait(false));
        }

        // The git directory this tree's repository shares with its worktrees; nothing where git finds none.
        async Task<string> SharedAsync()
            => shared ??= await _gitClient.GetLocationAsync(request.TreeRoot, cancellationToken).ConfigureAwait(false) is { } own
                ? NestedRepository.SharedBy(own.GitDirectory)
                : string.Empty;

        // Whether what is in a directory of the tree counts: git goes through a link to one, as it does a junction on
        // Windows, and lists what it leads to and not itself.
        bool Counts(string directory, Func<string, bool> counts)
        {
            if (directory.Length == 0)
            {
                return true;
            }

            if (!ways.TryGetValue(directory, out var known))
            {
                ways[directory] = known = Counts(Path.GetDirectoryName(directory)!, counts)
                    && (!_fileSystem.IsLink(Path.Combine(request.TreeRoot, directory))
                        || LeadsTo(PathContainment.Forward(directory), counts, ignored: false) is not null);
            }

            return known;
        }

        // Where a link that counts leads, which is kept: nowhere, for links that lead round to
        // each other. But not past a place the walk could not see past, which may hide a change behind the link: that is
        // raised, and the build refused naming the place.
        string? LeadsTo(string link, Func<string, bool> counts, bool ignored)
        {
            try
            {
                var to = _fileSystem.ResolveLinks(Path.Combine(request.TreeRoot, link));
                var directory = _fileSystem.IsDirectoryOrUnlooked(to);
                var below = Below(request.TreeRoot, to, comparison);

                if (!counts(below + "/") || (ignored && directory))
                {
                    return null;
                }

                links[link] = Hashed(below) + (directory ? BuildRecord.ToDirectory : string.Empty);

                return to;
            }
            catch (IOException)
            {
                links[link] = BuildRecord.Absent;

                return null;
            }
        }
    }

    /// <summary>
    /// Every directory a leg of <paramref name="request"/>'s tree is built in: those its configuration names, whether one is
    /// there yet or not, and those a build recorded itself in. A project at the tree's root would otherwise take what
    /// another leg's build made for its own, and fail to compile it twice (CS0579).
    /// </summary>
    private IReadOnlyList<string> LegsBuilds(HarnessConfig config, BuildRequest request)
    {
        var root = Path.Combine(request.TreeRoot, VariantKey.BuildRootName);
        var builds = config.Legs.Values
            .Select(leg => VariantKey.For(config, leg, request.PlatformKey).DirectoryUnder(request.TreeRoot))
            .Append(request.BuildDirectory)
            .ToList();

        try
        {
            if (_fileSystem.IsDirectoryOrUnlooked(root))
            {
                builds.AddRange(_fileSystem.EnumerateDirectories(root).Where(directory => _fileSystem.IsFileOrUnlooked(Path.Combine(directory, BuildRecord.FileName))));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A build no leg names any more, where the builds cannot be listed, is at worst one whose files fail this one.
        }

        return [.. builds.Select(build => SpeltPath.ByName(build)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Every file this build must produce, resolved for the platform it ran on.
    /// </summary>
    /// <remarks>
    /// An entry naming no path for this platform contributes none, rather than contributing an
    /// empty one: that would resolve to the build directory itself, which <c>FileExists</c> never
    /// finds, failing a build that produced everything it actually named. The caller refuses a
    /// project with any such entry, so this never silently shortens the list of files a build is
    /// held to. What is reported afterwards is the resolved path rather than the entry as written:
    /// an entry naming one file per platform would otherwise report every platform's spelling,
    /// leaving the reader to work out which this leg actually missed.
    /// </remarks>
    /// <param name="request">The build, carrying the platform it ran on.</param>
    /// <param name="buildDirectory">The directory the paths are relative to.</param>
    private static IEnumerable<string> ExpectedOutputs(BuildRequest request, string buildDirectory)
        => request.Project.DeclaredOutputs(request.PlatformKey).Select(path => Path.Combine(buildDirectory, path));

    /// <summary>
    /// Why the outputs <paramref name="request"/>'s project declares are no evidence of its build: some are made by another configuration of its build directory alone (<see cref="CMakeToolchainReader.OfAnother"/>), so that what stands
    /// there an earlier build left. With what to write. Null where none is.
    /// </summary>
    private string? AnothersOutputs(HarnessConfig config, BuildRequest request, string buildDirectory)
    {
        var declared = request.Project.DeclaredOutputs(request.PlatformKey).ToLookup(path => SpeltPath.WholeOrThrow(path, buildDirectory), PathCase.In(_fileSystem, buildDirectory));
        var (built, others) = _toolchainReader.OfAnother(buildDirectory, [.. declared.Select(path => path.Key)]);

        if (others.Count == 0)
        {
            return null;
        }

        var said = others.OrderBy(other => other.Key, StringComparer.Ordinal).SelectMany(other => declared[other.Key].Select(path =>
        {
            var parts = path.Split('/');
            var at = Array.FindIndex(parts, part => string.Equals(part, other.Value, StringComparison.OrdinalIgnoreCase));

            if (at >= 0)
            {
                parts[at] = BuildOutput.ConfigDirectoryPlaceholder;
            }

            return $"'{path}', which '{other.Value}' makes" + (at >= 0 ? $": write '{string.Join('/', parts)}'" : string.Empty);
        }));

        // Without a generator's name there {configDir} names nothing.
        if (new CMakeAdapter().GeneratorOf(config, request.Variant.Toolchain) is null)
        {
            said = said.Append($"name '{_buildDirectoryGuard.Read(buildDirectory)?.Generator}' as the generator of toolchain '{request.Variant.Toolchain}', without which {BuildOutput.ConfigDirectoryPlaceholder} names nothing");
        }

        return $"project '{request.Project.Name}' declares buildOutputs of another configuration than the '{built}' this leg builds, so what stands there is another build's - {ReportText.Clauses(said)}";
    }

    /// <summary>
    /// The tracked files whose content decides whether this variant's build directory can be kept,
    /// and which the build's guards watch; or an empty list, and why, when git could not be asked.
    /// </summary>
    /// <remarks>
    /// An empty list fails closed everywhere it goes. The decision has no set to compare a record
    /// against, and starts from clean; the guards have nothing to watch, and the leg is unmeasured; and
    /// the record the build writes as it begins holds no fingerprint, so the next build cannot conclude
    /// the tree held still either, and starts from clean too.
    /// <para>
    /// Narrowed to the files that can actually affect this build, by what the project declares or
    /// else by what its type reads. Every tracked file was the first answer and it is the safe one,
    /// but it makes a documentation edit discard a warm build directory on every leg — measured on
    /// a consumer's tree, one markdown file put two legs through a full rebuild. Why narrowing
    /// cannot hand anybody a stale binary is set out on <see cref="BuildInputKinds"/>.
    /// </para>
    /// </remarks>
    private async Task<(IReadOnlyList<string> Inputs, string? Unmeasurable)> TrackedInputsAsync(
        BuildRequest request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> tracked;

        try
        {
            tracked = await _gitClient
                .ListTrackedFilesAsync(_fileSystem, request.TreeRoot, why => _output.Warn(CommandName, $"{request.Leg}: {ReportText.Sentence(why)}"), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Told apart from a set that is legitimately empty, which the caller reads as nothing
            // to watch. Nobody asked git and git said nothing are different facts, and only one of
            // them means the tree can be said to have held still.
            _output.Warn(CommandName, $"{request.Leg}: the files git tracks could not be listed: {ReportText.Sentence(ex.Message)}");
            return ([], $"the files git tracks in '{request.TreeRoot}' could not be listed: {ex.Message}");
        }

        // A tree git tracks nothing in is said, not passed over: nothing is watched while this builds,
        // and the record it leaves holds no fingerprint, so the next build of this variant starts from
        // clean. A copy a sync made was exactly such a tree, until each sync staged what it carried -
        // and every build there rebuilt from clean with no word about why.
        if (tracked.Count == 0)
        {
            _output.Warn(
                CommandName,
                $"{request.Leg}: git tracks no file in '{request.TreeRoot}', so nothing is watched while this builds "
                + "and nothing it records lets the next build keep this directory: nothing here can say the "
                + "tree held still. A host's copy has what each sync carries staged by that sync.");
        }

        // What the project says replaces what its type reads, and only where it says something: a
        // file giving the list empty was refused when it was read, and one a caller builds empty is
        // no statement that nothing affects its build.
        var kinds = request.Project.RebuildableFormats is { Count: > 0 } formats
            ? new BuildInputKinds(formats)
            : BuildAdapters.For(request.Project.Type).InputKinds;

        if (!kinds.Narrows)
        {
            return (tracked, null);
        }

        var narrowed = tracked.Where(kinds.Covers).ToList();

        // A narrowing that removes every tracked file leaves nothing to watch, and nothing to watch
        // is reported as a span with nothing to say about it. That is right for a repository that
        // genuinely tracks none of its language's files and wrong for a list with a typo in it, and
        // the two are indistinguishable from here — so it is said rather than decided. Said, because
        // a guard that is off must never be off quietly.
        if (narrowed.Count == 0 && tracked.Count > 0)
        {
            var source = request.Project.RebuildableFormats is { Count: > 0 }
                ? "this project's rebuildableFormats"
                : $"the kinds a '{request.Project.Type}' project reads";

            _output.Warn(
                CommandName,
                $"{request.Leg}: none of the {ReportText.Counted(tracked.Count, "tracked file")} is a build input by "
                + $"{source}, so nothing was watched while this built and nothing here can say the "
                + "tree held still.");
        }

        return (narrowed, null);
    }

    /// <summary>
    /// Why what changed in the tree since the previous build began is not what the build system works out again: what says
    /// what there is to build, where it keeps what it made by that; an input its date hides - dated no later than the
    /// newest file that build left; a link that leads elsewhere; or a file that is gone, of which a copy can stand. Or why
    /// that could not be told; <see langword="null"/> where none is.
    /// </summary>
    /// <remarks>
    /// What changed is the question no clock can answer wrongly, and it is asked by content,
    /// or, after a build that never finished, by whether the file was written again at all, a question
    /// of equality too. Whether the build system will see an input is asked by date, as the build system
    /// asks: one dated after everything the build left is newer than every output that reads it. The
    /// directory of a build that never finished is read for its newest file only where an input
    /// changed. A file of the tree, git tracking it or not, is also compared by whether it was there:
    /// one gone has no date to be seen by (<see cref="StillThere"/>).
    /// </remarks>
    private string? ChangedSinceRecord(
        BuildRequest request,
        BuildRecord previous,
        InputSnapshot current,
        TreeSays? tree,
        bool keepsWhatDefinitionsMade,
        string buildDirectory)
    {
        var finished = previous.Newest is not null;
        var newest = previous.Newest;
        var read = finished;

        if (keepsWhatDefinitionsMade && tree is not null && Redefined(request, previous, tree, finished) is { } redefined)
        {
            return redefined;
        }

        // One that is gone is seen gone by the build system, which never asks its date, or is asked for below.
        foreach (var file in current.Files.Where(file => file.Length != InputFingerprint.AbsentLength))
        {
            var path = file.Path;

            // One the record never held is new to the set since, and judged as a file outside it is.
            if (previous.Contents.GetValueOrDefault(path) is not { } was)
            {
                continue;
            }

            var differs = !was.Equals(file.Content, StringComparison.Ordinal);

            // Content that held, in a build that finished, is what its guards vouched for.
            if (!differs && (finished || !previous.Written.TryGetValue(path, out _)))
            {
                continue;
            }

            var missed = differs
                ? Missed(path, $"'{path}' differs from what this directory was last given to build", unlessWritten: null)
                : Missed(path, $"'{path}' {WrittenAgain}", previous.Written[path]);

            if (missed is not null)
            {
                return missed;
            }
        }

        if (tree is null)
        {
            return null;
        }

        if (previous.Tree is not { } before)
        {
            return "no list to compare: the last build here recorded none of its tree's files, so nothing here can say which "
                + "are gone, or came";
        }

        // Where there was something and still is, be it what a link led to or not.
        if (Differing(previous.Links, tree.Links).ToList() is { Count: > 0 } leadElsewhere
            && And(previous.Links.Keys.Concat(before.Keys)) is var stood
            && And(tree.Links.Keys.Concat(tree.Files.Keys)) is var stands
            && leadElsewhere.Find(link => stood.Contains(link) && stands.Contains(link)) is { } elsewhere)
        {
            return $"a link that leads elsewhere: '{elsewhere}' was not the link it is as the last build here began, or is none "
                + "now, and a build system asks only the date of what is there";
        }

        // Asked of the file itself too: one git lists no more, since it was told to ignore its directory, is still there.
        return StillThere(
            [.. before
                .Where(file => !tree.Files.ContainsKey(file.Key) && !_fileSystem.IsFileOrRaise(Path.Combine(request.TreeRoot, file.Key)))
                .OrderBy(file => file.Key, StringComparer.Ordinal)],
            buildDirectory);

        // Each of them, and each directory one of them is in.
        static HashSet<string> And(IEnumerable<string> files)
        {
            var all = new HashSet<string>(StringComparer.Ordinal);

            foreach (var file in files)
            {
                for (var path = file; path.Length > 0 && all.Add(path); path = path[..Math.Max(0, path.LastIndexOf('/'))])
                {
                }
            }

            return all;
        }

        // Why the build system could miss the change of a file that how says, by its date; null where it would see it, and
        // where the file was last written at the one time that says it did not change.
        string? Missed(string path, string how, DateTime? unlessWritten)
        {
            DateTime written;
            DateTime dated;

            try
            {
                written = WrittenAt(request, path);

                // Of a link, some build systems ask its own date, and others that of what it leads to.
                var own = _fileSystem.LastWriteTimeUtc(Path.Combine(request.TreeRoot, path));

                dated = own < written ? own : written;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return $"an undated input: '{path}' changed, or may have, and could not be dated against what "
                    + $"this directory holds: {ex.Message.TrimEnd('.')}";
            }

            if (written == unlessWritten)
            {
                return null;
            }

            if (!read)
            {
                var left = Survey(buildDirectory);

                if (left.Unreadable is { } unreadable)
                {
                    // Without the newest date nothing says the build system will see the change, which is
                    // the absence of an answer, and rebuilds for that reason alone.
                    return $"an unreadable build directory: '{path}' changed, and what this directory holds "
                        + $"could not all be read to date it against: {unreadable.TrimEnd('.')}";
                }

                newest = left.Newest;
                read = true;
            }

            // With nothing in the directory, there is nothing a change could be dated behind.
            if (newest is null || dated > newest.LastWriteTimeUtc)
            {
                return null;
            }

            var where = finished ? "the newest file that build left" : "the newest file in the directory";

            return $"a change a build system could miss: {how}, and is dated {dated:u}, no later than "
                + $"'{newest.Path}' at {newest.LastWriteTimeUtc:u}, {where} - as a stepped clock, or a tool that "
                + "keeps a file's old time, leaves it";
        }
    }

    /// <summary>What is said of a file that a build which never finished may have read as it no longer is, or has not been since.</summary>
    private const string WrittenAgain = "was written again after the last build began, which never finished and may have read it in between";

    /// <summary>
    /// Why what the last build made can be of what was said of it before: a file that says what there is to build
    /// (<see cref="IBuildAdapter.DefinitionKinds"/>, and what those bring in) is not as that build read it, came or is gone,
    /// or may not be as one that never finished read it. Or why that could not be told; <see langword="null"/> where each is as it was.
    /// </summary>
    private string? Redefined(BuildRequest request, BuildRecord previous, TreeSays tree, bool finished)
    {
        const string Stands = "what that build made by what it said can stand, however new it is";

        if (Changed(previous.Defined, tree.Defined) is { } changed)
        {
            return $"what there is to build is said otherwise: '{changed}' is not as the last build here read it, and {Stands}";
        }

        if (finished)
        {
            return null;
        }

        foreach (var path in tree.Defined.Keys.Order(StringComparer.Ordinal))
        {
            try
            {
                if (previous.Written.TryGetValue(path, out var written) && WrittenAt(request, path) != written)
                {
                    return $"what there is to build may have been said otherwise: '{path}' {WrittenAgain}, and {Stands}";
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return $"an undated input: whether '{path}' was written again since the last build began could not be told: "
                    + ex.Message.TrimEnd('.');
            }
        }

        return null;
    }

    /// <summary>
    /// Why a build can have left a copy of one of <paramref name="gone"/> in <paramref name="buildDirectory"/>, where what
    /// it built and its tests would go on reading it: a file there has its name, in any case, and a size that it had. Or
    /// why whether one does could not be told; <see langword="null"/> where none has.
    /// </summary>
    /// <param name="gone">What <see cref="BuildRecord.Tree"/> says of each file of the tree that is gone since the last build here began.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <remarks>
    /// Told by what is there, as nothing says which files a build copies: MSBuild removes those it copied for an item of
    /// its own, and no build system does what a step of the project's copied. A project whose own target copied its tests'
    /// data was measured to pass on a file it no longer had, which a build from clean failed. A copy under another name, or
    /// made into something else, is an output as any other, which its rule makes again as it says: for an input that is
    /// gone, one of CMake's does, and one of MSBuild's that asks the time of its inputs alone does not.
    /// </remarks>
    private string? StillThere(IReadOnlyList<KeyValuePair<string, IReadOnlyList<long>>> gone, string buildDirectory)
    {
        if (gone.Count == 0)
        {
            return null;
        }

        var byName = gone.ToLookup(file => Path.GetFileName(file.Key), StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var file in _fileSystem.EnumerateWrittenFiles(buildDirectory))
            {
                var below = Below(buildDirectory, file.Path);

                if (!BuildRecord.Holds(below)
                    && byName[Path.GetFileName(below)].FirstOrDefault(one => one.Value.Contains(file.Length)) is { Key: { } copied })
                {
                    return $"a file gone that this directory can hold a copy of: '{copied}' was in the tree as the last build "
                        + $"here began, and this directory's '{below}' has its name and a size it had, which no build need remove";
                }
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"an unreadable build directory: '{gone[0].Key}' is gone, and whether this directory holds a copy of it "
                + $"could not be read: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>
    /// What a build records as it begins: every input's content as the build system is given it, and - where
    /// one could not be read - that nothing it stamps can be ordered; what the files of its tree are, and say
    /// of the build; and when each of either that says something had last been written.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    /// <param name="given">What the build system does not wholly work out again, by its hash.</param>
    /// <param name="tree">What the files of its tree say; <see langword="null"/> where nothing is asked of them, or they could not be told.</param>
    /// <param name="last">What the last build in the directory recorded, where this one goes on from it.</param>
    /// <param name="builtFrom">
    /// The inputs as the build began, or <see langword="null"/> when none were watched, which leaves
    /// the next build no record to compare.
    /// </param>
    /// <remarks>
    /// The fingerprint is what makes the next build's staleness decision independent of the clock.
    /// Without it the only question that can be asked is whether a source is newer than an object,
    /// which is exactly the question a stepped clock answers wrongly. Taken as the build began, not
    /// after it: the build system read the tree it was given, and a file edited after the build ended
    /// is a change for the next build to date, not part of what this one built. The times are for a
    /// build that never finishes, whose guards never say whether its tree held still: an input whose
    /// time is not what it was is one written again since. One whose time could not be read is left
    /// out of them, and compared by its content alone.
    /// </remarks>
    private BuildRecord Began(
        BuildRequest request,
        IReadOnlyDictionary<string, string> given,
        TreeSays? tree,
        BuildRecord? last,
        InputSnapshot? builtFrom)
    {
        var files = builtFrom?.Files ?? [];
        var written = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        foreach (var path in files.Where(file => file.Length != InputFingerprint.AbsentLength).Select(file => file.Path).Union(tree?.Defined.Keys ?? []))
        {
            try
            {
                written[path] = WrittenAt(request, path);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Left out: this one is compared by its content alone - but never one whose link leads past a place the
                // walk could not see past, which is raised, naming the place.
            }
        }

        return new BuildRecord(
            Unrecorded(builtFrom),
            request.Variant.DirectoryName,
            Newest: null,
            files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal),
            written)
        {
            Project = request.Project.Name,
            Given = given,
            Tree = tree?.Files.ToDictionary(
                file => file.Key,
                file => (IReadOnlyList<long>)[.. (last?.Tree?.GetValueOrDefault(file.Key) ?? []).Append(file.Value).Distinct().Order()],
                StringComparer.Ordinal),
            Dated = tree?.Dated ?? new Dictionary<string, DateTime>(),
            Links = tree?.Links ?? new Dictionary<string, string>(),
            Defined = tree?.Defined ?? new Dictionary<string, string>(),
            Generated = last?.Generated ?? new Dictionary<string, string>(),
        };
    }

    /// <summary>
    /// When what the file or directory at <paramref name="path"/> of <paramref name="request"/>'s tree holds was last
    /// written: of a link, what it leads to.
    /// </summary>
    /// <exception cref="UntoldPathException">
    /// It is a link whose walk met a place it could not see past: never dated by its caller, nor left undated, but raised,
    /// naming the place, for the leg to refuse the run.
    /// </exception>
    private DateTime WrittenAt(BuildRequest request, string path)
    {
        var whole = Path.Combine(request.TreeRoot, path);
        var there = _fileSystem.IsLink(whole) ? _fileSystem.ResolveLinks(whole) : whole;

        return _fileSystem.IsDirectoryOrUnlooked(there) ? _fileSystem.DirectoryLastWriteTimeUtc(there) : _fileSystem.LastWriteTimeUtc(there);
    }

    /// <summary>Writes <paramref name="record"/> into <paramref name="buildDirectory"/>, over the one there.</summary>
    private void Record(string buildDirectory, BuildRecord record)
        => _fileSystem.WriteAllTextAtomic(Path.Combine(buildDirectory, BuildRecord.FileName), record.Write(), CancellationToken.None);

    /// <summary>
    /// Why nothing a build stamped can be ordered because one of <paramref name="phases"/> spanned a
    /// clock step, or <see langword="null"/> where none did.
    /// </summary>
    private static string? Stepped(IReadOnlyList<PhaseResult> phases)
        => phases.FirstOrDefault(phase => phase.ClockStepped) is { } stepped
            ? $"a clock step: the previous build's '{stepped.Phase}' phase spanned one, so nothing it stamped can be ordered"
            : null;

    /// <summary>
    /// Why nothing a finished build stamped can be ordered, or <see langword="null"/> when nothing
    /// doubted it.
    /// </summary>
    /// <param name="phases">The phases it ran.</param>
    /// <param name="seen">What its guards saw.</param>
    /// <param name="builtFrom">The inputs as it began.</param>
    /// <remarks>
    /// A tree that moved under the build is the same problem as a clock that stepped: what this
    /// directory holds was compiled from a tree no fingerprint describes. So is a directory something
    /// else used while it built. Each is said as itself, so the next build names what happened
    /// rather than a clock step that never did.
    /// </remarks>
    private static string? Unordered(IReadOnlyList<PhaseResult> phases, LegGuardReport seen, InputSnapshot? builtFrom)
    {
        if (Stepped(phases) is { } stepped)
        {
            return stepped;
        }

        if (Unrecorded(builtFrom) is { } unrecorded)
        {
            return unrecorded;
        }

        if (seen.Inputs?.Verdict() is { } moved)
        {
            return "a moving tree: the previous build's inputs could not be shown to hold still while it "
                + $"ran, so nothing it compiled can be matched to one tree - {moved.Detail}";
        }

        if (seen.Contention?.Verdict() is { } shared)
        {
            return "a shared build directory: the previous build could not be shown to have had its "
                + $"directory to itself, so nothing in it can be ordered - {shared.Detail}";
        }

        return null;
    }

    /// <summary>
    /// Why a record of <paramref name="builtFrom"/> would leave an input unchecked, or
    /// <see langword="null"/> when every input was read.
    /// </summary>
    /// <param name="builtFrom">The inputs as the build began.</param>
    /// <remarks>
    /// An input that could not be read leaves no line in the record, and a path the next build
    /// cannot find in the record is one its content comparison skips - so the file that was
    /// unreadable here is exactly the file that would go unchecked there. Marked instead, which
    /// costs one clean rebuild and cannot hand anybody a stale object. Asked of the record written
    /// as the build begins as well as the one written as it ends, so a build stopped part way leaves
    /// the same mark.
    /// </remarks>
    private static string? Unrecorded(InputSnapshot? builtFrom)
        => builtFrom?.Unreadable is [var first, ..]
            ? $"an unrecorded input: '{first.Path}' could not be read as the previous build began, so "
                + "nothing recorded what it was built from"
            : null;

    /// <summary>
    /// Why <paramref name="buildDirectory"/>, which holds no record, must start from clean - it holds
    /// files, and nothing says what they were built from - or <see langword="null"/> where it holds none.
    /// </summary>
    /// <remarks>
    /// A build writes its record before anything else it puts in its directory, so files with no record
    /// beside them were left by something no record describes: a clean start stopped part way through its
    /// delete, which can take the record and leave the objects the start was there to discard; a
    /// configure run by hand or by an editor; a cache that restored part of a directory; or an earlier
    /// version, which wrote none for a build that failed and that nothing doubted. Kept, they would be
    /// built on as though the tree they came from were known. What the harness itself keeps there
    /// (<see cref="BuildRecord.Holds"/>), as tests run without building do, is nothing a build left.
    /// </remarks>
    private string? Unaccounted(string buildDirectory)
    {
        if (!_fileSystem.IsDirectoryOrUnlooked(buildDirectory))
        {
            return null;
        }

        try
        {
            return _fileSystem.EnumerateWrittenFiles(buildDirectory)
                .Select(file => SpeltPath.Relative(buildDirectory, file.Path, StringComparison.Ordinal))
                .FirstOrDefault(below => !BuildRecord.Holds(below)) is { } found
                ? $"no record to compare: the directory holds files - '{PathContainment.Forward(found)}' "
                    + "among them - and no record of what they were built from, so nothing here can say the tree held still"
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return "an unreadable build directory: it holds no record, and whether it holds anything else could not be read: "
                + ex.Message.TrimEnd('.');
        }
    }

    /// <summary>
    /// Where a probe of <paramref name="request"/>'s build tells how long it has been waited for - a compiler asked its
    /// version, ninja asked its records - each said as the leg's own line: a probe runs to its end, however long it takes.
    /// </summary>
    private Action<Waiting.WaitTold> Told(BuildRequest request) => told => _output.Info(CommandName, $"{request.Leg}: {told.Line()}");

    /// <summary>How what a stop of a probe of the build could not reach or end is said: on the leg's own line, as a warning (<see cref="Processes.UnreachedSaying"/>).</summary>
    private Action<string> Said(BuildRequest request) => line => _output.Warn(CommandName, $"{request.Leg}: {line}");

    /// <summary>What ninja says of the outputs no target of this build produces any more; never a failure of the build.</summary>
    private async Task<NinjaDeadOutputs> ReadDeadOutputsAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
        => await _deadOutputCheck
            .CheckAsync(buildDirectory, request.ProgramDirectories, Said(request), _buildDirectoryGuard.Read(buildDirectory)?.MakeProgram, environment, Told(request), cancellationToken)
            .ConfigureAwait(false);

    /// <summary>
    /// The dependency report for a cmake build, or why it could not be produced.
    /// </summary>
    /// <returns>
    /// The report and no reason where the check ran, no report and no reason where the project is
    /// not one this check applies to, and a reason where the check was attempted and failed.
    /// </returns>
    /// <remarks>
    /// The reason is returned rather than warned about and dropped. The check's whole purpose is to
    /// catch a build directory whose objects record no headers, which is how a stale object survives
    /// a header change; a run that could not perform it and passed anyway reports "no such object
    /// found" when what happened is that nobody looked.
    /// </remarks>
    private async Task<(NinjaDependencyReport? Report, string? Unreadable)> ReadDependenciesAsync(
        BuildRequest request,
        string buildDirectory,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(request.Project.Type, "cmake", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null);
        }

        try
        {
            // The ninja the build itself ran, which only its own environment may have found - and
            // started in that environment, so one looked up by name is found on the PATH the build's
            // phases had, a host's own among them.
            var recorded = _buildDirectoryGuard.Read(buildDirectory)?.MakeProgram;

            return (await _dependencyCheck.CheckAsync(buildDirectory, request.ProgramDirectories, Said(request), recorded, environment, Told(request), cancellationToken).ConfigureAwait(false), null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            _output.Warn(CommandName, $"{request.Leg}: dependency records could not be read: {ReportText.Sentence(ex.Message)}");
            return (null, ex.Message);
        }
    }
}
