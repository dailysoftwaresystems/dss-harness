using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Build;

/// <summary>One CMake build: a leg's own, or one that a build runs.</summary>
/// <param name="Directory">The directory it is in, whole.</param>
/// <param name="Generator">What CMake generated it with; <see langword="null"/> where nothing there says.</param>
/// <param name="MakeProgram">The program that builds it, as its cache says; <see langword="null"/> where that says none.</param>
internal sealed record CMakeBuild(string Directory, string? Generator, string? MakeProgram);

/// <summary>The CMake builds in a leg's build directory, and the projects ExternalProject builds by them.</summary>
/// <remarks>
/// One is told by its cache, or by what CMake leaves where it has generated its rules: its cache is removed to have it
/// configured without one, and until it is, its rules, and what they made, are what they were.
/// </remarks>
internal sealed class CMakeBuilds
{
    /// <summary>What CMake calls the directory it keeps what is its own in: each target's, its objects among them.</summary>
    internal const string OwnDirectoryName = "CMakeFiles";

    /// <summary>
    /// The files CMake, CTest, CPack and the tool it generates for write for themselves, by name, wherever in a build
    /// directory: CMake writes its install and test files into the directory of each subdirectory too. No build makes one.
    /// </summary>
    private static readonly HashSet<string> OwnFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        BuildDirectoryGuard.CMakeCacheFileName, "cmake_install.cmake", "install_manifest.txt", "compile_commands.json",
        "CTestTestfile.cmake", "DartConfiguration.tcl", "CPackConfig.cmake", "CPackSourceConfig.cmake",
        NinjaDependencyCheck.ManifestFileName, "Makefile",
    };

    /// <summary>
    /// Whether the file at <paramref name="path"/>, from the build directory with forward separators, is one CMake or its
    /// generator's tool keeps for itself: in a directory of its own, as every object is (<see cref="IsCMakesOwn"/>), or by its name.
    /// </summary>
    /// <param name="path">The path.</param>
    internal static bool IsTheToolsOwn(string path)
    {
        var parts = path.Split('/');

        return parts.Any(IsOwnPart) || OwnFiles.Contains(parts[^1]) || parts[^1].StartsWith(".ninja_", StringComparison.Ordinal);
    }

    private static bool IsOwnPart(string part) => part is OwnDirectoryName or ".cmake" or ".o";

    /// <summary>What CMake writes in that each time it configures, whatever came of it.</summary>
    internal const string ConfiguredFileName = "cmake.check_cache";

    /// <summary>What CMake calls the file in that which names the directory of each target there is.</summary>
    internal const string TargetsFileName = "TargetDirectories.txt";

    /// <summary>What ends the name of a directory that FetchContent fetches by.</summary>
    private const string Fetches = "-subbuild";

    private readonly IFileSystem _fileSystem;

    private readonly IReadOnlyCollection<string> _files;

    /// <summary>The system ninja runs each build on, which its manifest's commands are read for (<see cref="NinjaManifest.Read"/>).</summary>
    private readonly PlatformId _system;

    private readonly StringComparer _paths;

    /// <summary>Each directory that a build is in, whichever it is, by itself: none of two spellings.</summary>
    private readonly HashSet<string> _directories;

    private readonly Dictionary<string, NinjaManifest> _manifests;

    private readonly Dictionary<string, IReadOnlyList<BuildStep>> _steps;

    private readonly Dictionary<string, (IReadOnlyList<string> Stamps, bool All)> _stamps;

    private IReadOnlyList<ExternalProject>? _projects;

    /// <summary>Each of them by its directory.</summary>
    private Dictionary<string, CMakeBuild>? _byDirectory;

    /// <summary>Each of <see cref="Projects"/> by the directory it is built in.</summary>
    private ILookup<string, ExternalProject>? _builtIn;

    /// <summary>The builds that <paramref name="files"/> say there are.</summary>
    /// <param name="fileSystem">Reads what CMake leaves there.</param>
    /// <param name="guard">Reads a cache.</param>
    /// <param name="buildDirectory">The leg's build directory.</param>
    /// <param name="files">Every file in it, whole.</param>
    /// <param name="paths">How paths compare there.</param>
    /// <param name="system">The system ninja runs each build on, as the platform seam says it.</param>
    /// <exception cref="IOException">Nothing says which of two tools one of them is built by.</exception>
    public CMakeBuilds(IFileSystem fileSystem, BuildDirectoryGuard guard, string buildDirectory, IReadOnlyCollection<string> files, StringComparer paths, PlatformId system)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);
        ArgumentNullException.ThrowIfNull(files);

        _fileSystem = fileSystem;
        _files = files;
        _paths = paths;
        _system = system;
        _manifests = new(paths);
        _steps = new(paths);
        _stamps = new(paths);

        var own = Path.TrimEndingDirectorySeparator(Path.GetFullPath(buildDirectory));
        var fetched = SpeltPath.Whole(guard.Read(own)?.FetchContentBaseDirectory is { Length: > 0 } named ? named : "_deps", own);

        _directories = files.Select(Told).OfType<string>().Append(own).ToHashSet(paths);
        All =
        [
            .. _directories
                .Where(directory => !IsCMakesOwn(own, directory))
                .Where(directory => !directory.EndsWith(Fetches, StringComparison.Ordinal) || !paths.Equals(Path.GetDirectoryName(directory), fetched))
                .Order(StringComparer.Ordinal)
                .Prepend(own)
                .Distinct(paths)
                .Select(At),
        ];

        CMakeBuild At(string directory)
        {
            if (guard.Read(directory) is { } configured)
            {
                return new(directory, configured.Generator, configured.MakeProgram);
            }

            // Of the two, what its rules are in says which they are for.
            var ninjas = fileSystem.IsFileOrRaise(Path.Combine(directory, NinjaDependencyCheck.ManifestFileName));
            var makes = fileSystem.IsFileOrRaise(Path.Combine(directory, OwnDirectoryName, MakeCompiles.ConfiguredFileName));

            return ninjas && makes
                ? throw new IOException($"'{directory}' has rules for ninja and for make, and no cache that says which builds it")
                : new(directory, ninjas ? "Ninja" : makes ? "Unix Makefiles" : null, null);
        }

        static string? Told(string file)
            => Path.GetFileName(file) switch
            {
                BuildDirectoryGuard.CMakeCacheFileName => Path.GetDirectoryName(file),
                TargetsFileName when Path.GetDirectoryName(file) is { } kept && Path.GetFileName(kept) == OwnDirectoryName => Path.GetDirectoryName(kept),
                _ => null,
            };
    }

    /// <summary>
    /// Each of them, the leg's own first, whatever is there of it. Those in what CMake keeps of its own are none of them, as
    /// they are its checks', which it makes again without a cache; nor are those FetchContent fetches by, which hold nothing
    /// of what they fetch: its own configure builds that.
    /// </summary>
    public IReadOnlyList<CMakeBuild> All { get; }

    /// <summary>Each project that ExternalProject builds by one of them.</summary>
    /// <exception cref="IOException">What ExternalProject writes there could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public IReadOnlyList<ExternalProject> Projects
        => _projects ??= [.. ExternalProject.Among(_fileSystem, _files, _paths, RecipeOf).Where(project => Find(AddedIn(project)) is not null)];

    /// <summary>
    /// Whether <paramref name="file"/> is in what CMake keeps of its own in <paramref name="buildDirectory"/>, as an object
    /// is and each answer it gives, which nothing includes. Measured with CMake 4.3.2, which keeps a target's in
    /// <c>.o</c> where it is told to give it a short name.
    /// </summary>
    /// <param name="buildDirectory">The build directory, whole.</param>
    /// <param name="file">What is in it, whole.</param>
    public static bool IsCMakesOwn(string buildDirectory, string file)
        => SpeltPath.Relative(buildDirectory, file, StringComparison.Ordinal)
            .Split(Path.DirectorySeparatorChar)
            .Any(IsOwnPart);

    /// <summary>
    /// Every file that the rules of <paramref name="build"/> make, whole, there or not, but for what its configure does:
    /// none, where neither ninja nor make builds it.
    /// </summary>
    /// <param name="build">One of them.</param>
    /// <exception cref="IOException">Its rules could not be read, or are not as they are known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read them.</exception>
    public IEnumerable<string> MadeBy(CMakeBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);

        return MakeCompiles.Generates(build.Generator)
            ? MakeCompiles.MadeIn(_fileSystem, build.Directory)
            : StepsOf(build).Where(step => !step.Configures).SelectMany(step => step.Makes);
    }

    /// <summary>Each step of <paramref name="build"/>, as its rules say it: none, where neither ninja nor make builds it.</summary>
    /// <param name="build">One of them.</param>
    /// <exception cref="IOException">Its rules could not be read, or are not as they are known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read them.</exception>
    public IReadOnlyList<BuildStep> StepsOf(CMakeBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);

        if (!_steps.TryGetValue(build.Directory, out var steps))
        {
            _steps[build.Directory] = steps = ManifestOf(build) is { } manifest ? manifest.StepsIn(build.Directory)
                : MakeCompiles.Generates(build.Generator) ? MakeCompiles.StepsIn(_fileSystem, build.Directory)
                : [];
        }

        return steps;
    }

    /// <summary>The directory of the build that <paramref name="project"/> was added in, which runs its steps.</summary>
    /// <param name="project">One of <see cref="Projects"/>.</param>
    public string AddedIn(ExternalProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var above = Path.GetDirectoryName(project.Said);

        // What says so can be below the directory it is built in itself, or its sources are in.
        while (above is not null && (!_directories.Contains(above) || _paths.Equals(above, project.Binary) || _paths.Equals(above, project.Source)))
        {
            above = Path.GetDirectoryName(above);
        }

        return above ?? All[0].Directory;
    }

    /// <summary>
    /// What says that each project is built on the way from the leg's own build to the one in <paramref name="directory"/>,
    /// whose own tool then sees to the rest; and whether that is all there is on it, as something else can run a build too.
    /// </summary>
    /// <param name="directory">The directory of one of them.</param>
    public (IReadOnlyList<string> Stamps, bool All) StampsTo(string directory)
    {
        if (!_stamps.TryGetValue(directory, out var known))
        {
            _stamps[directory] = known = WayTo(directory);
        }

        return known;
    }

    /// <summary>What says that <paramref name="project"/> is built, and each on the way to it (<see cref="StampsTo"/>).</summary>
    /// <param name="project">One of <see cref="Projects"/>.</param>
    public IEnumerable<string> StampsOf(ExternalProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return project.Built.Concat(StampsTo(AddedIn(project)).Stamps);
    }

    /// <summary>
    /// What says that <paramref name="build"/> is configured, with its cache: none, where ExternalProject does not configure
    /// it. Where that is gone, it is configured as from nothing, and then built.
    /// </summary>
    /// <param name="build">One of them, and not the leg's own.</param>
    public IReadOnlyList<string> ConfiguredBy(CMakeBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);

        return BuiltIn(build.Directory).ToList() is { Count: > 0 } projects
            ? [Path.Combine(build.Directory, BuildDirectoryGuard.CMakeCacheFileName), .. projects.SelectMany(project => project.Configured)]
            : [];
    }

    /// <summary>
    /// What says that <paramref name="build"/> is configured, without its cache: none, where ExternalProject does not
    /// configure it. Where that is gone, it is configured again over the cache it has, as the leg's own is by each build,
    /// which takes again what a plain glob finds: CMake records nothing of one.
    /// </summary>
    /// <param name="build">One of them.</param>
    public IReadOnlyList<string> ConfiguredAgain(CMakeBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);

        return [.. BuiltIn(build.Directory).SelectMany(project => project.Configured)];
    }

    /// <summary>The build that <paramref name="project"/> is, where CMake configured it; <see langword="null"/> where it is none of them.</summary>
    /// <param name="project">One of <see cref="Projects"/>.</param>
    public CMakeBuild? BuildOf(ExternalProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return project.Binary is { } binary && Find(binary) is { } build && build != All[0] ? build : null;
    }

    /// <summary>Each of <see cref="Projects"/> that is built in <paramref name="directory"/>.</summary>
    private IEnumerable<ExternalProject> BuiltIn(string directory)
        => (_builtIn ??= Projects.Where(project => project.Binary is not null).ToLookup(project => project.Binary!, _paths))[directory];

    private (IReadOnlyList<string> Stamps, bool All) WayTo(string directory)
    {
        var stamps = new List<string>();
        var all = true;
        var reached = false;
        var asked = new HashSet<string>(_paths);
        var waiting = new Stack<string>([directory]);

        while (waiting.TryPop(out var build))
        {
            if (_paths.Equals(build, All[0].Directory))
            {
                reached = true;
                continue;
            }

            if (!asked.Add(build))
            {
                continue;
            }

            var runs = BuiltIn(build).ToList();

            all &= runs.Count > 0;

            foreach (var project in runs)
            {
                stamps.AddRange(project.Built);
                waiting.Push(AddedIn(project));
            }
        }

        return (stamps, all && reached);
    }

    private CMakeBuild? Find(string directory) => (_byDirectory ??= All.ToDictionary(build => build.Directory, _paths)).GetValueOrDefault(directory);

    /// <summary>The manifest of <paramref name="build"/>, where ninja builds it and it has been generated.</summary>
    private NinjaManifest? ManifestOf(CMakeBuild build)
    {
        if (!Ninja.Generates(build.Generator) || !_fileSystem.IsFileOrUnlooked(Path.Combine(build.Directory, NinjaDependencyCheck.ManifestFileName)))
        {
            return null;
        }

        if (!_manifests.TryGetValue(build.Directory, out var manifest))
        {
            _manifests[build.Directory] = manifest = NinjaManifest.Read(_fileSystem, build.Directory, _system);
        }

        return manifest;
    }

    /// <summary>What is run to make <paramref name="file"/>, as the rules of the build it is in say; <see langword="null"/> where they do not.</summary>
    private string? RecipeOf(string file)
    {
        var above = Path.GetDirectoryName(file);

        while (above is not null && !_directories.Contains(above))
        {
            above = Path.GetDirectoryName(above);
        }

        return above is null || Find(above) is not { } build ? null
            : ManifestOf(build) is { } manifest
                ? manifest.EdgeFor(
                    PathContainment.Forward(SpeltPath.Relative(build.Directory, file, PathCase.ComparisonOf(_paths))))?.Command
            : MakeCompiles.Generates(build.Generator) ? MakeCompiles.RecipeOf(_fileSystem, build.Directory, file)
            : null;
    }
}
