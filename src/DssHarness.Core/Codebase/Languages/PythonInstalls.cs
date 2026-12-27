using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A Python environment: the folder a virtual one stands in, told by its <c>pyvenv.cfg</c>.</summary>
/// <param name="Folder">The folder, full.</param>
/// <param name="Python">Its interpreter, full.</param>
/// <param name="Packages">The folders its packages are installed in, full.</param>
internal sealed record PythonEnvironment(string Folder, string Python, IReadOnlyList<string> Packages);

/// <summary>The mypy of a project.</summary>
/// <param name="Program">The program that is started, full: the interpreter mypy is installed for, or mypy itself.</param>
/// <param name="Leading">The arguments before mypy's own.</param>
/// <param name="Python">The interpreter the project's files are compiled by to find those that cannot be parsed; null where none is known.</param>
/// <param name="Reads">The interpreter whose packages mypy reads, where it is another than its own; null where it is its own.</param>
/// <param name="Key">What tells it from another: where it is, and each package installed beside it and beside what it reads, with its version.</param>
internal sealed record MypyTool(string Program, IReadOnlyList<string> Leading, string? Python, string? Reads, string Key);

/// <summary>The pytest of a project.</summary>
/// <param name="Program">The program that is started, full: the interpreter pytest is installed for, or pytest itself.</param>
/// <param name="Leading">The arguments before pytest's own.</param>
/// <param name="Key">What tells it from another: where it is, and each package installed beside it, with its version.</param>
internal sealed record PytestTool(string Program, IReadOnlyList<string> Leading, string Key);

/// <summary>
/// Which Python environment is a project's, and which mypy it is checked by, told by looking and by no run of anything. The
/// environment is the one that stands in the project's folder, or in the nearest above it to the tree's root - its <c>.venv</c>,
/// else its <c>venv</c>, else the one folder of it that is an environment - else, of a worktree, the one another
/// checkout of its repository has for the same folder (<see cref="CodeGraphCheckouts"/>), else the one the harness was started in
/// (<c>VIRTUAL_ENV</c>). mypy is that environment's, with its plugins and the stubs beside it; else the one the PATH names, which
/// is told to read that environment's packages. Nothing is installed, and no network asked.
/// </summary>
/// <param name="fileSystem">Looks.</param>
/// <param name="windows">Whether the machine is Windows, whose environments are laid out otherwise.</param>
/// <param name="runner">Says which program a name starts, and what a run of it sees of the environment.</param>
internal sealed class PythonInstalls(IFileSystem fileSystem, bool windows, IProcessRunner runner)
{
    /// <summary>The file that says a folder is an environment.</summary>
    internal const string Marker = "pyvenv.cfg";

    /// <summary>The environment that stands at or above each folder asked for of a checkout, by its root and the folder.</summary>
    private readonly Dictionary<(string Root, string Folder), PythonEnvironment?> _environments = [];

    /// <summary>The checkouts of the repository each tree looked at is of, by its root.</summary>
    private readonly Dictionary<string, CodeGraphCheckouts> _checkouts = new(StringComparer.Ordinal);

    /// <summary>This, once it has looked which checkouts share the repository of the tree at <paramref name="root"/>: asked before anything of that tree is.</summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    /// <exception cref="IOException">A <c>.git</c> file could not be read, or names no path.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    public async Task<PythonInstalls> OverAsync(string root, CancellationToken cancellationToken = default)
    {
        _checkouts[root] = await CodeGraphCheckouts.OfAsync(fileSystem, root, cancellationToken).ConfigureAwait(false);
        return this;
    }

    /// <summary>The environment of the project at <paramref name="folder"/>; null where none is found. A step a folder above it, once a folder of a checkout.</summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder, from the root with forward separators; empty for the root.</param>
    public PythonEnvironment? EnvironmentOf(string root, string folder)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(folder);

