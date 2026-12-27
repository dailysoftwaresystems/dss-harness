using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The C# entry of the resolver's preparation (<see cref="ResolverPreparation"/>), and the one owner of whether a C# project is
/// restored (<see cref="IsRestored"/>) and restored as it stands (<see cref="IsCurrent"/>): a project is ready once the assets
/// file its build names (<c>ProjectAssetsFile</c>, wherever its build puts it - beside the project, or under an artifacts
/// folder) is there and its restore's own no-op check holds, as its build tool says (<see cref="CSharpProjects.ReadyAsync"/>),
/// and is prepared by the build's own restore of that project, from the
/// repository's own sources where it names them - the nearest NuGet configuration of the repository's, at the project's
/// folder or above it below the tree's root, alone (<c>RestoreConfigFile</c>) - and from the folder its restore keeps the
/// machine's packages in alone, offline, where it names none (<c>RestoreSources</c>, <see cref="PackagesOf"/>), so no feed
/// the repository does not name is asked; its build tool reading no response file itself and given what they give a restore
/// (<see cref="PrepareAsync"/>).
/// </summary>
/// <param name="fileSystem">Reads whether a NuGet configuration is there.</param>
/// <param name="asker">Asks the build tool whether a project is restored as it stands (<see cref="CSharpProjects.ReadyAsync"/>), and where its restore keeps its packages.</param>
/// <param name="packages">The folder a restore takes the machine's packages from where the repository names no configuration; where its restore keeps them, as the dependency graph of its restore names it, where none is given.</param>
public sealed class CSharpPreparation(IFileSystem fileSystem, CSharpProjects asker, string? packages = null) : IResolverPreparationEntry
{
    /// <inheritdoc/>
    public string Language => CSharpExtractor.Name;

    /// <summary>
    /// What shows a C# project is ready (<see cref="IsReadyAsync"/>), as help says it: C#'s registration names it
    /// (<see cref="CodeGraphResolvers.ReadyWhenOfThisBuild"/>), the one place a language's readiness is said.
    /// </summary>
    public const string Ready = "the assets file its build names (ProjectAssetsFile) is there and its restore's own no-op check holds: the "
        + "dependency graph that restore wrote beside it is the one the project's build gives now, where each takes its packages "
        + "from aside (the configuration files read, the sources, the fallback folders and the packages folder), the props and "
        + "targets files it writes there for the build are there, the restore's cache names the project and says it succeeded, "
        + "and each package file it expects is there";

    /// <summary>
    /// The fields of each project's restore metadata in the dependency graph a restore writes (<see cref="GraphEnding"/>) that say
    /// where its packages come from and are kept - the configuration files it read, its sources, its fallback folders and its
    /// packages folder - which the graph's own restore decides by its arguments (<see cref="PrepareAsync"/>: the repository's
    /// configuration alone, or the machine's package folder alone) and a build's own restore by every configuration it reads.
    /// Whether a restore holds is weighed without them (<see cref="IsCurrent"/>), so a project restored by either holds as it
    /// stands, never restored again for where the other took its packages from.
    /// </summary>
    public static readonly IReadOnlyList<string> SourceFields = ["configFilePaths", "sources", "fallbackFolders", "packagesPath"];

    /// <summary>The file NuGet's restore keeps beside a project's assets of whether its restore holds: its no-op cache.</summary>
    public const string NoOpCache = "project.nuget.cache";

    /// <summary>What the file NuGet's restore writes beside a project's assets of the inputs it restored from - its dependency graph, which its no-op check weighs - ends in, after the project file's name.</summary>
    public const string GraphEnding = ".nuget.dgspec.json";

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string> Environment => CSharpProjects.Settings;

    /// <inheritdoc/>
    public Task<bool> IsReadyAsync(string project, CancellationToken cancellationToken = default) => asker.ReadyAsync(project, cancellationToken);

