using System.Text;

using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>Where a build of a tree's projects runs, by what decides which files that are none of the tree's it reads.</summary>
/// <param name="FileSystem">What those files are read through.</param>
/// <param name="Program">Where the program the build runs is.</param>
/// <param name="Tree">The tree's root, where it runs.</param>
/// <param name="BuildDirectory">Where it keeps what it makes.</param>
/// <param name="Variable">The value the environment it runs in gives a variable.</param>
/// <param name="Properties">Each value that environment gives a property by its name.</param>
internal sealed record MSBuildPlace(
    IFileSystem FileSystem,
    ProgramLocation Program,
    string Tree,
    string BuildDirectory,
    Func<string, string?> Variable,
    Func<string, IEnumerable<string>> Properties);

/// <summary>
/// The files a build of a tree's projects evaluates that are none of the tree's, read for what they give each property: those
/// a build looks for above the tree's root (<see cref="UpwardLookups"/>); each other file one of those, or of the tree's,
/// imports; those of the packages a restore took; and the toolset's own (<see cref="CSharpSdkReads.Imported"/>). What such a
/// file reads of the environment itself is no read of the tree's.
/// </summary>
/// <remarks>
/// A restore writes what a project's packages give it beside its assets, one file before the project and one after, each an
/// import of a file of each package that gives one (NuGet/NuGet.Client dev's <c>BuildAssetsUtils</c>): below
/// <c>obj/&lt;project&gt;/</c> of the folder <c>--artifacts-path</c> names, as the .NET SDK's
/// <c>Microsoft.NET.DefaultArtifactsPath.props</c> has it, or below the project's own <c>obj/</c> where the project takes no
/// part in that; <c>Microsoft.Common.props</c> and <c>Microsoft.Common.targets</c> import each file there of the project's
/// name. Each file is read once, and each folder listed once, however many import it.
/// </remarks>
internal sealed class MSBuildBeyond
{
    /// <summary>The property a restore's files name the folder of the packages by.</summary>
    private const string PackageRoot = "NuGetPackageRoot";

    /// <summary>The property they list every folder packages are taken from in.</summary>
    private const string PackageFolders = "NuGetPackageFolders";

    /// <summary>The properties that say where a restore writes a project's files, where a file gives one a value.</summary>
    private static readonly string[] RestoresWhere = ["BaseIntermediateOutputPath", "MSBuildProjectExtensionsPath", "ArtifactsProjectName", "IncludeProjectNameInArtifactsPaths"];

    /// <summary>The kinds of project a restore writes those files for, whatever they say; another has them only where it is of an SDK.</summary>
    private static readonly string[] Restored = [".csproj", ".vbproj", ".fsproj"];

    /// <summary>The tree's reads, with what its files give each property.</summary>
    private readonly MadeVariables _made;

    /// <summary>Where the build runs.</summary>
    private readonly MSBuildPlace _place;

    /// <summary>The tree's root, whole.</summary>
    private readonly string _root;

    /// <summary>Each file read: the tree's own from the start, as those are read among its files.</summary>
    private readonly HashSet<string> _read;

    /// <summary>Each package's folder read.</summary>
    private readonly HashSet<string> _packages;

    /// <summary>The names of the files in each folder a restore wrote in, which several projects can share.</summary>
    private readonly Dictionary<string, SortedSet<string>> _written;

    /// <summary>How many of the imports found were gone through.</summary>
    private int _gone;

    /// <summary>What was asked of the file system last, for a sentence of why it could not be read.</summary>
    private string _at;

    private MSBuildBeyond(MadeVariables made, MSBuildPlace place)
    {
        var paths = PathCase.Nearest(place.FileSystem, place.Tree);

        (_made, _place) = (made, place);
        _root = _at = Path.TrimEndingDirectorySeparator(Path.GetFullPath(place.Tree));
        _read = new(made.Files, paths);
        _packages = new(paths);
        _written = new(paths);
    }

