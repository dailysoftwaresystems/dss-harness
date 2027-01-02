using System.IO.Enumeration;
using System.Net;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Text;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Build;

/// <summary>
/// How one kind of project is configured and built. One adapter per build system, chosen by the
/// project's declared type, so nothing about a build system is compiled into the leg machinery.
/// </summary>
public interface IBuildAdapter
{
    /// <summary>The project type this adapter serves.</summary>
    string Type { get; }

    /// <summary>The program every phase this adapter runs starts, by the name it is started with.</summary>
    /// <remarks>
    /// Named once, here, and read both by the phases and by the survey that decides whether a host
    /// can run a leg: a survey spelling it again for itself would be a second list, and a second list
    /// is how a leg came to be called runnable on a host where its build tool could not be found.
    /// </remarks>
    string Program { get; }

    /// <summary>
    /// Whether this build system picks the compiler it builds with itself - the .NET SDK and Dart's each the one they
    /// ship - so that a leg naming no toolchain, of a project declaring none for its system, builds all the same, as the
    /// variant <see cref="Type"/> names (<see cref="VariantKey.For"/>). CMake picks whatever compiler it finds first, so
    /// its legs name the toolchain that says which.
    /// </summary>
    bool PicksItsOwnCompiler { get; }

    /// <summary>
    /// Whether <paramref name="program"/> given <paramref name="arguments"/> is a build of this kind - its own program as its
    /// phases start it, or a build tool its builds run - which holds one of its machine's process slots
    /// for its run where something other than its own phases starts it: a runner's step, a set-up's command
    /// (<see cref="HeavyCommands"/>). Its name is asked first, its arguments read only where it is one of those. A run
    /// that only asks a program its version or its help is told apart before any adapter is asked
    /// (<see cref="HeavyCommands.OnlyAsks"/>).
    /// </summary>
    /// <param name="program">The program by its name: its last segment, a Windows program's end folded away.</param>
    /// <param name="arguments">Its arguments.</param>
    bool Builds(string program, IReadOnlyList<string> arguments);

    /// <summary>
    /// The kinds of file whose content can change what this project type builds: extensions and
    /// whole file names, in one list.
    /// </summary>
    /// <remarks>
    /// What a clean rebuild is decided over. Every tracked file was the first answer and it is the
    /// safe one, but it makes a documentation edit discard a warm build directory on every leg:
    /// measured on a consumer's tree, editing one markdown file forced two legs through a full
    /// rebuild, one of them 11 minutes.
    /// <para>
    /// Narrowing is safe here for a reason that is worth stating, because the check exists to stop
    /// a stale binary reading as a pass. A build that spanned a clock step is rebuilt from clean
    /// before this set is ever consulted, so the host whose clock moves is unaffected. What is left
    /// is builds where no step occurred, and there the build system's own dependency graph is
    /// authoritative: ninja will rebuild what a changed file feeds, because the timestamps it
    /// compares mean what they say. This set is the belt over those braces, not the braces.
    /// </para>
    /// <para>
    /// Empty means every tracked file, which is what an adapter that cannot say says.
    /// </para>
    /// </remarks>
    BuildInputKinds InputKinds { get; }

    /// <summary>The build type this configuration names for this build system, or null when it names none.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="buildConfig">The build configuration's name.</param>
    string? BuildTypeOf(HarnessConfig config, string buildConfig);

    /// <summary>
    /// The generator this configuration names for the build system of <paramref name="toolchain"/>, or null when it names
    /// none. Asked of the adapter, so the value it configures with is the value every reader of the configuration holds.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="toolchain">The toolchain the build builds with.</param>
    string? GeneratorOf(HarnessConfig config, string toolchain);

    /// <summary>
    /// The directory this build system names, below the build directory, for the configuration <paramref name="variant"/>
    /// builds <paramref name="project"/> in - what a build output's <see cref="BuildOutput.ConfigDirectoryPlaceholder"/>
    /// is filled with - or <see langword="null"/> where it names none.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="project">The project built.</param>
    /// <param name="variant">The variant it is built as.</param>
    string? ConfigDirectoryOf(HarnessConfig config, ProjectConfig project, VariantKey variant);

    /// <summary>
    /// The longest path below its build directory the build system itself makes in every build and removes again, which what a build left there never shows: no build is counted to need less
    /// (<see cref="PathReserves"/>). 0 where it removes none.
    /// </summary>
    int LongestRemoved { get; }

    /// <summary>
    /// How long a path below its build directory a build of <paramref name="project"/> as <paramref name="variant"/> would make, reckoned without a build: what a check of a path
    /// counts until one was made on this machine, where the configuration declares none (<see cref="PathReserves"/>).
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="project">The project built.</param>
    /// <param name="variant">The variant it is built as.</param>
    /// <param name="tree">The files the repository tracks.</param>
    UnbuiltReserve Unbuilt(HarnessConfig config, ProjectConfig project, VariantKey variant, UnbuiltTree tree);

    /// <summary>
    /// What a leg's build is given, where this build system's own test command must be given it to test that build;
    /// <see langword="null"/> where it needs none of it.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="project">The project built.</param>
    /// <param name="variant">The variant it is built as.</param>
    /// <param name="treeRoot">The tree it is built in.</param>
    /// <param name="buildDirectory">Where this variant builds.</param>
    LegBuild? BuildGivenTests(HarnessConfig config, ProjectConfig project, VariantKey variant, string treeRoot, string buildDirectory);

    /// <summary>
    /// What a build is given that its build system does not wholly work out again when it is another
    /// (<see cref="BuildGiven.Unkept"/>), so that the next
    /// build takes some of what this one made for its own: each as a sentence names it, with what it is, or
    /// <see langword="null"/> where that cannot all be told. Each build records it, and one given otherwise than the last
    /// in its directory starts from clean, whichever project either was of, as does one after a build that recorded none
    /// of it: nothing says that what is there is what this one would make. Empty where nothing is recorded, and the
    /// adapter says why. With it, what of it the build does not see (<see cref="BuildGiven.Untracked"/>), which each build says.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build.</param>
    /// <param name="sees">The environment every phase has, of this process's own and what it is started with.</param>
    /// <param name="named">
    /// The variables the files that say what there is to build name (<see cref="DefinitionKinds"/>,
    /// <see cref="VariablesNamedIn"/>), in any case;
    /// <see langword="null"/> where those files could not all be read.
    /// </param>
    /// <param name="made">The reads of the environment those files make whose variable no one text of them tells.</param>
    /// <param name="fileSystem">Reads what the build system reads without being told to.</param>
    /// <param name="starts">Where a program the build's phases start by its name is (<see cref="PathSearch"/>).</param>
    BuildGiven GivenUnkept(
        HarnessConfig config,
        BuildRequest request,
        IDictionary<string, string?> sees,
        IReadOnlySet<string>? named,
        MadeVariables made,
        IFileSystem fileSystem,
        Func<string, ProgramLocation> starts);

    /// <summary>
    /// The kinds of file that say what there is to build, its tests among it - the build's own, and never what a test is
    /// written in - or <see langword="null"/> where the tests need no build. A file of any other name that one of them
    /// brings in - imports, or has a task's code in (<see cref="MadeImports"/>) - is such a file as well. Each build records
    /// them, and tests of it run without building are no proof of a tree in which one is not what it was: a test added
    /// since is in no build, and is passed over.
    /// </summary>
    BuildInputKinds? DefinitionKinds { get; }

    /// <summary>
    /// Where the reads of a tree's files whose variable no one text tells go (<see cref="VariablesNamedIn"/>), none yet, what
    /// they are made of named as this build system compares names.
    /// </summary>
    MadeVariables NoReads();

    /// <summary>The variables of the environment that a file that says what there is to build names (<see cref="DefinitionKinds"/>), each as it spells it.</summary>
    /// <param name="text">What the file holds.</param>
    /// <param name="made">
    /// Where each read whose variable the text does not tell goes, with what the file says of what it is made of: never
    /// passed over, as what chooses the build would be.
    /// </param>
    IEnumerable<string> VariablesNamedIn(string text, MadeVariables made);

    /// <summary>
    /// Whether what this build system made by a file that says what there is to build (<see cref="DefinitionKinds"/>) can
    /// stand once that file says otherwise, came or is gone, however new it is, so that only a build from clean answers it.
    /// </summary>
    bool KeepsWhatDefinitionsMade { get; }

    /// <summary>
    /// Whether <paramref name="relativePath"/> names a file that a build of this kind makes beside its project while it
    /// runs and then removes, which is none of its tree's, whichever leg's build has it there.
    /// </summary>
    /// <param name="relativePath">A path relative to the tree root, spelled with either separator.</param>
    bool MakesWhileItBuilds(string relativePath);

    /// <summary>
    /// Every build tool this adapter's builds run, each with how it goes on past a unit that fails to build: what help lists
    /// for <see cref="KeepGoing.Option"/>, from the ways the adapter goes by.
    /// </summary>
    IReadOnlyList<KeepGoingWay> KeepGoingWays { get; }

    /// <summary>
    /// How a build with <paramref name="toolchain"/> goes on past a unit that fails to build, as
    /// <see cref="KeepGoing.Option"/> asks, or - <see cref="KeepGoingHow.Never"/> - why no way is known: the way of the
    /// build tool the configuration says builds it, never one guessed.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="toolchain">The toolchain the build builds with.</param>
    KeepGoingWay KeepGoingFor(HarnessConfig config, string toolchain);

    /// <summary>
    /// What a build phase of this adapter's that its tool failed says of the units it failed to build: each by its source
    /// where the tool's output says it, and why not where it cannot be read - never that none failed.
    /// </summary>
    /// <param name="failed">The build phase its tool failed.</param>
    FailedUnits FailedUnitsOf(FailedBuild failed);

    /// <summary>
    /// The directory every phase of <paramref name="request"/>'s build starts in, its one owner: what the phases start in,
    /// and where a value of the leg's host env is read from as a leg tool's build in its tree is handed it through the
    /// commit (<see cref="BuildAdapters.EnvironmentFor"/>).
    /// </summary>
    /// <param name="request">The leg's build.</param>
    string StartsIn(BuildRequest request);

    /// <summary>The phases that configure and build this project, in order.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="request">The leg's build.</param>
    /// <param name="buildDirectory">Where this variant builds.</param>
    /// <param name="overlay">The environment and cache variables this variant builds with.</param>
    /// <param name="environment">
    /// The environment every phase starts with - the host's, then the variant's - made once for the
    /// whole build, so every phase and every check of it agrees on which compiler it uses.
    /// </param>
    IEnumerable<PhaseRequest> Phases(
        HarnessConfig config,
        BuildRequest request,
        string buildDirectory,
        VariantOverlay overlay,
        IReadOnlyDictionary<string, string?> environment);
}

/// <summary>What a build is given that can choose what it makes (<see cref="IBuildAdapter.GivenUnkept"/>).</summary>
/// <param name="Unkept">
/// What its build system does not wholly work out again when it is another, each as a sentence names it, with what it is, or
/// <see langword="null"/> where that cannot all be told.
/// </param>
/// <param name="Untracked">
/// Each read of the tree's files that can be of a variable of the environment <paramref name="Unkept"/> does not hold, as
/// nothing tells its name, as a sentence says the read: none, of a build system whose every variable counts then.
/// </param>
public sealed record BuildGiven(IReadOnlyDictionary<string, string?> Unkept, IReadOnlyList<string> Untracked);