    /// <inheritdoc/>
    public Task ReadyingAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken = default) => asker.ReadyingAsync(projects, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// The content of the project file and, where its build named its assets file as its readiness was last asked
    /// (<see cref="CSharpProjects.AssetsOf"/>), of that file and of each file a restore writes beside it that its readiness
    /// weighs (<see cref="Written"/>: the props and targets files for the build, the restore's cache and the dependency graph
    /// it wrote), each said none where it is not there and why where it cannot be read now (<see cref="StoodAsync"/>), and whether each package file the cache expects is there
    /// (<see cref="Expected"/>) - what its readiness weighs (<see cref="IsCurrent"/>), read from the one list of it: another
    /// process's restore of the project, for its own project file, moves them, as a packages folder cleared since takes the
    /// package files away. Linear in those files.
    /// </remarks>
    public async Task<string> StandingAsync(string project, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);

        var files = new List<string> { project };
        RestoreWritten? written = null;

        if (asker.AssetsOf(project) is { } assets)
        {
            written = Written(project, assets);
            files.AddRange(Outputs(project, assets));
        }

        var stood = new List<string>();

        foreach (var file in files)
        {
            stood.Add(file + "\0" + await StoodAsync(file, cancellationToken).ConfigureAwait(false));
        }

        if (written is not null && Read(fileSystem, written.Cache) is JsonObject cache && Expected(cache) is { } expected)
        {
            foreach (var file in expected)
            {
                stood.Add(file + "\0" + (fileSystem.FileExists(file) ? "there" : "none"));
            }
        }

        return string.Join('\n', stood);
    }

    /// <summary>
    /// What the readiness of a project stands on of the file at <paramref name="file"/>: its content, none where it is not
    /// there, or why it cannot be read now - a file another process holds among them, which leaves its project for its ask
    /// to say in doubt, never failing the resolver. One unread is made unique, never equal to another, as
    /// <c>AgentIsolation.Holding</c>'s is: whether the file moved cannot be told, so the project is asked again rather than
    /// taken as unchanged while the file stays held - a hold's message is the same at every ask.
    /// </summary>
    private async Task<string> StoodAsync(string file, CancellationToken cancellationToken)
    {
        try
        {
            return await FileContentHash.OfFileAsync(fileSystem, file, cancellationToken).ConfigureAwait(false) ?? "none";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"unread\0{Guid.NewGuid():N}\0{ex.Message}";
        }
    }

    /// <summary>
    /// What a restore of <paramref name="project"/> writes whose content its readiness weighs: <paramref name="assets"/> and each
    /// file it writes beside them (<see cref="Written"/>), in that order, an app's under each name an SDK gives its project (<see cref="CSharpApps.NamesOf"/>) - the one list both what its readiness stands on
    /// (<see cref="StandingAsync"/>) and the C# bind's hold of what its judgement read of a restore against disk
    /// (<c>CSharpResolver.RestoreMoved</c>) read.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="assets">The assets file its build names.</param>
    internal static IReadOnlyList<string> Outputs(string project, string assets)
        => [assets, .. CSharpApps.NamesOf(project).SelectMany(named => Written(named, assets).Files).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// What a restore of <paramref name="project"/> writes beside <paramref name="assets"/> that the project's readiness weighs
    /// (<see cref="IsCurrent"/>) - the one list of them, which what its readiness stands on reads too (<see cref="StandingAsync"/>):
    /// the props and targets files it writes for the build to import (<see cref="CSharpSdkReads.PropsEnding"/>,
    /// <see cref="CSharpSdkReads.TargetsEnding"/>), its cache (<see cref="NoOpCache"/>) and the dependency graph it restored
    /// from (<see cref="GraphEnding"/>).
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="assets">The assets file its build names.</param>
    private static RestoreWritten Written(string project, string assets)
    {
        var folder = Path.GetDirectoryName(assets)!;
        var name = Path.GetFileName(project);
        return new(Path.Combine(folder, name + CSharpSdkReads.PropsEnding), Path.Combine(folder, name + CSharpSdkReads.TargetsEnding), Path.Combine(folder, NoOpCache), Path.Combine(folder, name + GraphEnding));
    }

    /// <summary>
    /// Each package file the restore's <paramref name="cache"/> expects (<c>expectedPackageFiles</c>), in its order, a step each;
    /// null where it holds no list of them, or an entry of it that is no path: a cache no restore wrote.
    /// </summary>
    /// <param name="cache">The restore's cache, read.</param>
    private static List<string>? Expected(JsonObject cache)
    {
        if (cache["expectedPackageFiles"] is not JsonArray listed)
        {
            return null;
        }

        var expected = new List<string>(listed.Count);

        foreach (var file in listed)
        {
            Work.Step();

            if (file is not JsonValue one || !one.TryGetValue<string>(out var at))
            {
                return null;
            }

            expected.Add(at);
        }

        return expected;
    }

    /// <summary>What a restore of a project writes beside its assets that its readiness weighs (<see cref="Written"/>).</summary>
    /// <param name="Props">The props file it writes for the build to import.</param>
    /// <param name="Targets">The targets file it writes for the build to import.</param>
    /// <param name="Cache">Its no-op cache.</param>
    /// <param name="Graph">The dependency graph it restored from.</param>
    private sealed record RestoreWritten(string Props, string Targets, string Cache, string Graph)
    {
        /// <summary>Each of them, in that order.</summary>
        public IReadOnlyList<string> Files => [Props, Targets, Cache, Graph];
    }

    /// <summary>Whether a C# project whose build names <paramref name="assets"/> as its assets file is restored: that file is there.</summary>
    /// <param name="fileSystem">Reads whether the file is there.</param>
    /// <param name="assets">The assets file its build names; null where it names none.</param>
    public static bool IsRestored(IFileSystem fileSystem, string? assets)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return assets is { Length: > 0 } && fileSystem.FileExists(assets);
    }

    /// <summary>
    /// Whether the restore that wrote <paramref name="assets"/> restored <paramref name="project"/> as it stands now, as the
    /// restore's own no-op check says it but for where its packages come from - so a project whose package references or
    /// frameworks moved since is prepared again, never bound against what an older restore resolved: the dependency graph that
    /// restore wrote beside the assets (<see cref="GraphEnding"/>), which is what NuGet hashes for that check, is the one at
    /// <paramref name="graph"/>, which the project's build gave now - but where each takes its packages from
    /// (<see cref="SourceFields"/>), which are not compared: a restore of the graph's and a build's own read different ones by
    /// design, and a source moves what a restore resolves only of a floating version, or of a range whose least version no
    /// source holds, which a build's own restore - whose no-op check weighs its sources - resolves again, and what it writes
    /// is read again by the project's record, which holds its assets by their content; the props and targets files the restore writes there for the build to import
    /// (<see cref="CSharpSdkReads.PropsEnding"/>, <see cref="CSharpSdkReads.TargetsEnding"/>) are there, as NuGet's own check of its output asks
    /// (<c>NoOpRestoreUtilities.VerifyRestoreOutput</c>); the restore's cache (<see cref="NoOpCache"/>) names the project and says
    /// it succeeded; and each package file the cache expects is there.
    /// </summary>
    /// <param name="fileSystem">Reads the restore's files and whether each package file is there.</param>
    /// <param name="project">The project file's full path.</param>
    /// <param name="assets">The assets file its build names, which is there.</param>
    /// <param name="graph">The dependency graph of its restore the project's build gives now; null where it gives none.</param>
    internal static bool IsCurrent(IFileSystem fileSystem, string project, string assets, JsonNode? graph)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentException.ThrowIfNullOrEmpty(assets);

        var written = Written(project, assets);

        if (!fileSystem.FileExists(written.Props)
            || !fileSystem.FileExists(written.Targets)
            || Read(fileSystem, written.Cache) is not JsonObject cache
            || cache["success"] is not JsonValue success || success.GetValueKind() != JsonValueKind.True
            || cache["projectFilePath"] is not JsonValue named || !named.TryGetValue<string>(out var path)
            || !string.Equals(Path.GetFullPath(path), Path.GetFullPath(project), PathCase.ComparisonOf(PathCase.Nearest(fileSystem, project)))
            || Expected(cache) is not { } expected
            || !expected.All(fileSystem.FileExists))
        {
            return false;
        }

        return Read(fileSystem, written.Graph) is { } restored && graph is { } now && JsonWalk.Same(Inputs(restored), Inputs(now));
    }

    /// <summary>
    /// <paramref name="graph"/>, a dependency graph a restore writes or the build gives, without where each of its projects takes
    /// its packages from (<see cref="SourceFields"/>), and without which projects the run that wrote it was asked to restore (<c>restore</c>): a restore
    /// writes beside each project's assets that project alone, and the build gives it with every project it refers to, all of them among the graph's projects either way. What a restore must be run again for when it moves.
    /// </summary>
    private static JsonNode Inputs(JsonNode graph)
    {
        if (graph is JsonObject { } whole && whole["projects"] is JsonObject projects)
        {
            whole.Remove("restore");

            foreach (var (_, project) in projects)
            {
                Work.Step();

                if (project is JsonObject { } one && one["restore"] is JsonObject restore)
                {
                    foreach (var field in SourceFields)
                    {
                        restore.Remove(field);
                    }
                }
            }
        }

        return graph;
    }

    /// <summary>The JSON the file at <paramref name="path"/> holds; null where it is not there or holds none.</summary>
    internal static JsonNode? Read(IFileSystem fileSystem, string path)
    {
        if (!fileSystem.IsFileOrUnlooked(path))
        {
            return null;
        }

        try
        {
            using var stream = fileSystem.OpenRead(path);
            return JsonDepth.ParseStream(stream, JsonDepth.LastStands);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The restore is a run of the build tool the graph starts like any other: it reads no response file itself
    /// (<c>-noAutoResponse</c>), so none names a target it runs or a log it writes in the tree, and is given what the
    /// project's response files give a restore, then where its packages come from, as a property of the graph's own and as a
    /// restore's own property, whichever MSBuild restores by (<see cref="MSBuildResponseFiles.Evaluated.Restore"/>) - so what
    /// the files say of it gives way to the graph's choice, as a property typed wins over a response file's. Where the
    /// repository names no configuration, that is the folder its restore keeps its packages in, as the dependency graph its
    /// build gave as its readiness was asked names it (<see cref="CSharpProjects.PackagesOf"/>); where that cannot be told,
    /// no restore is run, and why is said, with the restore as far as it is told.
    /// </remarks>
    public Task<ResolverCommand> PrepareAsync(string project, string root, CancellationToken cancellationToken = default)
    {
        asker.BuildTool?.Moved();
        return Task.FromResult(Prepared(project, root));
    }

    /// <inheritdoc/>
    /// <remarks>Those whose own restores are given the same and run by the same SDK - the <c>global.json</c> nearest each the same file -, as nearly always every project of a repository. A file-based app, whose project no file names, is restored by its own.</remarks>
    public Task<IReadOnlyList<IReadOnlyList<string>>> TogetherAsync(IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);

        return Task.FromResult<IReadOnlyList<IReadOnlyList<string>>>([.. Work.Each(projects)
            .GroupBy(
                project => !CSharpApps.Is(project) && Given(project, root) is { Arguments: { } given } ? string.Join('\0', [SdkFolder(project), .. given]) : $"alone\0{project}",
                StringComparer.Ordinal)
            .Select(part => (IReadOnlyList<string>)[.. part])]);

        // The folder of the global.json that says which SDK a restore started beside the project runs; none where none does.
        string SdkFolder(string project) => UpwardLookups.FoldersFrom(Path.GetDirectoryName(Path.GetFullPath(project))!)
            .FirstOrDefault(folder => fileSystem.IsFileOrUnlooked(Path.Combine(folder, UpwardLookups.GlobalJson))) ?? string.Empty;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// One restore of a project of the graph's own that names them all to NuGet's targets (<c>RestoreGraphProjectInputItems</c>), as those targets
    /// restore a solution, and none of what a solution gives its projects beside: each is evaluated, and written beside, as by its own restore.
    /// </remarks>
    public Task<ResolverTogether> PrepareAllAsync(IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);

        var naming = Path.Combine(GraphToolchain.AskedIn(fileSystem), $"dssharness-restore-{Guid.NewGuid():N}.proj");
        var given = Given(projects[0], root).Arguments ?? throw new InvalidOperationException("the restore of several projects was asked of one whose own cannot be told");

        asker.BuildTool?.Moved();
        fileSystem.WriteAllTextAtomic(naming, Naming(projects), cancellationToken);
        return Task.FromResult(new ResolverTogether(new ResolverCommand.Told(CSharpProjects.Dotnet, Restore(naming, given)), Path.GetDirectoryName(projects[0])!, failed => Said(failed.StandardOutput + "\n" + failed.StandardError, projects, naming), () => fileSystem.DeleteFile(naming)));
    }

    /// <summary>
    /// The errors a restore of several said of each of them alone, by its path as it was asked: each line NuGet begins with the project's path, without the project of the graph's own MSBuild ends
    /// it with. None of one it said none of: an error of an evaluation names the file it is in, whichever projects it kept from being restored.
    /// </summary>
    /// <param name="output">What the restore wrote, on both its streams.</param>
    /// <param name="projects">Each project file's full path.</param>
    /// <param name="naming">The project that named them all.</param>
    private static Dictionary<string, string> Said(string output, IReadOnlyList<string> projects, string naming)
    {
        const string Error = " : error ";
        var asked = projects.ToDictionary(project => project, project => project, PathCase.Comparer);

        return Work.Each(output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(line => line.IndexOf(Error, StringComparison.Ordinal) is > 0 and var at && asked.ContainsKey(line[..at]))
            .GroupBy(line => asked[line[..line.IndexOf(Error, StringComparison.Ordinal)]], line => line.Replace($" [{naming}]", string.Empty, PathCase.ComparisonOf(PathCase.Comparer)), StringComparer.Ordinal)
            .ToDictionary(of => of.Key, of => ResolverChildren.SaidIn(string.Join('\n', of), string.Empty)!, StringComparer.Ordinal);
    }

    /// <summary>
    /// What <paramref name="graph"/>, the dependency graph of the restore of several projects, holds of <paramref name="project"/>'s own: the entry of it and of each
    /// project it refers to, however far, as its build gives them of it alone; null where it holds none of it. A step a reference of those.
    /// </summary>
    /// <param name="graph">The graph.</param>
    /// <param name="project">The project file's full path.</param>
    /// <param name="named">The name of each entry of the graph's projects, as the tree's file system compares paths.</param>
    internal static JsonObject? Of(JsonObject graph, string project, IReadOnlyDictionary<string, string> named)
    {
        if (graph["projects"] is not JsonObject projects || !named.TryGetValue(project, out var own))
        {
            return null;
        }

        var reached = new HashSet<string>(StringComparer.Ordinal) { own };
        var left = new Stack<string>([own]);

        while (left.TryPop(out var at))
        {
            foreach (var reference in ((projects[at]?["restore"] as JsonObject)?["frameworks"] as JsonObject ?? []).SelectMany(framework => framework.Value?["projectReferences"] as JsonObject ?? []))
            {
                Work.Step();

                if (named.TryGetValue(reference.Key, out var to) && reached.Add(to))
                {
                    left.Push(to);
                }
            }
        }

        // In the graph's own order.
        return new JsonObject
        {
            ["format"] = graph["format"] is { } format ? JsonWalk.Copy(format) : null,
            ["projects"] = new JsonObject(projects.Where(one => reached.Contains(one.Key)).Select(one => KeyValuePair.Create(one.Key, one.Value is { } entry ? JsonWalk.Copy(entry) : null))),
        };
    }

    /// <summary>The project that names <paramref name="projects"/> to the restore of NuGet's targets, and does nothing else.</summary>
    /// <param name="projects">Each project file's full path.</param>
    internal static string Naming(IEnumerable<string> projects) => new XElement(
        "Project",
        new XElement("ItemGroup", Work.Each(projects).Select(project => new XElement("RestoreGraphProjectInputItems", new XAttribute("Include", MSBuildArguments.Escaped(project))))),
        new XElement("PropertyGroup", new XElement("NuGetRestoreTargets", new XAttribute("Condition", "'$(NuGetRestoreTargets)' == ''"), "$(MSBuildToolsPath)/NuGet.targets")),
        new XElement("Import", new XAttribute("Project", "$(NuGetRestoreTargets)"))).ToString();

    /// <summary>The restore that prepares <paramref name="project"/> (<see cref="PrepareAsync"/>).</summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="root">The tree's root.</param>
    private ResolverCommand Prepared(string project, string root)
        => Given(project, root) switch
        {
            { Arguments: { } given } => new ResolverCommand.Told(CSharpProjects.Dotnet, Restore(project, given)) { Values = MSBuilds },
            var (_, why) => new ResolverCommand.Untold(CSharpProjects.Dotnet, Restore(project, []), $"the folder its restore keeps its packages in, which it would restore from alone, cannot be told: {why}"),
        };

    /// <summary>
    /// The arguments of a restore of <paramref name="project"/> given <paramref name="given"/>: of what it names alone, the projects those refer to read and none of
    /// their restores written (<c>RestoreRecursive</c>), so one that holds is left as it is; each that needs one is restored for itself. A property is asked beside, so
    /// <c>dotnet</c> does no first-run work before it (<see cref="Processes.DotnetFirstRun"/>). A file-based app is restored by <c>dotnet restore</c>, which alone is given its file, and which
    /// reads no response file of it: it takes the file for an app only where it knows each other argument, a switch as it spells it, in small letters, where MSBuild's own take any.
    /// </summary>
    private static string[] Restore(string project, IReadOnlyList<string> given)
    {
        string[] asked = [.. given, MSBuildResponseFiles.Set("RestoreRecursive", "false"), MSBuildResponseFiles.Set("RestoreRecursive", "false", restore: true), "-getProperty:MSBuildProjectFullPath"];

        return CSharpApps.Is(project)
            ? ["restore", project, .. asked.Select(argument => $"-{char.ToLowerInvariant(argument[1])}{argument[2..]}")]
            : ["msbuild", project, "-nologo", "-noAutoResponse", RestoreTarget, .. asked];
    }

    /// <summary>The target a restore runs.</summary>
    internal const string RestoreTarget = "-t:Restore";

    /// <summary>What the restore of <paramref name="project"/> is given beside it: what its response files give it, and where its packages come from; or why that cannot be told.</summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="root">The tree's root.</param>
    private (IReadOnlyList<string>? Arguments, string? Why) Given(string project, string root)
    {
        var responded = asker.Restoring(project);

        if (Configuration(project, root) is { } configuration)
        {
            return (responded.Restore("RestoreConfigFile", configuration), null);
        }

        var (folder, why) = packages is null ? asker.PackagesOf(project) : (packages, null);

        // Inside the isolation its restore keeps them in a cache of the isolation's own, which may hold none yet: it takes each
        // from the user's own, read and never written.
        if (GraphToolchain.Current?.Packages is { } held && folder is not null && PathContainment.AreSame(held.Isolated, folder, PathCase.ComparisonOf(PathCase.Comparer)))
        {
            folder = held.Own;
        }

        return folder is null ? (null, why) : (responded.Restore("RestoreSources", folder), null);
    }

    /// <summary>
    /// How a person has what the restore <paramref name="ready"/> ran for <paramref name="project"/> did not find, which its
    /// error names (<see cref="Unfound"/>), after that error; empty where it failed otherwise, or did not. An SDK is among what
    /// asks for one: it takes the targeting packs of an older framework from beside itself only where the very version it asks for is.
    /// </summary>
    /// <param name="ready">What the project's preparation did.</param>
    /// <param name="project">The project's path from the tree's root.</param>
    internal static string ToHaveIt(ResolverPrepared ready, string project)
        => ready is not ResolverPrepared.Ran { Failed: { } failed } ? string.Empty
            : failed.Contains(Unreached, StringComparison.Ordinal)
                ? $" - a package source the repository's NuGet configuration names was not reached, or asks for a sign-in: run '{Restoring(project)} --interactive' from the tree's root once, which signs in where the source asks for it"
            : failed.Contains(Unaudited, StringComparison.Ordinal)
                ? $" - a package source was not reached, or asks for a sign-in, so nothing told whether the packages have known vulnerabilities, a warning this project takes for an error: run '{Restoring(project)} --interactive' from the tree's root once, which signs in where the source asks for it, or name {Unaudited} in the project's WarningsNotAsErrors"
            : !Unfound.Any(code => failed.Contains(code, StringComparison.Ordinal)) ? string.Empty
            : (ready.Command.Contains("RestoreSources=", StringComparison.Ordinal)
                ? $" - the repository names no package source, so this restore asked none and looked in this machine's packages alone: run '{Restoring(project)}' from the tree's root once, where its packages can be had, which keeps what it lacks there"
                : " - this restore asked the sources the repository's NuGet configuration names, and no other: name one there that has it")
                + (CSharpApps.Is(project) && failed.Contains(Ahead, StringComparison.Ordinal)
                    ? $"; the SDK compiles a file-based app ahead of its run unless it says otherwise, which takes {Ahead}: one with the line '#:property PublishAot=false' is built without it"
                    : string.Empty);

    /// <summary>The package that compiles a program ahead of its run, which a file-based app is given by default.</summary>
    private const string Ahead = "Microsoft.DotNet.ILCompiler";

    /// <summary>How MSBuild is given the value of a property, as <see cref="Restore"/> writes each.</summary>
    private static readonly ResolverValues MSBuilds = new(MSBuildArguments.Unescaped, MSBuildArguments.Switched);

    /// <summary>What a person pastes at the tree's root to restore <paramref name="project"/>, a path from there.</summary>
    private static string Restoring(string project) => $"{CSharpProjects.Dotnet} restore {ResolverCommand.Typed(project)}";

    /// <summary>The code NuGet says a source it could not read by: not reached, or not signed in to.</summary>
    private const string Unreached = "NU1301";

    /// <summary>The code NuGet says by that a source could not be asked which packages have known vulnerabilities: a warning, but where the project takes warnings for errors.</summary>
    private const string Unaudited = "NU1900";

    /// <summary>
    /// The codes NuGet says a package it did not find in the sources it asked by: none that satisfies a dependency (NU1100), no
    /// package of the id (NU1101), and none of the version (NU1102, NU1103).
    /// </summary>
    private static readonly string[] Unfound = ["NU1100", "NU1101", "NU1102", "NU1103"];

    /// <summary>The nearest NuGet configuration of the repository's at <paramref name="project"/>'s folder or above it, not above <paramref name="root"/>; null where there is none.</summary>
    private string? Configuration(string project, string root)
    {
        var top = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var paths = PathCase.ComparisonOf(PathCase.In(fileSystem, top));

        foreach (var folder in Path.GetDirectoryName(Path.GetFullPath(project)) is { } held ? UpwardLookups.FoldersFrom(held) : [])
        {
            foreach (var name in UpwardLookups.NuGetConfigurations)
            {
                if (fileSystem.FileExists(Path.Combine(folder, name)))
                {
                    return Path.Combine(folder, name);
                }
            }

            if (string.Equals(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), top, paths))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Where the restore of <paramref name="project"/> keeps its packages, as NuGet itself reads it in the dependency graph the
    /// project's build gives, <paramref name="graph"/> - its restore metadata's <c>packagesPath</c>: the project's
    /// <c>RestorePackagesPath</c>, else <c>NUGET_PACKAGES</c> of the environment its build tool runs in, else the
    /// <c>globalPackagesFolder</c> of the NuGet configurations it reads, the user's own among them, else NuGet's default - so
    /// read where its restore reads it, in the environment that restore is started in; or why it cannot be told: the graph
    /// holds no entry of the project, or its entry names no folder.
    /// </summary>
    /// <param name="fileSystem">Reads the graph.</param>
    /// <param name="project">The project file's full path.</param>
    /// <param name="graph">The dependency graph of its restore the project's build gives; null where it gives none.</param>
    internal static (string? Folder, string? Why) PackagesOf(IFileSystem fileSystem, string project, JsonNode? graph)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrEmpty(project);

        if (graph is JsonObject { } whole && whole["projects"] is JsonObject projects)
        {
            var paths = PathCase.ComparisonOf(PathCase.Nearest(fileSystem, project));

            foreach (var (_, one) in projects)
            {
                Work.Step();

                if (one is JsonObject { } entry && entry["restore"] is JsonObject restore
                    && restore["projectPath"] is JsonValue named && named.TryGetValue<string>(out var path)
                    && string.Equals(Path.GetFullPath(path), Path.GetFullPath(project), paths))
                {
                    return restore["packagesPath"] is JsonValue folder && folder.TryGetValue<string>(out var at) && at.Length > 0
                        ? (at, null)
                        : (null, "the dependency graph its build tool wrote of its restore names no folder it keeps its packages in");
                }
            }
        }

        return (null, "the dependency graph its build tool wrote of its restore holds no entry of it");
    }
}
