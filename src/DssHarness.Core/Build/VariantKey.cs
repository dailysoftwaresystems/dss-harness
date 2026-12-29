using System.Diagnostics.CodeAnalysis;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Build;

/// <summary>
/// What makes one build directory different from another, and the directory name it produces.
/// </summary>
/// <param name="Processor">The processor the build targets.</param>
/// <param name="Toolchain">The toolchain that builds it.</param>
/// <param name="Config">The build configuration.</param>
/// <param name="Sanitizer">The instrumentation overlay, if any.</param>
/// <remarks>
/// Every one of these four changes what the compiler is asked to produce, and a build system refuses
/// to change some of them on an existing cache while silently accepting others. Keying the directory
/// by all four is what stops two legs from writing objects into one place: MSVC and GCC cannot share
/// <c>build/release</c>, and neither can a native build and a cross-build.
/// </remarks>
public sealed record VariantKey(string Processor, string Toolchain, string Config, string? Sanitizer)
{
    /// <summary>
    /// The instrumentation overlay, with "none declared" spelt one way.
    /// </summary>
    /// <remarks>
    /// An empty string and no string are the same absence, and <c>"sanitizer": ""</c> is reachable
    /// from a hand-edited configuration. Left as two values they are one build directory and two
    /// keys, which surfaces as a shared-build-directory refusal naming two legs their author
    /// believes are different.
    /// </remarks>
    public string? Sanitizer { get; init; } = string.IsNullOrEmpty(Sanitizer) ? null : Sanitizer;

    /// <summary>The directory name this variant builds in, below the tree's build root.</summary>
    public string DirectoryName => Sanitizer is null
        ? $"{Processor}-{Toolchain}-{Config}"
        : $"{Processor}-{Toolchain}-{Config}-{Sanitizer}";

    /// <summary>How many characters a variant's copy key is.</summary>
    public const int CopyKeyLength = 7;

    /// <summary>
    /// The key the copies of a tree kept in it for this variant are named by - a sweep's mutation workers, and the build
    /// directory within each: the first <see cref="CopyKeyLength"/> hexadecimal digits, in lower case, of the SHA-256 of
    /// <see cref="DirectoryName"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key, never the variant's name: a copy is a second tree, built as deep as the first, so on a machine whose paths
    /// are bounded every character its path adds is one the tree's own path must leave free. Spelt out, a variant's name
    /// stood in a worker's path twice - in its name, and in the build directory within it. A key adds the same few
    /// characters whatever the variant is called.
    /// </para>
    /// <para>
    /// Derived from the name alone, so the machine that dispatches a leg and the host that works in its copies name them
    /// alike. Two variants of one tree whose names come to one key - a chance in hundreds of millions for a pair - share
    /// their workers, the build directory within each, and their lock, and neither is judged on the other's: each sweep
    /// syncs a worker again by content, a build of one in the directory the other's last build recorded itself in starts
    /// from clean (<see cref="BuildRecord.Variant"/>), and a sweep of one holds off the other's, saying whose it is.
    /// </para>
    /// </remarks>
    public string CopyKey => CopyKeyOf(DirectoryName);

    /// <summary>
    /// The copy key (<see cref="CopyKey"/>) of the variant whose build directory is named <paramref name="directoryName"/>:
    /// what a build directory found in a tree, whose configuration is not read, is keyed by.
    /// </summary>
    /// <param name="directoryName">The variant's directory name (<see cref="DirectoryName"/>).</param>
    public static string CopyKeyOf(string directoryName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryName);

