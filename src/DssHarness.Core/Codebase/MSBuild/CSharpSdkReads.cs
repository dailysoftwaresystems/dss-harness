using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Codebase.MSBuild;

/// <summary>
/// What the .NET SDK reads beside the files an evaluation imports to choose the SDK a build runs under and the workloads its
/// evaluation imports - the one owner of that list, each read keyed as it stands (<see cref="Key"/>), so an SDK, a workload
/// manifest, a workload set, an install state or a pack coming or going lists a project again though nothing of the tree
/// moved. Read of the SDK's own sources: the host's search for an SDK (global.json's <c>sdk.paths</c>); and the workload
/// resolver every SDK project's evaluation runs (<c>Microsoft.NET.Sdk.ImportWorkloads.props</c>) - its
/// <c>WorkloadSdkResolver</c> and <c>CachingWorkloadResolver</c>, the manifest reader's
/// <c>SdkDirectoryWorkloadManifestProvider</c>, <c>WorkloadResolver</c> and <c>WorkloadInstallType</c>, and the common
/// <c>WorkloadFileBasedInstall</c>, <c>CliFolderPathCalculatorCore</c> and <c>EnvironmentVariableNames</c>; and the variables
/// that choose the SDK's folders - the MSBuild SDK resolver's (<c>MSBuildSdkResolver</c>, its <c>EnvironmentProvider</c>) and
/// those the CLI passes on to MSBuild (<c>MSBuildForwardingAppWithoutLogging</c>).
/// </summary>
internal static class CSharpSdkReads
{
    /// <summary>What the props file NuGet's restore writes beside a project's assets for its build to import ends in, after the project file's name.</summary>
    public const string PropsEnding = ".nuget.g.props";

    /// <summary>What the targets file NuGet's restore writes beside a project's assets for its build to import ends in, after the project file's name.</summary>
    public const string TargetsEnding = ".nuget.g.targets";

    /// <summary>The variable naming more roots of workload manifests, before the SDK's own, split at the path separator.</summary>
    public const string ManifestRoots = "DOTNETSDK_WORKLOAD_MANIFEST_ROOTS";

    /// <summary>The variable that, set, leaves the SDK's own roots of workload manifests out.</summary>
    public const string IgnoreDefaultRoots = "DOTNETSDK_WORKLOAD_MANIFEST_IGNORE_DEFAULT_ROOTS";

    /// <summary>The variable naming more roots of workload packs, before the SDK's own, split at the path separator.</summary>
    public const string PackRoots = "DOTNETSDK_WORKLOAD_PACK_ROOTS";

    /// <summary>The variable naming the folder the user's own <c>.dotnet</c> folder is in, before the user's home.</summary>
    public const string CliHome = Processes.DotnetHome.Variable;

    /// <summary>The variable naming the dotnet root the MSBuild SDK resolver resolves the SDK under, in place of the running one's.</summary>
    private const string ResolverRoot = "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR";

    /// <summary>The variable naming the folder the MSBuild SDK resolver takes the SDKs' props and targets from.</summary>
    private const string ResolverSdks = "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR";

    /// <summary>The variable naming the folder MSBuild takes the SDKs' props and targets from.</summary>
    internal const string SdksPath = "MSBuildSDKsPath";

    /// <summary>The variable naming the folder MSBuild takes its own props and targets from.</summary>
    private const string ExtensionsPath = "MSBuildExtensionsPath";

    /// <summary>
    /// The environment variables that choose what the SDK reads, each keyed by its value. The workload resolver's: the roots
    /// of manifests and of packs, whether it runs at all (<c>MSBuildEnableWorkloadResolver</c>), the user's own folder a
    /// user-local install keeps its manifests, packs and install state in, and the machine's folder an MSI install keeps its
    /// install state in. The MSBuild SDK resolver's: the dotnet root it resolves the SDK under
    /// (<c>DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR</c>, its <c>EnvironmentProvider.GetDotnetExeDirectory</c>), the folder it
    /// takes the SDKs' props and targets from and the SDK version it reports (<c>DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR</c>,
    /// <c>_SDKS_VER</c>). The CLI's, which it passes on to MSBuild in place of its own folders where set
    /// (<c>MSBuildSDKsPath</c>, <c>MSBuildExtensionsPath</c>).
    /// </summary>
    public static IReadOnlyList<string> Variables { get; } =
    [
        ManifestRoots, IgnoreDefaultRoots, PackRoots, "MSBuildEnableWorkloadResolver", CliHome, "USERPROFILE", "HOME", "ProgramData",
        ResolverRoot, ResolverSdks, "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER", SdksPath, ExtensionsPath,
    ];

