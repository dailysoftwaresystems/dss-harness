using DssHarness.Core.Codebase.Pytest;
using Entry = DssHarness.Core.Codebase.Pytest.PytestConfiguration.Entry;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Python project's <c>pyproject.toml</c> and <c>setup.cfg</c>: one <c>project</c> node over the whole file, named by the
/// project's name - <c>[project]</c>'s or <c>[tool.poetry]</c>'s in a pyproject.toml, <c>[metadata]</c>'s in a setup.cfg - its
/// header the line that names it; and the roots of the layout the file names in its own words (<see cref="FileExtract.LayoutRoots"/>),
/// each a directory beside the file under which a bare import of Python is looked for: setuptools' <c>package-dir</c> root and
/// <c>packages.find</c>'s <c>where</c>, Poetry's <c>packages</c>' <c>from</c>, the directory of each of Hatch's wheel
/// <c>packages</c>, PDM's <c>package-dir</c>, and pytest's <c>pythonpath</c> - each read as its tool reads it, a string of pytest's
/// paths split into its words and a setup.cfg's <c>where</c> its first entry. What the project is built and tested with are its
/// imports (<see cref="ProjectFiles"/>) - what the tools look for, and what the file says its build reads - and what it says it is
/// packed with besides its packages is what it takes in (<see cref="PyprojectFiles"/>). A value written as anything but a string -
/// or, in a setup.cfg, one an interpolation computes - names nothing. pytest's own configuration - <c>pytest.ini</c>,
/// <c>.pytest.ini</c>, <c>tox.ini</c>, <c>pytest.toml</c>, <c>.pytest.toml</c> - is no project and makes no node: its options are
/// read as a project file's are, by the one owner of them (<see cref="PytestConfiguration.PytestTables"/>), its
/// <c>pythonpath</c> its roots and the modules its options load its imports (<see cref="PytestLoads"/>); and every test below
/// its directory, the root pytest runs them from, runs with it (<see cref="FileExtract.TestsBelow"/>), whatever project holds
/// them, or none - but a <c>testpaths</c> entry outside that directory, which is marked (<see cref="PytestOutside"/>). A
/// <c>requirements.txt</c> is no project either, and says of the project it stands beside the directories pip installs others from (<see cref="FileExtract.ProjectsAt"/>).
/// </summary>
/// <remarks>
/// TOML, and the INI form a setup.cfg, a pytest.ini and a tox.ini are written in, are read by the one reading of them, which
/// pytest's options are read by wherever they are read (<see cref="PytestConfiguration"/>): a value whose bracket or string
/// never closes read to the file's end - a one-line string to its line's - and the line it begins on marked dynamic. The file
/// is outlined: no key of it is a node and no value a literal, so the sites operation searches it by its text.
/// </remarks>
public sealed class PyprojectExtractor : ICodeGraphExtractor
{
    /// <summary>The keys of a pyproject.toml whose strings are roots of the layout, each by its path of keys.</summary>
    private static readonly string[][] TomlRoots =
    [
        ["tool", "setuptools", "package-dir", ""],
        ["tool", "setuptools", "packages", "find", "where"],
        ["tool", "poetry", "packages", "from"],
        ["tool", "pdm", "build", "package-dir"],
    ];

    /// <summary>The keys of a pyproject.toml whose strings are packages, each in the directory that is a root: Hatch's wheel's.</summary>
    private static readonly string[][] TomlPackages = [["tool", "hatch", "build", "targets", "wheel", "packages"]];

    /// <summary>The keys of a pyproject.toml that name the project.</summary>
    private static readonly string[][] TomlNames = [["project", "name"], ["tool", "poetry", "name"]];

    /// <summary>The requirements pip is given beside a project's file, which are no project's own file: read for the directories it installs projects from (<see cref="PipRequirements"/>).</summary>
    private const string Requirements = "requirements.txt";