        return _checkouts[root].Others.Prepend(root).Select(checkout => Standing(checkout, folder)).FirstOrDefault(standing => standing is not null)
            ?? (runner.Sees(new Dictionary<string, string?>(StringComparer.Ordinal)).GetValueOrDefault("VIRTUAL_ENV") is { Length: > 0 } active && Path.IsPathFullyQualified(active) ? At(active) : null);
    }

    /// <summary>
    /// The other checkout of the repository of the tree at <paramref name="root"/> that <paramref name="path"/>, no file of the tree, is code of, and no installed package's; null
    /// where it is of none. An environment made for that checkout gives the project's own code from there where the project was
    /// installed as one to be edited, and what is read there is not what the tree holds.
    /// </summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="path">A file a tool named, full, that is none of the tree.</param>
    /// <param name="itself">Whether the tree itself is such a checkout, to a version of it read elsewhere.</param>
    public string? OfAnother(string root, string path, bool itself = false)
    {
        ArgumentNullException.ThrowIfNull(path);

        return _checkouts[root].Of(path) is { } stand && (itself || !stand.Here)
            && !PathContainment.Forward(path).Split('/').Any(folder => folder is "site-packages" or "dist-packages" or "node_modules")
                ? stand.Checkout : null;
    }

    /// <summary>
    /// The folders of the tree at <paramref name="root"/> the environment of the project at <paramref name="folder"/> puts on Python's path, by their paths from the root, each once: where a project of the tree is
    /// installed to be edited, by a <c>.pth</c> file, its source stands. One that names another checkout of the repository is the same folder of the tree. None of an environment's own.
    /// </summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder, from the root; empty for the root.</param>
    public IReadOnlyList<string> SourcesOf(string root, string folder)
        => EnvironmentOf(root, folder) is not { } environment ? []
            : [.. environment.Packages.SelectMany(packages => PathsOf(packages).SelectMany(file => Work.Each(file.Lines)).Select(line => Path.GetFullPath(line, packages)))
                .Where(path => !PathContainment.IsInsideOrSame(environment.Folder, path, Paths))
                .Select(path => _checkouts[root].Of(path)?.Path).OfType<string>()
                .Where(path => fileSystem.IsDirectoryOrUnlooked(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)))).Distinct(StringComparer.Ordinal)];

    /// <summary>How two paths of the machine compare.</summary>
    private StringComparison Paths => windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Each file of <paramref name="packages"/> that puts folders on Python's path, by its name in order, with the folders it writes: as Python reads one, a line that begins with <c>#</c> or runs an import names none.</summary>
    private IEnumerable<(string Name, IReadOnlyList<string> Lines)> PathsOf(string packages)
        => Work.Each(fileSystem.EnumerateFiles(packages, recursive: false)).Where(file => file.EndsWith(".pth", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Select(file => (Path.GetFileName(file), (IReadOnlyList<string>)[.. fileSystem.ReadAllText(file).ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd())
                .Where(line => line.Length > 0 && line[0] != '#' && !line.StartsWith("import ", StringComparison.Ordinal) && !line.StartsWith("import\t", StringComparison.Ordinal) && !line.Any(char.IsControl))]));

    /// <summary>The environment that stands at <paramref name="folder"/> of the checkout at <paramref name="root"/>, or at the nearest folder above it there; null where none does.</summary>
    private PythonEnvironment? Standing(string root, string folder)
    {
        var open = new Stack<string>();
        PythonEnvironment? found;

        while (!_environments.TryGetValue((root, folder), out found))
        {
            Work.Step();
            open.Push(folder);
            found = StandingIn(folder.Length == 0 ? root : Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar)));

            if (found is not null || folder.Length == 0)
            {
                break;
            }

            folder = folder.LastIndexOf('/') is var at and >= 0 ? folder[..at] : string.Empty;
        }

        while (open.TryPop(out var below))
        {
            _environments[(root, below)] = found;
        }

        return found;
    }

    /// <summary>The mypy the project at <paramref name="folder"/> is checked by; null where there is none.</summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder, from the root; empty for the root.</param>
    public MypyTool? MypyOf(string root, string folder)
    {
        var environment = EnvironmentOf(root, folder);

        if (environment is not null && environment.Packages.Any(packages => fileSystem.IsFileOrRaise(Path.Combine(packages, "mypy", "__main__.py"))))
        {
            return new(environment.Python, ["-m", "mypy"], environment.Python, null, KeyOf(environment.Python, environment.Packages));
        }

        if (runner.Locate("mypy").Path is not { } program)
        {
            return null;
        }

        // The environment mypy itself is installed in, whose interpreter stands beside it.
        var real = fileSystem.ResolveLinks(program);
        var beside = Path.GetDirectoryName(real)!;
        var own = windows ? Existing(Path.Combine(beside, "python.exe")) ?? Existing(Path.Combine(beside, "..", "python.exe")) : Existing(Path.Combine(beside, "python3")) ?? Existing(Path.Combine(beside, "python"));

        return new(program, [], environment?.Python ?? own, environment?.Python, KeyOf(real, [.. PackagesOf(Path.GetFullPath(Path.Combine(beside, ".."))), .. environment?.Packages ?? []]));
    }

    /// <summary>
    /// The pytest that says what each test of the project at <paramref name="folder"/> is given: its environment's, run by its interpreter;
    /// where the project has no environment, the one the PATH names, whose own interpreter is what its tests run by. Null where there is none.
    /// </summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder, from the root; empty for the root.</param>
    public PytestTool? PytestOf(string root, string folder)
    {
        if (EnvironmentOf(root, folder) is { } environment)
        {
            return environment.Packages.Any(packages => fileSystem.IsFileOrRaise(Path.Combine(packages, "pytest", "__main__.py")))
                ? new(environment.Python, ["-m", "pytest"], KeyOf(environment.Python, environment.Packages)) : null;
        }

        return runner.Locate("pytest").Path is { } program && fileSystem.ResolveLinks(program) is var real
            ? new(program, [], KeyOf(real, PackagesOf(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(real)!, "..")))))
            : null;
    }

    /// <summary>
    /// The pyright the project at <paramref name="folder"/> is checked by: the package of the nearest <c>node_modules</c> at or above
    /// the folder that holds it, else the one the PATH's <c>pyright-langserver</c> is of; null where there is none, or no Node.js to run
    /// it by. The one PyPI holds is a program that installs pyright as it is run, and is none.
    /// </summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder, from the root; empty for the root.</param>
    public PyrightTool? PyrightOf(string root, string folder)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(folder);

        string? server = null;

        for (var at = folder; server is null; at = at.LastIndexOf('/') is var slash and >= 0 ? at[..slash] : string.Empty)
        {
            Work.Step();
            server = ServerIn(at.Length == 0 ? root : Path.Combine(root, at.Replace('/', Path.DirectorySeparatorChar)));

            if (at.Length == 0)
            {
                break;
            }
        }

        // A link to a file of the package, or a shim beside the folder that holds it.
        if (server is null && runner.Locate("pyright-langserver").Path is { } program)
        {
            var beside = Path.GetDirectoryName(fileSystem.ResolveLinks(program))!;
            server = (Path.GetFileName(beside) == "pyright" ? Existing(Path.Combine(beside, Server)) : null) ?? ServerIn(Path.GetDirectoryName(program)!);
        }

        if (server is null || runner.Locate("node").Path is not { } node)
        {
            return null;
        }

        var environment = EnvironmentOf(root, folder);
        var package = Path.Combine(Path.GetDirectoryName(server)!, "package.json");
        var version = fileSystem.IsFileOrUnlooked(package) ? fileSystem.ReadAllText(package) : string.Empty;

        return new(node, server, environment?.Python, KeyOf($"{server}\n{version}", environment?.Packages ?? []));

        string? ServerIn(string holder) => Existing(Path.Combine(holder, "node_modules", "pyright", Server));
    }

    /// <summary>The file of pyright's package its language server is run by.</summary>
    private const string Server = "langserver.index.js";

    /// <summary>The environment a folder holds; null where none does, or several do and none has a name of its own.</summary>
    private PythonEnvironment? StandingIn(string folder)
    {
        foreach (var name in (string[])[".venv", "venv"])
        {
            if (At(Path.Combine(folder, name)) is { } named)
            {
                return named;
            }
        }

        return fileSystem.IsDirectoryOrRaise(folder)
            && Work.Each(fileSystem.EnumerateDirectories(folder)).Where(inner => fileSystem.IsFileOrRaise(Path.Combine(inner, Marker))).Take(2).ToList() is [var one] ? At(one) : null;
    }

    /// <summary>The environment at <paramref name="folder"/>; null where none stands there, or it holds no interpreter.</summary>
    private PythonEnvironment? At(string folder)
        => fileSystem.IsFileOrRaise(Path.Combine(folder, Marker)) && Existing(windows ? Path.Combine(folder, "Scripts", "python.exe") : Path.Combine(folder, "bin", "python")) is { } python
            ? new(folder, python, PackagesOf(folder))
            : null;

    private string? Existing(string file) => fileSystem.IsFileOrRaise(file) ? Path.GetFullPath(file) : null;

    /// <summary>The folders the packages of the installation at <paramref name="folder"/> are in.</summary>
    private IReadOnlyList<string> PackagesOf(string folder)
        => windows ? [.. ((string[])[Path.Combine(folder, "Lib", "site-packages")]).Where(fileSystem.IsDirectoryOrRaise)]
            : [.. ((string[])[Path.Combine(folder, "lib"), Path.Combine(folder, "lib64")])
                .Where(fileSystem.IsDirectoryOrRaise)
                .SelectMany(library => fileSystem.EnumerateDirectories(library).Where(version => Path.GetFileName(version).StartsWith("python3", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
                .Select(version => Path.Combine(version, "site-packages"))
                .Where(fileSystem.IsDirectoryOrRaise)];

    /// <summary>A digest of <paramref name="program"/>, each package installed in <paramref name="packages"/>, whose record is named by its version, and each folder a file there puts on the path.</summary>
    private string KeyOf(string program, IReadOnlyList<string> packages)
        => FileContentHash.OfText(string.Join('\n', packages.Distinct(StringComparer.Ordinal)
            .SelectMany(folder => Work.Each(fileSystem.EnumerateDirectories(folder)).Select(package => Path.GetFileName(package)).Where(name => name.EndsWith(".dist-info", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
                .Concat(PathsOf(folder).Select(file => $"{file.Name} {string.Join('|', file.Lines)}")))
            .Prepend(program)));
}