    /// <summary>
    /// Appends to <paramref name="key"/> what the SDK reads as it stands, a line a read: each of <see cref="Variables"/> by
    /// its value; the SDKs of the dotnet root <paramref name="dotnet"/> and of each folder of <paramref name="searched"/>
    /// (<c>sdk/*</c>); the workload install's markers of each band (<c>metadata/workloads/&lt;band&gt;/userlocal</c>,
    /// <c>.../installertype/msi</c>); each install state (<c>&lt;architecture&gt;/&lt;band&gt;/InstallState/default.json</c>,
    /// by its content) below the dotnet root, the user's own folder where a band is user-local, and the machine's where one
    /// is an MSI install; below each root of manifests, each band, each manifest and its versions, and each manifest file
    /// (<c>WorkloadManifest.json</c>, by its content), each workload set's files by their content; below each root of packs,
    /// each pack and its versions. Every folder by its listing and each marker by what is there, through
    /// <paramref name="probe"/> (<see cref="CSharpProbes.State"/>), each other file by its content, through
    /// <paramref name="content"/>, each looked at once a sync by its owner. Why one read cannot be told -
    /// a folder that cannot be listed, a file that cannot be read, a user's folder or the machine's no variable names -
    /// where one cannot, the rest not read; else null. A step a read.
    /// </summary>
    /// <param name="key">The listing's key, appended to.</param>
    /// <param name="dotnet">The dotnet root the build tool told with the listing (the dotnet root the graph's listing of a project's item types tells).</param>
    /// <param name="searched">The folders global.json names to look for an SDK in (<see cref="Searched"/>).</param>
    /// <param name="variables">The build tool's environment (the environment the graph's run of the build tool gives it).</param>
    /// <param name="probe">What is at a path, as the listing's owner tells it once a sync: null where it cannot be told, and why.</param>
    /// <param name="content">The id of a file's content, as the listing's owner tells it once a sync: null where it is not there; why where it cannot be read.</param>
    public static string? Key(
        StringBuilder key,
        string dotnet,
        IReadOnlyList<string> searched,
        IReadOnlyDictionary<string, string> variables,
        Func<string, (string? State, string? Unread)> probe,
        Func<string, (string? Id, string? Unread)> content)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(searched);
        ArgumentNullException.ThrowIfNull(variables);

        foreach (var name in Variables)
        {
            Work.Step();
            key.Append("sdk-variable\0").Append(name).Append('\0').Append(CSharpFunctions.ValueOf(name, variables)).Append('\n');
        }

        var walk = new Walk(key, probe, content);

        foreach (var folder in searched.Prepend(dotnet))
        {
            walk.Entries(Path.Combine(folder, "sdk"));
        }

        // The install's markers, by band: a user-local install keeps its manifests, packs and install state in the user's
        // own folder; an MSI install its install state in the machine's.
        var installed = Path.Combine(dotnet, "metadata", "workloads");
        var bands = walk.Folders(installed).ToList();
        var (userLocal, msi) = (false, false);

        foreach (var band in bands)
        {
            userLocal |= walk.File(Path.Combine(installed, band, "userlocal"));
            msi |= walk.File(Path.Combine(installed, band, "installertype", "msi"));
        }

        // The user's own folder (DOTNET_CLI_HOME, else the user's home, each with .dotnet) and the machine's (an MSI install's,
        // Windows' ProgramData, /usr/share elsewhere), each read only where an install keeps its own there.
        var user = !userLocal ? null : UserRoot(name => Value(variables, name));
        var common = !msi ? null : !OperatingSystem.IsWindows() ? "/usr/share" : Value(variables, "ProgramData") is { Length: > 0 } data ? data : null;

        if (walk.Why is null && userLocal && user is null)
        {
            return $"a workload install of its SDK is the user's own, whose folder no variable of the build tool's environment names ({CliHome}, {HomeName})";
        }

        if (walk.Why is null && msi && common is null)
        {
            return "a workload install of its SDK is an MSI install, whose folder of the machine's no variable of the build tool's environment names (ProgramData)";
        }