    /// <summary>
    /// Adds what those files give each property. Answers why not all of them could be read, in words that follow
    /// <c>as</c>: what they define is then not known, and no property is told; none where all could.
    /// </summary>
    /// <param name="made">The tree's reads, with what its files give each property.</param>
    /// <param name="projects">The tree's projects, whole.</param>
    /// <param name="place">Where the build runs.</param>
    public static string? Read(MadeVariables made, IReadOnlyCollection<string> projects, MSBuildPlace place)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(place);

        var beyond = new MSBuildBeyond(made, place);

        try
        {
            beyond.Above();
            beyond.Imported();

            if (beyond.Packages(projects) is { } unread)
            {
                return unread;
            }

            beyond.Imported();
            return beyond.Toolset();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkCycleException)
        {
            return $"'{beyond._at}' cannot be read: {HarnessException.CauseOf(ex).TrimEnd('.')}";
        }
    }

    /// <summary>Reads each file a build of a project looks for above the tree's root: the nearest of its name, and on past one that may import another above itself.</summary>
    private void Above()
    {
        foreach (var lookup in UpwardLookups.Lookups.Where(lookup => lookup is { OfProject: true, Imports: true }))
        {
            foreach (var folder in UpwardLookups.FoldersFrom(_root))
            {
                _at = Path.Combine(folder, lookup.Name);

                if (!_place.FileSystem.IsFileOrUnlooked(_at))
                {
                    continue;
                }

                var text = _place.FileSystem.ReadAllText(_at);

                Take(_at, text);

                if (!lookup.GoesOn(() => text))
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Reads each file an import found so far names that is not read yet, where what it is written of tells which: one that is
    /// not there is imported by none. One that is not told so stays to be found by its name among all that is read
    /// (<see cref="MadeImports.Untold"/>).
    /// </summary>
    private void Imported()
    {
        for (; _gone < _made.Imports.Each.Count; _gone++)
        {
            Work.Step();

            var import = _made.Imports.Each[_gone];

            if (import is not { Names: { } names, Path: { } from } || names.Items().Select(item => Whole(Told(item), from)).ToList() is not { } files || files.Contains(null))
            {
                continue;
            }

            import.Placed = true;

            foreach (var file in files.OfType<string>().Where(file => !_read.Contains(file) && _place.FileSystem.IsFileOrUnlooked(_at = file)))
            {
                Take(file, _place.FileSystem.ReadAllText(file));
            }
        }
    }

    /// <summary>Reads what a file gives each property, and each import of it, once; one of the tree's was.</summary>
    private void Take(string file, string text)
    {
        if (_read.Add(file))
        {
            _made.Toolset(file, text, (project, names, said) => _made.Imports.Add(project, file, said, names));
        }
    }

    /// <summary>
    /// Reads what a restore wrote for each of <paramref name="projects"/>, and each package that names; and says why not all
    /// of it could be. A project with none is none a build of this tree restored, where another is; where none is, or a file
    /// of the tree's says where a restore writes, its packages are not known.
    /// </summary>
    private string? Packages(IReadOnlyCollection<string> projects)
    {
        var obj = Path.Combine(Path.GetFullPath(_place.BuildDirectory, _root), "obj");
        var elsewhere = RestoresWhere.FirstOrDefault(name => _made.Given.Of(name).Count > 0);
        string? unrestored = null;
        var restored = false;

        foreach (var project in projects)
        {
            Work.Step();

            var name = Path.GetFileName(project);

            if (new[] { Path.Combine(obj, Path.GetFileNameWithoutExtension(project)), obj, Path.Combine(Path.GetDirectoryName(project)!, "obj") }.FirstOrDefault(Holds) is { } folder)
            {
                restored = true;

                if (Packages(folder, name) is { } unread)
                {
                    return unread;
                }
            }
            else if (Restored.Contains(Path.GetExtension(project), StringComparer.OrdinalIgnoreCase))
            {
                unrestored ??= name;
            }

            bool Holds(string folder) => new[] { CSharpSdkReads.PropsEnding, CSharpSdkReads.TargetsEnding }.Any(ending => _place.FileSystem.IsFileOrUnlooked(_at = Path.Combine(folder, name + ending)));
        }

        if (unrestored is null || (restored && elsewhere is null))
        {
            return null;
        }

        return elsewhere is null
            ? $"no restore has written what the packages of '{unrestored}' give it yet"
            : $"what the packages of '{unrestored}' give it is written where '{elsewhere}' says, which a file it is built by gives a value";
    }

    /// <summary>Reads what a restore wrote in <paramref name="folder"/> for the project <paramref name="name"/>, and each file of each package that names; and says why not all of it could be.</summary>
    private string? Packages(string folder, string name)
    {
        var imports = new List<(string File, MadeText? Names, Func<string> Said)>();
        (string Name, int Before)[] folders = [.. new[] { PackageRoot, PackageFolders }.Select(property => (property, _made.Given.Of(property).Count))];

        if (!_written.TryGetValue(folder, out var written))
        {
            _written[folder] = written = new(Work.Each(_place.FileSystem.EnumerateFiles(_at = folder, recursive: false)).Select(file => Path.GetFileName(file)), StringComparer.OrdinalIgnoreCase);
        }

        foreach (var file in Work.Each(written.GetViewBetween(name + ".", name + "." + char.MaxValue)).Where(file => Path.GetExtension(file) is ".props" or ".targets").Select(file => Path.Combine(folder, file)))
        {
            if (_read.Add(file))
            {
                _made.Toolset(file, _place.FileSystem.ReadAllText(_at = file), (_, names, said) => imports.Add((file, names, said)));
            }
        }

        // The folders packages are in, as this project's own files give them.
        string[] roots =
        [
            .. folders
                .SelectMany(property => _place.Properties(property.Name).Select(MadeText.Writes).Concat(_made.Given.Of(property.Name).Skip(property.Before).Select(value => value.Text).OfType<MadeText>()))
                .SelectMany(value => value.Items())
                .Select(root => Whole(Told(root), Path.Combine(folder, name)))
                .OfType<string>()
                .Select(Path.TrimEndingDirectorySeparator)
                .Distinct(StringComparer.Ordinal),
        ];

        foreach (var (file, names, said) in imports)
        {
            if (names is null)
            {
                return $"{said()} names a file that is not told";
            }

            foreach (var item in names.Items())
            {
                Work.Step();

                // The packages' folder is the one property a restore names a file by; which of them it is stands in the files above.
                // A path made of one is of the package below that one alone; one written whole can be below any.
                IEnumerable<(IEnumerable<string> Roots, string? Path)> paths = item.Terms is [{ Property: { } first }, ..] && string.Equals(first, PackageRoot, StringComparison.OrdinalIgnoreCase)
                    ? roots.Select(root => ((IEnumerable<string>)[root], Told(new([(root + Path.DirectorySeparatorChar, null), .. item.Terms.Skip(1)]))))
                    : [(roots, Told(item))];

                var below = paths.SelectMany(made => Whole(made.Path, file) is { } path ? made.Roots.Select(root => (Root: root, Path: path)) : []);

                if (Work.Each(below).Select(made => PackageOf(made.Root, made.Path)).FirstOrDefault(package => package is not null && _place.FileSystem.IsDirectoryOrUnlooked(_at = package)) is not { } package)
                {
                    return $"{said()} names no package that is there";
                }

                if (_packages.Add(package) && Package(package) is { } unread)
                {
                    return unread;
                }
            }
        }

        return null;
    }

    /// <summary>Reads each file of the package in <paramref name="folder"/> that can be imported, as one a restore's file names can import any of them; and says why not all could be.</summary>
    private string? Package(string folder)
    {
        if (_place.FileSystem.EnumerateDirectoryLinks(_at = folder).FirstOrDefault() is { } link)
        {
            return CSharpSdkReads.Linked(link);
        }

        foreach (var file in _place.FileSystem.EnumerateFiles(folder, recursive: true).Where(CSharpSdkReads.IsImported))
        {
            _made.Toolset(file, _place.FileSystem.ReadAllText(_at = file));
        }

        return null;
    }

    /// <summary>
    /// The folder of the package that <paramref name="path"/> is a file of, below <paramref name="root"/>: that of its name,
    /// then of its version; none where it is not below it. Each look is counted where it is made, so however a path is
    /// paired with a folder, every pairing is work.
    /// </summary>
    private static string? PackageOf(string root, string path)
    {
        Work.Step();

        return PathContainment.IsBelow(root, path, PathCase.Compared) && path[root.Length..].Split(PathContainment.Separators, StringSplitOptions.RemoveEmptyEntries) is [var name, var version, _, ..]
            ? Path.Combine(root, name, version)
            : null;
    }

    /// <summary>
    /// Reads each file of the toolset's own; and says why not all of them could be - that no <c>dotnet</c> is found where the
    /// build looks for one only where the look found none, that whether one is there could not be established where the look
    /// could not be made. A copy held to a declared minimum version is the copy a leg starts, as any found.
    /// </summary>
    private string? Toolset()
    {
        var files = _place.FileSystem;
        var program = _place.Program;

        if (program is not { Path: { } found, There: true })
        {
            return program.Unstarted($"no '{program.Program}' is found where the build looks for one");
        }

        if (CSharpSdkReads.RootOf(files, _at = found) is not { } root)
        {
            return $"'{found}' stands in no folder to find its SDKs in";
        }

        IReadOnlyList<string>? searched = [];

        if (DotnetTestPlatform.SettingsFrom(files, _root) is { } settings)
        {
            (searched, var unsearched) = CSharpSdkReads.Searched(settings, files.ReadAllText(_at = settings), () => (root, null));

            if (searched is null)
            {
                return unsearched;
            }
        }

        _at = root;

        var (imported, why) = CSharpSdkReads.Imported(files, [root, .. searched], _place.Variable);
        var kits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in imported ?? [])
        {
            _made.Toolset(file, files.ReadAllText(_at = file));

            // An SDK's files are in its folder's Sdk folder, or in that of a version of it.
            if (Path.GetDirectoryName(file) is { } folder && Path.GetFileName(folder) == "Sdk" && Path.GetDirectoryName(folder) is { } kit)
            {
                kits.Add(Path.GetFileName(kit));
                kits.Add(Path.GetFileName(Path.GetDirectoryName(kit)) ?? string.Empty);
            }
        }

        return why ?? (_made.Kits.FirstOrDefault(kit => !kits.Contains(kit)) is { } other ? $"the SDK '{other}' is none of those installed with the toolset" : null);
    }

    /// <summary>What <paramref name="text"/> comes to where the environment alone gives each property it reads a value; none where a file gives one, or nothing does.</summary>
    private string? Told(MadeText text)
    {
        var written = new StringBuilder();

        foreach (var (literal, property) in Work.Each(text.Terms))
        {
            if ((property is null ? literal : _made.Given.Of(property).Count > 0 ? null : _place.Properties(property).FirstOrDefault()) is not { } says)
            {
                return null;
            }

            written.Append(says);
        }

        return written.ToString();
    }

    /// <summary>The path <paramref name="path"/> names in <paramref name="from"/>, whole; none where it names several by a wildcard, or none the system takes.</summary>
    private static string? Whole(string? path, string from)
        => path is not { Length: > 0 } || path.AsSpan().IndexOfAny('*', '?', '\0') >= 0
            ? null
            : Path.GetFullPath(MSBuildPaths.Fixed(path), Path.GetDirectoryName(from)!);
}
