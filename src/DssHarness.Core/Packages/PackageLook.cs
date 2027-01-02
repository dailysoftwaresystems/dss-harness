using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Packages;

/// <summary>How a project's packages stand on this machine.</summary>
public enum PackagesState
{
    /// <summary>They were installed from what the project names now, and everything that install made stands.</summary>
    Done,

    /// <summary>They are to be installed: never were, or something changed, or something of them has gone.</summary>
    Due,

    /// <summary>They cannot be installed as things are.</summary>
    Impossible,
}

/// <summary>How the packages of one project stand on this machine.</summary>
/// <param name="Project">The project, from the tree's root with forward separators: a lock file's directory, or a .NET solution or project file.</param>
/// <param name="Manager">The package manager's name.</param>
/// <param name="State">How they stand.</param>
/// <param name="Why">Why they stand so, as a clause; what was looked at, where they are done.</param>
public sealed record ProjectPackages(string Project, string Manager, PackagesState State, string Why)
{
    /// <summary>The command that installs them, where they are due; the one that mends what is in the way, where one is known; else null.</summary>
    public string? Command { get; init; }

    /// <summary>The manager's version on this machine, where it was asked and said one.</summary>
    public string? Version { get; init; }

    /// <summary>What names their install: all it goes by, as one digest. Null where that could not be told.</summary>
    public string? Key { get; init; }

    /// <summary>All their install goes by: each file's digest by its place, and each other thing by its name. Null where that could not be told.</summary>
    public IReadOnlyDictionary<string, string>? Inputs { get; init; }

    /// <summary>The exit code of what is in the way, where they cannot be installed; 0 elsewhere.</summary>
    public int ExitCode { get; init; }
}

/// <summary>How the packages of every project of a tree stand on this machine.</summary>
/// <param name="Projects">Each project, by its place.</param>
public sealed record PackagesReport(IReadOnlyList<ProjectPackages> Projects);

/// <summary>
/// Says how the packages of a tree's projects stand on this machine - done, due, or not to be done as things are - for everybody who asks:
/// <c>prebuild --dry-run</c> and whatever is to know it before a build. It only reads.
/// </summary>
public interface IPackageLook : IUseCase
{
    /// <summary>Looks at the tree containing <paramref name="startDirectory"/>.</summary>
    /// <param name="startDirectory">A directory inside the repository.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">The repository, its configuration or git could not be read.</exception>
    Task<PackagesReport> LookAsync(string startDirectory, CancellationToken cancellationToken = default);