/// <summary>
/// The kinds of file whose content can change what a build produces.
/// </summary>
/// <remarks>
/// Extensions and whole file names go in one list, each as configuration spells it: <c>.cpp</c>,
/// <c>cpp</c> and <c>CMakeLists.txt</c> all mean what they look like.
/// <para>
/// Kinds rather than globs: the question is what kind of file this is, and a glob would have to be
/// written per directory layout by every repository that has one. One list rather than extensions
/// beside names, because a project overriding this writes the same shape the adapters do, and two
/// lists would mean a project that declared only formats silently lost its build system's own files.
/// </para>
/// </remarks>
public sealed record BuildInputKinds
{
    /// <summary>The kinds, blank entries removed.</summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>Builds the kinds from what an adapter or a project declared.</summary>
    /// <param name="entries">The kinds as written.</param>
    /// <remarks>
    /// Blank entries are dropped here rather than trusted to have been refused upstream. A blank one
    /// kept would make <see cref="Narrows"/> true while matching nothing, so a project whose list was
    /// <c>[""]</c> would narrow every tracked file away: an empty input set, no moving-tree guard,
    /// and a comparison that finds the tree unchanged on every build. The direction to fail in is
    /// the wide one.
    /// </remarks>
    public BuildInputKinds(IReadOnlyList<string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        Entries = [.. entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry))
            .Select(entry => entry.Trim())];
    }

    /// <summary>An adapter that cannot say, whose builds compare over every tracked file.</summary>
    public static BuildInputKinds Everything { get; } = new([]);

    /// <summary>Whether this says anything at all.</summary>
    public bool Narrows => Entries.Count > 0;

    /// <summary>Whether <paramref name="relativePath"/> is a file of one of these kinds.</summary>
    /// <param name="relativePath">A path relative to the tree root, spelled with either separator.</param>
    /// <remarks>
    /// A file with no extension at all is covered, whatever the entries say. An extension is the
    /// signal this reads, and a file carrying none carries no signal — so the safe reading is that
    /// it might matter. Measured on a consumer's tree: <c>VERSION</c>, extensionless, is read with
    /// <c>file(READ)</c> at configure time and feeds both the project version and a compiler
    /// predefine. Listing that name, and the next repository's, would be guessing at a vocabulary;
    /// treating "no extension" as unknown costs a clean rebuild when somebody edits <c>LICENSE</c>,
    /// which is rare and is the direction to be wrong in.
    /// <para>
    /// An entry matches a file's whole name or its extension, with or without the leading dot, so
    /// one list carries both questions and nobody has to know which kind of entry they wrote.
    /// </para>
    /// <para>
    /// Both halves compare without case, and deliberately not by how the platform compares paths.
    /// The question here is what kind of file this is, not which file it is: <c>NuGet.Config</c> is
    /// the file NuGet's own documentation names and Visual Studio writes, and on a case-sensitive
    /// filesystem an Ordinal name test would decide it is not a build input at all.
    /// </para>
    /// </remarks>
    public bool Covers(string relativePath)
        => !Narrows || Path.GetExtension(NameOf(relativePath)).Length == 0 || Names(relativePath);

    /// <summary>
    /// Whether an entry names <paramref name="relativePath"/>'s kind, as <see cref="Covers"/> compares one: a file no entry
    /// names is not, one with no extension among them.
    /// </summary>
    /// <param name="relativePath">A path relative to the tree root, spelled with either separator.</param>
    public bool Names(string relativePath)
    {
        var name = NameOf(relativePath);
        var extension = Path.GetExtension(name);

        foreach (var entry in Entries)
        {
            if (name.Equals(entry, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // The extension compared without case wherever it is compared: a tracked file named
            // .CPP builds the same as one named .cpp everywhere, and a case-sensitive filesystem
            // does not make it a different kind of file. One written with its dot can be several,
            // such as .csproj.user, which is another kind of file than any other .user.
            if (entry.StartsWith('.')
                ? name.EndsWith(entry, StringComparison.OrdinalIgnoreCase)
                : extension.Equals("." + entry, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NameOf(string relativePath) => Path.GetFileName(SpeltPath.WindowsForward(relativePath));
}

/// <summary>The adapters this build knows, by project type.</summary>
public static class BuildAdapters
{
    private static readonly IBuildAdapter[] Known = [new CMakeAdapter(), new DotnetAdapter(), new DartAdapter()];

    /// <summary>
    /// The phase of every adapter's that builds what the project is made of - after CMake's configure, after Dart's
    /// <c>pub get</c> - whose failure is read for the units it failed to build.
    /// </summary>
    public const string BuildPhase = "build";

    /// <summary>Every adapter this build knows, in the order help lists them.</summary>
    public static IReadOnlyList<IBuildAdapter> All => Known;

    /// <summary>Whether <paramref name="program"/> is <paramref name="name"/>, without regard to case, as a program's name is read.</summary>
    internal static bool Is(string program, string name) => string.Equals(program, name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The adapter for a project type, or <see langword="null"/> when no adapter serves it.</summary>
    /// <param name="type">The project's declared type.</param>
    public static IBuildAdapter? Find(string? type)
        => Known.FirstOrDefault(candidate => string.Equals(candidate.Type, type, StringComparison.OrdinalIgnoreCase));

    /// <summary>The adapter for a project type.</summary>
    /// <param name="type">The project's declared type.</param>
    /// <exception cref="HarnessException">No adapter serves that type.</exception>
    public static IBuildAdapter For(string type)
    {
        var adapter = Find(type);

        return adapter ?? throw new HarnessException(
            HarnessExit.ConfigInvalid,
            $"No build adapter serves project type '{type}'. Declared types: "
            + string.Join(", ", Known.Select(candidate => candidate.Type)) + ".");
    }

    /// <summary>
    /// The environment every phase of a build runs with: the host's own, what of it is still as configured over it as the
    /// build is handed it (<see cref="HostHanded"/>), the variant's over both, and a compiler cache keyed against the leg's
    /// own tree - the harness's own, its last layer.
    /// </summary>
    /// <param name="overlay">The variant's environment.</param>
    /// <param name="request">The leg's build, whose host environment and tree the rest comes from.</param>
    /// <exception cref="HarnessException">A value of the host's env reaches a name of the commit that is refused (<see cref="Repository.CommittedHarness.HandedVariablesToTheBuild"/>).</exception>
    internal static IReadOnlyDictionary<string, string?> EnvironmentFor(VariantOverlay overlay, BuildRequest request)
    {
        var configured = PhaseEnvironment.Layered(request.LegEnvironment.Whole, HostHanded(request), overlay.Env);

        // Set from the leg's own tree rather than inherited. A shared base directory lets one tree's
        // objects satisfy another tree's build, which is a contamination this prevents by
        // construction rather than by hoping the caches disagree. Spelt as ccache reads it, over a
        // configured one of another case, which a system that tells spellings apart would give it instead.
        return configured.ContainsKey("CCACHE_DIR")
            ? PhaseEnvironment.WithOwn(configured, new KeyValuePair<string, string?>("CCACHE_BASEDIR", request.TreeRoot))
            : configured;
    }

    /// <summary>
    /// What of the leg's host env is still as configured (<see cref="LegEnvironment.HeldAsConfigured"/>), as a leg tool's
    /// build in its tree is handed it through the commit (<see cref="BuildRequest.Committed"/>) - each value read from where
    /// the build's phases start (<see cref="IBuildAdapter.StartsIn"/>), at the copy every call reads
    /// (<see cref="Repository.CommittedHarness.HandedVariablesToTheBuild"/>), as its toolchain's file is - laid over the
    /// leg's environment, so a value the developer environment set, a Visual Studio leg's PATH among them, is the machine's
    /// and stays; nothing for any other build, whose environment holds it as configured.
    /// </summary>
    /// <param name="request">The leg's build.</param>
    private static IReadOnlyList<KeyValuePair<string, string>> HostHanded(BuildRequest request)
        => request.Committed is { } committed
            ? committed.HandedVariablesToTheBuild(request.LegEnvironment.HeldAsConfigured, For(request.Project.Type).StartsIn(request), $"The build of leg '{request.Leg}'", "its host's env")
            : [];

    /// <summary>What a sentence calls what the arguments of a build choose (<see cref="IBuildAdapter.GivenUnkept"/>).</summary>
    internal const string ArgumentsGiven = "what its arguments choose";

    /// <summary>What a sentence calls a variable, before its name.</summary>
    internal const string VariableGiven = "the variable ";

    /// <summary>What a sentence calls the variables the tree's own files name, where those cannot all be told.</summary>
    internal const string NamedGiven = "every variable its files name";

    /// <summary>
    /// What a sentence calls every variable the tree's own files read, where one of their reads is of them all or of one no
    /// file tells the name of, before that read: what a build given so is given holds it, by which the reason one variable
    /// counts is said wherever another value of it is.
    /// </summary>
    internal const string EveryRead = "every variable its files read by ";

    /// <summary>
    /// What a build was given, each by its hash, with the variables its files read as <paramref name="again"/>, told once it
    /// ended, has them: a build can make what says which those are, as a restore does the files of the packages it takes
    /// (<see cref="MSBuildBeyond"/>). All else is as it was told before the build began, so a change since is the next one's to see.
    /// </summary>
    /// <param name="given">What was told before it began.</param>
    /// <param name="again">What is told of the same files and environment now.</param>
    internal static IReadOnlyDictionary<string, string> Retold(IReadOnlyDictionary<string, string> given, IReadOnlyDictionary<string, string> again)
    {
        ArgumentNullException.ThrowIfNull(given);
        ArgumentNullException.ThrowIfNull(again);

        return given.Where(pair => !IsRead(pair.Key)).Concat(again.Where(pair => IsRead(pair.Key))).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        static bool IsRead(string name) => name.StartsWith(VariableGiven, StringComparison.Ordinal) || name.StartsWith(EveryRead, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a build is given of the environment it starts in, each variable as a sentence names it: every one the
    /// configuration sets - its host's env as it is handed it (<see cref="HostHanded"/>); which developer environment it
    /// starts in; and, wherever it is set, each one that <paramref name="variables"/> says chooses what is built, or that the
    /// tree's files read by a name made of properties (<see cref="SettledVariables.Names"/>) - every one
    /// <paramref name="variables"/> does not pass over, a secret-looking one as any other, where one of those reads is of them
    /// all (<see cref="SettledVariables.Every"/>). What is recorded of each is its hash, never its value, and no sentence says
    /// one.
    /// </summary>
    /// <param name="overlay">The variant's environment.</param>
    /// <param name="request">The leg's build.</param>
    /// <param name="sees">The environment every phase has.</param>
    /// <param name="variables">Which variables choose what the build system makes.</param>
    /// <param name="named">The variables the tree's files name; <see langword="null"/> where those cannot all be told.</param>
    /// <param name="made">Those they read by names made of what they say; none where the build system's files read none so.</param>
    internal static Dictionary<string, string?> EnvironmentGiven(
        VariantOverlay overlay,
        BuildRequest request,
        IDictionary<string, string?> sees,
        BuildVariables variables,
        IReadOnlySet<string>? named,
        SettledVariables? made = null)
    {
        var system = new HostPlatform().Current;

        string Of(string variable) => $"{VariableGiven}'{EnvironmentVariables.NameOn(system, variable)}'";

        var set = PhaseEnvironment.Layered(request.LegEnvironment.Configured, HostHanded(request), overlay.Env);
        var given = set.ToDictionary(pair => Of(pair.Key), pair => (string?)(pair.Value ?? string.Empty), StringComparer.Ordinal);

        given["its developer environment"] = request.DeveloperEnvironment?.ToString() ?? string.Empty;

        if (named is null)
        {
            given[NamedGiven] = null;
        }

        if (made?.Every is { } every)
        {
            given[EveryRead + every] = string.Empty;
        }

        bool Read(string variable) => named?.Contains(variable) == true || made?.Names(variable) == true;

        foreach (var (variable, says) in variables.Of(sees.Where(pair => !set.ContainsKey(pair.Key)), Read))
        {
            given[Of(variable)] = says;
        }

        return given;
    }

    internal static string LogFor(BuildRequest request, string phase)
        => new LegRecords(request.RunDirectory, request.Leg).PhaseLog(phase);
}

/// <summary>Configures and builds a CMake project.</summary>
public sealed class CMakeAdapter : IBuildAdapter
{
    /// <summary>The phase that configures the build directory, after which CMake can say which compilers it resolved.</summary>
    public const string ConfigurePhase = "configure";

    /// <summary>The phase that builds what configure generated, with the build tool its generator names.</summary>
    public const string BuildPhase = BuildAdapters.BuildPhase;

    /// <summary>ninja's way, for the generators that build with it: told to go on, by <see cref="Ninja.KeepGoingArguments"/>.</summary>
    private static readonly KeepGoingWay NinjaWay = new(
        "Ninja, Ninja Multi-Config",
        KeepGoingHow.WhenTold,
        Ninja.KeepGoingArguments,
        "ninja - and samurai, where CMake runs it for ninja - stops at its first failures, and -k 0 has it go on until nothing more can be built");

    /// <summary>make's way, for the generators that build with it: told to go on, by <see cref="Make.KeepGoingArguments"/>.</summary>
    private static readonly KeepGoingWay MakeWay = new(
        "Unix Makefiles, MinGW Makefiles, MSYS Makefiles",
        KeepGoingHow.WhenTold,
        Make.KeepGoingArguments,
        "make stops at its first failure, and -k has every make CMake's makefiles start go on with each target that does not need one that failed");

    /// <summary>MSBuild's way, for the Visual Studio generators: it goes on by itself.</summary>
    /// <remarks>
    /// Measured with Visual Studio 17 2022's MSBuild under <c>--parallel 1</c>: of two libraries each with a failing source, both
    /// were built and failed, and of one library with two, cl compiled and failed both.
    /// </remarks>
    private static readonly KeepGoingWay MsBuildWay = new(
        "Visual Studio generators",
        KeepGoingHow.ByItself,
        [],
        "MSBuild goes on by itself: it builds every project that does not need one that failed, and cl compiles every source of a project it builds");

    /// <summary>nmake's way, for the NMake Makefiles generator: none.</summary>
    /// <remarks>
    /// Measured with CMake 4.3 and Visual Studio 17 2022's nmake: given <c>/K</c>, only the first nmake went on - the ones
    /// CMake's makefiles start for each target were not given it, and stopped at their target's first failing source.
    /// </remarks>
    private static readonly KeepGoingWay NMakeWay = new(
        "NMake Makefiles",
        KeepGoingHow.Never,
        [],
        "nmake's /K does not reach the nmake CMake's makefiles start for each target, which stops at that target's first failing unit");

    /// <inheritdoc/>
    public string Type => "cmake";

    /// <inheritdoc/>
    public bool PicksItsOwnCompiler => false;

    /// <inheritdoc/>
    public string Program => "cmake";

    /// <inheritdoc/>
    /// <remarks>The tree's root, which its configure names the source and the build directory from.</remarks>
    public string StartsIn(BuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.TreeRoot;
    }

    /// <summary>
    /// The build tools CMake's generators build with, by the names they are started with: ninja and samurai (Ninja, Ninja
    /// Multi-Config), make (the Makefiles generators), MSBuild (Visual Studio) and nmake (NMake Makefiles) - the tools
    /// <see cref="KeepGoingWays"/> says how each goes on - each a build where it is started by hand.
    /// </summary>
    private static readonly string[] GeneratorTools = ["ninja", "samu", "make", "gmake", "mingw32-make", "msbuild", "nmake"];

    /// <summary>CMake's modes that build nothing: a command of its own (<c>-E</c>), a script (<c>-P</c>), an install, a package's lookup.</summary>
    private static readonly string[] BuildsNothing = ["-E", "-P", "--install", "--find-package"];

    /// <inheritdoc/>
    /// <remarks>
    /// <c>cmake</c> configuring, building or running a preset's workflow, and any of its generators' tools; never cmake with
    /// no arguments, which only says how it is used.
    /// </remarks>
    public bool Builds(string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return (BuildAdapters.Is(program, Program) || GeneratorTools.Any(tool => BuildAdapters.Is(program, tool)))
            && (!BuildAdapters.Is(program, Program)
                || (arguments.Count > 0 && !arguments.Any(argument => BuildsNothing.Contains(argument, StringComparer.Ordinal))));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Sources and headers, the build system's own files, and the templates <c>configure_file</c>
    /// reads. Assembly and the CUDA and Objective-C families are here because a project that has
    /// them compiles them; listing only C and C++ would leave a repository that builds a <c>.S</c>
    /// deciding a changed one cannot affect its build. C++20 module interface units are here for the
    /// same reason: CMake builds them under ninja, and a module interface is as much a source as a
    /// header is.
    /// </remarks>
    public BuildInputKinds InputKinds { get; } = new(
        [
            ".c", ".cc", ".cpp", ".cxx", ".c++", ".m", ".mm", ".cu", ".cuh",
            ".h", ".hh", ".hpp", ".hxx", ".h++", ".inc", ".inl", ".ipp", ".tcc", ".tpp", ".txx", ".def",
            ".ixx", ".cppm", ".ccm", ".cxxm", ".c++m", ".mxx", ".mpp",
            ".s", ".asm", ".rc", ".manifest",
            ".cmake", ".in", ".ninja", ".make", ".mk", ".pc",
            "CMakeLists.txt", "Makefile", "GNUmakefile", "meson.build", "conanfile.txt", "conanfile.py", "vcpkg.json",
            "CMakePresets.json", "CMakeUserPresets.json",
        ]);

    /// <summary>
    /// What <paramref name="config"/> alone has a configure of <paramref name="project"/> as <paramref name="variant"/> given, by one hash: where the project stands, its generator, its build type and cache
    /// entries, every variable set for it, the developer environment its toolchain names, and the least version each tool is to have, for which another copy may be put before the PATH's. Two configurations that say the same of these configure alike, whatever else they say.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="variant">The variant.</param>
    /// <param name="project">The project.</param>
    /// <param name="host">What the leg's host declares under <c>env</c>.</param>
    internal static string Resolved(HarnessConfig config, VariantKey variant, ProjectConfig project, IReadOnlyDictionary<string, string> host)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(project);

        var adapter = new CMakeAdapter();
        var overlay = variant.Overlay(config, project);
        var developer = config.Toolchains.GetValueOrDefault(variant.Toolchain)?.DeveloperEnvironment is { } name ? config.DeveloperEnvironments.GetValueOrDefault(name) : null;

        // Each value as JSON writes it, so none runs into the next.
        return FileContentHash.OfText(System.Text.Json.JsonSerializer.Serialize(new
        {
            project.Path,
            Generator = adapter.GeneratorOf(config, variant.Toolchain),
            Cached = adapter.Cached(config, variant, overlay.CacheVars).Select(entry => (string[])[entry.Key, entry.Value]),
            Environment = PhaseEnvironment.Layered(host, overlay.Env).OrderBy(entry => entry.Key, EnvironmentVariables.ConfiguredNames).Select(entry => (string?[])[entry.Key, entry.Value]),
            Tools = config.Tools.Where(tool => tool.MinVersion is not null).Select(tool => (string?[])[tool.Name, tool.MinVersion]),
            Developer = developer is null ? null : (string?[])[developer.Kind, developer.RequiresComponent, developer.ToolsVersion],
        }));
    }

    /// <inheritdoc/>
    public string? BuildTypeOf(HarnessConfig config, string buildConfig)
    {
        ArgumentNullException.ThrowIfNull(config);

        return config.BuildConfigs.TryGetValue(buildConfig, out var declared) ? declared.CmakeBuildType : null;
    }

    /// <inheritdoc/>
    public string? GeneratorOf(HarnessConfig config, string toolchain)
    {
        ArgumentNullException.ThrowIfNull(config);

        return config.Toolchains.TryGetValue(toolchain, out var declared) && declared.Generator is { Length: > 0 } generator
            ? generator
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The object of its check of the C++ compiler, which its first configure in a directory compiles in a project of its own there. Where that path is too long the configure ends saying that the
    /// compiler cannot build a simple program. Measured with CMake 4.3.2 and Ninja, with GCC and with cl alike.
    /// </remarks>
    public int LongestRemoved => CompilerCheck.Length;

    /// <summary>Where that object is, the two names CMake draws as long as it draws them.</summary>
    private const string CompilerCheck = "CMakeFiles/CMakeScratch/TryCompile-xxxxxx/CMakeFiles/cmTC_xxxxx.dir/CMakeCXXCompilerABI.cpp.obj";

    /// <inheritdoc/>
    /// <remarks>Its generated dependency files are the longest, named by targets no one text tells: so one project's, as it was measured.</remarks>
    public UnbuiltReserve Unbuilt(HarnessConfig config, ProjectConfig project, VariantKey variant, UnbuiltTree tree)
        => new(MeasuredOfOneProject, "as long as those of the one CMake project built with Ninja that was measured for it");

    /// <summary>The longest path below its build directory CMake and Ninja made of the one project they were measured with.</summary>
    internal const int MeasuredOfOneProject = 163;

    /// <inheritdoc/>
    /// <remarks>
    /// The leg's build type, where the toolchain names a generator that holds several configurations (<see cref="HoldsSeveral"/>): each puts what it makes in a directory of that name. None with any other: where a
    /// build puts what it makes is the project's own <c>CMakeLists.txt</c>'s to say, and a build output names it as written.
    /// </remarks>
    public string? ConfigDirectoryOf(HarnessConfig config, ProjectConfig project, VariantKey variant)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(variant);

        return HoldsSeveral(GeneratorOf(config, variant.Toolchain)) && BuildTypeOf(config, variant.Config) is { Length: > 0 } buildType ? buildType : null;
    }

    /// <inheritdoc/>
    /// <remarks>None: ctest needs the build directory alone, which its settings name.</remarks>
    public LegBuild? BuildGivenTests(HarnessConfig config, ProjectConfig project, VariantKey variant, string treeRoot, string buildDirectory) => null;

    /// <summary>
    /// The variables CMake's manual says it, or its <c>find_package</c>, reads; those the compilers and linkers of GCC,
    /// Clang, Apple and Microsoft, and <c>pkg-config</c>, do; and, of a package the tree's files find, the one that says
    /// where it is. CMake reads <c>CFLAGS</c> and its like, and looks for a package, only once in a directory; a compiler
    /// reads its own each time it compiles, and no build tool compiles again for one. Those of CMake's that choose only how
    /// many steps run at once, or what is printed, are passed over, as are make's own flags.
    /// </summary>
    private static readonly BuildVariables Variables = new(
        [
            "CMAKE_*", "*_ROOT", "*FLAGS",
            "ASM*", "CC", "CXX", "CUDA*", "FC", "HIP*", "ISPC", "OBJC", "OBJCXX", "RC", "SWIFTC", "SYCL*", "ACPP_TARGETS",
            "CPATH", "*_INCLUDE_PATH", "LIBRARY_PATH", "COMPILER_PATH", "GCC_EXEC_PREFIX", "CCC_OVERRIDE_OPTIONS",
            "LD_LIBRARY_PATH", "LD_RUN_PATH", "*_DEPLOYMENT_TARGET", "SDKROOT", "DEVELOPER_DIR", "TOOLCHAINS",
            "INCLUDE", "EXTERNAL_INCLUDE", "LIB", "LIBPATH", "CL", "_CL_", "LINK", "_LINK_",
            "PKG_CONFIG*",
        ],
        [
            "CMAKE_BUILD_PARALLEL_LEVEL", "CMAKE_INSTALL_PARALLEL_LEVEL", "CMAKE_COLOR_DIAGNOSTICS", "CMAKE_NO_VERBOSE",
            "MAKEFLAGS", "MFLAGS", "GNUMAKEFLAGS",
        ]);

    /// <inheritdoc/>
    /// <remarks>
    /// The arguments that choose the build, and the environment. Each configure is given its cache variables again, and
    /// what it generates is built again where they change it; but what it found or checked by one it never looks for
    /// again, and one it is no longer given is still the value it was. A variable is the same, and what one changes in
    /// what is compiled no build tool sees (<see cref="Variables"/>). Each was measured with CMake 4.3.2 and ninja to run
    /// what the last build made. Removing the entries CMake makes of variables, for it to read them again, is no way out:
    /// those a project sets itself go with them, and what was checked by one stays. The entries each configure is asked to
    /// remove first (<see cref="BuildRequest.UnsetFirst"/>) are no part of it. A variable the tree's files read by a name they
    /// make of CMake's own is each that name can come to by what they, and each configure's arguments, give those
    /// (<see cref="MadeVariables.Track"/>); a read whose name that does not all tell is said, and starts nothing from clean -
    /// each of any variable among them, where a file <c>project()</c> runs, the toolchain's the environment names too, is
    /// none of the tree's read (<see cref="MadeValues.GiveOfUnread"/>).
    /// </remarks>
    public BuildGiven GivenUnkept(
        HarnessConfig config,
        BuildRequest request,
        IDictionary<string, string?> sees,
        IReadOnlySet<string>? named,
        MadeVariables made,
        IFileSystem fileSystem,
        Func<string, ProgramLocation> starts)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sees);
        ArgumentNullException.ThrowIfNull(made);

        var overlay = request.Variant.Overlay(config, request.Project);

        foreach (var (name, value) in Cached(config, request.Variant, overlay.CacheVars))
        {
            CMakeFile.Cached(made, name, value);
        }

        // CMake takes the toolchain's file of the environment where a configure is given none (its CMAKE_TOOLCHAIN_FILE
        // environment variable's page), so that, or a preset's, is read as the one given.
        if (!overlay.CacheVars.Keys.Any(CMakeFile.IsToolchain))
        {
            CMakeFile.OfEnvironment(made, sees.TryGetValue(ToolchainFile, out var toolchain) ? toolchain : null);
        }

        var tree = Path.GetFullPath(request.TreeRoot);
        var directory = PathContainment.Forward(Path.GetRelativePath(tree, Path.GetFullPath(request.Project.Path, tree)));
        var read = made.Track(directory, PathCase.ComparisonOf(PathCase.In(fileSystem, request.TreeRoot)));
        var kept = overlay.CacheVars.Where(entry => !request.UnsetFirst.Any(pattern =>
            FileSystemName.MatchesSimpleExpression(pattern, entry.Key, ignoreCase: false)));
        var given = BuildAdapters.EnvironmentGiven(overlay, request, sees, Variables, named, read);

        given[BuildAdapters.ArgumentsGiven] = string.Join('\n', Choosing(config, request, kept));

        return new(given, [.. read.Untold]);
    }

    /// <summary>
    /// The cache variable naming the file CMake reads first as it configures, a toolchain's: the one value of a build the
    /// tool knows names a file its build system reads, so the one a leg tool's build in the tree is handed as the commit
    /// holds it where it names a place in the tree's .harness-config (<see cref="BuildRequest.Committed"/>), at the copy every
    /// call reads (<see cref="Repository.CommittedHarness.HandedToTheBuild"/>).
    /// </summary>
    public const string ToolchainFile = "CMAKE_TOOLCHAIN_FILE";

    /// <summary>
    /// What chooses a variant's build: its generator and its build type, where the configuration names them, and its cache
    /// variables - <see cref="ToolchainFile"/> handed, for a leg tool's build in the tree, as the commit its call read holds
    /// it, at the copy every call reads, one path while the directory is unchanged
    /// (<see cref="Repository.CommittedHarness.HandedToTheBuild"/>, from the project's source directory, which CMake reads a
    /// relative one against where the build directory holds no such file, as a build directory the tool makes holds no
    /// name of the tree's .harness-config). The one owner of it, for the configure and for what a build records: a build
    /// handed another file than the last is given otherwise, and starts from clean, as CMake reads a toolchain once.
    /// </summary>
    /// <exception cref="HarnessException">The toolchain's file reaches a name of the commit that is refused (<see cref="Repository.CommittedHarness.HandedToTheBuild"/>).</exception>
    private IEnumerable<string> Choosing(HarnessConfig config, BuildRequest request, IEnumerable<KeyValuePair<string, string>> cacheVars)
    {
        if (GeneratorOf(config, request.Variant.Toolchain) is { } generator)
        {
            yield return "-G";
            yield return generator;
        }

        foreach (var (name, value) in Cached(config, request.Variant, cacheVars))
        {
            yield return request.Committed is { } committed && string.Equals(name, ToolchainFile, StringComparison.Ordinal)
                ? $"-D{name}={committed.HandedToTheBuild(LineWord.Written(value), Path.GetFullPath(request.Project.Path, request.TreeRoot), $"The build of leg '{request.Leg}'", $"its {name}")}"
                : $"-D{name}={value}";
        }
    }

    /// <summary>The cache entries each configure of a variant is given: its build type, where the configuration names one, and its cache variables.</summary>
    private IEnumerable<KeyValuePair<string, string>> Cached(HarnessConfig config, VariantKey variant, IEnumerable<KeyValuePair<string, string>> cacheVars)
        => BuildTypeOf(config, variant.Config) is { Length: > 0 } buildType ? cacheVars.Prepend(new("CMAKE_BUILD_TYPE", buildType)) : cacheVars;

    /// <summary>
    /// Whether one build directory of <paramref name="generator"/> holds several configurations, each made in a directory of its name, and takes which to build from the build and not from the configure's build type: Ninja
    /// Multi-Config, Visual Studio's and Xcode.
    /// </summary>
    /// <param name="generator">The generator, as configuration or CMake's cache names it; null of none named.</param>
    internal static bool HoldsSeveral(string? generator) => VisualStudio(generator) || IsNinjaOfSeveral(generator) || string.Equals(generator, "Xcode", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The configuration a build of <paramref name="variant"/> is told, as <c>cmake --build --config</c>: its build type, where its toolchain names a generator that holds several, or none, which CMake or the machine then chooses. Null where it is
    /// told none.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="variant">The leg's variant.</param>
    internal string? ConfigurationTold(HarnessConfig config, VariantKey variant)
        => BuildTypeOf(config, variant.Config) is { Length: > 0 } buildType && GeneratorOf(config, variant.Toolchain) is var generator && (generator is null || HoldsSeveral(generator)) ? buildType : null;

    /// <summary>Whether <paramref name="generator"/> is the one of ninja's that holds several configurations.</summary>
    internal static bool IsNinjaOfSeveral(string? generator) => string.Equals(generator, "Ninja Multi-Config", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    /// <remarks>ctest runs the tests the last configure and build found.</remarks>
    public BuildInputKinds? DefinitionKinds { get; } = new([".cmake", "CMakeLists.txt", "CMakePresets.json", "CMakeUserPresets.json"]);

    /// <inheritdoc/>
    /// <remarks>CMake tells two names apart by the case of a letter.</remarks>
    public MadeVariables NoReads() => new(StringComparer.Ordinal);

    /// <inheritdoc/>
    /// <remarks>
    /// <c>$ENV{X}</c> and <c>DEFINED ENV{X}</c>, <c>ENV X</c> where a <c>find_</c> command looks, a preset's <c>$env{X}</c> and
    /// <c>$penv{X}</c>, and <c>X_DIR</c> of <c>find_package(X)</c>, as CMake reads its files (<see cref="CMakeFile"/>).
    /// </remarks>
    public IEnumerable<string> VariablesNamedIn(string text, MadeVariables made) => CMakeFile.Read(text, made);

    /// <inheritdoc/>
    /// <remarks>
    /// CMake reads its files again at each configure, and a build tool runs a rule again for another command. What a cache
    /// holds stands, which goes by itself, and what no rule makes any more, where ninja and make say what each does; with
    /// any other generator one that changed starts the build from clean (<see cref="BuildService"/>).
    /// </remarks>
    public bool KeepsWhatDefinitionsMade => false;

    /// <inheritdoc/>
    public bool MakesWhileItBuilds(string relativePath) => false;

    /// <inheritdoc/>
    public IReadOnlyList<KeepGoingWay> KeepGoingWays { get; } = [NinjaWay, MakeWay, MsBuildWay, NMakeWay];

    /// <inheritdoc/>
    /// <remarks>
    /// By the generator the toolchain names, never by one CMake would pick: where it names none, CMake's default for the
    /// system, a <c>CMAKE_GENERATOR</c> in the environment, or the generator an earlier configure of the directory cached
    /// decides the build tool as the build configures, so how it goes on is not known before it builds. A generator this
    /// adapter knows no way for - Xcode's, whose way could not be measured, among them - is refused rather than guessed at.
    /// </remarks>
    public KeepGoingWay KeepGoingFor(HarnessConfig config, string toolchain)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (GeneratorOf(config, toolchain) is not { } generator)
        {
            return new(
                "no generator",
                KeepGoingHow.Never,
                [],
                $"toolchain '{toolchain}' names no generator, so the build tool CMake picks for it - its default for the system, CMAKE_GENERATOR, "
                + $"or the one an earlier configure cached - and how that tool goes on past a failing unit are not known before it builds; "
                + $"name one with toolchains.{toolchain}.generator");
        }

        return WayOf(generator)
            ?? new(generator, KeepGoingHow.Never, [], $"toolchain '{toolchain}' builds with generator '{generator}', and no way is known to have its build tool go on past a failing unit");
    }

    /// <summary>
    /// Whether the build tool of a directory configured with <paramref name="generator"/>, run with
    /// <paramref name="arguments"/>, went on past failing units: by itself, or given its way (<see cref="KeepGoingWay.GivenIn"/>)
    /// - by the generator that ran, as CMake's cache records it, and what the build phase ran with, never by what was asked.
    /// </summary>
    /// <param name="generator">The generator CMake's cache records, or <see langword="null"/> where it records none.</param>
    /// <param name="arguments">What the build phase ran cmake with.</param>
    internal static bool KeptGoing(string? generator, IReadOnlyList<string> arguments)
        => generator is not null && WayOf(generator)?.GivenIn(arguments) == true;

    /// <inheritdoc/>
    /// <remarks>
    /// By the generator CMake's cache says the directory was configured with, which is the build tool that ran: ninja's
    /// lines and make's are read; every other tool's are not, and said so. Whether it went on is read from what the build
    /// phase ran with (<see cref="KeptGoing"/>).
    /// </remarks>
    public FailedUnits FailedUnitsOf(FailedBuild failed)
    {
        ArgumentNullException.ThrowIfNull(failed);

        var generator = failed.Configured?.Generator;
        var keptGoing = KeptGoing(generator, failed.Arguments);

        if (Ninja.Generates(generator))
        {
            return Ninja.FailedUnitsOf(failed, keptGoing);
        }

        if (Make.Generates(generator))
        {
            return Make.FailedUnitsOf(failed, keptGoing);
        }

        return VisualStudio(generator)
            ? FailedUnits.NotRead("MSBuild", keptGoing, stopsAtFirst: false)
            : FailedUnits.NotRead(generator is { Length: > 0 } named ? $"generator '{named}'" : "the build tool", keptGoing, stopsAtFirst: false);
    }

    /// <summary>The way of the build tool <paramref name="generator"/> builds with; <see langword="null"/> where none is known.</summary>
    private static KeepGoingWay? WayOf(string generator)
        => Ninja.Generates(generator) ? NinjaWay
            : Make.Generates(generator) ? MakeWay
            : VisualStudio(generator) ? MsBuildWay
            : string.Equals(generator, NMakeWay.Builds, StringComparison.OrdinalIgnoreCase) ? NMakeWay
            : null;

    /// <summary>Whether a CMake generator is one of Visual Studio's, whose builds MSBuild runs: <c>Visual Studio 17 2022</c>.</summary>
    private static bool VisualStudio(string? generator) => generator?.StartsWith("Visual Studio ", StringComparison.OrdinalIgnoreCase) == true;

    /// <inheritdoc/>
    public IEnumerable<PhaseRequest> Phases(
        HarnessConfig config,
        BuildRequest request,
        string buildDirectory,
        VariantOverlay overlay,
        IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(overlay);

        var source = Path.Combine(request.TreeRoot, request.Project.Path);

        // The removals before anything is set, as CMake takes its arguments in order: an entry this configure sets is set
        // again after them, and one it does not is the project's own default once more.
        string[] configure =
        [
            "-S", source, "-B", buildDirectory,
            .. request.UnsetFirst.Select(pattern => $"-U{pattern}"),
            .. Choosing(config, request, overlay.CacheVars),
        ];

        yield return new PhaseRequest
        {
            Leg = request.Leg,
            Phase = ConfigurePhase,
            FileName = Program,
            Arguments = configure,
            WorkingDirectory = StartsIn(request),
            Environment = environment,
            LogFile = BuildAdapters.LogFor(request, ConfigurePhase),
            ProgramDirectories = request.ProgramDirectories,
        };

        var build = new List<string>
        {
            "--build", buildDirectory,
            "--parallel", request.Cores.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        // A generator of one configuration passes it over, so it is said too where the toolchain names none: CMake's own choice, or the machine's, may hold several.
        if (ConfigurationTold(config, request.Variant) is { } buildType)
        {
            build.Add("--config");
            build.Add(buildType);
        }

        foreach (var target in request.Project.Targets ?? [])
        {
            build.Add("--target");
            build.Add(target);
        }

        // What the generator's own tool is given to go on past a failing unit, after the '--' that hands cmake --build's
        // last arguments to it. A tool that goes on by itself is given nothing; one with no known way never gets here, for
        // its build is refused before it starts (KeepGoing.RequireFor, by the configuration the leg builds by), and is
        // never built without its way while asked for it.
        if (request.KeepGoing && KeepGoingFor(config, request.Variant.Toolchain) is { How: not KeepGoingHow.ByItself } way)
        {
            if (way.How == KeepGoingHow.Never)
            {
                throw new InvalidOperationException($"Leg '{request.Leg}' was built asked to keep going with no way to: {way.Said}. KeepGoing.RequireFor refuses it first.");
            }

            build.Add(KeepGoingWay.ToTheTool);
            build.AddRange(way.Arguments);
        }

        yield return new PhaseRequest
        {
            Leg = request.Leg,
            Phase = BuildPhase,
            FileName = Program,
            Arguments = build,
            WorkingDirectory = StartsIn(request),
            Environment = environment,
            LogFile = BuildAdapters.LogFor(request, BuildPhase),
            ProgramDirectories = request.ProgramDirectories,
        };
    }
}

/// <summary>Builds a .NET project or solution.</summary>
public sealed class DotnetAdapter : IBuildAdapter
{
    /// <summary>
    /// What the SDK says of a file of its artifacts directory, which a leg builds in, by its path from there with forward
    /// separators: below <c>bin</c>, what a build of a project makes; below <c>obj</c>, and in this tool's own directory there,
    /// what is kept for the build itself.
    /// </summary>
    /// <param name="path">The path.</param>
    internal static BuiltFileKind KindOf(string path) => path.Split('/')[0] switch
    {
        "bin" => BuiltFileKind.Made,
        "obj" or MSBuildWitness.DirectoryName => BuiltFileKind.Own,
        _ => BuiltFileKind.Unsaid,
    };

    /// <summary>The program that builds one, and runs its tests.</summary>
    public const string ProgramName = "dotnet";

    /// <summary>
    /// What says whether MSBuild uses its terminal logger, over what it finds of its output and over
    /// <c>MSBUILDLIVELOGGER</c>; an argument of the command or of a response file goes over it.
    /// </summary>
    internal const string TerminalLogger = "MSBUILDTERMINALLOGGER";

    /// <summary>
    /// <paramref name="environment"/> with MSBuild's terminal logger off, unless it says of that logger itself: a build's
    /// output is captured, never on a terminal, and is read by line - by <see cref="MSBuildEnd"/>, a digest, a timing - where
    /// that logger draws for a person, with words that differ by language. Off is what MSBuild comes to by itself of an
    /// output that is captured, so nothing changes but where the shell the harness runs in forces it on. Measured with the
    /// .NET SDKs 10.0.116 and 11.0.101, as is that <c>-tl</c> among the arguments a project configures still goes over it.
    /// So with a leg's tests that dotnet runs: through VSTest, that logger says neither <c>Passed!</c> nor <c>Total:</c>,
    /// which a leg's patterns read, so tests that all passed proved nothing. Microsoft.Testing.Platform's own words do not
    /// change with it.
    /// </summary>
    /// <param name="environment">What the leg's configuration has dotnet start with.</param>
    internal static IReadOnlyDictionary<string, string?> WithItsLines(IReadOnlyDictionary<string, string?> environment)
        => environment.Keys.Any(name => EnvironmentVariables.ConfiguredNames.Equals(name, TerminalLogger))
            ? environment
            : PhaseEnvironment.WithOwn(environment, new KeyValuePair<string, string?>(TerminalLogger, "off"));

    /// <inheritdoc/>
    public string Type => "dotnet";

    /// <inheritdoc/>
    public bool PicksItsOwnCompiler => true;

    /// <inheritdoc/>
    public string Program => ProgramName;

    /// <inheritdoc/>
    /// <remarks>The tree's root, which the project it builds is named from.</remarks>
    public string StartsIn(BuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.TreeRoot;
    }

    /// <summary>
    /// The commands of dotnet's that build, or run MSBuild or tests: what its own phases start, and the rest of the SDK's
    /// that build a project as their work.
    /// </summary>
    private static readonly string[] Building = ["build", "clean", "msbuild", "pack", "publish", "restore", "test", "vstest"];

    /// <summary>
    /// The commands of dotnet's that build a project before they run it - <c>run</c>, and <c>watch</c>, which builds it
    /// again as its files change - each a build for as long as it runs, but where <c>--no-build</c> says it runs what was
    /// built before: then the program is the project's own, read as any other is. A slot held a little longer, never a
    /// build run in none.
    /// </summary>
    private static readonly string[] BuildingFirst = ["run", "watch"];

    /// <inheritdoc/>
    /// <remarks>
    /// Read from dotnet's own words, before a <c>--</c>: those after it are the program's. Read no further than decides: its
    /// command, the first that is no option, and for a command that builds first the rest of its own words, for a
    /// <c>--no-build</c> - so a word past what decides is never looked at.
    /// </remarks>
    public bool Builds(string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (!BuildAdapters.Is(program, Program))
        {
            return false;
        }

        var noBuild = false;
        string? command = null;
        var at = 0;

        for (; at < arguments.Count && arguments[at] != "--"; at++)
        {
            if (!arguments[at].StartsWith('-'))
            {
                command = arguments[at];
                break;
            }

            noBuild |= arguments[at] == "--no-build";
        }

        if (command is null || Building.Contains(command, StringComparer.Ordinal))
        {
            return command is not null;
        }

        if (!BuildingFirst.Contains(command, StringComparer.Ordinal))
        {
            return false;
        }

        for (at++; at < arguments.Count && arguments[at] != "--"; at++)
        {
            noBuild |= arguments[at] == "--no-build";
        }

        return !noBuild;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Sources, project and solution files, and the files MSBuild imports on its own — a
    /// <c>Directory.Build.props</c> changes every assembly under it without appearing in any of
    /// them, and a <c>Directory.Build.rsp</c> every build of them. Resources and settings are here
    /// because they are compiled in.
    /// </remarks>
    public BuildInputKinds InputKinds { get; } = new(
        [
            ".cs", ".vb", ".fs", ".fsi", ".fsx", ".razor", ".cshtml", ".xaml",
            .. Imported, ".rsp", ".resx", ".settings", ".ruleset", ".editorconfig", ".globalconfig", ".json", ".config",
            "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "nuget.config", "global.json",
        ]);

    /// <summary>The kinds of file MSBuild builds, and those a project imports, by itself where they are there among them.</summary>
    private static string[] Imported => [.. Projects, ".props", ".targets", .. Own];

    /// <summary>The kinds of file a person keeps beside a project for themselves, which MSBuild imports: no other <c>.user</c> is one.</summary>
    private static string[] Own => [.. Projects.Where(project => project.EndsWith("proj", StringComparison.Ordinal)).Select(project => project + ".user")];

    /// <inheritdoc/>
    /// <remarks>
    /// What a project or a file it imports says can reach any step, and MSBuild runs a step again for an input newer than
    /// what it made, and a compile for another list of sources, references or resources: for nothing else. So a file an
    /// edited project named in place of a newer one was not copied, and its tests passed on the one that was; what came
    /// of an import that is gone stayed; and what was made of a project that is gone was another's of its name. The files
    /// a step reads beside those, which MSBuild does not see come or go either, it is told of as it builds
    /// (<see cref="MSBuildWitness"/>). Measured with the .NET SDKs 10.0.115 and 11.0.100.
    /// </remarks>
    public bool KeepsWhatDefinitionsMade => true;

    /// <inheritdoc/>
    /// <remarks>The project WPF has MSBuild compile its markup's code with: <c>App_k2v1x0qz_wpftmp.csproj</c>, beside <c>App.csproj</c>.</remarks>
    public bool MakesWhileItBuilds(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        return Path.GetFileNameWithoutExtension(relativePath).EndsWith("_wpftmp", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public string? BuildTypeOf(HarnessConfig config, string buildConfig)
    {
        ArgumentNullException.ThrowIfNull(config);

        return config.BuildConfigs.TryGetValue(buildConfig, out var declared) ? declared.DotnetConfiguration : null;
    }

    /// <inheritdoc/>
    public string? GeneratorOf(HarnessConfig config, string toolchain)
    {
        ArgumentNullException.ThrowIfNull(config);

        return null;
    }

    /// <summary>The configuration <c>dotnet build</c> builds where it is given none.</summary>
    private const string DefaultConfiguration = "Debug";

    /// <inheritdoc/>
    /// <remarks>None is known: what MSBuild writes below the artifacts directory stays there.</remarks>
    public int LongestRemoved => 0;

    /// <inheritdoc/>
    /// <remarks>
    /// The artifacts layout names every directory by the project's file, so the two longest paths are told by it: in <c>obj</c>, the longest name the SDK gives a file it keeps there; in <c>bin</c>, the
    /// longest a test project's packages bring, or a package the repository names, where its native and its translated files are put. What a package brings of its own packages no file here tells.
    /// Measured with the .NET SDK 11.0.101.
    /// </remarks>
    public UnbuiltReserve Unbuilt(HarnessConfig config, ProjectConfig project, VariantKey variant, UnbuiltTree tree)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(tree);

        var built = tree.Files.Where(file => file.EndsWith("proj", StringComparison.OrdinalIgnoreCase)).ToList();
        var named = built.Select(file => Path.GetFileNameWithoutExtension(file).Length).DefaultIfEmpty(project.Name.Length).Max();
        var (framework, runtime, package, assembly) = (0, 0, 0, 0);

        foreach (var file in built.Concat(tree.Files.Where(file => file.EndsWith(".props", StringComparison.OrdinalIgnoreCase))))
        {
            foreach (var (name, value) in MSBuildXml.Values(tree.Read(file)))
            {
                switch (name)
                {
                    case "TargetFrameworks":
                        framework = Math.Max(framework, 1 + value.Split(';', StringSplitOptions.TrimEntries).Max(one => one.Length));
                        break;

                    case "RuntimeIdentifier" or "RuntimeIdentifiers":
                        runtime = Math.Max(runtime, 1 + value.Split(';', StringSplitOptions.TrimEntries).Max(one => one.Length));
                        break;

                    case "PackageReference" or "PackageVersion":
                        package = Math.Max(package, value.Length);
                        break;

                    case "AssemblyName":
                        assembly = Math.Max(assembly, value.Length);
                        break;
                }
            }
        }

        // bin/<project>/<configuration>[_<framework>][_<runtime>]/, as long as in obj.
        var pivot = "bin/".Length + named + 1 + ConfigDirectoryOf(config, project, variant)!.Length + framework + runtime + 1;
        var kept = Math.Max(named, assembly) + LongestKept.Length;
        var put = Math.Max(LongestOfATest.Length, Math.Max(package, assembly) + LongestOfAPackage.Length);

        return new(pivot + Math.Max(kept, put), "reckoned from the names of the repository's projects and packages");
    }

    /// <summary>The longest end the SDK gives the name of a file it keeps in <c>obj</c>, after the project's.</summary>
    private const string LongestKept = ".gentestingplatformentrypointinputcache.cache";

    /// <summary>The longest path below its output directory a test project's own packages bring.</summary>
    private const string LongestOfATest = "zh-Hans/Microsoft.VisualStudio.TestPlatform.ObjectModel.resources.dll";

    /// <summary>What stands around a package's name in the longest place its files are put in below an output directory.</summary>
    private const string LongestOfAPackage = "runtimes/linux-musl-arm64/lib/netstandard2.0/.dll";

    /// <inheritdoc/>
    /// <remarks>
    /// The configuration, in lower case - Debug where none is given - which the artifacts layout <c>--artifacts-path</c>
    /// builds in starts each project's pivot with: its output in <c>bin/&lt;project&gt;/&lt;pivot&gt;/</c>. The rest of a
    /// pivot is the project's own - an underscore and the target framework built wherever <c>TargetFrameworks</c> is set,
    /// then one and its runtime where it builds for one - which a build output names after the placeholder, as
    /// <c>init</c> writes one.
    /// </remarks>
    public string? ConfigDirectoryOf(HarnessConfig config, ProjectConfig project, VariantKey variant)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(variant);

        return (BuildTypeOf(config, variant.Config) is { Length: > 0 } configuration ? configuration : DefaultConfiguration)
            .ToLowerInvariant();
    }

    /// <summary>
    /// Where a build of the project <paramref name="projectName"/> leaves its assembly <paramref name="assemblyName"/>,
    /// below the build directory, for a build output to name: <c>bin/&lt;project&gt;/{configDir}/&lt;assembly&gt;.dll</c>,
    /// with the target framework after the placeholder where <c>TargetFrameworks</c> is set.
    /// </summary>
    /// <param name="projectName">The project file's name without its extension, which the artifacts layout names its directory by.</param>
    /// <param name="assemblyName">The assembly the project builds.</param>
    /// <param name="targetFramework">The target framework built, where <c>TargetFrameworks</c> is set; <see langword="null"/> where it is not.</param>
    public static string AssemblyOutput(string projectName, string assemblyName, string? targetFramework)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);

        var pivot = targetFramework is { Length: > 0 } framework
            ? $"{BuildOutput.ConfigDirectoryPlaceholder}_{framework.ToLowerInvariant()}"
            : BuildOutput.ConfigDirectoryPlaceholder;

        return $"bin/{projectName}/{pivot}/{assemblyName}.dll";
    }

    /// <inheritdoc/>
    public LegBuild? BuildGivenTests(HarnessConfig config, ProjectConfig project, VariantKey variant, string treeRoot, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        var overlay = variant.Overlay(config, project);

        return new LegBuild(
            Built(treeRoot, project),
            [BuiltIn(buildDirectory), .. Choosing(config, variant, overlay)],
            overlay.Env);
    }

    /// <summary>
    /// MSBuild reads each variable as a property, so any can choose a build: the ones a project reads are those its files
    /// name, and these two, which the SDK reads of every project and a Visual Studio prompt sets. <c>dotnet</c> sets the
    /// two passed over itself, for each build. What its files name is read by the one reader of each text of them
    /// (<see cref="VariablesNamedIn"/>).
    /// </summary>
    private static readonly BuildVariables Variables = new(
        [MSBuildGlobals.Configuration, MSBuildGlobals.Platform],
        ["DOTNET_HOST_PATH", "MSBuildExtensionsPath"]);

    /// <inheritdoc/>
    /// <remarks>
    /// The arguments that choose the build, the environment, and the response files MSBuild reads - those it reads unasked
    /// and those the command line names, by one walk (<see cref="MSBuildResponseFiles.Files"/>). MSBuild compares
    /// the times of files and little else: a property it was given before leaves what it made as it is. Not which project
    /// is built, nor where: projects that share a directory and are built alike go on from each other's builds.
    /// </remarks>
    public BuildGiven GivenUnkept(
        HarnessConfig config,
        BuildRequest request,
        IDictionary<string, string?> sees,
        IReadOnlySet<string>? named,
        MadeVariables made,
        IFileSystem fileSystem,
        Func<string, ProgramLocation> starts)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sees);
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(starts);

        string? Seen(string name) => sees.TryGetValue(name, out var value) ? value : null;

        var overlay = request.Variant.Overlay(config, request.Project);
        var command = CommandLine(config, request, request.BuildDirectory, overlay);
        var chosen = string.Join('\n', Choosing(config, request.Variant, overlay));
        var files = MSBuildResponseFiles.Given(fileSystem, Built(request.TreeRoot, request.Project), request.TreeRoot, command, Seen).ToList();

        // What the environment gives a property is by its name in any case; a %X% of a response file is the system's own name.
        var properties = EnvironmentVariables.AsProperties(sees);

        // A property the command line or a response file sets is that one's over every file's: no file tells its value. Nor
        // is any property's told where what the files beyond the tree give one is not known.
        var set = files.Select(file => file.Value ?? string.Empty).Append(chosen).SelectMany(MadeVariables.AssignedIn).ToList();
        IEnumerable<string> Property(string name) => properties[name].Select(variable => variable.Value);

        var unread = made.Asks
            ? MSBuildGlobals.Give(
                made,
                [(MSBuildGlobals.Configuration, BuildTypeOf(config, request.Variant.Config)), (ArtifactsPath, request.BuildDirectory)],
                new BuildInputKinds(Projects).Names,
                new(fileSystem, starts(Program), request.TreeRoot, request.BuildDirectory, Seen, Property))
            : null;

        var given = BuildAdapters.EnvironmentGiven(overlay, request, sees, Variables, named, made.Settle(Property, set, unread));

        given[BuildAdapters.ArgumentsGiven] = chosen;

        foreach (var (file, says) in files)
        {
            given[file] = says;
        }

        return new(given, []);
    }

    /// <summary>
    /// The arguments the build is given, in their order: what it builds, where each variant keeps its own output, and what
    /// chooses the variant (<see cref="Choosing(HarnessConfig, VariantKey, VariantOverlay)"/>). The one owner of them, for
    /// the process and for what a build's record keeps; the response files it names are read by the same walk as the two
    /// MSBuild reads unasked.
    /// </summary>
    private string[] CommandLine(HarnessConfig config, BuildRequest request, string buildDirectory, VariantOverlay overlay)
        => [
            "build",
            Built(request.TreeRoot, request.Project),

            // Each variant keeps its own output, so two legs never overwrite one another's
            // assemblies while both are being tested.
            BuiltIn(buildDirectory),
            .. Choosing(config, request.Variant, overlay),
        ];

    /// <inheritdoc/>
    /// <remarks>
    /// Told to build nothing, <c>dotnet test</c> passes over a test project that was never restored, and passes on the
    /// rest: measured with the .NET SDKs 10.0.115 and 11.0.100, on VSTest and on Microsoft.Testing.Platform. A rule set is
    /// one of them for the others it includes: MSBuild asks the time of the one a project names alone. NuGet's lock file is
    /// for the packages it names, whose own files a build copies only where they are newer than those of another version.
    /// </remarks>
    public BuildInputKinds? DefinitionKinds { get; } = new([.. Imported, ".rsp", ".ruleset", "global.json", "packages.lock.json"]);

    /// <inheritdoc/>
    /// <remarks>MSBuild reads a property by its name in any letter case.</remarks>
    public MadeVariables NoReads() => new();

    /// <inheritdoc/>
    /// <remarks>
    /// Each text MSBuild's expander is handed of the file (<see cref="ExpandedTexts"/>) - each entity of an attribute's
    /// value and of an element's text the character it stands for, as the XML reader gives it - read by the one reader of
    /// what a text MSBuild evaluates reads (<see cref="CSharpFunctions.Read"/>): the property each <c>$(</c> reads by
    /// its name, and the variable each function the table holds reads (<c>GetEnvironmentVariable</c>'s argument,
    /// <c>AreFeaturesEnabled</c>'s <c>MSBUILDDISABLEFEATURESFROMVERSION</c>, what a user's folder is made of off Windows for
    /// <c>GetFolderPath</c>), alike in a value and in a condition - a
    /// <c>Condition</c> attribute's value, cut as MSBuild's condition scanner cuts it, each text it hands the expander
    /// read on its own, so a <c>$(</c> a string leaves never closed is read to that string's end; a call written in a
    /// property function's argument is text, never made (the expander's <c>ExtractFunctionArguments</c>), and names
    /// nothing. Then, of each text but a condition, the name a task's code gets a variable by, by the one reader of its calls
    /// (<see cref="MadeVariables.Coded"/>), which reads a file a task's code is in whole (<see cref="MadeVariables.IsCode"/>).
    /// The names of each text in that order, the texts in the file's. A read of the whole
    /// environment, and one whose name is made of what is read, names none here and is never passed over: it goes to
    /// <paramref name="made"/>, with each value the file writes for a property, which such a name can be made of. A step a
    /// character.
    /// </remarks>
    public IEnumerable<string> VariablesNamedIn(string text, MadeVariables made)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(made);

        if (made.IsCode)
        {
            return made.Coded(text, MadeCode.File);
        }

        var named = new List<string>();
        var solution = MSBuildGlobals.IsSolution(text);

        made.Values(text);

        foreach (var (start, end, kind, code, inTarget) in ExpandedTexts(text))
        {
            var expanded = kind == ExpandedKind.Section ? text[start..end] : WebUtility.HtmlDecode(text[start..end]);

            made.InTarget = inTarget;

            CSharpFunctions.Read(
                expanded,
                read =>
                {
                    if (read != CSharpFunctions.Whole)
                    {
                        named.Add(read.StartsWith(CSharpFunctions.Variable, StringComparison.Ordinal) ? read[CSharpFunctions.Variable.Length..] : read);
                    }
                },
                _ => { },
                condition: kind == ExpandedKind.Condition,
                made: made.Add);

            if (kind != ExpandedKind.Condition)
            {
                named.AddRange(made.Coded(expanded, code));

                if (!solution)
                {
                    made.Assigned(expanded);
                }
            }
        }

        return named;
    }

    /// <summary>A text of a file MSBuild's expander is handed.</summary>
    /// <param name="Start">Where it begins.</param>
    /// <param name="End">Where it ends.</param>
    /// <param name="Kind">What it is.</param>
    /// <param name="Code">What code it is.</param>
    /// <param name="InTarget">Whether it is of a <c>Target</c> element, its attributes among it: expanded as the target runs, past every evaluation.</param>
    private readonly record struct ExpandedText(int Start, int End, ExpandedKind Kind, MadeCode Code, bool InTarget);

    /// <summary>What a text MSBuild's expander is handed is, of its file (<see cref="ExpandedTexts"/>).</summary>
    private enum ExpandedKind
    {
        /// <summary>An element's text, or an attribute's value but a condition's: each entity the character it stands for.</summary>
        Value,

        /// <summary>A <c>Condition</c> attribute's value, cut as MSBuild's condition scanner cuts it: each entity the character it stands for.</summary>
        Condition,

        /// <summary>A CDATA section's text, as written.</summary>
        Section,
    }

    /// <summary>
    /// What holds a command a build runs: the attribute of that name, <c>Exec</c>'s; the element of it, of an item's
    /// definition; and the two properties the toolset's own targets hand an <c>Exec</c> as one (dotnet/msbuild main's
    /// <c>Microsoft.Common.CurrentVersion.targets</c>).
    /// </summary>
    private static readonly string[] Commands = ["Command", "PreBuildEvent", "PostBuildEvent"];

    /// <summary>
    /// The texts of a project's file MSBuild's expander is handed, as the XML reader it loads the file with gives them, in
    /// the file's order: the text between two tags, each attribute's value - between the quotes that follow its <c>=</c>
    /// in a tag, a <c>Condition</c>'s apart, which the condition scanner cuts - and a CDATA section's text; a comment, a
    /// processing instruction and a declaration hand it none, nor does a tag past where it is never closed. Where a quote, a
    /// comment, a processing instruction or a CDATA section is never closed, the rest of the file is one text - past the
    /// quote, of a quote - so what it may read is never read as less than it is; a file that holds no tag - a response
    /// file, a JSON file - is one text whole. Each text of a <c>Task</c> element is told to be a task's code, one whose
    /// <c>Evaluate</c> is not written <c>true</c> as MSBuild hands its factory as it is written, its properties never made (its
    /// <c>EvaluateTaskBody</c>); a command's (<see cref="Commands"/>) to be one's; and each of a <c>Target</c> to be. A step a
    /// character.
    /// </summary>
    /// <param name="text">The file's text, as written.</param>
    private static List<ExpandedText> ExpandedTexts(string text)
    {
        var texts = new List<ExpandedText>();
        var from = 0;
        var code = MadeCode.None;
        var inTarget = false;

        while (text.IndexOf('<', from) is var open and >= 0)
        {
            texts.Add(new(from, open, ExpandedKind.Value, code, inTarget));

            // A comment, a processing instruction and a CDATA section, each to what closes it.
            var section = Marked(text, open, "<![CDATA[", "]]>", out var close);

            if (section || Marked(text, open, "<!--", "-->", out close) || Marked(text, open, "<?", "?>", out close))
            {
                if (close < 0)
                {
                    from = open;
                    break;
                }

                if (section)
                {
                    texts.Add(new(open + "<![CDATA[".Length, close - "]]>".Length, ExpandedKind.Section, code, inTarget));
                }

                from = close;
                continue;
            }

            // A tag, or a declaration, to the > that closes it outside its quotes: what a tag's quotes hold one text each.
            var declaration = open + 1 < text.Length && text[open + 1] == '!';
            var task = IsTag(text, open + 1, "Task");
            var target = IsTag(text, open + 1, "Target");
            var at = open + 1;

            code = task ? MadeCode.Task
                : code is MadeCode.Task or MadeCode.AsWritten && !IsTag(text, open + 1, "/Task") ? code
                : Commands.Any(command => IsTag(text, open + 1, command)) ? MadeCode.Command
                : MadeCode.None;
            inTarget = target || (inTarget && !IsTag(text, open + 1, "/Target"));

            for (; at < text.Length && text[at] != '>'; at++)
            {
                Work.Step();

                if (text[at] is not ('"' or '\''))
                {
                    continue;
                }

                var quoted = text.IndexOf(text[at], at + 1);

                if (quoted < 0)
                {
                    texts.Add(new(at + 1, text.Length, ExpandedKind.Value, code, inTarget));
                    return texts;
                }

                if (!declaration)
                {
                    texts.Add(new(
                        at + 1,
                        quoted,
                        IsAttribute(text, at, "Condition") ? ExpandedKind.Condition : ExpandedKind.Value,
                        code == MadeCode.None && IsAttribute(text, at, Commands[0]) ? MadeCode.Command : code,
                        inTarget));

                    if (task && IsAttribute(text, at, "Evaluate") && !text.AsSpan(at + 1, quoted - at - 1).Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        code = MadeCode.AsWritten;
                    }
                }

                at = quoted;
            }

            // A target that holds nothing is closed by its own tag, and so is a task's body, and a command.
            if (text[Math.Min(at, text.Length) - 1] == '/')
            {
                inTarget &= !target;
                code = task || code == MadeCode.Command ? MadeCode.None : code;
            }

            from = Math.Min(at + 1, text.Length);
        }

        texts.Add(new(from, text.Length, ExpandedKind.Value, code, inTarget));
        return texts;
    }

    /// <summary>
    /// Whether what stands at <paramref name="open"/> of <paramref name="text"/> opens with <paramref name="opens"/>; and,
    /// where it does, just past the <paramref name="closes"/> that ends it (<paramref name="close"/>), -1 where none does.
    /// </summary>
    private static bool Marked(string text, int open, string opens, string closes, out int close)
    {
        if (!text.AsSpan(open).StartsWith(opens, StringComparison.Ordinal))
        {
            close = -1;
            return false;
        }

        close = text.IndexOf(closes, open + opens.Length, StringComparison.Ordinal) is var found and >= 0 ? found + closes.Length : -1;
        return true;
    }

    /// <summary>
    /// Whether the quote at <paramref name="quote"/> of <paramref name="text"/> opens the value of an attribute
    /// <paramref name="name"/> names: <c>=</c> before it, then the name, XML's blanks around the <c>=</c>, a blank before the
    /// name. A step a character looked back over, each between the value before and this one.
    /// </summary>
    private static bool IsAttribute(string text, int quote, string name)
    {
        var at = Back(text, quote - 1);

        if (at < 0 || text[at] != '=')
        {
            return false;
        }

        at = Back(text, at - 1) + 1;
        return at >= name.Length + 1 && text.AsSpan(at - name.Length, name.Length).Equals(name, StringComparison.Ordinal) && IsBlank(text[at - name.Length - 1]);

        static int Back(string text, int at)
        {
            while (at >= 0 && IsBlank(text[at]))
            {
                Work.Step();
                at--;
            }

            return at;
        }
    }

    /// <summary>Whether the tag whose name begins at <paramref name="at"/> of <paramref name="text"/> is one <paramref name="name"/> names, whole.</summary>
    private static bool IsTag(string text, int at, string name)
        => at + name.Length < text.Length
            && text.AsSpan(at).StartsWith(name, StringComparison.Ordinal)
            && (IsBlank(text[at + name.Length]) || text[at + name.Length] is '>' or '/');

    /// <summary>Whether <paramref name="character"/> is a blank of XML's.</summary>
    private static bool IsBlank(char character) => character is ' ' or '\t' or '\r' or '\n';

    /// <summary>The kinds of file MSBuild builds or imports by name, and those that list them.</summary>
    private static string[] Projects => [".csproj", ".vbproj", ".fsproj", ".proj", ".shproj", ".projitems", .. SolutionFile.Kinds];

    /// <summary>The file a build of <paramref name="project"/> builds, whole.</summary>
    internal static string Built(string treeRoot, ProjectConfig project) => Path.Combine(treeRoot, project.Path);

    /// <summary>The property <c>--artifacts-path</c> sets.</summary>
    private const string ArtifactsPath = "ArtifactsPath";

    /// <summary>
    /// The argument that has a build made in <paramref name="buildDirectory"/>, and has its tests look for it there: the one
    /// owner of it.
    /// </summary>
    /// <remarks>
    /// The MSBuild property <c>--artifacts-path</c> sets: <c>dotnet test</c> on Microsoft.Testing.Platform takes no such
    /// option with the .NET SDK 10.0.115, and takes the property there, with 11.0.100, and on VSTest with each - every one
    /// measured testing the leg's own build. MSBuild ends a property of its command line at a comma or a semicolon, as that
    /// option's is ended too, and reads a percent sign before two digits as the letter they stand for, so each is escaped:
    /// a directory whose name holds a comma was measured built in, and tested, on all four. One whose name holds a
    /// semicolon or such an escape is one MSBuild builds no project in.
    /// </remarks>
    private static string BuiltIn(string buildDirectory)
        => $"-p:{ArtifactsPath}=" + buildDirectory
            .Replace("%", "%25", StringComparison.Ordinal)
            .Replace(";", "%3B", StringComparison.Ordinal)
            .Replace(",", "%2C", StringComparison.Ordinal);

    /// <summary>
    /// What chooses a variant's build beside its directory: its configuration, where the configuration names one, and its
    /// MSBuild properties. The one owner of it, for the build and for the tests of what it built.
    /// </summary>
    private IEnumerable<string> Choosing(HarnessConfig config, VariantKey variant, VariantOverlay overlay)
    {
        if (BuildTypeOf(config, variant.Config) is { Length: > 0 } configuration)
        {
            yield return "--configuration";
            yield return configuration;
        }

        foreach (var (name, value) in overlay.CacheVars)
        {
            yield return $"-p:{name}={value}";
        }
    }

    /// <summary>dotnet's way: it goes on by itself.</summary>
    /// <remarks>
    /// Measured with the .NET 10 SDK under <c>-m:1</c>: of a solution of two projects, each with a failing source, both were
    /// built and failed, and the C# compiler named both failing sources of the one that has two.
    /// </remarks>
    private static readonly KeepGoingWay Way = new(
        "dotnet",
        KeepGoingHow.ByItself,
        [],
        "dotnet build goes on by itself: MSBuild builds every project that does not need one that failed, and the compiler reports every failing source of a project in one run");

    /// <inheritdoc/>
    public IReadOnlyList<KeepGoingWay> KeepGoingWays { get; } = [Way];

    /// <inheritdoc/>
    public KeepGoingWay KeepGoingFor(HarnessConfig config, string toolchain)
    {
        ArgumentNullException.ThrowIfNull(config);

        return Way;
    }

    /// <inheritdoc/>
    public FailedUnits FailedUnitsOf(FailedBuild failed)
    {
        ArgumentNullException.ThrowIfNull(failed);

        return FailedUnits.NotRead(Program, Way.GivenIn(failed.Arguments), stopsAtFirst: false);
    }

    /// <inheritdoc/>
    public IEnumerable<PhaseRequest> Phases(
        HarnessConfig config,
        BuildRequest request,
        string buildDirectory,
        VariantOverlay overlay,
        IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(overlay);

        yield return new PhaseRequest
        {
            Leg = request.Leg,
            Phase = BuildAdapters.BuildPhase,
            FileName = Program,
            Arguments = CommandLine(config, request, buildDirectory, overlay),
            WorkingDirectory = StartsIn(request),
            Environment = WithItsLines(environment),
            LogFile = BuildAdapters.LogFor(request, BuildAdapters.BuildPhase),
            ProgramDirectories = request.ProgramDirectories,
        };
    }
}

/// <summary>Builds a Dart or Flutter project.</summary>
public sealed class DartAdapter : IBuildAdapter
{
    /// <inheritdoc/>
    public string Type => "dart";

    /// <inheritdoc/>
    public bool PicksItsOwnCompiler => true;

    /// <inheritdoc/>
    public string Program => DartProgram;

    /// <summary>What a build's own command has <c>dart compile</c> write, below the build directory, on every system.</summary>
    private const string Output = "out";

    /// <summary>Flutter's own program, as <paramref name="os"/> starts it by name: a batch file on Windows, which is named whole there.</summary>
    /// <param name="os">The operating system it is started on.</param>
    internal static string FlutterProgram(string os) => PlatformNames.Same(os, PlatformNames.Windows) ? "flutter.bat" : "flutter";

    /// <summary>
    /// The program every phase of a build of <paramref name="project"/> starts: Flutter's where it has nothing to compile
    /// (<see cref="Compiles"/>) and its package takes the Flutter SDK, whose packages no other Dart SDK resolves and whose
    /// own <c>dart</c> is a batch file on Windows; <c>dart</c> otherwise.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="takesFlutter">Whether its package takes the Flutter SDK (<see cref="TakesFlutter"/>).</param>
    /// <param name="os">The operating system it is built on.</param>
    internal static string ProgramOf(ProjectConfig project, bool takesFlutter, string os) => takesFlutter && !Compiles(project) ? FlutterProgram(os) : DartProgram;

    /// <summary>
    /// Whether <paramref name="project"/>, built from the tree at <paramref name="treeRoot"/>, has nothing to compile and is a
    /// package that takes the Flutter SDK (<see cref="Pubspec.TakesFlutter"/>), which its build starts <c>flutter</c> for
    /// (<see cref="ProgramOf"/>). Its pubspec is not read where it names targets, and one that is not there is pub's to say.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="treeRoot">The tree's root.</param>
    /// <param name="project">The project, a Dart one.</param>
    internal static bool TakesFlutter(IFileSystem fileSystem, string treeRoot, ProjectConfig project)
    {
        if (Compiles(project))
        {
            return false;
        }

        var pubspec = Path.Combine(treeRoot, project.Path, Pubspec.FileName);

        return fileSystem.IsFileOrUnlooked(pubspec) && Pubspec.TakesFlutter(fileSystem.ReadAllText(pubspec));
    }

    private const string DartProgram = "dart";

    /// <summary>
    /// What a build makes: the one file its command names (<see cref="Phases"/>), or nothing, saying so, where the project
    /// names no program to compile (<see cref="Compiles"/>).
    /// </summary>
    /// <param name="request">The leg's build.</param>
    internal static BuildMakes Makes(BuildRequest request)
        => Compiles(request.Project) ? new([Output], null, "dart compile's own command")
            : new([], null, string.Empty) { Uncompiled = $"compiled nothing, for project '{request.Project.Name}' names no targets: {ProgramOf(request.Project, request.TakesFlutter, request.PlatformKey)} pub get was all of it" };

    /// <summary>Whether <paramref name="project"/> names a program to compile, which a package of libraries and tests alone has none of.</summary>
    private static bool Compiles(ProjectConfig project) => project.Targets is { Count: > 0 };

    /// <inheritdoc/>
    /// <remarks>The project's own directory, where its pubspec is.</remarks>
    public string StartsIn(BuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return Path.Combine(request.TreeRoot, request.Project.Path);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// What its own phases start - <c>dart compile</c>, and <c>dart pub get</c> or <c>flutter pub get</c> - and <c>dart run</c>,
    /// which compiles the program before it runs it, nothing telling it not to: a build for as long as it runs, as dotnet's
    /// <c>run</c> is.
    /// </remarks>
    public bool Builds(string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var words = arguments.Where(argument => !argument.StartsWith('-')).Take(2).ToList();

        return BuildAdapters.Is(program, Program) ? words is ["compile", ..] or ["pub", "get"] or ["run", ..]
            : BuildAdapters.Is(program, "flutter") && words is ["pub", "get"];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Sources, the manifest and its lock, and the generated-code inputs a build reads. The lock is
    /// included because a resolved dependency set decides what is compiled as much as a source does.
    /// </remarks>
    public BuildInputKinds InputKinds { get; } = new(
        [".dart", ".yaml", ".yml", ".arb", ".json", "pubspec.lock"]);

    /// <inheritdoc/>
    public string? BuildTypeOf(HarnessConfig config, string buildConfig)
    {
        ArgumentNullException.ThrowIfNull(config);

        return config.BuildConfigs.TryGetValue(buildConfig, out var declared) ? declared.DartMode : null;
    }

    /// <inheritdoc/>
    public string? GeneratorOf(HarnessConfig config, string toolchain)
    {
        ArgumentNullException.ThrowIfNull(config);

        return null;
    }

    /// <inheritdoc/>
    public int LongestRemoved => 0;

    /// <inheritdoc/>
    /// <remarks>The program it compiles is the one file of the build's own there: what is longer is the record kept of every build.</remarks>
    public UnbuiltReserve Unbuilt(HarnessConfig config, ProjectConfig project, VariantKey variant, UnbuiltTree tree)
        => new(BuildRecord.FileName.Length, "for a Dart build puts one file there");

    /// <inheritdoc/>
    /// <remarks>None: a Dart build's outputs are where its project's own tools put them, named as written.</remarks>
    public string? ConfigDirectoryOf(HarnessConfig config, ProjectConfig project, VariantKey variant) => null;

    /// <inheritdoc/>
    /// <remarks>None: <c>dart test</c> runs the sources of the tree, never what a build left.</remarks>
    public LegBuild? BuildGivenTests(HarnessConfig config, ProjectConfig project, VariantKey variant, string treeRoot, string buildDirectory) => null;

    /// <inheritdoc/>
    /// <remarks>None: <c>dart compile</c> compiles the program whole each time.</remarks>
    public BuildGiven GivenUnkept(
        HarnessConfig config,
        BuildRequest request,
        IDictionary<string, string?> sees,
        IReadOnlySet<string>? named,
        MadeVariables made,
        IFileSystem fileSystem,
        Func<string, ProgramLocation> starts)
        => new(new Dictionary<string, string?>(), []);

    /// <inheritdoc/>
    /// <remarks>None: <c>dart test</c> runs the sources of the tree.</remarks>
    public BuildInputKinds? DefinitionKinds => null;

    /// <inheritdoc/>
    public bool MakesWhileItBuilds(string relativePath) => false;

    /// <inheritdoc/>
    public MadeVariables NoReads() => new();

    /// <inheritdoc/>
    /// <remarks>None, as nothing a Dart build is given is recorded.</remarks>
    public IEnumerable<string> VariablesNamedIn(string text, MadeVariables made) => [];

    /// <inheritdoc/>
    /// <remarks><c>dart compile</c> compiles the program whole each time.</remarks>
    public bool KeepsWhatDefinitionsMade => false;

    /// <summary>dart's way: it goes on by itself.</summary>
    /// <remarks>
    /// Measured with the Dart SDK Flutter carries: a program importing two libraries, each with an error, had
    /// <c>dart compile exe</c> name both errors before it failed.
    /// </remarks>
    private static readonly KeepGoingWay Way = new(
        "dart",
        KeepGoingHow.ByItself,
        [],
        "dart compile exe goes on by itself: its compiler reports every error it finds in the program in one run");

    /// <inheritdoc/>
    public IReadOnlyList<KeepGoingWay> KeepGoingWays { get; } = [Way];

    /// <inheritdoc/>
    public KeepGoingWay KeepGoingFor(HarnessConfig config, string toolchain)
    {
        ArgumentNullException.ThrowIfNull(config);

        return Way;
    }

    /// <inheritdoc/>
    public FailedUnits FailedUnitsOf(FailedBuild failed)
    {
        ArgumentNullException.ThrowIfNull(failed);

        return FailedUnits.NotRead(Program, Way.GivenIn(failed.Arguments), stopsAtFirst: false);
    }

    /// <inheritdoc/>
    public IEnumerable<PhaseRequest> Phases(
        HarnessConfig config,
        BuildRequest request,
        string buildDirectory,
        VariantOverlay overlay,
        IReadOnlyDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(overlay);

        var project = StartsIn(request);

        yield return new PhaseRequest
        {
            Leg = request.Leg,
            Phase = "pub-get",
            FileName = ProgramOf(request.Project, request.TakesFlutter, request.PlatformKey),
            Arguments = ["pub", "get"],
            WorkingDirectory = project,
            Environment = environment,
            LogFile = BuildAdapters.LogFor(request, "pub-get"),
            ProgramDirectories = request.ProgramDirectories,
        };

        // A package of libraries and tests has no program: dart compile, given none, fails.
        if (!Compiles(request.Project))
        {
            yield break;
        }

        var arguments = new List<string> { "compile", "exe" };

        foreach (var target in request.Project.Targets ?? [])
        {
            arguments.Add(target);
        }

        arguments.Add("--output");
        arguments.Add(Path.Combine(buildDirectory, Output));

        if (BuildTypeOf(config, request.Variant.Config) is { Length: > 0 } mode)
        {
            arguments.Add($"--define=mode={mode}");
        }

        yield return new PhaseRequest
        {
            Leg = request.Leg,
            Phase = BuildAdapters.BuildPhase,
            FileName = Program,
            Arguments = arguments,
            WorkingDirectory = project,
            Environment = environment,
            LogFile = BuildAdapters.LogFor(request, BuildAdapters.BuildPhase),
            ProgramDirectories = request.ProgramDirectories,
        };
    }
}