        string[] roots = user is null ? [dotnet] : [dotnet, user];

        foreach (var states in roots.Select(root => Path.Combine(root, "metadata", "workloads")).Concat(common is null ? [] : [Path.Combine(common, "dotnet", "workloads")]))
        {
            // The dotnet root's folder of markers holds its install states too: its listing read once.
            foreach (var architecture in states == installed ? bands : walk.Folders(states))
            {
                foreach (var band in walk.Folders(Path.Combine(states, architecture)))
                {
                    walk.Content(Path.Combine(states, architecture, band, "InstallState", "default.json"));
                }
            }
        }

        var manifests = Split(Value(variables, ManifestRoots)).Concat(Value(variables, IgnoreDefaultRoots) is null ? roots.Select(root => Path.Combine(root, "sdk-manifests")) : []);

        foreach (var root in manifests)
        {
            walk.Manifests(root);
        }

        foreach (var root in Split(Value(variables, PackRoots)).Concat(roots))
        {
            foreach (var pack in walk.Folders(Path.Combine(root, "packs")))
            {
                walk.Entries(Path.Combine(root, "packs", pack));
            }
        }

        return walk.Why;
    }

    /// <summary>The variable naming the user's home.</summary>
    private static string HomeName => OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME";

    /// <summary>The folder a user-local install keeps its workloads in: <c>.dotnet</c> of <see cref="CliHome"/>'s, else of the user's home; null where no variable names either.</summary>
    private static string? UserRoot(Func<string, string?> variable)
        => (variable(CliHome) is { Length: > 0 } cli ? cli : variable(HomeName)) is { Length: > 0 } home ? Path.Combine(home, ".dotnet") : null;

    /// <summary>The dotnet root of the <c>dotnet</c> at <paramref name="program"/>: its folder, its links followed; null where it is in none.</summary>
    /// <param name="fileSystem">What tells where a link leads.</param>
    /// <param name="program">The program, whole.</param>
    public static string? RootOf(IFileSystem fileSystem, string program)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return Path.GetDirectoryName(fileSystem.ResolveLinks(program));
    }

    /// <summary>
    /// Each file of the toolset's own an evaluation can import - a <c>.props</c>, a <c>.targets</c> or a <c>.tasks</c> - of
    /// every SDK, workload manifest and pack installed below a dotnet root, and in each folder a variable names for them
    /// (<see cref="Variables"/>): more than one build takes, as which it takes is not worked out. Or why they cannot all
    /// be told: the first root, the running <c>dotnet</c>'s, holds no SDK, as beside a script that starts another, or a folder
    /// among them is a link, which no listing goes into.
    /// </summary>
    /// <param name="fileSystem">What lists the folders.</param>
    /// <param name="roots">The dotnet roots, the running <c>dotnet</c>'s first, then those its global.json names (<see cref="Searched"/>).</param>
    /// <param name="variable">The value the environment gives a variable.</param>
    public static (IReadOnlyList<string>? Files, string? Why) Imported(IFileSystem fileSystem, IReadOnlyList<string> roots, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(variable);

        if (!fileSystem.IsDirectoryOrUnlooked(Path.Combine(roots[0], "sdk")))
        {
            return (null, $"no SDK is installed in '{roots[0]}', where its 'dotnet' is");
        }

        var folders = Installed(roots, variable)
            .Concat(new[] { ResolverSdks, SdksPath, ExtensionsPath }.Select(variable).OfType<string>().Where(folder => folder.Length > 0))
            .Where(fileSystem.IsDirectoryOrUnlooked)
            .Select(fileSystem.ResolveLinks)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return folders.SelectMany(fileSystem.EnumerateDirectoryLinks).FirstOrDefault() is { } link
            ? (null, Linked(link))
            : ([.. folders.SelectMany(folder => fileSystem.EnumerateFiles(folder, recursive: true)).Where(IsImported).Distinct(StringComparer.Ordinal)], null);
    }

    /// <summary>
    /// The folders the files .NET ships to an evaluation are in, for the SDK in the folder <paramref name="sdk"/>: that folder, and those of the SDKs, the workload manifests and the packs of its dotnet root, of the user's own
    /// workloads and of each folder a variable names for them. A workload's pack is no project's own file: an evaluation imports what each installed one gives every project, whatever the project is for.
    /// </summary>
    /// <param name="sdk">The SDK's folder, <c>sdk/&lt;version&gt;</c> of its dotnet root; one that lies otherwise tells of no root.</param>
    /// <param name="variable">The value the environment gives a variable.</param>
    public static IReadOnlyList<string> Shipped(string sdk, Func<string, string?> variable)
    {
        ArgumentException.ThrowIfNullOrEmpty(sdk);
        ArgumentNullException.ThrowIfNull(variable);

        var sdks = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(sdk));
        return [sdk, .. Installed(Path.GetFileName(sdks) == "sdk" && Path.GetDirectoryName(sdks) is { } root ? [root] : [], variable)];
    }

    /// <summary>The folders the SDKs, workload manifests and packs of <paramref name="roots"/> are in, of the user's own workloads, and those a variable names for them; whether each is there is not looked at.</summary>
    private static IEnumerable<string> Installed(IReadOnlyList<string> roots, Func<string, string?> variable)
        => roots.Append(variable(ResolverRoot)).Append(UserRoot(variable)).Where(root => !string.IsNullOrEmpty(root))
            .SelectMany(root => new[] { "sdk", "sdk-manifests", "packs" }.Select(folder => Path.Combine(root!, folder)))
            .Concat(Split(variable(ManifestRoots)))
            .Concat(Split(variable(PackRoots)).Select(root => Path.Combine(root, "packs")));

    /// <summary>Whether a file of the toolset's, or of a package, is one an evaluation can import, by its name: the kinds those are written as.</summary>
    /// <param name="file">The file.</param>
    public static bool IsImported(string file) => Path.GetExtension(file) is ".props" or ".targets" or ".tasks";

    /// <summary>Why what is below a folder cannot all be told where <paramref name="link"/> is in it.</summary>
    /// <param name="link">The link, whole.</param>
    public static string Linked(string link) => $"'{link}' is a link, so what is in the folder it leads to is not told";

    /// <summary>
    /// The folders the global.json at <paramref name="file"/> names for the host to look for an SDK in (its <c>sdk.paths</c>,
    /// .NET 10): each from the file's own folder, <c>$host$</c> the dotnet root of the <c>dotnet</c> the build tool is run
    /// as (<paramref name="host"/>); none where it names none. Or why they cannot be told: the file does not read as JSON, or
    /// names <c>$host$</c> where <paramref name="host"/> tells none, or names a folder that is no path the platform takes - a
    /// null character in it among them -, named as the file names it.
    /// </summary>
    /// <param name="file">The global.json, whole.</param>
    /// <param name="text">Its text.</param>
    /// <param name="host">The dotnet root the build tool is run from, asked where it is named: null where it cannot be told, and why.</param>
    public static (IReadOnlyList<string>? Folders, string? Why) Searched(string file, string text, Func<(string? Root, string? Why)> host)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(host);

        try
        {
            var document = Json.JsonDepth.ParseDocument(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

            if (document.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("sdk", out var sdk) || sdk.ValueKind != JsonValueKind.Object || !sdk.TryGetProperty("paths", out var paths) || paths.ValueKind != JsonValueKind.Array)
            {
                return ([], null);
            }

            var folders = new List<string>();

            foreach (var path in paths.EnumerateArray())
            {
                Work.Step();

                if (path.ValueKind != JsonValueKind.String || path.GetString() is not { Length: > 0 } named)
                {
                    continue;
                }

                if (named != "$host$")
                {
                    try
                    {
                        folders.Add(Path.GetFullPath(named, Path.GetDirectoryName(file)!));
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        return (null, $"its global.json '{file}' names '{named.Replace("\0", "\\0", StringComparison.Ordinal)}' to look for an SDK in, which is no path: {ex.Message.TrimEnd('.')}");
                    }

                    continue;
                }

                var (at, why) = host();

                if (at is null)
                {
                    return (null, $"its global.json '{file}' names the dotnet root the build tool is run from ($host$), which cannot be told now: {why}");
                }

                folders.Add(at);
            }

            return (folders, null);
        }
        catch (JsonException ex)
        {
            return (null, $"its global.json '{file}' does not read as JSON: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>The value of the variable <paramref name="name"/> the build tool's environment <paramref name="variables"/> gives it, as the SDK and its restore read it - its spelling alone where the system tells spellings apart (<see cref="EnvironmentVariables.NamesOn(PlatformId)"/>); null where none is set.</summary>
    internal static string? Value(IReadOnlyDictionary<string, string> variables, string name)
    {
        if (!variables.TryGetValue(name, out var lines))
        {
            return null;
        }

        var names = EnvironmentVariables.NamesOn(new HostPlatform().Current);

        foreach (var line in lines.Split('\0'))
        {
            Work.Step();

            if (line.Length > name.Length && line[name.Length] == '=' && line.StartsWith(name, names))
            {
                return line[(name.Length + 1)..];
            }
        }

        return null;
    }

    /// <summary>The folders a variable's value names, split at the path separator, empty ones left out.</summary>
    private static string[] Split(string? value) => value is { Length: > 0 } ? value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>
    /// The walk of what the SDK reads, each read a line of the key, until one cannot be told (<see cref="Why"/>), after which
    /// nothing more is read.
    /// </summary>
    private sealed class Walk(StringBuilder key, Func<string, (string? State, string? Unread)> probe, Func<string, (string? Id, string? Unread)> content)
    {
        /// <summary>Why a read cannot be told; null while each can.</summary>
        public string? Why { get; private set; }

        /// <summary>The name of each file and folder in <paramref name="folder"/> - a folder's with a <c>/</c> at its end - keyed by its listing; none where it is not there.</summary>
        public IReadOnlyList<string> Entries(string folder)
        {
            if (Why is not null)
            {
                return [];
            }

            Work.Step();
            var (state, unread) = probe(Path.Combine(folder, "*"));

            if (state is null)
            {
                Why = $"the SDK's folder '{folder}' cannot be listed now: {unread}";
                return [];
            }

            key.Append("sdk\0").Append(folder).Append('\0').Append(state).Append('\n');
            return state.StartsWith(CSharpProbes.Listed, StringComparison.Ordinal) ? state[CSharpProbes.Listed.Length..].Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        }

        /// <summary>The name of each folder in <paramref name="folder"/>, keyed by its listing (<see cref="Entries"/>).</summary>
        public IEnumerable<string> Folders(string folder) => Entries(folder).Where(name => name.EndsWith('/')).Select(name => name[..^1]);

        /// <summary>Whether a file is at <paramref name="path"/>, keyed by what is there.</summary>
        public bool File(string path)
        {
            if (Why is not null)
            {
                return false;
            }

            Work.Step();
            var (state, unread) = probe(path);

            if (state is null)
            {
                Why = $"the SDK's file '{path}' cannot be looked at now: {unread}";
                return false;
            }

            key.Append("sdk\0").Append(path).Append('\0').Append(state).Append('\n');
            return state == CSharpProbes.FileState;
        }

        /// <summary>Keys the file at <paramref name="path"/> by its content's id, or that it is not there.</summary>
        public void Content(string path)
        {
            if (Why is not null)
            {
                return;
            }

            Work.Step();
            var (id, unread) = content(path);

            if (unread is not null)
            {
                Why = $"the SDK's file '{path}' cannot be read now: {unread}";
                return;
            }

            key.Append("sdk-file\0").Append(path).Append('\0').Append(id ?? "absent").Append('\n');
        }

        /// <summary>
        /// Keys the workload manifests below the root <paramref name="root"/>: each band's folder, each manifest's and its
        /// versions', each manifest file by its content - one of a manifest's own folder and one of each of its versions'
        /// (the resolver takes the highest version that holds one) - and each workload set's files by their content.
        /// </summary>
        public void Manifests(string root)
        {
            foreach (var band in Folders(root))
            {
                foreach (var manifest in Folders(Path.Combine(root, band)))
                {
                    var folder = Path.Combine(root, band, manifest);

                    if (string.Equals(manifest, "workloadsets", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var set in Folders(folder))
                        {
                            foreach (var file in Entries(Path.Combine(folder, set)).Where(name => !name.EndsWith('/')))
                            {
                                Content(Path.Combine(folder, set, file));
                            }
                        }

                        continue;
                    }

                    Content(Path.Combine(folder, "WorkloadManifest.json"));

                    foreach (var version in Folders(folder))
                    {
                        Content(Path.Combine(folder, version, "WorkloadManifest.json"));
                    }
                }
            }
        }
    }
}