    /// <summary>Looks at the tree of <paramref name="context"/>, for a command that has read it.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">git could not list the tree.</exception>
    Task<PackagesReport> LookAsync(HarnessContext context, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IPackageLook"/>
/// <param name="contextLoader">Reads the repository and its configuration.</param>
/// <param name="gitClient">Lists the tree's files.</param>
/// <param name="fileSystem">Reads them.</param>
/// <param name="processRunner">Finds each manager, and asks its version.</param>
/// <param name="platform">This machine's system and processor.</param>
/// <param name="filePermissions">Says whether a file is one this machine starts.</param>
/// <param name="output">Says what the reading of a submodule passed over, and what a stop of a manager could not reach.</param>
/// <param name="environment">Reads a variable, the PATH among them; the process's own where none is given.</param>
public sealed class PackageLook(
    IHarnessContextLoader contextLoader,
    IGitClient gitClient,
    IFileSystem fileSystem,
    IProcessRunner processRunner,
    IHostPlatform platform,
    IFilePermissions filePermissions,
    IHarnessOutput output,
    Func<string, string?>? environment = null) : IPackageLook
{
    /// <summary>The command it answers for.</summary>
    public const string CommandName = "prebuild";

    /// <summary>The file written last into an install, which says it is whole.</summary>
    internal const string ResultFileName = "result.json";

    /// <summary>The files a .NET restore reads by their name alone, whatever directory they are in.</summary>
    private static readonly string[] DotnetNames = ["global.json", "nuget.config", "packages.lock.json"];

    /// <summary>The endings of the files a .NET project is made of, each of which may name a package or pick its version.</summary>
    private static readonly string[] DotnetEndings = [".csproj", ".fsproj", ".vbproj", ".props", ".targets", ".rsp", ".sln", ".slnx", ".slnf"];

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly ManagerPrograms _programs = new(processRunner, fileSystem, filePermissions.IsExecutable, platform, environment ?? Environment.GetEnvironmentVariable);

    /// <inheritdoc/>
    public async Task<PackagesReport> LookAsync(string startDirectory, CancellationToken cancellationToken = default)
        => await LookAsync(await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    public async Task<PackagesReport> LookAsync(HarnessContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var root = context.Layout.RepositoryRoot;
        var files = await FilesAsync(root, cancellationToken).ConfigureAwait(false);
        var wanted = new List<Wanted>();
        var answers = new List<ProjectPackages>();

        foreach (var found in PackageJsonProjects(root, files))
        {
            if (found.Wanted is { } project)
            {
                wanted.Add(project);
            }
            else
            {
                answers.Add(found.Answer!);
            }
        }

        var declared = context.Config.Projects
            .Where(project => string.Equals(project.Type, PackageManagers.Dotnet.Name, StringComparison.OrdinalIgnoreCase))
            .Select(project => PathPatterns.Normalize(project.Path))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (declared.Count > 0)
        {
            try
            {
                // Every one goes by the same files, which are read once.
                var inputs = Hashes(root, files.Where(IsDotnets));
                wanted.AddRange(declared.Select(path => new Wanted(path, PackageManagers.Dotnet, inputs)));
            }
            catch (PackageLockException ex) when (ex.File is { } file)
            {
                answers.AddRange(declared.Select(path => Refused(path, PackageManagers.Dotnet, $"'{file}' {ex.Message}")));
            }
        }

        var versions = new Dictionary<string, (string? Version, string? Whole, string? Problem)>(StringComparer.Ordinal);

        foreach (var project in wanted)
        {
            answers.Add(await AnswerAsync(context.Layout, project, versions, cancellationToken).ConfigureAwait(false));
        }

        return new([.. answers.OrderBy(answer => answer.Project, StringComparer.Ordinal).ThenBy(answer => answer.Manager, StringComparer.Ordinal)]);
    }

    /// <summary>A project whose packages are wanted: its place, its manager, and the digest of each file its install goes by, by the file's place.</summary>
    private sealed record Wanted(string Project, PackageManager Manager, SortedDictionary<string, string> Inputs);

    /// <summary>Every file of the tree and of its submodules, by its place from the tree's root, that stands there now.</summary>
    private async Task<IReadOnlySet<string>> FilesAsync(string root, CancellationToken cancellationToken)
    {
        var names = await _gitClient.ListTreeFilesAsync(root, cancellationToken: cancellationToken).ConfigureAwait(false);
        var files = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names.Where(name => Matters(name.Text)))
        {
            files.Add(name.IsUtf8 ? name.Text : throw name.Unreadable("what packages the project needs is not known"));
        }

        // A submodule's are its own repository's: the files its index lists, for a project in one is built as any other is.
        if (names.Any(name => name.Text == ".gitmodules"))
        {
            var (_, submodules) = await RecordedSubmodules
                .ReadAsync(_gitClient, _fileSystem, root, warning => _output.Warn(CommandName, warning), passes: null, cancellationToken)
                .ConfigureAwait(false);

            files.UnionWith(submodules.SelectMany(submodule => submodule.Index.Select(entry => $"{submodule.Path}/{entry.Path}")).Where(Matters));
        }

        // git lists a tracked file that was deleted in the work tree too.
        files.RemoveWhere(file => !_fileSystem.IsFileOrUnlooked(At(root, file)));
        return files;
    }

    /// <summary>Whether a file of this place is one the look reads, or tells a project by.</summary>
    private static bool Matters(string file)
        => NameOf(file) is var name
            && (name == PackageJson.FileName
                || PackageManagers.OthersLocks.Contains(name, StringComparer.Ordinal)
                || PackageManagers.OfPackageJson.Any(manager => manager.Locks.Contains(name, StringComparer.Ordinal)
                    || manager.Settings.Contains(name, StringComparer.Ordinal)
                    || manager.SettingsBelow.Any(below => $"/{file}".Contains($"/{below}", StringComparison.Ordinal)))
                || IsDotnets(file));

    private static bool IsDotnets(string file)
        => NameOf(file) is var name
            && (DotnetNames.Contains(name, StringComparer.OrdinalIgnoreCase) || DotnetEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Each project a lock file stands for, or why its packages cannot be installed; and the topmost package that names packages
    /// where no lock covers it. A lock in a folder another lock names as the project's own is that project's, which installs for it.
    /// </summary>
    private List<(Wanted? Wanted, ProjectPackages? Answer)> PackageJsonProjects(string root, IReadOnlySet<string> files)
    {
        var found = new List<(string Directory, Wanted? Wanted, ProjectPackages? Answer, IReadOnlyList<string> Own)>();
        var locks = files
            .Where(file => PackageManagers.OfPackageJson.Any(manager => manager.Locks.Contains(NameOf(file), StringComparer.Ordinal)))
            .ToLookup(DirectoryOf, StringComparer.Ordinal);

        foreach (var beside in locks)
        {
            var directory = beside.Key;

            // A lock with no package.json beside it is a copy of one that somebody kept: no manager installs by it.
            if (!files.Contains(Below(directory, PackageJson.FileName)))
            {
                continue;
            }

            var managers = PackageManagers.OfPackageJson.Where(manager => manager.Locks.Any(name => beside.Contains(Below(directory, name), StringComparer.Ordinal))).ToList();
            var manager = managers[0];

            try
            {
                var (package, problem) = Package(root, files, directory);

                if (package is null)
                {
                    found.Add((directory, null, Refused(directory, manager, $"'{Below(directory, PackageJson.FileName)}' {problem}"), []));
                    continue;
                }

                if (managers.Count > 1)
                {
                    if (managers.FirstOrDefault(candidate => Names(package, candidate)) is not { } named)
                    {
                        found.Add((directory, null, Refused(
                            directory,
                            manager,
                            $"{ReportText.Listed(managers.Select(one => Lock(one, beside, directory)).Select(file => $"'{file}'"), "and")} stand side by side, and no {PackageJson.FileName} there says by \"packageManager\" which manager installs"), []));
                        continue;
                    }

                    manager = named;
                }

                var file = Lock(manager, beside, directory);

                var own = OwnFolders(manager, ReadOwn(root, file), file, directory);
                var inputs = Hashes(root, [file, .. SettingsOf(manager, files, directory)]);

                foreach (var folder in own)
                {
                    var (one, unread) = Package(root, files, folder);
                    inputs[Below(folder, PackageJson.FileName)] = one is not null
                        ? FileContentHash.OfText(PackageJson.InstalledBy(one))
                        : throw new PackageLockException(unread is not null ? $"names '{folder}', whose {PackageJson.FileName} {unread}" : $"names '{folder}', where no {PackageJson.FileName} stands; '{manager.WritesLock}' writes it anew");
                }

                found.Add((directory, new(directory, manager, inputs), null, own));
            }
            catch (PackageLockException ex)
            {
                found.Add((directory, null, Refused(directory, manager, $"'{ex.File ?? Lock(manager, beside, directory)}' {ex.Message}"), []));
            }
        }

        var inside = found.SelectMany(project => project.Own.Where(folder => folder != project.Directory)).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. found.Where(project => !inside.Contains(project.Directory)).Select(project => (project.Wanted, project.Answer)),
            .. Unlocked(root, files, found.Select(project => project.Directory)).Select(answer => ((Wanted?)null, (ProjectPackages?)answer)),
        ];
    }

    /// <summary>The topmost packages that name packages they need, where no lock stands with them or above them, of any manager.</summary>
    private IEnumerable<ProjectPackages> Unlocked(string root, IReadOnlySet<string> files, IEnumerable<string> locked)
    {
        var covered = locked.Concat(files.Where(file => PackageManagers.OthersLocks.Contains(NameOf(file), StringComparer.Ordinal)).Select(DirectoryOf)).ToHashSet(StringComparer.Ordinal);

        foreach (var directory in files.Where(file => NameOf(file) == PackageJson.FileName).Select(DirectoryOf).OrderBy(Depth).ThenBy(path => path, StringComparer.Ordinal))
        {
            if (Above(directory).Any(covered.Contains))
            {
                continue;
            }

            var (package, problem) = Package(root, files, directory);

            if (package is null)
            {
                yield return Refused(directory, PackageManagers.Npm, $"'{Below(directory, PackageJson.FileName)}' {problem}");
            }
            else if (PackageJson.NeedsPackages(package))
            {
                var manager = PackageManagers.OfPackageJson.FirstOrDefault(candidate => Names(package, candidate)) ?? PackageManagers.Npm;
                covered.Add(directory);
                yield return Refused(directory, manager, $"'{Below(directory, PackageJson.FileName)}' names packages, and no lock file says which versions of them") with { Command = manager.WritesLock };
            }
        }
    }

    /// <summary>The project's own folders the lock names, the lock's own directory among them, each from the tree's root.</summary>
    private static List<string> OwnFolders(PackageManager manager, string text, string file, string directory)
        => [.. PackageLocks.OwnFolders(manager, text)
            .Select(written => CodeGraphIds.Normalize(Below(directory, written)) is { } place
                ? place.Length == 0 ? "." : place
                : throw new PackageLockException($"names the folder '{written}', which is outside the repository"))
            .Append(directory)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>The files beside the lock that set the manager, or that it may run or apply.</summary>
    private static IEnumerable<string> SettingsOf(PackageManager manager, IReadOnlySet<string> files, string directory)
        => manager.Settings.Select(name => Below(directory, name)).Where(files.Contains)
            .Concat(manager.SettingsBelow.SelectMany(below => files.Where(file => file.StartsWith(Below(directory, below), StringComparison.Ordinal))));

    /// <summary>The <c>package.json</c> of <paramref name="directory"/>, or why it does not read; neither where none stands there.</summary>
    private (JsonObject? Package, string? Problem) Package(string root, IReadOnlySet<string> files, string directory)
    {
        var file = Below(directory, PackageJson.FileName);

        if (!files.Contains(file))
        {
            return (null, null);
        }

        try
        {
            return (PackageJson.Read(ReadOwn(root, file)), null);
        }
        catch (JsonException ex)
        {
            return (null, $"does not read: {ReportText.Clause(ex.Message)}");
        }
        catch (PackageLockException ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// The text of a file of the tree a manager is given: never one reached through a link, which would hand it a file from anywhere.
    /// </summary>
    private string ReadOwn(string root, string file)
    {
        NoLink(root, file);
        return _fileSystem.ReadAllText(At(root, file));
    }

    /// <summary>Refuses <paramref name="file"/> where it, or a directory it is in, is a link.</summary>
    private void NoLink(string root, string file)
    {
        if (Above(file).FirstOrDefault(part => part != "." && _fileSystem.IsLink(At(root, part))) is { } link)
        {
            throw new PackageLockException(
                $"{(link == file ? "is a link" : $"is reached through the link '{link}'")}, and only a file of the tree's own is given to a package manager",
                file);
        }
    }

    /// <summary>The digest of each of <paramref name="files"/>' content, by its place.</summary>
    private SortedDictionary<string, string> Hashes(string root, IEnumerable<string> files)
    {
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            NoLink(root, file);
            hashes[file] = FileContentHash.Of(_fileSystem.ReadAllBytes(At(root, file)));
        }

        return hashes;
    }

    /// <summary>How the packages of <paramref name="project"/> stand, its manager asked once however many projects are its.</summary>
    private async Task<ProjectPackages> AnswerAsync(
        HarnessLayout layout,
        Wanted project,
        Dictionary<string, (string? Version, string? Whole, string? Problem)> versions,
        CancellationToken cancellationToken)
    {
        var manager = project.Manager;
        var inputs = new SortedDictionary<string, string>(project.Inputs, StringComparer.Ordinal)
        {
            ["the command"] = manager.Command,
            ["the system"] = _platform.PlatformKey,
            ["the processor"] = _platform.Processor,
        };

        string? version = null;

        foreach (var (program, arguments) in new[] { (manager.Program, manager.VersionArguments), (manager.RunsOn, PackageManagers.Npm.VersionArguments) })
        {
            if (program is null)
            {
                continue;
            }

            if (!versions.TryGetValue(program, out var said))
            {
                versions[program] = said = await VersionAsync(program, arguments, cancellationToken).ConfigureAwait(false);
            }

            if (said.Problem is { } problem)
            {
                return new(project.Project, manager.Name, PackagesState.Impossible, problem) { ExitCode = HarnessExit.ToolMissing, Version = version };
            }

            version ??= said.Version;
            inputs[$"{program}'s version"] = said.Whole!;
        }

        var key = FileContentHash.OfText(string.Concat(inputs.Select(input => $"{input.Key}\0{input.Value}\0")))[..32];
        var results = Path.Combine(layout.MainCheckoutRoot, HarnessLayout.PackagesDirectoryName, manager.Name);
        var (state, why) = Stands(results, key, project.Project, inputs);

        return new(project.Project, manager.Name, state, why) { Version = version, Key = key, Inputs = inputs, Command = state == PackagesState.Due ? manager.Command : null };
    }

    /// <summary>Whether the install <paramref name="key"/> names is whole and stands, and where it is not, what is so.</summary>
    private (PackagesState State, string Why) Stands(string results, string key, string project, SortedDictionary<string, string> inputs)
    {
        var place = Path.Combine(results, key);

        if (_fileSystem.IsDirectoryOrUnlooked(place))
        {
            if (Result(place) is not { } result)
            {
                return (PackagesState.Due, "an install of them did not come to its end");
            }

            var gone = result.Stands.Where(part => Path.Combine(place, part) is var at && !_fileSystem.IsDirectoryOrRaise(at) && !_fileSystem.IsFileOrRaise(at)).ToList();

            return gone.Count == 0
                ? (PackagesState.Done, "all their install made stands")
                : (PackagesState.Due, $"'{gone[0]}' has gone{(gone.Count > 1 ? $", and {gone.Count - 1} more" : string.Empty)}");
        }

        // What changed is told against the nearest earlier install of the same project: the one fewest of whose inputs are other now.
        var nearest = (_fileSystem.IsDirectoryOrUnlooked(results) ? _fileSystem.EnumerateDirectories(results) : [])
            .Select(Result)
            .OfType<PackageResult>()
            .Where(result => result.Project == project)
            .Select(result => inputs.Keys.Union(result.Inputs.Keys, StringComparer.Ordinal)
                .Where(name => inputs.GetValueOrDefault(name) != result.Inputs.GetValueOrDefault(name))
                .Order(StringComparer.Ordinal)
                .ToList())
            .MinBy(changed => changed.Count);

        return (PackagesState.Due, nearest is null ? "they were never installed here" : $"{ReportText.Listed(nearest, "and")} changed since they were installed");
    }

    /// <summary>What an install wrote of itself as it ended; null where it wrote none that reads, so it is not known whole.</summary>
    private PackageResult? Result(string place)
    {
        var file = Path.Combine(place, ResultFileName);

        if (!_fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        try
        {
            return PackageResult.Read(_fileSystem.ReadAllText(file));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The version of <paramref name="program"/> on this machine, and all it said, or why it is not known. It is started in its own
    /// directory, so nothing a tree holds - a <c>packageManager</c>, a <c>yarnPath</c>, a <c>global.json</c> - has a say in what runs.
    /// </summary>
    private async Task<(string? Version, string? Whole, string? Problem)> VersionAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var (found, missing) = await _programs.FindAsync(program, said => _output.Warn(CommandName, said), cancellationToken).ConfigureAwait(false);

        if (found is null)
        {
            return (null, null, missing);
        }

        var result = await _processRunner
            .RunAsync(
                new ProcessRequest
                {
                    FileName = found.File,
                    Arguments = [.. found.Leading, .. arguments],
                    WorkingDirectory = Path.GetDirectoryName(found.File),
                    Environment = PackageManagers.AskedWith,
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return (null, null, HostProbes.Failure($"'{program}' did not say its version", result));
        }

        var whole = result.StandardOutput.ReplaceLineEndings("\n").Trim();

        // 'dotnet --list-sdks' says one a line, its place after it, the newest last; the others say theirs alone.
        var version = whole.Split('\n')[^1].Split(' ')[0];

        return version.Length > 0 ? (version, whole, null) : (null, null, $"'{program}' said no version");
    }

    private static ProjectPackages Refused(string project, PackageManager manager, string why)
        => new(project, manager.Name, PackagesState.Impossible, why) { ExitCode = HarnessExit.Refused };

    /// <summary>Whether <paramref name="package"/> names <paramref name="manager"/> as the one it is installed with.</summary>
    private static bool Names(JsonObject package, PackageManager manager) => PackageJson.ManagerOf(package)?.Split('@')[0] == manager.Name;

    /// <summary>The lock of <paramref name="manager"/> among those beside each other, the one it reads first.</summary>
    private static string Lock(PackageManager manager, IEnumerable<string> beside, string directory)
        => manager.Locks.Select(name => Below(directory, name)).First(file => beside.Contains(file, StringComparer.Ordinal));

    private static string At(string root, string file) => Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));

    private static string NameOf(string file) => file[(file.LastIndexOf('/') + 1)..];

    private static string DirectoryOf(string file) => file.LastIndexOf('/') is var at and > 0 ? file[..at] : ".";

    private static string Below(string directory, string name) => directory == "." ? name : $"{directory}/{name}";

    private static int Depth(string directory) => directory == "." ? 0 : directory.Split('/').Length;

    /// <summary><paramref name="directory"/>, and each directory above it up to the tree's root.</summary>
    private static IEnumerable<string> Above(string directory)
    {
        for (; directory != "."; directory = DirectoryOf(directory))
        {
            yield return directory;
        }

        yield return ".";
    }
}

/// <summary>What an install of a project's packages says of itself, written as the last of it.</summary>
/// <param name="Project">The project it was made for.</param>
/// <param name="Inputs">All it went by: each file's digest by its place, and each other thing by its name.</param>
/// <param name="Stands">What it made and must stand, from its own directory, or whole where it stands elsewhere.</param>
internal sealed record PackageResult(string Project, IReadOnlyDictionary<string, string> Inputs, IReadOnlyList<string> Stands)
{
    /// <summary>Reads <paramref name="text"/>.</summary>
    /// <param name="text">The file's text.</param>
    /// <exception cref="JsonException">It is none.</exception>
    public static PackageResult Read(string text)
        => JsonDepth.ParseNode(text) is JsonObject written
            && written["project"] is JsonValue project && project.TryGetValue<string>(out var name)
            && written["inputs"] is JsonObject inputs && inputs.All(input => input.Value is JsonValue value && value.TryGetValue<string>(out _))
            && written["stands"] is JsonArray stands && stands.All(part => part is JsonValue value && value.TryGetValue<string>(out _))
                ? new(name, inputs.ToDictionary(input => input.Key, input => input.Value!.GetValue<string>(), StringComparer.Ordinal), [.. stands.Select(part => part!.GetValue<string>())])
                : throw new JsonException("it is no record of an install");
}