    /// <summary>The kind of the marks the reading makes, the sign of the limit of its help that says them: tests pytest collects outside the configuration's directory.</summary>
    internal const string Outside = "tests-outside";

    /// <summary>The kind of the marks the reading makes, the sign of the limit of its help that says them: a naming of pytest's the reader cannot read or apply.</summary>
    internal const string UnreadNaming = "unread-naming";

    /// <summary>
    /// The files pytest takes its configuration from, in the order it takes the first of one directory (<see cref="ExtractSettings.Rank"/>):
    /// each of them where it is pytest's - a pytest.toml and a pytest.ini even where it sets nothing. A file of another name a
    /// workflow's claims give the reader, which pytest takes only where it is handed it, ranks after them all.
    /// </summary>
    private static readonly string[] PytestRanks = ["pytest.toml", ".pytest.toml", "pytest.ini", ".pytest.ini", "pyproject.toml", "tox.ini", "setup.cfg"];

    /// <inheritdoc/>
    public string Language => "pyproject";

    /// <inheritdoc/>
    public int Version => 7;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new(
        [new("pyproject.toml"), new("setup.cfg"), new("pytest.ini"), new(".pytest.ini"), new("tox.ini"), new("pytest.toml"), new(".pytest.toml"), new(Requirements)],
        []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    /// <remarks>In lower case, each run of <c>-</c>, <c>_</c> and <c>.</c> one <c>-</c> (PEP 503).</remarks>
    public string? ProjectKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Join('-', name.ToLowerInvariant().Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> ProjectsSaidBeside { get; } = ["setup.py"];

    /// <inheritdoc/>
    public IReadOnlyList<string> Gives { get; } = [PytestNaming.Kind];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Python projects (pyproject.toml and setup.cfg); the directories a requirements.txt beside one installs other projects from (./lib, -e ../lib, shop @ file:../lib), itself or by another it takes in (-r), read from the file's own directory, which say what the project is built on where tests are chosen (help affected-tests) and are no link; and pytest's own configuration (pytest.ini, .pytest.ini, tox.ini, pytest.toml, .pytest.toml), which is no project and which every test below its directory runs with, whatever project holds them, or none - a change of it, or of what it loads, is a change of those tests: a project node for each project's file, named by its name, and the roots of the layout a file names - setuptools' package-dir root and packages.find's where, a setup.cfg's first entry of it, Poetry's packages' from, the directory of each of Hatch's wheel packages, PDM's package-dir and pytest's pythonpath - in a pyproject.toml's [tool.pytest.ini_options] or [tool.pytest], a pytest.toml's [pytest], a setup.cfg's [tool:pytest] alone, a pytest.ini's, a .pytest.ini's or a tox.ini's [pytest] alone, as pytest reads each by its extension - a string of it split into its words as pytest splits it - each a directory beside the file under which Python's bare imports are looked for. What a project is built and tested with it imports: beside it setup.py, MANIFEST.in, requirements.txt, pylock.toml, noxfile.py, toxfile.py, the lock files and settings of Poetry, PDM, Hatch, Pixi and conda, and hatch_build.py and pdm_build.py; in its directory and each above it pytest's and tox's configuration, the lock files and settings of uv and pipenv, and .python-version; and what it names itself: the files setuptools takes its dynamic version and dependencies from (a setup.cfg's file:), the build scripts of Poetry, Hatch and PDM, and, wherever pytest's options are, the modules pytest loads before any test - a plugin its addopts names with -p, but one -p no: turns off, and pytest-django's settings module (DJANGO_SETTINGS_MODULE, --ds) - each found as Python finds a module, its file or its package's __init__.py, from the file's directory and then under each root of the layout. What pytest collects tests by - python_files, python_classes, python_functions, read as pytest reads them, an empty list no pattern - a configuration of pytest's gives every Python file below its directory: pytest takes the first configuration of its own it finds from where a run starts - of a directory, the first of pytest.toml, .pytest.toml, pytest.ini, .pytest.ini, a pyproject.toml, a tox.ini and a setup.cfg that is pytest's, one that heads pytest's table or section pytest's even where it sets nothing in it - and nothing says where a run starts, so a file is read with every such configuration above it, each whole, and with pytest's defaults where none stands at the tree's root - and a class's methods with every configuration of the tree, since a class of any file may be built on it. What it depends on is a reference to the project of the tree of that name - [project]'s dependencies and optional ones, dependency-groups, uv's, PDM's and Poetry's, a setup.cfg's install_requires and extras_require -, each by the name it begins with. What it says it is packed with besides its packages it takes in: setuptools' package-data, below any directory of the package's name, and data-files, Poetry's include, Hatch's include, artifacts, only-include and force-include - the last where it puts each file - Flit's external-data and its sdist's include, and PDM's includes, source-includes and wheel-data",
        [
            ("other-keys", "the build backend, scripts and entry points, and every tool's configuration but the roots, the build's files and what the project is packed with: not read - no key of the file is a node and no value a literal, so the sites operation searches the file by its text"),
            ("computed-roots", "a root a value computes - a setup.cfg's interpolation, a setup.py's code - and a directory package-dir maps one package to, which is no root and not where its package-data is looked for"),
            ("packed-files", "what include-package-data and MANIFEST.in, or a setup.py's code, pack, and what any tool's exclude leaves out"),
            ("other-configurations", "a requirements file of another name than requirements.txt, unless the project's dynamic dependencies name it; of a requirements.txt, all but the directories it installs projects from and the files it takes in with -r, each read where it is a requirements.txt too - where one is of another name, or a variable of the environment is part of a path, or it is from the root of the disk, the project may be built on any other of its kind; a build backend of the project's own (backend-path); what pytest's options name but those modules and its pythonpath, such as another configuration; a configuration under any other name no tool looks for; and what only checks, formats or measures code, such as Ruff's, mypy's and coverage.py's configurations"),
            new CodeGraphLimit("unread-naming", "a python_files, python_classes or python_functions value the reader cannot read - a quote that never closes, which pytest refuses - and a python_files pattern it cannot match to a path of the tree - one written from a disk's root, or one holding a backslash, a separator on Windows alone: which files and names pytest collects tests by is not told, so the line is marked dynamic") { Signs = [UnreadNaming] },
            new CodeGraphLimit("tests-outside", "a testpaths entry that leaves the configuration's directory - by .., or written from the root of the disk: pytest collects tests there that run with what the configuration loads, which the file's place does not tell, so the line is marked dynamic, naming the entry") { Signs = [Outside] },
            new CodeGraphLimit("unclosed-values", "a value whose bracket or string never closes: the rest of the file is read as that value - a one-line string's, the rest of its line - and the line it begins on is marked dynamic") { Signs = [PytestConfiguration.Unclosed] },
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Written(input.Text, "#");
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var fileName = CodeGraphIds.FileName(input.Path);
        var claimed = fileName.ToLowerInvariant();

        if (claimed == Requirements)
        {
            var from = new ProjectFiles(input.Path, lines.Count);
            var (directories, others, unseen) = PipRequirements.Read(lines);
            List<string> installed = [.. directories.Select(written => from.Place(written)?.Written).OfType<string>().Distinct(StringComparer.Ordinal)];

            foreach (var (taken, line) in others)
            {
                from.Import([taken], line);

                // What one of another name installs is read by nothing.
                unseen |= !string.Equals(CodeGraphIds.FileName(CodeGraphIds.Slashed(taken)!), Requirements, StringComparison.OrdinalIgnoreCase);
            }

            return new FileExtract([]) { Imports = from.Imports, ProjectsAt = installed.Count > 0 ? installed : null, ProjectsUnseen = unseen };
        }

        // A project's file, or one of pytest's own configuration, which is no project: pytest's options are read in either.
        var project = claimed is "pyproject.toml" or "setup.cfg";
        var ini = PytestConfiguration.IniForm(claimed);
        var tables = PytestConfiguration.PytestTables(claimed);
        var dynamic = new List<ExtractDynamic>();
        var keysWritten = new List<IReadOnlyList<string>>();
        var entries = ini ? PytestConfiguration.Ini(lines, keysWritten) : PytestConfiguration.Toml(lines, PyprojectFiles.MostKeys, dynamic, keysWritten);
        var roots = new List<string>();
        var files = new ProjectFiles(input.Path, lines.Count);
        var options = new List<(string Word, int Line)>();

        // pytest takes a pytest.ini or a pytest.toml as its configuration even where it sets nothing, a tox.ini, a pyproject.toml
        // and a setup.cfg where it heads pytest's table or sets anything in it (PytestHolds); a project's file is its project's,
        // whose tests are those below it.
        var pytest = !project && claimed is not "tox.ini";
        var naming = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var stated = new HashSet<string>(StringComparer.Ordinal);
        (string Value, int Line)? name = null;
        var depends = new List<(string Name, int Line)>();
        var untold = false;

        foreach (var entry in entries)
        {
            // Cleaned, "/ /" is a blank, which names nothing.
            if (PytestConfiguration.PytestOption(entry.Path, tables) is { } option)
            {
                stated.Add(option);
                roots.AddRange(PytestRoots(option, entry).Where(root => !string.IsNullOrWhiteSpace(root)).Select(root => ExtractText.Whole(root)));

                foreach (var outside in PytestOutside(option, entry))
                {
                    dynamic.Add(new ExtractDynamic(entry.Line, $"the testpaths entry {outside}, outside the configuration's directory, whose tests run with what it loads", Outside));
                }

                if (!PytestNamed(option, entry, naming))
                {
                    dynamic.Add(new ExtractDynamic(entry.Line, $"a {option} the reader cannot read or apply, so what pytest collects tests by is not told", UnreadNaming));
                }

                options.AddRange((PytestWords(option, entry) ?? []).Select(word => (word, entry.Line)));
                continue;
            }

            if (!project)
            {
                continue;
            }

            if (ini ? IniName(entry.Path) : TomlNames.Any(names => Is(entry.Path, names)))
            {
                name ??= (entry.Value, entry.Line);
                continue;
            }

            depends.AddRange((ini ? IniDepends(entry) : TomlDepends(entry)).Select(on => (on, Math.Min(entry.Line, lines.Count))));
            untold |= !ini && Is(entry.Path, ["project", "dynamic"]) && entry.Value.Trim() is "dependencies" or "optional-dependencies";

            foreach (var root in (ini ? IniRoots(entry.Path, entry.Value) : TomlRoot(entry)).Where(root => !string.IsNullOrWhiteSpace(root)))
            {
                roots.Add(ExtractText.Whole(root));
            }

            if (entry.Option is { } written)
            {
                PyprojectFiles.OfIni(entry.Path[0], written, entry.Value, entry.Line, files);
            }
            else
            {
                PyprojectFiles.OfToml(entry.Path, entry.Value, entry.Line, files);
            }
        }

        // A table of pytest's the file heads, or a key it sets in one, makes it pytest's configuration though it sets no string
        // there - a table that holds nothing, an empty array, a number - and a naming option set to an empty array sets no
        // pattern, which collects nothing by it: not pytest's default.
        foreach (var key in keysWritten)
        {
            if (!PytestConfiguration.PytestHolds(key, claimed, tables))
            {
                continue;
            }

            pytest = true;

            if (PytestConfiguration.PytestOption(key, tables) is { } option && PytestNaming.Settings.Contains(option, StringComparer.Ordinal) && !stated.Contains(option))
            {
                naming[option] = [];
            }
        }

        PytestLoads(options, roots, files);

        if (project)
        {
            files.Find(PyprojectFiles.Beside, PyprojectFiles.Above);
        }

        var id = $"{Language}:{input.Path}";
        var header = name is { } named && named.Line <= lines.Count ? ExtractText.Signature(ExtractText.Flat(lines[named.Line - 1])) : fileName;

        return new FileExtract(project ? [new ExtractNode(id, CodeNodeKinds.Project, ProjectFiles.Name(name?.Value) ?? fileName, input.Path, 1, Math.Max(lines.Count, 1), header.Length > 0 ? header : fileName)] : [])
        {
            References = [.. depends.Distinct().Select(on => new ExtractReference(id, CodeEdgeKinds.ProjectReference, on.Name, Math.Max(on.Line, 1)))],

            // What it depends on is in a file its build reads, or may stand past where the reading stopped.
            ProjectsUnseen = project && (untold || dynamic.Exists(mark => mark.Kind == PytestConfiguration.Unclosed)),
            LayoutRoots = roots.Count > 0 ? [.. roots.Distinct(StringComparer.Ordinal)] : null,
            Imports = files.Imports,
            Dynamic = dynamic,
            TestsBelow = pytest && !project,
            Gives = pytest ? new ExtractSettings(PytestNaming.Kind, Array.IndexOf(PytestRanks, claimed) is var rank and >= 0 ? rank : PytestRanks.Length, naming) : null,
            Items = files.Items,
        };
    }

    /// <summary>
    /// The names of the projects a pyproject.toml's string <paramref name="entry"/> says this one depends on, as written: a requirement of <c>[project]</c>'s
    /// dependencies, of an extra's, of a dependency group's, or of the development ones uv and PDM keep; and the key of a Poetry dependency, whatever it says of it - a version, or a path.
    /// </summary>
    private static IEnumerable<string> TomlDepends(Entry entry)
        => entry.Path switch
        {
            ["project", "dependencies"] or ["project", "optional-dependencies", _] or ["dependency-groups", _] or ["tool", "uv", "dev-dependencies"] or ["tool", "pdm", "dev-dependencies", _] => Requirement(entry.Value),
            ["tool", "poetry", "dependencies" or "dev-dependencies", var name, ..] => Requirement(name),
            ["tool", "poetry", "group", _, "dependencies", var grouped, ..] => Requirement(grouped),
            _ => [],
        };

    /// <summary>The names of the projects a setup.cfg's option <paramref name="entry"/> says this one depends on: each line of its <c>install_requires</c>, and of an extra's.</summary>
    private static IEnumerable<string> IniDepends(Entry entry)
        => entry.Path is ["options", "install_requires"] or ["options.extras_require", _]
            ? entry.Value.Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(Requirement)
            : [];

    /// <summary>The project a requirement names (PEP 508): the name it begins with; none where it begins with none.</summary>
    private static IEnumerable<string> Requirement(string written)
    {
        var text = written.AsSpan().Trim();
        var end = text.IndexOfAnyExcept(NameLetters);
        var name = (end < 0 ? text : text[..end]).TrimEnd("-_.");

        return name.Length > 0 && char.IsAsciiLetterOrDigit(name[0]) ? [name.ToString()] : [];
    }

    private static readonly System.Buffers.SearchValues<char> NameLetters = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.");

    /// <summary>Whether <paramref name="path"/> is <paramref name="keys"/>.</summary>
    private static bool Is(IReadOnlyList<string> path, string[] keys) => path.SequenceEqual(keys, StringComparer.Ordinal);

    /// <summary>
    /// The roots a pyproject.toml's string <paramref name="entry"/> names: itself, for a root's key, and a package's directory, for a
    /// package's; pytest's <c>pythonpath</c> is pytest's options' own (<see cref="PytestRoots"/>).
    /// </summary>
    private static IEnumerable<string> TomlRoot(Entry entry)
    {
        if (TomlRoots.Any(keys => Is(entry.Path, keys)) && Root(entry.Value) is { } root)
        {
            yield return root;
        }
        else if (TomlPackages.Any(keys => Is(entry.Path, keys)) && Root(entry.Value) is { } package && package.LastIndexOf('/') is var slash and > 0)
        {
            yield return package[..slash];
        }
    }

    /// <summary>
    /// The roots pytest's option <paramref name="option"/> names by <paramref name="entry"/>: of its <c>pythonpath</c>, an element of
    /// an array as written, and one string each word it writes, as pytest splits it (<see cref="PytestConfiguration.ShellWords"/>) - none where a quote
    /// never closes, which pytest refuses; pytest reads its options with no interpolation, so no text is computed.
    /// </summary>
    private static IEnumerable<string> PytestRoots(string option, Entry entry)
        => option == "pythonpath" ? (PytestConfiguration.ArgsWords(entry) ?? []).Select(Root).OfType<string>() : [];

    /// <summary>
    /// Of pytest's option <paramref name="option"/>, where it is its <c>testpaths</c>, each directory <paramref name="entry"/>
    /// names outside the configuration's own - one whose <c>..</c> climbs above it, or one written from a root of the machine
    /// (<see cref="CodeGraphTreeRoot.IsRooted"/>), which pytest joins to the directory it runs in as Python joins paths: as it is -
    /// where pytest collects tests that run with what the configuration loads, as written: an element of an array as
    /// written, and each word a string writes (<see cref="PytestConfiguration.ShellWords"/>). A path inside it, a pattern's among them, is a
    /// place of the tests below it.
    /// </summary>
    private static IEnumerable<string> PytestOutside(string option, Entry entry)
        => option != "testpaths" ? []
            : (PytestConfiguration.ArgsWords(entry) ?? []).Select(path => path.Trim())
                .Where(written => written.Length > 0 && (CodeGraphTreeRoot.IsRooted(written) || CodeGraphIds.Normalize(written) is null));

    /// <summary>
    /// Keeps in <paramref name="naming"/> the words of pytest's option <paramref name="option"/> where it is one of its naming's
    /// (<see cref="PytestNaming.Settings"/>), as pytest reads them by <paramref name="entry"/> - an element of an array as written,
    /// each word a string writes (<see cref="PytestConfiguration.ShellWords"/>) - after those an earlier element gave; and whether the reader can
    /// apply them: not where a quote never closes, which pytest refuses, nor where a python_files pattern is one it cannot match
    /// to a path of the tree (<see cref="PytestNaming.Unmatchable"/>). True of any other option.
    /// </summary>
    private static bool PytestNamed(string option, Entry entry, Dictionary<string, IReadOnlyList<string>> naming)
    {
        if (!PytestNaming.Settings.Contains(option, StringComparer.Ordinal))
        {
            return true;
        }

        if (PytestConfiguration.ArgsWords(entry) is not { } words)
        {
            return false;
        }

        naming[option] = naming.TryGetValue(option, out var before) ? [.. before, .. words] : words;
        return option != PytestNaming.Files || !words.Any(PytestNaming.Unmatchable);
    }

    /// <summary>
    /// The words of pytest's option <paramref name="option"/>, as pytest reads them by <paramref name="entry"/>: of its
    /// <c>addopts</c>, an element of an array as written, and one string each word it writes (<see cref="PytestConfiguration.ShellWords"/>); of
    /// pytest-django's <c>DJANGO_SETTINGS_MODULE</c>, the <c>--ds</c> option that names the same module; none of any other
    /// option. <see langword="null"/> of an <c>addopts</c> whose quote never closes, which pytest refuses.
    /// </summary>
    private static IEnumerable<string>? PytestWords(string option, Entry entry)
    {
        if (option == "addopts")
        {
            return PytestConfiguration.ArgsWords(entry);
        }

        return string.Equals(option, "DJANGO_SETTINGS_MODULE", StringComparison.OrdinalIgnoreCase) ? [$"--ds={entry.Value.Trim()}"] : [];
    }

    /// <summary>
    /// Imports each module pytest's options (<paramref name="words"/>, each with its line) have it load before any test: a
    /// plugin <c>-p</c> names (<c>-p tests.plugin</c>, <c>-ptests.plugin</c>) but one it turns off (<c>no:</c>), and the
    /// settings module pytest-django's <c>--ds</c> names - each a dotted name of Python's, imported as Python finds a module,
    /// its file or its package's <c>__init__.py</c>, from the file's directory and then under each root of the layout
    /// (<paramref name="roots"/>), the first of them the tree holds. A name that is no dotted name of Python's - a plugin
    /// turned off, a value an option computes - names no file of the tree.
    /// </summary>
    private static void PytestLoads(List<(string Word, int Line)> words, List<string> roots, ProjectFiles files)
    {
        for (var at = 0; at < words.Count; at++)
        {
            var (word, line) = words[at];
            string? module = (word is "-p" or "--ds") ? (at + 1 < words.Count ? words[++at].Word : null)
                : word.StartsWith("--ds=", StringComparison.Ordinal) ? word["--ds=".Length..]
                : word.StartsWith("-p", StringComparison.Ordinal) && !word.StartsWith("--", StringComparison.Ordinal) ? word[2..]
                : null;

            // One -p turns off (no:cacheprovider) is no dotted name, nor is a value an option computes.
            if (module is null || !module.Split('.').All(IsIdentifier))
            {
                continue;
            }

            var path = module.Replace('.', '/');
            files.Import(
                roots.Prepend(".").Distinct(StringComparer.Ordinal)
                    .SelectMany(root => new[] { $"{path}.py", $"{path}/__init__.py" }.Select(file => root == "." ? file : ProjectFiles.Join(root, file)))
                    .OfType<string>(),
                line);
        }

        static bool IsIdentifier(string part)
            => part.Length > 0 && (char.IsLetter(part[0]) || part[0] == '_') && part.All(letter => char.IsLetterOrDigit(letter) || letter == '_');
    }

    /// <summary><paramref name="value"/> as a directory beside the file: its <c>.</c> and <c>..</c> taken out, the file's own directory <c>.</c>; none where it is empty.</summary>
    private static string? Root(string value)
        => value.Trim() is { Length: > 0 } trimmed && trimmed.AsSpan().IndexOfAny('\r', '\n') < 0 ? CodeGraphIds.Clean(trimmed) : null;

    /// <summary>Whether <paramref name="path"/> is the option that names the project: <c>[metadata]</c>'s <c>name</c>.</summary>
    private static bool IniName(IReadOnlyList<string> path) => path is ["metadata", "name"];

    /// <summary>
    /// The roots a setup.cfg's option under <paramref name="path"/> names by <paramref name="value"/>, each read as the tool that reads it
    /// does: <c>[options]</c>'s <c>package_dir</c> the directory of its entry with no package's name; <c>[options.packages.find]</c>'s
    /// <c>where</c> the first entry of its list - its lines where it is written over several, else its parts between commas - which
    /// setuptools takes as the one directory it looks in; a value an interpolation computes none. <c>[tool:pytest]</c>'s
    /// <c>pythonpath</c> is pytest's options' own (<see cref="PytestRoots"/>).
    /// </summary>
    private static IEnumerable<string> IniRoots(IReadOnlyList<string> path, string value)
    {
        if (value.Contains("%(", StringComparison.Ordinal))
        {
            yield break;
        }

        if (path is ["options", "package_dir"])
        {
            foreach (var entry in value.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (entry.IndexOf('=') is var equal && equal >= 0 && entry[..equal].Trim().Length == 0 && Root(entry[(equal + 1)..]) is { } root)
                {
                    yield return root;
                }
            }
        }
        else if (path is ["options.packages.find", "where"])
        {
            if (value.Split(value.Contains('\n') ? '\n' : ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var first, ..] && Root(first) is { } root)
            {
                yield return root;
            }
        }
    }
}
