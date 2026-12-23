using DssHarness.Core.Platform;

namespace DssHarness.Core.Configuration;

/// <summary>Environment and cache variables layered onto a build.</summary>
public class VariantOverlay
{
    /// <summary>
    /// Environment variables set for every phase of the build. Names compare ignoring
    /// case on every platform, as Windows compares them, so a file declaring both
    /// <c>PATH</c> and <c>Path</c> is rejected when read rather than resolved one way on
    /// Windows and another elsewhere.
    /// </summary>
    public EnvironmentVariables Env { get; init; } = new();

    /// <summary>
    /// Build system cache variables, such as CMake <c>-D</c> definitions. Names compare
    /// ignoring case like every other name in the file, so two entries differing only in
    /// case are rejected rather than both passed through.
    /// </summary>
    public Dictionary<string, string> CacheVars { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A compiler selection.</summary>
public sealed class ToolchainConfig : VariantOverlay
{
    /// <summary>
    /// Platforms this toolchain exists on (<c>windows</c>, <c>linux</c>, <c>macos</c>) or
    /// <c>all</c>. A leg naming a toolchain absent from its own operating system is refused when
    /// the file is read, rather than attempted and failed later as a missing compiler.
    /// </summary>
    /// <remarks>
    /// Refused when read rather than skipped when placed, because nothing about it needs measuring:
    /// a leg's <c>os</c> is required, and a leg only ever runs on a host whose operating system
    /// equals it — emulation varies the processor, never the system — so the contradiction is
    /// between two lines of this file and nothing else. Skipping instead would also make a run
    /// report legs that reached no verdict, which is not a success, so a wrong list here would turn
    /// a green run non-zero rather than telling its author to fix the line. <c>tools</c> carries a
    /// list of the same shape, and both are read through <see cref="Platform.PlatformScope"/>.
    /// </remarks>
    public List<string> Platforms { get; init; } = ["all"];

    /// <summary>Build system generator to request, such as <c>Ninja</c>.</summary>
    public string? Generator { get; init; }

    /// <summary>
    /// The compiler CMake must configure this toolchain's builds with, by language, in CMake's own
    /// ids: <c>{"C": "MSVC", "CXX": "MSVC"}</c>. A build CMake configured with another fails, and one
    /// CMake identified no compiler for is unwitnessed. A language only a subproject enables is
    /// identified from CMake's own record of it, since CMake's answer carries no id for it.
    /// </summary>
    /// <remarks>
    /// What CMake resolved, not what the toolchain names: a name reaches whatever answers to it
    /// first, and a leg named msvc built with MinGW's gcc on every run until it declared CC.
    /// </remarks>
    public Dictionary<string, string> CompilerId { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The developer environment this toolchain's legs need, as <c>developerEnvironments</c> names it:
    /// set up on the machine that runs each leg, over what that host declares under <c>env</c> and
    /// beneath this toolchain's own, before anything of the leg starts there.
    /// </summary>
    /// <remarks>
    /// What makes <c>cl</c> reachable at all: MSVC with Ninja needs Visual Studio's <c>INCLUDE</c>,
    /// <c>LIB</c>, <c>LIBPATH</c> and a <c>PATH</c> holding cl, link and the Windows SDK, which a
    /// plain shell has none of. Asked of every host a leg might land on, like a tool.
    /// </remarks>
    public string? DeveloperEnvironment { get; init; }
}

/// <summary>A named build configuration.</summary>
public sealed class BuildConfiguration : VariantOverlay
{
    /// <summary>CMake build type, for cmake projects.</summary>
    public string? CmakeBuildType { get; init; }

    /// <summary>MSBuild configuration name, for dotnet projects.</summary>
    public string? DotnetConfiguration { get; init; }

    /// <summary>Build mode, for dart and flutter projects.</summary>
    public string? DartMode { get; init; }
}

/// <summary>A buildable project.</summary>
public sealed class ProjectConfig : VariantOverlay
{
    /// <summary>Name used to select this project on the command line.</summary>
    public required string Name { get; init; }

    /// <summary>Adapter that builds it: <c>cmake</c>, <c>dotnet</c> or <c>dart</c>.</summary>
    public required string Type { get; init; }

    /// <summary>
    /// Path to the project relative to the tree root: a directory for cmake and dart,
    /// the solution or project file itself for dotnet.
    /// </summary>
    public string Path { get; init; } = ".";

    /// <summary>
    /// Targets to build, or <see langword="null"/> for the project's own default target. Given empty in the file, it
    /// is refused when the file is read, rather than read as the default target; a list a caller builds empty reads
    /// as left out.
    /// </summary>
    public List<string>? Targets { get; init; }

    /// <summary>
    /// Files, relative to the build directory, that must exist after a build for it to count
    /// as passed. A build tool can exit 0 having produced nothing, and handing the tests a
    /// stale binary from an earlier build is exactly the result that looks like success.
    /// </summary>
    /// <remarks>
    /// An entry is a path, or a mapping of platform to path where the platforms disagree about what
    /// the same target is called — a program is <c>app</c> on one and <c>app.exe</c> on another.
    /// A bare path applies everywhere, so a list written before this still means what it did.
    /// </remarks>
    public List<BuildOutput> BuildOutputs { get; init; } = [];

    /// <summary>
    /// The one file this project's build is declared to make on <paramref name="platformKey"/>, relative to its build
    /// directory, or why there is not one: it declares no <see cref="BuildOutputs"/> for that platform, or several.
    /// </summary>
    /// <param name="platformKey">The operating system the leg builds on.</param>
    /// <remarks>
    /// A single answer or none. <see cref="BuildOutputs"/> is a list, every entry of which must exist for a build to be
    /// witnessed, so "the product" is a well-formed question only where the list holds exactly one path for this
    /// platform. Where it holds several, this returns the reason instead of a guess: an instrument pointed at the wrong
    /// one of three binaries measures something nobody asked about and reports it as a success.
    /// </remarks>
    public (string? Path, string? Problem) Product(string platformKey)
    {
        var declared = DeclaredOutputs(platformKey);

        return declared.Count switch
        {
            1 => (declared[0], null),
            0 => (null, $"project '{Name}' declares no buildOutputs for {platformKey}"),
            _ => (
                null,
                $"project '{Name}' declares {declared.Count} buildOutputs for {platformKey} "
                + $"({string.Join(", ", declared)}), so which one is 'the product' is not something "
                + "this tool can decide"),
        };
    }

    /// <summary>
    /// Every path <see cref="BuildOutputs"/> names on <paramref name="platformKey"/>, relative to the build directory, in the
    /// list's order: each read with either slash parting its names (<see cref="Repository.PathPatterns.Slashed"/>), as the
    /// configuration is read and its check at load reads it, so <c>bin\app</c> is the file <c>bin/app</c> on every system. The
    /// one reading of them, which a build is held to and <see cref="Product"/> names; an entry naming none there is left out.
    /// </summary>
    /// <param name="platformKey">The operating system the leg builds on.</param>
    public IReadOnlyList<string> DeclaredOutputs(string platformKey)
        => [.. BuildOutputs
            .Select(output => output.For(platformKey))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => Repository.PathPatterns.Slashed(path!))];

    /// <summary>Default toolchain per platform, used when a leg names none.</summary>
    public Dictionary<string, string> DefaultToolchain { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The kinds of file whose content decides whether a warm build directory can be kept:
    /// extensions or whole file names, such as <c>[".cpp", ".h", "CMakeLists.txt"]</c>. Declared, it
    /// replaces the set this project's type would use; absent, the type's own set applies.
    /// </summary>
    /// <remarks>
    /// Declared where a build reads something its language would not suggest: a schema compiled in,
    /// a document a <c>configure_file</c> embeds. Given empty it is refused when the file is read,
    /// rather than read as either answer: as "match nothing" it would compare equal every time, which is
    /// exactly the answer that keeps a stale binary, and as the type's own set it would be an empty list
    /// read as a full one. The only way to say less is to say something narrower.
    /// <para>
    /// It replaces rather than extends: a project saying what its build reads is making a
    /// statement, and half-inheriting a list is how a file ends up watched by nobody's intention.
    /// A project that overrides owns the whole list, its build system's own files included.
    /// </para>
    /// <para>
    /// A file with no extension is a build input whatever this says, for the reason given on
    /// <see cref="Build.BuildInputKinds"/>: an extension is the signal these entries read, and a
    /// file carrying none carries no signal.
    /// </para>
    /// </remarks>
    public List<string>? RebuildableFormats { get; init; }

    /// <summary>How to run this project's tests, unless a leg overrides it.</summary>
    public TestConfig? Test { get; init; }

    /// <summary>
    /// This project building <paramref name="targets"/> alone, its build witnessed by <paramref name="outputs"/> - what
    /// those targets make, relative to the build directory - and in every other way the project it is.
    /// </summary>
    /// <param name="targets">The targets to build.</param>
    /// <param name="outputs">The files a build of them must leave, as the leg's own build manifest names them.</param>
    /// <remarks>
    /// What a mutation arm builds: its own target, in the leg's own project and variant. Its outputs are what those
    /// targets make, never the project's own, which a build of one target need not touch: a build that made none of
    /// them would read as one that passed by witnessing the files an earlier build left.
    /// </remarks>
    public ProjectConfig Retargeted(IReadOnlyList<string> targets, IReadOnlyList<string> outputs)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(outputs);

        if (targets.Count == 0)
        {
            throw new ArgumentException("A build retargeted builds some target: one with none builds the project's default.", nameof(targets));
        }

        return Copy([.. targets], [.. outputs.Select(BuildOutput.Everywhere)], CacheVars);
    }

    /// <summary>
    /// This project configured with <paramref name="cacheVars"/> beneath its own cache variables - each it sets itself
    /// outranks one given here, its spelling with its value - and in every other way the project it is.
    /// </summary>
    /// <param name="cacheVars">What its configure is given where it sets nothing of its own.</param>
    /// <remarks>
    /// What a mutation worker configures with: the dependency sources the leg's own build fetched, so every worker builds
    /// the very sources the leg does, and a worker the network cannot reach still configures. Names compare ignoring
    /// case, as every name in the file does, so the project's own spelling is the one its configure is given.
    /// </remarks>
    public ProjectConfig WithCacheVarsBeneath(IReadOnlyDictionary<string, string> cacheVars)
    {
        ArgumentNullException.ThrowIfNull(cacheVars);

        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, value) in cacheVars.Concat(CacheVars))
        {
            merged.Remove(name);
            merged[name] = value;
        }

        return Copy(Targets, BuildOutputs, merged);
    }

    /// <summary>
    /// This project with <see cref="BuildOutput.ConfigDirectoryPlaceholder"/> filled by <paramref name="directory"/> in
    /// every build output, and in every other way the project it is; itself where no output names it.
    /// </summary>
    /// <param name="directory">The directory the project's build system names for the leg's configuration.</param>
    public ProjectConfig WithConfigDirectory(string directory)
        => BuildOutputs.Any(output => output.NamesConfigDirectory)
            ? Copy(Targets, [.. BuildOutputs.Select(output => output.WithConfigDirectory(directory))], CacheVars)
            : this;

    /// <summary>This project with <paramref name="targets"/>, <paramref name="outputs"/> and <paramref name="cacheVars"/>, and every other setting its own.</summary>
    private ProjectConfig Copy(List<string>? targets, List<BuildOutput> outputs, Dictionary<string, string> cacheVars) => new()
    {
        Name = Name,
        Type = Type,
        Path = Path,
        Env = Env,
        CacheVars = cacheVars,
        DefaultToolchain = DefaultToolchain,
        RebuildableFormats = RebuildableFormats,
        Test = Test,
        Targets = targets,
        BuildOutputs = outputs,
    };
}