        return FileContentHash.OfText(directoryName)[..CopyKeyLength];
    }

    /// <summary>
    /// Whether <paramref name="key"/> is spelt as a copy key is: the first <see cref="CopyKeyLength"/> digits of a digest, as
    /// its owner tells them (<see cref="FileContentHash.SpellsPrefix"/>), and nothing else, so a copy's name is read back one
    /// way.
    /// </summary>
    /// <param name="key">What stands where a key would in a copy's name.</param>
    public static bool IsCopyKey(ReadOnlySpan<char> key) => key.Length == CopyKeyLength && FileContentHash.SpellsPrefix(key);

    /// <summary>The build directory itself, always derived from the leg's own tree root.</summary>
    /// <param name="treeRoot">The root of the tree this leg acts on.</param>
    /// <remarks>
    /// Tree-rooted, never resolved against the current directory or the main checkout: a worktree's
    /// build output landing in the main checkout's build directory is how two legs quietly read each
    /// other's objects.
    /// </remarks>
    public string DirectoryUnder(string treeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        return Path.Combine(treeRoot, BuildRootName, DirectoryName);
    }

    /// <summary>The build directory below a tree <paramref name="host"/> keeps, spelt as that host spells a path.</summary>
    /// <param name="host">The host the tree is on.</param>
    /// <param name="treeRoot">The root of the tree there.</param>
    /// <remarks>
    /// Joined with '/', which every host takes as a separator: this machine's own joining gives a Windows
    /// backslash, which a WSL distribution or a Linux or macOS ssh host reads as part of a name it never finds.
    /// </remarks>
    public string DirectoryOn(HostId host, string treeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        return host.Kind == HostKind.Local
            ? DirectoryUnder(treeRoot)
            : Below(host, treeRoot, $"{BuildRootName}/{DirectoryName}");
    }

    /// <summary><paramref name="path"/> below <paramref name="directory"/>, a directory on <paramref name="host"/>, spelt as that host spells a path (<see cref="DirectoryOn"/>).</summary>
    /// <param name="host">The host the directory is on.</param>
    /// <param name="directory">The directory there.</param>
    /// <param name="path">What is below it, its names parted by '/'.</param>
    public static string Below(HostId host, string directory, string path)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return host.Kind == HostKind.Local ? Path.Combine(directory, path) : $"{directory.TrimEnd('/', '\\')}/{path}";
    }

    /// <summary>The directory every variant's build directory sits under.</summary>
    public const string BuildRootName = "build";

    /// <summary>
    /// The ignore rules of everything the tool keeps under a tree's build root for the variants of <paramref name="processor"/>:
    /// each one's build directory, and what stands beside one under its name after a dot - the aside of a removal
    /// (<see cref="RemovalAside"/>) and the note of a build removed to make room (<see cref="ReclaimedBuildNote"/>).
    /// </summary>
    /// <param name="processor">The processor, as a leg declares it, which every such name begins with.</param>
    /// <remarks>
    /// Never the build root whole: a repository may keep files of its own under <c>build/</c> - a CMake project's
    /// <c>build/cmake</c> - and a rule of the tool's that took them would keep a new one out of git unsaid. By the
    /// processor rather than by the whole name, so a leg of another toolchain or configuration, declared after init
    /// wrote the rules, is under them.
    /// </remarks>
    public static IReadOnlyList<string> IgnoreRulesOf(string processor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processor);

        return [$"/{BuildRootName}/{processor}-*", $"/{BuildRootName}/.{processor}-*"];
    }

    /// <summary>
    /// The toolchain part of a variant whose leg compiles nothing.
    /// </summary>
    /// <remarks>
    /// A leg whose run builds nothing - its runner neither requires the build nor runs a step or phase
    /// naming <c>{product}</c>, <c>{buildDir}</c> or one of the leg's compilers, and neither does a runner
    /// its run checks name -
    /// needs no project and no compiler, but it still needs a variant: the lock is keyed by one, and
    /// so is the directory contention watches. Naming the absence keeps those keys distinct from a
    /// leg that does build, rather than making a repository declare a project it has no use for.
    /// </remarks>
    public const string NoToolchain = "none";

    /// <summary>Reads the variant a leg describes, filling in what it leaves to the project.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="platformKey">The operating system the leg runs on, which picks a default toolchain.</param>
    /// <remarks>
    /// The toolchain is the leg's own, else the one its project declares for the system, else - for a project whose build
    /// system picks its own compiler (<see cref="IBuildAdapter.PicksItsOwnCompiler"/>) - its project type, which names the
    /// compiler the type ships: a .NET leg builds in <c>x86_64-dotnet-debug</c>, where <c>init</c> writes no toolchain
    /// for it and none is needed. Else none, which a leg that builds nothing has and one that builds cannot.
    /// </remarks>
    public static VariantKey For(HarnessConfig config, LegConfig leg, string platformKey)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(leg);

        var project = ProjectFor(config, leg);

        var toolchain = leg.Toolchain
            ?? PlatformScope.Select(project?.DefaultToolchain, platformKey)
            ?? (BuildAdapters.Find(project?.Type) is { PicksItsOwnCompiler: true } adapter ? adapter.Type : null)
            ?? NoToolchain;

        return new VariantKey(leg.Processor, toolchain, leg.Config, leg.Sanitizer);
    }

    /// <summary>Whether this variant names a compiler, and so can be built.</summary>
    public bool Buildable => !string.Equals(Toolchain, NoToolchain, StringComparison.Ordinal);

    /// <summary>
    /// Whether the leg <paramref name="legName"/> can build <paramref name="project"/> as this variant on
    /// <paramref name="os"/>, and, where it cannot, why: it names no project, or no toolchain for that system.
    /// </summary>
    /// <param name="legName">The leg, as the refusal names it.</param>
    /// <param name="project">The project it builds, from <see cref="ProjectFor"/>: never null where it can be built.</param>
    /// <param name="os">The operating system it builds on.</param>
    /// <param name="why">Why it cannot be built, said as a sentence of its own; null where it can.</param>
    /// <remarks>
    /// Said here, once, for the refusal a build gives as it starts and the one a run gives before any host is measured,
    /// so the two cannot come to name different causes; and said of a leg that cannot be built rather than of one that
    /// builds nothing, since a run's refusal goes on to say what would have built it.
    /// </remarks>
    public bool CanBuild(string legName, [NotNullWhen(true)] ProjectConfig? project, string os, [NotNullWhen(false)] out string? why)
    {
        if (project is null)
        {
            why = $"Leg '{legName}' cannot be built: it names no project, and neither defaults.project nor a single "
                + "declared project supplies one.";

            return false;
        }

        if (!Buildable)
        {
            why = $"Leg '{legName}' cannot be built: it names no toolchain, and project '{project.Name}' declares no "
                + $"default toolchain for {os}, nor is of a type whose build picks its own compiler ("
                + string.Join(", ", BuildAdapters.All.Where(adapter => adapter.PicksItsOwnCompiler).Select(adapter => adapter.Type))
                + ").";

            return false;
        }

        why = null;
        return true;
    }

    /// <summary>
    /// The environment and cache variables this variant builds <paramref name="project"/> with: the
    /// toolchain, then the build configuration, then the sanitizer, then the project, each layered
    /// over the last.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="project">The project being built.</param>
    /// <remarks>
    /// Here rather than in the build, because the build is not the only reader: a survey deciding
    /// whether a host can run a leg reads the compilers out of it, and a merge done twice is two
    /// answers to which compiler a leg uses.
    /// </remarks>
    public VariantOverlay Overlay(HarnessConfig config, ProjectConfig project)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(project);

        var merged = new VariantOverlay();

        foreach (var layer in Layers(config, project))
        {
            foreach (var (name, value) in layer.Env)
            {
                merged.Env[name] = value;
            }

            foreach (var (name, value) in layer.CacheVars)
            {
                merged.CacheVars[name] = value;
            }
        }

        return merged;
    }

    private IEnumerable<VariantOverlay> Layers(HarnessConfig config, ProjectConfig project)
    {
        if (config.Toolchains.TryGetValue(Toolchain, out var toolchain))
        {
            yield return toolchain;
        }

        if (config.BuildConfigs.TryGetValue(Config, out var buildConfig))
        {
            yield return buildConfig;
        }

        if (Sanitizer is { } sanitizer && config.Sanitizers.TryGetValue(sanitizer, out var overlay))
        {
            yield return overlay;
        }

        yield return project;
    }

    /// <summary>
    /// <paramref name="project"/> as this variant builds it: each build output's
    /// <see cref="BuildOutput.ConfigDirectoryPlaceholder"/> filled with the directory its build system names for this
    /// variant's configuration (<see cref="IBuildAdapter.ConfigDirectoryOf"/>). Filled once, as a leg is placed, so the
    /// witness of its build, its <c>{product}</c> and every other reader of its outputs name the one file.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="project">The project the leg builds.</param>
    /// <remarks>
    /// A project whose build system names no such directory, and whose outputs name the placeholder, was refused when the
    /// file was read, so it is the project as declared here.
    /// </remarks>
    public ProjectConfig BuiltProject(HarnessConfig config, ProjectConfig project)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(project);

        return ConfigDirectory(config, project) is { } directory ? project.WithConfigDirectory(directory) : project;
    }

    /// <summary>
    /// The directory <paramref name="project"/>'s build system names for this variant's configuration
    /// (<see cref="IBuildAdapter.ConfigDirectoryOf"/>): what fills in <c>{configDir}</c>, in a build output, a test
    /// invocation and a runner's line alike; <see langword="null"/> where it names none, or there is no project.
    /// </summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="project">The project the leg builds, or null where it builds none.</param>
    public string? ConfigDirectory(HarnessConfig config, ProjectConfig? project)
        => project is null ? null : BuildAdapters.Find(project.Type)?.ConfigDirectoryOf(config, project, this);

    /// <summary>The project a leg builds, which is its own or the configured default.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="leg">The leg.</param>
    public static ProjectConfig? ProjectFor(HarnessConfig config, LegConfig leg)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(leg);

        var name = leg.Project ?? config.Defaults.Project;

        return name is null
            ? config.Projects.Count == 1 ? config.Projects[0] : null
            : config.Projects.FirstOrDefault(
                project => string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
